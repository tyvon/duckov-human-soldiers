"""Озвучка src/DuckovHumanSoldiers/voices/phrases.txt нейросетью Chatterbox (локально, MIT).
Запуск: scripts/make-voices-ai.sh [группа/ключ | группа/ключ/NN ...]  (без аргументов — все).
Каждую фразу проверяет распознавание речи (faster-whisper): если нейросеть сказала не то,
пробует ещё раз с другим зерном (до 6 попыток) и оставляет лучший вариант.
Голоса: tools/tts/refs/<имя>.wav — образцы, с которых Chatterbox копирует тембр.
Файлы: voices/<группа>/<ключ>/ai_NN.wav."""
import os, re, sys, glob
import difflib
import torch, torchaudio as ta
import torchaudio.functional as F
from chatterbox.tts import ChatterboxTTS
from chatterbox.tts_turbo import ChatterboxTurboTTS

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
# VOICES_LANG=ru — русская версия: фразы и файлы в voices-ru, модель Chatterbox Multilingual
LANG = os.environ.get("VOICES_LANG", "en")
VDIR = os.path.join(ROOT, "src/DuckovHumanSoldiers/voices" if LANG == "en" else "src/DuckovHumanSoldiers/voices-" + LANG)
OUT = os.environ.get("VOICES_OUT", VDIR)  # куда писать (для пробных вариантов — другая папка)
# TTS_MODEL=classic — исходный Chatterbox с накалом (exaggeration), без тегов эмоций;
# turbo — Chatterbox Turbo с тегами [sigh] [gasp]...
CLASSIC = os.environ.get("TTS_MODEL", "turbo") == "classic"
REFS = os.path.join(ROOT, "art/voice-refs")  # base.wav — голос Chatterbox по умолчанию, kurt.wav — записи kurt
KURT = os.path.join(ROOT, "art/voices-military")

# Голоса групп: (образец, сдвиг высоты в полутонах после синтеза). Все голоса низкие и грубые:
# так попросил Стан 18.12 (эталон — «Son of a…»).
POOLS = {
    # 18.12 вечер: Стан — обычные солдаты слишком низкие («как мегабосс»), нужно чуть выше.
    "bandit": [("base", 0), ("kurt_lo", 0), ("base_lo", 0)],
    "prison": [("kurt_lo", 0), ("kurt_lo", -1)],  # 24.12: Стан — голос base звучит механически, «Face the wall» (kurt_lo) — эталон
    "boss":   [("base_lo5", -2), ("kurt_deep", -2)],
}
# Потолок высоты голоса (медиана, Гц): что выше, опускается (не больше чем на MAX_DROP полутонов).
# Крик естественно выше, поэтому у surprise потолок выше.
CEIL_HZ = {"surprise": 200, "normal": 165, "death": 190}
BOSS_FACTOR = 0.7
MAX_DROP = 6
# Накал: крик при встрече, ровнее в болтовне; смерть — слабо, на выдохе, медленно
STYLE = {"surprise": (0.85, 0.35), "normal": (0.6, 0.45), "death": (0.9, 0.3)}

if LANG == "ru":
    # 24.12 Стан выбрал манеру «спокойнее, с паузой» (проба 5): голос kurt_lo, накал 0.7, cfg 0.5
    POOLS = {
        # Образец интонации — «Слышь, иди сюда, родной» (Стан, 24.12): им же озвучиваются остальные
        "bandit": [("ru_rodnoy", 0), ("ru_rodnoy", 1), ("ru_rodnoy", -1)],
        "prison": [("ru_rodnoy", -1), ("ru_rodnoy", -2)],
        "boss":   [("base_lo5", -2), ("kurt_deep", -2)],
    }
    STYLE = {"surprise": (0.7, 0.5), "normal": (0.7, 0.5), "death": (0.7, 0.5)}

dev = "mps" if torch.backends.mps.is_available() else "cpu"
# Turbo понимает эмоции в тексте: [sigh] [gasp] [cough] [laugh] [chuckle] [groan] и др.
if LANG != "en":
    from chatterbox.mtl_tts import ChatterboxMultilingualTTS
    CLASSIC = True
    model = ChatterboxMultilingualTTS.from_pretrained(device="cpu")  # на MPS многоязычная модель не стабильна
else:
    model = (ChatterboxTTS if CLASSIC else ChatterboxTurboTTS).from_pretrained(device=dev)
sr = model.sr
try:
    from faster_whisper import WhisperModel
    asr = WhisperModel("base.en" if LANG == "en" else "small", device="cpu", compute_type="int8")
except ImportError:
    asr = None
    print("faster-whisper не установлен: фразы не проверяются")

def median_hz(w):
    import numpy as np, librosa
    y = F.resample(w.cpu(), sr, 16000)[0].numpy()
    f0, voiced, prob = librosa.pyin(y, fmin=60, fmax=300, sr=16000)
    f0 = f0[voiced & (prob > 0.5)]  # вздохи и хрипы не в счёт
    return float(np.median(f0)) if len(f0) > 10 else 0.0

