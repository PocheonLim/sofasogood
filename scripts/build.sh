#!/usr/bin/env bash
# 플레이어 빌드 → Builds/<target>/   (기본은 Development 빌드, -Release로 릴리스)
source "$(dirname "$0")/_common.sh"
case "${1:-}" in
  win|mac) target="$1" ;;
  *) echo "사용법: $0 win|mac [-Release]"; exit 2 ;;
esac
extra=()
[ "${2:-}" = "-Release" ] || [ "${2:-}" = "-release" ] && extra=(-release)
invoke_unity "build_$target" -quit -executeMethod SofaSoGood.Editor.BuildScript.Build -target "$target" "${extra[@]}"
grep -F '[Build]' "$UNITY_LOG" 2>/dev/null
log_summary "$UNITY_LOG"
echo "build 종료 코드: $UNITY_CODE"
exit $UNITY_CODE
