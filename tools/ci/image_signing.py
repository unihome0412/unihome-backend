#!/usr/bin/env python3
"""Firma keyless, procedencia y SBOM verificables para la imagen OCI.

Este modulo no firma por si mismo: construye la procedencia SLSA que Cosign
firma con OIDC y valida, antes de desplegar, que la firma y las atestaciones
correspondan exactamente al repositorio, digest, commit y SBOM certificados.

La validacion es deliberadamente estricta:

- exige al menos una firma para el digest exacto;
- exige la identidad OIDC exacta del workflow y el emisor de GitHub Actions;
- exige una atestacion de procedencia cuyo sujeto sea el mismo digest;
- exige que el SBOM atestiguado sea identico al SBOM local certificado;
- falla cerrado ante JSON ausente, malformado o inconsistente.

Uso:
    python3 tools/ci/image_signing.py provenance ...
    python3 tools/ci/image_signing.py verify ...
"""
from __future__ import annotations

import argparse
import base64
import binascii
import hashlib
import json
import re
import sys
from pathlib import Path
from typing import Any

DIGEST_PATTERN = re.compile(r"^sha256:[0-9a-f]{64}$")
COMMIT_PATTERN = re.compile(r"^[0-9a-f]{40}$")
SHA256_PATTERN = re.compile(r"^[0-9a-f]{64}$")
RUN_ID_PATTERN = re.compile(r"^[0-9]+$")
REPOSITORY_PATTERN = re.compile(
    r"^[a-z0-9]+(?:[._-][a-z0-9]+)*(?::[0-9]+)?"
    r"(?:/[a-z0-9]+(?:[._-][a-z0-9]+)*)+$"
)
WORKFLOW_REF_PATTERN = re.compile(
    r"^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+/\.github/workflows/[A-Za-z0-9_.-]+@refs/heads/main$"
)
PROVENANCE_PREDICATE = "https://slsa.dev/provenance/v0.2"
CYCLONEDX_PREDICATE = "https://cyclonedx.org/bom"
GITHUB_ISSUER = "https://token.actions.githubusercontent.com"
MAX_FILE_BYTES = 16 * 1024 * 1024
MAX_ENTRIES = 64

# Rutas fijas del contrato con el workflow. El CLI no acepta rutas: evita
# path traversal y mantiene la evidencia en ubicaciones reproducibles.
SBOM_PATH = Path("reports/sbom.cdx.json")
PROVENANCE_PATH = Path("provenance.json")
SIGNATURE_PATH = Path("cosign-verify.json")
PROVENANCE_ATTESTATION_PATH = Path("cosign-provenance.json")
SBOM_ATTESTATION_PATH = Path("cosign-sbom.json")


class SigningError(Exception):
    """Evidencia de firma ausente o inconsistente; debe bloquear el deploy."""


def _require(condition: bool, message: str) -> None:
    if not condition:
        raise SigningError(message)


def normalize_digest(value: object) -> str:
    text = str(value or "").strip().lower()
    _require(bool(DIGEST_PATTERN.fullmatch(text)), "Digest SHA-256 invalido.")
    return text


def normalize_commit(value: object) -> str:
    text = str(value or "").strip().lower()
    _require(bool(COMMIT_PATTERN.fullmatch(text)), "Commit SHA-1 invalido.")
    return text


def normalize_run_id(value: object, label: str) -> str:
    text = str(value or "").strip()
    _require(bool(RUN_ID_PATTERN.fullmatch(text)), f"{label} invalido.")
    return text


def normalize_repository(value: object) -> str:
    text = str(value or "").strip().lower()
    _require(bool(REPOSITORY_PATTERN.fullmatch(text)), "Repositorio de imagen invalido.")
    return text


def normalize_workflow_ref(value: object) -> str:
    text = str(value or "").strip()
    _require(bool(WORKFLOW_REF_PATTERN.fullmatch(text)), "Workflow ref invalido.")
    return text


def image_reference(repository: str, digest: str) -> str:
    return f"{normalize_repository(repository)}@{normalize_digest(digest)}"


def workflow_identity(workflow_ref: str) -> str:
    return f"https://github.com/{normalize_workflow_ref(workflow_ref)}"


def sha256_file(path: Path) -> str:
    digest = hashlib.sha256()
    total = 0
    try:
        with path.open("rb") as handle:
            for chunk in iter(lambda: handle.read(1024 * 1024), b""):
                total += len(chunk)
                _require(total <= MAX_FILE_BYTES, f"Archivo excede el limite: {path.name}")
                digest.update(chunk)
    except OSError as error:
        raise SigningError(f"No se pudo leer {path.name}.") from error
    return digest.hexdigest()


