#!/usr/bin/env python3
"""Gate de cobertura efectiva de Semgrep para el codigo C# de produccion.

Semgrep puede terminar con exito sin analizar C#, sin cargar reglas C# o con
errores de parsing silenciosos. Este gate compara los archivos C# elegibles
contra los archivos realmente analizados, exige reglas C# efectivas y trata
cualquier error operativo como fallo. No reemplaza a Semgrep: valida su reporte
JSON y su log.

Uso:
    python3 tools/ci/semgrep_guard.py \
        --report reports/semgrep.json \
        --log reports/semgrep.log \
        --scan-root src \
        --partial-allowlist tools/semgrep/partial-parsing-allowlist.txt
"""
from __future__ import annotations

import argparse
import json
import re
import sys
from pathlib import Path

PARTIAL_PARSING = "PartialParsing"
ANSI_ESCAPE = re.compile(r"\x1b\[[0-9;]*m")
RULES_RUN = re.compile(r"Rules run:\s*(\d+)")
CSHARP_TABLE = re.compile(r"^\s*csharp\s+(\d+)\s+(\d+)\s*$", re.MULTILINE)
FINDINGS_ZERO = re.compile(r"Findings:\s*0\b")
EXCLUDED_DIRS = frozenset({"bin", "obj", ".git", ".sonarqube", "TestResults"})


class GuardError(Exception):
    """Error de configuracion o de evidencia que debe bloquear el job."""


def normalize_path(value: str) -> str:
    return value.replace("\\", "/").lstrip("./")


def _error_types(error: dict) -> set[str]:
    raw = error.get("type", [])
    if isinstance(raw, list):
        return {item for item in raw if isinstance(item, str)}
    return {str(raw)} if raw else set()


def _skipped_paths(report: dict) -> set[str]:
    paths = report.get("paths")
    if not isinstance(paths, dict):
        return set()
    skipped = paths.get("skipped", [])
    result: set[str] = set()
    if not isinstance(skipped, list):
        return result
    for item in skipped:
        if isinstance(item, str):
            result.add(normalize_path(item))
        elif isinstance(item, dict) and isinstance(item.get("path"), str):
            result.add(normalize_path(item["path"]))
    return result


def eligible_csharp(repo_root: Path, scan_root: str) -> set[str]:
    """Archivos .cs del alcance, excluyendo salidas de compilacion y metadatos."""
    resolved_root = repo_root.resolve()
    root = (resolved_root / scan_root).resolve()
    if not root.is_dir():
        raise GuardError(f"No existe el alcance {scan_root!r} en {repo_root}.")
    files: set[str] = set()
    for path in root.rglob("*.cs"):
        relative = path.relative_to(resolved_root)
        if any(part in EXCLUDED_DIRS for part in relative.parts):
            continue
        files.add(normalize_path(str(relative)))
    if not files:
        raise GuardError(f"No hay archivos .cs bajo {scan_root!r}.")
    return files


def load_partial_allowlist(path: Path) -> set[str]:
    if not path.is_file():
        raise GuardError(f"Falta la lista de parsing parcial: {path}")
    allowed: set[str] = set()
    for raw in path.read_text(encoding="utf-8").splitlines():
        line = raw.split("#", 1)[0].strip()
        if line:
            allowed.add(normalize_path(line))
    return allowed


def _check_results(report: dict) -> list[str]:
    results = report.get("results")
    if not isinstance(results, list):
        return ["El reporte no contiene la lista 'results'."]
    if results:
        return [f"Semgrep reporto {len(results)} hallazgo(s); deben corregirse."]
    return []


def _scanned_csharp(report: dict) -> set[str]:
    paths = report.get("paths")
    if not isinstance(paths, dict):
        return set()
    scanned = paths.get("scanned", [])
    if not isinstance(scanned, list):
        return set()
    return {
        normalize_path(item)
        for item in scanned
        if isinstance(item, str) and item.endswith(".cs")
    }


def _check_coverage(
    report: dict, scanned_cs: set[str], eligible: set[str], scan_root: str
) -> list[str]:
    problems: list[str] = []
    if not isinstance(report.get("paths"), dict):
        problems.append("El reporte no contiene el objeto 'paths'.")
    missing = sorted(eligible - scanned_cs)
    if missing:
        problems.append(
            "Semgrep no analizo archivos C# elegibles: " + ", ".join(missing)
        )
    if not scanned_cs:
        problems.append("Semgrep no analizo ningun archivo C#.")
    prefix = normalize_path(scan_root).rstrip("/") + "/"
    unexpected = sorted(
        path for path in scanned_cs - eligible if not path.startswith(prefix)
    )
    if unexpected:
        problems.append(
            "Semgrep analizo C# fuera del alcance declarado: " + ", ".join(unexpected)
        )
    skipped_cs = sorted(path for path in _skipped_paths(report) if path.endswith(".cs"))
    if skipped_cs:
        problems.append("Semgrep omitio archivos C#: " + ", ".join(skipped_cs))
    return problems


