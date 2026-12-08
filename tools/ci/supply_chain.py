"""Identidad verificable de la imagen y SBOM de la cadena CI -> ACR -> ACA.

El workflow construye un unico tar, lo escanea y lo publica. Este modulo fija
ese contrato distinguiendo identificadores que no son equivalentes:

- docker_engine_id: el ID que expone `docker inspect` (en el almacen containerd
  actual, el digest del indice OCI).
- oci_config_digest: SHA-256 del blob de configuracion de la imagen.
- oci_manifest_digest: digest del manifiesto de imagen linux/amd64.
- oci_index_digest: digest del indice OCI que referencia el manifiesto y la
  atestacion.
- tar_sha256: SHA-256 del archivo Docker/OCI completo.

Trivy reporta como ImageID el config digest, no el ID del motor Docker. Por eso
la comparacion de Trivy se hace contra oci_config_digest.

La CLI no acepta rutas por argumento: usa nombres fijos, igual que el guard de
Semgrep, para no reintroducir Path Traversal. Los TAR se leen con `tarfile` sin
extractall y solo se leen blobs concretos con limites de tamano.

El run y el commit duenos de la evidencia se toman de SOURCE_RUN_ID y
SOURCE_SHA cuando el consumidor es otro workflow; en el CI que produce la
evidencia se conservan GITHUB_RUN_ID y GITHUB_SHA. SOURCE_RUN_ATTEMPT es
opcional y solo se exige si el consumidor lo fija. Nunca se usa la identidad
del propio archivo como autoridad.
"""
from __future__ import annotations

import hashlib
import json
import os
import re
import sys
import tarfile
from datetime import datetime, timezone
from pathlib import Path
from typing import Any

IDENTITY_FILE = Path("image-identity.json")
TAR_FILE = Path("unihome-ci.tar")
TRIVY_REPORT = Path("reports/trivy.json")
SBOM_FILE = Path("reports/sbom.cdx.json")
SBOM_HASH_FILE = Path("reports/sbom.cdx.json.sha256")

SHA256_PATTERN = re.compile(r"^[0-9a-f]{64}$")
DIGEST_PATTERN = re.compile(r"^sha256:[0-9a-f]{64}$")
COMMIT_PATTERN = re.compile(r"^[0-9a-f]{40}$")
RUN_ID_PATTERN = re.compile(r"^[0-9]+$")
BLOB_PATH_PATTERN = re.compile(r"^blobs/sha256/([0-9a-f]{64})$")

MAX_METADATA_BYTES = 1024 * 1024
PLATFORM = "linux/amd64"
OCI_INDEX_TYPES = frozenset({
    "application/vnd.oci.image.index.v1+json",
    "application/vnd.docker.distribution.manifest.list.v2+json",
})
OCI_MANIFEST_TYPES = frozenset({
    "application/vnd.oci.image.manifest.v1+json",
    "application/vnd.docker.distribution.manifest.v2+json",
})


class SupplyChainError(Exception):
    """Una invariante de identidad o evidencia no se cumple."""


def sha256_file(path: Path, chunk_size: int = 1024 * 1024) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as handle:
        while chunk := handle.read(chunk_size):
            digest.update(chunk)
    return digest.hexdigest()


def _sha256_bytes(content: bytes) -> str:
    return hashlib.sha256(content).hexdigest()


def _require(condition: bool, message: str) -> None:
    if not condition:
        raise SupplyChainError(message)


def _read_json(path: Path) -> dict[str, Any]:
    try:
        payload = json.loads(path.read_text(encoding="utf-8"))
    except FileNotFoundError as error:
        raise SupplyChainError(f"No existe el archivo requerido: {path.name}") from error
    except json.JSONDecodeError as error:
        raise SupplyChainError(f"JSON invalido en {path.name}.") from error
    _require(isinstance(payload, dict), f"{path.name} debe ser un objeto JSON.")
    return payload


def _parse_json_value(content: bytes, label: str) -> Any:
    try:
        return json.loads(content)
    except (UnicodeDecodeError, json.JSONDecodeError) as error:
        raise SupplyChainError(f"JSON invalido en {label}.") from error


