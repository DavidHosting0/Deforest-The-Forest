#Requires -Version 5.1
<#
.SYNOPSIS
  Repeatable VerticalSlice playtest smoke for Deforest-The-Forest.

.DESCRIPTION
  Prefer the already-open Unity editor (writes a flag). Falls back to batchmode Unity.
  Report: Logs/smoke-playtest-report.txt

.EXAMPLE
  .\tools\smoke-playtest.ps1
#>
param(
  [string]$ProjectPath = "",
  [string]$UnityExe = "C:\Program Files\Unity\Hub\Editor\6000.6.11f1\Editor\Unity.exe",
  [int]$TimeoutSec = 420
)

$ErrorActionPreference = "Stop"
if (-not $ProjectPath) {
  $ProjectPath = Split-Path -Parent $PSScriptRoot
  if (-not (Test-Path (Join-Path $ProjectPath "Assets"))) {
    $ProjectPath = (Get-Location).Path
  }
}

Set-Location $ProjectPath
New-Item -ItemType Directory -Force -Path Logs, Temp | Out-Null

$report = Join-Path $ProjectPath "Logs\smoke-playtest-report.txt"
$tempReport = Join-Path $ProjectPath "Temp\smoke-playtest-report.txt"
$userReport = Join-Path $env:TEMP "deforest-smoke-playtest-report.txt"
$projectFlag = Join-Path $ProjectPath "Temp\smoke-playtest-run.flag"
$tempFlag = Join-Path $env:TEMP "deforest-run-smoke-playtest.flag"

foreach ($p in @($report, $tempReport, $userReport)) {
  if (Test-Path $p) { Remove-Item $p -Force -ErrorAction SilentlyContinue }
}

$editorOpen = Test-Path (Join-Path $ProjectPath "Library\EditorInstance.json")
$unityProc = Get-Process Unity -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowTitle -match "Deforest" }

function Wait-Report {
  param([int]$Seconds)
  $deadline = (Get-Date).AddSeconds($Seconds)
  while ((Get-Date) -lt $deadline) {
    Start-Sleep -Seconds 3
    if ((Test-Path $report) -or (Test-Path $tempReport) -or (Test-Path $userReport)) {
      return $true
    }
  }
  return $false
}

Write-Host "smoke-playtest: project=$ProjectPath"
Write-Host "smoke-playtest: editorOpen=$editorOpen unityWindow=$([bool]$unityProc)"

if ($editorOpen -or $unityProc) {
  # Open-editor path: avoid batchmode lock.
  Set-Content -Path $projectFlag -Value ("run " + (Get-Date).ToString("o")) -Encoding ascii
  Set-Content -Path $tempFlag -Value ("run " + (Get-Date).ToString("o")) -Encoding ascii
  Write-Host "smoke-playtest: wrote flags; waiting for report (TimeoutSec=$TimeoutSec)..."
  $ok = Wait-Report -Seconds $TimeoutSec
  if (-not $ok) {
    Write-Host "smoke-playtest: TIMEOUT waiting for report (is Unity compiling / stuck in Play?)"
    exit 2
  }
} else {
  if (-not (Test-Path $UnityExe)) {
    Write-Error "Unity not found at $UnityExe and no open editor."
  }
  Write-Host "smoke-playtest: launching Unity batchmode..."
  $p = Start-Process -FilePath $UnityExe -ArgumentList @(
    "-batchmode",
    "-projectPath", $ProjectPath,
    "-executeMethod", "DeforestTheForest.EditorTools.SmokePlaytestCli.RunBatch",
    "-logFile", "Logs/smoke-playtest.log"
  ) -PassThru -WindowStyle Hidden
  $deadline = (Get-Date).AddSeconds($TimeoutSec)
  while (-not $p.HasExited -and (Get-Date) -lt $deadline) {
    Start-Sleep -Seconds 5
    if ((Test-Path $report) -or (Test-Path $tempReport)) { break }
  }
  if (-not $p.HasExited) {
    # Give Exit delayCall a moment; then wait.
    $p.WaitForExit([Math]::Min(120000, $TimeoutSec * 1000))
  }
  Write-Host "smoke-playtest: Unity exit=$($p.ExitCode)"
}

$final = $null
foreach ($p in @($report, $tempReport, $userReport)) {
  if (Test-Path $p) { $final = $p; break }
}

if (-not $final) {
  Write-Host "smoke-playtest: no report written"
  exit 3
}

Write-Host "smoke-playtest: report=$final"
Get-Content $final | Write-Host
$text = Get-Content $final -Raw
if ($text -match "RESULT: PASS") {
  Write-Host "smoke-playtest: PASS"
  exit 0
}

Write-Host "smoke-playtest: FAIL"
exit 1
