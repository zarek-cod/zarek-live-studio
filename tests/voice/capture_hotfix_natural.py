import argparse
import json
import tempfile
from pathlib import Path

from voice_bench import Worker


TEXT = ("¡Hola, Luna_27! ¿Listos para la partida? Gracias por las cinco rosas. Vamos dos a uno, equipo. "
        "Si se abre el camino por la derecha, nos reunimos en la torre y esperamos a Sofía antes de avanzar.")


def main():
    parser = argparse.ArgumentParser()
    for name in ("service", "manifest", "models", "output"):
        parser.add_argument("--" + name, required=True, type=lambda path: Path(path).resolve())
    parser.add_argument("--text", default=TEXT)
    args = parser.parse_args()
    args.output.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix="zarek-hotfix-voice-", dir=args.output.parent) as directory:
        worker = Worker(args.service, args.manifest, args.models, Path(directory))
        report = {}
        try:
            for identifier, filename in (("kokoro.ef_dora", "kokoro-dora.wav"), ("piper.ald", "piper-ald.wav")):
                report[identifier] = worker.synthesize(identifier, args.text, destination=args.output / filename)
        finally:
            worker.close()
        report["workerExited"] = worker.process.poll() is not None
    (args.output.parent / "natural-comparison.json").write_text(
        json.dumps({"text": args.text, "results": report}, ensure_ascii=False, indent=2), encoding="utf-8")


if __name__ == "__main__":
    main()
