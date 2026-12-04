#!/usr/bin/env python3
"""Gate de cobertura efectiva de Semgrep para el codigo C# de produccion.

Semgrep puede terminar con exito sin analizar C#, sin cargar reglas C# o con
errores de parsing silenciosos. Este gate compara los archivos C# elegibles
contra los archivos realmente analizados, exige reglas C# efectivas y trata
cualquier error operativo como fallo. No reemplaza a Semgrep: valida su reporte
JSON y su log.

El CLI de produccion no acepta rutas. La raiz de confianza se deriva de la
ubicacion del script versionado y las entradas son invariantes del workflow:
`reports/semgrep.json`, `reports/semgrep.log`, `src` y
`tools/semgrep/partial-parsing-allowlist.txt`. Las funciones que reciben una
raiz existen para pruebas con directorios temporales, no para la ejecucion
normal.

Uso:
    python3 tools/ci/semgrep_guard.py
"""
from __future__ import annotations

import json
import re
import sys
from pathlib import Path, PurePosixPath

PARTIAL_PARSING = "PartialParsing"
ANSI_ESCAPE = re.compile(r"\x1b\[[0-9;]*m")
RULES_RUN = re.compile(r"Rules run:\s*(\d+)")
CSHARP_TABLE = re.compile(r"^\s*csharp\s+(\d+)\s+(\d+)\s*$", re.MULTILINE)
FINDINGS_ZERO = re.compile(r"Findings:\s*0\b")
EXCLUDED_DIRS = frozenset({"bin", "obj", ".git", ".sonarqube", "TestResults"})

TRUSTED_SCAN_ROOT = "src"
REPORT_RELATIVE = "reports/semgrep.json"
LOG_RELATIVE = "reports/semgrep.log"
ALLOWLIST_RELATIVE = "tools/semgrep/partial-parsing-allowlist.txt"
ALLOWED_READS = frozenset({REPORT_RELATIVE, LOG_RELATIVE, ALLOWLIST_RELATIVE})


class GuardError(Exception):
    """Error de configuracion o de evidencia que debe bloquear el job."""


def normalize_path(value: str) -> str:
    normalized = value.replace("\\", "/")
    while normalized.startswith("./"):
        normalized = normalized[2:]
    return normalized


def _error_types(error: dict) -> set[str]:
    raw = error.get("type", [])
    if isinstance(raw, list):
        return {item for item in raw if isinstance(item, str)}
    return {str(raw)} if raw else set()


def _first_line(value: object) -> str:
    text = str(value).strip() if value is not None else ""
    return text.splitlines()[0] if text else "<sin mensaje>"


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


def _reject_unsafe_relative(relative: str) -> None:
    """Rechaza rutas absolutas, traversal, unidades Windows y UNC."""
    if not relative or "\x00" in relative:
        raise GuardError("Ruta relativa vacia o con byte nulo.")
    normalized = relative.replace("\\", "/")
    pure = PurePosixPath(normalized)
    if pure.is_absolute() or ".." in pure.parts:
        raise GuardError(f"Ruta no permitida: {relative!r}")
    if re.match(r"^[A-Za-z]:", normalized) or normalized.startswith("//"):
        raise GuardError(f"Ruta absoluta no permitida: {relative!r}")


def _confined_path(repo_root: Path, relative: str) -> Path:
    """Resuelve un destino y exige que su canonico quede bajo repo_root."""
    _reject_unsafe_relative(relative)
    try:
        resolved_root = repo_root.resolve(strict=True)
    except OSError as exc:
        raise GuardError("La raiz del repositorio no existe.") from exc
    if not resolved_root.is_dir():
        raise GuardError("La raiz del repositorio no es un directorio.")
    try:
        candidate = (resolved_root / relative).resolve(strict=True)
    except OSError as exc:
        raise GuardError(f"El destino no existe o no se puede resolver: {relative}") from exc
    try:
        candidate.relative_to(resolved_root)
    except ValueError as exc:
        raise GuardError(f"El destino sale de la raiz autorizada: {relative}") from exc
    return candidate


