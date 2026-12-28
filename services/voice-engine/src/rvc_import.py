"""Import a user-authorized classic RVC checkpoint into the local voice bundle."""

import argparse
import hashlib
import json
import os
import pickle
import re
import stat
import sys
import tempfile
import zipfile
from contextlib import contextmanager
from pathlib import Path, PurePosixPath

from catalog import VoiceFault
from rvc_assets import SHA256
from rvc_backend import Bundle, Converter, RATES, read_json, rvc_config
from rvc_retrieval import load_vectors
from rvc_service import disallow_network, verified_directory

MAX_CHECKPOINT = 200_000_000
MAX_INDEX = 400_000_000
MAX_PACKAGE = MAX_CHECKPOINT + MAX_INDEX + 2_000_000
STAGED_FILES = ("input.pth", "input.index", "input.json", "model.safetensors", "config.json",
                "retrieval.safetensors", "probe.wav", "voice.json")


def file_info(path):
    with path.open("rb") as stream:
        return {"bytes": os.fstat(stream.fileno()).st_size,
                "sha256": hashlib.file_digest(stream, "sha256").hexdigest()}


def plain_file(path, maximum):
    if not path.is_absolute() or str(path).startswith(("\\\\", "//")):
        raise ValueError("se requiere un archivo en disco local")
    for item in (path, *path.parents):
        info = item.lstat()
        if stat.S_ISLNK(info.st_mode) or getattr(info, "st_file_attributes", 0) & stat.FILE_ATTRIBUTE_REPARSE_POINT:
            raise ValueError("vínculo o punto de reanálisis RVC")
    info = path.stat()
    if not stat.S_ISREG(info.st_mode) or info.st_nlink != 1 or not 0 < info.st_size <= maximum:
        raise ValueError("archivo RVC fuera de límites")
    return path


def copy_limited(source, destination, maximum):
    copied = 0
    with destination.open("xb") as output:
        while data := source.read(1024 * 1024):
            copied += len(data)
            if copied > maximum:
                raise ValueError("archivo RVC demasiado grande")
            output.write(data)
    if copied == 0:
        raise ValueError("archivo RVC vacío")


def copy_file(path, destination, maximum):
    with plain_file(path, maximum).open("rb") as source:
        copy_limited(source, destination, maximum)


def unpack(path, target, external_index):
    with zipfile.ZipFile(plain_file(path, MAX_PACKAGE)) as archive:
        entries = archive.infolist()
        if not 1 <= len(entries) <= 48 or sum(entry.file_size for entry in entries) > MAX_PACKAGE:
            raise ValueError("tamaño o cantidad de archivos ZIP inválidos")
        models, indexes, configs = [], [], []
        names = set()
        for entry in entries:
            name = entry.filename.rstrip("/")
            member = PurePosixPath(name)
            if (not name or len(name) > 300 or any(part in ("", ".", "..") or ":" in part or "\\" in part
                                                  for part in name.split("/"))
                    or name.casefold() in names or stat.S_ISLNK(entry.external_attr >> 16)
                    or entry.flag_bits & 1):
                raise ValueError("ruta, vínculo o cifrado inválido en el ZIP")
            names.add(name.casefold())
            if entry.is_dir():
                continue
            extension = member.suffix.lower()
            if extension == ".pth":
                models.append(entry)
            elif extension == ".index":
                indexes.append(entry)
            elif member.name.lower() == "config.json":
                configs.append(entry)
            elif extension not in (".json", ".txt", ".md"):
                raise ValueError("el ZIP contiene un formato no permitido")
        if len(models) != 1 or len(configs) > 1:
            raise ValueError("se requiere un único .pth de inferencia")
        with archive.open(models[0]) as source:
            copy_limited(source, target / "input.pth", MAX_CHECKPOINT)
        if indexes and external_index is None:
            if len(indexes) > 1:
                indexes = [entry for entry in indexes if PurePosixPath(entry.filename).name.lower().startswith("added_")]
            if len(indexes) != 1:
                raise ValueError("selecciona el índice asociado explícitamente")
            with archive.open(indexes[0]) as source:
                copy_limited(source, target / "input.index", MAX_INDEX)
        if configs:
            with archive.open(configs[0]) as source:
                copy_limited(source, target / "input.json", 4096)


def metadata(path):
    values = read_json(path, 8192)
    if not isinstance(values, dict) or values.get("authorized") is not True:
        raise VoiceFault("rvc_rights_required")
    for key, maximum in (("name", 100), ("source", 512), ("license", 120), ("authorization", 512)):
        text = values.get(key)
        if not isinstance(text, str) or not 1 <= len(text.strip()) <= maximum or any(ord(c) < 32 for c in text):
            raise VoiceFault("rvc_rights_required")
        values[key] = text.strip()
    for name in ("checkpointSha256", "indexSha256"):
        digest = values.get(name, "")
        if not isinstance(digest, str) or digest and not SHA256.fullmatch(digest.lower()):
            raise VoiceFault("model_integrity")
    speaker, protect, rate = values.get("speaker", 0), values.get("protect", 0.33), values.get("indexRate")
    if (type(speaker) is not int or not 0 <= speaker < 4096 or type(protect) not in (float, int)
            or not 0 <= protect <= 0.5 or rate is not None and (type(rate) not in (float, int) or not 0 <= rate <= 1)):
        raise VoiceFault("parameters")
    return values