def build_provenance(
    *,
    repository: str,
    digest: str,
    commit: str,
    run_id: str,
    run_attempt: str,
    workflow_ref: str,
    sbom_sha256: str,
    started_on: str,
) -> dict[str, Any]:
    """Construye el predicado SLSA v0.2 que Cosign envuelve y firma."""
    repository = normalize_repository(repository)
    digest = normalize_digest(digest)
    commit = normalize_commit(commit)
    run_id = normalize_run_id(run_id, "run_id")
    run_attempt = normalize_run_id(run_attempt, "run_attempt")
    identity = workflow_identity(workflow_ref)
    sbom_sha256 = str(sbom_sha256).strip().lower()
    _require(bool(SHA256_PATTERN.fullmatch(sbom_sha256)), "SHA-256 del SBOM invalido.")
    _require(bool(started_on.strip()), "Fecha de inicio de build vacia.")

    parameters = {
        "repository": f"https://github.com/{workflow_ref.split('/.github/', 1)[0]}",
        "workflow": identity,
        "commit": commit,
        "runId": run_id,
        "runAttempt": run_attempt,
        "image": f"{repository}@{digest}",
        "sbomSha256": sbom_sha256,
    }
    return {
        "builder": {"id": identity},
        "buildType": identity,
        "invocation": {
            "configSource": {
                "uri": f"git+https://github.com/{workflow_ref.split('/.github/', 1)[0]}@{commit}",
                "digest": {"sha1": commit},
                "entryPoint": ".github/workflows/ci.yml",
            },
            "parameters": parameters,
            "environment": {"githubActions": True},
        },
        "buildConfig": {
            "image": f"{repository}@{digest}",
            "sbomSha256": sbom_sha256,
        },
        "metadata": {
            "buildInvocationId": f"{run_id}-{run_attempt}",
            "buildStartedOn": started_on.strip(),
            "completeness": {
                "parameters": True,
                "environment": False,
                "materials": False,
            },
            "reproducible": False,
        },
        "materials": [
            {
                "uri": f"git+https://github.com/{workflow_ref.split('/.github/', 1)[0]}@{commit}",
                "digest": {"sha1": commit},
            },
            {
                "uri": f"{repository}@{digest}",
                "digest": {"sha256": digest.split(":", 1)[1]},
            },
        ],
    }


def _load_json(path: Path, label: str) -> Any:
    try:
        text = path.read_text(encoding="utf-8")
    except (OSError, UnicodeError) as error:
        raise SigningError(f"No se pudo leer {label}.") from error
    try:
        return json.loads(text)
    except json.JSONDecodeError as error:
        raise SigningError(f"{label} no contiene JSON valido.") from error


def _load_json_lines(path: Path, label: str) -> list[Any]:
    """Acepta el arreglo JSON o el formato de una entrada por linea."""
    try:
        text = path.read_text(encoding="utf-8")
    except (OSError, UnicodeError) as error:
        raise SigningError(f"No se pudo leer {label}.") from error
    try:
        value = json.loads(text)
    except json.JSONDecodeError:
        value = None
    if value is not None:
        return value if isinstance(value, list) else [value]
    entries: list[Any] = []
    for line in text.splitlines():
        line = line.strip()
        if not line:
            continue
        try:
            entries.append(json.loads(line))
        except json.JSONDecodeError as error:
            raise SigningError(f"{label} no contiene JSON valido.") from error
    return entries


def _entry_list(value: Any, label: str) -> list[dict[str, Any]]:
    entries = value if isinstance(value, list) else [value]
    _require(bool(entries), f"{label} ausente.")
    _require(len(entries) <= MAX_ENTRIES, f"{label} excede el limite de entradas.")
    _require(all(isinstance(item, dict) for item in entries), f"{label} malformado.")
    return entries


def _same_repository(observed: object, expected: str) -> bool:
    text = str(observed or "").strip().lower()
    if not text:
        return False
    text = text.split("@", 1)[0]
    # Docker reference puede incluir un tag; el repositorio es la parte previa.
    if ":" in text.rsplit("/", 1)[-1]:
        text = text.rsplit(":", 1)[0]
    return text == expected


def verify_signatures(
    entries: Any,
    *,
    repository: str,
    digest: str,
    identity: str,
    issuer: str = GITHUB_ISSUER,
) -> int:
    repository = normalize_repository(repository)
    digest = normalize_digest(digest)
    identity = str(identity or "").strip()
    issuer = str(issuer or "").strip()
    _require(identity.startswith("https://github.com/"), "Identidad OIDC invalida.")
    _require(issuer == GITHUB_ISSUER, "Emisor OIDC inesperado.")
    parsed = _entry_list(entries, "Firma Cosign")
    valid = 0
    for entry in parsed:
        critical = entry.get("critical")
        optional = entry.get("optional")
        if not isinstance(critical, dict) or not isinstance(optional, dict):
            continue
        observed_repo = (critical.get("identity") or {}).get("docker-reference")
        observed_digest = (critical.get("image") or {}).get("docker-manifest-digest")
        observed_issuer = optional.get("Issuer") or optional.get("issuer")
        observed_subject = optional.get("Subject") or optional.get("subject")
        if (
            _same_repository(observed_repo, repository)
            and str(observed_digest or "").strip().lower() == digest
            and str(observed_issuer or "").strip() == issuer
            and str(observed_subject or "").strip() == identity
        ):
            valid += 1
    _require(valid > 0, "No hay una firma valida para el digest, identidad y emisor esperados.")
    return valid


