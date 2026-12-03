#!/usr/bin/env python3
"""Analiza resultados reales de RESTler, genera cobertura y artefactos seguros."""
from __future__ import annotations

import json
import re
from pathlib import Path
from typing import Any, Iterable

ROOT_DIR = Path(__file__).resolve().parents[3]
WORK_DIR = ROOT_DIR / ".restler-work"
STATE_DIR = ROOT_DIR / ".restler-state"
CI_STATE_DIR = ROOT_DIR / ".ci-state"
ARTIFACTS_DIR = ROOT_DIR / "artifacts/restler"
RESTLER_TAG = "v9.3.1"
RESTLER_COMMIT = "eaacd92733771d35e90acfb2040fe37d4e5d09b1"
RISK_ORDER = ("Critical", "High", "Medium", "Low", "Informational")
AUTH_OPERATIONS = {
    ("POST", "/api/v1/auth/logout"),
    ("DELETE", "/api/v1/cuentas/mi-cuenta"),
}
# Operaciones cuya dependencia externa (Gemini) no se configura en CI. El
# contrato declara 503; se conservan visibles y solo se aceptan como WARN.
OPTIONAL_EXTERNAL_AI_OPERATIONS = {
    ("POST", "/api/v1/asistente/redaccion-espacio"),
    ("POST", "/api/v1/exploracion/busqueda-ia"),
}
BUG_REQUEST_PATTERN = re.compile(
    r"(?m)^(?:->\s*)?(GET|POST|PUT|PATCH|DELETE|HEAD|OPTIONS)\s+(\S+)")
HTTP_STATUS_PATTERN = re.compile(r"HTTP/\d\.\d\s+(\d{3})")
JWT_PATTERN = re.compile(r"eyJ[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]{10,}")
HEADER_PATTERN = re.compile(r"(?i)(authorization\s*:\s*bearer\s+)[^\r\n]+")
JSON_SECRET_PATTERN = re.compile(
    r'(?i)(\\?"(?:accessToken|refreshToken|password|contrasena|codigo|token|nuevaContrasena)\\?"\s*:\s*\\?")[^"\\]+')
BEARER_PATTERN = re.compile(r"(?i)(bearer\s+)[A-Za-z0-9._~+/\-]+=*")
SECRET_KEYS = {
    "password", "contrasena", "refreshToken", "accessToken", "codigo",
    "token", "nuevaContrasena",
}


def read_json(path: Path) -> Any:
    try:
        return json.loads(path.read_text(encoding="utf-8"))
    except (OSError, json.JSONDecodeError):
        return None


def find_files(root: Path, name: str) -> list[Path]:
    if not root.exists():
        return []
    return sorted(root.rglob(name))


def first_file(root: Path, name: str) -> Path | None:
    files = find_files(root, name)
    return files[0] if files else None


def route_key(entry: dict[str, Any]) -> tuple[str, str] | None:
    method = entry.get("verb")
    endpoint = entry.get("endpoint")
    if not isinstance(method, str) or not isinstance(endpoint, str):
        return None
    return method.upper(), endpoint


def _load_speccov_files(root: Path) -> list[Path]:
    """RESTler escribe speccov.json al cerrar Test y speccov-min siempre."""
    return find_files(root, "speccov.json") + find_files(root, "speccov-min.json")


def load_speccov(root: Path) -> dict[tuple[str, str], list[dict[str, Any]]]:
    result: dict[tuple[str, str], list[dict[str, Any]]] = {}
    for path in _load_speccov_files(root):
        data = read_json(path)
        if not isinstance(data, dict):
            continue
        for entry in data.values():
            if not isinstance(entry, dict):
                continue
            key = route_key(entry)
            if key is not None:
                result.setdefault(key, []).append(entry)
    return result


