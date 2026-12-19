"""Local VoiceDesign worker with the Zarek v1 voice protocol."""

import argparse
from contextlib import redirect_stdout
from hashlib import file_digest, sha256
import importlib.util
import json
import logging
import os
from pathlib import Path
import re
import stat
import sys
from time import perf_counter, process_time
import wave

from catalog import VoiceFault
from engines import MAX_WAV, NO_SOCKET_CODE
from service import MAX_LINE, request, unique_object
from text import MAX_TEXT, chunks, normalize


RATE = 24000
ENGINE = "qwen3-tts"
READY_FILE = "qwen-validated-v1.json"
TEST_TEXT = (
    "¡Hola, Luna_27! ¿Listos para la partida? Gracias por las cinco rosas. Vamos dos a uno, equipo. "
    "Si se abre el camino por la derecha, nos reunimos en la torre y esperamos a Sofía antes de avanzar."
)
ENVIRONMENT = {"HF_HUB_OFFLINE": "1", "TRANSFORMERS_OFFLINE": "1", "HF_HUB_DISABLE_TELEMETRY": "1",
               "TOKENIZERS_PARALLELISM": "false"}
LOG = logging.getLogger("zarek.qwen")


def atomic_json(path, data):
    part = path.with_suffix(".part")
    try:
        with part.open("x", encoding="utf-8") as stream:
            json.dump(data, stream, ensure_ascii=True, indent=2, allow_nan=False)
            stream.write("\n")
        os.replace(part, path)
    finally:
        part.unlink(missing_ok=True)


class VoiceDesignBundle:
    def __init__(self, manifest, directory):
        raw = manifest.read_bytes()
        spec = json.loads(raw, object_pairs_hook=unique_object)
        if spec["version"] != 1 or spec["engine"] != ENGINE:
            raise VoiceFault("manifest_invalid")
        self.directory = directory.resolve()
        self.mark = self.directory / READY_FILE
        self.tag = sha256(raw).hexdigest()
        self.model = spec["model"]
        self.revision = spec["revision"]
        self.render_revision = self.revision + ":" + self.tag
        self.source = f"https://huggingface.co/{self.model}/tree/{self.revision}"
        self.license = spec["license"]
        self.assets = spec["assets"]
        self.voices = {voice["id"]: voice for voice in spec["voices"]}

    def disk_stamp(self):
        try:
            paths = [self.directory, self.directory / "speech_tokenizer", self.mark]
            paths.extend(self.directory / name for name in self.assets)
            return tuple((file.st_size, file.st_mtime_ns, file.st_ctime_ns)
                         for file in (path.lstat() for path in paths))
        except OSError:
            return None

    def verify(self):
        accepted = set(self.assets) | {READY_FILE}
        for candidate in self.directory.rglob("*"):
            name = candidate.relative_to(self.directory).as_posix()
            if name not in accepted and name != "speech_tokenizer":
                raise VoiceFault("model_format")
        for name, expected in self.assets.items():
            if not re.fullmatch(r"(?:speech_tokenizer/)?[a-zA-Z0-9][a-zA-Z0-9_.-]*", name):
                raise VoiceFault("manifest_invalid")
            target = self.directory / name
            if target.resolve() != target or target.is_symlink():
                raise VoiceFault("model_path")
            if not target.is_file():
                raise VoiceFault("model_missing")
            if target.stat().st_size != expected["bytes"]:
                raise VoiceFault("model_corrupt")
            with target.open("rb") as handle:
                if file_digest(handle, "sha256").hexdigest() != expected["sha256"]:
                    raise VoiceFault("model_corrupt")

    def validated_ids(self):
        if self.mark.is_symlink():
            return set()
        try:
            if self.mark.stat().st_size > 65536:
                return set()
            data = json.loads(self.mark.read_text(encoding="utf-8"), object_pairs_hook=unique_object)
            if data["manifestSha256"] == self.tag and data["revision"] == self.revision:
                return {voice_id for voice_id in data["voices"] if voice_id in self.voices}
        except (OSError, ValueError, KeyError, TypeError):
            pass
        return set()

    def profiles(self, installed):
        main = self.assets["model.safetensors"]
        return [{
            **{key: voice[key] for key in ("id", "name", "gender", "description")},
            "engine": ENGINE, "locale": "es-419", "sampleRate": RATE,
            "license": self.license, "source": self.source, "model": self.model, "revision": self.render_revision,
            "size": main["bytes"], "sha256": main["sha256"], "installed": voice["id"] in installed,
            "highQuality": True,
        } for voice in self.voices.values()]


