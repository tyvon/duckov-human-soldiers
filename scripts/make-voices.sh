#!/bin/zsh
# Озвучка фраз из src/DuckovHumanSoldiers/voices/phrases.txt синтезатором macOS (say) в WAV.
# Каждая фраза — двумя случайными мужскими голосами. Файлы: voices/<ключ>/tts_NN.wav
set -euo pipefail
ROOT="${0:A:h:h}"
VDIR="$ROOT/src/DuckovHumanSoldiers/voices"
VOICES=("Daniel" "Fred" "Ralph" "Reed (English (US))" "Eddy (English (US))" "Albert" "Rocko (English (US))")
# Оставляем только установленные голоса
AVAIL=()
for v in "${VOICES[@]}"; do say -v '?' | grep -q "^${v} " && AVAIL+=("$v"); done
(( ${#AVAIL} )) || { echo "Нет ни одного голоса из списка"; exit 1; }
echo "Голоса: ${(j:, :)AVAIL}"
TMP="$(mktemp -d)"
find "$VDIR" -name 'tts_*' -delete
key=""; typeset -A count
while IFS= read -r line; do
  [[ -z "$line" || "$line" == \#* ]] && continue
  if [[ "$line" == \[*\] ]]; then key="${line:1:-1}"; mkdir -p "$VDIR/$key"; continue; fi
  [[ -n "$key" ]] || continue
  for n in 1 2; do
    v="${AVAIL[$(( RANDOM % ${#AVAIL} + 1 ))]}"
    rate=$(( 185 + RANDOM % 40 ))
    i=$(( ${count[$key]:-0} + 1 )); count[$key]=$i
    say -v "$v" -r $rate -o "$TMP/p.aiff" -- "$line"
    afconvert -f WAVE -d LEI16@44100 -c 1 "$TMP/p.aiff" "$VDIR/$key/$(printf 'tts_%02d.wav' $i)"
  done
done < "$VDIR/phrases.txt"
rm -rf "$TMP"
# Выравнивание громкости (синтезатор пишет тихо и неровно)
python3 -I "$ROOT/scripts/normalize-voices.py" "$VDIR"/*/tts_*.wav > /dev/null
for k in ${(k)count}; do echo "$k: ${count[$k]} файлов"; done