def operations_from_spec(spec: dict[str, Any]) -> list[tuple[str, str]]:
    operations: list[tuple[str, str]] = []
    for path, item in (spec.get("paths") or {}).items():
        if not isinstance(item, dict):
            continue
        for method in ("get", "post", "put", "patch", "delete", "head", "options"):
            if isinstance(item.get(method), dict):
                operations.append((method.upper(), path))
    return sorted(operations)


def _statuses(entries: Iterable[dict[str, Any]]) -> list[int]:
    statuses: set[int] = set()
    for entry in entries:
        raw = entry.get("status_code")
        try:
            statuses.add(int(raw))
        except (TypeError, ValueError):
            continue
    return sorted(statuses)


def _has_five_hundred(entries: Iterable[dict[str, Any]]) -> bool:
    return any(int(entry.get("invalid_due_to_500") or 0) == 1 for entry in entries)


def _recursive_codes(value: Any) -> set[int]:
    codes: set[int] = set()
    if isinstance(value, dict):
        for key, child in value.items():
            if isinstance(key, str) and re.fullmatch(r"\d{3}", key):
                codes.add(int(key))
            codes.update(_recursive_codes(child))
    elif isinstance(value, list):
        for child in value:
            codes.update(_recursive_codes(child))
    return codes


def collect_http_codes(root: Path) -> set[int]:
    codes: set[int] = set()
    for name in ("runSummary.json", "errorBuckets.json"):
        for path in find_files(root, name):
            codes.update(_recursive_codes(read_json(path)))
    for entries in load_speccov(root).values():
        codes.update(_statuses(entries))
    return codes


def collect_bugs(root: Path) -> list[dict[str, Any]]:
    bugs: list[dict[str, Any]] = []
    for path in find_files(root, "testing_summary.json"):
        summary = read_json(path)
        if not isinstance(summary, dict):
            continue
        buckets = summary.get("bug_buckets")
        if isinstance(buckets, dict):
            for name, count in buckets.items():
                bugs.append({"name": str(name), "count": int(count), "source": str(path)})
    for path in find_files(root, "bug_buckets.txt"):
        try:
            text = path.read_text(encoding="utf-8", errors="replace").strip()
        except OSError:
            continue
        if text and not re.search(r"Total Buckets:\s*0\b", text):
            bugs.append({
                "name": "bug_buckets.txt",
                "count": len([line for line in text.splitlines() if line.strip()]),
                "source": str(path),
            })
    for path in find_files(root, "*.replay.txt"):
        bugs.append({"name": path.name, "count": 1, "source": str(path)})
    return bugs


def _bug_evidence(root: Path) -> tuple[set[tuple[str, str]], set[int]]:
    """Operaciones y códigos HTTP citados en la evidencia de bug buckets."""
    operations: set[tuple[str, str]] = set()
    statuses: set[int] = set()
    paths = find_files(root, "*.replay.txt") + find_files(root, "bug_buckets.txt")
    for path in paths:
        try:
            text = path.read_text(encoding="utf-8", errors="replace")
        except OSError:
            continue
        for method, endpoint in BUG_REQUEST_PATTERN.findall(text):
            operations.add((method.upper(), endpoint.split("?", 1)[0]))
        statuses.update(int(code) for code in HTTP_STATUS_PATTERN.findall(text))
    return operations, statuses


def expected_external_503_operations(
    rows: list[dict[str, Any]],
    http_codes: set[int],
) -> set[tuple[str, str]]:
    """Devuelve las operaciones cuyo único 5xx es el 503 documentado de IA."""
    five_xx = {code for code in http_codes if code >= 500}
    if five_xx != {503}:
        return set()
    rows_with_5xx = {
        (row["method"], row["path"])
        for row in rows
        if any(code >= 500 for code in row["status_codes"])
    }
    if not rows_with_5xx or not rows_with_5xx.issubset(OPTIONAL_EXTERNAL_AI_OPERATIONS):
        return set()
    if any(
        503 not in row["documented_status_codes"]
        for row in rows
        if (row["method"], row["path"]) in rows_with_5xx
    ):
        return set()
    return rows_with_5xx


