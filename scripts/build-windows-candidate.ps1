[CmdletBinding()]
param([Parameter(Mandatory)][string]$Compiler)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$compilerPath = (Resolve-Path -LiteralPath $Compiler).Path
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path

function Publish-Pinora([string]$Destination, [string]$SelfContained, [string[]]$Options = @()) {
    dotnet publish $app -c Release -r win-x64 --self-contained $SelfContained -o $Destination `
        -p:RestoreLockedMode=true -p:PublishSingleFile=false -p:PublishTrimmed=false -p:PublishAot=false `
        "-p:SourceRevisionId=$source" @Options

    $executable = Get-Item -LiteralPath (Join-Path $Destination 'Pinora.exe')
    if ($executable.VersionInfo.ProductVersion -cne "$version+$source" -or
        $executable.VersionInfo.ProductName -cne $product) {
        throw 'Published app does not match the source version and installation channel.'
    }

    Copy-Item -LiteralPath LICENSE, COPYRIGHT -Destination $Destination
    New-Item -ItemType Directory -Path (Join-Path $Destination 'licenses') | Out-Null
}

function Build-Installer([string]$Payload, [string]$Suffix, [string[]]$Defines = @()) {
    if ($preview) { $Defines += '/DPinoraPreview=1' }
    & $compilerPath /Q "/DAppVersion=$version" "/DNumericVersion=$numericVersion" "/DPayloadDir=$Payload" `
        "/DOutputDir=$candidate" @Defines 'apps/windows/packaging/Pinora.iss'
    $setup = Get-Item -LiteralPath (Join-Path $candidate "Pinora-$version-windows-x64-$Suffix.exe")

    # Inno fills fixed-length version resource strings and leaves trailing spaces.
    $setupVersion = $setup.VersionInfo
    if (($setupVersion.ProductName ?? '').TrimEnd() -cne $product) {
        throw 'Setup product name does not match the installation channel.'
    }
    $setupProductVersion = ($setupVersion.ProductVersion ?? '').TrimEnd()
    $setupNumericVersion = '{0}.{1}.{2}.{3}' -f $setupVersion.ProductMajorPart, $setupVersion.ProductMinorPart,
        $setupVersion.ProductBuildPart, $setupVersion.ProductPrivatePart
    if ($setupProductVersion -cne $version -or $setupNumericVersion -ne $numericVersion) {
        throw "Setup version mismatch: expected '$version' ($numericVersion), found '$setupProductVersion' ($setupNumericVersion)."
    }
}

Push-Location $root
try {
    $source = git rev-parse HEAD
    if (git status --porcelain) { throw 'Build candidates from a clean committed checkout.' }
    $app = 'apps/windows/src/Pinora.App/Pinora.App.csproj'
    [xml]$props = Get-Content -LiteralPath 'apps/windows/Directory.Build.props'
    $version = python scripts/distribution.py version
    if ($LASTEXITCODE -ne 0) { throw 'Invalid app version.' }
    $preview = $version -cmatch '-(alpha|beta)\.[0-9]+$'
    $product = if ($preview) { 'Pinora Preview' } else { 'Pinora' }
    $runtime = $props.Project.PropertyGroup.PinoraRuntimeVersion
    $numericVersion = ($version -split '-', 2)[0] + '.0'

    $artifactRoot = Join-Path $root 'artifacts'
    $publish = Join-Path $artifactRoot 'publish'
    $lite = Join-Path $artifactRoot 'publish-lite'
    $candidate = Join-Path $artifactRoot 'windows-x64'
    New-Item -ItemType Directory -Path $publish, $lite, $candidate | Out-Null

    Publish-Pinora $publish 'true'
    $packages = (dotnet msbuild $app -nologo -getProperty:NuGetPackageRoot).Trim()
    $licenses = Join-Path $publish 'licenses'
    $netcore = Join-Path $packages "microsoft.netcore.app.runtime.win-x64/$runtime"
    $desktop = Join-Path $packages "microsoft.windowsdesktop.app.runtime.win-x64/$runtime"
    Copy-Item -LiteralPath (Join-Path $netcore 'LICENSE.TXT') -Destination (Join-Path $licenses 'netcore-LICENSE.txt')
    Copy-Item -LiteralPath (Join-Path $netcore 'THIRD-PARTY-NOTICES.TXT') -Destination (Join-Path $licenses 'netcore-THIRD-PARTY-NOTICES.txt')
    Copy-Item -LiteralPath (Join-Path $desktop 'LICENSE') -Destination (Join-Path $licenses 'windowsdesktop-LICENSE.txt')
    Copy-Item -Path 'licenses/*' -Destination $licenses

    @{version=$version; commit=$source; runtime=$runtime; rid='win-x64'} |
        ConvertTo-Json -Compress | Set-Content -LiteralPath (Join-Path $publish 'build-info.json') -Encoding utf8NoBOM
    Build-Installer $publish 'setup'

    Publish-Pinora $lite 'false' @('-p:RollForward=LatestPatch')
    Copy-Item -LiteralPath 'licenses/inno-setup-LICENSE.txt' -Destination (Join-Path $lite 'licenses')
    @{version=$version; commit=$source; runtime='10.0.0'; rid='win-x64'; deployment='framework-dependent'} |
        ConvertTo-Json -Compress | Set-Content -LiteralPath (Join-Path $lite 'build-info.json') -Encoding utf8NoBOM
    python scripts/distribution.py verify-lite $lite --commit $source
    Build-Installer $lite 'setup-lite' @('/DLiteInstaller=1')

    python scripts/distribution.py prepare $candidate --publish $publish --commit $source
    python scripts/distribution.py verify $candidate --publish $publish --commit $source

    Get-ChildItem -LiteralPath $candidate -File | Sort-Object Name |
        ForEach-Object { Write-Host "$($_.Name): $($_.Length) bytes" }
} finally {
    Pop-Location
}
