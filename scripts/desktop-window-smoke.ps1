$ErrorActionPreference = 'Stop'
$executable = Join-Path $env:CARGO_TARGET_DIR 'x86_64-pc-windows-msvc/release/pinora.exe'
$app = Start-Process -FilePath $executable -PassThru
try {
    $deadline = (Get-Date).AddSeconds(30)
    do {
        Start-Sleep -Milliseconds 500
        $app.Refresh()
        if ($app.HasExited) {
            throw "Pinora exited before creating a window (exit $($app.ExitCode))"
        }
    } until ($app.MainWindowHandle -ne 0 -or (Get-Date) -gt $deadline)
    if ($app.MainWindowHandle -eq 0 -or $app.MainWindowTitle -ne 'Pinora') {
        throw 'Pinora did not create its expected main window within 30 seconds'
    }
    Write-Output "Desktop smoke passed: window '$($app.MainWindowTitle)', handle $($app.MainWindowHandle)"
} finally {
    if (-not $app.HasExited) { Stop-Process -Id $app.Id -Force }
}
