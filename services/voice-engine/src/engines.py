import importlib.util
import json
import logging
import os
import queue
import re
import subprocess
import sys
import threading
import time
import wave
from pathlib import Path
from tempfile import TemporaryDirectory

from catalog import VoiceFault
from text import chunks

MAX_WAV = 32 * 1024 * 1024
CPU_PROVIDER = "CPUExecutionProvider"
CUDA_PROVIDER = "CUDAExecutionProvider"
NO_SOCKET_CODE = (
    "import sys\n"
    "def local_only(event, args):\n"
    "    if event.startswith('socket.'):\n"
    "        raise PermissionError('network disabled for voice test')\n"
    "sys.addaudithook(local_only)\n"
)


def cancelled(stop):
    if stop.is_set():
        raise VoiceFault("cancelled")


def ms(started):
    return round((time.perf_counter() - started) * 1000, 3)


class KokoroEngine:
    def __init__(self, catalog):
        self.catalog = catalog
        self.instance = None
        self.loaded = None

    def probe_cuda(self):
        try:
            import numpy as np
            import onnxruntime as ort

            if CUDA_PROVIDER not in ort.get_available_providers():
                return False
            ort.preload_dlls(directory="")
            voice = self.catalog.find("kokoro.ef_dora")
            with TemporaryDirectory(prefix="zarek-cuda-") as folder:
                try:
                    self.load(voice, "gpu", profile_prefix=Path(folder) / "ort")
                    samples, rate = self.instance.create("Hola, Zarek.", voice["voice"], lang="es")
                    profile = Path(self.instance.sess.end_profiling())
                finally:
                    self.unload()
                events = json.loads(profile.read_text(encoding="utf-8"))
                return (rate == voice["sampleRate"] and samples.size > 0 and np.isfinite(samples).all()
                        and np.max(np.abs(samples)) >= 0.001
                        and any(event.get("cat") == "Node" and event.get("args", {}).get("provider") == CUDA_PROVIDER
                                for event in events))
        except Exception as error:
            logging.getLogger("zarek.voice").warning("cuda_probe_failed %s", type(error).__name__)
            return False

    def load(self, voice, mode, profile_prefix=None):
        if importlib.util.find_spec("kokoro_onnx") is None:
            raise VoiceFault("engine_missing")
        import onnxruntime as ort
        from kokoro_onnx import Kokoro

        model = self.catalog.require(voice["qualityModel"] if mode in ("quality", "gpu") else voice["model"])
        styles = self.catalog.require(voice["auxiliary"])
        threads = 2 if mode == "gaming" else min(4 if mode == "auto" else 8, os.cpu_count() or 1)
        provider = CUDA_PROVIDER if mode == "gpu" else CPU_PROVIDER
        key = (model, model.stat().st_mtime_ns, styles.stat().st_mtime_ns, threads, provider)
        if self.loaded == key:
            return 0.0

        self.unload()
        started = time.perf_counter()
        options = ort.SessionOptions()
        options.intra_op_num_threads = threads
        options.inter_op_num_threads = 1
        options.add_session_config_entry("session.intra_op.allow_spinning", "0")
        providers = [CPU_PROVIDER]
        if provider == CUDA_PROVIDER:
            options.log_severity_level = 3
            providers.insert(0, (CUDA_PROVIDER, {"device_id": 0, "cudnn_conv_algo_search": "HEURISTIC"}))
        if profile_prefix is not None:
            options.enable_profiling = True
            options.profile_file_prefix = str(profile_prefix)
        session = ort.InferenceSession(str(model), sess_options=options, providers=providers)
        if provider == CUDA_PROVIDER:
            if CUDA_PROVIDER not in session.get_providers():
                raise VoiceFault("gpu_unavailable")
            session.disable_fallback()
        self.instance = Kokoro.from_session(session, str(styles))
        self.loaded = key
        return ms(started)

    def unload(self):
        self.instance = None
        self.loaded = None

    def synthesize(self, voice, mode, text, speed, output, stop):
        import numpy as np

        load_ms = self.load(voice, mode)
        cancelled(stop)
        started = time.perf_counter()
        written = 0
        first = None
        rate = voice["sampleRate"]
        with wave.open(str(output), "wb") as wav:
            wav.setparams((1, 2, rate, 0, "NONE", "not compressed"))
            for index, chunk in enumerate(chunks(text)):
                cancelled(stop)
                samples, actual_rate = self.instance.create(chunk, voice["voice"], speed=speed, lang="es")
                cancelled(stop)
                if actual_rate != rate or not np.isfinite(samples).all():
                    raise VoiceFault("audio_invalid")
                if index:
                    gap = b"\0" * (int(rate * 0.12) * 2)
                    wav.writeframesraw(gap)
                    written += len(gap)
                pcm = (np.clip(samples, -1, 1) * 32767).astype("<i2").tobytes()
                written += len(pcm)
                if written >= MAX_WAV - 44:
                    raise VoiceFault("audio_too_large")
                wav.writeframesraw(pcm)
                if first is None:
                    first = ms(started)
        return {"loadMs": load_ms, "synthesisMs": ms(started), "firstChunkMs": first,
                "provider": "CUDA" if mode == "gpu" else "CPU"}


