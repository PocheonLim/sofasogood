#!/usr/bin/env bash
# 컴파일만 확인한다. 에러가 있으면 0이 아닌 코드로 끝나고 에러 줄을 출력한다.
source "$(dirname "$0")/_common.sh"
invoke_unity compile -quit -nographics
errs="$(grep -E 'error CS[0-9]+' "$UNITY_LOG" 2>/dev/null | sed 's/^[[:space:]]*//' | awk '!seen[$0]++')"
if [ -n "$errs" ]; then echo "컴파일 에러:"; printf '%s\n' "$errs" | sed 's/^/  /'; fi
log_summary "$UNITY_LOG"
code=$UNITY_CODE
[ -n "$errs" ] && [ "$code" -eq 0 ] && code=1
echo "compile 종료 코드: $code"
exit $code
