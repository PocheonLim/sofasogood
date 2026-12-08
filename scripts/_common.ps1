# 공통 함수: Unity 배치 모드 실행과 로그 요약. 다른 .ps1 스크립트가 dot-source 한다.
$ErrorActionPreference = 'Stop'
$script:ProjectRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path

function Assert-UnityEditor {
    if (-not $env:UNITY_EDITOR -or -not (Test-Path $env:UNITY_EDITOR)) {
        Write-Host "UNITY_EDITOR 환경변수가 없거나 경로가 잘못되었습니다: '$env:UNITY_EDITOR'"
        exit 3
    }
}

# Unity를 실행하고 끝날 때까지 기다린 뒤 종료 코드를 돌려준다.
function Invoke-Unity([string]$LogName, [string[]]$UnityArgs) {
    Assert-UnityEditor
    New-Item -ItemType Directory -Force (Join-Path $ProjectRoot 'Logs') | Out-Null
    $log = Join-Path $ProjectRoot "Logs/$LogName.log"
    if (Test-Path $log) { Remove-Item $log -Force }
    $all = @('-batchmode', '-projectPath', "`"$ProjectRoot`"", '-logFile', "`"$log`"") + $UnityArgs
    $p = Start-Process -FilePath $env:UNITY_EDITOR -ArgumentList $all -Wait -PassThru -NoNewWindow
    return @{ Code = $p.ExitCode; Log = $log }
}

# 로그 끝에 Error·Exception 줄만 요약해 출력한다. 프로젝트 잠금이면 안내한다.
function Write-LogSummary([string]$Log) {
    if (-not (Test-Path $Log)) { Write-Host "로그 파일이 없습니다: $Log"; return }
    $lines = Get-Content $Log
    if ($lines | Select-String -SimpleMatch -Pattern 'another Unity instance is running', 'Multiple Unity instances cannot open the same project') {
        Write-Host "[잠금] Unity Editor가 이 프로젝트를 열고 있습니다. 에디터를 닫고 다시 실행하세요."
    }
    $ignore = 'Licensing::|LICENSING|\[Licens|ErrorHandler|Curl error|NativeCrashReporting|UnityConnect|ExceptionHandling|Exception\.cs|Error messages|errors\.txt|Cannot connect to|com\.unity\.ide|IsErrorFatal|EmitExceptionAsError|LogAssemblyErrors|ValidationExceptions'
    $hits = $lines | Where-Object { ($_ -cmatch '\bError\b|Exception\b|error CS') -and ($_ -notmatch $ignore) } | Select-Object -Unique
    Write-Host "---- $(Split-Path $Log -Leaf) 요약: Error/Exception $(@($hits).Count)줄 ----"
    $hits | Select-Object -First 60 | ForEach-Object { Write-Host $_ }
}
