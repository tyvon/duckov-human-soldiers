#!/bin/zsh
# Сборка DLL и выкладка мода в Duckov.app/Contents/Mods/DuckovHumanSoldiers.
# По умолчанию — Steam-версия игры, пароль не нужен. Другая копия игры: DUCKOV_APP=путь (в версии
# из App Store папка Mods принадлежит root, туда копирование идёт через sudo).
#   --no-install  только собрать в dist/
#   --package     собрать dist/DuckovHumanSoldiers.zip для выпуска (нужны модели и под macOS, и под Windows)
#   --steam       то же, что без параметров (оставлено для прежних команд)
# Трогаются только папки Contents/Mods/DuckovHumanSoldiers и прежние SoldierSkin, NoMoreDucks (удаляются).
set -euo pipefail

ROOT="${0:A:h:h}"
APP="${DUCKOV_APP:-$HOME/Library/Application Support/Steam/steamapps/common/Escape from Duckov/Duckov.app}"
[[ -d "$APP" || -n "${DuckovManaged:-}" ]] || { echo "Нет игры: $APP"; exit 1; }
DEST="$APP/Contents/Mods/DuckovHumanSoldiers"
OLD="$APP/Contents/Mods/SoldierSkin"         # прежнее имя мода: две копии сразу работать не должны
OLD2="$APP/Contents/Mods/NoMoreDucks"        # пробное имя, 25.12.2026
DIST="$ROOT/dist/DuckovHumanSoldiers"
BUNDLE_SRC="$ROOT/unity/Build/AssetBundles/StandaloneOSX/soldier"
BUNDLE_WIN="$ROOT/unity/Build/AssetBundles/StandaloneWindows64/soldier"

export DuckovManaged="${DuckovManaged:-$APP/Contents/Resources/Data/Managed}"
dotnet build "$ROOT/src/DuckovHumanSoldiers/DuckovHumanSoldiers.csproj" -c Release -nologo -v q

rm -rf "$DIST"; mkdir -p "$DIST"
OUT="$ROOT/src/DuckovHumanSoldiers/bin/Release/netstandard2.1"
cp "$OUT/DuckovHumanSoldiers.dll" "$OUT/info.ini" "$OUT/config.ini" "$DIST/"
# Фразы врагов: voices/<группа>/<ключ>/*.wav (английские), voices-ru/... (русские)
for vd in "$ROOT"/src/DuckovHumanSoldiers/voices "$ROOT"/src/DuckovHumanSoldiers/voices-*(N/); do
  rsync -a --exclude phrases.txt "$vd" "$DIST/"
done
cp "$ROOT/CREDITS.md" "$ROOT/LICENSE" "$DIST/"   # лицензии CC BY требуют указать авторов рядом с моделями
[[ -f "$ROOT/src/DuckovHumanSoldiers/preview.png" ]] && cp "$ROOT/src/DuckovHumanSoldiers/preview.png" "$DIST/"
if [[ -f "$BUNDLE_SRC" ]]; then
  cp "$BUNDLE_SRC" "$DIST/soldier"
else
  echo "Бандла ещё нет ($BUNDLE_SRC): мод загрузится, но модель не заменит."
fi

[[ -f "$BUNDLE_WIN" ]] && cp "$BUNDLE_WIN" "$DIST/soldier-windows"

if [[ "${1:-}" == "--package" ]]; then
  for f in soldier soldier-windows; do
    [[ -f "$DIST/$f" ]] || { echo "Для выпуска не хватает моделей: $f (scripts/build-bundle.sh, с --windows для Windows)"; exit 1; }
  done
  ZIP="$ROOT/dist/DuckovHumanSoldiers.zip"
  rm -f "$ZIP"; (cd "$ROOT/dist" && zip -qr -X "$ZIP" DuckovHumanSoldiers -x '*.DS_Store')
  ls -la "$ZIP"; exit 0
fi

if [[ "${1:-}" == "--no-install" ]]; then
  echo "Собрано в $DIST"; exit 0
fi

# config.ini всегда из проекта: подстройки клавишами игра хранит отдельно (DuckovHumanSoldiers.ini в папке данных)

# Одна команда от root: создать папку мода и синхронизировать её с dist
CMD="mkdir -p ${(qq)DEST} && rsync -a --delete ${(qq)DIST}/ ${(qq)DEST}/ && chown -R $(id -u):$(id -g) ${(qq)DEST} && rm -rf ${(qq)OLD} ${(qq)OLD2}"
# Только sudo из настоящего терминала: окно пароля через osascript не годится,
# macOS запрещает ему менять пакет приложения ("Operation not permitted").
if [[ -w "$DEST" ]] || mkdir -p "$DEST" 2>/dev/null; then
  # Папка мода уже наша: sudo не нужен (у Терминала должно быть право «Управление приложениями»)
  rsync -a --delete "$DIST/" "$DEST/"
elif [[ -t 0 ]] || sudo -n true 2>/dev/null; then
  sudo /bin/sh -c "$CMD"
else
  echo "Нет терминала для sudo. Запустите в окне Терминала:"
  echo "  cd ${(qq)ROOT} && scripts/deploy.sh"
  exit 1
fi
for o in "$OLD" "$OLD2"; do
  if [[ -d "$o" ]]; then echo "ВНИМАНИЕ: осталась старая папка $o, удалите её: sudo rm -rf ${(qq)o}"; fi
done
echo "Установлено в $DEST"
ls -la "$DEST"