def _check_errors(report: dict, partial_allowlist: set[str]) -> list[str]:
    problems: list[str] = []
    partial_actual: set[str] = set()
    for error in report.get("errors", []):
        if not isinstance(error, dict):
            problems.append("El reporte contiene un error de Semgrep no estructurado.")
            continue
        path = normalize_path(str(error.get("path", "")))
        types = _error_types(error)
        if types == {PARTIAL_PARSING}:
            if path.endswith(".cs"):
                partial_actual.add(path)
            continue
        detail = str(error.get("message", "")).splitlines()[0]
        problems.append(
            f"Error operativo de Semgrep en {path or '<sin ruta>'} "
            f"({', '.join(sorted(types)) or 'sin tipo'}): {detail}"
        )
    if partial_actual != partial_allowlist:
        new_partial = sorted(partial_actual - partial_allowlist)
        stale_partial = sorted(partial_allowlist - partial_actual)
        if new_partial:
            problems.append(
                "Archivos con parsing parcial nuevo no justificado: "
                + ", ".join(new_partial)
            )
        if stale_partial:
            problems.append(
                "Lista de parsing parcial desactualizada; ya no aplica a: "
                + ", ".join(stale_partial)
            )
    return problems


def _check_log(log_text: str, scanned_count: int, has_results: bool) -> list[str]:
    problems: list[str] = []
    clean_log = ANSI_ESCAPE.sub("", log_text or "")
    if "Scan completed successfully" not in clean_log:
        problems.append("El log de Semgrep no confirma una ejecucion completa.")
    rules_match = RULES_RUN.search(clean_log)
    total_rules = int(rules_match.group(1)) if rules_match else 0
    if not rules_match:
        problems.append("El log no reporta 'Rules run'.")
    elif total_rules < 1:
        problems.append("Semgrep ejecuto cero reglas.")
    csharp_match = CSHARP_TABLE.search(clean_log)
    if not csharp_match:
        problems.append("El log no reporta la tabla de reglas/archivos C#.")
    else:
        csharp_rules = int(csharp_match.group(1))
        csharp_files = int(csharp_match.group(2))
        if csharp_rules < 1:
            problems.append("Semgrep ejecuto cero reglas C#.")
        if csharp_files != scanned_count:
            problems.append(
                "El log C# no coincide con el reporte JSON: "
                f"{csharp_files} archivos en log vs {scanned_count} en JSON."
            )
        if total_rules and csharp_rules > total_rules:
            problems.append("Las reglas C# exceden el total de reglas ejecutadas.")
    if not FINDINGS_ZERO.search(clean_log) and not has_results:
        problems.append("El log no confirma 'Findings: 0' pese a un reporte vacio.")
    return problems


def evaluate(
    report: object,
    log_text: str,
    eligible: set[str],
    partial_allowlist: set[str],
    scan_root: str = "src",
) -> list[str]:
    """Devuelve problemas bloqueantes; una lista vacia significa PASS."""
    if not isinstance(report, dict):
        return ["El reporte de Semgrep no es un objeto JSON."]
    scanned_cs = _scanned_csharp(report)
    results = report.get("results")
    problems = []
    problems.extend(_check_results(report))
    problems.extend(_check_coverage(report, scanned_cs, eligible, scan_root))
    problems.extend(_check_errors(report, partial_allowlist))
    problems.extend(
        _check_log(
            log_text,
            len(scanned_cs),
            isinstance(results, list) and bool(results),
        )
    )
    return problems


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--report", required=True, type=Path)
    parser.add_argument("--log", required=True, type=Path)
    parser.add_argument("--scan-root", default="src")
    parser.add_argument("--repo-root", default=".", type=Path)
    parser.add_argument("--partial-allowlist", required=True, type=Path)
    args = parser.parse_args()

    try:
        report = json.loads(args.report.read_text(encoding="utf-8"))
        log_text = args.log.read_text(encoding="utf-8", errors="replace")
        eligible = eligible_csharp(args.repo_root, args.scan_root)
        partial_allowlist = load_partial_allowlist(args.partial_allowlist)
        problems = evaluate(
            report,
            log_text,
            eligible,
            partial_allowlist,
            scan_root=args.scan_root,
        )
    except (OSError, json.JSONDecodeError, GuardError) as exc:
        print(f"::error::Semgrep guard: {exc}", file=sys.stderr)
        return 1

    scanned_cs = _scanned_csharp(report)
    print(
        f"Semgrep guard: {len(eligible)} C# elegibles, "
        f"{len(scanned_cs)} C# analizados, "
        f"{len(partial_allowlist)} con parsing parcial justificado."
    )
    if problems:
        for problem in problems:
            print(f"::error::{problem}", file=sys.stderr)
        return 1
    print("Semgrep guard: PASS (cobertura C#, reglas C# y errores verificados).")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
