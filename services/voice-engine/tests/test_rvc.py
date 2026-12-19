import hashlib
import json
import tempfile
import unittest
from pathlib import Path

from catalog import VoiceFault
from rvc_assets import local_file, verify
from rvc_backend import Bundle, Converter
from rvc_service import parse


class RvcProtocolTests(unittest.TestCase):
    def convert_packet(self, **extra):
        packet = {"v": 1, "id": "f" * 32, "op": "convert",
                  "args": {"voiceId": "rvc.saisho-utane", "mode": "cpu", "pitch": 0, **extra}}
        return (json.dumps(packet) + "\n").encode()

    def test_accepts_convert_and_optional_retrieval_parameters(self):
        request = parse(self.convert_packet(indexRate=0.25, protect=0.33))
        self.assertEqual("convert", request["op"])
        self.assertEqual(0.25, request["args"]["indexRate"])

    def test_rejects_paths_invalid_parameters_and_duplicated_header(self):
        for arguments in ({"path": "C:/sample.wav"}, {"pitch": True}, {"pitch": 25}, {"protect": 1},
                          {"indexRate": float("nan")}, {"indexRate": -1}):
            with self.subTest(arguments=arguments), self.assertRaises(VoiceFault):
                parse(self.convert_packet(**arguments))
        with self.assertRaises(ValueError):
            parse(self.convert_packet().replace(b'"v": 1,', b'"v": 1, "v": 1,'))

    def test_rejects_traversal_and_corrupt_file(self):
        with tempfile.TemporaryDirectory(prefix="zarek-rvc-test-") as folder:
            root = Path(folder)
            (root / "sample.safetensors").write_bytes(b"bad")
            with self.assertRaises(ValueError):
                local_file(root, "../sample.safetensors")
            with self.assertRaisesRegex(ValueError, "SHA-256"):
                verify(root, "sample.safetensors", 3, "0" * 64)

    def test_installed_profile_requires_intact_bundle_even_with_existing_proof(self):
        with tempfile.TemporaryDirectory(prefix="zarek-rvc-bundle-") as folder:
            root = Path(folder)
            voice = {"id": "rvc.saisho-utane", "engine": "rvc", "sampleRate": 48000,
                     "model": "saisho.safetensors", "config": "saisho.json"}
            assets = {}
            for name in ("saisho.safetensors", "saisho.json", "hubert/model.safetensors",
                         "rmvpe.safetensors", "saisho.index"):
                file = root / name
                file.parent.mkdir(exist_ok=True)
                content = name.encode()
                file.write_bytes(content)
                assets[name] = {"bytes": len(content), "sha256": hashlib.sha256(content).hexdigest()}
            manifest = root / "voices.json"
            manifest.write_text(json.dumps({"version": 1, "voices": [voice]}), encoding="utf-8")
            (root / "bundle.json").write_text(json.dumps({"version": 1, "assets": assets}), encoding="utf-8")
            bundle = Bundle(root, manifest)
            proof = {voice["id"]: bundle.identity(voice)["revision"]}
            (root / "verified-voices.json").write_text(json.dumps(proof), encoding="utf-8")
            self.assertTrue(next(bundle.profiles())["installed"])
            self.assertEqual(next(bundle.profiles(cuda_available=True))["providers"], ["CPU"])
            (root / "verified-gpu-voices.json").write_text(json.dumps(proof), encoding="utf-8")
            self.assertEqual(next(bundle.profiles(cuda_available=True))["providers"], ["CPU", "CUDA"])
            self.assertEqual(next(bundle.profiles())["providers"], ["CPU"])
            converter = Converter.__new__(Converter)
            converter.bundle = bundle
            converter.loaded = (voice["id"], proof[voice["id"]], "cpu", True)
            index = root / "saisho.index"
            original = index.read_bytes()
            index.write_bytes(b"!" * len(original))
            self.assertFalse(next(bundle.profiles())["installed"])
            with self.assertRaisesRegex(ValueError, "SHA-256"):
                converter.load(voice, "cpu", index_rate=0.25)
            index.write_bytes(original)
            self.assertTrue(next(bundle.profiles())["installed"])
            (root / "saisho.safetensors").unlink()
            self.assertFalse(next(bundle.profiles())["installed"])


if __name__ == "__main__":
    unittest.main()
