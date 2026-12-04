"""Identidad verificable de la imagen y SBOM de la cadena CI -> ACR -> ACA.

El workflow de CI construye un unico tar, lo escanea y lo publica. Este modulo
fija ese contrato: el mismo tar (hash SHA-256), la misma imagen (ImageID de
Docker) y el mismo commit deben viajar del build al escaneo y del escaneo al
despliegue. La CLI no acepta rutas por argumento: usa los nombres fijos que el
workflow publica, igual que el guard de Semgrep, para no reintroducir flujos de
Path Traversal en un script de cadena de suministro.
"""
from __future__ import annotations

import hashlib
import json
import os
import re
import sys
from datetime import datetime, timezone
from pathlib import Path
from typing import Any

IDENTITY_FILE = Path("image-identity.json")
TAR_FILE = Path("unihome-ci.tar")
TRIVY_REPORT = Path("reports/trivy.json")
SBOM_FILE = Path("reports/sbom.cdx.json")
SBOM_HASH_FILE = Path("reports/sbom.cdx.json.sha256")

SHA256_PATTERN = re.compile(r"^[0-9a-f]{64}$")
IMAGE_ID_PATTERN = re.compile(r"^sha256:[0-9a-f]{64}$")
DIGEST_PATTERN = re.compile(r"^sha256:[0-9a-f]{64}$")
COMMIT_PATTERN = re.compile(r"^[0-9a-f]{40}$")
RUN_ID_PATTERN = re.compile(r"^[0-9]+$")


class SupplyChainError(Exception):
    """Una invariante de identidad o evidencia no se cumple."""


def sha256_file(path: Path, chunk_size: int = 1024 * 1024) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as handle:
        while chunk := handle.read(chunk_size):
            digest.update(chunk)
    return digest.hexdigest()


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


def build_identity(
    *,
    tag: str,
    image_id: str,
    tar_sha256: str,
    commit: str,
    run_id: str,
    run_attempt: str,
    repository: str = "",
    created_at: str | None = None,
) -> dict[str, Any]:
    _require(bool(tag) and len(tag) <= 200, "El tag de la imagen es invalido.")
    _require(bool(IMAGE_ID_PATTERN.fullmatch(image_id)), "El ImageID de Docker es invalido.")
    _require(bool(SHA256_PATTERN.fullmatch(tar_sha256)), "El SHA-256 del tar es invalido.")
    _require(bool(COMMIT_PATTERN.fullmatch(commit)), "El commit debe ser un SHA-1 de 40 hex.")
    _require(bool(RUN_ID_PATTERN.fullmatch(run_id)), "El run_id es invalido.")
    _require(bool(RUN_ID_PATTERN.fullmatch(run_attempt)), "El run_attempt es invalido.")

    return {
        "schema_version": 1,
        "tag": tag,
        "image_id": image_id,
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
) -> None:
    _require(identity.get("schema_version") == 1, "Version de identidad no soportada.")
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

    # run_attempt no se compara a proposito: un job reejecutado puede reutilizar
    # el artefacto exitoso de un intento anterior del mismo run.

    actual = sha256_file(tar_path)
    _require(
        actual == identity["tar_sha256"],
        f"El tar no coincide con la identidad certificada (real={actual}).",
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
        "unihome:image-id": str(identity.get("image_id", "")),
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
        metadata.get("ImageID") == identity.get("image_id"),
        "El ImageID escaneado no coincide con la imagen construida.",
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

    identity = build_identity(
        tag=tag,
        image_id=image_id,
        tar_sha256=tar_sha256,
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


def _load_identity() -> dict[str, Any]:
    identity = _read_json(IDENTITY_FILE)
    expected_commit = os.environ.get("GITHUB_SHA", "")
    expected_repository = os.environ.get("GITHUB_REPOSITORY") or None
    expected_run_id = os.environ.get("GITHUB_RUN_ID") or None

    verify_identity(
        identity,
        tar_path=TAR_FILE,
        expected_commit=expected_commit,
        expected_repository=expected_repository,
        expected_run_id=expected_run_id,
    )
    return identity


def _verify_identity_only() -> None:
    _load_identity()
    print("Identidad del artefacto verificada.")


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