def _parse_json(content: bytes, label: str) -> dict[str, Any]:
    payload = _parse_json_value(content, label)
    _require(isinstance(payload, dict), f"{label} debe ser un objeto JSON.")
    return payload


def _digest(value: Any, label: str) -> str:
    _require(
        isinstance(value, str) and bool(DIGEST_PATTERN.fullmatch(value)),
        f"Digest invalido en {label}.",
    )
    return value


def _blob_digest(path: Any, label: str) -> str:
    _require(isinstance(path, str), f"Ruta de blob invalida en {label}.")
    match = BLOB_PATH_PATTERN.fullmatch(path)
    _require(match is not None, f"Ruta de blob insegura o invalida en {label}.")
    return f"sha256:{match.group(1)}"


def _safe_member_name(member: tarfile.TarInfo) -> str:
    name = member.name
    _require(isinstance(name, str) and bool(name), "Entrada TAR sin nombre.")
    _require("\x00" not in name, "Entrada TAR con byte nulo.")
    _require(not name.startswith(("/", "\\")), "Entrada TAR con ruta absoluta.")
    _require(not re.match(r"^[A-Za-z]:", name), "Entrada TAR con unidad Windows.")
    _require("\\" not in name, "Entrada TAR con separador Windows.")
    _require(not name.endswith("/"), "Entrada TAR con directorio inesperado.")
    parts = name.split("/")
    _require(
        all(part not in ("", ".", "..") for part in parts),
        "Entrada TAR con componente de ruta inseguro.",
    )
    return name


def _read_member(
    members: dict[str, tarfile.TarInfo],
    tar: tarfile.TarFile,
    name: str,
    limit: int,
) -> bytes:
    member = members.get(name)
    _require(member is not None, f"Falta la entrada TAR requerida: {name}.")
    _require(member.isfile(), f"La entrada TAR {name} no es un archivo regular.")
    _require(member.size <= limit, f"La entrada TAR {name} excede el limite seguro.")
    handle = tar.extractfile(member)
    _require(handle is not None, f"No se pudo leer la entrada TAR {name}.")
    content = handle.read(limit + 1)
    _require(len(content) <= limit, f"La entrada TAR {name} excede el limite seguro.")
    return content


def _blob_member(
    members: dict[str, tarfile.TarInfo],
    digest: str,
    label: str,
) -> tarfile.TarInfo:
    _digest(digest, label)
    name = f"blobs/sha256/{digest.removeprefix('sha256:')}"
    member = members.get(name)
    _require(member is not None, f"Falta el blob {name} referenciado por {label}.")
    _require(member.isfile(), f"El blob {name} no es un archivo regular.")
    return member


def _sha256_member(
    members: dict[str, tarfile.TarInfo],
    tar: tarfile.TarFile,
    digest: str,
    label: str,
) -> str:
    member = _blob_member(members, digest, label)
    handle = tar.extractfile(member)
    _require(handle is not None, f"No se pudo leer el blob {digest} ({label}).")
    hasher = hashlib.sha256()
    read = 0
    while chunk := handle.read(1024 * 1024):
        read += len(chunk)
        _require(read <= member.size, f"El blob {digest} excede su tamano declarado.")
        hasher.update(chunk)
    _require(read == member.size, f"El blob {digest} esta truncado ({label}).")
    return hasher.hexdigest()


def _read_blob(
    members: dict[str, tarfile.TarInfo],
    tar: tarfile.TarFile,
    digest: str,
    label: str,
    limit: int = MAX_METADATA_BYTES,
) -> bytes:
    member = _blob_member(members, digest, label)
    content = _read_member(members, tar, member.name, limit)
    _require(
        f"sha256:{_sha256_bytes(content)}" == digest,
        f"El blob {digest} no coincide con sus bytes reales ({label}).",
    )
    return content


