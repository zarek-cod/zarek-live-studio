"""Local RVC generator, ContentVec extractor and RMVPE pitch model."""

import hashlib
import json
import math
import os
import re
import stat
import sys
import time
import wave
from pathlib import Path

from catalog import VoiceFault
from rvc_assets import INDEX, METADATA, SHA256, UPSTREAM, local_file, verify

MAX_WAV = 32 * 1024 * 1024
SOURCE_RATE = 16000
HOP = 160
MAX_SECONDS = 60
CHUNK_SAMPLES = 12 * SOURCE_RATE
CONTEXT = SOURCE_RATE // 4
OVERLAP = SOURCE_RATE // 50
RATES = (32000, 40000, 48000)
IMPORT_ID = re.compile(r"[0-9a-f]{32}")
IMPORT_FILES = {"model.safetensors", "config.json", "retrieval.safetensors"}


def object_pairs(pairs):
    result = {}
    for key, value in pairs:
        if key in result:
            raise ValueError("campo duplicado")
        result[key] = value
    return result


def read_json(path, limit=65536):
    if not path.is_file() or path.stat().st_size > limit:
        raise ValueError("manifiesto RVC no disponible")
    return json.loads(path.read_text(encoding="utf-8"), object_pairs_hook=object_pairs)


def elapsed(start):
    return round((time.perf_counter() - start) * 1000, 3)


