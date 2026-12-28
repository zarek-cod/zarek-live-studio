"""Exercise a prepared RVC worker over IPC and retain the measured WAV and metrics."""

import argparse
import json
import math
import queue
import shutil
import statistics
import subprocess
import sys
import tempfile
import threading
import time
import uuid
import wave
from pathlib import Path

VOICE = "rvc.saisho-utane"


class Worker:
    def __init__(self, args, work):
        self.child = subprocess.Popen([sys.executable, str(args.service), "--manifest", str(args.manifest),
                                       "--models", str(args.models), "--output", str(work)],
                                      stdin=subprocess.PIPE, stdout=subprocess.PIPE, encoding="utf-8")
        self.received = queue.Queue()
        self.work = work
        threading.Thread(target=self.read, daemon=True).start()

    def read(self):
        try:
            for line in self.child.stdout:
                self.received.put(json.loads(line))
        finally:
            self.received.put(None)

    def write(self, op, args=None, identity=None):
        identity = identity or uuid.uuid4().hex
        request = {"v": 1, "id": identity, "op": op, "args": args or {}}
        self.child.stdin.write(json.dumps(request, ensure_ascii=True) + "\n")
        self.child.stdin.flush()
        return identity

    def reply(self):
        response = self.received.get(timeout=120)
        if response is None:
            raise RuntimeError("el proceso RVC terminó antes de responder")
        return response

    def call(self, op, args=None, identity=None, error=None):
        identity = self.write(op, args, identity)
        response = self.reply()
        assert response["id"] == identity and response["ok"] == (error is None), response
        if error is not None:
            assert response["error"] == error, response
        return response.get("result")

    def input(self, source):
        identity = uuid.uuid4().hex
        shutil.copyfile(source, self.work / (identity + ".input.wav"))
        return identity

    def close(self):
        try:
            if self.child.poll() is None:
                self.call("shutdown")
                self.child.wait(timeout=15)
        finally:
            if self.child.poll() is None:
                self.child.kill()
                self.child.wait(timeout=15)
            self.child.stdin.close()
            self.child.stdout.close()


def verify(args):
    settings = {"voiceId": args.voice, "mode": args.mode, "pitch": args.pitch,
                "indexRate": args.index_rate, "protect": args.protect}
    expected = "CUDA" if args.mode == "gpu" else "CPU"
    results = []
    worker_usage = {}
    with tempfile.TemporaryDirectory(prefix="rvc-ipc-", dir=args.output) as directory:
        work = Path(directory)
        worker = Worker(args, work)
        try:
            runtime = worker.call("initialize")
            assert expected in runtime["providers"]
            profile = next(voice for voice in worker.call("listVoices") if voice["id"] == args.voice)
            assert profile["installed"] and profile["engine"] == "rvc"
            worker.call("convert", settings | {"voiceId": "rvc.uninstalled"}, error="voice_missing")

            interrupted = worker.input(args.input)
            worker.write("convert", settings, interrupted)
            cancellation = worker.write("cancel", {"target": interrupted})
            replies = {frame["id"]: frame for frame in (worker.reply(), worker.reply())}
            assert replies[cancellation]["result"]["accepted"]
            assert replies[interrupted]["error"] == "cancelled"
            assert not (work / (interrupted + ".wav")).exists()
            worker.call("unloadVoice")

            for iteration in range(args.runs):
                request = worker.input(args.input)
                started = time.perf_counter()
                metrics = worker.call("convert", settings, request)
                metrics["roundTripMs"] = round((time.perf_counter() - started) * 1000, 3)
                metrics["rtf"] = round(metrics["conversionMs"] / (metrics["seconds"] * 1000), 5)
                assert metrics["provider"] == expected and metrics["engine"] == "rvc"
                assert metrics["voiceId"] == args.voice and metrics["revision"] == profile["revision"]
                output = work / (request + ".wav")
                with wave.open(str(output), "rb") as wav:
                    assert (wav.getnchannels(), wav.getsampwidth(), wav.getframerate()) == (1, 2, profile["sampleRate"])
                    assert math.isclose(wav.getnframes() / wav.getframerate(), metrics["seconds"], abs_tol=0.001)
                    assert any(wav.readframes(wav.getnframes())), "el WAV no puede estar vacío"
                assert output.stat().st_size == metrics["bytes"]
                if iteration == 0:
                    name = "saisho-utane" if args.voice == VOICE else "conversion"
                    shutil.copyfile(output, args.output / f"{name}-{expected.lower()}.wav")
                results.append(metrics)
            assert worker.call("health")["ready"]
            assert worker.call("getMetrics")["generated"] == args.runs
            if sys.platform == "win32":
                query = (f"Get-Process -Id {int(runtime['pid'])} | Select-Object CPU,WorkingSet64,PeakWorkingSet64 | "
                         "ConvertTo-Json -Compress")
                usage = subprocess.run(["powershell.exe", "-NoProfile", "-NonInteractive", "-Command", query],
                                       capture_output=True, text=True, timeout=10,
                                       creationflags=subprocess.CREATE_NO_WINDOW, check=True)
                worker_usage = json.loads(usage.stdout)
        finally:
            worker.close()
    warm = [item["conversionMs"] for item in results[1:]]
    summary = {"voice": args.voice, "provider": expected, "indexRate": args.index_rate, "protect": args.protect,
               "pitch": args.pitch, "input": args.input.name, "cold": results[0], "samples": results,
               "workerUsage": worker_usage,
               "warmP50Ms": round(statistics.median(warm), 3),
               "warmP95Ms": sorted(warm)[math.ceil(len(warm) * 0.95) - 1], "warmMaxMs": max(warm)}
    (args.output / f"rvc-{expected.lower()}.json").write_text(json.dumps(summary, indent=2) + "\n", encoding="utf-8")
    print(json.dumps(summary), flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--service", type=Path, default=Path("services/voice-engine/src/rvc_service.py"))
    parser.add_argument("--manifest", type=Path, default=Path("models/manifests/rvc-voices-v1.json"))
    parser.add_argument("--models", type=Path, required=True)
    parser.add_argument("--input", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--mode", choices=("cpu", "gpu"), default="cpu")
    parser.add_argument("--runs", type=int, default=4)
    parser.add_argument("--voice", default=VOICE)
    parser.add_argument("--pitch", type=float, default=0)
    parser.add_argument("--protect", type=float, default=0.33)
    parser.add_argument("--index-rate", type=float, default=0)
    args = parser.parse_args()
    if not 2 <= args.runs <= 20 or not 0 <= args.index_rate <= 1 or not 0 <= args.protect <= 0.5 or not -24 <= args.pitch <= 24:
        parser.error("parámetros fuera de límites")
    args.output.mkdir(parents=True, exist_ok=True)
    verify(args)


if __name__ == "__main__":
    main()
