param(
    [string] $Executable = (Join-Path $env:CARGO_TARGET_DIR 'x86_64-pc-windows-msvc/release/pinora.exe')
)

$ErrorActionPreference = 'Stop'
$startedAt = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
$app = Start-Process -FilePath $Executable -WorkingDirectory (Split-Path -Parent $Executable) -PassThru
$startupLog = Join-Path $env:LOCALAPPDATA 'com.knowsky404.pinora/logs/startup.log'
try {
    $deadline = (Get-Date).AddSeconds(30)
    do {
        Start-Sleep -Milliseconds 500
        $app.Refresh()
        if ($app.HasExited) {
            throw "Pinora exited before creating a window (exit $($app.ExitCode))"
        }
        $stages = if (Test-Path $startupLog) { Get-Content $startupLog | Where-Object { $_ -match "^(\d+) pid=$($app.Id) " -and [long]$Matches[1] -ge $startedAt } } else { @() }
        $ready = ($stages -match 'event_loop.ready') -and ($stages -match 'webview.main.finished')
    } until (($app.MainWindowHandle -ne 0 -and $app.Responding -and $ready) -or (Get-Date) -gt $deadline)
    if ($app.MainWindowHandle -eq 0 -or $app.MainWindowTitle -ne 'Pinora' -or -not $app.Responding -or -not $ready) {
        throw "Pinora did not finish startup with a responsive window within 30 seconds. Stages: $stages"
    }
    Write-Output "Desktop smoke passed: responsive window '$($app.MainWindowTitle)', handle $($app.MainWindowHandle), event loop and WebView loaded"
} finally {
    if (-not $app.HasExited) { Stop-Process -Id $app.Id -Force }
}