def _read_confined_text(
    repo_root: Path,
    relative: str,
    label: str,
    *,
    errors: str = "strict",
) -> str:
    """Lee solo un archivo regular confinado; no imprime su contenido."""
    if relative not in ALLOWED_READS:
        raise GuardError(f"Destino de lectura no autorizado: {relative}")
    path = _confined_path(repo_root, relative)
    if not path.is_file():
        raise GuardError(f"{label} no es un archivo regular: {relative}")
    try:
        # La validacion y la lectura ocurren en el runner de CI controlado.
        # Un atacante con capacidad de cambiar el arbol entre ambas deberia
        # controlar ya el runner; se documenta como riesgo residual.
        return path.read_text(encoding="utf-8", errors=errors)
    except (OSError, UnicodeError) as exc:
        raise GuardError(f"No se pudo leer {label}: {relative}") from exc


def trusted_repo_root() -> Path:
    """Deriva la raiz del script versionado, nunca de argv ni del cwd."""
    try:
        root = Path(__file__).resolve().parents[2]
    except OSError as exc:
        raise GuardError("No se pudo resolver la raiz del repositorio.") from exc
    required = (
        root / "UniHome.Backend.slnx",
        root / ".github" / "workflows" / "ci.yml",
        root / ALLOWLIST_RELATIVE,
    )
    if not root.is_dir() or not all(item.is_file() for item in required):
        raise GuardError("La estructura no corresponde al repositorio UniHome Backend.")
    return root


def eligible_csharp(repo_root: Path, scan_root: str = TRUSTED_SCAN_ROOT) -> set[str]:
    """Archivos .cs del alcance, excluyendo salidas y destinos fuera de raiz."""
    if scan_root != TRUSTED_SCAN_ROOT:
        raise GuardError(f"Alcance no autorizado: {scan_root!r}")
    _reject_unsafe_relative(scan_root)
    try:
        resolved_root = repo_root.resolve(strict=True)
        root = (resolved_root / scan_root).resolve(strict=True)
    except OSError as exc:
        raise GuardError(f"El alcance {scan_root!r} no existe o no se puede resolver.") from exc
    try:
        root.relative_to(resolved_root)
    except ValueError as exc:
        raise GuardError(f"El alcance {scan_root!r} sale de la raiz autorizada.") from exc
    if not root.is_dir():
        raise GuardError(f"El alcance {scan_root!r} no es un directorio.")
    files: set[str] = set()
    for path in root.rglob("*.cs"):
        try:
            resolved = path.resolve(strict=True)
            relative = resolved.relative_to(resolved_root)
        except (OSError, ValueError) as exc:
            raise GuardError("Se encontro un archivo C# fuera de la raiz.") from exc
        if not resolved.is_file():
            raise GuardError("El alcance contiene una entrada .cs que no es archivo.")
        if any(part in EXCLUDED_DIRS for part in relative.parts):
            continue
        files.add(normalize_path(str(relative)))
    if not files:
        raise GuardError(f"No hay archivos .cs bajo {scan_root!r}.")
    return files


def parse_partial_allowlist(text: str) -> set[str]:
    """Funcion pura para pruebas; no accede al sistema de archivos."""
    allowed: set[str] = set()
    for raw in text.splitlines():
        line = raw.split("#", 1)[0].strip()
        if line:
            allowed.add(normalize_path(line))
    return allowed


def load_partial_allowlist(repo_root: Path) -> set[str]:
    try:
        text = _read_confined_text(
            repo_root, ALLOWLIST_RELATIVE, "lista de parsing parcial"
        )
    except GuardError as exc:
        raise GuardError(f"Falta o no es legible la lista de parsing parcial: {exc}") from exc
    return parse_partial_allowlist(text)