class VoiceDesign:
    def __init__(self, bundle):
        self.bundle = bundle
        self.model = None
        self.torch = None

    def provider_available(self):
        if importlib.util.find_spec("qwen_tts") is None:
            return False
        with redirect_stdout(sys.stderr):
            import torch
        self.torch = torch
        return torch.cuda.is_available() and torch.cuda.is_bf16_supported()

    def load(self):
        if self.model is not None:
            return 0.0
        if not self.provider_available():
            raise VoiceFault("gpu_unavailable")
        started = perf_counter()
        with redirect_stdout(sys.stderr):
            from qwen_tts import Qwen3TTSModel

            self.model = Qwen3TTSModel.from_pretrained(
                str(self.bundle.directory), local_files_only=True, trust_remote_code=False,
                use_safetensors=True, device_map="cuda:0", dtype=self.torch.bfloat16, attn_implementation="sdpa",
            )
        return round((perf_counter() - started) * 1000, 3)

    def unload(self):
        self.model = None
        if self.torch is not None and self.torch.cuda.is_initialized():
            self.torch.cuda.empty_cache()

    def synthesize(self, voice, text, speed, output):
        import numpy as np
        import psutil

        text = normalize(text)
        if not text:
            raise VoiceFault("empty_text")
        if output.exists() or output.is_symlink():
            raise VoiceFault("audio_path")
        temporary = output.with_suffix(".part")
        if temporary.exists() or temporary.is_symlink():
            raise VoiceFault("audio_path")
        load_ms = self.load()
        self.torch.cuda.reset_peak_memory_stats()
        started = perf_counter()
        cpu_start = process_time()
        first = None
        frames = 0
        prompt = voice["instruct"]
        if speed != 1:
            prompt += " Speak more slowly with deliberate pauses." if speed < 1 else " Speak briskly with short pauses."
        try:
            with temporary.open("xb") as file, wave.open(file, "wb") as wav:
                wav.setparams((1, 2, RATE, 0, "NONE", "not compressed"))
                for piece in chunks(text):
                    self.torch.manual_seed(voice["seed"])
                    with self.torch.inference_mode(), redirect_stdout(sys.stderr):
                        audio, rate = self.model.generate_voice_design(
                            text=piece, language="Spanish", instruct=prompt, max_new_tokens=min(2048, 96 + 3 * len(piece)),
                        )
                    samples = np.asarray(audio[0], dtype=np.float32).reshape(-1)
                    if rate != RATE or not samples.size or not np.isfinite(samples).all() or np.max(np.abs(samples)) < 0.001:
                        raise VoiceFault("audio_invalid")
                    if frames:
                        wav.writeframesraw(b"\0" * 5760)
                        frames += 2880
                    frames += samples.size
                    if frames * 2 > MAX_WAV - 44:
                        raise VoiceFault("audio_too_large")
                    wav.writeframesraw((np.clip(samples, -1, 1) * 32767).astype("<i2").tobytes())
                    if first is None:
                        first = round((perf_counter() - started) * 1000, 3)
            os.replace(temporary, output)
        finally:
            temporary.unlink(missing_ok=True)
        elapsed = perf_counter() - started
        seconds = frames / RATE
        return {
            "engine": ENGINE, "provider": "CUDA", "voiceId": voice["id"], "model": self.bundle.model,
            "revision": self.bundle.render_revision,
            "loadMs": load_ms, "synthesisMs": round(elapsed * 1000, 3), "firstChunkMs": first,
            "seconds": seconds, "bytes": output.stat().st_size, "rtf": round(elapsed / seconds, 4),
            "cpuMs": round((process_time() - cpu_start) * 1000, 3),
            "ramMiB": round(psutil.Process().memory_info().rss / 1048576, 1),
            "vramPeakAllocatedMiB": round(self.torch.cuda.max_memory_allocated() / 1048576, 1),
            "vramPeakReservedMiB": round(self.torch.cuda.max_memory_reserved() / 1048576, 1),
        }


def perform(op, args, identifier, bundle, engine, ready, directory):
    if op in ("initialize", "getCapabilities"):
        return {"python": sys.version.split()[0], "pid": os.getpid(),
                "providers": ["CUDA"] if ready else [], "maxText": MAX_TEXT, "highQuality": bool(ready)}
    if op == "listEngines":
        return [{"id": ENGINE, "available": bool(ready)}]
    if op == "listVoices":
        return bundle.profiles(ready)
    if op == "getMetrics":
        return {"provider": "CUDA" if ready else None, "loaded": engine.model is not None}
    if op in ("unloadVoice", "shutdown"):
        engine.unload()
        return {"ready": True}
    if op == "health":
        return {"ready": bool(ready)}
    if op == "cancel":
        return {"accepted": False}
    if op not in ("voiceIdentity", "loadVoice", "synthesize"):
        raise VoiceFault("protocol")
    voice_id = args["voiceId"]
    if voice_id not in ready:
        raise VoiceFault("voice_unavailable")
    if args["mode"] == "cpu":
        raise VoiceFault("gpu_unavailable")
    if op == "voiceIdentity":
        return {"model": bundle.model, "revision": bundle.render_revision}
    if op == "loadVoice":
        return {"ready": True, "loadMs": engine.load()}
    return engine.synthesize(bundle.voices[voice_id], args["text"], args["speed"], directory / (identifier + ".wav"))


