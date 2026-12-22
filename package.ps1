[CmdletBinding()]
param([string] $Version = "0.6.1")
$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "Expected a numeric release version" }
$target = Join-Path $PSScriptRoot "artifacts/DeskControl-$Version-win-x64"
$archive = "$target.zip"
if (Test-Path -LiteralPath $target) {
    $backup = "$target.previous-$(Get-Date -Format yyyyMMddHHmmss)"
    Move-Item -LiteralPath $target -Destination $backup
}
dotnet test DeskControl.slnx -c Release
if ($LASTEXITCODE) { throw "Tests failed" }
dotnet publish DeskControl/DeskControl.csproj -c Release -r win-x64 --self-contained true -p:Version=$Version -p:DebugType=None -o $target
if ($LASTEXITCODE) { throw "Publish failed" }
Copy-Item -LiteralPath README.md,CONTRIBUTING.md,SECURITY.md,LICENSE,THIRD-PARTY-NOTICES.txt,LIMITATIONS.md,ARCHITECTURE.md,VERIFICATION.md -Destination $target
foreach ($doc in 'docs/panel.png','DeskControl/Style/README.md','DeskControl/Discovery/README.md') {
    $directory = Join-Path $target (Split-Path $doc -Parent)
    [void][IO.Directory]::CreateDirectory($directory)
    Copy-Item -LiteralPath $doc -Destination $directory
}
& "$PSScriptRoot/tools/PrepareDeskStyle.ps1" -OutputFolder $target
$runtime = (Get-Content "$target/DeskControl.runtimeconfig.json" -Raw | ConvertFrom-Json).runtimeOptions.includedFrameworks[0].version
$cache = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $HOME ".nuget/packages" }
$runtimePath = "$cache/microsoft.netcore.app.runtime.win-x64/$runtime"
Copy-Item "$runtimePath/LICENSE.TXT" "$target/DOTNET-LICENSE.txt"
Copy-Item "$runtimePath/THIRD-PARTY-NOTICES.TXT" "$target/DOTNET-NOTICES.txt"
Copy-Item "$cache/microsoft.windowsdesktop.app.runtime.win-x64/$runtime/LICENSE" "$target/WPF-LICENSE.txt"
[System.IO.Compression.ZipFile]::CreateFromDirectory($target, "$archive.tmp")
Move-Item -LiteralPath "$archive.tmp" -Destination $archive -Force
$hash = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash
"$hash  $(Split-Path -Leaf $archive)" | Set-Content -Encoding ascii "$archive.sha256"
Write-Output $archive