def lower(w, group, key):
    """Опустить голос, если он выше потолка для этой ситуации."""
    import math
    ceil = CEIL_HZ.get(key, 140) * (BOSS_FACTOR if group == "boss" else 1)
    hz = median_hz(w)
    if hz <= ceil: return w
    return F.pitch_shift(w.cpu(), sr, max(round(12 * math.log2(ceil / hz)), -MAX_DROP))

def last_breath(w):
    """Предсмертное: глуше (срез верхов) и затухание к концу."""
    w = F.lowpass_biquad(w.cpu(), sr, 3200)
    n = w.shape[1]
    fade = torch.ones(n)
    k = int(n * 0.4)
    fade[n - k:] = torch.linspace(1, 0.15, k)
    return w * fade

def words(t):
    t = re.sub(r"\[\w+\]", " ", t.lower()).replace("ё", "е")
    return re.sub(r"[^a-zа-я ]", " ", t.replace("'", "")).split()

def score(path, text):
    if asr is None: return 1.0
    segs, _ = asr.transcribe(path, beam_size=3, language=None if LANG == "en" else LANG)
    heard = " ".join(s.text for s in segs)
    return difflib.SequenceMatcher(None, words(text), words(heard)).ratio()

def make_refs():
    os.makedirs(REFS, exist_ok=True)
    base = os.path.join(REFS, "base.wav")
    if not os.path.exists(base):
        sys.exit("нет art/voice-refs/base.wav (образец голоса из репозитория)")
    kurt = os.path.join(REFS, "kurt.wav")
    if not os.path.exists(kurt):
        parts = []
        for f in sorted(glob.glob(os.path.join(KURT, "*/human_*.wav"))):
            w, r = ta.load(f)
            parts += [F.resample(w.mean(0, keepdim=True), r, sr), torch.zeros(1, sr // 4)]
        ta.save(kurt, torch.cat(parts, 1)[:, : sr * 12], sr)
    for src, name, st in [("base", "base_lo", -3), ("base", "base_lo5", -5), ("kurt", "kurt_deep", -6)]:
        p = os.path.join(REFS, name + ".wav")
        if not os.path.exists(p) and os.path.exists(os.path.join(REFS, src + ".wav")):
            w, r = ta.load(os.path.join(REFS, src + ".wav"))
            ta.save(p, F.pitch_shift(w, r, st), r)

def sections():
    sec, cur = {}, None
    for line in open(os.path.join(VDIR, "phrases.txt"), encoding="utf-8"):
        line = line.strip()
        if not line or line.startswith("#"): continue
        m = re.fullmatch(r"\[(\w+)/(\w+)\]", line)
        if m: cur = m.groups(); sec[cur] = []; continue
        if cur:
            keep = line.endswith("#keep")
            sec[cur].append((line.removesuffix("#keep").strip(), keep))
    return sec

make_refs()
only = set(sys.argv[1:])
for (group, key), lines in sections().items():
    sec = f"{group}/{key}"
    picks = [n for n in only if n.startswith(sec + "/")]
    if only and sec not in only and not picks: continue
    out = os.path.join(OUT, group, key)
    os.makedirs(out, exist_ok=True)
    todo = [int(n.rsplit("/", 1)[1]) - 1 for n in picks] if picks else range(len(lines))
    if not picks:
        for f in glob.glob(os.path.join(out, "ai_*")):
            n = int(re.search(r"ai_(\d+)", f).group(1)) - 1
            if not (n < len(lines) and lines[n][1]): os.remove(f)
    ex, cfg = STYLE.get(key, (0.6, 0.45))
    pool = POOLS.get(group, POOLS["bandit"])
    for i in todo:
        text, keep = lines[i]
        if keep and not picks and os.path.exists(os.path.join(out, f"ai_{i + 1:02d}.wav")):
            print(f"{sec} {i + 1}/{len(lines)} оставлена: {text}", flush=True); continue
        ref, st = pool[i % len(pool)]
        path = os.path.join(out, f"ai_{i + 1:02d}.wav")
        tmp = path + ".try.wav"
        best = -1.0
        for attempt in range(6):
            torch.manual_seed(1000 + i + 7919 * attempt)
            if CLASSIC:
                spoken = re.sub(r"\s+", " ", re.sub(r"\[\w+\]", "", text)).strip()
                extra = {}
                if LANG != "en":
                    spoken = spoken.replace("'", "\u0301")  # о'па → о́па
                    extra = {"language_id": LANG}
                w = model.generate(spoken, audio_prompt_path=os.path.join(REFS, ref + ".wav"),
                                   exaggeration=ex, cfg_weight=cfg, **extra)
            else:
                w = model.generate(text, audio_prompt_path=os.path.join(REFS, ref + ".wav"))
            if st: w = F.pitch_shift(w.cpu(), sr, st)
            w = lower(w, group, key)
            if key == "death" and not CLASSIC: w = last_breath(w)
            ta.save(tmp, w.cpu(), sr, encoding="PCM_S", bits_per_sample=16)
            sc = score(tmp, text)
            if sc > best: best = sc; os.replace(tmp, path)
            if best >= 0.85: break
        if os.path.exists(tmp): os.remove(tmp)
        print(f"{sec} {i + 1}/{len(lines)} [{ref}{st:+d}] {best:.2f} {text}", flush=True)
