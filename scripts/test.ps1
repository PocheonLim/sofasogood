# EditMode 또는 PlayMode 테스트를 돌린다. 결과: TestResults/<platform>.xml
param(
    [Parameter(Mandatory = $true)][ValidateSet('editmode', 'playmode')][string]$Platform,
    [string]$Filter
)
. (Join-Path $PSScriptRoot '_common.ps1')
$tp = if ($Platform -eq 'editmode') { 'EditMode' } else { 'PlayMode' }
New-Item -ItemType Directory -Force (Join-Path $ProjectRoot 'TestResults') | Out-Null
$xml = Join-Path $ProjectRoot "TestResults/$Platform.xml"
if (Test-Path $xml) { Remove-Item $xml -Force }
$unityArgs = @('-runTests', '-testPlatform', $tp, '-testResults', "`"$xml`"")
if ($Filter) { $unityArgs += @('-testFilter', "`"$Filter`"") }
$r = Invoke-Unity "test_$Platform" $unityArgs
if (Test-Path $xml) {
    [xml]$doc = Get-Content $xml -Encoding UTF8
    $run = $doc.'test-run'
    Write-Host "테스트 $tp : 전체 $($run.total), 통과 $($run.passed), 실패 $($run.failed), 건너뜀 $($run.skipped) → $xml"
    $doc.SelectNodes("//test-case[@result='Failed']") | ForEach-Object {
        Write-Host "  실패: $($_.fullname)"
        $m = $_.failure.message.'#cdata-section'
        if ($m) { Write-Host "        $($m.Trim())" }
    }
} else {
    Write-Host "결과 파일이 없습니다: $xml (컴파일 에러나 잠금 여부를 로그에서 확인)"
}
Write-LogSummary $r.Log
Write-Host "test 종료 코드: $($r.Code)"
exit $r.Code
