#requires -Version 7.4
[CmdletBinding()]
param([Parameter(Mandatory)] [string] $PackageRoot)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
$desktop = (Get-Item -LiteralPath (Join-Path $PackageRoot 'CanDoItAll.Installer.Desktop.exe')).FullName
$recovery = (Get-Item -LiteralPath (Join-Path $PackageRoot 'recovery/CanDoItAll.Installer.Cli.exe')).FullName
$ownedName = 'CanDoItAll-webview-' + [guid]::NewGuid().ToString('N')
$owned = Join-Path ([IO.Path]::GetTempPath()) $ownedName
[IO.Directory]::CreateDirectory($owned) | Out-Null
Write-Host "Owned GUI smoke directory: $owned"

function Test-RenderedWizard([int] $Port, [Net.Http.HttpClient] $Client, [Threading.CancellationToken] $Deadline) {
    $timeout = [Threading.CancellationTokenSource]::CreateLinkedTokenSource($Deadline)
    $timeout.CancelAfter(5000)
    $socket = [Net.WebSockets.ClientWebSocket]::new()
    try {
        $json = $Client.GetStringAsync([uri]"http://127.0.0.1:$Port/json/list", $timeout.Token).GetAwaiter().GetResult()
        $pages = ConvertFrom-Json -InputObject $json
        $page = $pages | Where-Object { $_.type -eq 'page' -and $_.title -eq 'CanDoItAll Instance Manager' } | Select-Object -First 1
        if (!$page) {
            return $false
        }
        $address = [uri]$page.webSocketDebuggerUrl
        if (!$address.IsLoopback -or $address.Port -ne $Port -or $address.Scheme -ne 'ws') {
            throw 'Unexpected WebView diagnostic endpoint.'
        }
        [void]$socket.ConnectAsync($address, $timeout.Token).GetAwaiter().GetResult()
        $query = @{ id=1; method='Runtime.evaluate'; params=@{ expression="document.querySelector('h2')?.textContent"; returnByValue=$true } } | ConvertTo-Json -Depth 4 -Compress
        $bytes = [Text.Encoding]::UTF8.GetBytes($query)
        [void]$socket.SendAsync([ArraySegment[byte]]::new($bytes), [Net.WebSockets.WebSocketMessageType]::Text, $true, $timeout.Token).GetAwaiter().GetResult()
        $buffer = [byte[]]::new(8192)
        $answer = $socket.ReceiveAsync([ArraySegment[byte]]::new($buffer), $timeout.Token).GetAwaiter().GetResult()
        if ($answer.MessageType -eq [Net.WebSockets.WebSocketMessageType]::Close) {
            return $false
        }
        if (!$answer.EndOfMessage) {
            throw 'Unexpectedly large WebView response.'
        }
        $reply = [Text.Encoding]::UTF8.GetString($buffer, 0, $answer.Count) | ConvertFrom-Json -AsHashtable
        return $reply['id'] -eq 1 -and $reply['result']['result']['value'] -eq 'Choose an instance'
    } catch [OperationCanceledException], [Net.Http.HttpRequestException], [Net.WebSockets.WebSocketException] {
        return $false
    } finally {
        $timeout.Dispose()
        $socket.Dispose()
    }
}

function Assert-WindowContent([string] $Expected, [hashtable] $Environment, [int] $DebugPort = 0) {
    $process = Start-Process -FilePath $desktop -WorkingDirectory (Split-Path -Parent $desktop) -Environment $Environment -WindowStyle Hidden -PassThru
    $handler = [Net.Http.HttpClientHandler]::new()
    $handler.UseProxy = $false
    $client = [Net.Http.HttpClient]::new($handler)
    $deadline = [Threading.CancellationTokenSource]::new([TimeSpan]::FromSeconds(90))
    try {
        $condition = [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::NameProperty, $Expected)
        do {
            [Threading.Thread]::Sleep(250)
            $process.Refresh()
            if ($process.HasExited) {
                throw "The published manager exited before showing '$Expected' (code $($process.ExitCode))."
            }
            if ($process.MainWindowHandle -eq [IntPtr]::Zero) {
                continue
            }
            if ($DebugPort -gt 0) {
                $found = Test-RenderedWizard $DebugPort $client $deadline.Token
            } else {
                $window = [Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
                $found = $null -ne $window.FindFirst([Windows.Automation.TreeScope]::Descendants, $condition)
            }
            if ($found) {
                Write-Host "Verified manager window: $Expected"
                return
            }
        } while (!$deadline.IsCancellationRequested)
        throw "The published manager did not show '$Expected'."
    } finally {
        $deadline.Dispose()
        $client.Dispose()
        $process.Refresh()
        if (!$process.HasExited) {
            [void]$process.CloseMainWindow()
            if (!$process.WaitForExit(10000)) {
                $process.Kill()
                $process.WaitForExit()
            }
        }
        $process.Dispose()
    }
}

try {
    $profile = Join-Path $owned 'browser'
    $socket = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
    $socket.Start()
    $port = $socket.LocalEndpoint.Port
    $socket.Stop()
    Assert-WindowContent 'Choose an instance' @{ WEBVIEW2_USER_DATA_FOLDER=$profile; WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS="--remote-debugging-address=127.0.0.1 --remote-debugging-port=$port" } $port
    $emptyRuntime = Join-Path $owned 'empty-runtime'
    [IO.Directory]::CreateDirectory($emptyRuntime) | Out-Null
    Assert-WindowContent 'WebView2 Runtime required' @{ WEBVIEW2_USER_DATA_FOLDER=$profile; WEBVIEW2_BROWSER_EXECUTABLE_FOLDER=$emptyRuntime }
    $instance = Join-Path $owned 'unconfigured'
    $status = & $recovery status $instance | ConvertFrom-Json
    if ($LASTEXITCODE -ne 0 -or $status.phase -ne 'Absent' -or (Test-Path -LiteralPath $instance)) {
        throw 'Independent recovery failed with the desktop shell stopped.'
    }
} finally {
    $target = Get-Item -LiteralPath $owned
    if ($target.Name -cne $ownedName -or $target.FullName -ne [IO.Path]::GetFullPath($owned) -or
            ($target.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw 'Unexpected GUI smoke directory.'
    }
    for ($attempt = 0; $attempt -lt 10; $attempt++) {
        try {
            Remove-Item -LiteralPath $target.FullName -Recurse -Force -ErrorAction Stop
            break
        } catch [IO.IOException] {
            if ($attempt -eq 9) {
                throw
            }
            [Threading.Thread]::Sleep(300)
        }
    }
}