def inspect_docker_archive(
    tar_path: Path,
    *,
    expected_tag: str,
    expected_engine_id: str | None = None,
) -> dict[str, Any]:
    """Lee el TAR sin extraerlo y devuelve identidades OCI inequivocas."""
    _require(tar_path.is_file(), f"No existe el artefacto {tar_path.name}.")
    _require(bool(expected_tag), "El tag esperado es invalido.")

    with tarfile.open(tar_path, "r:*") as tar:
        members: dict[str, tarfile.TarInfo] = {}

        for member in tar.getmembers():
            name = _safe_member_name(member)
            _require(
                name not in members,
                f"Entrada TAR duplicada: {name}.",
            )
            members[name] = member

        for required in ("manifest.json", "index.json", "oci-layout"):
            _require(required in members, f"Falta {required} en el archivo Docker.")

        layout = _parse_json(
            _read_member(members, tar, "oci-layout", MAX_METADATA_BYTES),
            "oci-layout",
        )
        _require(
            layout.get("imageLayoutVersion") == "1.0.0",
            "Version de layout OCI no soportada.",
        )

        manifest_doc = _parse_json_value(
            _read_member(members, tar, "manifest.json", MAX_METADATA_BYTES),
            "manifest.json",
        )
        _require(
            isinstance(manifest_doc, list) and len(manifest_doc) == 1,
            "manifest.json debe contener exactamente una imagen.",
        )
        image_entry = manifest_doc[0]
        _require(isinstance(image_entry, dict), "manifest.json contiene una entrada invalida.")

        repo_tags = image_entry.get("RepoTags")
        _require(
            isinstance(repo_tags, list) and len(repo_tags) == 1,
            "La imagen debe tener exactamente un RepoTag.",
        )
        _require(
            repo_tags[0] == expected_tag,
            "El tag del archivo Docker no coincide con el tag construido.",
        )

        config_path = image_entry.get("Config")
        config_digest = _blob_digest(config_path, "manifest.json.Config")
        config_bytes = _read_blob(
            members, tar, config_digest, "config de imagen")
        config = _parse_json(config_bytes, "config de imagen")
        _require(
            config.get("architecture") == "amd64" and config.get("os") == "linux",
            "La imagen debe ser linux/amd64.",
        )

        rootfs = config.get("rootfs")
        _require(isinstance(rootfs, dict), "La configuracion no contiene rootfs.")
        diff_ids = rootfs.get("diff_ids")
        _require(
            isinstance(diff_ids, list) and len(diff_ids) > 0,
            "La configuracion no contiene diff_ids.",
        )
        for diff_id in diff_ids:
            _digest(diff_id, "rootfs.diff_ids")

        index_doc = _parse_json(
            _read_member(members, tar, "index.json", MAX_METADATA_BYTES),
            "index.json",
        )
        _require(
            index_doc.get("schemaVersion") == 2,
            "index.json no declara schemaVersion 2.",
        )
        root_manifests = index_doc.get("manifests")
        _require(
            isinstance(root_manifests, list) and len(root_manifests) == 1,
            "index.json debe contener exactamente un descriptor raiz.",
        )
        root_descriptor = root_manifests[0]
        _require(
            isinstance(root_descriptor, dict),
            "El descriptor raiz de index.json es invalido.",
        )
        root_digest = _digest(
            root_descriptor.get("digest"), "index.json.manifests[0].digest")
        root_media_type = root_descriptor.get("mediaType")
        _require(
            root_media_type in OCI_INDEX_TYPES,
            "El descriptor raiz no es un indice OCI soportado.",
        )
        root_index_bytes = _read_blob(
            members, tar, root_digest, "indice OCI raiz")
        root_index = _parse_json(root_index_bytes, "indice OCI raiz")
        _require(
            root_index.get("schemaVersion") == 2,
            "El indice OCI no declara schemaVersion 2.",
        )

        image_manifests = root_index.get("manifests")
        _require(
            isinstance(image_manifests, list) and len(image_manifests) > 0,
            "El indice OCI no contiene manifiestos.",
        )

        candidates: list[dict[str, Any]] = []
        for descriptor in image_manifests:
            _require(isinstance(descriptor, dict), "Descriptor OCI invalido.")
            annotations = descriptor.get("annotations") or {}
            if annotations.get("vnd.docker.reference.type") == "attestation-manifest":
                continue
            platform = descriptor.get("platform") or {}
            if platform.get("os") == "linux" and platform.get("architecture") == "amd64":
                candidates.append(descriptor)

        _require(
            len(candidates) == 1,
            "El indice OCI debe contener exactamente un manifiesto linux/amd64.",
        )
        image_descriptor = candidates[0]
        _require(
            image_descriptor.get("mediaType") in OCI_MANIFEST_TYPES,
            "El manifiesto linux/amd64 no es un manifiesto de imagen soportado.",
        )
        manifest_digest = _digest(
            image_descriptor.get("digest"), "manifiesto linux/amd64")
        manifest_bytes = _read_blob(
            members, tar, manifest_digest, "manifiesto linux/amd64")
        image_manifest = _parse_json(manifest_bytes, "manifiesto linux/amd64")
        _require(
            image_manifest.get("schemaVersion") == 2,
            "El manifiesto de imagen no declara schemaVersion 2.",
        )

        config_descriptor = image_manifest.get("config")
        _require(
            isinstance(config_descriptor, dict),
            "El manifiesto no contiene el descriptor de configuracion.",
        )
        _require(
            _digest(config_descriptor.get("digest"), "manifiesto.config.digest")
            == config_digest,
            "El config digest del manifiesto no coincide con manifest.json.",
        )
        _require(
            config_descriptor.get("size") == len(config_bytes),
            "El tamano del config no coincide con el descriptor del manifiesto.",
        )

        layers = image_manifest.get("layers")
        _require(
            isinstance(layers, list) and len(layers) > 0,
            "El manifiesto no contiene capas.",
        )
        manifest_layers = image_entry.get("Layers")
        _require(
            isinstance(manifest_layers, list) and len(manifest_layers) == len(layers),
            "manifest.json no referencia exactamente las mismas capas que el manifiesto OCI.",
        )
        for layer_path, layer in zip(manifest_layers, layers):
            _require(isinstance(layer, dict), "Descriptor de capa invalido.")
            _require(
                _blob_digest(layer_path, "manifest.json.Layers")
                == _digest(layer.get("digest"), "capa"),
                "manifest.json y el manifiesto OCI discrepan en una capa.",
            )

        for layer in layers:
            _require(isinstance(layer, dict), "Descriptor de capa invalido.")
            layer_digest = _digest(layer.get("digest"), "capa")
            layer_size = layer.get("size")
            _require(
                isinstance(layer_size, int) and layer_size >= 0,
                "Tamano de capa invalido.",
            )
            layer_member = _blob_member(members, layer_digest, "capa")
            _require(
                layer_member.size == layer_size,
                f"El tamano de la capa {layer_digest} no coincide con su descriptor.",
            )
            _require(
                f"sha256:{_sha256_member(members, tar, layer_digest, 'capa')}"
                == layer_digest,
                f"La capa {layer_digest} no coincide con sus bytes reales.",
            )

        engine_id = root_digest
        engine_kind = "oci_index"

        if expected_engine_id is not None:
            _require(
                bool(DIGEST_PATTERN.fullmatch(expected_engine_id)),
                "El Docker engine ID esperado es invalido.",
            )
            _require(
                expected_engine_id in (root_digest, config_digest),
                "El Docker engine ID no corresponde al indice ni al config del TAR.",
            )
            engine_id = expected_engine_id
            engine_kind = (
                "oci_index" if expected_engine_id == root_digest else "config"
            )

        return {
            "docker_engine_id": engine_id,
            "docker_engine_id_kind": engine_kind,
            "oci_config_digest": config_digest,
            "oci_manifest_digest": manifest_digest,
            "oci_index_digest": root_digest,
            "rootfs_diff_ids": list(diff_ids),
            "platform": PLATFORM,
            "tag": repo_tags[0],
        }


