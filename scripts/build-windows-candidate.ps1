[CmdletBinding()]
param([Parameter(Mandatory)][string]$Compiler)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$compilerPath = (Resolve-Path -LiteralPath $Compiler).Path
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path

Push-Location $root
try {
    $source = git rev-parse HEAD
    if (git status --porcelain) { throw 'Build candidates from a clean committed checkout.' }
    $app = 'apps/windows/src/Pinora.App/Pinora.App.csproj'
    [xml]$props = Get-Content -LiteralPath 'apps/windows/Directory.Build.props'
    $version = $props.Project.PropertyGroup.PinoraVersion
    $runtime = $props.Project.PropertyGroup.PinoraRuntimeVersion
    if ($version -notmatch '^\d+\.\d+\.\d+(-[a-z0-9]+([.-][a-z0-9]+)*)?$') { throw 'Invalid app version.' }
    $numericVersion = ($version -split '-', 2)[0] + '.0'

    $artifactRoot = Join-Path $root 'artifacts'
    $publish = Join-Path $artifactRoot 'publish'
    $candidate = Join-Path $artifactRoot 'windows-x64'
    New-Item -ItemType Directory -Path $publish, $candidate | Out-Null

    dotnet publish $app -c Release -r win-x64 --self-contained true -o $publish `
        -p:RestoreLockedMode=true -p:PublishSingleFile=false -p:PublishTrimmed=false -p:PublishAot=false `
        "-p:SourceRevisionId=$source"
    $executable = Get-Item -LiteralPath (Join-Path $publish 'Pinora.exe')
    if ($executable.VersionInfo.ProductVersion -ne "$version+$source") {
        throw 'Published app ProductVersion does not match the source identity.'
    }

    Copy-Item -LiteralPath LICENSE, COPYRIGHT -Destination $publish
    $packages = (dotnet msbuild $app -nologo -getProperty:NuGetPackageRoot).Trim()
    $licenses = New-Item -ItemType Directory -Path (Join-Path $publish 'licenses')
    $netcore = Join-Path $packages "microsoft.netcore.app.runtime.win-x64/$runtime"
    $desktop = Join-Path $packages "microsoft.windowsdesktop.app.runtime.win-x64/$runtime"
    Copy-Item -LiteralPath (Join-Path $netcore 'LICENSE.TXT') -Destination (Join-Path $licenses.FullName 'netcore-LICENSE.txt')
    Copy-Item -LiteralPath (Join-Path $netcore 'THIRD-PARTY-NOTICES.TXT') -Destination (Join-Path $licenses.FullName 'netcore-THIRD-PARTY-NOTICES.txt')
    Copy-Item -LiteralPath (Join-Path $desktop 'LICENSE') -Destination (Join-Path $licenses.FullName 'windowsdesktop-LICENSE.txt')
    Copy-Item -Path 'licenses/*' -Destination $licenses.FullName

    @{version=$version; commit=$source; runtime=$runtime; rid='win-x64'} |
        ConvertTo-Json -Compress | Set-Content -LiteralPath (Join-Path $publish 'build-info.json') -Encoding utf8NoBOM

    & $compilerPath /Q "/DAppVersion=$version" "/DNumericVersion=$numericVersion" "/DPayloadDir=$publish" `
        "/DOutputDir=$candidate" 'apps/windows/packaging/Pinora.iss'
    $setup = Get-Item -LiteralPath (Join-Path $candidate "Pinora-$version-windows-x64-setup.exe")
    # Inno fills fixed-length version resource strings and leaves trailing spaces.
    $setupVersion = $setup.VersionInfo
    $setupProductVersion = ($setupVersion.ProductVersion ?? '').TrimEnd()
    $setupNumericVersion = '{0}.{1}.{2}.{3}' -f $setupVersion.ProductMajorPart, $setupVersion.ProductMinorPart,
        $setupVersion.ProductBuildPart, $setupVersion.ProductPrivatePart
    if ($setupProductVersion -cne $version -or $setupNumericVersion -ne $numericVersion) {
        throw "Setup version mismatch: expected '$version' ($numericVersion), found '$setupProductVersion' ($setupNumericVersion)."
    }

    python scripts/distribution.py prepare $candidate --publish $publish --commit $source
    python scripts/distribution.py verify $candidate --publish $publish --commit $source
} finally {
    Pop-Location
}
