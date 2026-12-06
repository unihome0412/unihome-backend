"""Pruebas estáticas y simuladas del CD Azure, sin red ni Azure."""
import re
import unittest
from pathlib import Path

from azure_cd_guard import (
    DEPLOY_JOB_DEPENDENCIES,
    HEALTHY_RUNNING_STATES,
    TERMINAL_UNHEALTHY_RUNNING_STATES,
    cancel_in_progress,
    cancellation_limits,
    concurrency_key,
    deploy_allowed,
    loaded_image_allowed,
    promotion_allowed,
    recovery_actions,
    revision_is_healthy,
    rollback_outcome,
)


class AzureCdWorkflowTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.workflow = Path(".github/workflows/ci.yml").read_text(encoding="utf-8")
        cls.before_jobs = cls.workflow.split("jobs:", 1)[0]
        cls.deploy = cls.workflow.split("  deploy-azure:", 1)[1]

    def test_ci_y_cd_tienen_grupos_de_concurrencia_separados(self):
        self.assertIn(
            "(github.event_name == 'workflow_dispatch' && github.event.inputs.deploy_to_azure == 'true') && 'cd' || 'ci'",
            self.before_jobs)
        self.assertIn(
            "cancel-in-progress: ${{ !(github.event_name == 'workflow_dispatch' && github.event.inputs.deploy_to_azure == 'true') }}",
            self.before_jobs)
        self.assertIn("group: azure-dev-deploy-${{ github.ref }}", self.deploy)
        self.assertIn("cancel-in-progress: false", self.deploy)

    def test_push_y_deploy_no_comparten_grupo_ni_cancelacion(self):
        push_key = concurrency_key("push", "refs/heads/main")
        deploy_key = concurrency_key(
            "workflow_dispatch", "refs/heads/main", "true")
        self.assertNotEqual(push_key, deploy_key)
        self.assertTrue(cancel_in_progress("push"))
        self.assertFalse(cancel_in_progress("workflow_dispatch", "true"))
        self.assertEqual(
            deploy_key,
            concurrency_key("workflow_dispatch", "refs/heads/main", True))

    def test_deploy_solo_es_manual_desde_main_con_todas_las_autorizaciones(self):
        self.assertIn("if: ${{ !cancelled() &&", self.deploy)
        self.assertIn("github.event_name == 'workflow_dispatch'", self.deploy)
        self.assertIn("github.ref == 'refs/heads/main'", self.deploy)
        self.assertIn("inputs.deploy_to_azure == true", self.deploy)
        self.assertIn("vars.UNIHOME_ENABLE_AZURE_CD == 'true'", self.deploy)
        self.assertIn("needs.detect-changes.outputs.code == 'true'", self.deploy)
        for job in DEPLOY_JOB_DEPENDENCIES:
            self.assertIn(job, self.deploy)
            if job != "detect-changes":
                self.assertIn(f"needs.{job}.result == 'success'", self.deploy)

    def test_deploy_tiene_oidc_environment_y_permisos_minimos(self):
        self.assertIn("environment: azure-dev", self.deploy)
        self.assertIn("id-token: write", self.deploy)
        self.assertIn("contents: read", self.deploy)
        self.assertIn("actions: read", self.deploy)
        self.assertNotIn("client-secret", self.deploy)

    def test_descarga_artifact_esta_fijada_por_sha(self):
        self.assertIn(
            "actions/download-artifact@d3f86a106a0bac45b974a628896c90dbdf5c8093",
            self.workflow)
        self.assertNotIn("actions/download-artifact@v4", self.workflow)

    def test_trazabilidad_y_rollback_estan_presentes(self):
        self.assertIn("IMAGE_DIGEST", self.deploy)
        self.assertIn("digest: \\(sha256:[0-9a-f]*\\)", self.deploy)
        self.assertIn("PREVIOUS_FQDN", self.deploy)
        self.assertIn("properties.runningState", self.deploy)
        self.assertIn("properties.healthState", self.deploy)
        self.assertIn("RunningAtMaxScale", self.deploy)
        self.assertIn("Failed|Stopped|Degraded|Unknown", self.deploy)
        self.assertIn("activeRevisionsMode", self.deploy)
        self.assertIn("trap on_exit EXIT", self.deploy)
        self.assertIn("PREVIOUS_IMAGE", self.deploy)
        self.assertIn("rollback()", self.deploy)
        self.assertIn("previous_state", self.deploy)
        self.assertIn("previous_healthy", self.deploy)
        self.assertIn("revision_health", self.deploy)
        self.assertIn("rollback_health", self.deploy)
        self.assertIn("Rollback verificado", self.deploy)

    def test_promocion_bloquea_tag_mutable_sin_afectar_ci(self):
        self.assertIn("Bloquear promoción si la revisión activa usa tag mutable", self.deploy)
        self.assertIn("Drift productivo: la revisión activa usa la imagen mutable", self.deploy)
        self.assertIn('[[ "$current_image" != *"@sha256:"* ]]', self.deploy)
        self.assertNotIn("continue-on-error", self.deploy)

    def test_cd_no_modifica_el_escalado_efectivo(self):
        self.assertIn("previous_scale=", self.deploy)
        self.assertIn("previous_min=", self.deploy)
        self.assertIn("new_scale=", self.deploy)
        self.assertIn("El despliegue modificó el escalado", self.deploy)
        self.assertLess(
            self.deploy.index("previous_scale="),
            self.deploy.index("az containerapp update"),
        )
        self.assertLess(
            self.deploy.index("new_scale="),
            self.deploy.index("HEALTH_FQDN"),
        )
        self.assertNotIn("--min-replicas", self.deploy)
        self.assertNotIn("--max-replicas", self.deploy)

    def test_promocion_usa_digest_inmutable_no_solo_el_tag(self):
        self.assertIn('--image "${IMAGE_REPOSITORY}@${IMAGE_DIGEST}"', self.deploy)
        self.assertIn("Referencia inmutable (digest)", self.deploy)
        self.assertIn("az acr manifest show-metadata", self.deploy)
        self.assertIn('if [ "$remote_digest" != "$image_digest" ]', self.deploy)
        self.assertIn(
            'if [ "$recorded_image" != "${IMAGE_REPOSITORY}@${IMAGE_DIGEST}" ]',
            self.deploy)
        self.assertIn("image_reference=", self.deploy)

    def test_identidad_escaneo_y_sbom_bloquean_publicacion(self):
        self.assertIn("name: trivy-container-scan", self.deploy)
        self.assertIn("cmp image-identity.json certified-scan/image-identity.json", self.deploy)
        self.assertIn("cp certified-scan/reports/sbom.cdx.json.sha256", self.deploy)
        self.assertIn("python3 tools/ci/supply_chain.py verify", self.deploy)
        self.assertIn("La imagen cargada no coincide con la imagen escaneada", self.deploy)
        self.assertIn("certified_engine_id=\"$(jq -r '.docker_engine_id'", self.deploy)
        self.assertIn("certified_index_digest=\"$(jq -r '.oci_index_digest'", self.deploy)
        self.assertIn("certified_config_digest=\"$(jq -r '.oci_config_digest'", self.deploy)
        self.assertIn('case "$loaded_engine_id" in', self.deploy)
        self.assertIn("Identidad de imagen cargada desconocida", self.deploy)
        self.assertIn("certified_layers=\"$(jq -c '.rootfs_diff_ids'", self.deploy)
        self.assertNotIn("docker build", self.deploy)


