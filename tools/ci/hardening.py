#!/usr/bin/env python3
"""Evalúa y resume jobs de CI/CD a partir de needs (sin token ni llamadas API)."""
from __future__ import annotations
import argparse
import json
import os
import sys
from pathlib import Path

MUST_RUN_ALWAYS = ("detect-changes", "dependency-scan", "secret-scan")
MUST_RUN_FOR_CODE = ("semgrep-sast", "build-test", "contract-test")
MAIN_REF_ONLY = {"sonarcloud-sast"}
OPTIONAL = {
    "sonarcloud-sast": ("UNIHOME_ENABLE_SONAR", {"pull_request", "push", "workflow_dispatch"}),
    "mongo-db-test": ("UNIHOME_ENABLE_MONGO_CI", {"workflow_dispatch"}),
    "mutation-test": ("UNIHOME_ENABLE_MUTATION", {"workflow_dispatch"}),
    "pact-contract": ("UNIHOME_ENABLE_PACT", {"workflow_dispatch"}),
    "cloudinary-integration": ("UNIHOME_ENABLE_CLOUDINARY_INTEGRATION", {"workflow_dispatch"}),
    "docker-build": ("UNIHOME_ENABLE_DOCKER", {"pull_request", "push", "workflow_dispatch"}),
    "container-lint": ("UNIHOME_ENABLE_DOCKER", {"pull_request", "push", "workflow_dispatch"}),
    "container-scan": ("UNIHOME_ENABLE_DOCKER", {"pull_request", "push", "workflow_dispatch"}),
    "container-smoke": ("UNIHOME_ENABLE_DOCKER", {"pull_request", "push", "workflow_dispatch"}),
    "dast-zap": ("UNIHOME_ENABLE_ZAP", {"workflow_dispatch"}),
    "restler-fuzzing": ("UNIHOME_ENABLE_RESTLER", {"workflow_dispatch"}),
}

# Los cinco controles manuales tienen un input explícito e independiente de
# las variables históricas. El quality gate debe evaluar esa selección.
MANUAL_CONTROLS = {
    "mongo": "mongo-db-test",
    "mutation": "mutation-test",
    "cloudinary": "cloudinary-integration",
    "zap": "dast-zap",
    "restler": "restler-fuzzing",
}
MANUAL_CONTROL_JOBS = frozenset(MANUAL_CONTROLS.values())

# El DAST con ZAP es una validación manual de main, feature y fix del repositorio autorizado.
# En PR/push nunca se exige; en una rama de documentación no se bloquea el gate.
OPTIONAL_REF_PATTERNS = {
    "dast-zap": (
        "refs/heads/main",
        "refs/heads/feature/",
        "refs/heads/fix/",
        "refs/heads/ci/",
    ),
    "restler-fuzzing": (
        "refs/heads/main",
        "refs/heads/feature/",
        "refs/heads/fix/",
        "refs/heads/ci/",
    ),
}

# En el dispatch dedicado solo se exige MongoDB entre los jobs manuales; el
# workflow omite estos controles de forma explícita para ese modo.
MONGO_ONLY_SUPPRESSED = {
    "mutation-test",
    "pact-contract",
    "cloudinary-integration",
    "dast-zap",
    "restler-fuzzing",
}


def _ref_allowed(job: str, ref: str) -> bool:
    patterns = OPTIONAL_REF_PATTERNS.get(job)
    if not patterns or not ref:
        return True
    return any(
        ref.startswith(pattern) if pattern.endswith("/") else ref == pattern
        for pattern in patterns
    )


def _parse_manual_controls(value: str) -> tuple[set[str] | None, list[str]]:
    """Devuelve None para el fallback histórico y un set para selección explícita."""
    text = (value or "").strip().lower()
    if not text:
        return None, []
    if text == "none":
        return set(), []

    tokens = {token.strip() for token in text.split(",") if token.strip()}
    unknown = sorted(tokens - MANUAL_CONTROLS.keys())
    if unknown:
        return set(), [
            "manual_controls contiene controles no permitidos: " + ", ".join(unknown)
        ]
    return tokens, []


