#Requires -Version 7.4
[CmdletBinding()]
param(
    [ValidateSet('Start', 'Stop', 'Restart')]
    [string]$Action = 'Start',
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if (-not $IsWindows) {
    throw 'The private local account directory and background host require Windows.'
}

$root = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'CanDoItAll/ManualTesting/conversations'
$web = Join-Path (Resolve-Path (Join-Path $PSScriptRoot '../../src/App/CanDoItAll.Web')) "bin/$Configuration/net11.0/CanDoItAll.Web.exe"
$launcher = Join-Path $PSScriptRoot "bin/$Configuration/net11.0/SharedConversationHost.dll"
if (!(Test-Path -LiteralPath $launcher -PathType Leaf) -or !(Test-Path -LiteralPath $web -PathType Leaf)) {
    throw "Build tools/Collaboration/SharedConversationHost.csproj and the Web project in $Configuration first."
}
if ($Action -ne 'Stop' -and !(Test-Path -LiteralPath (Join-Path $root 'seeded.json')) -and [string]::IsNullOrWhiteSpace($env:OPENAI_API_KEY)) {
    throw 'Set OPENAI_API_KEY when provisioning a new workspace.'
}
$container = 'cda-private-conversations-pg18'
$volume = 'cda-private-conversations-pg18-data'
$ownerPath = Join-Path $root 'owner.id'
$dbPassword = Join-Path $root 'postgres-password'
if (!(Test-Path -LiteralPath $root)) {
    if ($Action -eq 'Stop') {
        throw 'There is no recorded local workspace to stop.'
    }
    $directory = New-Item -Path $root -ItemType Directory
    $user = [Security.Principal.WindowsIdentity]::GetCurrent().User
    $acl = [Security.AccessControl.DirectorySecurity]::new()
    $acl.SetOwner($user)
    $acl.SetAccessRuleProtection($true, $false)
    $acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new($user, 'FullControl', 'ContainerInherit,ObjectInherit', 'None', 'Allow'))
    Set-Acl -LiteralPath $directory.FullName -AclObject $acl
    [IO.File]::WriteAllText($ownerPath, [Guid]::NewGuid().ToString('D'))
}
$dir = Get-Item -LiteralPath $root -Force
$access = Get-Acl -LiteralPath $root
$current = [Security.Principal.WindowsIdentity]::GetCurrent().User
$unknown = $access.GetAccessRules($true, $true, [Security.Principal.SecurityIdentifier]) | Where-Object {
    $_.AccessControlType -eq 'Allow' -and $_.IdentityReference -ne $current
}
if ($dir.Attributes.HasFlag([IO.FileAttributes]::ReparsePoint) -or !$access.AreAccessRulesProtected -or $unknown -or
    $access.GetOwner([Security.Principal.SecurityIdentifier]) -ne $current) {
    throw 'The existing manual workspace must be a private directory owned by the current user.'
}
$owner = [Guid]::Parse([IO.File]::ReadAllText($ownerPath)).ToString('D')

function Invoke-ConversationDocker {
    param([string[]]$Arguments)
    $result = & docker @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "Docker failed during the shared workspace $($Arguments[0]) operation."
    }
    return $result
}

function Invoke-ConversationHost {
    param([string]$Command)
    if ($Command -eq 'stop') {
        & dotnet $launcher stop $web
        if ($LASTEXITCODE -ne 0) {
            throw 'The recorded local shared host could not be stopped.'
        }
        return
    }
    $missingHost = 3
    & dotnet $launcher check $web
    if ($LASTEXITCODE -eq 0) {
        return
    }
    if ($LASTEXITCODE -ne $missingHost) {
        throw 'The recorded local shared host could not be verified.'
    }
    $stdout = Join-Path $root 'host.stdout.log'
    $stderr = Join-Path $root 'host.stderr.log'
    $options = @{
        FilePath = (Get-Command -Name dotnet.exe -CommandType Application | Select-Object -First 1).Source
        ArgumentList = @(('"{0}"' -f $launcher), 'start', ('"{0}"' -f $web))
        RedirectStandardOutput = $stdout
        RedirectStandardError = $stderr
        WindowStyle = 'Hidden'
        PassThru = $true
    }
    # Wait only for the launcher PID. Start-Process -Wait would also wait for its persistent web child.
    $process = Start-Process @options
    try {
        $process.WaitForExit()
        if ($process.ExitCode -ne 0) {
            throw "The shared launcher failed. Review the private diagnostic files $stderr and $stdout."
        }
    } finally {
        $process.Dispose()
    }
    & dotnet $launcher check $web
    if ($LASTEXITCODE -ne 0) {
        throw 'The detached local shared host did not become ready.'
    }
}

