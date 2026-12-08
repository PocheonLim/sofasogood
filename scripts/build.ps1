# 플레이어 빌드 → Builds/<target>/   (기본은 Development 빌드, -Release로 릴리스)
param(
    [Parameter(Mandatory = $true, Position = 0)][ValidateSet('win', 'mac')][string]$Target,
    [switch]$Release
)
. (Join-Path $PSScriptRoot '_common.ps1')
$a = @('-quit', '-executeMethod', 'SofaSoGood.Editor.BuildScript.Build', '-target', $Target)
if ($Release) { $a += '-release' }
$r = Invoke-Unity "build_$Target" $a
Get-Content $r.Log -ErrorAction SilentlyContinue | Select-String -SimpleMatch '[Build]' | ForEach-Object { Write-Host $_.Line }
Write-LogSummary $r.Log
Write-Host "build 종료 코드: $($r.Code)"
exit $r.Code