def unexpected_http_5xx(
    rows: list[dict[str, Any]],
    http_codes: set[int],
) -> set[int]:
    """5xx que deben bloquear; un 503 de IA no se oculta, pero no bloquea."""
    if expected_external_503_operations(rows, http_codes):
        return set()
    return {code for code in http_codes if code >= 500}


def expected_external_ai_bugs(
    root: Path,
    bugs: list[dict[str, Any]],
) -> bool:
    """True solo si toda la evidencia de bugs es el 503 documentado de IA."""
    if not bugs:
        return False
    operations, statuses = _bug_evidence(root)
    if not operations or not operations.issubset(OPTIONAL_EXTERNAL_AI_OPERATIONS):
        return False
    if statuses and not statuses.issubset({503}):
        return False
    named = {
        str(bug["name"])
        for bug in bugs
        if not str(bug["name"]).endswith(".replay.txt")
        and str(bug["name"]) != "bug_buckets.txt"
    }
    if not named or not all(name.endswith("_503") for name in named):
        return False
    return True


def _evidence_texts(root: Path) -> Iterable[str]:
    for path in list(find_files(root, "*.txt")) + list(find_files(root, "*.log")):
        try:
            yield path.read_text(encoding="utf-8", errors="replace")
        except OSError:
            continue


def count_requests(root: Path) -> int:
    return sum(
        len(re.findall(r"(?m)^.*Sending:", text))
        for text in _evidence_texts(root)
    )


def count_sequences(root: Path) -> int:
    sequences: set[str] = set()
    for text in _evidence_texts(root):
        sequences.update(re.findall(
            r"(?im)^.*x-restler-sequence-id:\s*([0-9a-f-]{8,})", text))
    return len(sequences)


def documented_statuses(spec: dict[str, Any]) -> dict[tuple[str, str], set[int]]:
    """Códigos de respuesta declarados por operación en el contrato OpenAPI."""
    result: dict[tuple[str, str], set[int]] = {}
    for path, item in (spec.get("paths") or {}).items():
        if not isinstance(item, dict):
            continue
        for method in ("get", "post", "put", "patch", "delete", "head", "options"):
            operation = item.get(method)
            if not isinstance(operation, dict):
                continue
            result[(method.upper(), path)] = _recursive_codes(
                operation.get("responses") or {})
    return result


def _has_2xx(entries: Iterable[dict[str, Any]]) -> bool:
    return any(200 <= code < 300 for code in _statuses(entries))


def compact_coverage(
    operations: list[tuple[str, str]],
    test: dict[tuple[str, str], list[dict[str, Any]]],
    fuzz: dict[tuple[str, str], list[dict[str, Any]]],
    contract_statuses: dict[tuple[str, str], set[int]] | None = None,
) -> list[dict[str, Any]]:
    rows: list[dict[str, Any]] = []
    for key in operations:
        method, endpoint = key
        test_entries = test.get(key, [])
        fuzz_entries = fuzz.get(key, [])
        all_entries = test_entries + fuzz_entries
        documented = sorted((contract_statuses or {}).get(key, set()))
        rows.append({
            "method": method,
            "path": endpoint,
            "auth_required": key in AUTH_OPERATIONS,
            "attempted_test": bool(test_entries),
            "attempted_fuzz_lean": bool(fuzz_entries),
            "attempted": bool(all_entries),
            "valid_test": any(int(entry.get("valid") or 0) == 1 for entry in test_entries),
            "valid_fuzz_lean": any(int(entry.get("valid") or 0) == 1 for entry in fuzz_entries),
            # "valid" es la validación del motor RESTler (gramática); no
            # significa que la respuesta sea 2xx. Se conserva para fuzzing.
            "valid": any(int(entry.get("valid") or 0) == 1 for entry in all_entries),
            "has_2xx_test": _has_2xx(test_entries),
            "has_2xx_fuzz_lean": _has_2xx(fuzz_entries),
            "has_2xx": _has_2xx(all_entries),
            "requires_2xx": any(200 <= code < 300 for code in documented),
            "documented_status_codes": documented,
            "status_codes": _statuses(all_entries),
            "unexpected_status_codes": sorted(
                set(_statuses(all_entries)) - set(documented)
                if documented else set()
            ),
            "http_500": _has_five_hundred(all_entries),
        })
    return rows