class Bundle:
    def __init__(self, root, manifest):
        self.root = root
        data = read_json(manifest)
        prepared = read_json(local_file(root, "bundle.json"))
        if data.get("version") != 1 or prepared.get("version") != 1:
            raise ValueError("versión de catálogo RVC no admitida")
        self.assets = prepared["assets"]
        voices = data["voices"]
        if not isinstance(voices, list) or not 1 <= len(voices) <= 128:
            raise ValueError("catálogo RVC inválido")
        if not isinstance(self.assets, dict) or len(self.assets) > 260:
            raise ValueError("inventario RVC inválido")
        self.voices = {}
        for voice in voices:
            voice_id = voice["id"]
            if (voice_id in self.voices or not voice_id.startswith("rvc.") or len(voice_id) > 80
                    or voice["engine"] != "rvc" or voice["sampleRate"] not in RATES
                    or not voice["model"].endswith(".safetensors") or not voice["config"].endswith(".json")):
                raise ValueError("perfil RVC inválido")
            self.voices[voice_id] = voice
        self.verified = {}
        imports = root / "imports"
        if imports.is_dir() and not imports.is_symlink() and not (
            getattr(imports.lstat(), "st_file_attributes", 0) & stat.FILE_ATTRIBUTE_REPARSE_POINT
        ):
            for folder in sorted(imports.iterdir())[:128]:
                if not IMPORT_ID.fullmatch(folder.name):
                    continue
                try:
                    record = read_json(local_file(root, f"imports/{folder.name}/voice.json"))
                    self.register_import(f"imports/{folder.name}", folder.name, record)
                except (OSError, ValueError, KeyError, TypeError, AttributeError):
                    continue

    def register_import(self, prefix, identifier, record):
        voice, files, providers = record["voice"], record["assets"], record["providers"]
        if (record["version"] != 1 or not isinstance(files, dict)
                or not {"model.safetensors", "config.json"} <= files.keys() <= IMPORT_FILES
                or not isinstance(providers, list) or not 1 <= len(providers) <= 2
                or any(provider not in ("CPU", "CUDA") for provider in providers)
                or voice["sampleRate"] not in RATES):
            raise ValueError("registro de voz RVC inválido")
        for asset in files.values():
            if (type(asset["bytes"]) is not int or not 0 < asset["bytes"] <= 400_000_000
                    or not SHA256.fullmatch(asset["sha256"])):
                raise ValueError("huella de voz RVC inválida")
        registered = {**voice, "id": f"rvc.local.{identifier}", "engine": "rvc",
                      "model": prefix + "/model.safetensors", "config": prefix + "/config.json"}
        if "retrieval.safetensors" in files:
            registered["retrieval"] = prefix + "/retrieval.safetensors"
        elif registered.get("indexRate", 0) != 0:
            raise ValueError("el perfil requiere un índice")
        for key, low, high in (("indexRate", 0, 1), ("protect", 0, 0.5)):
            value = registered[key]
            if type(value) not in (int, float) or not low <= value <= high:
                raise ValueError("parámetros de conversión fuera de límites")
        if not isinstance(registered.get("name"), str) or not 1 <= len(registered["name"]) <= 100:
            raise ValueError("nombre de voz importada inválido")
        self.assets.update({prefix + "/" + name: info for name, info in files.items()})
        registered["importedProviders"] = providers
        registered["verifiedRevision"] = record.get("verifiedRevision")
        self.voices[registered["id"]] = registered
        return registered

    def require(self, name):
        asset = self.assets[name]
        size, digest = asset["bytes"], asset["sha256"]
        if type(size) is not int or not 0 < size <= 400_000_000 or not SHA256.fullmatch(digest):
            raise ValueError("huella de archivo RVC inválida")
        path = local_file(self.root, name)
        status = path.stat()
        current = (status.st_size, status.st_mtime_ns, status.st_ctime_ns, status.st_ino, digest)
        if self.verified.get(name) != current:
            verify(self.root, name, size, digest)
            self.verified[name] = current
        return path

    def voice(self, voice_id):
        if voice_id not in self.voices:
            raise VoiceFault("voice_missing")
        return self.voices[voice_id]

    def identity_assets(self, voice):
        keys = (voice["model"], voice["config"], "hubert/model.safetensors", "rmvpe.safetensors")
        if retrieval := voice.get("retrieval"):
            return keys + (retrieval,)
        return keys + ("saisho.index",) if voice["id"] == "rvc.saisho-utane" and "saisho.index" in self.assets else keys

    def verify_voice(self, voice):
        for name in self.identity_assets(voice):
            self.require(name)

    def identity(self, voice):
        fingerprint = [voice["id"], *(self.assets[name]["sha256"] for name in self.identity_assets(voice))]
        if "importedProviders" in voice:
            fingerprint.extend(str(voice[name]) for name in ("indexRate", "protect"))
        return {"model": voice["model"], "revision": hashlib.sha256(":".join(fingerprint).encode("ascii")).hexdigest()}

    def proof(self, name):
        try:
            proof = read_json(local_file(self.root, name))
        except (OSError, ValueError):
            proof = {}
        return proof if isinstance(proof, dict) else {}

    def profiles(self, cuda_available=False):
        proof = self.proof("verified-voices.json")
        gpu_proof = self.proof("verified-gpu-voices.json") if cuda_available else {}
        for voice in self.voices.values():
            if any(name not in self.assets for name in self.identity_assets(voice)):
                continue
            identity = self.identity(voice)
            imported = "importedProviders" in voice
            approved = (voice.get("verifiedRevision") if imported else proof.get(voice["id"])) == identity["revision"]
            if approved:
                try:
                    self.verify_voice(voice)
                except (OSError, ValueError):
                    approved = False
            metadata = self.assets[voice["model"]]
            providers = ["CPU"] if approved else []
            if approved and gpu_proof.get(voice["id"]) == identity["revision"]:
                providers.append("CUDA")
            if imported:
                providers = [item for item in voice["importedProviders"] if item == "CPU" or cuda_available] if approved else []
            yield {**voice, **identity, "sha256": metadata["sha256"], "size": metadata["bytes"],
                   "highQuality": False, "installed": bool(providers), "providers": providers}

    def upstream(self):
        for name, (size, digest) in UPSTREAM.items():
            verify(self.root, f"upstream/{name}", size, digest)
        root = self.root / "upstream"
        files = {item.relative_to(root).as_posix() for item in root.rglob("*") if item.is_file()}
        if files != set(UPSTREAM):
            raise ValueError("archivos no esperados en la arquitectura RVC")
        for name, (_, size, digest) in METADATA.items():
            verify(self.root, name, size, digest)
        sys.dont_write_bytecode = True
        if str(root) not in sys.path:
            sys.path.insert(0, str(root))


