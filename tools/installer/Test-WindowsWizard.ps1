#requires -Version 7.4
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $PackageRoot,
    [switch] $RequireNativeAutomation
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$desktop = (Get-Item -LiteralPath (Join-Path $PackageRoot 'CanDoItAll.Installer.Desktop.exe')).FullName
$recovery = (Get-Item -LiteralPath (Join-Path $PackageRoot 'recovery/CanDoItAll.Installer.Cli.exe')).FullName
$ownedName = 'CanDoItAll-webview-' + [guid]::NewGuid().ToString('N')
$owned = Join-Path ([IO.Path]::GetTempPath()) $ownedName
[IO.Directory]::CreateDirectory($owned) | Out-Null
Write-Host "Owned GUI smoke directory: $owned"
Write-Host "Launcher PID=$PID session=$([Diagnostics.Process]::GetCurrentProcess().SessionId) interactive=$([Environment]::UserInteractive)"

if (!('CanDoItAll.Installer.Proof.WindowOwner' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Text;
namespace CanDoItAll.Installer.Proof {
    public static class WindowOwner {
        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
        [DllImport("user32.dll")]
        private static extern IntPtr GetThreadDesktop(uint thread);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool GetUserObjectInformationW(IntPtr handle, int index, StringBuilder text, int bytes, out int needed);
        [DllImport("user32.dll")]
        private static extern bool PostMessageW(IntPtr handle, uint message, IntPtr wParam, IntPtr lParam);

        public static string Desktop(long handle, int pid) {
            uint owner;
            var thread = GetWindowThreadProcessId(new IntPtr(handle), out owner);
            if (thread == 0 || owner != pid) {
                throw new InvalidOperationException("Unexpected native window owner.");
            }
            var name = new StringBuilder(256);
            int needed;
            return GetUserObjectInformationW(GetThreadDesktop(thread), 2, name, name.Capacity * 2, out needed)
                ? name.ToString() : "unavailable";
        }

        public static bool Close(long handle, int pid) {
            var hwnd = new IntPtr(handle);
            uint owner;
            return GetWindowThreadProcessId(hwnd, out owner) != 0 && owner == pid &&
                PostMessageW(hwnd, 0x0010, IntPtr.Zero, IntPtr.Zero);
        }
    }
}
'@
}

function Assert-NativeAutomation([long] $Handle) {
    Add-Type -AssemblyName UIAutomationClient
    Add-Type -AssemblyName UIAutomationTypes
    $window = [Windows.Automation.AutomationElement]::FromHandle([IntPtr]::new($Handle))
    foreach ($text in 'WebView2 Runtime required',$recovery) {
        $condition = [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::NameProperty, $text)
        if (!$window.FindFirst([Windows.Automation.TreeScope]::Descendants, $condition)) {
            throw 'Windows UI Automation could not see the prerequisite notice and installed recovery path.'
        }
    }
    Write-Host 'Windows UI Automation confirmed the native prerequisite notice and recovery path.'
}

function Assert-WindowContent([string] $Expected, [string] $Profile, [string] $RuntimeFolder) {
    $start = [Diagnostics.ProcessStartInfo]::new($desktop)
    $start.WorkingDirectory = [IO.Path]::GetDirectoryName($desktop)
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.WindowStyle = [Diagnostics.ProcessWindowStyle]::Hidden
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $start.ArgumentList.Add('--verify-startup-view')
    $start.Environment['WEBVIEW2_USER_DATA_FOLDER'] = $Profile
    if ($RuntimeFolder) {
        $start.Environment['WEBVIEW2_BROWSER_EXECUTABLE_FOLDER'] = $RuntimeFolder
    }
    $process = [Diagnostics.Process]::Start($start)
    $browser = $null
    $handle = 0L
    $deadline = [Diagnostics.Stopwatch]::StartNew()
    $phase = 'StartingProcess'
    try {
        $drain = $process.StandardError.BaseStream.CopyToAsync([IO.Stream]::Null)
        $lineTask = $process.StandardOutput.ReadLineAsync()
        while ($deadline.Elapsed.TotalSeconds -lt 90) {
            if (!$lineTask.Wait(250)) {
                if ($process.HasExited) {
                    throw "Manager exited before rendering $Expected (code $($process.ExitCode), last stage $phase)."
                }
                continue
            }
            $line = $lineTask.GetAwaiter().GetResult()
            if ($null -eq $line) {
                throw "Manager output closed before rendering $Expected (last stage $phase)."
            }
            $lineTask = $process.StandardOutput.ReadLineAsync()
            if (!$line.StartsWith('CanDoItAll.View ', [StringComparison]::Ordinal)) {
                continue
            }
            $report = $line.Substring('CanDoItAll.View '.Length) | ConvertFrom-Json
            if ($report.version -ne 1 -or $report.pid -ne $process.Id -or $report.session -ne $process.SessionId) {
                throw 'The startup report belongs to an incompatible process.'
            }
            $phase = $report.phase
            Write-Host "Manager $phase PID=$($report.pid) session=$($report.session) HWND=$($report.hwnd) title=$($report.title) runtime=$($report.runtime) origin=$($report.origin) browserPID=$($report.browserPid) error=$($report.error) HRESULT=$($report.hresult)"
            if ($report.dom) {
                Write-Host "Installed DOM matches: title=$($report.dom.title) heading=$($report.dom.heading) instance-folder=$($report.dom.folder) check-status=$($report.dom.status) branded=$($report.dom.branded) full-width=$($report.dom.fullWidth)"
            }
            if (!$browser -and $report.browserPid -gt 0) {
                $browser = [Diagnostics.Process]::GetProcessById([int]$report.browserPid)
                if ($browser.ProcessName -ine 'msedgewebview2' -or $browser.SessionId -ne $process.SessionId) {
                    throw 'The native WebView controller reported an unexpected browser process.'
                }
            }
            if ($phase -in 'DomTimeout','NativeTimeout','WebProbeFailed','NativeProbeFailed') {
                throw "The installed manager reported $phase while verifying $Expected."
            }
            if ($phase -notin 'WebRendered','NativeRendered') {
                continue
            }
            if ($phase -ne $Expected -or $report.hwnd -eq 0 -or $report.title -cne 'CanDoItAll Instance Manager') {
                throw 'The published manager did not render the expected view in its native window.'
            }
            $handle = [long]$report.hwnd
            Write-Host "Verified Windows desktop: $([CanDoItAll.Installer.Proof.WindowOwner]::Desktop($handle, $process.Id))"
            if ($Expected -eq 'WebRendered') {
                if (!$browser -or $report.runtime -notmatch '^\d+\.\d+\.\d+\.\d+' -or $report.origin -cne 'https://0.0.0.1' -or
                        !$report.dom.title -or !$report.dom.heading -or !$report.dom.folder -or !$report.dom.status -or !$report.dom.branded -or !$report.dom.fullWidth) {
                    throw 'The actual WebView did not contain the initialized installer workspace.'
                }
            } elseif ($RequireNativeAutomation) {
                Assert-NativeAutomation $report.hwnd
            }
            return
        }
        throw "Timed out waiting for $Expected (PID $($process.Id), session $($process.SessionId), last stage $phase)."
    } finally {
        try {
            if (!$process.HasExited) {
                if (!$handle -or ![CanDoItAll.Installer.Proof.WindowOwner]::Close($handle, $process.Id)) {
                    [void]$process.CloseMainWindow()
                }
                if (!$process.WaitForExit(8000)) {
                    $process.Kill()
                    $process.WaitForExit()
                }
            }
            if ($browser -and !$browser.HasExited -and !$browser.WaitForExit(20000)) {
                $record = Get-CimInstance Win32_Process -Filter "ProcessId = $($browser.Id)"
                $pattern = '(?:^|\s)"?--user-data-dir="?' + [regex]::Escape($Profile) + '(?:\\EBWebView)?(?:"|\s|$)'
                if (!$record -or $record.Name -ine 'msedgewebview2.exe' -or $record.CommandLine -notmatch $pattern) {
                    throw 'The isolated WebView browser did not release its profile and its ownership cannot be confirmed.'
                }
                $browser.Kill($true)
                if (!$browser.WaitForExit(5000)) {
                    throw 'The isolated WebView browser did not exit.'
                }
            }
        } finally {
            if ($browser) {
                $browser.Dispose()
            }
            $process.Dispose()
        }
    }
}

function Remove-OwnedProfile([string] $Directory, [string] $ExpectedName) {
    $target = Get-Item -LiteralPath $Directory
    if ($target.Name -cne $ExpectedName -or $target.FullName -ine [IO.Path]::GetFullPath($Directory) -or
            $target.Parent.FullName -ine ([IO.Path]::GetTempPath()).TrimEnd('\') -or
            ($target.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw 'Unexpected GUI smoke directory.'
    }
    $timeout = [Diagnostics.Stopwatch]::StartNew()
    while (Test-Path -LiteralPath $target.FullName) {
        try {
            Remove-Item -LiteralPath $target.FullName -Recurse -Force -ErrorAction Stop
        } catch [IO.IOException], [UnauthorizedAccessException] {
            if ($timeout.Elapsed.TotalSeconds -ge 30) {
                throw
            }
            [Threading.Thread]::Sleep(300)
        }
    }
}

try {
    Assert-WindowContent 'WebRendered' (Join-Path $owned 'browser') ''
    $emptyRuntime = Join-Path $owned 'empty-runtime'
    [IO.Directory]::CreateDirectory($emptyRuntime) | Out-Null
    Assert-WindowContent 'NativeRendered' (Join-Path $owned 'missing-browser') $emptyRuntime
    $instance = Join-Path $owned 'unconfigured'
    $status = & $recovery status $instance | ConvertFrom-Json
    if ($LASTEXITCODE -ne 0 -or $status.phase -ne 'Absent' -or (Test-Path -LiteralPath $instance)) {
        throw 'Independent recovery failed with the desktop shell stopped.'
    }
} finally {
    Remove-OwnedProfile $owned $ownedName
}