def classify(
    *,
    technical_errors: list[str],
    missing_operations: list[str],
    rows: list[dict[str, Any]],
    http_codes: set[int],
    bugs: list[dict[str, Any]],
    unexpected_5xx: set[int] | None = None,
    unexpected_bugs: list[dict[str, Any]] | None = None,
) -> str:
    if technical_errors or missing_operations:
        return "ERROR"
    blocking_5xx = (
        {code for code in http_codes if code >= 500}
        if unexpected_5xx is None else unexpected_5xx
    )
    blocking_bugs = bugs if unexpected_bugs is None else unexpected_bugs
    if blocking_5xx or blocking_bugs:
        return "FAIL"
    if any(row["auth_required"] and not row["attempted"] for row in rows):
        return "ERROR"
    # Una operación autenticada que solo devuelve 401/403 no demuestra el flujo
    # funcional. Un 400/415 por una limitación del fuzzer (por ejemplo multipart)
    # se conserva como WARN y no se confunde con una autorización rota.
    if any(
        row["auth_required"]
        and row["attempted"]
        and not row["has_2xx"]
        and set(row["status_codes"]).issubset({401, 403})
        for row in rows
    ):
        return "ERROR"
    if any(row["requires_2xx"] and not row["has_2xx"] for row in rows):
        return "WARN"
    if any(not row["valid"] for row in rows):
        return "WARN"
    return "PASS"


def _walk_secrets(value: Any, secrets: set[str]) -> None:
    if isinstance(value, dict):
        for key, child in value.items():
            if key in SECRET_KEYS and isinstance(child, str) and len(child) >= 4:
                secrets.add(child)
            _walk_secrets(child, secrets)
    elif isinstance(value, list):
        for child in value:
            _walk_secrets(child, secrets)


def collect_state_secrets(*roots: Path) -> set[str]:
    secrets: set[str] = set()
    for root in roots or (STATE_DIR,):
        if not root.exists():
            continue
        for path in root.glob("*.json"):
            _walk_secrets(read_json(path), secrets)
    return secrets


def sanitize_text(text: str, secrets: Iterable[str] = ()) -> str:
    for secret in sorted((value for value in secrets if value), key=len, reverse=True):
        text = text.replace(secret, "[REDACTED]")
    text = JWT_PATTERN.sub("[REDACTED_JWT]", text)
    text = HEADER_PATTERN.sub(r"\1[REDACTED]", text)
    text = JSON_SECRET_PATTERN.sub(r"\1[REDACTED]", text)
    text = BEARER_PATTERN.sub(r"\1[REDACTED]", text)
    return text


def copy_sanitized(source: Path, destination: Path, secrets: Iterable[str] = ()) -> None:
    try:
        text = source.read_text(encoding="utf-8", errors="replace")
    except OSError:
        return
    destination.parent.mkdir(parents=True, exist_ok=True)
    destination.write_text(sanitize_text(text, secrets), encoding="utf-8")


def copy_evidence_tree(
    source_root: Path,
    destination_root: Path,
    secrets: Iterable[str] = (),
) -> list[str]:
    copied: list[str] = []
    if not source_root.exists():
        return copied
    for source in source_root.rglob("*"):
        if not source.is_file():
            continue
        relative = source.relative_to(source_root)
        if source.name in {"engine_settings.json", "dict.json"}:
            continue
        if source.suffix.lower() not in {".txt", ".log", ".json", ".md", ".py"}:
            continue
        destination = destination_root / relative
        copy_sanitized(source, destination, secrets)
        copied.append(str(relative).replace("\\", "/"))
    return copied


