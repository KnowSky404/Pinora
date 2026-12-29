#Requires -Version 7.2
[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if (!$IsWindows -or ![Environment]::Is64BitProcess -or $env:RUNNER_OS -cne 'Windows' -or
    $env:RUNNER_ARCH -cne 'X64' -or $env:GITHUB_ACTIONS -cne 'true' -or
    $env:PINORA_RUNNER_ENVIRONMENT -cne 'github-hosted' -or $env:GITHUB_REPOSITORY -ne 'KnowSky404/Pinora' -or
    $env:GITHUB_EVENT_NAME -cne 'workflow_dispatch' -or $env:GITHUB_REF -cne 'refs/heads/main' -or
    $env:GH_TOKEN -or $env:GITHUB_TOKEN) {
    throw 'Run only in the token-free manual main job on a fresh GitHub-hosted Windows x64 runner.'
}

$root = Join-Path $env:RUNNER_TEMP 'pinora-channel-pair'
$programs = [Environment]::GetFolderPath('Programs')
$local = [Environment]::GetFolderPath('LocalApplicationData')
$registry = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall'
$props = [xml](Get-Content -LiteralPath (Join-Path $PSScriptRoot '../apps/windows/Directory.Build.props') -Raw)
$runtime = $props.Project.PropertyGroup.PinoraRuntimeVersion
$shell = New-Object -ComObject WScript.Shell

function Assert-PlainPath([string]$Path) {
    while ($Path) {
        if ([IO.File]::GetAttributes($Path) -band [IO.FileAttributes]::ReparsePoint) {
            throw 'Refusing a linked path in the channel test.'
        }
        $Path = [IO.Path]::GetDirectoryName($Path)
    }
}

# C1 already verified source, ancestry and artifact manifests. Only accept its fixed local layout.
$selection = Join-Path $root 'selected.json'
Assert-PlainPath $selection
$packages = Get-Content -LiteralPath $selection -Encoding utf8 -Raw | ConvertFrom-Json -AsHashtable
$upgrade = $packages.Contains('previous_main')
$keys = @('main', 'develop')
if ($upgrade) { $keys += 'previous_main', 'previous_develop' }
if ($packages.Count -ne $keys.Count) { throw 'Expected one complete pair or two complete pairs.' }
foreach ($key in $keys) {
    $item = $packages[$key]
    if (!$item -or $item.version -isnot [string] -or $item.commit -isnot [string] -or
        $item.version -cnotmatch '\A[0-9]+\.[0-9]+\.[0-9]+(?:-(?:rc|alpha|beta)\.[0-9]+)?\z' -or
        $item.commit -cnotmatch '\A[0-9a-f]{40}\z') { throw "Invalid selected identity for $key." }
    foreach ($field in 'manifest', 'setup', 'lite') {
        if ($item[$field] -isnot [string] -or $item[$field] -cnotmatch '\A[0-9a-f]{64}\z') {
            throw "Invalid selected digest for $key."
        }
    }
}
if ($upgrade) {
    foreach ($channel in 'main', 'develop') {
        if ([semver]$packages["previous_$channel"].version -ge [semver]$packages[$channel].version) {
            throw "Expected an earlier version of $channel for the upgrade."
        }
    }
}

function New-Channel([string]$Channel, [string]$Edition, [bool]$Custom) {
    $preview = $Channel -eq 'develop'
    $product = $preview ? 'Pinora Preview' : 'Pinora'
    $modelId = $preview ? 'com.knowsky404.pinora.preview' : 'com.knowsky404.pinora'
    $id = $preview ? '{BAA57EBF-3B89-4B2A-9670-111C0DCF70CF}' : '{C904CA8C-9F4D-4EF4-81BE-33BF7BA557F2}'
    $default = Join-Path $local "Programs\$modelId"
    $sibling = Join-Path $root "Install $product"
    $directory = $Custom ? $sibling : $default
    return @{
        Channel = $Channel; Product = $product; Edition = $Edition
        Key = Join-Path $registry "${id}_is1"
        Shortcut = Join-Path $programs "$product.lnk"
        Directory = $directory; Custom = $Custom; Unused = ($Custom ? $default : $sibling)
        App = Join-Path $directory 'Pinora.exe'
        Uninstaller = Join-Path $directory 'unins000.exe'
        Marker = Join-Path $directory 'pinora-channel-test.txt'
        Nonce = [guid]::NewGuid().ToString('N')
        Package = $null; Snapshot = $null
    }
}

function Assert-Absent($State) {
    $allUsers = Join-Path ([Environment]::GetFolderPath('CommonPrograms')) "$($State.Product).lnk"
    foreach ($path in $State.Directory, $State.Unused, $State.Key, $State.Shortcut, $allUsers, $State.Key.Replace('HKCU:', 'HKLM:')) {
        if (Test-Path -LiteralPath $path) { throw "Expected no installation of $($State.Product)." }
    }
}

function Assert-Marker($State) {
    Assert-PlainPath $State.Marker
    if ([IO.File]::ReadAllText($State.Marker) -cne $State.Nonce) { throw 'The unrelated file changed.' }
}

function Assert-Installed($State) {
    $item = $State.Package
    Assert-Marker $State
    Assert-PlainPath $State.App
    Assert-PlainPath $State.Uninstaller
    Assert-PlainPath $State.Shortcut
    $record = Get-ItemProperty -LiteralPath $State.Key
    $link = $shell.CreateShortcut($State.Shortcut)
    $info = (Get-Item -LiteralPath $State.App).VersionInfo
    if (![IO.File]::Exists($State.Uninstaller) -or $record.DisplayName -cne $State.Product -or
        $record.DisplayVersion -cne $item.version -or
        $record.InstallLocation.TrimEnd('\') -ne $State.Directory -or
        $link.TargetPath -ne $State.App -or $link.Arguments -or
        $info.ProductName -cne $State.Product -or $info.ProductVersion -cne "$($item.version)+$($item.commit)" -or
        (Test-Path -LiteralPath $State.Unused)) { throw "Incorrect $($State.Product) installation identity." }

    $metadata = Join-Path $State.Directory 'build-info.json'
    Assert-PlainPath $metadata
    $build = Get-Content -LiteralPath $metadata -Raw -Encoding utf8 | ConvertFrom-Json -AsHashtable
    $lite = $State.Edition -eq 'lite'
    $bundled = Test-Path -LiteralPath (Join-Path $State.Directory 'coreclr.dll') -PathType Leaf
    if ($build.version -cne $item.version -or $build.commit -cne $item.commit -or $build.rid -cne 'win-x64' -or
        $bundled -eq $lite -or ($lite -and ($build.deployment -cne 'framework-dependent' -or $build.runtime -ne '10.0.0')) -or
        (!$lite -and ($build.Contains('deployment') -or $build.runtime -ne $runtime))) {
        throw "Incorrect $($State.Product) build or deployment mode."
    }

    # Compare the complete file set, including the uninstall program and its data, across peer operations.
    $files = Get-ChildItem -LiteralPath $State.Directory -Recurse -Force | Sort-Object FullName
    $snapshot = foreach ($file in $files) {
        if ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Unexpected link in installation.' }
        if (!$file.PSIsContainer) { $file.FullName + ':' + (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash }
    }
    $digest = ($snapshot + $record.UninstallString) -join "`n"
    if ($State.Snapshot -and $State.Snapshot -cne $digest) { throw "Unexpected change to $($State.Product) files." }
    $State.Snapshot = $digest
}

function Invoke-Inno([string]$File, [string[]]$Options = @()) {
    # Wait for the uninstaller clone as well. On any failure let the disposable runner be destroyed.
    $arguments = @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART') + $Options
    $process = Start-Process -FilePath $File -ArgumentList $arguments -PassThru -Wait
    if ($process.ExitCode -ne 0) { throw "Installer operation exited $($process.ExitCode)." }
}

function Invoke-Startup($State) {
    $process = Start-Process -FilePath $State.App -ArgumentList '--startup-smoke-test' -PassThru
    if (!$process.WaitForExit(120000) -or $process.ExitCode -ne 0) { throw "$($State.Product) startup failed." }
}

function Install-Channel($State, [bool]$First) {
    $key = $State.Channel
    if ($First -and $upgrade) { $key = "previous_$key" }
    $item = $packages[$key]
    $suffix = $State.Edition -eq 'lite' ? 'setup-lite' : 'setup'
    $file = Join-Path $root "$key\Pinora-$($item.version)-windows-x64-$suffix.exe"
    $options = @('/SP-')
    if ($First -and $State.Custom) { $options += '/DIR="{0}"' -f $State.Directory }
    Assert-PlainPath $file
    if ((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $item[$State.Edition]) {
        throw "Installer digest mismatch for $key."
    }
    Invoke-Inno $file $options
    if ($First) {
        Assert-PlainPath $State.Directory
        New-Item -ItemType File -Path $State.Marker -Value $State.Nonce | Out-Null
    }
    $State.Package = $item
    $State.Snapshot = $null
    Assert-Installed $State
    Invoke-Startup $State
    Write-Host "$($State.Product) $($item.version) $suffix verified and started."
}

function Uninstall-Channel($State) {
    Assert-Installed $State
    Invoke-Inno $State.Uninstaller
    Assert-Marker $State
    if ((Test-Path -LiteralPath $State.Key) -or (Test-Path -LiteralPath $State.Shortcut) -or
        @(Get-ChildItem -LiteralPath $State.Directory -Force).Count -ne 1) {
        throw "Incomplete uninstall of $($State.Product)."
    }
    [IO.File]::Delete($State.Marker)
    [IO.Directory]::Delete($State.Directory, $false)
    Assert-Absent $State
}

if ([Diagnostics.Process]::GetProcessesByName('Pinora').Count -or
    (Test-Path -LiteralPath (Join-Path $programs 'Pinora Native.lnk')) -or
    (Test-Path -LiteralPath (Join-Path $local 'Pinora Native')) -or
    (Test-Path -LiteralPath (Join-Path $local 'Pinora Native Preview'))) {
    throw 'Use a clean runner without an existing Pinora installation or data.'
}

$mode = $upgrade ? 'upgrade' : 'same-version reinstall'
foreach ($first in 'main', 'develop') {
    foreach ($remove in 'main', 'develop') {
        $custom = $first -ne $remove
        $second = $first -eq 'main' ? 'develop' : 'main'
        $keep = $remove -eq 'main' ? 'develop' : 'main'
        # Both channels get each edition in each layout. Never switch editions in place.
        $pair = @{}
        $pair[$first] = New-Channel $first 'setup' $custom
        $pair[$second] = New-Channel $second 'lite' $custom
        Write-Host "DEV $mode. Install $first then $second (lite), uninstall $remove first, custom=$custom."
        Assert-Absent $pair.main
        Assert-Absent $pair.develop
        Install-Channel $pair[$first] $true
        Assert-Absent $pair[$second]
        Install-Channel $pair[$second] $true
        Assert-Installed $pair[$first]
        Install-Channel $pair[$first] $false
        Assert-Installed $pair[$second]
        Install-Channel $pair[$second] $false
        Assert-Installed $pair[$first]
        Uninstall-Channel $pair[$remove]
        Assert-Installed $pair[$keep]
        Invoke-Startup $pair[$keep]
        Uninstall-Channel $pair[$keep]
        Assert-Absent $pair[$remove]
    }
}
