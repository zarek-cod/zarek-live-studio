"""Pinned inputs for the RVC experiment. The inference process reads only SafeTensors."""

import hashlib
import re
import stat

SAISHO_REVISION = "7a61b17e4f014fc5013a489f2b5cd3a7ee9e2b1a"
RVC_REVISION = "81eed5e8f68b6bed1789f682fe78cdd324495afc"
RVC_MODELS_REVISION = "e6d0c1a17da07c33557852f9dfa2bd44cc75737d"
SAISHO = f"https://huggingface.co/Saisho-Utane/Saisho-Model-RVC/resolve/{SAISHO_REVISION}"
RVC_MODELS = f"https://huggingface.co/lj1995/VoiceConversionWebUI/resolve/{RVC_MODELS_REVISION}"
RVC_CODE = ("https://raw.githubusercontent.com/RVC-Project/Retrieval-based-Voice-Conversion-WebUI/"
            f"{RVC_REVISION}")

CHECKPOINTS = {
    "saisho.pth": (f"{SAISHO}/model.pth", 57577658,
                   "82312a29a3996a451aaa3d3776566cec85b47b5414fce53da82b2d66b04f3d35"),
    "hubert/pytorch_model.bin": (f"{RVC_MODELS}/hubert_base/pytorch_model.bin", 189206711,
                                "cc8c20f4b90a520757260197a3ff2505705a7adbd20ad9eeaa4e1a9b38442ef5"),
    "rmvpe.pt": (f"{RVC_MODELS}/rmvpe.pt", 181184272,
                 "6d62215f4306e3ca278246188607209f09af3dc77ed4232efdd069798c4ec193"),
}
METADATA = {
    "hubert/config.json": (f"{RVC_MODELS}/hubert_base/config.json", 1492,
                           "0346950779dfb7f9316fa74ed846e2b8a22a08eedfdc5387b73f327cb1a4a7cf"),
    "hubert/preprocessor_config.json": (f"{RVC_MODELS}/hubert_base/preprocessor_config.json", 225,
                                        "7c1976a680fb7acc757cd36fb08eef878fa36c70b4c9d2d595df9c608bbbbf0e"),
}
UPSTREAM = {
    "LICENSE": (1142, "bec61ed1eb9a3748644ddbc50303aa6978e14eeaba46822e59a006c722b52585"),
    "infer/module/models.py": (35798, "769615b8dbed4775c8083881663a79c0e5ec0b662dd5f0c0a1bc3ccdd9827e99"),
    "infer/module/modules.py": (17775, "b1aa77b0921468a61492fa89ed1f1212cd22fee3caa551befe44d8ab359fd2f1"),
    "infer/module/attentions.py": (15994, "8820e6047353d99344fc73fbb6c69d85e4f61066fc498982cc895e9577d4519f"),
    "infer/module/commons.py": (5463, "132a907eff444907861e63684c04c88ae631d03707470858f7c53f857b0cc5c8"),
    "infer/module/transforms.py": (7458, "fb0d3320adf32ca0eaa44dd56e8922927f77ec3dd45c775e10c3da1704072c6a"),
    "infer/rmvpe.py": (24108, "074171aec63e4b68f04d8691c62af50a1d99b9bc6dc56c4d6749fad4ba64853a"),
    "tools/cuda_graph.py": (7721, "e3b4ce4fc8a33a3a921e70f78ce6965440c770d79d3ce71fb9f215db3a2db1a2"),
}
INDEX = (f"{SAISHO}/model.index", 278065619,
         "e9f7396e5db3077274c720d055e43abb8f1eac5609cbdf48b198ca4f4a35cad5")
SHA256 = re.compile(r"[a-f0-9]{64}\Z")


def local_file(root, relative):
    path = root
    for part in relative.split("/"):
        if not re.fullmatch(r"[a-zA-Z0-9_][a-zA-Z0-9_.-]{0,100}", part):
            raise ValueError("ruta RVC inválida")
        path /= part
        stat_result = path.lstat()
        if stat.S_ISLNK(stat_result.st_mode) or (
            getattr(stat_result, "st_file_attributes", 0) & stat.FILE_ATTRIBUTE_REPARSE_POINT
        ):
            raise ValueError("vínculo o punto de reanálisis RVC")
    if not stat.S_ISREG(stat_result.st_mode) or stat_result.st_nlink != 1:
        raise ValueError("archivo RVC inválido")
    return path


def verify(root, relative, size, digest):
    file = local_file(root, relative)
    if not SHA256.fullmatch(digest) or file.stat().st_size != size:
        raise ValueError("tamaño RVC inválido")
    with file.open("rb") as stream:
        if hashlib.file_digest(stream, "sha256").hexdigest() != digest:
            raise ValueError("SHA-256 RVC inválido")
    return file
