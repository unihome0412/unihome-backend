"""Reglas puras de autorización y recuperación del CD Azure.

Las pruebas de este módulo simulan condiciones sin autenticar Azure ni ejecutar
comandos. El workflow sigue siendo la fuente ejecutable; estas funciones fijan
las invariantes que no deben perderse.
"""
from __future__ import annotations

import re
from dataclasses import dataclass
from typing import Iterable

_DIGEST_PATTERN = re.compile(r"^sha256:[0-9a-f]{64}$")

DEPLOY_JOB_DEPENDENCIES = (
    "detect-changes",
    "build-test",
    "contract-test",
    "docker-build",
    "container-lint",
    "container-scan",
    "container-smoke",
    "pr-quality-gate",
    "hardening-report",
)

HEALTHY_RUNNING_STATES = frozenset({"Running", "RunningAtMaxScale"})
TERMINAL_UNHEALTHY_RUNNING_STATES = frozenset(
    {"Failed", "Stopped", "Degraded", "Unknown"}
)


def revision_is_healthy(
    *,
    running_state: str,
    health_state: str,
    http_healthy: bool,
) -> bool:
    """A revision is healthy only with an accepted state, Healthy and HTTP 200."""
    return (
        running_state in HEALTHY_RUNNING_STATES
        and health_state == "Healthy"
        and http_healthy
    )


@dataclass(frozen=True)
class DeployDecision:
    allowed: bool
    reason: str


def deploy_allowed(
    *,
    event_name: str,
    ref: str,
    deploy_input: bool,
    enabled: bool,
    code_changed: bool,
    needs: dict[str, str],
    cancelled: bool = False,
    required_jobs: Iterable[str] = DEPLOY_JOB_DEPENDENCIES,
) -> DeployDecision:
    if cancelled:
        return DeployDecision(False, "la ejecución fue cancelada")
    if event_name != "workflow_dispatch":
        return DeployDecision(False, "el deploy solo se permite en workflow_dispatch")
    if ref != "refs/heads/main":
        return DeployDecision(False, "el deploy solo se permite desde main")
    if deploy_input is not True:
        return DeployDecision(False, "falta el input manual deploy_to_azure=true")
    if enabled is not True:
        return DeployDecision(False, "UNIHOME_ENABLE_AZURE_CD no está activo")
    if not code_changed:
        return DeployDecision(False, "no hay cambios de código que desplegar")
    for job in required_jobs:
        if needs.get(job) != "success":
            return DeployDecision(False, f"{job} no está en success")
    return DeployDecision(True, "autorización y gates completos")


@dataclass(frozen=True)
class PromotionDecision:
    allowed: bool
    reason: str


def promotion_allowed(
    *,
    identity_matches: bool,
    scan_report_present: bool,
    sbom_present: bool,
    digest: str,
    remote_digest_matches: bool,
) -> PromotionDecision:
    """Una imagen solo se promueve si su identidad y evidencia son verificables.

    El digest debe tener el formato completo y coincidir con el manifiesto
    remoto del ACR. Un tag mutable por si solo nunca autoriza la promocion.
    """
    if not identity_matches:
        return PromotionDecision(False, "la identidad del artefacto no coincide")
    if not scan_report_present:
        return PromotionDecision(False, "falta el reporte de escaneo")
    if not sbom_present:
        return PromotionDecision(False, "falta el SBOM")
    if not _DIGEST_PATTERN.fullmatch(digest or ""):
        return PromotionDecision(False, "el digest no tiene formato sha256 completo")
    if not remote_digest_matches:
        return PromotionDecision(False, "el digest remoto del ACR no coincide")
    return PromotionDecision(True, "identidad, evidencia y digest verificados")


@dataclass(frozen=True)
class LoadedImageDecision:
    allowed: bool
    reason: str


def loaded_image_allowed(
    *,
    loaded_id: str,
    docker_engine_id: str,
    oci_index_digest: str,
    oci_config_digest: str,
    loaded_layers: Iterable[str],
    certified_layers: Iterable[str],
) -> LoadedImageDecision:
    """La imagen cargada debe tener una identidad criptográfica conocida.

    Las capas rootfs son una comprobación complementaria: por sí solas no
    demuestran la configuración de la imagen. Un ID desconocido bloquea la
    promoción aunque las capas coincidan.
    """
    known_ids = {docker_engine_id, oci_index_digest, oci_config_digest}
    if not all(_DIGEST_PATTERN.fullmatch(value or "") for value in known_ids):
        return LoadedImageDecision(False, "la identidad certificada es invalida")
    if not _DIGEST_PATTERN.fullmatch(loaded_id or ""):
        return LoadedImageDecision(False, "el ID cargado no tiene formato sha256")
    if loaded_id not in known_ids:
        return LoadedImageDecision(
            False, "el ID cargado no corresponde al indice ni al config certificados")
    if list(loaded_layers) != list(certified_layers):
        return LoadedImageDecision(
            False, "las capas rootfs cargadas no coinciden con las certificadas")
    return LoadedImageDecision(True, "identidad y capas rootfs verificadas")


def _is_manual_deploy(event_name: str, deploy_input: object) -> bool:
    return event_name == "workflow_dispatch" and str(deploy_input).lower() == "true"


def concurrency_key(event_name: str, ref: str, deploy_input: object = None) -> str:
    lane = "cd" if _is_manual_deploy(event_name, deploy_input) else "ci"
    return f"unihome-devsecops-ci.yml-{event_name}-{lane}-{ref}"


def cancel_in_progress(event_name: str, deploy_input: object = None) -> bool:
    return not _is_manual_deploy(event_name, deploy_input)


def recovery_actions(
    *,
    update_started: bool,
    revision_running: bool,
    fqdn_available: bool,
    health_ok: bool,
) -> list[str]:
    if not update_started:
        return []
    if not revision_running:
        return ["rollback"]
    if not fqdn_available:
        return ["rollback"]
    if not health_ok:
        return ["rollback"]
    return []


def rollback_outcome(
    *,
    image_update_ok: bool,
    fqdn_available: bool,
    health_ok: bool,
) -> str:
    if not image_update_ok:
        return "rollback_failed"
    if not fqdn_available:
        return "rollback_unverified"
    if not health_ok:
        return "rollback_unhealthy"
    return "rollback_verified"


def cancellation_limits() -> str:
    return (
        "Un trap EXIT cubre fallos de query de FQDN, revisión o health dentro "
        "del paso. Una cancelación externa del job o la pérdida del runner "
        "puede impedir el rollback; requiere revisión manual de la revisión "
        "activa."
    )
