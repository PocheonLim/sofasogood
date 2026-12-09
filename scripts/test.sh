#!/usr/bin/env bash
# EditMode 또는 PlayMode 테스트를 돌린다. 결과: TestResults/<platform>.xml
# 두 번째 인자(선택)는 -testFilter 값 (예: CartTests 또는 정규식).
source "$(dirname "$0")/_common.sh"
case "${1:-}" in
  editmode) tp=EditMode ;;
  playmode) tp=PlayMode ;;
  *) echo "사용법: $0 editmode|playmode [필터]"; exit 2 ;;
esac
mkdir -p "$PROJECT_ROOT/TestResults"
xml="$PROJECT_ROOT/TestResults/$1.xml"
rm -f "$xml"
filter=()
[ -n "${2:-}" ] && filter=(-testFilter "$2")
invoke_unity "test_$1" -runTests -testPlatform "$tp" -testResults "$xml" "${filter[@]}"
if [ -f "$xml" ]; then
  run="$(grep -m1 '<test-run' "$xml")"
  attr() { printf '%s' "$run" | sed -n "s/.* $1=\"\([^\"]*\)\".*/\1/p"; }
  echo "테스트 $tp : 전체 $(attr total), 통과 $(attr passed), 실패 $(attr failed), 건너뜀 $(attr skipped) → $xml"
  # 실패한 test-case 이름과 첫 메시지
  awk '/<test-case /{ name=""; if (match($0, /fullname="[^"]*"/)) name=substr($0, RSTART+10, RLENGTH-11); failed=($0 ~ /result="Failed"/) }
       failed && /<message>/ { m=$0; sub(/.*CDATA\[/, "", m); sub(/\]\]>.*/, "", m); print "  실패: " name; print "        " m; failed=0 }' "$xml"
else
  echo "결과 파일이 없습니다: $xml (컴파일 에러나 잠금 여부를 로그에서 확인)"
fi
log_summary "$UNITY_LOG"
echo "test 종료 코드: $UNITY_CODE"
exit $UNITY_CODE
