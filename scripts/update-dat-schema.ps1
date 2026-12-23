# Downloads the original PoE2 _Core.gql from poe-tool-dev/dat-schema into data/schema/.
param(
    [string]$TargetDir = (Join-Path (Split-Path -Parent $PSScriptRoot) "data\schema")
)

$ErrorActionPreference = "Stop"
$url = "https://raw.githubusercontent.com/poe-tool-dev/dat-schema/refs/heads/main/dat-schema/poe2/_Core.gql"

New-Item -ItemType Directory -Path $TargetDir -Force | Out-Null
$dest = Join-Path $TargetDir "_Core.gql"
Write-Host "Downloading $url -> $dest"
Invoke-WebRequest -Uri $url -OutFile $dest -UseBasicParsing
