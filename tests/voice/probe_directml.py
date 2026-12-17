"""Experimental hardware check. Does not change the production CPU environment."""
import argparse
import ctypes as c
import ctypes.wintypes as w
import json
import math
from pathlib import Path
import statistics
import sys
import tempfile
import time
import uuid


class AdapterDescription(c.Structure):
    _fields_ = [
        ("name", w.WCHAR * 128), ("vendor", w.UINT), ("device", w.UINT), ("subsystem", w.UINT), ("revision", w.UINT),
        ("video", c.c_size_t), ("system", c.c_size_t), ("shared", c.c_size_t), ("luid", w.DWORD * 2), ("flags", w.UINT),
    ]


def vtable(pointer, position, result, *args):
    table = c.cast(pointer, c.POINTER(c.POINTER(c.c_void_p))).contents
    return c.WINFUNCTYPE(result, c.c_void_p, *args)(table[position])


def adapters():
    guid = (c.c_ubyte * 16).from_buffer_copy(uuid.UUID("770aae78-f26f-4dba-a829-253c83d1b387").bytes_le)
    factory = c.c_void_p()
    create = c.windll.dxgi.CreateDXGIFactory1
    create.argtypes = [c.c_void_p, c.POINTER(c.c_void_p)]
    create.restype = c.c_long
    if create(c.byref(guid), c.byref(factory)) != 0:
        raise RuntimeError("DXGI factory failed")
    items = []
    try:
        for ordinal in range(16):
            adapter = c.c_void_p()
            if vtable(factory, 12, c.c_long, w.UINT, c.POINTER(c.c_void_p))(factory, ordinal, c.byref(adapter)) != 0:
                break
            try:
                desc = AdapterDescription()
                if vtable(adapter, 10, c.c_long, c.POINTER(AdapterDescription))(adapter, c.byref(desc)) == 0:
                    items.append({"ordinal": ordinal, "adapter": desc.name, "vramMiB": desc.video / (1024 * 1024)})
            finally:
                vtable(adapter, 2, c.c_ulong)(adapter)
    finally:
        vtable(factory, 2, c.c_ulong)(factory)
    return items


def measure(ort, kokoro, model, styles, provider, directory):
    options = ort.SessionOptions()
    options.enable_profiling = True
    options.profile_file_prefix = str(directory / "ort")
    options.enable_mem_pattern = False
    options.execution_mode = ort.ExecutionMode.ORT_SEQUENTIAL
    options.intra_op_num_threads = 4
    options.add_session_config_entry("session.intra_op.allow_spinning", "0")
    started = time.perf_counter()
    session = ort.InferenceSession(str(model), sess_options=options, providers=[provider, "CPUExecutionProvider"]
                                   if provider != "CPUExecutionProvider" else [provider])
    pipeline = kokoro.Kokoro.from_session(session, str(styles))
    load_ms = (time.perf_counter() - started) * 1000
    elapsed = []
    for _ in range(10):
        tick = time.perf_counter()
        samples, rate = pipeline.create("Hola, bienvenidos al directo. Gracias por acompañarme.", "ef_dora", lang="es")
        if rate != 24000 or samples.size == 0:
            raise RuntimeError("Invalid samples")
        elapsed.append((time.perf_counter() - tick) * 1000)
    profile = json.loads(Path(session.end_profiling()).read_text(encoding="utf-8"))
    providers = sorted({node.get("args", {}).get("provider") for node in profile
                        if node.get("args", {}).get("provider")})
    warm = sorted(elapsed[1:])
    return {"activeProviders": session.get_providers(), "profileProviders": providers, "loadMs": load_ms,
            "firstMs": elapsed[0], "warmP50Ms": statistics.median(warm), "warmP95Ms": warm[math.ceil(.95 * len(warm)) - 1]}


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    for name in ("dml", "models", "report"):
        parser.add_argument("--" + name, type=Path, required=True)
    parser.add_argument("--provider", choices=("cpu", "dml", "both"), default="both")
    args = parser.parse_args()
    sys.path.insert(0, str(args.dml.resolve()))
    import onnxruntime as ort
    import kokoro_onnx as kokoro

    devices = adapters()
    gpu = next(item for item in devices if "RTX 5060" in item["adapter"])
    result = {"onnxruntime": ort.__version__, "adapters": devices, "selected": gpu, "results": {}}
    with tempfile.TemporaryDirectory(prefix="zarek-dml-") as temporary:
        for name in ("kokoro-v1.0.int8.onnx", "kokoro-v1.0.onnx"):
            if not (args.models / name).is_file():
                continue
            for name_ep, provider in [("cpu", "CPUExecutionProvider"),
                                      ("dml", ("DmlExecutionProvider", {"device_id": gpu["ordinal"]}))]:
                if args.provider not in ("both", name_ep):
                    continue
                result["inProgress"] = name + "/" + name_ep
                args.report.write_text(json.dumps(result, indent=2), encoding="utf-8")
                print(f"Probando {result['inProgress']} en {gpu['adapter']}", flush=True)
                try:
                    result["results"][name + "/" + name_ep] = measure(ort, kokoro, args.models / name,
                        args.models / "voices-v1.0.bin", provider, Path(temporary))
                except Exception as error:
                    result["results"][name + "/" + name_ep] = {"error": type(error).__name__, "message": str(error)[:320]}
    result.pop("inProgress", None)
    args.report.write_text(json.dumps(result, indent=2), encoding="utf-8")
