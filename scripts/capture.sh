#!/usr/bin/env bash
# 시나리오를 실행해 화면을 PNG로 저장한다 → Captures/<시나리오>_<n>.png, <시나리오>_state.json
# 사용법: capture.sh <시나리오> [초] [-Shots n] [-Resolution WxH]
source "$(dirname "$0")/_common.sh"
[ -n "${1:-}" ] || { echo "사용법: $0 <시나리오> [초] [-Shots n] [-Resolution WxH]"; exit 2; }
scenario="$1"; shift
seconds=2
if [ -n "${1:-}" ] && [ "${1#-}" = "$1" ]; then seconds="$1"; shift; fi
shots=1; res=1920x1080
while [ $# -gt 0 ]; do
  case "$1" in
    -Shots|-shots) shots="$2"; shift 2 ;;
    -Resolution|-resolution) res="$2"; shift 2 ;;
    *) echo "알 수 없는 인자: $1"; exit 2 ;;
  esac
done
invoke_unity "capture_$scenario" -executeMethod SofaSoGood.Editor.CliEntry.Capture -scenario "$scenario" -seconds "$seconds" -shots "$shots" -resolution "$res"
files="$(ls -1 "$PROJECT_ROOT/Captures/${scenario}_"* 2>/dev/null)"
if [ -n "$files" ]; then echo "캡처 파일:"; printf '  %s\n' "$files"; else echo "캡처 파일이 없습니다."; fi
log_summary "$UNITY_LOG"
echo "capture 종료 코드: $UNITY_CODE"
exit $UNITY_CODE