def convert_checkpoint(path, target, options):
    import torch
    from safetensors.torch import save_file

    if tuple(map(int, torch.__version__.split("+")[0].split(".")[:2])) < (2, 10):
        raise VoiceFault("rvc_runtime_required")
    torch.set_num_threads(4)
    torch.serialization.clear_safe_globals()
    with zipfile.ZipFile(path) as archive:
        entries = archive.infolist()
        names = {entry.filename for entry in entries}
        pickles = [entry for entry in entries if entry.filename.endswith("/data.pkl")]
        if (not 1 <= len(entries) <= 1500 or len(names) != len(entries)
                or sum(entry.file_size for entry in entries) > MAX_CHECKPOINT
                or any(entry.compress_type != zipfile.ZIP_STORED for entry in entries)
                or len(pickles) != 1 or not 0 < pickles[0].file_size <= 1024 * 1024):
            raise ValueError("se requiere un checkpoint PyTorch ZIP de inferencia")
    if torch.serialization.get_unsafe_globals_in_checkpoint(path):
        raise ValueError("clases PyTorch no permitidas")

    def examine(checkpoint):
        state = checkpoint["weight"]
        if not isinstance(state, dict) or not 1 <= len(state) <= 1400:
            raise ValueError("pesos de inferencia inválidos")
        if any(not isinstance(key, str) or not re.fullmatch(r"[A-Za-z0-9_.]{1,130}", key)
               or not isinstance(tensor, torch.Tensor) or tensor.layout != torch.strided or tensor.dim() > 5
               or not tensor.is_contiguous() or not 0 < tensor.numel() <= 16_000_000
               or tensor.dtype not in (torch.float32, torch.float16, torch.int64)
               for key, tensor in state.items()):
            raise ValueError("tensores RVC incompatibles")
        if not 1_000_000 <= sum(tensor.nbytes for tensor in state.values()) <= 180_000_000:
            raise ValueError("tamaño de generador fuera de límites")
        width = state["enc_p.emb_phone.weight"].shape[-1]
        version = checkpoint.get("version", "v1")
        f0 = checkpoint.get("f0", 1)
        if version not in ("v1", "v2") or width != (256 if version == "v1" else 768) or f0 not in (0, 1):
            raise ValueError("generador RVC incompatible")
        config = list(checkpoint["config"])
        if len(config) != 18 or config[-1] not in RATES:
            raise ValueError("frecuencia RVC no admitida")
        config[-3] = state["emb_g.weight"].shape[0]
        info = {"version": version, "f0": bool(f0), "config": config, "speaker": options.get("speaker", 0)}
        return state, info

    _, config = examine(torch.load(path, weights_only=True, map_location="meta", mmap=True))
    if (target / "input.json").exists():
        supplied = read_json(target / "input.json", 4096)
        if supplied != config:
            raise ValueError("config.json no coincide con el generador")
    configuration = target / "config.json"
    configuration.write_text(json.dumps(config), encoding="utf-8")
    rvc_config({"sampleRate": config["config"][-1]}, configuration)
    state, _ = examine(torch.load(path, weights_only=True, map_location="cpu", mmap=True))
    tensors = {}
    for key, value in state.items():
        if value.is_floating_point() and not bool(torch.isfinite(value).all()):
            raise ValueError("el generador contiene pesos no finitos")
        tensors[key] = value.detach().clone()
    save_file(tensors, target / "model.safetensors")
    return config


@contextmanager
def staging(imports, key):
    if key is None:
        with tempfile.TemporaryDirectory(prefix="staging-", dir=imports) as folder:
            yield Path(folder)
        return
    if not re.fullmatch("[a-f0-9]{32}", key):
        raise ValueError("identificador de importación inválido")
    stage = imports / ("staging-" + key)
    stage.mkdir()
    try:
        yield stage
    finally:
        if stage.is_dir():
            for name in STAGED_FILES:
                (stage / name).unlink(missing_ok=True)
            stage.rmdir()