class PiperEngine:
    """Use the upstream CLI as an optional independent program."""
    def __init__(self, catalog, network_guard):
        self.catalog = catalog
        self.network_guard = network_guard
        self.process = None
        self.loaded = None
        self.notifications = None

    def load(self, voice, mode):
        if not self.catalog.installed_engine("piper"):
            raise VoiceFault("engine_missing")
        self.catalog.require(voice["model"])
        self.catalog.require(voice["auxiliary"])
        return None

    def unload(self):
        process, self.process = self.process, None
        self.loaded = None
        if process is not None:
            try:
                process.stdin.close()
                process.wait(timeout=1.5)
            except subprocess.TimeoutExpired:
                taskkill = Path(os.environ["SystemRoot"]) / "System32" / "taskkill.exe"
                subprocess.run([str(taskkill), "/PID", str(process.pid), "/T", "/F"],
                               stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
                               creationflags=subprocess.CREATE_NO_WINDOW, timeout=3, check=False)
                if process.poll() is None:
                    process.kill()
                process.wait()
            process.stderr.close()

    def start(self, voice, mode, speed, directory):
        model = self.catalog.require(voice["model"])
        config = self.catalog.require(voice["auxiliary"])
        key = (model, model.stat().st_mtime_ns, config.stat().st_mtime_ns, voice["speaker"], speed, mode)
        if self.loaded == key and self.process and self.process.poll() is None:
            return
        self.unload()
        if self.network_guard:
            prefix = [sys.executable, "-X", "utf8", "-I", "-c", NO_SOCKET_CODE +
                      "import runpy; runpy.run_module('piper_tts', run_name='__main__')"]
        else:
            prefix = [sys.executable, "-X", "utf8", "-I", "-m", "piper_tts"]
        flags = getattr(subprocess, "CREATE_NO_WINDOW", 0)
        if mode == "gaming":
            flags |= getattr(subprocess, "BELOW_NORMAL_PRIORITY_CLASS", 0)
        process = subprocess.Popen(prefix + [
            "--model", str(model), "--config", str(config), "--output-dir", str(directory),
            "--output-dir-naming", "timestamp", "--speaker", str(voice["speaker"]),
            "--length-scale", str(1 / speed), "--no-normalize", "--sentence-silence", "0.12",
        ], stdout=subprocess.DEVNULL, stderr=subprocess.PIPE, cwd=directory, stdin=subprocess.PIPE,
            creationflags=flags, env={**os.environ, "OMP_NUM_THREADS": "2"})
        self.process = process
        self.loaded = key
        self.notifications = queue.Queue(maxsize=2)
        threading.Thread(target=self.read_wav_notices, args=(process, self.notifications, directory),
                         daemon=True).start()

    @staticmethod
    def read_wav_notices(process, notices, directory):
        try:
            for line in process.stderr:
                marker = b":Wrote "
                if marker not in line:
                    continue
                path = Path(os.fsdecode(line.partition(marker)[2].rstrip()))
                if path.parent == directory and re.fullmatch(r"[0-9]+\.wav", path.name):
                    notices.put_nowait(path)
        except (OSError, ValueError, queue.Full):
            return

    def synthesize(self, voice, mode, text, speed, output, stop):
        self.load(voice, mode)
        cancelled(stop)
        started = time.perf_counter()
        directory = output.parent
        try:
            self.start(voice, mode, speed, directory)
            self.process.stdin.write((text + "\n").encode("utf-8"))
            self.process.stdin.flush()
            while self.process.poll() is None:
                cancelled(stop)
                try:
                    path = self.notifications.get(timeout=0.05)
                except queue.Empty:
                    for possible in directory.glob("[0-9]*.wav"):
                        if re.fullmatch(r"[0-9]+\.wav", possible.name) and possible.stat().st_size > MAX_WAV:
                            raise VoiceFault("audio_too_large")
                    continue
                if path.is_symlink() or path.stat().st_size > MAX_WAV:
                    raise VoiceFault("audio_invalid")
                os.replace(path, output)
                break
            else:
                raise VoiceFault("piper_failed")
        except (OSError, VoiceFault):
            self.unload()
            for path in directory.glob("[0-9]*.wav"):
                if re.fullmatch(r"[0-9]+\.wav", path.name):
                    path.unlink(missing_ok=True)
            raise
        return {"loadMs": None, "synthesisMs": ms(started), "firstChunkMs": None, "provider": "CPU"}
