#!/bin/zsh
# Добавить модель врага из Mixamo: scripts/add-character.sh <файл.fbx> <Имя>
# Имя = имя префаба в бандле = значение правила skin.* в config.ini (Scav, PMC, Killa, ...).
# Файл переносится в art/mixamo/characters/<Имя>.fbx и копируется в Unity-проект.
set -euo pipefail
ROOT="${0:A:h:h}"
[[ $# -eq 2 ]] || { echo "Использование: $0 <файл.fbx> <Имя>"; exit 1; }
SRC="$1"; NAME="$2"
[[ -f "$SRC" ]] || { echo "Нет файла $SRC"; exit 1; }
[[ "$NAME" =~ '^[A-Za-z][A-Za-z0-9_]*$' ]] || { echo "Имя только латиницей, цифрами и _"; exit 1; }
mkdir -p "$ROOT/art/mixamo/characters" "$ROOT/unity/Assets/Art/Mixamo/Characters"
mv -n "$SRC" "$ROOT/art/mixamo/characters/$NAME.fbx"
cp "$ROOT/art/mixamo/characters/$NAME.fbx" "$ROOT/unity/Assets/Art/Mixamo/Characters/$NAME.fbx"
echo "Добавлен $NAME. Дальше: scripts/build-bundle.sh --setup && scripts/deploy.sh"
