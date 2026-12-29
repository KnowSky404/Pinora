[CmdletBinding(DefaultParameterSetName = 'Native7')]
param(
    [Parameter(ParameterSetName = 'Native7')][string]$Native7Directory,
    [Parameter(ParameterSetName = 'Native8')][string]$Native8Directory,
    [Parameter(ParameterSetName = 'Native9')][string]$Native9Directory
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$baseline = if ($Native9Directory) {
    @{
        Directory = $Native9Directory
        Version = '0.8.0-native.9'
        setup = 'd82946c5684bd23ee9537130e688c637df9ba43f53c84912c4c3f9fa8189cd54'
        'setup-lite' = 'e951b708e1da2afcd8f1252df2a07ad9b57eba8849f8ed9132beaace7c0188b0'
    }
} elseif ($Native8Directory) {
    @{
        Directory = $Native8Directory
        Version = '0.8.0-native.8'
        setup = 'c797e701eb3d1cd309c0b35a4d92941a3deb0a532e3428117a669141ac8983db'
        'setup-lite' = '86ed284b9cabbe7e407c845b7a05d3a6e58e01cd922968a39cbf3a5fe954eedf'
    }
} elseif ($Native7Directory) {
    @{
        Directory = $Native7Directory
        Version = '0.8.0-native.7'
        setup = 'e9c5739f36b7ad0012ecd0bb58148fb927ab953ca73e03724639b784e29b8dda'
        'setup-lite' = '58775430a17a65843fae2ecf6ed2ba627c44e303a4865eaf81c307024c7264dd'
    }
}
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$version = python (Join-Path $root 'scripts/distribution.py') version
if ($LASTEXITCODE -ne 0) { throw 'Invalid app version.' }
$preview = $version -cmatch '-(alpha|beta)\.[0-9]+$'
if ($preview -and $baseline) { throw 'Legacy Native upgrade baselines are for RC or stable candidates only.' }
$main = @{
    Name = 'Pinora'
    Key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{C904CA8C-9F4D-4EF4-81BE-33BF7BA557F2}_is1'
    Mutex = 'Local\KnowSky404.Pinora.Native'
    Guard = 'Local\com.knowsky404.pinora.setup'
}
$early = @{
    Name = 'Pinora Preview'
    Key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{BAA57EBF-3B89-4B2A-9670-111C0DCF70CF}_is1'
    Mutex = 'Local\KnowSky404.Pinora.Native.Preview'
    Guard = 'Local\com.knowsky404.pinora.preview.setup'
}
$channel = if ($preview) { $early } else { $main }
$other = if ($preview) { $main } else { $early }
$installKey = $channel.Key
$programs = [Environment]::GetFolderPath('Programs')
$shortcut = Join-Path $programs "$($channel.Name).lnk"
$otherShortcut = Join-Path $programs "$($other.Name).lnk"
foreach ($path in @($installKey, $other.Key, $shortcut, $otherShortcut, (Join-Path $programs 'Pinora Native.lnk'))) {
    if (Test-Path -LiteralPath $path) { throw 'Use a clean runner or VM for installer smoke testing.' }
}
# SUBST /D removes whatever currently owns the letter. Remove only our exact target instead.
Add-Type -Namespace PinoraSmoke -Name DosDevice -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
public static extern bool DefineDosDevice(uint flags, string name, string target);
'@

$scratch = New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) "Pinora smoke $([guid]::NewGuid())")
$uninstaller = $null
$otherParent = Join-Path $scratch.FullName 'registered'
$otherDirectory = Join-Path $otherParent 'other channel'
$directLink = Join-Path $scratch.FullName 'linked destination'
$parentLink = Join-Path $scratch.FullName 'linked parent'
$otherMarker = Join-Path $otherDirectory 'keep.txt'
$otherReceiptCreated = $false
$otherMutex = $otherGuard = $null

function Assert-OtherChannelUnchanged {
    if ((Get-ItemPropertyValue -LiteralPath $other.Key -Name InstallLocation) -cne "$otherDirectory\" -or
        (Get-ItemPropertyValue -LiteralPath $other.Key -Name DisplayName) -cne $other.Name -or
        (Get-Content -LiteralPath $otherMarker -Raw).TrimEnd() -cne 'other channel' -or
        @(Get-ChildItem -LiteralPath $otherDirectory -Force).Count -ne 1 -or
        (Test-Path -LiteralPath $otherShortcut)) {
        throw 'Setup changed the other channel.'
    }
}

