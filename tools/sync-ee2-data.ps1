# Updates the bundled Exiled Exchange 2 data (MIT) used for pt<->en translation.
# Run after each EE2 release / game patch:  powershell -File tools\sync-ee2-data.ps1 [-Ref master]
param([string]$Ref = "master")
$ErrorActionPreference = "Stop"
$base = "https://raw.githubusercontent.com/Kvan7/Exiled-Exchange-2/$Ref/renderer/public/data"
$dest = Join-Path $PSScriptRoot "..\src\Poe2Overlay.Data\ee2"
foreach ($lang in "pt", "en") {
    New-Item -ItemType Directory -Force (Join-Path $dest $lang) | Out-Null
    foreach ($file in "items.ndjson", "client_strings.js", "stats.ndjson") {
        $out = Join-Path $dest "$lang\$file"
        Invoke-WebRequest -UseBasicParsing "$base/$lang/$file" -OutFile "$out.tmp"
        if ((Get-Item "$out.tmp").Length -lt 1000) { throw "$lang/$file looks empty; not replacing." }
        Move-Item -Force "$out.tmp" $out
        Write-Host "ok $lang/$file"
    }
}
Invoke-WebRequest -UseBasicParsing "https://raw.githubusercontent.com/Kvan7/Exiled-Exchange-2/$Ref/LICENSE" -OutFile (Join-Path $dest "..\LICENSE-EE2.txt")
Write-Host "Done. Rebuild and run: dotnet test"