def _validate_report_schema(report: object) -> list[str]:
    """Exige la estructura critica del JSON de Semgrep 1.188.0."""
    if not isinstance(report, dict):
        return ["El reporte de Semgrep no es un objeto JSON."]
    problems: list[str] = []
    results = report.get("results")
    if not isinstance(results, list):
        problems.append("El reporte no contiene la lista 'results'.")
    elif any(not isinstance(item, dict) for item in results):
        problems.append("'results' contiene elementos que no son objetos.")
    paths = report.get("paths")
    if not isinstance(paths, dict):
        problems.append("El reporte no contiene el objeto 'paths'.")
    else:
        scanned = paths.get("scanned")
        if not isinstance(scanned, list):
            problems.append("El reporte no contiene la lista 'paths.scanned'.")
        elif any(not isinstance(item, str) for item in scanned):
            problems.append("'paths.scanned' contiene elementos que no son texto.")
    errors = report.get("errors")
    if not isinstance(errors, list):
        problems.append("El reporte no contiene la lista 'errors'.")
    elif any(not isinstance(item, dict) for item in errors):
        problems.append("'errors' contiene elementos que no son objetos.")
    return problems


def _check_results(report: dict) -> list[str]:
    results = report["results"]
    if results:
        return [f"Semgrep reporto {len(results)} hallazgo(s); deben corregirse."]
    return []


def _scanned_csharp(report: dict) -> set[str]:
    if not isinstance(report, dict):
        return set()
    paths = report.get("paths")
    if not isinstance(paths, dict):
        return set()
    scanned = paths.get("scanned")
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
    for error in report["errors"]:
        path = normalize_path(str(error.get("path", "")))
        types = _error_types(error)
        if types == {PARTIAL_PARSING}:
            if path and path.endswith(".cs"):
                partial_actual.add(path)
            else:
                problems.append(
                    "Semgrep reporto parsing parcial sin una ruta C# valida."
                )
            continue
        detail = _first_line(error.get("message"))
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
    scan_root: str = TRUSTED_SCAN_ROOT,
) -> list[str]:
    """Devuelve problemas bloqueantes; una lista vacia significa PASS."""
    schema_problems = _validate_report_schema(report)
    if schema_problems:
        return schema_problems
    # El esquema ya valido que report es dict y que sus campos existen.
    scanned_cs = _scanned_csharp(report)
    results = report["results"]
    problems = []
    problems.extend(_check_results(report))
    problems.extend(_check_coverage(report, scanned_cs, eligible, scan_root))
    problems.extend(_check_errors(report, partial_allowlist))
    problems.extend(
        _check_log(log_text, len(scanned_cs), bool(results))
    )
    return problems


def evaluate_repository(
    repo_root: Path,
    scan_root: str = TRUSTED_SCAN_ROOT,
) -> tuple[list[str], int, int, int]:
    """Evalua las rutas fijas del workflow bajo una raiz ya confiable."""
    report = json.loads(
        _read_confined_text(repo_root, REPORT_RELATIVE, "reporte Semgrep")
    )
    log_text = _read_confined_text(
        repo_root, LOG_RELATIVE, "log Semgrep", errors="replace"
    )
    eligible = eligible_csharp(repo_root, scan_root)
    partial_allowlist = load_partial_allowlist(repo_root)
    problems = evaluate(report, log_text, eligible, partial_allowlist, scan_root)
    return problems, len(eligible), len(_scanned_csharp(report)), len(partial_allowlist)


def main(argv: list[str] | None = None) -> int:
    raw_args = list(sys.argv[1:] if argv is None else argv)
    if raw_args:
        print(
            "::error::Semgrep guard no acepta argumentos; las rutas son fijas "
            "del workflow y la raiz se deriva del script.",
            file=sys.stderr,
        )
        return 1

    try:
        repo_root = trusted_repo_root()
        problems, eligible_count, scanned_count, partial_count = evaluate_repository(
            repo_root
        )
    except (OSError, json.JSONDecodeError, GuardError) as exc:
        print(f"::error::Semgrep guard: {exc}", file=sys.stderr)
        return 1

    print(
        f"Semgrep guard: {eligible_count} C# elegibles, "
        f"{scanned_count} C# analizados, "
        f"{partial_count} con parsing parcial justificado."
    )
    if problems:
        for problem in problems:
            print(f"::error::{problem}", file=sys.stderr)
        return 1
    print("Semgrep guard: PASS (cobertura C#, reglas C# y errores verificados).")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
