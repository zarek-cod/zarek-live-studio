import argparse
import concurrent.futures
import importlib.util
import json
import logging
import os
import re
import stat
import sys
import threading
import wave
from pathlib import Path

from catalog import Catalog, VoiceFault
from engines import KokoroEngine, MAX_WAV, NO_SOCKET_CODE, PiperEngine, cancelled, ms
from text import MAX_TEXT, normalize

MAX_LINE = 65536
ID = re.compile(r"[a-f0-9]{32}\Z")
MODES = ("auto", "cpu", "gaming", "quality", "gpu")
ARGUMENTS = {
    "initialize": set(), "getCapabilities": set(), "listEngines": set(), "listVoices": set(),
    "health": set(), "getMetrics": set(), "unloadVoice": set(), "shutdown": set(),
    "loadVoice": {"voiceId", "mode"}, "voiceIdentity": {"voiceId", "mode"},
    "synthesize": {"voiceId", "mode", "text", "speed"}, "cancel": {"target"},
}
LOG = logging.getLogger("zarek.voice")


def unique_object(pairs):
    obj = {}
    for key, value in pairs:
        if key in obj:
            raise ValueError("duplicate field")
        obj[key] = value
    return obj


def request(raw):
    if len(raw) > MAX_LINE or not raw.endswith(b"\n"):
        raise VoiceFault("message_too_large")
    data = json.loads(raw.decode("utf-8"), object_pairs_hook=unique_object)
    if not isinstance(data, dict) or data.keys() != {"v", "id", "op", "args"}:
        raise VoiceFault("protocol")
    op, args = data["op"], data["args"]
    if type(data["v"]) != int or data["v"] != 1 or not isinstance(data["id"], str) or not ID.fullmatch(data["id"]):
        raise VoiceFault("protocol")
    if not isinstance(op, str) or op not in ARGUMENTS or not isinstance(args, dict) or args.keys() != ARGUMENTS[op]:
        raise VoiceFault("protocol")
    if op in ("loadVoice", "voiceIdentity", "synthesize") and (
        not isinstance(args["voiceId"], str) or not 1 <= len(args["voiceId"]) <= 80 or args["mode"] not in MODES
    ):
        raise VoiceFault("parameters")
    if op == "cancel" and (not isinstance(args["target"], str) or not ID.fullmatch(args["target"])):
        raise VoiceFault("parameters")
    if op == "synthesize" and (
        not isinstance(args["text"], str) or len(args["text"]) > MAX_TEXT or type(args["speed"]) not in (int, float)
        or not 0.75 <= args["speed"] <= 2.0
    ):
        raise VoiceFault("parameters")
    return data