def build_identity(
    *,
    tag: str,
    docker_engine_id: str,
    docker_engine_id_kind: str,
    oci_config_digest: str,
    oci_manifest_digest: str,
    oci_index_digest: str,
    rootfs_diff_ids: list[str],
    tar_sha256: str,
    commit: str,
    run_id: str,
    run_attempt: str,
    repository: str,
    created_at: str | None = None,
) -> dict[str, Any]:
    _require(bool(tag) and len(tag) <= 200, "El tag de la imagen es invalido.")
    _require(
        bool(DIGEST_PATTERN.fullmatch(docker_engine_id)),
        "El Docker engine ID es invalido.",
    )
    _require(
        docker_engine_id_kind in ("oci_index", "config"),
        "El tipo de Docker engine ID es invalido.",
    )
    _require(
        bool(DIGEST_PATTERN.fullmatch(oci_config_digest)),
        "El OCI config digest es invalido.",
    )
    _require(
        bool(DIGEST_PATTERN.fullmatch(oci_manifest_digest)),
        "El OCI manifest digest es invalido.",
    )
    _require(
        bool(DIGEST_PATTERN.fullmatch(oci_index_digest)),
        "El OCI index digest es invalido.",
    )
    _require(
        isinstance(rootfs_diff_ids, list) and len(rootfs_diff_ids) > 0,
        "Los rootfs diff_ids son invalidos.",
    )
    for diff_id in rootfs_diff_ids:
        _require(
            bool(DIGEST_PATTERN.fullmatch(diff_id)),
            "Un rootfs diff_id es invalido.",
        )
    _require(
        bool(SHA256_PATTERN.fullmatch(tar_sha256)),
        "El SHA-256 del tar es invalido.",
    )
    _require(bool(COMMIT_PATTERN.fullmatch(commit)), "El commit debe ser un SHA-1 de 40 hex.")
    _require(bool(RUN_ID_PATTERN.fullmatch(run_id)), "El run_id es invalido.")
    _require(bool(RUN_ID_PATTERN.fullmatch(run_attempt)), "El run_attempt es invalido.")
    _require(bool(repository.strip()), "El repositorio es invalido.")

    return {
        "schema_version": 2,
        "tag": tag,
        "docker_engine_id": docker_engine_id,
        "docker_engine_id_kind": docker_engine_id_kind,
        "oci_config_digest": oci_config_digest,
        "oci_manifest_digest": oci_manifest_digest,
        "oci_index_digest": oci_index_digest,
        "rootfs_diff_ids": list(rootfs_diff_ids),
        "platform": PLATFORM,
        "tar_sha256": tar_sha256,
        "commit": commit,
        "run_id": run_id,
        "run_attempt": run_attempt,
        "repository": repository,
        "created_at": created_at or datetime.now(timezone.utc).isoformat(),
    }