def serve(bundle, engine, directory):
    stamp = None
    ready = set()
    try:
        while raw := sys.stdin.buffer.readline(MAX_LINE + 1):
            identifier = None
            data = None
            try:
                if len(raw) > MAX_LINE:
                    while raw and not raw.endswith(b"\n"):
                        raw = sys.stdin.buffer.readline(MAX_LINE + 1)
                    raise VoiceFault("protocol")
                data = request(raw)
                identifier = data["id"]
                current = bundle.disk_stamp()
                if current != stamp:
                    stamp = current
                    engine.unload()
                    ready = bundle.validated_ids() if stamp is not None else set()
                    if ready:
                        try:
                            bundle.verify()
                            if not engine.provider_available():
                                ready.clear()
                        except Exception as error:
                            LOG.warning("qwen_readiness_failed %s", type(error).__name__)
                            ready.clear()
                result = perform(data["op"], data["args"], identifier, bundle, engine, ready, directory)
                response = {"ok": True, "result": result}
            except VoiceFault as error:
                response = {"ok": False, "error": str(error) if identifier else "protocol"}
            except (ValueError, UnicodeError, RecursionError) as error:
                response = {"ok": False, "error": "engine_failed" if identifier else "protocol"}
                if identifier:
                    LOG.warning("qwen_operation_failed %s", type(error).__name__)
                    engine.unload()
            except Exception as error:
                LOG.warning("qwen_operation_failed %s", type(error).__name__)
                engine.unload()
                response = {"ok": False, "error": "engine_failed"}
            print(json.dumps({"v": 1, "id": identifier, **response}, allow_nan=False), flush=True)
            if data and data["op"] == "shutdown":
                break
    finally:
        engine.unload()


def validate(bundle, engine, target, directory, report):
    bundle.verify()
    ready = bundle.validated_ids()
    requested = bundle.voices.keys() if "all" in target else dict.fromkeys(target)
    results = {}
    for voice_id in requested:
        try:
            output = directory / (voice_id.replace(".", "-") + ".wav")
            results[voice_id] = {"status": "PASS", **engine.synthesize(bundle.voices[voice_id], TEST_TEXT, 1, output)}
            ready.add(voice_id)
            atomic_json(bundle.mark, {"manifestSha256": bundle.tag, "revision": bundle.revision, "voices": sorted(ready)})
        except Exception as error:
            LOG.exception("qwen_validation_failed %s %s", voice_id, type(error).__name__)
            results[voice_id] = {"status": "FAIL", "error": str(error) if isinstance(error, VoiceFault) else type(error).__name__}
            engine.unload()
        print(json.dumps({voice_id: results[voice_id]}, allow_nan=False), flush=True)
    if report is not None:
        atomic_json(report, {"text": TEST_TEXT, "revision": bundle.revision, "results": results})
    return 0 if all(result["status"] == "PASS" for result in results.values()) else 1


def main():
    parser = argparse.ArgumentParser()
    for name in ("manifest", "models", "output"):
        parser.add_argument("--" + name, type=Path, required=True)
    parser.add_argument("--probe", action="append", help="Profile ID or all. Repeat to select several profiles.")
    parser.add_argument("--report", type=Path)
    args = parser.parse_args()
    logging.basicConfig(stream=sys.stderr, format="%(levelname)s %(message)s", level=logging.WARNING)
    os.environ.update(ENVIRONMENT)
    exec(NO_SOCKET_CODE)
    output = args.output.resolve(strict=True)
    if output != args.output.absolute() or not stat.S_ISDIR(output.stat().st_mode):
        raise VoiceFault("audio_path")
    bundle = VoiceDesignBundle(args.manifest, args.models)
    engine = VoiceDesign(bundle)
    if args.probe:
        if any(voice_id != "all" and voice_id not in bundle.voices for voice_id in args.probe):
            parser.error("Unknown probe voice")
        try:
            return validate(bundle, engine, args.probe, output, args.report)
        finally:
            engine.unload()
    serve(bundle, engine, output)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
