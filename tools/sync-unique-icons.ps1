# Updates src/Poe2Overlay.Data/unique-icons.tsv: which icon each unique has and how many cells it takes.
# Run after a game patch that adds uniques:  powershell -File tools\sync-unique-icons.ps1
# poe.ninja lists every unique with a price; Exiled Exchange 2's data adds the ones nobody is selling.
param([string]$League = "")
$ErrorActionPreference = "Stop"
$agent = "poe2-overlay-ptbr/0.1"
$api = "https://poe.ninja/poe2/api/economy"
$data = Join-Path $PSScriptRoot "..\src\Poe2Overlay.Data"
function Get-Json($url) { [Text.Encoding]::UTF8.GetString((Invoke-WebRequest -UseBasicParsing -UserAgent $agent $url).RawContentStream.ToArray()) | ConvertFrom-Json }

# the CDN address itself says the size in cells
function Get-Cells($url) {
    if ($url -notmatch '/image/([^/]+)/') { return $null }
    $b = $Matches[1].Replace('-', '+').Replace('_', '/')
    $b = $b.PadRight($b.Length + (4 - $b.Length % 4) % 4, '=')
    $spec = ([Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($b)) | ConvertFrom-Json)[2]
    if ($spec.w -and $spec.h) { @([int]$spec.w, [int]$spec.h) } else { $null }
}

if (-not $League) { $League = (Get-Json "$api/leagues")[0].id }
$rows = @{}
function Add-Row($name, $base, $w, $h, $url) {
    $key = "$name`t$url"
    # the same icon serves the plain base and its Runeforged / Runemastered upgrades, which can cost hundreds of times
    # more: the plain one is what drops, so it wins
    if (-not $rows.ContainsKey($key) -or ($rows[$key][1] -match "^Rune(forged|mastered) " -and $base -notmatch "^Rune(forged|mastered) ")) { $rows[$key] = @($name, $base, $w, $h, $url) }
}
foreach ($type in "UniqueWeapons", "UniqueArmours", "UniqueAccessories", "UniqueFlasks", "UniqueCharms", "UniqueJewels", "UniqueSanctumRelics", "UniqueTablets") {
    $lines = (Get-Json "$api/stash/current/item/overview?league=$([uri]::EscapeDataString($League))&type=$type").lines
    foreach ($l in $lines) {
        if (-not $l.icon) { continue }
        $c = Get-Cells $l.icon
        if ($c) { Add-Row $l.name $l.baseType $c[0] $c[1] $l.icon }
    }
    Write-Host "ok $type ($(@($lines).Count))"
}
$urls = @{}; foreach ($r in $rows.Values) { $urls[$r[4]] = $true }
foreach ($line in [IO.File]::ReadLines((Join-Path $data "ee2\en\items.ndjson"))) {
    if ($line -notmatch '"namespace": *"UNIQUE"') { continue }
    $r = $line | ConvertFrom-Json
    if ($r.icon -and $r.icon -ne "%NOT_FOUND%" -and -not $urls.ContainsKey($r.icon)) { Add-Row $r.refName $r.unique.base $r.w $r.h $r.icon }
}
if ($rows.Count -lt 400) { throw "Only $($rows.Count) uniques; not replacing." }
$out = @("# name, base type, width, height, icon. Made by tools/sync-unique-icons.ps1 (poe.ninja + Exiled Exchange 2).")
$out += $rows.Values | ForEach-Object { $_ -join "`t" } | Sort-Object
[IO.File]::WriteAllText((Join-Path $data "unique-icons.tsv"), ($out -join "`n") + "`n", (New-Object Text.UTF8Encoding $false))
Write-Host "Done: $($rows.Count) uniques."
