"""Measure known Kokoro models with CPU or CUDA in an isolated Python environment."""

import argparse
from collections import Counter
from hashlib import file_digest
import json
from math import ceil
from pathlib import Path
import statistics
import subprocess
from tempfile import TemporaryDirectory
from time import perf_counter

import numpy as np
import onnxruntime as ort
from kokoro_onnx import Kokoro


TEXT = "Hola, bienvenidos al directo de Zarek. Muchas gracias por sus comentarios y por acompañarme. Espero que estén disfrutando la transmisión."
MODELS = {"int8": "kokoro-v1.0.int8.onnx", "fp32": "kokoro-v1.0.onnx"}
CPU = "CPUExecutionProvider"
CUDA = "CUDAExecutionProvider"


def verify_asset(directory, name, manifest):
    asset = directory / name
    with asset.open("rb") as handle:
        if asset.stat().st_size != manifest[name]["bytes"]:
            raise ValueError(f"Incorrect asset size for {name}")
        if file_digest(handle, "sha256").hexdigest() != manifest[name]["sha256"]:
            raise ValueError(f"Incorrect asset hash for {name}")
    return asset


def options(threads):
    config = ort.SessionOptions()
    config.log_severity_level = 3
    config.execution_mode = ort.ExecutionMode.ORT_SEQUENTIAL
    config.intra_op_num_threads = threads
    config.add_session_config_entry("session.intra_op.allow_spinning", "0")
    return config


def render(pipeline):
    started = perf_counter()
    samples, rate = pipeline.create(TEXT, "ef_dora", lang="es")
    elapsed = (perf_counter() - started) * 1000
    if rate != 24000 or samples.ndim != 1 or not samples.size or not np.isfinite(samples).all():
        raise RuntimeError("Invalid Kokoro output")
    if np.max(np.abs(samples)) < 0.001:
        raise RuntimeError("Kokoro output is silent")
    return elapsed, samples.size / rate


def memory_used():
    try:
        info = subprocess.run(
            ["nvidia-smi", "--id=0", "--query-gpu=memory.used", "--format=csv,noheader,nounits"],
            check=True, capture_output=True, text=True, timeout=5,
        )
        return int(info.stdout.strip())
    except (OSError, subprocess.SubprocessError, ValueError):
        return None


def benchmark(model, styles, provider, warm, threads):
    providers = [CPU] if provider == CPU else [
        (CUDA, {"device_id": 0, "cudnn_conv_algo_search": "HEURISTIC"}), CPU,
    ]
    before = memory_used()
    started = perf_counter()
    session = ort.InferenceSession(str(model), sess_options=options(threads), providers=providers)
    pipeline = Kokoro.from_session(session, str(styles))
    session_load_ms = (perf_counter() - started) * 1000
    active_providers = session.get_providers()
    first_ms, audio_seconds = render(pipeline)
    after = memory_used()
    elapsed = sorted(render(pipeline)[0] for _ in range(warm))
    del pipeline, session

    with TemporaryDirectory(prefix="zarek-cuda-probe-") as folder:
        config = options(threads)
        config.enable_profiling = True
        config.profile_file_prefix = str(Path(folder) / "ort")
        session = ort.InferenceSession(str(model), sess_options=config, providers=providers)
        render(Kokoro.from_session(session, str(styles)))
        profile = json.loads(Path(session.end_profiling()).read_text(encoding="utf-8"))
        del session

    counts = Counter(event["args"]["provider"] for event in profile
                     if event.get("cat") == "Node" and "provider" in event.get("args", {}))
    p50 = statistics.median(elapsed)
    return {
        "status": "PASS" if counts[provider] else "FAIL",
        "requestedProvider": provider,
        "activeProviders": active_providers,
        "profileKernelEventsByProvider": dict(counts),
        "sessionLoadMs": round(session_load_ms, 2),
        "firstSynthesisMs": round(first_ms, 2),
        "coldTotalMs": round(session_load_ms + first_ms, 2),
        "warmSamples": warm,
        "warmP50Ms": round(p50, 2),
        "warmP95Ms": round(elapsed[ceil(0.95 * warm) - 1], 2),
        "warmMaxMs": round(elapsed[-1], 2),
        "audioSeconds": round(audio_seconds, 3),
        "warmP50RealTimeFactor": round(p50 / (audio_seconds * 1000), 4),
        "deviceUsedMiBBeforeSession": before,
        "deviceUsedMiBAfterFirstSynthesis": after,
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--models", type=Path, required=True)
    parser.add_argument("--model", choices=MODELS, required=True)
    parser.add_argument("--provider", choices=("cpu", "cuda"), required=True)
    parser.add_argument("--report", type=Path, required=True)
    parser.add_argument("--warm", type=int, default=10)
    parser.add_argument("--threads", type=int, default=4)
    args = parser.parse_args()
    if args.warm < 1 or args.threads < 1:
        parser.error("--warm and --threads must be positive")

    root = Path(__file__).resolve().parents[2]
    manifest = json.loads((root / "models/manifests/voices-v1.json").read_text(encoding="utf-8"))["assets"]
    model = verify_asset(args.models, MODELS[args.model], manifest)
    styles = verify_asset(args.models, "voices-v1.0.bin", manifest)
    if args.provider == "cuda":
        ort.preload_dlls(directory="")
    result = benchmark(model, styles, CUDA if args.provider == "cuda" else CPU, args.warm, args.threads)
    result.update(onnxruntime=ort.__version__, model=args.model, cpuThreads=args.threads, voice="ef_dora")
    args.report.parent.mkdir(parents=True, exist_ok=True)
    args.report.write_text(json.dumps(result, indent=2) + "\n", encoding="utf-8")
    print(json.dumps(result))
    return 0 if result["status"] == "PASS" else 1


if __name__ == "__main__":
    raise SystemExit(main())
