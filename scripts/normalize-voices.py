"""Выравнивает громкость фраз: RMS до TARGET dBFS, пики мягко ограничиваются (tanh).
Запуск: python3 -I scripts/normalize-voices.py <файлы.wav>  (16-bit PCM, перезапись на месте)"""
import array, math, os, sys, wave

TARGET_DB = float(os.environ.get("NORM_DB", "-12"))
CEIL = 0.97

for path in sys.argv[1:]:
    with wave.open(path) as w:
        params = w.getparams()
        data = array.array("h", w.readframes(w.getnframes()))
    if not data:
        continue
    rms = math.sqrt(sum(x * x for x in data) / len(data)) / 32768
    gain = 10 ** (TARGET_DB / 20) / max(rms, 1e-6)
    out = array.array("h", (int(CEIL * math.tanh(x / 32768 * gain) * 32767) for x in data))
    with wave.open(path, "wb") as w:
        w.setparams(params)
        w.writeframes(out.tobytes())
    print(f"{path}: +{20 * math.log10(gain):.1f} dB")