def _decode_payload(entry: dict[str, Any], label: str) -> dict[str, Any]:
    payload = entry.get("payload")
    _require(isinstance(payload, str) and bool(payload.strip()), f"{label} sin payload.")
    padded = payload + ("=" * (-len(payload) % 4))
    try:
        raw = base64.b64decode(padded, validate=True)
    except (binascii.Error, ValueError) as error:
        raise SigningError(f"{label} con payload base64 invalido.") from error
    try:
        statement = json.loads(raw.decode("utf-8"))
    except (UnicodeError, json.JSONDecodeError) as error:
        raise SigningError(f"{label} con statement in-toto invalido.") from error
    _require(isinstance(statement, dict), f"{label} con statement in-toto no objeto.")
    return statement


def _subjects_match(statement: dict[str, Any], repository: str, digest: str) -> bool:
    subjects = statement.get("subject")
    if not isinstance(subjects, list):
        return False
    expected = digest.split(":", 1)[1]
    for subject in subjects:
        if not isinstance(subject, dict):
            continue
        if not _same_repository(subject.get("name"), repository):
            continue
        subject_digest = subject.get("digest")
        if isinstance(subject_digest, dict) and str(subject_digest.get("sha256", "")).lower() == expected:
            return True
    return False


def verify_provenance(
    entries: Any,
    *,
    repository: str,
    digest: str,
    commit: str,
    run_id: str,
    workflow_ref: str,
    sbom_sha256: str,
) -> int:
    repository = normalize_repository(repository)
    digest = normalize_digest(digest)
    commit = normalize_commit(commit)
    run_id = normalize_run_id(run_id, "run_id")
    identity = workflow_identity(workflow_ref)
    sbom_sha256 = str(sbom_sha256).strip().lower()
    parsed = _entry_list(entries, "Atestacion de procedencia")
    valid = 0
    for entry in parsed:
        statement = _decode_payload(entry, "Atestacion de procedencia")
        if statement.get("predicateType") not in {
            PROVENANCE_PREDICATE,
            "https://slsa.dev/provenance/v1",
        }:
            continue
        if not _subjects_match(statement, repository, digest):
            continue
        predicate = statement.get("predicate")
        if not isinstance(predicate, dict):
            continue
        builder = (predicate.get("builder") or {}).get("id")
        invocation = predicate.get("invocation") or {}
        parameters = invocation.get("parameters") if isinstance(invocation, dict) else None
        if not isinstance(parameters, dict):
            # SLSA v1 usa buildDefinition.externalParameters.
            build_definition = predicate.get("buildDefinition") or {}
            parameters = build_definition.get("externalParameters")
            builder = builder or (predicate.get("runDetails") or {}).get("builder", {}).get("id")
        if not isinstance(parameters, dict):
            continue
        if (
            str(builder or "").strip() == identity
            and str(parameters.get("commit", "")).lower() == commit
            and str(parameters.get("runId", "")).strip() == run_id
            and str(parameters.get("sbomSha256", "")).lower() == sbom_sha256
            and str(parameters.get("image", "")).strip().lower() == f"{repository}@{digest}"
        ):
            valid += 1
    _require(valid > 0, "La atestacion de procedencia no coincide con commit, run, imagen y SBOM.")
    return valid


def _canonical_json(value: Any) -> str:
    return json.dumps(value, ensure_ascii=False, sort_keys=True, separators=(",", ":"))


def _extract_sbom_predicate(predicate: Any) -> Any:
    if isinstance(predicate, dict) and isinstance(predicate.get("Data"), str):
        try:
            return json.loads(predicate["Data"])
        except json.JSONDecodeError:
            return predicate
    return predicate


