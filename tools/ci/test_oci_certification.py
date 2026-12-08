"""Contratos locales de certificación OCI y selección manual de controles."""
from __future__ import annotations

import re
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
WORKFLOWS = ROOT / ".github" / "workflows"
OCI = (WORKFLOWS / "oci-certification.yml").read_text(encoding="utf-8")
CI = (WORKFLOWS / "ci.yml").read_text(encoding="utf-8")


def job_block(text: str, name: str) -> str:
    start = text.index(f"  {name}:")
    match = re.search(r"\n  [a-z0-9-]+:\n", text[start + 1:])
    end = start + 1 + match.start() if match else len(text)
    return text[start:end]


class OciWorkflowContractTests(unittest.TestCase):
    def test_solo_workflow_dispatch_y_sin_pr_push(self):
        self.assertIn("workflow_dispatch:", OCI)
        self.assertNotIn("\n  pull_request:", OCI)
        self.assertNotIn("\n  push:", OCI)

    def test_inputs_exactos_y_confirmacion_humana(self):
        for token in (
            "source_run_id:",
            "source_run_attempt:",
            "expected_sha:",
            "confirm_publish:",
            "PUBLISH_OCI_${EXPECTED_SHA:0:12}",
            "[[ \"$EXPECTED_SHA\" =~ ^[0-9a-f]{40}$ ]]",
        ):
            self.assertIn(token, OCI)
        self.assertNotIn("--latest", OCI)

    def test_exige_run_manual_exitoso_del_mismo_sha(self):
        for token in (
            "workflow_dispatch",
            ".head_sha'",
            ".conclusion'",
            "Build, formato y pruebas (.NET 10)",
            "Contract Test (OpenAPI)",
            "Docker Build (sin push ni Azure)",
            "Container Scan (Trivy)",
            "Semgrep SAST",
            "Gitleaks - historial completo",
        ):
            self.assertIn(token, OCI)

    def test_guard_valida_workflow_repositorio_rama_y_attempt(self):
        guard = job_block(OCI, "guard")
        for token in (
            "'.path'",
            '= ".github/workflows/ci.yml"',
            "'.head_branch'",
            '= "main"',
            "'.repository.full_name'",
            "'.run_attempt'",
            "SOURCE_RUN_ATTEMPT",
        ):
            self.assertIn(token, guard)

    def test_certificacion_verifica_evidencia_con_source_run_y_firma_con_certification_run(self):
        certify = job_block(OCI, "certify")
        verify_step = certify.split(
            "Verificar SHA, pruebas, contratos e identidad", 1)[1].split(
            "Autenticar con OIDC", 1)[0]
        self.assertIn("SOURCE_RUN_ID: ${{ inputs.source_run_id }}", verify_step)
        self.assertIn(
            "SOURCE_RUN_ATTEMPT: ${{ inputs.source_run_attempt }}", verify_step)
        self.assertIn("SOURCE_SHA: ${{ inputs.expected_sha }}", verify_step)
        self.assertIn("supply_chain.py verify", verify_step)
        self.assertIn('identity["run_id"] == source_run_id', verify_step)

        signing = certify.split("Firmar y atestar", 1)[1].split(
            "Verificar firma", 1)[0]
        self.assertIn("--commit \"$SOURCE_SHA\"", signing)
        self.assertIn("--run-id \"$CERTIFICATION_RUN_ID\"", signing)
        self.assertNotIn('--run-id "$GITHUB_RUN_ID"', signing)

        verification = certify.split("Verificar firma, identidad OIDC", 1)[1]
        self.assertIn("--commit \"$SOURCE_SHA\"", verification)
        self.assertIn("--run-id \"$CERTIFICATION_RUN_ID\"", verification)
        self.assertNotIn('--run-id "$GITHUB_RUN_ID"', verification)

    def test_exige_artefactos_y_verifica_trx(self):
        for token in (
            "ci-container-image",
            "trivy-container-scan",
            "test-results",
            "openapi-contract-tests",
            "len(unit_integration) >= 2000",
            "len(contract_results) == 66",
            "supply_chain.py verify",
        ):
            self.assertIn(token, OCI)

    def test_no_modifica_container_apps(self):
        for forbidden in (
            "az containerapp",
            "az deployment group create",
            "az containerapp revision restart",
        ):
            self.assertNotIn(forbidden, OCI)

    def test_publica_antes_de_firmar_y_firma_el_digest(self):
        push = OCI.index("docker push")
        sign = OCI.index("cosign sign --yes")
        attest = OCI.index("cosign attest --yes --type slsaprovenance")
        verify = OCI.index("cosign verify \\")
        self.assertLess(push, sign)
        self.assertLess(sign, attest)
        self.assertLess(attest, verify)
        self.assertIn("IMAGE_DIGEST", OCI)
        self.assertIn("image_signing.py verify", OCI)

    def test_identidad_oidc_y_workflow_ref_exactos(self):
        self.assertIn("id-token: write", OCI)
        self.assertIn('CERTIFICATE_IDENTITY="https://github.com/${GITHUB_WORKFLOW_REF}"', OCI)
        self.assertIn("OIDC_ISSUER='https://token.actions.githubusercontent.com'", OCI)
        self.assertIn("--workflow-ref \"$GITHUB_WORKFLOW_REF\"", OCI)

    def test_publicacion_solo_desde_main_con_entorno_protegido(self):
        self.assertIn("github.ref == 'refs/heads/main'", OCI)
        self.assertIn("environment: azure-dev", OCI)
        self.assertNotIn("continue-on-error", OCI)

    def test_guard_no_publica_ni_usa_oidc(self):
        guard = job_block(OCI, "guard")
        self.assertNotIn("id-token: write", guard)
        self.assertNotIn("docker push", guard)
        self.assertNotIn("cosign", guard)

    def test_publica_por_tag_sha_y_verifica_digest_remoto(self):
        self.assertIn(":sha-${EXPECTED_SHA}", OCI)
        self.assertIn("az acr repository show", OCI)
        self.assertIn('remote_digest" = "$image_digest', OCI)
        self.assertIn("@${image_digest}", OCI)