def verify_identity(
    identity: dict[str, Any],
    *,
    tar_path: Path,
    expected_commit: str,
    expected_repository: str | None = None,
    expected_run_id: str | None = None,
    expected_run_attempt: str | None = None,
) -> None:
    _require(identity.get("schema_version") == 2, "Version de identidad no soportada.")
    _require(tar_path.is_file(), f"No existe el artefacto {tar_path.name}.")
    _require(
        bool(COMMIT_PATTERN.fullmatch(expected_commit)),
        "El commit esperado es invalido.",
    )
    _require(
        identity.get("commit") == expected_commit,
        "La identidad fue creada para otro commit.",
    )
    _require(
        bool(SHA256_PATTERN.fullmatch(str(identity.get("tar_sha256", "")))),
        "La identidad no contiene un SHA-256 de tar valido.",
    )
    _require(
        bool(RUN_ID_PATTERN.fullmatch(str(identity.get("run_id", "")))),
        "La identidad no contiene un run_id valido.",
    )
    _require(
        bool(RUN_ID_PATTERN.fullmatch(str(identity.get("run_attempt", "")))),
        "La identidad no contiene un run_attempt valido.",
    )
    _require(
        bool(str(identity.get("repository", "")).strip()),
        "La identidad no contiene repositorio.",
    )

    if expected_repository is not None:
        _require(
            bool(expected_repository.strip()),
            "El repositorio esperado es invalido.",
        )
        _require(
            identity.get("repository") == expected_repository,
            "La identidad fue creada para otro repositorio.",
        )

    if expected_run_id is not None:
        _require(
            bool(RUN_ID_PATTERN.fullmatch(expected_run_id)),
            "El run_id esperado es invalido.",
        )
        _require(
            identity.get("run_id") == expected_run_id,
            "La identidad fue creada para otro run.",
        )

    # run_attempt solo se compara cuando el consumidor lo fija de forma
    # explicita. El CI de origen puede reutilizar el artefacto exitoso de un
    # intento anterior del mismo run; la certificacion cruzada puede exigir un
    # intento exacto con SOURCE_RUN_ATTEMPT.
    if expected_run_attempt is not None:
        _require(
            bool(RUN_ID_PATTERN.fullmatch(expected_run_attempt)),
            "El run_attempt esperado es invalido.",
        )
        _require(
            identity.get("run_attempt") == expected_run_attempt,
            "La identidad fue creada para otro intento del run.",
        )

    tar_hash = sha256_file(tar_path)
    _require(
        tar_hash == identity["tar_sha256"],
        f"El tar no coincide con la identidad certificada (real={tar_hash}).",
    )

    archive = inspect_docker_archive(
        tar_path,
        expected_tag=str(identity.get("tag", "")),
        expected_engine_id=str(identity.get("docker_engine_id", "")),
    )

    for field in (
        "oci_config_digest",
        "oci_manifest_digest",
        "oci_index_digest",
        "docker_engine_id_kind",
        "rootfs_diff_ids",
        "platform",
        "tag",
    ):
        _require(
            identity.get(field) == archive[field],
            f"La identidad no coincide con el TAR en {field}.",
        )