class DeployGuardTests(unittest.TestCase):
    def setUp(self):
        self.needs = {job: "success" for job in DEPLOY_JOB_DEPENDENCIES}

    def test_pr_y_push_nunca_autorizan(self):
        self.assertFalse(deploy_allowed(
            event_name="pull_request", ref="refs/heads/main", deploy_input=False,
            enabled=True, code_changed=True, needs=self.needs).allowed)
        self.assertFalse(deploy_allowed(
            event_name="push", ref="refs/heads/main", deploy_input=True,
            enabled=True, code_changed=True, needs=self.needs).allowed)

    def test_manual_completo_autoriza(self):
        decision = deploy_allowed(
            event_name="workflow_dispatch", ref="refs/heads/main",
            deploy_input=True, enabled=True, code_changed=True, needs=self.needs)
        self.assertTrue(decision.allowed)

    def test_manual_sin_input_variable_o_gate_no_autoriza(self):
        cases = (
            dict(deploy_input=False, enabled=True, code_changed=True),
            dict(deploy_input=True, enabled=False, code_changed=True),
            dict(deploy_input=True, enabled=True, code_changed=False),
        )
        for case in cases:
            self.assertFalse(deploy_allowed(
                event_name="workflow_dispatch", ref="refs/heads/main",
                needs=self.needs, **case).allowed)

    def test_un_gate_fallido_bloquea(self):
        needs = dict(self.needs)
        needs["hardening-report"] = "skipped"
        self.assertFalse(deploy_allowed(
            event_name="workflow_dispatch", ref="refs/heads/main",
            deploy_input=True, enabled=True, code_changed=True, needs=needs).allowed)

    def test_cualquier_job_obligatorio_skipped_bloquea(self):
        for job in DEPLOY_JOB_DEPENDENCIES:
            needs = dict(self.needs)
            needs[job] = "skipped"
            self.assertFalse(deploy_allowed(
                event_name="workflow_dispatch", ref="refs/heads/main",
                deploy_input=True, enabled=True, code_changed=True,
                needs=needs).allowed, job)

    def test_quality_gate_fallido_bloquea(self):
        needs = dict(self.needs)
        needs["pr-quality-gate"] = "failure"
        self.assertFalse(deploy_allowed(
            event_name="workflow_dispatch", ref="refs/heads/main",
            deploy_input=True, enabled=True, code_changed=True, needs=needs).allowed)

    def test_cancelacion_bloquea(self):
        self.assertFalse(deploy_allowed(
            event_name="workflow_dispatch", ref="refs/heads/main",
            deploy_input=True, enabled=True, code_changed=True,
            needs=self.needs, cancelled=True).allowed)

    def test_pact_optional_skipped_no_bloquea_si_obligatorios_ok(self):
        # Pact no es dependencia directa de deploy-azure; su skip no debe
        # sustituir la comprobación explícita de los needs obligatorios.
        needs = dict(self.needs)
        needs["pact-contract"] = "skipped"
        self.assertTrue(deploy_allowed(
            event_name="workflow_dispatch", ref="refs/heads/main",
            deploy_input=True, enabled=True, code_changed=True,
            needs=needs, cancelled=False).allowed)

    def test_rama_no_main_bloquea(self):
        self.assertFalse(deploy_allowed(
            event_name="workflow_dispatch", ref="refs/heads/feature/ci-cd-azure-prep",
            deploy_input=True, enabled=True, code_changed=True, needs=self.needs).allowed)


