"""Prepare the explicitly approved Saisho RVC model and its local runtime assets."""

import argparse
import hashlib
import io
import json
import os
import shutil
import stat
import subprocess
import sys
import urllib.request
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
SOURCE = ROOT / "services/voice-engine/src"
if not SOURCE.is_dir():
    SOURCE = ROOT / "voice-engine"
sys.path.insert(0, str(SOURCE))
from rvc_assets import CHECKPOINTS, INDEX, METADATA, RVC_CODE, UPSTREAM, verify


def acquire(root, relative, url, size, digest):
    try:
        return verify(root, relative, size, digest)
    except FileNotFoundError:
        pass
    target = root / relative
    target.parent.mkdir(parents=True, exist_ok=True)
    temporary = target.with_suffix(target.suffix + ".part")
    hashed = hashlib.sha256()
    received = 0
    try:
        with urllib.request.urlopen(url, timeout=40) as source, temporary.open("xb") as destination:
            while chunk := source.read(1024 * 1024):
                received += len(chunk)
                if received > size:
                    raise ValueError(f"tamaño de descarga inesperado: {relative}")
                hashed.update(chunk)
                destination.write(chunk)
        if received != size or hashed.hexdigest() != digest:
            raise ValueError(f"verificación de descarga fallida: {relative}")
        temporary.replace(target)
    finally:
        temporary.unlink(missing_ok=True)
    return target


def stage_local_checkpoint(cache, source):
    _, size, digest = CHECKPOINTS["saisho.pth"]
    info = source.lstat()
    if (not stat.S_ISREG(info.st_mode) or info.st_size != size or info.st_nlink != 1
            or getattr(info, "st_file_attributes", 0) & stat.FILE_ATTRIBUTE_REPARSE_POINT):
        raise ValueError("archivo local RVC inválido")
    with source.open("rb") as stream:
        if hashlib.file_digest(stream, "sha256").hexdigest() != digest:
            raise ValueError("el archivo local no coincide con la edición autorizada de Saisho")
        try:
            return verify(cache, "saisho.pth", size, digest)
        except FileNotFoundError:
            stream.seek(0)
            target = cache / "saisho.pth.part"
            with target.open("xb") as temporary:
                shutil.copyfileobj(stream, temporary, 1024 * 1024)
            try:
                verify(cache, target.name, size, digest)
                return target.replace(cache / "saisho.pth")
            finally:
                target.unlink(missing_ok=True)


def restricted_checkpoint(torch, cache, name):
    _, size, digest = CHECKPOINTS[name]
    path = verify(cache, name, size, digest)
    raw = path.read_bytes()
    if len(raw) != size or hashlib.sha256(raw).hexdigest() != digest:
        raise ValueError("checkpoint cambió durante la lectura")
    with zipfile.ZipFile(io.BytesIO(raw)) as archive:
        members = archive.infolist()
        if not 1 <= len(members) <= 1500 or sum(item.file_size for item in members) > size:
            raise ValueError("estructura de checkpoint inválida")
        pickles = [item for item in members if item.filename.endswith("/data.pkl")]
        if len(pickles) != 1 or pickles[0].file_size >= 1024 * 1024:
            raise ValueError("metadatos de checkpoint inválidos")
    if torch.serialization.get_safe_globals() or torch.serialization.get_unsafe_globals_in_checkpoint(io.BytesIO(raw)):
        raise ValueError("el checkpoint solicita clases fuera de la lista integrada de PyTorch")
    return torch.load(io.BytesIO(raw), weights_only=True, map_location="cpu")


def tensor_map(torch, state):
    if not isinstance(state, dict) or not 1 <= len(state) <= 1500:
        raise ValueError("estructura de pesos inválida")
    if any(not isinstance(key, str) or not isinstance(value, torch.Tensor)
           or value.dim() > 5 or value.numel() > 16_000_000 or not value.is_contiguous()
           or value.dtype not in (torch.float16, torch.float32, torch.int64) for key, value in state.items()):
        raise ValueError("tensor incompatible")
    if sum(value.nbytes for value in state.values()) > 400_000_000:
        raise ValueError("pesos demasiado grandes")
    return state