def _validate_cyclonedx(sbom: dict[str, Any]) -> None:
    _require(sbom.get("bomFormat") == "CycloneDX", "El SBOM no es CycloneDX.")
    _require(bool(sbom.get("specVersion")), "El SBOM no declara specVersion.")
    components = sbom.get("components")
    _require(
        isinstance(components, list) and len(components) > 0,
        "El SBOM no contiene componentes.",
    )


def _attributable_properties(identity: dict[str, Any]) -> dict[str, str]:
    return {
        "unihome:commit": str(identity.get("commit", "")),
        "unihome:run-id": str(identity.get("run_id", "")),
        "unihome:run-attempt": str(identity.get("run_attempt", "")),
        "unihome:artifact-sha256": str(identity.get("tar_sha256", "")),
        "unihome:docker-engine-id": str(identity.get("docker_engine_id", "")),
        "unihome:docker-engine-id-kind": str(identity.get("docker_engine_id_kind", "")),
        "unihome:oci-config-digest": str(identity.get("oci_config_digest", "")),
        "unihome:oci-manifest-digest": str(identity.get("oci_manifest_digest", "")),
        "unihome:oci-index-digest": str(identity.get("oci_index_digest", "")),
        "unihome:rootfs-diff-ids": ",".join(identity.get("rootfs_diff_ids", [])),
        "unihome:platform": str(identity.get("platform", "")),
        "unihome:image-tag": str(identity.get("tag", "")),
    }


def _sbom_properties(sbom: dict[str, Any]) -> list[Any]:
    metadata = sbom.get("metadata")
    _require(isinstance(metadata, dict), "El SBOM no contiene metadata.")
    properties = metadata.get("properties", [])
    _require(isinstance(properties, list), "metadata.properties del SBOM es invalido.")
    return properties


def _validate_identity_properties(
    sbom: dict[str, Any],
    identity: dict[str, Any],
    *,
    require_all: bool,
) -> None:
    expected = _attributable_properties(identity)
    found: dict[str, str] = {}

    for item in _sbom_properties(sbom):
        _require(isinstance(item, dict), "Una propiedad del SBOM no es un objeto.")
        name = item.get("name")

        if name not in expected:
            continue

        value = item.get("value")
        _require(
            isinstance(value, str) and bool(value),
            f"La propiedad {name} del SBOM no tiene valor.",
        )
        _require(name not in found, f"Propiedad duplicada en el SBOM: {name}.")
        _require(
            value == expected[name],
            f"Propiedad contradictoria en el SBOM: {name}.",
        )
        found[name] = value

    if require_all:
        missing = sorted(set(expected) - set(found))
        _require(
            not missing,
            "Faltan propiedades de identidad en el SBOM: " + ", ".join(missing),
        )


