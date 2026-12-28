"""Worker IPC v1 para convertir un WAV base mediante RVC local."""

import argparse
import json
import logging
import os
import queue
import re
import stat
import sys
import threading
from pathlib import Path

from catalog import VoiceFault
from rvc_backend import Bundle, Converter, object_pairs, read_json

ID = re.compile(r"[a-f0-9]{32}\Z")
MAX_LINE = 65536
MODES = ("auto", "cpu", "gpu", "gaming", "quality")
LIGHT = {"initialize", "getCapabilities", "health", "listVoices", "listEngines", "getMetrics", "shutdown"}
LOG = logging.getLogger("zarek.rvc")


def parse(line):
    if len(line) > MAX_LINE or not line.endswith(b"\n"):
        raise VoiceFault("protocol")
    item = json.loads(line.decode("utf-8"), object_pairs_hook=object_pairs)
    if (not isinstance(item, dict) or item.keys() != {"v", "id", "op", "args"}
            or type(item["v"]) is not int or item["v"] != 1 or not isinstance(item["id"], str)
            or not ID.fullmatch(item["id"]) or not isinstance(item["op"], str) or not isinstance(item["args"], dict)):
        raise VoiceFault("protocol")
    op, args = item["op"], item["args"]
    if op in LIGHT or op == "unloadVoice":
        if args:
            raise VoiceFault("protocol")
    elif op == "cancel":
        if args.keys() != {"target"} or not isinstance(args["target"], str) or not ID.fullmatch(args["target"]):
            raise VoiceFault("parameters")
    elif op in ("loadVoice", "voiceIdentity", "convert"):
        required = {"voiceId", "mode", "pitch"} if op == "convert" else {"voiceId", "mode"}
        optional = {"indexRate", "protect"} if op == "convert" else set()
        if (not required <= args.keys() or not args.keys() <= required | optional
                or not isinstance(args["voiceId"], str) or not 1 <= len(args["voiceId"]) <= 80
                or args["mode"] not in MODES):
            raise VoiceFault("parameters")
        for key, low, high, default in (("pitch", -24, 24, 0), ("indexRate", 0, 1, 0), ("protect", 0, 0.5, 0.33)):
            value = args.get(key, default)
            if type(value) not in (int, float) or not low <= value <= high:
                raise VoiceFault("parameters")
    else:
        raise VoiceFault("protocol")
    return item


class Server:
    def __init__(self, bundle, converter, output):
        self.bundle = bundle
        self.converter = converter
        self.output = output
        self.active = None
        self.complete = 0
        self.failed = 0
        self.lock = threading.Lock()
        self.writing = threading.Lock()
        self.jobs = queue.Queue()
        self.cuda_available = converter.torch.cuda.is_available()

    def reply(self, identity, result=None, error=None):
        reply = {"v": 1, "id": identity, "ok": error is None,
                 "result" if error is None else "error": result if error is None else error}
        with self.writing:
            sys.stdout.buffer.write(json.dumps(reply, ensure_ascii=True, allow_nan=False).encode("utf-8") + b"\n")
            sys.stdout.buffer.flush()

    def dispatch(self, message):
        identity, op, args = message["id"], message["op"], message["args"]
        if op in ("initialize", "getCapabilities"):
            providers = ["CPU", "CUDA"] if self.cuda_available else ["CPU"]
            self.reply(identity, {"python": sys.version.split()[0], "pid": os.getpid(), "providers": providers,
                                  "maxText": 8000, "highQuality": False})
        elif op == "listVoices":
            self.reply(identity, list(self.bundle.profiles(self.cuda_available)))
        elif op == "listEngines":
            self.reply(identity, [{"id": "rvc", "available": any(v["installed"] for v in self.bundle.profiles(self.cuda_available))}])
        elif op == "getMetrics":
            with self.lock:
                self.reply(identity, {"generated": self.complete, "failed": self.failed})
        elif op in ("health", "shutdown"):
            self.reply(identity, {"ready": True})
        else:
            with self.lock:
                if op == "cancel":
                    accepted = self.active is not None and self.active[0] == args["target"]
                    if accepted:
                        self.active[1].set()
                    self.reply(identity, {"accepted": accepted})
                elif self.active is not None:
                    self.reply(identity, error="busy")
                else:
                    stop = threading.Event()
                    self.active = identity, stop
                    self.jobs.put((identity, op, args, stop))

    def work(self, identity, op, args, stop):
        result = None
        error = None
        temporary = self.output / (identity + ".part")
        final = self.output / (identity + ".wav")
        try:
            if op == "unloadVoice":
                self.converter.unload()
                result = {"ready": True}
            else:
                voice = self.bundle.voice(args["voiceId"])
                if not any(v["id"] == voice["id"] and v["installed"] for v in self.bundle.profiles(self.cuda_available)):
                    raise VoiceFault("voice_missing")
                if op == "voiceIdentity":
                    self.bundle.verify_voice(voice)
                    result = self.bundle.identity(voice)
                elif op == "loadVoice":
                    result = {"loadMs": self.converter.load(voice, args["mode"], voice.get("indexRate", 0), stop), "ready": True}
                else:
                    if os.path.lexists(temporary) or os.path.lexists(final):
                        raise VoiceFault("audio_path")
                    result = self.converter.convert(voice, args["mode"], self.output / (identity + ".input.wav"),
                                                    temporary, args["pitch"], args.get("indexRate", voice.get("indexRate", 0)),
                                                    args.get("protect", voice.get("protect", 0.33)), stop)
                    if stop.is_set():
                        raise VoiceFault("cancelled")
                    os.replace(temporary, final)
                    result |= {**self.bundle.identity(voice), "voiceId": voice["id"], "engine": "rvc",
                               "synthesisMs": result["conversionMs"]}
        except VoiceFault as issue:
            error = str(issue)
        except FileNotFoundError:
            error = "model_missing"
        except (ValueError, KeyError, TypeError):
            error = "model_invalid"
        except Exception as issue:
            LOG.warning("rvc_operation_failed %s", type(issue).__name__)
            error = "engine_failed"
            self.converter.unload()
        finally:
            if op == "convert":
                temporary.unlink(missing_ok=True)
            with self.lock:
                if op == "convert" and error is None:
                    self.complete += 1
                elif error is not None and error != "cancelled":
                    self.failed += 1
                self.active = None
        self.reply(identity, result, error)

    def read(self, stream):
        try:
            while line := stream.readline(MAX_LINE + 1):
                if len(line) > MAX_LINE:
                    while line and not line.endswith(b"\n"):
                        line = stream.readline(MAX_LINE + 1)
                    self.reply(None, error="protocol")
                    continue
                try:
                    message = parse(line)
                except (ValueError, UnicodeError, RecursionError, VoiceFault):
                    self.reply(None, error="protocol")
                    continue
                self.dispatch(message)
                if message["op"] == "shutdown":
                    break
        finally:
            with self.lock:
                if self.active is not None:
                    self.active[1].set()
            self.jobs.put(None)

    def run(self, stream):
        # Keep PyTorch inference on the main thread on Windows. The pipe still
        # accepts cancellation while the model is running.
        reader = threading.Thread(target=self.read, args=(stream,), daemon=True)
        reader.start()
        try:
            while job := self.jobs.get():
                self.work(*job)
        finally:
            self.converter.unload()


