# 시나리오를 실행해 화면을 PNG로 저장한다 → Captures/<시나리오>_<n>.png, <시나리오>_state.json
param(
    [Parameter(Mandatory = $true, Position = 0)][string]$Scenario,
    [Parameter(Position = 1)][double]$Seconds = 2,
    [int]$Shots = 1,
    [string]$Resolution = '1920x1080'
)
. (Join-Path $PSScriptRoot '_common.ps1')
$sec = $Seconds.ToString([System.Globalization.CultureInfo]::InvariantCulture)
$r = Invoke-Unity "capture_$Scenario" @('-executeMethod', 'SofaSoGood.Editor.CliEntry.Capture', '-scenario', $Scenario, '-seconds', $sec, '-shots', "$Shots", '-resolution', $Resolution)
$dir = Join-Path $ProjectRoot 'Captures'
$files = Get-ChildItem -Path $dir -Filter "$($Scenario)_*" -ErrorAction SilentlyContinue
if ($files) { Write-Host "캡처 파일:"; $files | ForEach-Object { Write-Host "  $($_.FullName)" } } else { Write-Host "캡처 파일이 없습니다." }
Write-LogSummary $r.Log
Write-Host "capture 종료 코드: $($r.Code)"
exit $r.Code