def verify_scan(
    identity: dict[str, Any],
    *,
    trivy_path: Path,
    sbom_path: Path,
    expected_artifact: str,
) -> dict[str, Any]:
    _require(trivy_path.is_file(), "Falta el reporte de Trivy de la imagen.")
    _require(sbom_path.is_file(), "Falta el SBOM CycloneDX de la imagen.")

    report = _read_json(trivy_path)
    _require(
        report.get("ArtifactName") == expected_artifact,
        "Trivy escaneo un artefacto distinto del construido.",
    )

    metadata = report.get("Metadata")
    _require(isinstance(metadata, dict), "El reporte de Trivy no contiene Metadata.")
    _require(
        metadata.get("ImageID") == identity.get("oci_config_digest"),
        "El config digest escaneado no coincide con la imagen construida.",
    )

    repositories = metadata.get("RepoTags")
    if isinstance(repositories, list) and repositories:
        _require(
            identity.get("tag") in repositories,
            "El tag escaneado no coincide con el tag construido.",
        )

    sbom = _read_json(sbom_path)
    _validate_cyclonedx(sbom)
    return sbom


def verify_sbom_evidence(
    identity: dict[str, Any],
    *,
    sbom_path: Path,
    hash_path: Path,
) -> dict[str, Any]:
    _require(sbom_path.is_file(), "Falta el SBOM CycloneDX de la imagen.")
    _require(hash_path.is_file(), "Falta el SHA-256 publicado del SBOM.")

    sbom = _read_json(sbom_path)
    _validate_cyclonedx(sbom)
    _validate_identity_properties(sbom, identity, require_all=True)

    published = hash_path.read_text(encoding="utf-8").strip().split()
    _require(
        len(published) == 2,
        "El archivo de SHA-256 del SBOM debe tener hash y nombre de archivo.",
    )
    published_hash, published_name = published
    _require(
        bool(SHA256_PATTERN.fullmatch(published_hash)),
        "El SHA-256 publicado del SBOM es invalido.",
    )
    _require(
        published_name == sbom_path.name,
        "El SHA-256 publicado corresponde a otro archivo.",
    )

    actual = sha256_file(sbom_path)
    _require(
        actual == published_hash,
        "El SBOM no coincide con el SHA-256 publicado.",
    )

    return sbom


def annotate_sbom(
    sbom: dict[str, Any],
    identity: dict[str, Any],
) -> dict[str, Any]:
    _require(sbom.get("bomFormat") == "CycloneDX", "El SBOM no es CycloneDX.")
    metadata = sbom.setdefault("metadata", {})
    _require(isinstance(metadata, dict), "metadata del SBOM es invalido.")

    properties = metadata.setdefault("properties", [])
    _require(isinstance(properties, list), "metadata.properties del SBOM es invalido.")

    attributable = _attributable_properties(identity)
    existing = {
        item.get("name")
        for item in properties
        if isinstance(item, dict) and item.get("name") in attributable
    }
    _require(
        not existing,
        "El SBOM ya contiene propiedades de identidad; no se reanota.",
    )

    for name, value in attributable.items():
        _require(bool(value), f"Valor ausente para {name}.")
        properties.append({"name": name, "value": value})

    return sbom


def _create_from_environment() -> None:
    image_id = os.environ.get("IMAGE_ID", "")
    tar_sha256 = os.environ.get("TAR_SHA256", "")
    tag = os.environ.get("IMAGE_TAG", "")
    commit = os.environ.get("GITHUB_SHA", "")
    run_id = os.environ.get("GITHUB_RUN_ID", "")
    run_attempt = os.environ.get("GITHUB_RUN_ATTEMPT", "")
    repository = os.environ.get("GITHUB_REPOSITORY", "")

    computed_tar_sha256 = sha256_file(TAR_FILE)
    _require(
        computed_tar_sha256 == tar_sha256,
        "El SHA-256 del TAR no coincide con el valor construido.",
    )

    archive = inspect_docker_archive(
        TAR_FILE,
        expected_tag=tag,
        expected_engine_id=image_id,
    )

    identity = build_identity(
        tag=tag,
        docker_engine_id=image_id,
        docker_engine_id_kind=archive["docker_engine_id_kind"],
        oci_config_digest=archive["oci_config_digest"],
        oci_manifest_digest=archive["oci_manifest_digest"],
        oci_index_digest=archive["oci_index_digest"],
        rootfs_diff_ids=archive["rootfs_diff_ids"],
        tar_sha256=computed_tar_sha256,
        commit=commit,
        run_id=run_id,
        run_attempt=run_attempt,
        repository=repository,
    )
    IDENTITY_FILE.write_text(
        json.dumps(identity, indent=2, sort_keys=True) + "\n",
        encoding="utf-8",
    )
    print(f"Identidad de imagen escrita en {IDENTITY_FILE}.")