function Invoke-SmokeProcess([string]$Executable, [string[]]$Arguments, [int]$ExpectedExitCode = 0) {
    $process = Start-Process -FilePath $Executable -ArgumentList $Arguments -PassThru
    if (!$process.WaitForExit(120000)) {
        Stop-Process -Id $process.Id -Force
        throw "Smoke process timed out: $Executable"
    }

    if ($process.ExitCode -ne $ExpectedExitCode) { throw "Smoke process exited $($process.ExitCode): $Executable" }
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

function Assert-InstallSummary([string]$LogName, [string]$Mode, [string]$Target) {
    $summary = Select-String -LiteralPath (Join-Path $scratch.FullName $LogName) -SimpleMatch 'Pinora setup: '
    if (!$summary -or $summary.Line -notmatch $Mode -or !$summary.Line.EndsWith($Target)) {
        throw "Expected installation mode $Mode and target $Target in $LogName."
    }
}

Push-Location $root
try {
    $source = git rev-parse HEAD
    $candidate = 'artifacts/windows-x64'
    $publish = 'artifacts/publish'
    $litePublish = 'artifacts/publish-lite'
    python scripts/distribution.py verify $candidate --publish $publish --commit $source
    python scripts/distribution.py verify-lite $litePublish --commit $source
    # Simulate a damaged sibling installation. Its executable is missing but its registration still owns the folder.
    New-Item -ItemType Directory -Path $otherDirectory | Out-Null
    Set-Content -LiteralPath $otherMarker -Value 'other channel'
    New-Item -ItemType Junction -Path $directLink -Target $otherDirectory | Out-Null
    New-Item -ItemType Junction -Path $parentLink -Target $otherParent | Out-Null
    # A fresh user profile may not have an Uninstall parent key yet.
    [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey('Software\Microsoft\Windows\CurrentVersion\Uninstall').Dispose()
    New-Item -Path $other.Key | Out-Null
    $otherReceiptCreated = $true
    New-ItemProperty -LiteralPath $other.Key -Name InstallLocation -Value "$otherDirectory\" | Out-Null
    New-ItemProperty -LiteralPath $other.Key -Name DisplayName -Value $other.Name | Out-Null
    $otherMutex = [Threading.Mutex]::new($false, $other.Mutex)
    $otherGuard = [Threading.Mutex]::new($false, $other.Guard)
    $portable = Join-Path $scratch.FullName 'portable'
    Expand-Archive -LiteralPath (Join-Path $candidate "Pinora-$version-windows-x64-portable.zip") -DestinationPath $portable
    $guard = [Threading.Mutex]::new($false, $channel.Guard)
    try {
        Invoke-SmokeProcess (Join-Path $portable 'Pinora.exe') @('--startup-smoke-test') -ExpectedExitCode 4
    } finally { $guard.Dispose() }
    Invoke-SmokeProcess (Join-Path $portable 'Pinora.exe') @('--startup-smoke-test')
    Write-Host 'Portable process startup and shutdown passed.'

    $liteSetup = (Resolve-Path -LiteralPath (Join-Path $candidate "Pinora-$version-windows-x64-setup-lite.exe")).Path
    $editions = @(
        @{ Name = 'self-contained'; Suffix = 'setup'; Payload = $publish },
        @{ Name = 'lightweight'; Suffix = 'setup-lite'; Payload = $litePublish }
    )
    foreach ($edition in $editions) {
        $name = $edition.Name
        # A shared name prefix alone does not make a sibling a child.
        $installed = "$otherDirectory-$name"
        $installArguments = @('/SP-', ('/DIR="{0}"' -f $installed))
        $setup = (Resolve-Path -LiteralPath (Join-Path $candidate "Pinora-$version-windows-x64-$($edition.Suffix).exe")).Path
        $uninstaller = Join-Path $otherDirectory 'unins000.exe'
        # Reverse direction: an older installation registered a junction, and setup targets the real folder.
        Set-ItemProperty -LiteralPath $other.Key -Name InstallLocation -Value "$directLink\"
        try {
            Invoke-InnoOperation $setup "$name-linked-registration.log" @('/SP-', ('/DIR="{0}"' -f $otherDirectory)) -ExpectedExitCode 7
        } finally {
            Set-ItemProperty -LiteralPath $other.Key -Name InstallLocation -Value "$otherDirectory\"
        }
        if ((Test-Path -LiteralPath $installKey) -or (Test-Path -LiteralPath $shortcut)) {
            throw 'Setup registered an installation over a linked folder.'
        }
        Assert-OtherChannelUnchanged

        $blocked = [ordered]@{
            child = Join-Path $otherDirectory 'new child'
            parent = $otherParent
            same = $otherDirectory
            junction = $directLink
            'parent-junction' = Join-Path $parentLink 'other channel'
            'new-child-under-junction' = Join-Path $directLink 'new child'
        }
        $short = (New-Object -ComObject Scripting.FileSystemObject).GetFolder($otherDirectory).ShortPath
        if ($short -and $short -ne $otherDirectory) {
            $blocked['short-child'] = Join-Path $short 'new child'
        }
        foreach ($attempt in $blocked.GetEnumerator()) {
            Write-Host "$name must reject other-channel overlap: $($attempt.Key)"
            # If setup unexpectedly succeeds, clean up that installation in finally.
            $uninstaller = Join-Path $attempt.Value 'unins000.exe'
            Invoke-InnoOperation $setup "$name-$($attempt.Key).log" @('/SP-', ('/DIR="{0}"' -f $attempt.Value)) -ExpectedExitCode 7
            if ((Test-Path -LiteralPath $installKey) -or (Test-Path -LiteralPath $shortcut) -or
                (Test-Path -LiteralPath (Join-Path $attempt.Value 'Pinora.exe'))) {
                throw 'Rejected setup left installation artifacts.'
            }
            Assert-OtherChannelUnchanged
        }

        $used = [Environment]::GetLogicalDrives()
        $drive = 'Z'..'D' | Where-Object { "${_}:\" -notin $used } | Select-Object -First 1
        if (!$drive) { throw 'No free drive for the SUBST isolation test.' }
        $device = "${drive}:"
        $uninstaller = Join-Path $otherDirectory 'new child\unins000.exe'
        & "$env:SystemRoot\System32\subst.exe" $device $otherDirectory
        if ($LASTEXITCODE -ne 0) { throw 'Could not create the test drive.' }
        try {
            if ([IO.File]::ReadAllText("$device\keep.txt").TrimEnd() -cne 'other channel') { throw 'Incorrect SUBST target.' }
            Invoke-InnoOperation $setup "$name-subst.log" @('/SP-', ('/DIR="{0}\new child"' -f $device)) -ExpectedExitCode 7
            if ((Test-Path -LiteralPath $installKey) -or (Test-Path -LiteralPath $shortcut)) {
                throw 'Setup registered an installation through a SUBST drive.'
            }
            Assert-OtherChannelUnchanged
        } finally {
            # DDD_REMOVE_DEFINITION | DDD_EXACT_MATCH_ON_REMOVE
            if (![PinoraSmoke.DosDevice]::DefineDosDevice(6, $device, $otherDirectory)) {
                throw 'Could not remove the exact test drive mapping.'
            }
        }

        $uninstaller = Join-Path $installed 'unins000.exe'
        # A registration still owns a missing folder. Invalid values block any destination.
        $registrations = @{
            'missing-folder' = "$installed\removed\"
            'linked-sibling' = "$directLink\"
            relative = 'relative'
            empty = ''
            missing = $null
        }
        foreach ($registration in $registrations.GetEnumerator()) {
            if ($null -eq $registration.Value) {
                Remove-ItemProperty -LiteralPath $other.Key -Name InstallLocation
            } else {
                Set-ItemProperty -LiteralPath $other.Key -Name InstallLocation -Value $registration.Value
            }
            try {
                Invoke-InnoOperation $setup "$name-$($registration.Key)-registration.log" $installArguments -ExpectedExitCode 7
            } finally {
                Set-ItemProperty -LiteralPath $other.Key -Name InstallLocation -Value "$otherDirectory\"
            }
            if ((Test-Path -LiteralPath $installKey) -or (Test-Path -LiteralPath $shortcut) -or
                (Test-Path -LiteralPath $installed)) {
                throw 'Rejected setup modified the destination or registered the app.'
            }
            Assert-OtherChannelUnchanged
        }
        $unowned = Join-Path $installed 'keep-for-uninstall-test.txt'
        $marker = 'Preserve this file across upgrade and uninstall.'
        if ($baseline) {
            $previous = Join-Path $baseline.Directory "Pinora-$($baseline.Version)-windows-x64-$($edition.Suffix).exe"
            if ((Get-FileHash -LiteralPath $previous -Algorithm SHA256).Hash -ne $baseline[$edition.Suffix]) {
                throw 'Unexpected previous installer hash.'
            }
            Invoke-InnoOperation $previous "$name-baseline.log" $installArguments
            Invoke-SmokeProcess (Join-Path $installed 'Pinora.exe') @('--startup-smoke-test')
            if ((Get-ItemPropertyValue -LiteralPath $installKey -Name DisplayVersion) -ne $baseline.Version) {
                throw 'Unexpected baseline registration.'
            }
            Set-Content -LiteralPath $unowned -Value $marker
        }
        if ($baseline) {
            Invoke-InnoOperation $setup "$name-install.log" @('/SP-')
            Assert-InstallSummary "$name-install.log" ([regex]::Escape($baseline.Version)) $version
        } else {
            Invoke-InnoOperation $setup "$name-install.log" $installArguments
            Assert-InstallSummary "$name-install.log" 'New installation|全新安装' $version
        }
        if ((Get-ItemPropertyValue -LiteralPath $installKey -Name DisplayName) -cne $channel.Name -or
            (Get-Item -LiteralPath (Join-Path $installed 'Pinora.exe')).VersionInfo.ProductName -cne $channel.Name) {
            throw 'Unexpected Pinora display name or installation location.'
        }
        Assert-OtherChannelUnchanged
        if (!(Test-Path -LiteralPath $shortcut) -or
            ($baseline -and (Test-Path -LiteralPath (Join-Path $programs 'Pinora Native.lnk')))) {
            throw 'Start menu shortcut migration failed.'
        }
        Invoke-InnoOperation $setup "$name-redirect.log" @('/SP-', ('/DIR="{0}-other"' -f $installed)) -ExpectedExitCode 7
        $mutex = [Threading.Mutex]::new($false, $channel.Mutex)
        try {
            Invoke-InnoOperation $setup "$name-busy.log" $installArguments -ExpectedExitCode 7
        } finally { $mutex.Dispose() }
        Write-Host "$name refused a parallel installation and a silent upgrade while busy."
        if ((Get-ItemPropertyValue -LiteralPath $installKey -Name DisplayVersion) -ne $version) {
            throw 'Setup registered the wrong version.'
        }
        if ($baseline) {
            if ((Get-Content -LiteralPath $unowned -Raw).TrimEnd() -cne $marker) {
                throw 'Upgrade modified an unrelated file.'
            }
            Write-Host "$name upgraded from $($baseline.Version) to $version"
            # The payload verifier intentionally rejects every unexpected file.
            $savedMarker = Join-Path $scratch.FullName "$name-marker.txt"
            Move-Item -LiteralPath $unowned -Destination $savedMarker
        }

        if ($name -eq 'self-contained') {
            # PrepareToInstall returns exit code 7 when it rejects a flavor switch.
            Invoke-InnoOperation $liteSetup 'switch.log' $installArguments -ExpectedExitCode 7
            $reason = "Uninstall the self-contained edition of $($channel.Name) before installing the lightweight edition."
            if (!(Select-String -LiteralPath (Join-Path $scratch.FullName 'switch.log') -SimpleMatch $reason)) {
                throw 'Expected the lightweight installer to report a blocked flavor switch.'
            }
            Write-Host 'Lightweight setup rejected installing over the self-contained edition.'
        }

        python scripts/distribution.py verify-installed $edition.Payload $installed
        Invoke-SmokeProcess (Join-Path $installed 'Pinora.exe') @('--startup-smoke-test')
        Write-Host "$name payload matched published files and the app started and exited."

        # Verify the first installation independently before a reinstall could repair it.
        Invoke-InnoOperation $setup "$name-reinstall.log" @('/SP-')
        Assert-InstallSummary "$name-reinstall.log" 'Reinstall the same version|同版本覆盖安装' $version
        python scripts/distribution.py verify-installed $edition.Payload $installed
        Invoke-SmokeProcess (Join-Path $installed 'Pinora.exe') @('--startup-smoke-test')
        Write-Host "$name installation summary and same-version reinstall passed."
        Assert-OtherChannelUnchanged

        # A missing key for the other channel must allow maintenance, unlike a missing InstallLocation.
        $hidden = [guid]::NewGuid().ToString()
        Rename-Item -LiteralPath $other.Key -NewName $hidden
        $otherReceiptCreated = $false
        try {
            if (Test-Path -LiteralPath $other.Key) { throw 'Expected no other-channel registration.' }
            Invoke-InnoOperation $setup "$name-standalone.log" @('/SP-')
            Assert-InstallSummary "$name-standalone.log" 'Reinstall the same version|同版本覆盖安装' $version
        } finally {
            Rename-Item -LiteralPath (Join-Path (Split-Path $other.Key) $hidden) -NewName (Split-Path $other.Key -Leaf)
            $otherReceiptCreated = $true
        }
        Assert-OtherChannelUnchanged

        if ($baseline) {
            Move-Item -LiteralPath $savedMarker -Destination $unowned
        } else {
            Set-Content -LiteralPath $unowned -Value $marker
        }
        # A changed registration must also stop the uninstaller before it removes files.
        Set-ItemProperty -LiteralPath $other.Key -Name InstallLocation -Value "$installed\new child\"
        try {
            Invoke-InnoOperation $uninstaller "$name-overlap-uninstall.log" -ExpectedExitCode 1
        } finally {
            Set-ItemProperty -LiteralPath $other.Key -Name InstallLocation -Value "$otherDirectory\"
        }
        if (!(Test-Path -LiteralPath $installKey) -or !(Test-Path -LiteralPath $shortcut) -or
            !(Test-Path -LiteralPath (Join-Path $installed 'Pinora.exe'))) {
            throw 'Rejected uninstall removed part of the current channel.'
        }
        Assert-OtherChannelUnchanged
        Invoke-InnoOperation $uninstaller "$name-uninstall.log"
        if ((Test-Path -LiteralPath $installKey) -or (Test-Path -LiteralPath $shortcut) -or
            (Test-Path -LiteralPath (Join-Path $installed 'Pinora.exe')) -or
            (Test-Path -LiteralPath $uninstaller) -or (Get-Content -LiteralPath $unowned -Raw).TrimEnd() -cne $marker) {
            throw "$name uninstall did not remove the app and preserve the unrelated file."
        }
        Assert-OtherChannelUnchanged
        Write-Host "$name uninstall removed its payload and preserved the unowned file and other channel."
    }
} finally {
    try {
        if ($uninstaller -and (Test-Path -LiteralPath $uninstaller)) {
            Invoke-InnoOperation $uninstaller 'cleanup.log'
        }

        # Remove only the links before cleaning the scratch tree. Never recurse through a junction.
        foreach ($link in @($directLink, $parentLink)) {
            if (Test-Path -LiteralPath $link) { [IO.Directory]::Delete($link) }
        }
        Remove-Item -LiteralPath $scratch.FullName -Recurse -Force
    } catch {
        Write-Warning "Smoke test cleanup failed: $($_.Exception.Message)"
    } finally {
        Pop-Location
        if ($otherMutex) { $otherMutex.Dispose() }
        if ($otherGuard) { $otherGuard.Dispose() }
        if ($otherReceiptCreated -and (Test-Path -LiteralPath $other.Key)) {
            $receipt = Get-Item -LiteralPath $other.Key
            if ($receipt.SubKeyCount -eq 0 -and ($receipt.ValueCount -eq 0 -or
                ($receipt.ValueCount -le 2 -and $receipt.GetValue('InstallLocation') -ceq "$otherDirectory\"))) {
                Remove-Item -LiteralPath $other.Key
            } else {
                throw 'Unexpected other-channel registration. Refusing to remove it.'
            }
        }
    }
}
