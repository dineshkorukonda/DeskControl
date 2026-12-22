[CmdletBinding()]
param([Parameter(Mandatory)][string]$OutputFolder)
$ErrorActionPreference = 'Stop'
$cache = Join-Path $PSScriptRoot '../artifacts'
$folder = Join-Path $OutputFolder 'DeskStyle'
[void][IO.Directory]::CreateDirectory($cache)
[void][IO.Directory]::CreateDirectory($folder)
function Copy-VerifiedArchive([string]$Name,[string]$Url,[string]$Digest) {
    $item = Join-Path $cache $Name
    if (!(Test-Path -LiteralPath $item)) { Invoke-WebRequest -UseBasicParsing -Uri $Url -OutFile $item }
    if ((Get-FileHash -LiteralPath $item -Algorithm SHA256).Hash -ne $Digest) { throw "Invalid SHA-256 for $Name" }
    Copy-Item -LiteralPath $item -Destination $folder
}
Copy-VerifiedArchive 'TranslucentTB-portable-x64.zip' 'https://github.com/TranslucentTB/TranslucentTB/releases/download/2026.4/TranslucentTB-portable-x64.zip' '7C0007CC1A1A1F6A3124FEE3551FC3653A301D3162AEBA78ED9ECF4CDD16AEA3'
Copy-VerifiedArchive 'TranslucentTB-2026.4-source.zip' 'https://codeload.github.com/TranslucentTB/TranslucentTB/zip/05bbdf57c8a185bfbb44e5f11457e45365994e82' '6E5A7579805713F98DDCEEE962FCBC8F9CBC9CE464EEECE2DCFBDCD8B17B3E4E'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$source = [IO.Compression.ZipFile]::OpenRead((Join-Path $folder 'TranslucentTB-2026.4-source.zip'))
try {
    $license = $source.Entries | Where-Object FullName -Match '^[^/]+/LICENSE.md$'
    [IO.Compression.ZipFileExtensions]::ExtractToFile($license,(Join-Path $folder 'TranslucentTB-LICENSE.md'),$true)
} finally { $source.Dispose() }
