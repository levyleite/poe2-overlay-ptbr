# Publishes a new version to GitHub Releases; running copies update themselves.
#   ./tools/release.ps1 0.2.0 "o que mudou"
param([Parameter(Mandatory)][string]$Version, [string]$Notes = "")
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$props = Join-Path $root "Directory.Build.props"
(Get-Content $props -Raw) -replace '<Version>[^<]+</Version>', "<Version>$Version</Version>" | Set-Content $props -Encoding utf8 -NoNewline
$out = Join-Path $root "artifacts\publish"
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
dotnet publish (Join-Path $root "src\Poe2Overlay.App") -c Release -r win-x64 --self-contained `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:IncludeAllContentForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true -p:DebugType=none -o $out
if ($LASTEXITCODE -ne 0) { throw "publish falhou" }
Copy-Item (Join-Path $root "dist\LEIA-ME.txt") $out
git -C $root add -A; git -C $root commit -m "Release v$Version" | Out-Null; git -C $root push
gh release create "v$Version" (Join-Path $out "Poe2Overlay.exe") (Join-Path $out "LEIA-ME.txt") --title "v$Version" --notes $Notes
