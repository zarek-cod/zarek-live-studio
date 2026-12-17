import argparse
import ctypes as c
import ctypes.wintypes as w
import json
import math
import os
from pathlib import Path
import queue
import statistics
import subprocess
import sys
import tempfile
import threading
import time
import uuid
import wave

TEXTS = [
    "Hola.",
    "Gracias por seguir el directo.",
    "Carlos dice: excelente partida.",
    "Muchas gracias por enviar cinco rosas.",
    "Bienvenidos a todos los que están entrando al directo.",
    "Hoy estamos jugando en directo desde Lima. Escribe en el chat cuál fue tu parte favorita de la partida.",
    "Esta tarde estamos probando el motor de voz local. Si el sonido se escucha claro, deja un comentario y cuéntanos desde qué ciudad escribes. Leeremos algunos mensajes durante la pausa. Muchas gracias por seguir la transmisión y por acompañar a Zarek en el directo.",
    "Buenas noches a todos. Antes de comenzar vamos a comprobar que el sonido del juego, el micrófono y la voz de prueba se escuchan bien. Durante la primera partida estaremos atentos a los comentarios. Si quieres participar, escribe una pregunta o comparte un consejo con el resto del equipo. Después de la pausa repasaremos las jugadas que más nos sorprendieron y veremos qué podemos hacer mejor en la siguiente ronda. Gracias a quienes llegaron temprano y a quienes se incorporan ahora. Que disfruten la transmisión.",
    "El Sr. Pérez envió 15 rosas. La Dra. Díaz llegó a las 8:30 y compartió el enlace con otras 23 personas.",
    "¡Buenas noches, señor Muñoz! 👋 ¿Listos para jugar? 🎮 El café de mañana será a las 7:45. ❤️",
]
SAMPLE = "Hola, bienvenidos al directo de Zarek. Espero que estén disfrutando la transmisión. Muchas gracias por sus comentarios y por acompañarme."


class ProcessMemory(c.Structure):
    _fields_ = [("cb", w.DWORD), ("pageFaults", w.DWORD)] + [
        (name, c.c_size_t) for name in ("peakWorking", "working", "quotaPeakPaged", "quotaPaged",
                                        "quotaPeakNonPaged", "quotaNonPaged", "pagefile", "peakPagefile", "private")
    ]


class ProcessEntry(c.Structure):
    _fields_ = [
        ("size", w.DWORD), ("usage", w.DWORD), ("pid", w.DWORD), ("heap", c.c_size_t), ("module", w.DWORD),
        ("threads", w.DWORD), ("parent", w.DWORD), ("priority", w.LONG), ("flags", w.DWORD), ("exe", w.WCHAR * 260),
    ]


kernel = c.WinDLL("kernel32", use_last_error=True)
psapi = c.WinDLL("psapi", use_last_error=True)
kernel.OpenProcess.argtypes = [w.DWORD, w.BOOL, w.DWORD]
kernel.OpenProcess.restype = w.HANDLE
kernel.CloseHandle.argtypes = [w.HANDLE]
kernel.GetProcessTimes.argtypes = [w.HANDLE] + [c.POINTER(w.FILETIME)] * 4
kernel.CreateToolhelp32Snapshot.argtypes = [w.DWORD, w.DWORD]
kernel.CreateToolhelp32Snapshot.restype = w.HANDLE
kernel.Process32FirstW.argtypes = [w.HANDLE, c.POINTER(ProcessEntry)]
kernel.Process32NextW.argtypes = [w.HANDLE, c.POINTER(ProcessEntry)]
psapi.GetProcessMemoryInfo.argtypes = [w.HANDLE, c.POINTER(ProcessMemory), w.DWORD]


def snapshot(root):
    relations = []
    handle = kernel.CreateToolhelp32Snapshot(2, 0)
    if handle and handle != c.c_void_p(-1).value:
        try:
            entry = ProcessEntry(size=c.sizeof(ProcessEntry))
            found = kernel.Process32FirstW(handle, c.byref(entry))
            while found:
                relations.append((entry.pid, entry.parent))
                found = kernel.Process32NextW(handle, c.byref(entry))
        finally:
            kernel.CloseHandle(handle)
    visible = {root}
    while (children := {pid for pid, parent in relations if parent in visible} - visible):
        visible.update(children)
    metrics = {}
    for pid in visible:
        process = kernel.OpenProcess(0x1010, False, pid)
        if not process:
            continue
        try:
            resources = ProcessMemory(cb=c.sizeof(ProcessMemory))
            times = [w.FILETIME() for _ in range(4)]
            if psapi.GetProcessMemoryInfo(process, c.byref(resources), resources.cb) and kernel.GetProcessTimes(
                    process, *(c.byref(value) for value in times)):
                ticks = sum((int(value.dwHighDateTime) << 32) | value.dwLowDateTime for value in times[2:])
                metrics[pid] = (ticks / 10000, resources.working / 1048576, resources.private / 1048576)
        finally:
            kernel.CloseHandle(process)
    return metrics