def disallow_network(event, _):
    if event.startswith("socket."):
        raise PermissionError("red deshabilitada en el motor RVC")


def validate(bundle, converter, args):
    voice = bundle.voice(args.validate_voice)
    output = args.output / ("rvc-validation-" + args.mode + ".wav")
    temporary = output.with_suffix(".part")
    if os.path.lexists(temporary) or output.is_symlink():
        raise VoiceFault("audio_path")
    try:
        result = converter.convert(voice, args.mode, args.validate_input, temporary, args.pitch, args.index_rate)
        os.replace(temporary, output)
    finally:
        temporary.unlink(missing_ok=True)
    identity = bundle.identity(voice)
    proofs = ["verified-voices.json"]
    if result["provider"] == "CUDA":
        proofs.append("verified-gpu-voices.json")
    for name in proofs:
        proof_file = bundle.root / name
        proof = bundle.proof(name)
        proof[voice["id"]] = identity["revision"]
        stage = proof_file.with_suffix(".part")
        with stage.open("x", encoding="utf-8") as stream:
            json.dump(proof, stream, ensure_ascii=True, indent=2)
        stage.replace(proof_file)
    print(json.dumps({**result, **identity, "voiceId": voice["id"], "engine": "rvc", "file": str(output)},
                     ensure_ascii=True, allow_nan=False), flush=True)


def verified_directory(path):
    info = path.lstat()
    if (not stat.S_ISDIR(info.st_mode)
            or getattr(info, "st_file_attributes", 0) & stat.FILE_ATTRIBUTE_REPARSE_POINT):
        raise VoiceFault("audio_path")
    return path.resolve(strict=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--manifest", type=Path, required=True)
    parser.add_argument("--models", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--validate-input", type=Path)
    parser.add_argument("--validate-voice", default="rvc.saisho-utane")
    parser.add_argument("--mode", choices=MODES, default="cpu")
    parser.add_argument("--pitch", type=float, default=0)
    parser.add_argument("--index-rate", type=float, default=0)
    args = parser.parse_args()
    if not -24 <= args.pitch <= 24 or not 0 <= args.index_rate <= 1:
        parser.error("parámetros RVC fuera de límites")
    os.environ.update(HF_HUB_OFFLINE="1", TRANSFORMERS_OFFLINE="1", RVC_CUDA_GRAPH="0",
                      TORCH_FORCE_WEIGHTS_ONLY_LOAD="1", OPENBLAS_NUM_THREADS="2")
    sys.addaudithook(disallow_network)
    logging.basicConfig(stream=sys.stderr, format="%(levelname)s %(message)s", level=logging.WARNING)
    args.output = verified_directory(args.output)
    bundle = Bundle(verified_directory(args.models), args.manifest)
    converter = Converter(bundle)
    if args.validate_input is not None:
        validate(bundle, converter, args)
        return
    Server(bundle, converter, args.output).run(sys.stdin.buffer)


if __name__ == "__main__":
    main()