def install(args):
    root = verified_directory(args.models)
    source = args.model
    options = metadata(args.metadata)
    if not (root / "bundle.json").is_file():
        raise VoiceFault("rvc_runtime_required")
    imports = root / "imports"
    imports.mkdir(exist_ok=True)
    verified_directory(imports)
    with staging(imports, args.stage_key) as stage:
        if source.suffix.lower() == ".zip":
            unpack(source, stage, args.index)
        elif source.suffix.lower() == ".pth":
            copy_file(source, stage / "input.pth", MAX_CHECKPOINT)
        else:
            raise ValueError("se requiere .pth o ZIP")
        if args.index is not None:
            if args.index.suffix.lower() != ".index":
                raise ValueError("se requiere un archivo .index")
            copy_file(args.index, stage / "input.index", MAX_INDEX)
        checkpoint = file_info(stage / "input.pth")
        index = file_info(stage / "input.index") if (stage / "input.index").is_file() else None
        for name, asset in (("checkpointSha256", checkpoint), ("indexSha256", index)):
            if (expected := options.get(name)) and (asset is None or asset["sha256"] != expected.lower()):
                raise VoiceFault("model_integrity")
        rate = options.get("indexRate")
        rate = (0.25 if index else 0) if rate is None else rate
        protect = options.get("protect", 0.33)
        if rate > 0 and not index:
            raise VoiceFault("index_unavailable")
        fingerprint = [checkpoint["sha256"], index["sha256"] if index else "", options.get("speaker", 0), rate, protect]
        identifier = hashlib.sha256(json.dumps(fingerprint).encode("ascii")).hexdigest()[:32]
        destination = imports / identifier
        bundle = Bundle(root, args.manifest)
        voice_id = "rvc.local." + identifier
        if destination.exists():
            voice = next((item for item in bundle.profiles(True) if item["id"] == voice_id and item["installed"]), None)
            if voice is None:
                raise VoiceFault("model_integrity")
            return {"id": voice_id, "name": voice["name"], "revision": voice["revision"], "alreadyInstalled": True}
        if sum(voice.startswith("rvc.local.") for voice in bundle.voices) >= 32:
            raise VoiceFault("catalog_full")
        config = convert_checkpoint(stage / "input.pth", stage, options)
        files = ["model.safetensors", "config.json"]
        if index:
            from safetensors.numpy import save_file
            vectors = load_vectors(stage / "input.index", 256 if config["version"] == "v1" else 768)
            save_file(vectors, stage / "retrieval.safetensors")
            files.append("retrieval.safetensors")
            del vectors

        voice = {"name": options["name"], "description": "Perfil de conversión RVC importado localmente.",
                 "source": options["source"], "license": options["license"], "locale": "es-419", "gender": "neutral",
                 "sampleRate": config["config"][-1], "indexRate": rate, "protect": protect}
        record = {"version": 1, "voice": voice, "assets": {name: file_info(stage / name) for name in files},
                  "providers": ["CPU"], "provenance": {"authorization": options["authorization"],
                  "checkpoint": checkpoint, "index": index, "format": config["version"], "f0": config["f0"]}}
        entry = bundle.register_import(f"imports/{stage.name}", identifier, record)
        converter = Converter(bundle)
        samples = {}
        for mode in ("cpu", "gpu") if args.cuda else ("cpu",):
            wav = stage / "probe.wav"
            result = converter.convert(entry, mode, args.validation, wav, index_rate=rate, protect=protect)
            samples[mode] = result
            wav.unlink()
            if mode == "gpu":
                record["providers"].append("CUDA")
        record["verifiedRevision"] = bundle.identity(entry)["revision"]
        for item in stage.glob("input.*"):
            item.unlink()
        (stage / "voice.json").write_text(json.dumps(record, ensure_ascii=False, indent=2), encoding="utf-8")
        try:
            stage.rename(destination)
        except FileExistsError:
            raise VoiceFault("busy") from None
        return {"id": voice_id, "name": voice["name"], "revision": record["verifiedRevision"],
                "format": config["version"], "sampleRate": voice["sampleRate"], "inference": samples}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for argument in ("models", "manifest", "model", "metadata", "validation"):
        parser.add_argument("--" + argument, required=True, type=Path)
    parser.add_argument("--index", type=Path)
    parser.add_argument("--stage-key", help=argparse.SUPPRESS)
    parser.add_argument("--cuda", action="store_true")
    args = parser.parse_args()
    os.environ.update(HF_HUB_OFFLINE="1", TRANSFORMERS_OFFLINE="1", RVC_CUDA_GRAPH="0",
                      TORCH_FORCE_WEIGHTS_ONLY_LOAD="1", OPENBLAS_NUM_THREADS="2")
    sys.addaudithook(disallow_network)
    try:
        print(json.dumps({"ok": True, **install(args)}, allow_nan=False), flush=True)
    except VoiceFault as error:
        print(json.dumps({"ok": False, "error": str(error)}), flush=True)
        return 1
    except (OSError, ValueError, TypeError, KeyError, RuntimeError, AttributeError, EOFError,
            zipfile.BadZipFile, pickle.UnpicklingError) as error:
        print(json.dumps({"ok": False, "error": "rvc_import_invalid", "detail": type(error).__name__}), flush=True)
        return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