$lease = [IO.File]::Open((Join-Path $root 'operator.lock'), 'OpenOrCreate', 'ReadWrite', 'None')
try {
    $exists = @(Invoke-ConversationDocker @('container','ls','--all','--format','{{.Names}}')) -ccontains $container
    $volumeExists = @(Invoke-ConversationDocker @('volume','ls','--format','{{.Name}}')) -ccontains $volume
    if ($volumeExists) {
        $label = Invoke-ConversationDocker @('volume','inspect','--format','{{index .Labels "candoitall.owner"}}',$volume)
        if ($label -cne $owner) {
            throw 'The database volume belongs to a different workspace.'
        }
    }
    if ($exists) {
        $label = Invoke-ConversationDocker @('container','inspect','--format','{{index .Config.Labels "candoitall.owner"}}',$container)
        $mount = Invoke-ConversationDocker @('container','inspect','--format','{{range .Mounts}}{{if eq .Destination "/var/lib/postgresql"}}{{.Name}}{{end}}{{end}}',$container)
        if ($label -cne $owner -or !$volumeExists -or $mount -cne $volume) {
            throw 'Container identity or volume ownership mismatch.'
        }
    }
    if ($Action -ne 'Start') {
        Invoke-ConversationHost 'stop'
        if ($Action -eq 'Stop') {
            if ($exists) {
                $null = Invoke-ConversationDocker @('container','stop',$container)
            }
            Write-Output 'Shared conversations stopped. The private directory and PostgreSQL volume are retained.'
            return
        }
    }
    if (!$volumeExists) {
        if ((Test-Path -LiteralPath (Join-Path $root 'seeded.json')) -or (Test-Path -LiteralPath (Join-Path $root 'control-plane'))) {
            throw 'The retained workspace is missing its original PostgreSQL volume. Restore it before starting.'
        }
        if (!(Test-Path -LiteralPath $dbPassword)) {
            [IO.File]::WriteAllText($dbPassword, [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(32)))
        }
        $null = Invoke-ConversationDocker @('volume','create','--label',"candoitall.owner=$owner",$volume)
    }
    if (!(Test-Path -LiteralPath $dbPassword -PathType Leaf)) {
        throw 'The retained database credentials are missing.'
    }
    if (!$exists) {
        $null = Invoke-ConversationDocker @('run','--detach','--name',$container,'--label',"candoitall.owner=$owner",
            '--publish','127.0.0.1:55442:5432','--mount',"type=volume,source=$volume,target=/var/lib/postgresql",
            '--mount',"type=bind,source=$dbPassword,target=/run/secrets/postgres-password,readonly",
            '--env','POSTGRES_PASSWORD_FILE=/run/secrets/postgres-password','--env','POSTGRES_USER=conversation_host',
            '--env','POSTGRES_DB=conversations','--health-cmd','pg_isready -h 127.0.0.1 -U conversation_host -d conversations',
            '--health-interval','2s','--health-retries','45','postgres:18')
    } else {
        $null = Invoke-ConversationDocker @('container','start',$container)
    }
    $deadline = [DateTime]::UtcNow.AddMinutes(2)
    do {
        $state = Invoke-ConversationDocker @('container','inspect','--format','{{.State.Health.Status}}',$container)
        if ($state -eq 'healthy') {
            break
        }
        Start-Sleep -Seconds 1
    } while ([DateTime]::UtcNow -lt $deadline)
    $ports = @(Invoke-ConversationDocker @('port',$container,'5432/tcp'))
    if ($state -ne 'healthy' -or $ports.Count -ne 1 -or $ports[0] -cne '127.0.0.1:55442') {
        throw 'The isolated PostgreSQL server is unavailable or has unexpected port bindings.'
    }
    Invoke-ConversationHost 'start'
} finally {
    $lease.Dispose()
}
