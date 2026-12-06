# PitChief voice engine helper: Chatterbox Multilingual (Resemble AI, MIT) behind a line-based JSON protocol.
#
# Started by PitChief (ChatterboxEngine) from its own Python 3.11 environment in %LOCALAPPDATA%\PitChief\voicegen.
# One JSON object per line on stdin, one answer per line on stdout; messages and errors go to stderr. A command's "id" is
# echoed in its answer. Only answers are written to the real stdout: anything the libraries print goes to stderr.
#
#   {"cmd":"hello"}                                     -> {"ok":true,"version":1,"device":"cuda","vram_total_gb":10.0}
#   {"cmd":"voice","sample":"C:\\...\\sample.wav"}      -> {"ok":true,"seconds":21.4} | {"ok":false,"error":"..."}
#   {"cmd":"say","text":"lewa","lang":"pl","out":"C:\\...\\x.wav","temperature":0.5,"cfg":0.3,"speed":1.0,"exaggeration":0.5}
#                                                       -> {"ok":true,"ms":6200,"seconds":2.36} | {"ok":false,"error":"..."}
#   {"cmd":"quit"}                                      -> the process ends
#
# `python voicegen.py --download` only downloads the pinned model revision into HF_HOME and exits.
import json
import sys
import time
import traceback

MODEL_REPO = "ResembleAI/chatterbox"
MODEL_REVISION = "5bb1f6ee58e50c3b8d408bc82a6d3740c2db6e18"
MIN_SAMPLE_SECONDS = 5.0
MAX_SAMPLE_SECONDS = 60.0
VERSION = 1
# Only what ChatterboxMultilingualTTS.from_local reads (the same list as chatterbox.mtl_tts.from_pretrained): about 3 GB
# instead of the whole repository (13 GB, with the English model and other versions).
MODEL_FILES = ["ve.pt", "t3_mtl23ls_v2.safetensors", "s3gen.pt", "grapheme_mtl_merged_expanded_v1.json", "conds.pt", "Cangjie5_TC.json"]


def log(message):
    print(message, file=sys.stderr, flush=True)


# The protocol channel. sys.stdout is pointed at stderr in main(), so that a library's print (e.g. "loaded PerthNet ...")
# never reaches PitChief as an answer.
PROTOCOL = sys.stdout


def answer(obj, cmd=None):
    if isinstance(cmd, dict) and "id" in cmd:
        obj["id"] = cmd["id"]
    PROTOCOL.write(json.dumps(obj) + "\n")
    PROTOCOL.flush()


def download():
    from huggingface_hub import snapshot_download

    path = snapshot_download(repo_id=MODEL_REPO, revision=MODEL_REVISION, allow_patterns=MODEL_FILES)
    log(f"model ready in {path}")


SPEECH_VOCAB_SIZE = 6561


def keep_speech_tokens_only():
    """Chatterbox 0.1.7's multilingual generate() drops only start/stop tokens, while tts.py also drops every token
    from SPEECH_VOCAB_SIZE up. T3 sometimes ends a short phrase with such a token (e.g. "jazda": 7282); s3gen's
    embedding then fails with "CUDA error: device-side assert triggered" and the process's CUDA context is lost."""
    import chatterbox.mtl_tts as mtl

    drop = mtl.drop_invalid_tokens
    if getattr(drop, "keeps_speech_only", False):
        return

    def keep(tokens):
        tokens = drop(tokens)
        return tokens[tokens < SPEECH_VOCAB_SIZE]

    keep.keeps_speech_only = True
    mtl.drop_invalid_tokens = keep


SHORT_PHRASE_FRAMES = 50  # 2 s at 25 speech tokens a second


def keep_short_phrases():
    """Chatterbox 0.1.7's alignment analyzer looks at A[:, :-5], which is empty when the text has 5 tokens or fewer
    ("A", "i", "tak"), so every such phrase failed with "max(): Expected reduction dim 1 to have non-zero size".
    For those texts the analyzer is skipped, as it is for the English model, and speech ends after 2 s."""
    import torch
    from chatterbox.models.t3.inference.alignment_stream_analyzer import AlignmentStreamAnalyzer as Analyzer

    step = Analyzer.step
    if getattr(step, "keeps_short_phrases", False):
        return

    def checked(self, logits, next_token=None):
        first, last = self.text_tokens_slice
        if last - first > 5:
            return step(self, logits, next_token)
        if self.curr_frame_pos >= SHORT_PHRASE_FRAMES:  # without the analyzer nothing else stops a babbling tail
            logits = -(2**15) * torch.ones_like(logits)
            logits[..., self.eos_idx] = 2**15
        self.curr_frame_pos += 1
        return logits

    checked.keeps_short_phrases = True
    Analyzer.step = checked