class ManualControlsTests(unittest.TestCase):
    def test_input_manual_controls_existe(self):
        self.assertIn("manual_controls:", CI)
        self.assertIn("mongo,mutation,zap,restler,cloudinary", CI)
        self.assertIn('MANUAL_CONTROLS: ${{ inputs.manual_controls }}', CI)

    def test_valida_tokens_y_rechaza_desconocidos(self):
        detect = job_block(CI, "detect-changes")
        self.assertIn("Control manual no permitido", detect)
        self.assertIn("mongo|mutation|zap|restler|cloudinary", detect)
        self.assertIn('controls" = "none"', detect)

    def test_cada_job_manual_respeta_seleccion_explicita(self):
        for token, job in (
            ("mongo", "mongo-db-test"),
            ("mutation", "mutation-test"),
            ("cloudinary", "cloudinary-integration"),
            ("zap", "dast-zap"),
            ("restler", "restler-fuzzing"),
        ):
            block = job_block(CI, job)
            self.assertIn(f"contains(inputs.manual_controls, '{token}')", block)
            self.assertIn("inputs.manual_controls == ''", block)

    def test_promocion_sin_firma_falla_cerrado(self):
        deploy = job_block(CI, "deploy-azure")
        self.assertIn("vars.UNIHOME_ENABLE_COSIGN == 'true'", deploy)
        self.assertIn("cosign verify", deploy)
        self.assertNotIn("Registrar que la firma OCI no está habilitada", deploy)
        self.assertNotIn("sin firma keyless", deploy)


class CdConsumesCertificationTests(unittest.TestCase):
    def test_cd_no_reconstruye_publica_ni_firma(self):
        deploy = job_block(CI, "deploy-azure")
        for forbidden in (
            "docker build",
            "docker push",
            "cosign sign",
            "cosign attest",
            "supply_chain.py create",
        ):
            self.assertNotIn(forbidden, deploy)
        for required in (
            "oci-certification-evidence",
            "CERTIFICATION_RUN_ID",
            "CERTIFIED_SHA",
            "CERTIFIED_DIGEST",
            "certified/image-identity.json",
            "fetch-depth: 0",
            "Autenticar lectura de ACR",
            'az acr login --name "$AZURE_ACR_NAME"',
            "cosign verify",
            "cosign verify-attestation",
            "image_signing.py verify",
            "az acr manifest show-metadata",
            "az containerapp update",
        ):
            self.assertIn(required, deploy)

    def test_promocion_distingue_run_de_promocion_del_run_certificado(self):
        deploy = job_block(CI, "deploy-azure")
        self.assertIn("PROMOTION_RUN_ID: ${{ github.run_id }}", deploy)
        self.assertIn(
            '--revision-suffix "sha-${PROMOTION_RUN_ID}-${GITHUB_RUN_ATTEMPT}"',
            deploy,
        )
        self.assertIn(
            '--revision-suffix "rb-${PROMOTION_RUN_ID}-${GITHUB_RUN_ATTEMPT}"',
            deploy,
        )
        self.assertIn('--run-id "$CERTIFICATION_RUN_ID"', deploy)

    def test_cd_exige_confirmacion_y_sha_certificado(self):
        deploy = job_block(CI, "deploy-azure")
        self.assertIn("inputs.certified_sha != ''", deploy)
        self.assertIn("inputs.certified_digest != ''", deploy)
        self.assertIn("inputs.certification_run_id != ''", deploy)
        self.assertIn("inputs.confirm_promote != ''", deploy)
        self.assertIn("PROMOTE_${CERTIFIED_SHA:0:12}", deploy)
        self.assertIn("git merge-base --is-ancestor", deploy)
        self.assertIn("github.repository == 'unihome0412/unihome-backend'", deploy)
        self.assertNotIn("needs.detect-changes.outputs.code", deploy)


if __name__ == "__main__":
    unittest.main()
