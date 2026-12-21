# Downloads RePoE PoE2 static JSON exports into data/repoe/.
# Run from anywhere inside Poe2Overlay or pass -TargetDir explicitly.
param(
    [string]$TargetDir = (Join-Path (Split-Path -Parent $PSScriptRoot) "data\repoe")
)

$ErrorActionPreference = "Stop"
$baseUrl = "https://repoe-fork.github.io/poe2"
$files = @(
    "world_areas.json",
    "base_items.json",
    "buffs.json"
)

New-Item -ItemType Directory -Path $TargetDir -Force | Out-Null

foreach ($file in $files) {
    $url = "$baseUrl/$file"
    $dest = Join-Path $TargetDir $file
    Write-Host "Downloading $url -> $dest"
    Invoke-WebRequest -Uri $url -OutFile $dest -UseBasicParsing
}

Write-Host "Done. Restart Poe2Overlay.Host to load updated RePoE data."