class Worker:
    def __init__(self, service, manifest, model_dir, wav_dir):
        self.wav_dir = wav_dir
        self.lines = queue.Queue()
        started = time.perf_counter()
        self.process = subprocess.Popen([sys.executable, "-E", "-s", "-B", "-u", str(service),
                                         "--manifest", str(manifest), "--models", str(model_dir), "--output", str(wav_dir)],
                                        stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                                        env={**os.environ, "ZAREK_VOICE_NO_NETWORK": "1"})
        threading.Thread(target=self.capture, daemon=True).start()
        self.pid = self.call("initialize", {})["pid"]
        self.startup_ms = round((time.perf_counter() - started) * 1000, 2)

    def capture(self):
        for line in self.process.stdout:
            self.lines.put(json.loads(line))
        self.lines.put(None)

    def send(self, op, args):
        key = uuid.uuid4().hex
        frame = (json.dumps({"v": 1, "id": key, "op": op, "args": args}) + "\n").encode()
        self.process.stdin.write(frame)
        self.process.stdin.flush()
        return key

    def answer(self, key):
        response = self.lines.get(timeout=90)
        if response is None or response["id"] != key:
            raise RuntimeError("Respuesta IPC inesperada")
        return response

    def call(self, op, args):
        result = self.answer(self.send(op, args))
        if not result["ok"]:
            raise RuntimeError(result["error"])
        return result["result"]

    def synthesize(self, voice, text, speed=1, mode="auto", destination=None):
        started = time.perf_counter()
        key = self.send("synthesize", {"voiceId": voice, "text": text, "speed": speed, "mode": mode})
        response = self.answer(key)
        if not response["ok"]:
            raise RuntimeError(response["error"])
        measurements = response["result"] | {"wallMs": round((time.perf_counter() - started) * 1000, 3)}
        file = self.wav_dir / (key + ".wav")
        with wave.open(str(file), "rb") as wav:
            duration = wav.getnframes() / wav.getframerate()
            if duration <= 0 or wav.getsampwidth() != 2 or not any(wav.readframes(wav.getnframes())):
                raise RuntimeError("WAV vacío o inválido")
        measurements["rtf"] = measurements["synthesisMs"] / (1000 * duration)
        if destination:
            destination.write_bytes(file.read_bytes())
        file.unlink()
        return measurements

    def cancel(self, voice):
        key = self.send("synthesize", {"voiceId": voice, "text": " Esta frase es deliberadamente larga." * 150,
                                       "speed": 1, "mode": "auto"})
        time.sleep(0.05)
        started = time.perf_counter()
        request = self.send("cancel", {"target": key})
        results = {}
        while len(results) < 2:
            message = self.lines.get(timeout=15)
            results[message["id"]] = message
        if not results[request]["result"]["accepted"] or results[key].get("error") != "cancelled":
            raise RuntimeError("No se verificó la cancelación de la síntesis")
        return round((time.perf_counter() - started) * 1000, 2)

    def close(self):
        try:
            self.call("shutdown", {})
            self.process.wait(timeout=5)
        finally:
            if self.process.poll() is None:
                subprocess.run(["taskkill.exe", "/PID", str(self.process.pid), "/T", "/F"],
                               stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, check=False)
                self.process.wait()
            self.process.stdin.close()
            self.process.stdout.close()


def stats(numbers):
    values = sorted(numbers)
    return {"p50": round(statistics.median(values), 3),
            "p95": round(values[math.ceil(len(values) * .95) - 1], 3), "max": round(values[-1], 3)}


def resources(before, after, seconds):
    if not after or seconds <= 0:
        return {}
    cpu_ms = sum(max(0, values[0] - before.get(pid, (values[0],))[0]) for pid, values in after.items())
    return {"cpuMachinePercent": round(cpu_ms / (seconds * 10 * os.cpu_count()), 3),
            "workingMiB": round(sum(v[1] for v in after.values()), 2),
            "privateMiB": round(sum(v[2] for v in after.values()), 2)}


