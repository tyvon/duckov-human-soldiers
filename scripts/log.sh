#!/bin/zsh
# Строки мода и ошибки загрузки из лога игры (Mac App Store: лог в контейнере песочницы).
LOG="$HOME/Library/Containers/com.bilibili.duckov/Data/Library/Logs/TeamSoda/Duckov/Player.log"
if [[ "${1:-}" == "-f" ]]; then
  tail -F "$LOG" | grep --line-buffered -E 'DuckovHumanSoldiers|AssetBundle|Shader'
else
  grep -n -E 'DuckovHumanSoldiers|AssetBundle|Shader not found' "$LOG"
fi
