"""Invariantes locales de H (dos réplicas) y G4 (observabilidad)."""
from __future__ import annotations

import json
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
BICEP = (ROOT / "infra" / "main.bicep").read_text(encoding="utf-8")
PARAMS = json.loads(
    (ROOT / "infra" / "main.parameters.example.json").read_text(encoding="utf-8")
)
OBS = (ROOT / "infra" / "observability.bicep").read_text(encoding="utf-8")
WORKFLOW = (ROOT / ".github" / "workflows" / "ci.yml").read_text(encoding="utf-8")


class ReplicaBicepTests(unittest.TestCase):
    def test_estado_inicial_una_replica_en_bicep(self):
        self.assertIn("param minReplicas int = 1", BICEP)
        self.assertIn("param maxReplicas int = 1", BICEP)

    def test_conserva_cpu_memoria_ingress_probes_e_identidad(self):
        self.assertIn("param containerCpuCores string = '0.25'", BICEP)
        self.assertIn("param containerMemory string = '0.5Gi'", BICEP)
        self.assertIn("activeRevisionsMode: 'Single'", BICEP)
        self.assertIn("type: 'SystemAssigned'", BICEP)
        self.assertIn("path: '/health/live'", BICEP)
        self.assertIn("path: '/health/ready'", BICEP)

    def test_no_hay_url_ni_base_duplicada(self):
        self.assertEqual(1, BICEP.count("resource containerApp 'Microsoft.App/containerApps@2024-03-01'"))
        self.assertEqual(1, BICEP.count("param containerAppName string = 'unihome-api'"))

    def test_parametros_de_ejemplo_coinciden_con_secretos_reales(self):
        values = PARAMS["parameters"]["containerAppSecretValues"]["value"]
        self.assertIn("geminiApiKey", values)
        self.assertIn("dataProtectionKeyEncryptionKey", values)
        self.assertNotIn("legacyAcrCredential", values)
        self.assertEqual(17, len(values))

    def test_data_protection_secret_y_env_en_bicep(self):
        self.assertIn("data-protection-key-encryption-key", BICEP)
        self.assertIn("DataProtection__KeyEncryptionKey", BICEP)
        self.assertIn("dataProtectionKeyEncryptionKey", PARAMS["parameters"]["containerAppSecretValues"]["value"])
        self.assertIn(
            "CHANGEME-32-bytes-base64",
            PARAMS["parameters"]["containerAppSecretValues"]["value"]["dataProtectionKeyEncryptionKey"],
        )

    def test_parametros_de_ejemplo_fijan_estado_inicial_de_una_replica(self):
        self.assertEqual(1, PARAMS["parameters"]["minReplicas"]["value"])
        self.assertEqual(1, PARAMS["parameters"]["maxReplicas"]["value"])

    def test_bicep_no_contiene_valores_de_secretos_reales(self):
        self.assertNotIn("Password=", BICEP)
        self.assertNotIn("AccountKey=", BICEP)
        self.assertNotIn("mongodb+srv://", BICEP)
        self.assertNotIn("CHANGEME", BICEP)


class ReplicaWorkflowTests(unittest.TestCase):
    def test_cd_no_cambia_el_escalado(self):
        deploy = WORKFLOW.split("  deploy-azure:", 1)[1]
        self.assertIn("previous_min=", deploy)
        self.assertIn("new_min=", deploy)
        self.assertIn("El despliegue modificó el escalado", deploy)
        self.assertNotIn("--min-replicas", deploy)
        self.assertNotIn("--max-replicas", deploy)

    def test_no_hay_terraform_ni_deploy_de_bicep(self):
        self.assertNotIn("terraform", WORKFLOW.lower())
        self.assertNotIn("az deployment group create", WORKFLOW)
        self.assertNotIn("az deployment group create", OBS)
        self.assertNotIn("az containerapp update --min-replicas", WORKFLOW)

    def test_el_runbook_no_se_ejecuta_desde_ci(self):
        for name in ("runbook", "habilitar-dos-replicas"):
            self.assertNotIn(name, WORKFLOW.lower())