def endurance(worker, count, short_only):
    mode = "gaming" if short_only else "auto"
    worker.synthesize("kokoro.ef_dora", "Hola.", mode=mode)
    begin = time.perf_counter()
    before = snapshot(worker.pid)
    marks = [{"requests": 0, **resources(before, before, 1)}]
    times = []
    for i in range(count):
        text = TEXTS[0 if short_only else i % len(TEXTS)]
        try:
            times.append(worker.synthesize("kokoro.ef_dora", text, mode=mode)["synthesisMs"])
        except RuntimeError as error:
            raise RuntimeError(f"Solicitud {i + 1}/{count}: {error}") from error
        if (i + 1) % 100 == 0:
            marks.append({"requests": i + 1, **resources(before, snapshot(worker.pid), time.perf_counter() - begin)})
            print("resistance", i + 1, flush=True)
    return {"requests": count, "mode": mode, "shortOnly": short_only, "wallSeconds": time.perf_counter() - begin,
            "generationMs": stats(times), "marks": marks}


def run(args):
    args.evidence.mkdir(parents=True, exist_ok=True)
    audio = args.evidence / "audio-samples"
    audio.mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory(prefix="bench-", dir=args.model_dir.parent) as temp:
        worker = Worker(args.service, args.manifest, args.model_dir, Path(temp))
        if args.soak_only:
            try:
                report = endurance(worker, args.soak, True)
            finally:
                worker.close()
            report["childExited"] = worker.process.poll() is not None
            (args.evidence / "soak.json").write_text(json.dumps(report, indent=2), encoding="utf-8")
            return
        try:
            voices = worker.call("listVoices", {})
            report = {"initializationMs": worker.startup_ms, "texts": TEXTS, "results": {}, "samples": [], "offline": True}
            engines = [("kokoro", "kokoro.ef_dora", "auto"), ("piper", "piper.ald", "auto")]
            if any(v["highQuality"] for v in voices):
                engines.append(("kokoro-fp32", "kokoro.ef_dora", "quality"))
            for name, voice, mode in engines:
                if not any(v["id"] == voice and v["installed"] for v in voices):
                    report["results"][name] = {"status": "NOT RUN"}
                    continue
                worker.call("unloadVoice", {})
                cold = worker.synthesize(voice, TEXTS[0], mode=mode)
                print(name, "cold", cold["wallMs"], flush=True)
                baseline = snapshot(worker.pid)
                start = time.perf_counter()
                cases = [[worker.synthesize(voice, text, mode=mode) for text in TEXTS] for _ in range(args.repeats)]
                count = len(TEXTS) * args.repeats
                rows = [item for cycle in cases for item in cycle]
                report["results"][name] = {"status": "PASS", "runs": count, "cold": cold,
                    "generationMs": stats([item["synthesisMs"] for item in rows]),
                    "shortMs": stats([item["synthesisMs"] for cycle in cases for item in cycle[:5]]),
                    "rtf": stats([item["rtf"] for item in rows]), "cases": cases,
                    **resources(baseline, snapshot(worker.pid), time.perf_counter() - start)}
            for voice in (v for v in voices if v["installed"]):
                path = audio / (voice["id"] + ".wav")
                output = worker.synthesize(voice["id"], SAMPLE, destination=path)
                report["samples"].append({"voice": voice["id"], "file": path.name, **output})
            worker.synthesize("kokoro.ef_dora", SAMPLE, 1.4, destination=audio / "kokoro.ef_dora-1.40x.wav")
            report["cancelMs"] = worker.cancel("kokoro.ef_dora")
            if args.soak:
                report["soak"] = endurance(worker, args.soak, False)
            report["metrics"] = worker.call("getMetrics", {})
        finally:
            worker.close()
        report["childExited"] = worker.process.poll() is not None
    (args.evidence / "benchmark.json").write_text(json.dumps(report, indent=2, ensure_ascii=False), encoding="utf-8")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    for name in ("service", "manifest", "model-dir", "evidence"):
        parser.add_argument("--" + name, type=lambda value: Path(value).resolve(), required=True)
    parser.add_argument("--repeats", type=int, default=3)
    parser.add_argument("--soak", type=int, default=100)
    parser.add_argument("--soak-only", action="store_true")
    run(parser.parse_args())