def rvc_config(voice, path):
    args = read_json(path, 4096)
    if args.keys() != {"version", "f0", "config", "speaker"} or args["version"] not in ("v1", "v2"):
        raise ValueError("versión de generador incompatible")
    config = args["config"]
    if not isinstance(config, list) or len(config) != 18 or type(args["f0"]) is not bool:
        raise ValueError("configuración de generador inválida")
    spec, segment, inter, hidden, filt, heads, layers, kernel, drop, res, res_k, dilations, up, up_ch, up_k, speakers, gin, rate = config
    if (not 1 <= spec <= 1025 or not 1 <= segment <= 64 or not 1 <= inter <= 384
            or not 1 <= hidden <= 384 or not 1 <= filt <= 1024 or not 1 <= heads <= 8
            or hidden % heads or not 1 <= layers <= 12 or kernel not in (3, 5, 7) or not 0 <= drop <= 0.5
            or res not in ("1", "2") or not 1 <= len(res_k) <= 4 or len(res_k) != len(dilations)
            or not all(type(x) is int and 1 <= x <= 15 for x in res_k)
            or not all(isinstance(row, list) and 1 <= len(row) <= 4
                       and all(type(x) is int and 1 <= x <= 16 for x in row) for row in dilations)
            or not 1 <= len(up) <= 6 or len(up) != len(up_k)
            or not all(type(x) is int and 2 <= x <= 32 for x in up)
            or not all(type(x) is int and 2 <= x <= 64 for x in up_k) or not 1 <= up_ch <= 512
            or not 1 <= speakers <= 4096 or not 1 <= gin <= 512 or not 0 <= args["speaker"] < speakers
            or rate != voice["sampleRate"] or math.prod(up) * 100 != rate):
        raise ValueError("dimensiones del generador fuera de límites")
    return args


