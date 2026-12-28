import hashlib
import json
import struct
import tempfile
import unittest
import zipfile
from pathlib import Path

from catalog import VoiceFault
from rvc_backend import Bundle
from rvc_import import metadata, unpack
from rvc_retrieval import load_vectors


class RvcImportTests(unittest.TestCase):
    def setUp(self):
        self.folder = tempfile.TemporaryDirectory()
        self.addCleanup(self.folder.cleanup)
        self.root = Path(self.folder.name)

    def test_zip_pairs_nested_checkpoint_with_added_index(self):
        archive = self.root / "voice.zip"
        with zipfile.ZipFile(archive, "w") as zip_file:
            zip_file.writestr("RVC/model.pth", b"weights")
            zip_file.writestr("RVC/trained_voice.index", b"empty-training-index")
            zip_file.writestr("RVC/added_voice.index", b"retrieval")
        target = self.root / "stage"
        target.mkdir()
        unpack(archive, target, None)
        self.assertEqual((target / "input.pth").read_bytes(), b"weights")
        self.assertEqual((target / "input.index").read_bytes(), b"retrieval")
        self.assertFalse((target / "RVC").exists())

    def test_rejects_archive_traversal_and_case_conflicts(self):
        for name in ("../voice.pth", "C:/voice.pth", "folder/VOICE.PTH"):
            with self.subTest(name=name):
                archive = self.root / "invalid.zip"
                with zipfile.ZipFile(archive, "w") as zip_file:
                    zip_file.writestr("folder/voice.pth", b"weights")
                    zip_file.writestr(name, b"second")
                with self.assertRaises(ValueError):
                    unpack(archive, self.root, None)
                self.assertFalse((self.root / "input.pth").exists())

    def test_authorization_is_required_even_when_a_license_is_entered(self):
        manifest = self.root / "metadata.json"
        manifest.write_text(json.dumps({"name": "Prueba", "source": "Local", "license": "CC BY 4.0",
                                        "authorization": "Autorización del titular"}), encoding="utf-8")
        with self.assertRaisesRegex(VoiceFault, "rvc_rights_required"):
            metadata(manifest)

    def test_bounds_and_recognizes_flat_l2_index_without_faiss(self):
        index = self.root / "fixture.index"
        prefix = b"IxF2" + struct.pack("<iqqqBi", 256, 8, 0, 0, 1, 1)
        index.write_bytes(prefix + struct.pack("<Q", 8 * 256) + bytes(8 * 256 * 4))
        self.assertEqual(load_vectors(index, 256)["vectors"].shape, (8, 256))
        with self.assertRaises(ValueError):
            load_vectors(index, 768)
        index.write_bytes(prefix + struct.pack("<Q", 2 ** 63))
        with self.assertRaises(ValueError):
            load_vectors(index, 256)

    def test_imported_voice_proof_depends_on_own_files_and_index(self):
        identifier = "a" * 32
        bundle_path = self.root / "imports" / identifier
        bundle_path.mkdir(parents=True)

        def asset(path):
            file = self.root / path
            file.parent.mkdir(parents=True, exist_ok=True)
            data = file.name.encode()
            file.write_bytes(data)
            return {"bytes": len(data), "sha256": hashlib.sha256(data).hexdigest()}

        assets = {name: asset(name) for name in ("hubert/model.safetensors", "rmvpe.safetensors")}
        manifest = self.root / "catalog.json"
        manifest.write_text(json.dumps({"version": 1, "voices": [{"id": "rvc.fixture", "engine": "rvc",
                            "model": "fixture.safetensors", "config": "fixture.json", "sampleRate": 40000}]}))
        (self.root / "bundle.json").write_text(json.dumps({"version": 1, "assets": assets}))
        record = {"version": 1, "providers": ["CPU"],
                  "voice": {"name": "Prueba", "sampleRate": 32000, "indexRate": 0.25, "protect": 0.33},
                  "assets": {name: asset(f"imports/{identifier}/{name}")
                             for name in ("model.safetensors", "config.json", "retrieval.safetensors")}}
        bundle = Bundle(self.root, manifest)
        voice = bundle.register_import(f"imports/{identifier}", identifier, record)
        record["verifiedRevision"] = bundle.identity(voice)["revision"]
        (bundle_path / "voice.json").write_text(json.dumps(record))
        bundle = Bundle(self.root, manifest)
        self.assertTrue(next(bundle.profiles())["installed"])
        (bundle_path / "retrieval.safetensors").write_bytes(b"corrupt")
        self.assertFalse(next(bundle.profiles())["installed"])