class ReplicaRunbookTests(unittest.TestCase):
    def test_runbook_existe_y_no_se_ejecuta_solo(self):
        runbook = (ROOT / "infra" / "runbooks" / "habilitar-dos-replicas.ps1").read_text(
            encoding="utf-8")
        self.assertIn("ValidateSet('Check', 'Apply', 'Verify', 'Rollback')", runbook)
        self.assertIn("-ExecuteChange", runbook)
        self.assertIn("-BudgetApproved", runbook)
        self.assertIn("-CompatibilityApproved", runbook)
        self.assertIn("-AuthorizedBy", runbook)
        self.assertIn("minReplicas=2", runbook)
        self.assertIn("maxReplicas=2", runbook)
        self.assertIn("TimeoutMinutes", runbook)

    def test_runbook_no_imprime_secretos_ni_datos(self):
        runbook = (ROOT / "infra" / "runbooks" / "habilitar-dos-replicas.ps1").read_text(
            encoding="utf-8")
        for forbidden in (
            "containerapp secret list",
            "MongoDb__ConnectionString",
            "Jwt__SigningKey=",
            "listKeys",
            "connectionString",
        ):
            self.assertNotIn(forbidden, runbook)

    def test_runbook_exige_data_protection_antes_de_2_replicas(self):
        runbook = (ROOT / "infra" / "runbooks" / "habilitar-dos-replicas.ps1").read_text(
            encoding="utf-8")
        self.assertIn("data-protection-key-encryption-key", runbook)
        self.assertIn("DataProtection__KeyEncryptionKey", runbook)
        self.assertIn("no se habilita 2/2 sin Data Protection", runbook)

    def test_runbook_tiene_rollback_verificado(self):
        runbook = (ROOT / "infra" / "runbooks" / "habilitar-dos-replicas.ps1").read_text(
            encoding="utf-8")
        self.assertIn("Rollback de escalado", runbook)
        self.assertIn("post-rollback-state.json", runbook)
        self.assertIn("no se tocan datos ni imagen", runbook)

    def test_generador_data_protection_no_expone_el_secreto(self):
        script = (
            ROOT / "infra" / "runbooks" / "generar-data-protection-key.ps1"
        ).read_text(encoding="utf-8")
        self.assertIn("RandomNumberGenerator", script)
        self.assertIn("GetBytes(32)", script)
        self.assertIn("-CopyToClipboard", script)
        self.assertIn("Set-Clipboard -Value $null", script)
        for forbidden in (
            "Write-Output $key",
            "Set-Content",
            "Out-File",
            "az containerapp secret set",
            "containerapp_secret",
        ):
            self.assertNotIn(forbidden, script)

    def test_kql_valida_replicas_5xx_latencia_dependencias_y_sesiones(self):
        kql = (ROOT / "infra" / "runbooks" / "dos-replicas.kql").read_text(
            encoding="utf-8")
        for token in (
            "AppRoleInstance",
            "AppRequests",
            "AppDependencies",
            "ResultCode startswith \"5\"",
            "percentile(DurationMs, 95)",
            "/api/v1/auth/refresh",
            "/api/v1/auth/logout",
        ):
            self.assertIn(token, kql)


class ObservabilityBicepTests(unittest.TestCase):
    def test_incluye_alertas_de_5xx_latencia_dependencias_cpu_memoria_reinicios(self):
        for name in (
            "alert-unihome-http-5xx",
            "alert-unihome-latency-p95",
            "alert-unihome-dependency-failures",
            "alert-unihome-cpu-high",
            "alert-unihome-memory-high",
            "alert-unihome-restart",
            "alert-unihome-replicas-low",
            "alert-unihome-unhealthy-replicas",
        ):
            self.assertIn(name, OBS)

    def test_usa_el_workspace_y_la_app_existentes(self):
        self.assertIn("log-unihome-dev", OBS)
        self.assertIn("unihome-api", OBS)
        self.assertIn("Microsoft.OperationalInsights/workspaces@2023-09-01", OBS)
        self.assertIn("Microsoft.App/containerApps@2024-03-01", OBS)

    def test_action_group_requiere_correo_externo(self):
        self.assertIn("param alertEmail string", OBS)
        self.assertIn("emailReceivers", OBS)
        self.assertIn("useCommonAlertSchema: true", OBS)

    def test_no_crea_key_vault_ni_toca_secretos(self):
        self.assertNotIn("Microsoft.KeyVault", OBS)
        self.assertNotIn("secrets", OBS)
        self.assertNotIn("listKeys", OBS)

    def test_alertas_de_replicas_se_ajustan_a_dos(self):
        self.assertIn("param expectedReplicas int = 1", OBS)
        self.assertIn("metricName: 'Replicas'", OBS)
        # El runbook debe pasar expectedReplicas=2 después de H.
        self.assertIn("LessThan", OBS)

    def test_alertas_de_log_tienen_identidad_y_lectura_del_workspace(self):
        self.assertEqual(4, OBS.count("identity: {"))
        self.assertEqual(4, OBS.count("type: 'SystemAssigned'"))
        self.assertEqual(4, OBS.count("'Microsoft.Authorization/roleAssignments@2022-04-01'"))
        self.assertIn("73c42c96-874c-492b-b04d-ab87d138a893", OBS)
        self.assertEqual(4, OBS.count("roleDefinitionId: logAnalyticsReaderRoleId"))


if __name__ == "__main__":
    unittest.main()