def render_markdown(
    *,
    status: str,
    compile_exit: int | None,
    test_exits: dict[str, int | None],
    fuzz_exit: int | None,
    rows: list[dict[str, Any]],
    technical_errors: list[str],
    http_codes: set[int],
    bugs: list[dict[str, Any]],
    requests: int,
    sequences: int,
    transformation: dict[str, Any] | None,
    expected_external_503: set[tuple[str, str]] | None = None,
    unexpected_5xx: set[int] | None = None,
    expected_external_ai_bugs: bool = False,
) -> str:
    lines = [
        "# UniHome RESTler Fuzzing",
        "",
        f"- **Estado:** **{status}**",
        f"- **RESTler:** `{RESTLER_TAG}` (`{RESTLER_COMMIT}`)",
        "- **Modo:** Compile + Test / Smoke + Fuzz-lean; sin fuzzing exhaustivo.",
        "- **Límites:** `max_combinations=2..3`, `max_sequence_length=10` "
        "(evita el bug de schedule de RESTler en smoke test), "
        "`max_request_execution_time=20s`, presupuesto de shell acotado.",
        "- **Checkers:** conjunto pasivo por defecto de RESTler; no se desactivan.",
        "- **Respuestas binarias:** `ignore_decoding_failures=true` permite registrar "
        "el status real de `GET /api/v1/fotos/{photoRef}`; no altera checkers ni cobertura.",
        "- **Aislamiento destructivo:** `logout` y `DELETE /cuentas/mi-cuenta` "
        "se ejecutan en pasadas Test separadas para no invalidar el token compartido.",
        f"- **Compile:** {'success' if compile_exit == 0 else 'ERROR'} "
        f"(exit `{compile_exit}`).",
    ]
    for name, exit_code in test_exits.items():
        label = name.removeprefix("Test") or "Main"
        lines.append(
            f"- **Test {label}:** {'success' if exit_code == 0 else 'ERROR'} "
            f"(exit `{exit_code}`).")
    lines += [
        f"- **Fuzz-lean:** {'success' if fuzz_exit == 0 else 'ERROR'} "
        f"(exit `{fuzz_exit}`).",
        "",
        "## Cobertura real",
        "",
        f"- Operaciones OpenAPI: **{len(rows)}**.",
        f"- Operaciones intentadas: **{sum(1 for row in rows if row['attempted'])}**.",
        f"- Operaciones con al menos una respuesta 2xx: **{sum(1 for row in rows if row['has_2xx'])}**.",
        f"- Operaciones que el contrato exige con 2xx: **{sum(1 for row in rows if row['requires_2xx'])}**.",
        f"- Solicitudes observadas en logs: **{requests}**.",
        f"- Secuencias RESTler observadas: **{sequences}**.",
        "",
        "| Método | Ruta | Auth | Test 2xx | Fuzz 2xx | 2xx | RESTler válido | HTTP | Documentado |",
        "|---|---|---:|---|---|---:|---|---|---|",
    ]
    for row in rows:
        lines.append(
            f"| {row['method']} | `{row['path']}` | "
            f"{'sí' if row['auth_required'] else 'no'} | "
            f"{'sí' if row['has_2xx_test'] else 'no'} | "
            f"{'sí' if row['has_2xx_fuzz_lean'] else 'no'} | "
            f"{'sí' if row['has_2xx'] else '**NO**'} | "
            f"{'sí' if row['valid'] else 'no'} | "
            f"{', '.join(str(code) for code in row['status_codes']) or '—'} | "
            f"{', '.join(str(code) for code in row['documented_status_codes']) or '—'} |")
    all_5xx = sorted(code for code in http_codes if code >= 500)
    blocking_5xx = sorted(
        {code for code in http_codes if code >= 500}
        if unexpected_5xx is None else unexpected_5xx
    )
    lines += [
        "",
        "## Errores HTTP",
        "",
        f"- Códigos observados: {', '.join(str(code) for code in sorted(http_codes)) or 'ninguno'}.",
        f"- HTTP 5xx: **{len(all_5xx)}**; inesperados: **{len(blocking_5xx)}**.",
    ]
    if expected_external_503:
        operations = ", ".join(
            f"`{method} {path}`" for method, path in sorted(expected_external_503))
        lines.append(
            "- 503 esperados de dependencia externa opcional (documentados): "
            f"{operations}. CI no configura el proveedor de IA; se conservan "
            "visibles y producen WARN, nunca PASS.")
    lines += [
        "",
        "## Bugs y checkers",
        "",
    ]
    if bugs:
        for bug in bugs:
            lines.append(f"- `{bug['name']}`: {bug['count']} ocurrencia(s).")
        if expected_external_ai_bugs:
            lines.append(
                "- Los bug buckets anteriores corresponden exclusivamente a los "
                "503 esperados de IA; no se ocultan ni se marcan como PASS.")
    else:
        lines.append("No se detectaron bug buckets ni violaciones de checkers.")
    invalid = [
        row for row in rows
        if row["attempted"] and row["requires_2xx"] and not row["has_2xx"]
    ]
    if invalid:
        lines += ["", "## Operaciones sin 2xx", ""]
        for row in invalid:
            codes = ", ".join(str(code) for code in row["status_codes"]) or "sin código"
            lines.append(
                f"- `{row['method']} {row['path']}`: intentada, códigos {codes}; "
                "se conserva como WARN, sin ocultarla ni marcarla como 2xx.")
    lines += [
        "",
        "## Compatibilidad OpenAPI",
        "",
    ]
    if transformation:
        lines.append(
            f"- Original `{transformation.get('source_openapi')}` -> derivado "
            f"`{transformation.get('target_openapi')}`.")
        lines.append(
            f"- Cambios de tipos union: {transformation.get('change_count', 0)}; "
            f"operaciones preservadas: {'sí' if transformation.get('operations_preserved') else 'NO'}.")
    else:
        lines.append("- No se encontró el reporte de transformación.")
    lines += [
        "",
        "## Criterio",
        "",
        "- ERROR si la compilación, alguna pasada Test/Fuzz o la cobertura de operaciones falla.",
        "- FAIL si aparece un HTTP 5xx inesperado o un bug bucket no atribuible a la "
        "dependencia externa opcional de IA; no se ocultan ni se desactivan checkers.",
        "- WARN si solo aparecen los 503 documentados de IA, si una operación fue "
        "intentada pero no obtuvo 2xx (por ejemplo, multipart no soportado) o si "
        "RESTler no la marcó válida.",
        f"- PASS solo con las {len(rows)} operaciones intentadas, autenticación válida, "
        f"2xx donde el contrato lo exige y sin 5xx/bugs inesperados.",
    ]
    if technical_errors:
        lines += ["", "## Errores técnicos", ""] + [f"- {error}" for error in technical_errors]
    lines.append("")
    return "\n".join(lines)


