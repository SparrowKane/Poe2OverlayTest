# Compares [FieldOffset] values in src/GameOffsets with the two GameHelper repositories.
# It changes no source files: review the report, then edit what you want to take over.
param(
    [string]$Root = (Split-Path -Parent $PSScriptRoot)
)

$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"

function Get-Offsets([string]$Dir) {
    $result = @{}
    foreach ($file in Get-ChildItem -Path $Dir -Recurse -Filter *.cs) {
        if ($file.FullName -match '[\\/](bin|obj)[\\/]') { continue }
        $text = [IO.File]::ReadAllText($file.FullName) -replace '(?s)/\*.*?\*/', '' -replace '//[^\r\n]*', ''
        $blocks = [regex]::Split($text, '\bstruct\s+(?=\w)')
        for ($i = 1; $i -lt $blocks.Count; $i++) {
            $struct = [regex]::Match($blocks[$i], '^\w+').Value
            $fields = [regex]::Matches($blocks[$i], '\[FieldOffset\(([^)]*)\)\]\s*(?:\[[^\]]*\]\s*)*(?:(?:public|internal|private|readonly|unsafe|fixed)\s+)*[\w\.<>]+(?:\[\])?\s+(\w+)')
            foreach ($m in $fields) {
                $value = $m.Groups[1].Value.Trim()
                if ($value -match '^0x[0-9A-Fa-f]+$') { $value = '0x{0:X}' -f [Convert]::ToInt32($value, 16) }
                elseif ($value -match '^\d+$') { $value = '0x{0:X}' -f [int]$value }
                $result["$struct.$($m.Groups[2].Value)"] = $value
            }
        }
    }
    return $result
}

$mine = Get-Offsets (Join-Path $Root "src\GameOffsets")
if ($mine.Count -eq 0) { throw "No offsets were read from src\GameOffsets." }
$report = @("Offset comparison, $(Get-Date -Format 'yyyy-MM-dd HH:mm')", "Local fields: $($mine.Count)")
$temp = Join-Path ([IO.Path]::GetTempPath()) "poe2overlay-offsets"

foreach ($repo in "Gordin/GameHelper2", "MordWraith/Gamehelper") {
    if (Test-Path $temp) { Remove-Item $temp -Recurse -Force }
    New-Item -ItemType Directory -Path $temp | Out-Null
    $zip = Join-Path $temp "repo.zip"
    Invoke-WebRequest -Uri "https://api.github.com/repos/$repo/zipball" -OutFile $zip -UseBasicParsing -UserAgent "Poe2Overlay"
    Expand-Archive -Path $zip -DestinationPath $temp
    $dir = Get-ChildItem -Path $temp -Recurse -Directory -Filter GameOffsets | Select-Object -First 1
    $report += ""
    $report += "== $repo =="
    if ($null -eq $dir) { $report += "No GameOffsets folder found."; continue }

    $upstream = Get-Offsets $dir.FullName
    $changed = @($mine.Keys | Where-Object { $upstream.ContainsKey($_) -and $upstream[$_] -ne $mine[$_] } | Sort-Object)
    $added = @($upstream.Keys | Where-Object { -not $mine.ContainsKey($_) } | Sort-Object)
    $report += "Upstream fields: $($upstream.Count)"
    $report += "Changed ($($changed.Count)):"
    $report += $changed | ForEach-Object { "  $_  local $($mine[$_])  upstream $($upstream[$_])" }
    $report += "Only upstream ($($added.Count)):"
    $report += $added | ForEach-Object { "  $_  $($upstream[$_])" }
}
Remove-Item $temp -Recurse -Force

$report += ""
$report += "Signature patterns and config/offsets.json are not compared."
$out = Join-Path $Root "docs\offset-diff.txt"
$report | Set-Content -Path $out -Encoding UTF8
$report | Write-Output
Write-Host "Saved to $out"