def verify_sbom(
    entries: Any,
    *,
    repository: str,
    digest: str,
    sbom: dict[str, Any],
) -> int:
    repository = normalize_repository(repository)
    digest = normalize_digest(digest)
    _require(isinstance(sbom, dict), "SBOM local invalido.")
    parsed = _entry_list(entries, "Atestacion de SBOM")
    expected = _canonical_json(sbom)
    valid = 0
    for entry in parsed:
        statement = _decode_payload(entry, "Atestacion de SBOM")
        if statement.get("predicateType") not in {
            CYCLONEDX_PREDICATE,
            "https://cyclonedx.org/bom/v1.5",
            "https://cyclonedx.org/bom/v1.6",
        }:
            continue
        if not _subjects_match(statement, repository, digest):
            continue
        predicate = _extract_sbom_predicate(statement.get("predicate"))
        if _canonical_json(predicate) == expected:
            valid += 1
    _require(valid > 0, "El SBOM atestiguado no coincide exactamente con el SBOM certificado.")
    return valid


def verify_all(
    *,
    signature_entries: Any,
    provenance_entries: Any,
    sbom_entries: Any,
    repository: str,
    digest: str,
    commit: str,
    run_id: str,
    workflow_ref: str,
    sbom_path: Path,
) -> dict[str, int]:
    sbom = _load_json(sbom_path, "SBOM local")
    _require(isinstance(sbom, dict), "El SBOM local no es un objeto JSON.")
    sbom_sha256 = sha256_file(sbom_path)
    identity = workflow_identity(workflow_ref)
    return {
        "firmas": verify_signatures(
            signature_entries,
            repository=repository,
            digest=digest,
            identity=identity,
        ),
        "procedencia": verify_provenance(
            provenance_entries,
            repository=repository,
            digest=digest,
            commit=commit,
            run_id=run_id,
            workflow_ref=workflow_ref,
            sbom_sha256=sbom_sha256,
        ),
        "sbom": verify_sbom(
            sbom_entries,
            repository=repository,
            digest=digest,
            sbom=sbom,
        ),
    }


def command_provenance(args: argparse.Namespace) -> int:
    sbom_sha256 = sha256_file(SBOM_PATH)
    predicate = build_provenance(
        repository=args.repository,
        digest=args.digest,
        commit=args.commit,
        run_id=args.run_id,
        run_attempt=args.run_attempt,
        workflow_ref=args.workflow_ref,
        sbom_sha256=sbom_sha256,
        started_on=args.started_on,
    )
    PROVENANCE_PATH.write_text(
        json.dumps(predicate, ensure_ascii=False, indent=2, sort_keys=True) + "\n",
        encoding="utf-8",
    )
    print(
        f"Procedencia preparada para {image_reference(args.repository, args.digest)}; "
        f"SBOM sha256={sbom_sha256}."
    )
    return 0


def command_verify(args: argparse.Namespace) -> int:
    signature_entries = _load_json_lines(SIGNATURE_PATH, "Firma Cosign")
    provenance_entries = _load_json_lines(
        PROVENANCE_ATTESTATION_PATH, "Atestacion de procedencia")
    sbom_entries = _load_json_lines(SBOM_ATTESTATION_PATH, "Atestacion de SBOM")
    counts = verify_all(
        signature_entries=signature_entries,
        provenance_entries=provenance_entries,
        sbom_entries=sbom_entries,
        repository=args.repository,
        digest=args.digest,
        commit=args.commit,
        run_id=args.run_id,
        workflow_ref=args.workflow_ref,
        sbom_path=SBOM_PATH,
    )
    print(
        "Firma OCI verificada: "
        f"{image_reference(args.repository, args.digest)}; "
        f"firmas={counts['firmas']}, procedencia={counts['procedencia']}, "
        f"sbom={counts['sbom']}."
    )
    return 0


def parse_args(argv: list[str] | None = None) -> argparse.Namespace:
    parser = argparse.ArgumentParser(description=__doc__)
    subparsers = parser.add_subparsers(dest="command", required=True)

    provenance = subparsers.add_parser("provenance")
    provenance.add_argument("--repository", required=True)
    provenance.add_argument("--digest", required=True)
    provenance.add_argument("--commit", required=True)
    provenance.add_argument("--run-id", required=True)
    provenance.add_argument("--run-attempt", required=True)
    provenance.add_argument("--workflow-ref", required=True)
    provenance.add_argument("--started-on", required=True)
    provenance.set_defaults(func=command_provenance)

    verify = subparsers.add_parser("verify")
    verify.add_argument("--repository", required=True)
    verify.add_argument("--digest", required=True)
    verify.add_argument("--commit", required=True)
    verify.add_argument("--run-id", required=True)
    verify.add_argument("--workflow-ref", required=True)
    verify.set_defaults(func=command_verify)
    return parser.parse_args(argv)


def main(argv: list[str] | None = None) -> int:
    try:
        args = parse_args(argv)
        return int(args.func(args))
    except SigningError as error:
        print(f"::error::Firma OCI: {error}", file=sys.stderr)
        return 1
    except OSError as error:
        print(f"::error::Firma OCI: error de archivo: {error}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
