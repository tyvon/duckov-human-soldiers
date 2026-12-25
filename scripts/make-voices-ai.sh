#!/bin/zsh
# Озвучка фраз нейросетью Chatterbox. Окружение и модель — в tools/tts (не в git).
# Первый запуск ставит окружение: Python 3.11 через uv, chatterbox-tts (~3 ГБ вместе с моделью).
set -euo pipefail
ROOT="${0:A:h:h}"
T="$ROOT/tools/tts"
export UV_PYTHON_INSTALL_DIR="$T/python" UV_CACHE_DIR="$T/uv-cache" HF_HOME="$T/hf" VIRTUAL_ENV="$T/venv"
if [[ ! -x "$T/venv/bin/python" ]]; then
  python3 -m venv "$T/bootstrap" && "$T/bootstrap/bin/pip" -q install uv
  "$T/bootstrap/bin/uv" venv -q --python 3.11 "$T/venv"
  "$T/bootstrap/bin/uv" pip install -q chatterbox-tts faster-whisper "setuptools<81"
fi
MARK="$T/.started"; touch "$MARK"
"$T/venv/bin/python" "$ROOT/scripts/make-voices-ai.py" "$@" 2>&1 | grep -E "^(bandit|prison|boss)/|Error|не установлен"
# Выравнивание громкости только новых файлов (повторное — лишнее сжатие);
# предсмертные тише остальных (на выдохе)
V="$ROOT/src/DuckovHumanSoldiers/voices"; [[ "${VOICES_LANG:-en}" != en ]] && V="$ROOT/src/DuckovHumanSoldiers/voices-$VOICES_LANG"
NEW=( ${(f)"$(find "$V" -name 'ai_*.wav' -newer "$MARK")"} )
LOUD=( ${NEW:#*/death/*} ); QUIET=( ${(M)NEW:#*/death/*} )
(( ${#LOUD} )) && python3 -I "$ROOT/scripts/normalize-voices.py" $LOUD > /dev/null
(( ${#QUIET} )) && NORM_DB=-16 python3 -I "$ROOT/scripts/normalize-voices.py" $QUIET > /dev/null
true
