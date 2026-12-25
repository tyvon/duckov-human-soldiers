#!/bin/zsh
# Сборка бандла soldier под macOS без открытия редактора.
# Нужен Unity 2022.3.62f2 (как у игры) с модулем Mac Build Support (Mono).
#   --setup    заново импортировать модели и собрать под macOS
#   --windows  собрать под Windows (нужен модуль Windows Build Support (Mono))
set -euo pipefail
ROOT="${0:A:h:h}"
UNITY="${UNITY:-/Applications/Unity/Hub/Editor/2022.3.62f2/Unity.app/Contents/MacOS/Unity}"
[[ -x "$UNITY" ]] || { echo "Нет Unity: $UNITY (задайте переменную UNITY)"; exit 1; }
METHOD=BuildSoldierBundles.BuildMac
TARGET=OSXUniversal; OUT=StandaloneOSX
case "${1:-}" in
  --setup) METHOD=SoldierSetup.RunAllAndBuildMac ;;
  --windows) METHOD=BuildSoldierBundles.BuildWin; TARGET=Win64; OUT=StandaloneWindows64 ;;
esac
"$UNITY" -batchmode -nographics -quit -projectPath "$ROOT/unity" \
  -buildTarget "$TARGET" \
  -executeMethod "$METHOD" \
  -logFile -
ls -la "$ROOT/unity/Build/AssetBundles/$OUT"
