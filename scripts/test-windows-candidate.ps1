[CmdletBinding()]
param([string]$Native7Directory)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$installKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{C904CA8C-9F4D-4EF4-81BE-33BF7BA557F2}_is1'
if (Test-Path -LiteralPath $installKey) { throw 'Use a clean runner or VM for installer smoke testing.' }
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$scratch = New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) "Pinora smoke $([guid]::NewGuid())")
$uninstaller = $null

function Invoke-SmokeProcess([string]$Executable, [string[]]$Arguments) {
    $process = Start-Process -FilePath $Executable -ArgumentList $Arguments -PassThru
    if (!$process.WaitForExit(120000)) {
        Stop-Process -Id $process.Id -Force
        throw "Smoke process timed out: $Executable"
    }

    if ($process.ExitCode -ne 0) { throw "Smoke process exited $($process.ExitCode): $Executable" }
}

function Invoke-InnoOperation(
    [string]$Executable, [string]$LogName,
    [string[]]$ExtraArguments = @(), [int]$ExpectedExitCode = 0
) {
    $log = Join-Path $scratch.FullName $LogName
    $arguments = @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', ('/LOG="{0}"' -f $log)) + $ExtraArguments

    # Inno's uninstaller launcher exits before its clone finishes deleting the executable.
    $process = Start-Process -FilePath $Executable -ArgumentList $arguments -Wait -PassThru
    if ($process.ExitCode -ne $ExpectedExitCode) {
        if (Test-Path -LiteralPath $log) { Get-Content -LiteralPath $log -Tail 60 }
        throw "Inno process exited $($process.ExitCode), expected ${ExpectedExitCode}: $Executable"
    }
}

Push-Location $root
try {
    $version = python scripts/distribution.py version
    $source = git rev-parse HEAD
    $candidate = 'artifacts/windows-x64'
    $publish = 'artifacts/publish'
    $litePublish = 'artifacts/publish-lite'
    python scripts/distribution.py verify $candidate --publish $publish --commit $source
    python scripts/distribution.py verify-lite $litePublish --commit $source
    $portable = Join-Path $scratch.FullName 'portable'
    Expand-Archive -LiteralPath (Join-Path $candidate "Pinora-$version-windows-x64-portable.zip") -DestinationPath $portable
    Invoke-SmokeProcess (Join-Path $portable 'Pinora.exe') @('--startup-smoke-test')
    Write-Host 'Portable process startup and shutdown passed.'

    $liteSetup = (Resolve-Path -LiteralPath (Join-Path $candidate "Pinora-$version-windows-x64-setup-lite.exe")).Path
    $editions = @(
        @{ Name = 'self-contained'; Suffix = 'setup'; Payload = $publish },
        @{ Name = 'lightweight'; Suffix = 'setup-lite'; Payload = $litePublish }
    )
    foreach ($edition in $editions) {
        $name = $edition.Name
        $installed = Join-Path $scratch.FullName $name
        $uninstaller = Join-Path $installed 'unins000.exe'
        $installArguments = @('/SP-', ('/DIR="{0}"' -f $installed))
        $setup = (Resolve-Path -LiteralPath (Join-Path $candidate "Pinora-$version-windows-x64-$($edition.Suffix).exe")).Path
        if ($Native7Directory) {
            # Use only the two verified public native.7 fixtures, on a clean runner.
            $previous = Join-Path $Native7Directory "Pinora-0.8.0-native.7-windows-x64-$($edition.Suffix).exe"
            $digest = if ($name -eq 'self-contained') {
                'e9c5739f36b7ad0012ecd0bb58148fb927ab953ca73e03724639b784e29b8dda'
            } else {
                '58775430a17a65843fae2ecf6ed2ba627c44e303a4865eaf81c307024c7264dd'
            }
            if ((Get-FileHash -LiteralPath $previous -Algorithm SHA256).Hash -ne $digest) {
                throw 'Unexpected previous installer hash.'
            }
            Invoke-InnoOperation $previous "$name-baseline.log" $installArguments
            Invoke-SmokeProcess (Join-Path $installed 'Pinora.exe') @('--startup-smoke-test')
            if ((Get-ItemPropertyValue -LiteralPath $installKey -Name DisplayVersion) -ne '0.8.0-native.7') {
                throw 'Unexpected baseline registration.'
            }
        }
        Invoke-InnoOperation $setup "$name-install.log" $installArguments
        if ((Get-ItemPropertyValue -LiteralPath $installKey -Name DisplayVersion) -ne $version) {
            throw 'Setup registered the wrong version.'
        }
        if ($Native7Directory) { Write-Host "$name upgraded from native.7 to $version" }

        if ($name -eq 'self-contained') {
            # PrepareToInstall returns exit code 7 when it rejects a flavor switch.
            Invoke-InnoOperation $liteSetup 'switch.log' $installArguments -ExpectedExitCode 7
            $reason = 'Uninstall the self-contained edition of Pinora Native before installing the lightweight edition.'
            if (!(Select-String -LiteralPath (Join-Path $scratch.FullName 'switch.log') -SimpleMatch $reason)) {
                throw 'Expected the lightweight installer to report a blocked flavor switch.'
            }
            Write-Host 'Lightweight setup rejected installing over the self-contained edition.'
        }

        python scripts/distribution.py verify-installed $edition.Payload $installed
        Invoke-SmokeProcess (Join-Path $installed 'Pinora.exe') @('--startup-smoke-test')
        Write-Host "$name payload matched published files and the app started and exited."

        $unowned = Join-Path $installed 'keep-for-uninstall-test.txt'
        Set-Content -LiteralPath $unowned -Value 'The uninstaller must preserve this file.'
        Invoke-InnoOperation $uninstaller "$name-uninstall.log"
        if ((Test-Path -LiteralPath (Join-Path $installed 'Pinora.exe')) -or
            (Test-Path -LiteralPath $uninstaller) -or !(Test-Path -LiteralPath $unowned)) {
            throw "$name uninstall did not remove the app and preserve the unrelated file."
        }
        Write-Host "$name uninstall removed its payload and preserved the unowned file."
    }
} finally {
    try {
        if ($uninstaller -and (Test-Path -LiteralPath $uninstaller)) {
            Invoke-InnoOperation $uninstaller 'cleanup.log'
        }

        Remove-Item -LiteralPath $scratch.FullName -Recurse -Force
    } catch {
        Write-Warning "Smoke test cleanup failed: $($_.Exception.Message)"
    } finally {
        Pop-Location
    }
}
