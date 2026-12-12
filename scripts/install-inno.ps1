# Install the pinned upstream build-tool binary for Windows candidate CI.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Destination)

$ErrorActionPreference = 'Stop'
$download = Join-Path ([IO.Path]::GetTempPath()) "pinora-inno-$([guid]::NewGuid()).exe"
try {
    $url = 'https://github.com/jrsoftware/issrc/releases/download/is-7_1_1/innosetup-7.1.1-x64.exe'
    $expected = '8a5a6711c3766a6e5fb74f280ba0e3551e719ce94538d901fdbd1f8f9920b3f0'
    Invoke-WebRequest -Uri $url -OutFile $download
    if ((Get-FileHash -LiteralPath $download -Algorithm SHA256).Hash -ne $expected) {
        throw 'Inno Setup SHA-256 verification failed.'
    }

    $process = Start-Process -FilePath $download -ArgumentList @(
        '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/SP-', '/CURRENTUSER',
        ('/DIR="{0}"' -f [IO.Path]::GetFullPath($Destination))
    ) -Wait -PassThru
    if ($process.ExitCode -ne 0 -or !(Test-Path -LiteralPath (Join-Path $Destination 'ISCC.exe') -PathType Leaf)) {
        throw "Inno Setup installation failed with exit code $($process.ExitCode)."
    }
} finally {
    Remove-Item -LiteralPath $download -ErrorAction SilentlyContinue
}