def _exit_code(name: str) -> int | None:
    path = WORK_DIR / f"{name}-exit-code.txt"
    try:
        return int(path.read_text(encoding="utf-8").strip())
    except (OSError, ValueError):
        return None


def _load_test_results() -> tuple[
    dict[tuple[str, str], list[dict[str, Any]]],
    dict[str, int | None],
    list[str],
]:
    combined: dict[tuple[str, str], list[dict[str, Any]]] = {}
    exits: dict[str, int | None] = {}
    missing: list[str] = []
    for name in ("TestMain", "TestLogout", "TestDelete", "Test"):
        path = WORK_DIR / name
        if not path.exists():
            if name != "Test":
                missing.append(name)
            continue
        entries = load_speccov(path)
        if not entries and name != "Test":
            missing.append(name)
        for key, values in entries.items():
            combined.setdefault(key, []).extend(values)
        exit_name = "test" if name == "Test" else f"test-{name.removeprefix('Test').lower()}"
        exits[name] = _exit_code(exit_name)
    return combined, exits, missing


def main() -> int:
    ARTIFACTS_DIR.mkdir(parents=True, exist_ok=True)
    original = read_json(ARTIFACTS_DIR / "openapi-original.json")
    transformation = read_json(ARTIFACTS_DIR / "openapi-transformation.json")
    if not isinstance(original, dict):
        original = read_json(WORK_DIR / "openapi-restler-30.json")
    operations = operations_from_spec(original) if isinstance(original, dict) else []
    contract_statuses = (
        documented_statuses(original) if isinstance(original, dict) else {})
    test, test_exits, missing_test_dirs = _load_test_results()
    fuzz = load_speccov(WORK_DIR / "FuzzLean")
    rows = compact_coverage(operations, test, fuzz, contract_statuses)
    http_codes = collect_http_codes(WORK_DIR)
    bugs = collect_bugs(WORK_DIR)
    requests = count_requests(WORK_DIR)
    sequences = count_sequences(WORK_DIR)
    secrets = collect_state_secrets(STATE_DIR, CI_STATE_DIR)

    technical_errors: list[str] = []
    prepare_error = WORK_DIR / "prepare-error.txt"
    if prepare_error.exists():
        technical_errors.append(prepare_error.read_text(encoding="utf-8", errors="replace")[:2000])
    compile_exit = _exit_code("compile")
    if compile_exit not in (0, None):
        technical_errors.append(f"RESTler compile terminó con código {compile_exit}.")
    if not (WORK_DIR / "Compile" / "grammar.py").exists():
        technical_errors.append("No se generó Compile/grammar.py.")
    if compile_exit is None:
        technical_errors.append("No hay código de salida de RESTler compile.")

    if not test:
        technical_errors.append("Las pasadas Test no produjeron speccov.")
    for name in missing_test_dirs:
        technical_errors.append(f"No se encontró la pasada {name} o su speccov.")
    for name, exit_code in test_exits.items():
        if exit_code not in (0, None):
            technical_errors.append(
                f"RESTler Test {name} terminó con código {exit_code}.")
        if exit_code is None and name in {"TestMain", "TestLogout", "TestDelete"}:
            technical_errors.append(f"No hay código de salida de Test {name}.")

    fuzz_exit = _exit_code("fuzz-lean")
    if not fuzz:
        technical_errors.append("Fuzz-lean no produjo speccov-min.json/speccov.json.")
    if fuzz_exit not in (0, None):
        technical_errors.append(f"RESTler fuzz-lean terminó con código {fuzz_exit}.")
    if fuzz_exit is None:
        technical_errors.append("No hay código de salida de RESTler fuzz-lean.")

    missing = [
        f"{row['method']} {row['path']}"
        for row in rows if not row["attempted"]
    ]
    expected_external_503 = expected_external_503_operations(rows, http_codes)
    unexpected_5xx = unexpected_http_5xx(rows, http_codes)
    expected_ai_bugs = expected_external_ai_bugs(WORK_DIR, bugs)
    unexpected_bugs = [] if expected_ai_bugs else bugs
    status = classify(
        technical_errors=technical_errors,
        missing_operations=missing,
        rows=rows,
        http_codes=http_codes,
        bugs=bugs,
        unexpected_5xx=unexpected_5xx,
        unexpected_bugs=unexpected_bugs,
    )
    summary = {
        "status": status,
        "restler": {"tag": RESTLER_TAG, "commit": RESTLER_COMMIT},
        "compile_exit": compile_exit,
        "test_exits": test_exits,
        "fuzz_lean_exit": fuzz_exit,
        "routes": rows,
        "operations_with_2xx": sum(1 for row in rows if row["has_2xx"]),
        "operations_requiring_2xx": sum(1 for row in rows if row["requires_2xx"]),
        "operations_without_required_2xx": [
            f"{row['method']} {row['path']}"
            for row in rows
            if row["requires_2xx"] and not row["has_2xx"]
        ],
        "missing_operations": missing,
        "http_codes": sorted(http_codes),
        "http_5xx": sorted(code for code in http_codes if code >= 500),
        "unexpected_http_5xx": sorted(unexpected_5xx),
        "expected_external_503_operations": [
            f"{method} {path}" for method, path in sorted(expected_external_503)
        ],
        "bugs": bugs,
        "expected_external_ai_bugs": expected_ai_bugs,
        "unexpected_bugs": unexpected_bugs,
        "requests_observed": requests,
        "sequences_observed": sequences,
        "openapi_transformation": transformation,
        "technical_errors": technical_errors,
    }
    (ARTIFACTS_DIR / "restler-results.json").write_text(
        json.dumps(summary, ensure_ascii=False, indent=2), encoding="utf-8")
    (ARTIFACTS_DIR / "route-coverage.json").write_text(
        json.dumps(rows, ensure_ascii=False, indent=2), encoding="utf-8")
    (ARTIFACTS_DIR / "http-errors.json").write_text(
        json.dumps({
            "codes": sorted(http_codes),
            "http_5xx": sorted(code for code in http_codes if code >= 500),
            "unexpected_http_5xx": sorted(unexpected_5xx),
            "expected_external_503_operations": summary[
                "expected_external_503_operations"],
        }, ensure_ascii=False, indent=2), encoding="utf-8")
    (ARTIFACTS_DIR / "bug-buckets.json").write_text(
        json.dumps(bugs, ensure_ascii=False, indent=2), encoding="utf-8")

    markdown = render_markdown(
        status=status,
        compile_exit=compile_exit,
        test_exits=test_exits,
        fuzz_exit=fuzz_exit,
        rows=rows,
        technical_errors=technical_errors,
        http_codes=http_codes,
        bugs=bugs,
        requests=requests,
        sequences=sequences,
        transformation=transformation if isinstance(transformation, dict) else None,
        expected_external_503=expected_external_503,
        unexpected_5xx=unexpected_5xx,
        expected_external_ai_bugs=expected_ai_bugs,
    )
    (ARTIFACTS_DIR / "restler-summary.md").write_text(markdown, encoding="utf-8")

    copied = []
    for name in ("Compile", "TestMain", "TestLogout", "TestDelete", "FuzzLean", "Test"):
        copied += copy_evidence_tree(
            WORK_DIR / name, ARTIFACTS_DIR / name.lower(), secrets)
    for name in (
        "compile-console.txt", "test-main-console.txt", "test-logout-console.txt",
        "test-delete-console.txt", "fuzz-lean-console.txt",
    ):
        copy_sanitized(WORK_DIR / name, ARTIFACTS_DIR / "logs" / name, secrets)
    (ARTIFACTS_DIR / "request-logs.json").write_text(
        json.dumps({
            "requests_observed": requests,
            "sequences_observed": sequences,
            "files": copied,
        }, ensure_ascii=False, indent=2),
        encoding="utf-8")

    for file in ARTIFACTS_DIR.rglob("*"):
        if file.is_file() and file.suffix.lower() in {".txt", ".log", ".json", ".md", ".py"}:
            copy_sanitized(file, file, secrets)

    print(f"RESTler status: {status}")
    print(
        f"Operaciones: {sum(1 for row in rows if row['attempted'])}/{len(rows)} intentadas; "
        f"{sum(1 for row in rows if row['has_2xx'])}/{len(rows)} con 2xx; "
        f"5xx={summary['http_5xx']}; inesperados={summary['unexpected_http_5xx']}; "
        f"bugs={len(bugs)}; bugs_inesperados={len(unexpected_bugs)}")
    if technical_errors:
        print("\n".join(technical_errors))
    return 1 if status in {"ERROR", "FAIL"} else 0


if __name__ == "__main__":  # pragma: no cover - entrada de infraestructura
    raise SystemExit(main())
