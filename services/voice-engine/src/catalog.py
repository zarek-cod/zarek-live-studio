import hashlib
import importlib.util
import json
import re
from pathlib import Path

FILE_NAME = re.compile(r"[A-Za-z0-9][A-Za-z0-9._-]{0,99}\Z")


class VoiceFault(Exception):
    pass


class Catalog:
    def __init__(self, manifest, root):
        data = json.loads(manifest.read_text(encoding="utf-8"))
        if data["version"] != 1:
            raise VoiceFault("manifest_invalid")
        self.root = root.resolve()
        self.assets = data["assets"]
        self.voices = {voice["id"]: voice for voice in data["voices"]}
        self.verified = {}

    def path(self, name):
        if name not in self.assets or not FILE_NAME.fullmatch(name):
            raise VoiceFault("manifest_invalid")
        path = self.root / name
        if path.is_symlink() or path.resolve().parent != self.root:
            raise VoiceFault("model_path")
        return path

    def present(self, name):
        try:
            path = self.path(name)
            return path.is_file() and path.stat().st_size == self.assets[name]["bytes"]
        except (OSError, VoiceFault):
            return False

    def require(self, name):
        path = self.path(name)
        if not path.is_file():
            raise VoiceFault("model_missing")
        stat = path.stat()
        asset = self.assets[name]
        if stat.st_size != asset["bytes"]:
            raise VoiceFault("model_corrupt")
        marker = (stat.st_mtime_ns, stat.st_ctime_ns, stat.st_size)
        if self.verified.get(name) != marker:
            with path.open("rb") as file:
                if hashlib.file_digest(file, "sha256").hexdigest() != asset["sha256"]:
                    raise VoiceFault("model_corrupt")
            self.verified[name] = marker
        return path

    def find(self, voice_id):
        try:
            return self.voices[voice_id]
        except KeyError:
            raise VoiceFault("voice_unknown") from None

    def identity(self, voice, mode, verify=False):
        model = voice["qualityModel"] if voice["engine"] == "kokoro" and mode in ("quality", "gpu") else voice["model"]
        auxiliary = voice["auxiliary"]
        if verify:
            self.require(model)
            self.require(auxiliary)
        digest = hashlib.sha256((voice["id"] + ":" + self.assets[model]["sha256"] + ":" +
                                 self.assets[auxiliary]["sha256"]).encode("ascii")).hexdigest()
        return {"model": model, "revision": digest}

    @staticmethod
    def installed_engine(engine):
        return importlib.util.find_spec("kokoro_onnx" if engine == "kokoro" else "piper_tts") is not None

    def profiles(self):
        for voice in self.voices.values():
            asset = self.assets[voice["model"]]
            yield {
                **{key: voice[key] for key in ("id", "engine", "name", "locale", "gender", "description",
                                              "sampleRate", "license", "source", "model")},
                "size": asset["bytes"],
                "sha256": asset["sha256"],
                "revision": self.identity(voice, "auto")["revision"],
                "installed": self.installed_engine(voice["engine"]) and
                    all(self.present(voice[key]) for key in ("model", "auxiliary")),
                "highQuality": self.present(voice["qualityModel"]) if "qualityModel" in voice else False,
            }