class RevisionHealthTests(unittest.TestCase):
    def test_running_y_running_at_max_scale_saludables_solo_con_healthy_y_http(self):
        self.assertIn("Running", HEALTHY_RUNNING_STATES)
        self.assertIn("RunningAtMaxScale", HEALTHY_RUNNING_STATES)
        self.assertTrue(revision_is_healthy(
            running_state="Running",
            health_state="Healthy",
            http_healthy=True))
        self.assertTrue(revision_is_healthy(
            running_state="RunningAtMaxScale",
            health_state="Healthy",
            http_healthy=True))

    def test_rechaza_estados_no_saludables(self):
        for state in ("Failed", "Stopped", "Degraded", "Unknown"):
            self.assertIn(state, TERMINAL_UNHEALTHY_RUNNING_STATES)
            self.assertFalse(revision_is_healthy(
                running_state=state,
                health_state="Healthy",
                http_healthy=True))

    def test_exige_health_state_y_http(self):
        self.assertFalse(revision_is_healthy(
            running_state="Running",
            health_state="Unhealthy",
            http_healthy=True))
        self.assertFalse(revision_is_healthy(
            running_state="RunningAtMaxScale",
            health_state="None",
            http_healthy=True))
        self.assertFalse(revision_is_healthy(
            running_state="RunningAtMaxScale",
            health_state="Healthy",
            http_healthy=False))


