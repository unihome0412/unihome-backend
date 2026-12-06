#!/usr/bin/env python3
"""Deteccion de drift entre la imagen productiva y el ultimo deploy certificado.

No consulta Azure ni GitHub por si mismo y no modifica nada: recibe la evidencia
del artefacto `azure-cd-evidence` y el estado real leido por un workflow de solo
lectura. Falla cerrado si el digest real no coincide con el certificado o si la
revision activa usa un tag mutable en lugar de un digest.
"""
from __future__ import annotations

import argparse
import re
import sys
from pathlib import Path
from typing import Any

DIGEST_PATTERN = re.compile(r"^sha256:[0-9a-f]{64}$")
EVIDENCE_DIRECTORY = "certified"
EVIDENCE_FILENAME = "azure-deploy-summary.txt"
EVIDENCE_KEYS = (
    "image",
    "image_digest",
    "image_reference",
    "previous_revision",
    "new_revision",
    "health_fqdn",
    "result",
)
MATCH = "MATCH"
DRIFT = "DRIFT"
UNCERTIFIED_TAG = "UNCERTIFIED_TAG"


class DriftError(Exception):
    """Evidencia incompleta o invalida."""


def _require(condition: bool, message: str) -> None:
    if not condition:
        raise DriftError(message)


def parse_evidence(text: str) -> dict[str, str]:
    """Lee el formato clave=valor de azure-deploy-summary.txt."""
    values: dict[str, str] = {}
    for raw in text.splitlines():
        line = raw.strip()
        if not line or line.startswith("#") or "=" not in line:
            continue
        key, value = line.split("=", 1)
        key = key.strip()
        if key in EVIDENCE_KEYS:
            values[key] = value.strip()
    missing = [key for key in ("image_digest", "new_revision", "result") if not values.get(key)]
    _require(not missing, "Evidencia certificada incompleta: " + ", ".join(missing))
    _require(bool(DIGEST_PATTERN.fullmatch(values["image_digest"])), "Digest certificado invalido.")
    _require(values["result"] == "success", "El deploy certificado no termino en success.")
    return values


def image_is_digest(reference: str) -> bool:
    return bool(re.search(r"@sha256:[0-9a-f]{64}$", reference.strip()))


def classify(
    *,
    expected: dict[str, str],
    actual_image: str,
    actual_digest: str,
) -> dict[str, Any]:
    """Compara digest y forma de referencia; no restaura nada."""
    actual_image = actual_image.strip()
    actual_digest = actual_digest.strip().lower()
    expected_digest = expected["image_digest"].strip().lower()
    _require(bool(actual_image), "Imagen real vacia.")
    _require(bool(DIGEST_PATTERN.fullmatch(actual_digest)), "Digest real invalido.")
    _require(bool(DIGEST_PATTERN.fullmatch(expected_digest)), "Digest certificado invalido.")

    same_digest = actual_digest == expected_digest
    by_digest = image_is_digest(actual_image)
    if same_digest and by_digest:
        status = MATCH
    elif same_digest and not by_digest:
        status = UNCERTIFIED_TAG
    else:
        status = DRIFT

    return {
        "status": status,
        "expected_digest": expected_digest,
        "actual_digest": actual_digest,
        "expected_revision": expected.get("new_revision", ""),
        "actual_image": actual_image,
        "actual_reference_is_digest": by_digest,
        "same_digest": same_digest,
    }


def evidence_path(base_dir: Path | None = None) -> Path:
    """Resuelve la evidencia en la ruta fija y confinada del workflow."""
    base = (base_dir or Path.cwd()).resolve()
    root = (base / EVIDENCE_DIRECTORY).resolve()
    candidate = (root / EVIDENCE_FILENAME).resolve()
    try:
        candidate.relative_to(root)
    except ValueError as error:
        raise DriftError("La evidencia certificada sale del directorio permitido.") from error
    return candidate


def read_evidence(base_dir: Path | None = None) -> str:
    path = evidence_path(base_dir)
    return path.read_text(encoding="utf-8")


def main(argv: list[str] | None = None, *, evidence_base: Path | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--actual-image", required=True)
    parser.add_argument("--actual-digest", required=True)
    parser.add_argument("--actual-revision", default="")
    args = parser.parse_args(argv)

    try:
        text = read_evidence(evidence_base)
        expected = parse_evidence(text)
        result = classify(
            expected=expected,
            actual_image=args.actual_image,
            actual_digest=args.actual_digest,
        )
    except (OSError, UnicodeError, DriftError) as error:
        print(f"::error::Drift productivo: {error}", file=sys.stderr)
        return 2

    result["actual_revision"] = args.actual_revision
    print(
        f"Estado de drift: {result['status']} | "
        f"esperado={result['expected_digest']} | "
        f"real={result['actual_digest']} | "
        f"revision={result['actual_revision'] or 'NV'} | "
        f"referencia_digest={result['actual_reference_is_digest']}"
    )
    if result["status"] == MATCH:
        return 0
    if result["status"] == UNCERTIFIED_TAG:
        print(
            "::error::La revision activa usa un tag mutable, aunque su digest coincide. "
            "Se requiere una referencia @sha256.",
            file=sys.stderr,
        )
        return 1
    print(
        "::error::El digest activo no coincide con el ultimo deploy certificado. "
        "No se restaura automaticamente; se requiere revision humana.",
        file=sys.stderr,
    )
    return 1


if __name__ == "__main__":
    raise SystemExit(main())
