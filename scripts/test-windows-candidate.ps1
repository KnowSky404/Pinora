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

    $setup = (Resolve-Path -LiteralPath (Join-Path $candidate "Pinora-$version-windows-x64-setup.exe")).Path
    Invoke-SmokeProcess $setup @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/SP-', ('/DIR="{0}"' -f $installed))
    python scripts/distribution.py verify-installed $publish $installed
    Invoke-SmokeProcess (Join-Path $installed 'Pinora.exe') @('--startup-smoke-test')

    # Exercise uninstaller ownership against a file created after setup.
    $unowned = Join-Path $installed 'keep-for-uninstall-test.txt'
    Set-Content -LiteralPath $unowned -Value 'The uninstaller must preserve this file.'
    Invoke-SmokeProcess $uninstaller @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART')
    if ((Test-Path -LiteralPath (Join-Path $installed 'Pinora.exe')) -or !(Test-Path -LiteralPath $unowned)) {
        throw 'Uninstall did not remove the app and preserve the unrelated file.'
    }
} finally {
    if (Test-Path -LiteralPath $uninstaller) {
        Invoke-SmokeProcess $uninstaller @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART')
    }
    Remove-Item -LiteralPath $scratch.FullName -Recurse -Force
    Pop-Location
}