def _expected_evidence_commit() -> str:
    """Commit dueno de la evidencia, nunca inferido solo desde la identidad."""
    return os.environ.get("SOURCE_SHA") or os.environ.get("GITHUB_SHA", "")


def _expected_evidence_run_id() -> str:
    """Run dueno de la evidencia, nunca inferido solo desde la identidad.

    En el CI de origen el productor y el consumidor son el mismo run, por lo
    que GITHUB_RUN_ID sigue siendo el valor por defecto. En la certificacion
    OCI, SOURCE_RUN_ID ya fue validado por el guard contra la API de GitHub y
    debe prevalecer; no se reescribe ni se toma del archivo de identidad.
    """
    run_id = os.environ.get("SOURCE_RUN_ID") or os.environ.get("GITHUB_RUN_ID")
    _require(bool(run_id), "No hay un run de evidencia definido.")
    return run_id


def _expected_evidence_run_attempt() -> str | None:
    """Intento opcional de la evidencia; vacio conserva la tolerancia a reruns."""
    return os.environ.get("SOURCE_RUN_ATTEMPT") or None


def _load_identity() -> dict[str, Any]:
    identity = _read_json(IDENTITY_FILE)
    expected_commit = _expected_evidence_commit()
    expected_repository = os.environ.get("GITHUB_REPOSITORY") or None
    expected_run_id = _expected_evidence_run_id()
    expected_run_attempt = _expected_evidence_run_attempt()

    verify_identity(
        identity,
        tar_path=TAR_FILE,
        expected_commit=expected_commit,
        expected_repository=expected_repository,
        expected_run_id=expected_run_id,
        expected_run_attempt=expected_run_attempt,
    )
    return identity


def _verify_identity_only() -> None:
    _load_identity()
    print("Identidad Docker/OCI del artefacto verificada.")


def _scan_only() -> None:
    identity = _load_identity()
    sbom = verify_scan(
        identity,
        trivy_path=TRIVY_REPORT,
        sbom_path=SBOM_FILE,
        expected_artifact=TAR_FILE.name,
    )
    annotate_sbom(sbom, identity)
    SBOM_FILE.write_text(
        json.dumps(sbom, indent=2, sort_keys=True) + "\n",
        encoding="utf-8",
    )
    SBOM_HASH_FILE.write_text(
        f"{sha256_file(SBOM_FILE)}  {SBOM_FILE.name}\n",
        encoding="utf-8",
    )
    print("Identidad, escaneo y SBOM anotados; checksum generado.")


def _verify_only() -> None:
    identity = _load_identity()
    verify_scan(
        identity,
        trivy_path=TRIVY_REPORT,
        sbom_path=SBOM_FILE,
        expected_artifact=TAR_FILE.name,
    )
    verify_sbom_evidence(
        identity,
        sbom_path=SBOM_FILE,
        hash_path=SBOM_HASH_FILE,
    )
    print("Identidad, escaneo y SBOM verificados sin modificar la evidencia.")


COMMANDS = {
    "create": _create_from_environment,
    "identity": _verify_identity_only,
    "scan": _scan_only,
    "verify": _verify_only,
}


def main(argv: list[str]) -> int:
    if len(argv) != 2 or argv[1] not in COMMANDS:
        print(
            "Uso: supply_chain.py <create|identity|scan|verify>",
            file=sys.stderr,
        )
        return 2

    try:
        COMMANDS[argv[1]]()
    except SupplyChainError as error:
        print(f"::error::{error}", file=sys.stderr)
        return 1

    return 0


if __name__ == "__main__":
    raise SystemExit(main(sys.argv))
