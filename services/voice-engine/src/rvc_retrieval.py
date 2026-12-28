"""Bounded readers for the FAISS flat layouts emitted by classic RVC."""

import struct

MAX_VECTORS = 120_000
MAX_LISTS = 4096


def load_vectors(path, dimension):
    import numpy as np

    with path.open("rb") as stream:
        def read(size):
            if size < 0 or size > end - stream.tell():
                raise ValueError("índice RVC incompleto")
            return stream.read(size)

        def fields(pattern):
            return struct.unpack("<" + pattern, read(struct.calcsize("<" + pattern)))

        def header(limit):
            width, count, _, _, trained, metric = fields("iqqqBi")
            if width != dimension or not 1 <= count <= limit or trained != 1 or metric != 1:
                raise ValueError("dimensión o métrica de índice incompatible")
            return count

        def flat(count):
            if fields("Q")[0] != count * dimension:
                raise ValueError("tamaño de códigos FAISS incompatible")
            return np.frombuffer(read(count * dimension * 4), dtype="<f4").reshape(count, dimension).copy()

        end = path.stat().st_size
        kind = read(4)
        count = header(MAX_VECTORS)
        if count < 8:
            raise ValueError("el índice no contiene ocho vecinos")
        if kind == b"IxF2":
            values = {"vectors": flat(count)}
        elif kind == b"IwFl":
            lists, probes = fields("QQ")
            if not 1 <= probes <= lists <= MAX_LISTS or read(4) != b"IxF2" or header(MAX_LISTS) != lists:
                raise ValueError("cuantizador FAISS incompatible")
            centroids = flat(lists)
            direct_map, direct_count = fields("BQ")
            if direct_map not in (0, 1, 2) or direct_count != (count if direct_map == 1 else 0):
                raise ValueError("mapa directo FAISS incompatible")
            read(direct_count * 8)
            if direct_map == 2:
                pairs = fields("Q")[0]
                if pairs != count:
                    raise ValueError("mapa directo FAISS incompleto")
                read(pairs * 16)
            if read(4) != b"ilar" or fields("QQ") != (lists, dimension * 4):
                raise ValueError("listas invertidas FAISS incompatibles")
            layout, length = fields("4sQ")
            if layout == b"full" and length == lists:
                sizes = list(fields(f"{lists}Q"))
            elif layout == b"sprs" and length <= lists * 2 and length % 2 == 0:
                sizes = [0] * lists
                for slot, size in struct.iter_unpack("<QQ", read(length * 8)):
                    if slot >= lists or size == 0 or sizes[slot] != 0:
                        raise ValueError("lista FAISS inválida")
                    sizes[slot] = size
            else:
                raise ValueError("distribución de listas FAISS incompatible")
            if sum(sizes) != count or end - stream.tell() != count * (dimension * 4 + 8):
                raise ValueError("longitud de listas FAISS inválida")
            vectors = np.empty((count, dimension), dtype=np.float32)
            offset = 0
            for size in sizes:
                if size:
                    vectors[offset:offset + size] = np.frombuffer(
                        read(size * dimension * 4), dtype="<f4").reshape(size, dimension)
                    stream.seek(size * 8, 1)
                    offset += size
            values = {"vectors": vectors, "centroids": centroids, "sizes": np.array(sizes, dtype=np.int64)}
        else:
            raise ValueError("se requiere FAISS IndexFlatL2 o IndexIVFFlat")
        if stream.tell() != end or any(not np.isfinite(value).all() for value in values.values()):
            raise ValueError("índice FAISS inválido")
        return values


class Retrieval:
    def __init__(self, np, vectors, centroids=None, sizes=None):
        self.np = np
        self.vectors = vectors
        self.norms = np.einsum("ij,ij->i", vectors, vectors)
        self.centroids = centroids
        if centroids is not None:
            self.offsets = np.concatenate(([0], np.cumsum(sizes)))
            self.centroid_norms = np.einsum("ij,ij->i", centroids, centroids)

    def search(self, features, count):
        np = self.np
        norms = np.einsum("ij,ij->i", features, features)
        if self.centroids is None:
            order = None
        else:
            distance = self.centroid_norms[None, :] - 2 * (features @ self.centroids.T)
            pool = min(32, len(self.centroids))
            candidates = np.argpartition(distance, pool - 1, axis=1)[:, :pool]
            rank = np.take_along_axis(distance, candidates, axis=1).argsort(axis=1)
            order = np.take_along_axis(candidates, rank, axis=1)

        distances = np.empty((len(features), count), dtype=np.float32)
        indices = np.empty((len(features), count), dtype=np.int64)
        for row, feature in enumerate(features):
            if order is None:
                pool_distances = self.norms - 2 * (self.vectors @ feature)
                found = np.argpartition(pool_distances, count - 1)[:count]
                distances[row], indices[row] = pool_distances[found], found
                continue
            groups = []
            available = 0
            for position, cluster in enumerate(order[row]):
                begin, end = self.offsets[cluster:cluster + 2]
                if end > begin:
                    groups.append(np.arange(begin, end))
                    available += end - begin
                if available >= count and position >= 3:
                    break
            pool_indices = np.concatenate(groups) if available >= count else np.arange(len(self.vectors))
            pool_distances = self.norms[pool_indices] - 2 * (self.vectors[pool_indices] @ feature)
            found = np.argpartition(pool_distances, count - 1)[:count]
            distances[row], indices[row] = pool_distances[found], pool_indices[found]
        return np.maximum(distances + norms[:, None], 0), indices


def open_vectors(path, dimension, np, load_file):
    data = load_file(path)
    vectors = data["vectors"]
    if (vectors.dtype != np.float32 or vectors.ndim != 2 or vectors.shape[1] != dimension
            or not 8 <= vectors.shape[0] <= MAX_VECTORS or not np.isfinite(vectors).all()
            or np.max(np.abs(vectors)) > 10_000):
        raise ValueError("vectores RVC inválidos")
    if data.keys() == {"vectors"}:
        return Retrieval(np, vectors), vectors
    centroids, sizes = data["centroids"], data["sizes"]
    if (data.keys() != {"vectors", "centroids", "sizes"} or centroids.dtype != np.float32
            or sizes.dtype != np.int64 or sizes.ndim != 1 or not 1 <= len(sizes) <= MAX_LISTS
            or centroids.shape != (len(sizes), dimension) or not np.isfinite(centroids).all()
            or np.max(np.abs(centroids)) > 10_000
            or any(not 0 <= int(size) <= len(vectors) for size in sizes) or sum(map(int, sizes)) != len(vectors)):
        raise ValueError("listas RVC inválidas")
    return Retrieval(np, vectors, centroids, sizes), vectors
