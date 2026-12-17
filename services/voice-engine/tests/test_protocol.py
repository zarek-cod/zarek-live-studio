import json
import tempfile
import unittest
from pathlib import Path

from catalog import Catalog, VoiceFault
from service import request
from text import chunks, normalize


class VoiceProtocolTests(unittest.TestCase):
    def packet(self, **overrides):
        data = {
            "v": 1, "id": "1" * 32, "op": "synthesize",
            "args": {"voiceId": "kokoro.ef_dora", "text": "¿Cómo estás? 👋", "speed": 0.75, "mode": "auto"},
        }
        return (json.dumps(data | overrides) + "\n").encode()

    def test_accepts_unicode_and_speed_boundary(self):
        self.assertEqual("¿Cómo estás? 👋", request(self.packet())["args"]["text"])

    def test_rejects_versions_ids_and_unknown_operations(self):
        for kwargs in [{"v": 2}, {"id": "../file"}, {"op": "download"}]:
            with self.subTest(kwargs=kwargs), self.assertRaises(VoiceFault):
                request(self.packet(**kwargs))

    def test_rejects_paths_speed_over_limit_and_extra_properties(self):
        args = request(self.packet())["args"]
        for changes in [{"path": "C:/Windows/secret.wav"}, {"speed": 2.1}, {"speed": True}, {"text": "x" * 8001}]:
            with self.subTest(changes=changes), self.assertRaises(VoiceFault):
                request(self.packet(args=(args | changes)))

    def test_rejects_duplicate_members(self):
        with self.assertRaises(ValueError):
            request(self.packet().replace(b'{"v": 1,', b'{"v": 1, "v": 1,'))

    def test_normalizes_spanish_and_urls(self):
        self.assertEqual("¿Señor? café 24 enlace saludo", normalize("¿Señor?\t café 24 https://example.org 👋"))
        self.assertEqual("Hola, doctor Díaz", normalize("Hola, Dr. Díaz"))
        self.assertEqual("", normalize("  \u0000\t "))

    def test_long_text_splits_at_words(self):
        whole = " ".join("este texto tiene palabras con acentos ñ " .strip() for _ in range(40))
        segments = list(chunks(whole))
        self.assertGreater(len(segments), 1)
        self.assertTrue(all(len(segment) <= 250 for segment in segments))
        self.assertEqual(whole, " ".join(segments))

    def test_model_path_and_missing_corrupt(self):
        root = Path(__file__).resolve().parents[3]
        with tempfile.TemporaryDirectory() as directory:
            temp = Path(directory)
            catalog = Catalog(root / "models/manifests/voices-v1.json", temp)
            with self.assertRaisesRegex(VoiceFault, "manifest_invalid"):
                catalog.path("../modelo.onnx")
            with self.assertRaisesRegex(VoiceFault, "model_missing"):
                catalog.require("voices-v1.0.bin")
            (temp / "voices-v1.0.bin").write_bytes(b"abc")
            with self.assertRaisesRegex(VoiceFault, "model_corrupt"):
                catalog.require("voices-v1.0.bin")