def evaluate(
    needs: dict,
    changed: bool,
    flags: dict,
    event: str,
    ref: str = "",
    run_mongo_only: bool = False,
    manual_controls: str = "",
) -> tuple[list, list]:
    required = set(MUST_RUN_ALWAYS)
    manual, problems = _parse_manual_controls(manual_controls)

    # Una selección explícita en workflow_dispatch es obligatoria aunque el
    # código no haya cambiado y aunque la variable histórica esté apagada.
    if manual is not None and event == "workflow_dispatch":
        requested = {MANUAL_CONTROLS[name] for name in manual}
        if run_mongo_only and requested - {"mongo-db-test"}:
            problems.append(
                "run_mongo_only=true no es compatible con manual_controls que "
                "solicita controles distintos de mongo"
            )
        required.update(requested)

    if changed:
        required.update(MUST_RUN_FOR_CODE)
        for job, (flag, events) in OPTIONAL.items():
            if event not in events:
                continue
            if job in MANUAL_CONTROL_JOBS and manual is not None:
                # La selección explícita ya se agregó arriba; un control no
                # solicitado puede omitirse legítimamente.
                continue
            if str(flags.get(flag, "")).lower() != "true":
                continue
            if run_mongo_only and job in MONGO_ONLY_SUPPRESSED:
                continue
            # SonarCloud Free solo analiza main o PRs internos a main.
            # Un workflow_dispatch desde una rama feature no debe exigir Sonar.
            if job in MAIN_REF_ONLY and event != "pull_request" and ref != "refs/heads/main":
                continue
            if not _ref_allowed(job, ref):
                continue
            required.add(job)

    for job in sorted(required):
        status = needs.get(job, {}).get("result", "missing")
        if status != "success":
            problems.append(f"{job}: esperado success; encontrado {status}")
    return sorted(required), problems


def make_report(
    needs: dict,
    required: list,
    issues: list,
    changed: bool,
    event: str = "",
    ref: str = "",
    run_mongo_only: bool = False,
    manual_controls: str = "",
) -> str:
    selected = (manual_controls or "").strip().lower()
    if not selected:
        manual_label = "fallback histórico por variables"
    elif selected == "none":
        manual_label = "none (ninguno)"
    else:
        manual_label = selected

    rows = [
        "# UniHome — Hardening Report",
        "",
        f"- Cambios de código o CI: **{'sí' if changed else 'no (solo documentación)'}**",
        f"- Evento / rama evaluados: **{event or 'n/d'} / {ref or 'n/d'}**",
        f"- Modo solo MongoDB: **{'sí' if run_mongo_only else 'no'}**",
        f"- Controles manuales: **{manual_label}**",
        f"- Quality Gate: **{'FAIL' if issues else 'PASS'}**",
        "- `skipped` NO equivale a una prueba aprobada.",
        f"- DAST ZAP manual: **{'obligatorio' if 'dast-zap' in required else 'no exigido'}** "
        "(solo `workflow_dispatch` con `UNIHOME_ENABLE_ZAP=true` desde `main`, "
        "`feature/*`, `fix/*` o `ci/*` del repositorio autorizado).",
        f"- RESTler manual: **{'obligatorio' if 'restler-fuzzing' in required else 'no exigido'}** "
        "(solo `workflow_dispatch` con `UNIHOME_ENABLE_RESTLER=true` desde `main`, "
        "`feature/*`, `fix/*` o `ci/*` del repositorio autorizado).",
        f"- Cloudinary real: **{'obligatorio' if 'cloudinary-integration' in required else 'no exigido'}** "
        "(solo `workflow_dispatch`, environment protegido y credenciales dedicadas).",
        "",
        "| Job | Resultado | Obligatorio en esta ejecución |",
        "|---|---|---|",
    ]
    for job, val in sorted(needs.items()):
        if job == "pr-quality-gate":
            continue
        result = val.get("result", "missing")
        rows.append(f"| `{job}` | **{result}** | {'sí' if job in required else 'no'} |")
    if issues:
        rows += ["", "## Bloqueos", ""] + [f"- {x}" for x in issues]
    rows += ["", "**CD / despliegue en Azure: no incluido ni autorizado.**", ""]
    return "\n".join(rows)


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--gate", action="store_true", help="Salir con error si falló un gate obligatorio")
    parser.add_argument("--output", help="Guardar reporte Markdown")
    args = parser.parse_args()
    needs = json.loads(os.environ.get("NEEDS_JSON", "{}"))
    flags = {k: os.environ.get(k, "") for k in {v[0] for v in OPTIONAL.values()}}
    changed = os.environ.get("CODE_CHANGED", "true").lower() == "true"
    event = os.environ.get("EVENT_NAME", "")
    ref = os.environ.get("EVENT_REF", "")
    run_mongo_only = os.environ.get("RUN_MONGO_ONLY", "").lower() == "true"
    manual_controls = os.environ.get("MANUAL_CONTROLS", "")
    required, problems = evaluate(
        needs, changed, flags, event, ref,
        run_mongo_only=run_mongo_only,
        manual_controls=manual_controls)
    report = make_report(
        needs, required, problems, changed, event, ref,
        run_mongo_only=run_mongo_only,
        manual_controls=manual_controls)
    if args.output:
        path = Path(args.output)
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(report, encoding="utf-8")
    summary_file = os.environ.get("GITHUB_STEP_SUMMARY")
    if summary_file:
        with open(summary_file, "a", encoding="utf-8") as file:
            file.write(report)
    else:
        print(report)
    if args.gate and problems:
        for p in problems:
            print("::error::" + p, file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
