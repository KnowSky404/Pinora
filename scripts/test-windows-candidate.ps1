[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$installKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{C904CA8C-9F4D-4EF4-81BE-33BF7BA557F2}_is1'
if (Test-Path -LiteralPath $installKey) { throw 'Use a clean runner or VM for installer smoke testing.' }
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$scratch = New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) "Pinora smoke $([guid]::NewGuid())")
$installed = Join-Path $scratch.FullName 'installed'
$uninstaller = Join-Path $installed 'unins000.exe'

function Invoke-SmokeProcess([string]$Executable, [string[]]$Arguments) {
    $process = Start-Process -FilePath $Executable -ArgumentList $Arguments -PassThru
    if (!$process.WaitForExit(120000)) {
        Stop-Process -Id $process.Id -Force
        throw "Smoke process timed out: $Executable"
    }

    if ($process.ExitCode -ne 0) { throw "Smoke process exited $($process.ExitCode): $Executable" }
}

function Invoke-InnoOperation([string]$Executable, [string]$LogName, [string[]]$ExtraArguments = @()) {
    $log = Join-Path $scratch.FullName $LogName
    $arguments = @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', ('/LOG="{0}"' -f $log)) + $ExtraArguments

    # Inno's uninstaller launcher exits before its clone finishes deleting the executable.
    $process = Start-Process -FilePath $Executable -ArgumentList $arguments -Wait -PassThru
    if ($process.ExitCode -ne 0) {
        if (Test-Path -LiteralPath $log) { Get-Content -LiteralPath $log -Tail 60 }
        throw "Inno process exited $($process.ExitCode): $Executable"
    }
}

Push-Location $root
try {
    $version = python scripts/distribution.py version
    $source = git rev-parse HEAD
    $candidate = 'artifacts/windows-x64'
    $publish = 'artifacts/publish'
    python scripts/distribution.py verify $candidate --publish $publish --commit $source
    $portable = Join-Path $scratch.FullName 'portable'
    Expand-Archive -LiteralPath (Join-Path $candidate "Pinora-$version-windows-x64-portable.zip") -DestinationPath $portable
    Invoke-SmokeProcess (Join-Path $portable 'Pinora.exe') @('--startup-smoke-test')
    Write-Host 'Portable process startup and shutdown passed.'

    $setup = (Resolve-Path -LiteralPath (Join-Path $candidate "Pinora-$version-windows-x64-setup.exe")).Path
    Invoke-InnoOperation $setup 'install.log' @('/SP-', ('/DIR="{0}"' -f $installed))
    python scripts/distribution.py verify-installed $publish $installed
    Invoke-SmokeProcess (Join-Path $installed 'Pinora.exe') @('--startup-smoke-test')
    Write-Host 'Installed payload matched the published files and the app started and exited.'

    # Exercise uninstaller ownership against a file created after setup.
    $unowned = Join-Path $installed 'keep-for-uninstall-test.txt'
    Set-Content -LiteralPath $unowned -Value 'The uninstaller must preserve this file.'
    Invoke-InnoOperation $uninstaller 'uninstall.log'
    if ((Test-Path -LiteralPath (Join-Path $installed 'Pinora.exe')) -or
        (Test-Path -LiteralPath $uninstaller) -or !(Test-Path -LiteralPath $unowned)) {
        throw 'Uninstall did not remove the app and preserve the unrelated file.'
    }
    Write-Host 'Uninstall removed its payload and preserved the unowned file.'
} finally {
    try {
        if (Test-Path -LiteralPath $uninstaller) {
            Invoke-InnoOperation $uninstaller 'cleanup.log'
        }

        Remove-Item -LiteralPath $scratch.FullName -Recurse -Force
    } catch {
        Write-Warning "Smoke test cleanup failed: $($_.Exception.Message)"
    } finally {
        Pop-Location
    }
}