class RecoverySimulationTests(unittest.TestCase):
    def test_sin_update_no_hay_rollback(self):
        self.assertEqual([], recovery_actions(
            update_started=False, revision_running=False,
            fqdn_available=False, health_ok=False))

    def test_fallo_de_revision_fqdn_o_health_programa_rollback(self):
        for case in (
            dict(revision_running=False, fqdn_available=True, health_ok=True),
            dict(revision_running=True, fqdn_available=False, health_ok=True),
            dict(revision_running=True, fqdn_available=True, health_ok=False),
        ):
            self.assertEqual(["rollback"], recovery_actions(
                update_started=True, **case))

    def test_exito_no_programa_rollback(self):
        self.assertEqual([], recovery_actions(
            update_started=True, revision_running=True,
            fqdn_available=True, health_ok=True))

    def test_rollback_solo_se_declara_verificado_si_imagen_fqdn_y_salud_pasan(self):
        self.assertEqual("rollback_verified", rollback_outcome(
            image_update_ok=True, fqdn_available=True, health_ok=True))
        self.assertEqual("rollback_failed", rollback_outcome(
            image_update_ok=False, fqdn_available=True, health_ok=True))
        self.assertEqual("rollback_unverified", rollback_outcome(
            image_update_ok=True, fqdn_available=False, health_ok=True))
        self.assertEqual("rollback_unhealthy", rollback_outcome(
            image_update_ok=True, fqdn_available=True, health_ok=False))

    def test_limites_de_cancelacion_documentados(self):
        self.assertIn("cancelación externa", cancellation_limits())


class LoadedImageIdentityTests(unittest.TestCase):
    INDEX = "sha256:" + "a" * 64
    CONFIG = "sha256:" + "b" * 64
    UNKNOWN = "sha256:" + "c" * 64
    LAYERS = ["sha256:" + "d" * 64, "sha256:" + "e" * 64]

    def _decide(self, **overrides):
        values = {
            "loaded_id": self.INDEX,
            "docker_engine_id": self.INDEX,
            "oci_index_digest": self.INDEX,
            "oci_config_digest": self.CONFIG,
            "loaded_layers": self.LAYERS,
            "certified_layers": self.LAYERS,
        }
        values.update(overrides)
        return loaded_image_allowed(**values)

    def test_indice_y_config_conocidos_con_las_mismas_capas_se_aceptan(self):
        self.assertTrue(self._decide(loaded_id=self.INDEX).allowed)
        self.assertTrue(self._decide(loaded_id=self.CONFIG).allowed)

    def test_id_desconocido_con_capas_identicas_bloquea(self):
        decision = self._decide(loaded_id=self.UNKNOWN)
        self.assertFalse(decision.allowed)
        self.assertIn("indice ni al config", decision.reason)

    def test_id_conocido_con_capas_distintas_bloquea(self):
        decision = self._decide(
            loaded_layers=["sha256:" + "f" * 64])
        self.assertFalse(decision.allowed)
        self.assertIn("capas", decision.reason)

    def test_id_malformado_bloquea(self):
        self.assertFalse(self._decide(loaded_id="sha256:abc").allowed)


class ImagePromotionGuardTests(unittest.TestCase):
    DIGEST = "sha256:" + "a" * 64

    def _decide(self, **overrides):
        values = {
            "identity_matches": True,
            "scan_report_present": True,
            "sbom_present": True,
            "digest": self.DIGEST,
            "remote_digest_matches": True,
        }
        values.update(overrides)
        return promotion_allowed(**values)

    def test_identidad_escaneo_sbom_y_digest_remoto_habilitan(self):
        self.assertTrue(self._decide().allowed)

    def test_discrepancia_de_identidad_bloquea(self):
        decision = self._decide(identity_matches=False)
        self.assertFalse(decision.allowed)
        self.assertIn("identidad", decision.reason)

    def test_reporte_ausente_bloquea(self):
        self.assertFalse(self._decide(scan_report_present=False).allowed)

    def test_sbom_ausente_bloquea(self):
        self.assertFalse(self._decide(sbom_present=False).allowed)

    def test_digest_invalido_o_ausente_bloquea(self):
        for digest in ("", "sha256:abc", "sha256:" + "A" * 64, "../sha256:" + "a" * 64):
            with self.subTest(digest=digest):
                self.assertFalse(self._decide(digest=digest).allowed)

    def test_digest_remoto_distinto_bloquea(self):
        self.assertFalse(self._decide(remote_digest_matches=False).allowed)


if __name__ == "__main__":
    unittest.main()
