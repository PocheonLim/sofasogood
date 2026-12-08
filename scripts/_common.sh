#!/usr/bin/env bash
# 공통 함수: Unity 배치 모드 실행과 로그 요약. 다른 .sh 스크립트가 source 한다.
set -u
PROJECT_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"

assert_unity_editor() {
  if [ -z "${UNITY_EDITOR:-}" ] || [ ! -e "$UNITY_EDITOR" ]; then
    echo "UNITY_EDITOR 환경변수가 없거나 경로가 잘못되었습니다: '${UNITY_EDITOR:-}'"
    exit 3
  fi
}

# invoke_unity <로그이름> <인자...> : 실행 후 UNITY_CODE, UNITY_LOG 를 설정한다.
invoke_unity() {
  assert_unity_editor
  local name="$1"; shift
  mkdir -p "$PROJECT_ROOT/Logs"
  UNITY_LOG="$PROJECT_ROOT/Logs/$name.log"
  rm -f "$UNITY_LOG"
  "$UNITY_EDITOR" -batchmode -projectPath "$PROJECT_ROOT" -logFile "$UNITY_LOG" "$@"
  UNITY_CODE=$?
}

# 로그 끝에 Error·Exception 줄만 요약해 출력한다.
log_summary() {
  local log="$1"
  [ -f "$log" ] || { echo "로그 파일이 없습니다: $log"; return; }
  if grep -qE 'another Unity instance is running|Multiple Unity instances cannot open the same project' "$log"; then
    echo "[잠금] Unity Editor가 이 프로젝트를 열고 있습니다. 에디터를 닫고 다시 실행하세요."
  fi
  local ignore='Licensing::|LICENSING|\[Licens|ErrorHandler|Curl error|NativeCrashReporting|UnityConnect|ExceptionHandling|Exception\.cs|Error messages|errors\.txt|Cannot connect to|com\.unity\.ide|IsErrorFatal|EmitExceptionAsError|LogAssemblyErrors|ValidationExceptions'
  local hits
  hits="$(grep -E '\bError\b|Exception\b|error CS' "$log" | grep -vE "$ignore" | awk '!seen[$0]++')"
  local n=0; [ -n "$hits" ] && n=$(printf '%s\n' "$hits" | wc -l | tr -d ' ')
  echo "---- $(basename "$log") 요약: Error/Exception ${n}줄 ----"
  [ -n "$hits" ] && printf '%s\n' "$hits" | head -60
  return 0
}