class Server:
    def __init__(self, catalog, output, network_guard, cuda_requested=False):
        self.catalog = catalog
        self.output = output
        self.engines = {"kokoro": KokoroEngine(catalog), "piper": PiperEngine(catalog, network_guard)}
        self.cuda_ready = cuda_requested and self.engines["kokoro"].probe_cuda()
        self.executor = concurrent.futures.ThreadPoolExecutor(max_workers=1)
        self.gate = threading.Lock()
        self.pipe = threading.Lock()
        self.active = None
        self.last_used = None
        self.timer = None
        self.total = 0
        self.failed = 0

    def reply(self, identifier, value=None, code=None):
        message = {"v": 1, "id": identifier, "ok": code is None,
                   "result" if code is None else "error": value if code is None else code}
        with self.pipe:
            sys.stdout.buffer.write(json.dumps(message, ensure_ascii=True, allow_nan=False).encode("utf-8") + b"\n")
            sys.stdout.buffer.flush()

    def lightweight(self, op, args):
        if op == "listVoices":
            return list(self.catalog.profiles())
        if op == "listEngines":
            return [{"id": name, "available": self.catalog.installed_engine(name)} for name in self.engines]
        if op in ("initialize", "getCapabilities"):
            return {"python": sys.version.split()[0], "pid": os.getpid(), "providers": ["CPU", "CUDA"] if self.cuda_ready else ["CPU"],
                    "maxText": MAX_TEXT, "highQuality": self.catalog.present("kokoro-v1.0.onnx")}
        if op == "getMetrics":
            with self.gate:
                piper = self.engines["piper"].process
                return {"generated": self.total, "failed": self.failed, "piperPid": piper.pid if piper else None}
        if op == "cancel":
            with self.gate:
                active = self.active
                if active and active[0] == args["target"]:
                    active[1].set()
                    return {"accepted": True}
            return {"accepted": False}
        return {"ready": True}

    def dispatch(self, message):
        identifier, op, args = message["id"], message["op"], message["args"]
        if op not in ("loadVoice", "voiceIdentity", "synthesize", "unloadVoice"):
            self.reply(identifier, self.lightweight(op, args))
            return
        with self.gate:
            if self.active:
                self.reply(identifier, code="busy")
                return
            if self.timer:
                self.timer.cancel()
            stop = threading.Event()
            self.active = (identifier, stop)
            self.executor.submit(self.work, identifier, op, args, stop)

    def expire(self):
        with self.gate:
            if not self.active:
                if self.last_used:
                    self.engines[self.last_used].unload()
                self.last_used = None

    def work(self, identifier, op, args, stop):
        code = None
        result = None
        path = self.output / (identifier + ".wav")
        temporary = self.output / (identifier + ".part")
        try:
            if op == "unloadVoice":
                if self.last_used:
                    self.engines[self.last_used].unload()
                self.last_used = None
                result = {"ready": True}
            else:
                result = self.voice_operation(op, args, path, temporary, stop)
        except VoiceFault as error:
            code = str(error)
        except Exception as error:
            LOG.warning("voice_operation_failed %s win=%s", type(error).__name__, getattr(error, "winerror", None))
            code = "engine_failed"
        finally:
            if op == "synthesize":
                temporary.unlink(missing_ok=True)
            with self.gate:
                if op == "synthesize" and code is None:
                    self.total += 1
                elif code is not None and code != "cancelled":
                    self.failed += 1
                self.active = None
                self.timer = threading.Timer(300, self.expire)
                self.timer.daemon = True
                self.timer.start()
        self.reply(identifier, result, code)

    def voice_operation(self, op, args, path, temp, stop):
        voice = self.catalog.find(args["voiceId"])
        mode = args["mode"]
        engine_name = voice["engine"]
        if mode == "gpu" and (not self.cuda_ready or engine_name != "kokoro"):
            raise VoiceFault("gpu_unavailable")
        if op == "voiceIdentity":
            if not self.catalog.installed_engine(engine_name):
                raise VoiceFault("engine_missing")
            return self.catalog.identity(voice, mode, verify=True)
        if self.last_used and self.last_used != engine_name:
            self.engines[self.last_used].unload()
        self.last_used = engine_name
        engine = self.engines[engine_name]
        if op == "loadVoice":
            load = engine.load(voice, mode)
            return {"loadMs": load, "ready": True}
        text = normalize(args["text"])
        if not text:
            raise VoiceFault("empty_text")
        cancelled(stop)
        if path.exists() or temp.exists() or path.is_symlink() or temp.is_symlink():
            raise VoiceFault("audio_path")
        metrics = engine.synthesize(voice, mode, text, args["speed"], temp, stop)
        cancelled(stop)
        count = temp.stat().st_size
        if count > MAX_WAV:
            raise VoiceFault("audio_too_large")
        with wave.open(str(temp), "rb") as wav:
            duration = wav.getnframes() / wav.getframerate()
            if wav.getnchannels() != 1 or wav.getsampwidth() != 2 or duration <= 0:
                raise VoiceFault("audio_invalid")
        os.replace(temp, path)
        return {**metrics, **self.catalog.identity(voice, mode), "engine": engine_name,
                "voiceId": voice["id"], "seconds": duration, "bytes": count}

    def close(self):
        with self.gate:
            if self.active:
                self.active[1].set()
            if self.timer:
                self.timer.cancel()
        self.executor.shutdown(wait=True)
        if self.last_used:
            self.engines[self.last_used].unload()


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--manifest", type=Path, required=True)
    parser.add_argument("--models", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    logging.basicConfig(stream=sys.stderr, format="%(levelname)s %(message)s", level=logging.WARNING)
    guard = os.environ.get("ZAREK_VOICE_NO_NETWORK") == "1"
    if guard:
        exec(NO_SOCKET_CODE)
    # Native DLL initialization must finish before the main thread waits on Windows pipe I/O.
    if importlib.util.find_spec("kokoro_onnx") is not None:
        import kokoro_onnx
    output = args.output.resolve(strict=True)
    if args.output.is_symlink() or not stat.S_ISDIR(output.stat().st_mode):
        raise VoiceFault("audio_path")
    server = Server(Catalog(args.manifest, args.models), output, guard,
                    cuda_requested=os.environ.get("ZAREK_VOICE_CUDA") == "1")
    try:
        while raw := sys.stdin.buffer.readline(MAX_LINE + 1):
            if len(raw) > MAX_LINE:
                while not raw.endswith(b"\n") and raw:
                    raw = sys.stdin.buffer.readline(MAX_LINE + 1)
                server.reply(None, code="message_too_large")
                continue
            try:
                data = request(raw)
            except (ValueError, UnicodeError, RecursionError, VoiceFault):
                server.reply(None, code="protocol")
                continue
            server.dispatch(data)
            if data["op"] == "shutdown":
                break
    finally:
        server.close()


if __name__ == "__main__":
    main()