def export(cache, output, shared_only=False):
    def no_network(event, _):
        if event.startswith("socket."):
            raise PermissionError("red deshabilitada durante la conversión de pesos")

    sys.addaudithook(no_network)
    import torch
    from safetensors.torch import save_file

    if tuple(map(int, torch.__version__.split("+")[0].split(".")[:2])) < (2, 10):
        raise ValueError("se requiere PyTorch 2.10 o posterior para la preparación restringida")
    torch.serialization.clear_safe_globals()
    print(f"PyTorch {torch.__version__} · carga restringida", flush=True)
    output.mkdir(parents=True, exist_ok=True)
    sources = [("hubert/pytorch_model.bin", "hubert/model.safetensors"), ("rmvpe.pt", "rmvpe.safetensors")]
    if not shared_only:
        sources.insert(0, ("saisho.pth", "saisho.safetensors"))
    for source, target in sources:
        path = output / target
        path.parent.mkdir(parents=True, exist_ok=True)
        checkpoint = restricted_checkpoint(torch, cache, source)
        if source == "saisho.pth":
            if not isinstance(checkpoint, dict) or checkpoint.get("version") != "v2" or checkpoint.get("f0") != 1:
                raise ValueError("Saisho no cumple RVC v2 con F0")
            state = tensor_map(torch, checkpoint["weight"])
            config = list(checkpoint["config"])
            config[-3] = state["emb_g.weight"].shape[0]
            metadata = {"version": "v2", "f0": True, "config": config, "speaker": 0}
            (output / "saisho.json").write_text(json.dumps(metadata, indent=2) + "\n", encoding="utf-8")
        else:
            state = tensor_map(torch, checkpoint)
        temporary = path.with_suffix(".part")
        save_file(state, temporary)
        temporary.replace(path)
        print(f"{target} · {len(state)} tensores · {path.stat().st_size} B", flush=True)


def index_bundle(output, indexed):
    names = ["hubert/model.safetensors", "rmvpe.safetensors"]
    if (output / "saisho.safetensors").is_file() and (output / "saisho.json").is_file():
        names.extend(("saisho.safetensors", "saisho.json"))
    if indexed or (output / "saisho.index").is_file() and "saisho.safetensors" in names:
        names.append("saisho.index")
    assets = {}
    for name in names:
        with (output / name).open("rb") as source:
            assets[name] = {"bytes": os.fstat(source.fileno()).st_size,
                            "sha256": hashlib.file_digest(source, "sha256").hexdigest()}
    manifest = output / "bundle.json"
    temp = manifest.with_suffix(".part")
    temp.write_text(json.dumps({"version": 1, "assets": assets}, indent=2) + "\n", encoding="utf-8")
    temp.replace(manifest)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--cache", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--with-index", action="store_true")
    parser.add_argument("--local-model", type=Path, help="checkpoint autorizado de Saisho ya descargado")
    parser.add_argument("--shared-only", action="store_true", help="prepara ContentVec, RMVPE y el motor, sin descargar una voz")
    parser.add_argument("--convert-only", action="store_true", help=argparse.SUPPRESS)
    args = parser.parse_args()
    cache, output = args.cache.resolve(), args.output.resolve()
    if args.convert_only:
        export(cache, output, args.shared_only)
        return
    if cache == output or cache.is_relative_to(output):
        parser.error("el directorio final debe estar separado de la caché de checkpoints")
    cache.mkdir(parents=True, exist_ok=True)
    output.mkdir(parents=True, exist_ok=True)
    if args.local_model:
        stage_local_checkpoint(cache, args.local_model)
    upstream = {f"upstream/{name}": (f"{RVC_CODE}/{name}", size, digest)
                for name, (size, digest) in UPSTREAM.items()}
    for name, (url, size, digest) in (CHECKPOINTS | METADATA | upstream).items():
        if args.shared_only and name == "saisho.pth":
            continue
        downloaded = acquire(cache, name, url, size, digest)
        if name not in CHECKPOINTS:
            local = output / name
            local.parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(downloaded, local)
    if args.with_index and not args.shared_only:
        shutil.copyfile(acquire(cache, "saisho.index", *INDEX), output / "saisho.index")
    environment = {**os.environ, "TORCH_FORCE_WEIGHTS_ONLY_LOAD": "1", "HF_HUB_OFFLINE": "1"}
    command = [sys.executable, "-I", str(Path(__file__).resolve()), "--convert-only",
               "--cache", str(cache), "--output", str(output)]
    if args.shared_only:
        command.append("--shared-only")
    subprocess.run(command, check=True, timeout=180, env=environment)
    index_bundle(output, args.with_index and not args.shared_only)


if __name__ == "__main__":
    main()