class Engine:
    def __init__(self):
        self.model = None
        self.torch = None

    def load(self):
        if self.model is not None:
            return
        import torch
        from huggingface_hub import snapshot_download
        from chatterbox.mtl_tts import ChatterboxMultilingualTTS

        keep_speech_tokens_only()
        keep_short_phrases()
        self.torch = torch
        device = "cuda" if torch.cuda.is_available() else "cpu"
        ckpt = snapshot_download(repo_id=MODEL_REPO, revision=MODEL_REVISION, allow_patterns=MODEL_FILES)
        self.model = ChatterboxMultilingualTTS.from_local(ckpt, device)
        self.device = device

    def hello(self, _cmd):
        import torch

        cuda = torch.cuda.is_available()
        vram = torch.cuda.get_device_properties(0).total_memory / 2**30 if cuda else 0.0
        return {"ok": True, "version": VERSION, "device": "cuda" if cuda else "cpu", "vram_total_gb": round(vram, 1)}

    def voice(self, cmd):
        import torchaudio

        sample = cmd["sample"]
        wav, sr = torchaudio.load(sample)
        seconds = wav.shape[-1] / sr
        if seconds < MIN_SAMPLE_SECONDS:
            return {"ok": False, "error": f"sample too short: {seconds:.1f} s (at least {MIN_SAMPLE_SECONDS:.0f} s)"}
        if seconds > MAX_SAMPLE_SECONDS:
            return {"ok": False, "error": f"sample too long: {seconds:.1f} s (at most {MAX_SAMPLE_SECONDS:.0f} s)"}
        self.load()
        self.model.prepare_conditionals(sample, exaggeration=0.5)
        return {"ok": True, "seconds": round(seconds, 2)}

    def say(self, cmd):
        import torchaudio

        self.load()
        started = time.perf_counter()
        wav = self.model.generate(
            cmd["text"],
            language_id=cmd.get("lang", "pl"),
            temperature=float(cmd.get("temperature", 0.5)),
            cfg_weight=float(cmd.get("cfg", 0.3)),
            exaggeration=float(cmd.get("exaggeration", 0.5)),
        )
        speed = float(cmd.get("speed", 1.0))
        if speed != 1.0:
            # Chatterbox has no speed of its own: stretch the recording, keeping its pitch.
            import librosa

            wav = self.torch.from_numpy(librosa.effects.time_stretch(wav.squeeze(0).cpu().numpy(), rate=speed)).unsqueeze(0)
        torchaudio.save(cmd["out"], wav.cpu(), self.model.sr, encoding="PCM_S", bits_per_sample=16)
        return {
            "ok": True,
            "ms": int((time.perf_counter() - started) * 1000),
            "seconds": round(wav.shape[-1] / self.model.sr, 3),
        }


def main():
    if "--download" in sys.argv:
        download()
        return

    sys.stdout = sys.stderr
    engine = Engine()
    handlers = {"hello": engine.hello, "voice": engine.voice, "say": engine.say}
    for line in sys.stdin:
        line = line.strip()
        if not line:
            continue
        try:
            cmd = json.loads(line)
        except json.JSONDecodeError as e:
            answer({"ok": False, "error": f"bad command: {e}"})
            continue
        name = cmd.get("cmd")
        if name == "quit":
            break
        handler = handlers.get(name)
        if handler is None:
            answer({"ok": False, "error": f"unknown command: {name}"}, cmd)
            continue
        try:
            answer(handler(cmd), cmd)
        except Exception as e:  # every failure is an answer; the process keeps running
            log(traceback.format_exc())
            answer({"ok": False, "error": f"{type(e).__name__}: {e}"}, cmd)


if __name__ == "__main__":
    main()