class Converter:
    def __init__(self, bundle):
        import numpy as np
        import torch
        from safetensors.torch import load_file
        from scipy.signal import resample_poly
        from transformers import HubertConfig, HubertModel

        self.bundle = bundle
        self.np = np
        self.torch = torch
        self.loaded = None
        self.extractor = self.generator = self.pitch = self.index = None
        bundle.upstream()
        # Complete the first native imports before the Windows main thread waits on stdin.
        from infer.module import models
        from infer.rmvpe import E2E, MelSpectrogram, RMVPE

        self.models = models
        self.pitch_classes = E2E, MelSpectrogram, RMVPE
        self.content_classes = HubertConfig, HubertModel
        self.load_file = load_file
        self.resample_poly = resample_poly

    def unload(self):
        self.extractor = self.generator = self.pitch = self.index = None
        self.loaded = None
        if self.torch.cuda.is_initialized():
            self.torch.cuda.empty_cache()

    def load(self, voice, mode, index_rate=0, stop=None):
        self.check_cancelled(stop)
        self.bundle.verify_voice(voice)
        if mode == "auto":
            mode = "gpu" if "CUDA" in voice.get("importedProviders", []) and self.torch.cuda.is_available() else "cpu"
        use_index = index_rate > 0
        key = (voice["id"], self.bundle.identity(voice)["revision"], mode, use_index)
        if self.loaded == key:
            return 0.0

        import torch.nn as nn
        models = self.models
        E2E, MelSpectrogram, RMVPE = self.pitch_classes
        HubertConfig, HubertModel = self.content_classes
        load_file = self.load_file

        self.unload()
        self.check_cancelled(stop)
        started = time.perf_counter()
        torch = self.torch
        torch.set_num_threads(2 if mode == "gaming" else min(4, os.cpu_count() or 1))
        self.device = torch.device("cuda:0" if mode == "gpu" else "cpu")
        if mode == "gpu" and not torch.cuda.is_available():
            raise VoiceFault("gpu_unavailable")
        config = rvc_config(voice, self.bundle.require(voice["config"]))
        self.version, self.f0, self.speaker = config["version"], config["f0"], config["speaker"]
        if self.version == "v1":
            generator = models.SynthesizerTrnMs256NSFsid if self.f0 else models.SynthesizerTrnMs256NSFsid_nono
        else:
            generator = models.SynthesizerTrnMs768NSFsid if self.f0 else models.SynthesizerTrnMs768NSFsid_nono
        synthesizer = generator(*config["config"], is_half=False)
        del synthesizer.enc_q
        synth_weights = load_file(self.bundle.require(voice["model"]))
        synthesizer.load_state_dict(synth_weights, strict=True)
        synthesizer.remove_weight_norm()
        self.generator = synthesizer.eval().to(self.device)

        self.check_cancelled(stop)
        content_config = HubertConfig.from_dict(read_json(self.bundle.root / "hubert/config.json"))
        extractor = HubertModel(content_config)
        extractor.final_proj = nn.Linear(768, 256)
        content_weights = load_file(self.bundle.require("hubert/model.safetensors"))
        # The published inference-only ContentVec weights contain no training mask embedding.
        missing, unexpected = extractor.load_state_dict(content_weights, strict=False)
        if unexpected or not set(missing) <= {"masked_spec_embed"}:
            raise ValueError("pesos ContentVec incompatibles")
        self.extractor = extractor.eval().to(self.device)

        self.check_cancelled(stop)
        if self.f0:
            pitch = RMVPE.__new__(RMVPE)
            pitch.device, pitch.is_half = self.device, False
            pitch.mel_extractor = MelSpectrogram(False, 128, SOURCE_RATE, 1024, HOP, None, 30, 8000).to(self.device)
            pitch_model = E2E(4, 1, (2, 2))
            pitch_model.load_state_dict(load_file(self.bundle.require("rmvpe.safetensors")), strict=True)
            pitch.model = pitch_model.eval().to(self.device)
            pitch.cents_mapping = self.np.pad(20 * self.np.arange(360) + 1997.3794084376191, (4, 4))
            self.pitch = pitch
        if use_index:
            self.index = self.load_index(voice)
        self.loaded = key
        return elapsed(started)

    def check_cancelled(self, stop):
        if stop is not None and stop.is_set():
            if self.loaded is None:
                self.unload()
            raise VoiceFault("cancelled")

    def load_index(self, voice):
        if retrieval := voice.get("retrieval"):
            from rvc_retrieval import open_vectors
            from safetensors.numpy import load_file
            return open_vectors(self.bundle.require(retrieval), 256 if self.version == "v1" else 768,
                                self.np, load_file)
        if voice["id"] != "rvc.saisho-utane" or "saisho.index" not in self.bundle.assets:
            raise VoiceFault("index_unavailable")
        import faiss

        _, size, digest = INDEX
        path = verify(self.bundle.root, "saisho.index", size, digest)
        faiss.omp_set_num_threads(2)
        index = faiss.read_index(str(path))
        if index.d != (256 if self.version == "v1" else 768) or not 8 <= index.ntotal <= 200_000:
            raise VoiceFault("index_invalid")
        vectors = index.reconstruct_n(0, index.ntotal)
        if vectors.shape != (index.ntotal, index.d) or not self.np.isfinite(vectors).all():
            raise VoiceFault("index_invalid")
        index.nprobe = min(4, getattr(index, "nlist", 4))
        return index, vectors

    def convert_chunk(self, audio, pitch, index_rate, protect):
        np, torch = self.np, self.torch
        with torch.inference_mode():
            source = torch.from_numpy(audio).to(self.device)
            hidden = self.extractor(source[None], output_hidden_states=self.version == "v1")
            features = self.extractor.final_proj(hidden.hidden_states[9]) if self.version == "v1" else hidden.last_hidden_state
            original = features
            if self.index is not None:
                index, vectors = self.index
                distances, indices = index.search(features[0].cpu().numpy(), 8)
                if (indices < 0).any() and hasattr(index, "nprobe"):
                    index.nprobe = min(index.nlist, 32)
                    distances, indices = index.search(features[0].cpu().numpy(), 8)
                if (indices < 0).any() or (indices >= len(vectors)).any() or not np.isfinite(distances).all():
                    raise VoiceFault("index_invalid")
                weights = np.square(1 / np.maximum(distances, 1e-8))
                retrieved = (vectors[indices] * (weights / weights.sum(1, keepdims=True))[:, :, None]).sum(1)
                features = torch.lerp(features, torch.from_numpy(retrieved[None]).to(self.device), index_rate)
            features = features.repeat_interleave(2, dim=1)
            frames = min(audio.size // HOP, features.shape[1])
            features = features[:, :frames]
            length = torch.tensor([frames], device=self.device, dtype=torch.long)
            speaker = torch.tensor([self.speaker], device=self.device, dtype=torch.long)
            if self.pitch is not None:
                f0 = self.pitch.infer_from_audio(source)[:frames] * (2 ** (pitch / 12))
                if not np.isfinite(f0).all():
                    raise VoiceFault("audio_invalid")
                scaled = 1127 * np.log1p(f0 / 700)
                minimum, maximum = 1127 * np.log1p(np.array([50, 1100]) / 700)
                coarse = np.rint(np.clip((scaled - minimum) * 254 / (maximum - minimum) + 1, 1, 255))
                continuous = torch.from_numpy(f0[None].astype(np.float32)).to(self.device)
                pitch_bins = torch.from_numpy(coarse[None].astype(np.int64)).to(self.device)
                if self.index is not None and protect < 0.5:
                    gate = torch.where(continuous[..., None] > 0, 1.0, protect)
                    features = torch.lerp(original.repeat_interleave(2, dim=1)[:, :frames], features, gate)
                generated = self.generator.infer(features, length, pitch_bins, continuous, speaker)[0]
            else:
                generated = self.generator.infer(features, length, speaker)[0]
            if generated.device != self.device:
                raise VoiceFault("engine_failed")
            return generated[0, 0].float().cpu().numpy()

    def convert(self, voice, mode, source, output, pitch=0, index_rate=0, protect=0.33, stop=None):
        self.check_cancelled(stop)
        np = self.np
        np_audio, source_rate = self.read_pcm(source)
        factor = math.gcd(source_rate, SOURCE_RATE)
        audio = self.resample_poly(np_audio, SOURCE_RATE // factor, source_rate // factor).astype(np.float32, copy=False)
        if mode == "gpu" and self.torch.cuda.is_available():
            self.torch.cuda.init()
            self.torch.cuda.reset_peak_memory_stats(0)
        load_time = self.load(voice, mode, index_rate, stop)
        target_rate = voice["sampleRate"]
        samples_per_hop = target_rate // 100
        started = time.perf_counter()
        first = None
        chunks = []
        step = CHUNK_SAMPLES - OVERLAP
        padded = np.pad(audio, (CONTEXT, CONTEXT), mode="reflect")
        for position in range(0, audio.size, step):
            if stop is not None and stop.is_set():
                raise VoiceFault("cancelled")
            count = min(CHUNK_SAMPLES, audio.size - position)
            context = padded[position:position + count + 2 * CONTEXT]
            decoded = self.convert_chunk(context, pitch, index_rate, protect)
            prefix = CONTEXT * samples_per_hop // HOP
            expected = round(count * target_rate / SOURCE_RATE)
            clip = decoded[prefix:prefix + expected]
            if clip.size < expected:
                raise VoiceFault("audio_invalid")
            if chunks:
                blend = min(clip.size, round(OVERLAP * target_rate / SOURCE_RATE))
                ramp = np.linspace(0, 1, blend, dtype=np.float32)
                chunks[-1][-blend:] = chunks[-1][-blend:] * (1 - ramp) + clip[:blend] * ramp
                clip = clip[blend:]
            chunks.append(clip)
            first = first if first is not None else elapsed(started)
            if position + count == audio.size:
                break
        samples = np.concatenate(chunks)
        if stop is not None and stop.is_set():
            raise VoiceFault("cancelled")
        if not np.isfinite(samples).all() or samples.size == 0 or np.max(np.abs(samples)) < 0.0001:
            raise VoiceFault("audio_invalid")
        peak = np.max(np.abs(samples))
        pcm = (samples / max(peak / 0.97, 1) * 32767).astype("<i2")
        with wave.open(str(output), "wb") as wav:
            wav.setparams((1, 2, target_rate, 0, "NONE", "not compressed"))
            wav.writeframes(pcm.tobytes())
        result = {"loadMs": load_time, "firstChunkMs": first, "conversionMs": elapsed(started),
                  "provider": "CUDA" if self.device.type == "cuda" else "CPU",
                  "seconds": samples.size / target_rate, "bytes": output.stat().st_size}
        if self.device.type == "cuda":
            result |= {"peakCudaBytes": self.torch.cuda.max_memory_allocated(0),
                       "reservedCudaBytes": self.torch.cuda.memory_reserved(0)}
        return result

    def read_pcm(self, path):
        path = Path(path)
        info = path.lstat()
        if (not stat.S_ISREG(info.st_mode) or info.st_size > MAX_WAV or info.st_nlink != 1
                or getattr(info, "st_file_attributes", 0) & stat.FILE_ATTRIBUTE_REPARSE_POINT):
            raise VoiceFault("audio_path")
        with wave.open(str(path), "rb") as wav:
            rate, frames = wav.getframerate(), wav.getnframes()
            if (wav.getnchannels() != 1 or wav.getsampwidth() != 2 or not 8000 <= rate <= 96000
                    or not rate // 10 <= frames <= MAX_SECONDS * rate):
                raise VoiceFault("audio_invalid")
            raw = wav.readframes(frames)
        if len(raw) != frames * 2:
            raise VoiceFault("audio_invalid")
        return self.np.frombuffer(raw, dtype="<i2").astype(self.np.float32) / 32768, rate
