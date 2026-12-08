# 컴파일만 확인한다. 에러가 있으면 0이 아닌 코드로 끝나고 에러 줄을 출력한다.
. (Join-Path $PSScriptRoot '_common.ps1')
$r = Invoke-Unity 'compile' @('-quit', '-nographics')
$errs = Get-Content $r.Log -ErrorAction SilentlyContinue | Select-String -Pattern 'error CS\d+' | ForEach-Object { $_.Line.Trim() } | Select-Object -Unique
if ($errs) { Write-Host "컴파일 에러:"; $errs | ForEach-Object { Write-Host "  $_" } }
Write-LogSummary $r.Log
if ($errs -and $r.Code -eq 0) { exit 1 }
Write-Host "compile 종료 코드: $($r.Code)"
exit $r.Code
