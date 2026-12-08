"""Invariantes de CI/CD de seguridad que no deben relajarse.

Son pruebas estáticas del workflow y del guard de despliegue. No ejecutan
GitHub Actions ni Docker; fijan las condiciones que un cambio futuro no debe
perder.
"""
import re
import unittest
from pathlib import Path

from azure_cd_guard import DEPLOY_JOB_DEPENDENCIES


WORKFLOW = Path(__file__).resolve().parents[2] / ".github" / "workflows" / "ci.yml"
TEXT = WORKFLOW.read_text(encoding="utf-8")
OCI_WORKFLOW = Path(__file__).resolve().parents[2] / ".github" / "workflows" / "oci-certification.yml"
OCI_TEXT = OCI_WORKFLOW.read_text(encoding="utf-8")


def job_block(name):
    start = TEXT.index(f"  {name}:")
    match = re.search(r"\n  [a-z0-9-]+:\n", TEXT[start + 1:])
    end = start + 1 + match.start() if match else len(TEXT)
    return TEXT[start:end]


class SemgrepWorkflowTests(unittest.TestCase):
    def test_version_de_semgrep_fijada(self):
        block = job_block("semgrep-sast")
        self.assertIn("SEMGREP_VERSION: 1.188.0", block)
        self.assertIn('"semgrep==${SEMGREP_VERSION}"', block)

    def test_configuracion_csharp_y_fallo_por_hallazgos(self):
        block = job_block("semgrep-sast")
        self.assertIn("--config p/csharp", block)
        self.assertIn("--error", block)
        self.assertIn("src 2>&1 | tee reports/semgrep.log", block)

    def test_gate_usa_rutas_fijas_y_no_acepta_paths_por_cli(self):
        block = job_block("semgrep-sast")
        self.assertIn("python3 tools/ci/semgrep_guard.py", block)
        for forbidden in (
            "--report", "--log", "--scan-root", "--repo-root",
            "--partial-allowlist",
        ):
            self.assertNotIn(forbidden, block)

    def test_fixture_inseguro_y_seguro(self):
        block = job_block("semgrep-sast")
        self.assertIn("BinaryFormatterFixture.cs.txt", block)
        self.assertIn("JsonSerializerFixture.cs.txt", block)
        self.assertIn("binaryformatter", block)
        self.assertIn(".results | length == 0", block)

    def test_evidencia_incluye_json_y_log(self):
        block = job_block("semgrep-sast")
        self.assertIn("reports/semgrep.json", block)
        self.assertIn("reports/semgrep.log", block)

    def test_guard_no_reintroduce_entrada_de_rutas_por_cli(self):
        guard = (
            Path(__file__).resolve().parent / "semgrep_guard.py"
        ).read_text(encoding="utf-8")
        self.assertNotIn("argparse", guard)
        self.assertNotIn("args.report", guard)
        self.assertNotIn("args.log", guard)
        self.assertNotIn("args.partial_allowlist", guard)
        self.assertIn("ALLOWED_READS", guard)
        self.assertIn("trusted_repo_root", guard)


class TrivyWorkflowTests(unittest.TestCase):
    def test_descarga_https_forzado(self):
        block = job_block("container-scan")
        curl = re.search(r"curl[^\n]*trivy\.tar\.gz", block)
        self.assertIsNotNone(curl)
        self.assertIn("--proto '=https'", curl.group(0))
        self.assertIn("--proto-redir '=https'", curl.group(0))

    def test_escanea_la_imagen_final_del_build(self):
        block = job_block("container-scan")
        self.assertIn("name: ci-container-image", block)
        self.assertIn("--input unihome-ci.tar", block)
        self.assertIn("--format json --output reports/trivy.json", block)
        self.assertIn("--format table --output reports/trivy.txt", block)

    def test_gate_bloquea_critical_high_corregibles(self):
        block = job_block("container-scan")
        self.assertIn("--severity CRITICAL,HIGH", block)
        self.assertIn("--ignore-unfixed", block)
        self.assertIn("--exit-code 1", block)

    def test_reporte_completo_no_oculta_sin_correccion(self):
        block = job_block("container-scan")
        report = block.split("Reporte completo", 1)[1].split("Bloquear", 1)[0]
        self.assertNotIn("--ignore-unfixed", report)
        self.assertNotIn("--severity", report)

    def test_identifica_la_imagen_escaneada(self):
        block = job_block("container-scan")
        self.assertIn("Identificar la imagen escaneada", block)
        self.assertIn('test "$(jq -r \'.ArtifactName\' reports/trivy.json)" = "unihome-ci.tar"', block)
        self.assertIn(".Metadata.ImageID", block)

    def test_artefacto_de_evidencia(self):
        block = job_block("container-scan")
        self.assertIn("name: trivy-container-scan", block)
        self.assertIn("path: |", block)
        self.assertIn("reports/", block)
        self.assertIn("image-identity.json", block)
        self.assertIn("if-no-files-found: error", block)

    def test_genera_sbom_cyclonedx_de_la_misma_imagen(self):
        block = job_block("container-scan")
        self.assertIn("--format cyclonedx", block)
        self.assertIn("reports/sbom.cdx.json", block)
        self.assertIn("python3 tools/ci/supply_chain.py scan", block)
        self.assertIn("reports/sbom.cdx.json.sha256", block)

    def test_verifica_identidad_antes_de_escanear(self):
        block = job_block("container-scan")
        self.assertIn("python3 tools/ci/supply_chain.py identity", block)
        self.assertLess(
            block.index("supply_chain.py identity"),
            block.index("Reporte completo"),
        )

    def test_dockle_se_descarga_con_checksum_verificado(self):
        block = job_block("container-lint")
        self.assertIn("DOCKLE_VERSION: 0.4.15", block)
        self.assertIn(
            "DOCKLE_SHA256: 8bfc9183d1d3d67800edb45bea4bb63ddf1d28bec5f89944075a07007d79caad",
            block)
        self.assertIn('echo "${DOCKLE_SHA256}  dockle.tar.gz" | sha256sum -c -', block)
        self.assertIn("python3 tools/ci/supply_chain.py identity", block)

    def test_error_operativo_no_es_pass(self):
        block = job_block("container-scan")
        self.assertIn("set -euo pipefail", block)
        self.assertNotIn("|| true", block)
        self.assertNotIn("continue-on-error", TEXT)


class DeployWorkflowTests(unittest.TestCase):
    def test_deploy_solo_depende_de_detect_changes(self):
        self.assertEqual(("detect-changes",), DEPLOY_JOB_DEPENDENCIES)
        deploy = job_block("deploy-azure")
        self.assertIn("needs: [detect-changes]", deploy)
        self.assertNotIn("needs.container-scan.result", deploy)
        self.assertNotIn("needs.build-test.result", deploy)

    def test_deploy_consume_certificacion_no_imagen_ci(self):
        deploy = job_block("deploy-azure")
        self.assertIn("oci-certification-evidence", deploy)
        self.assertIn("CERTIFICATION_RUN_ID", deploy)
        self.assertIn("certified/image-identity.json", deploy)
        self.assertNotIn("name: ci-container-image", deploy)
        self.assertNotIn("docker load", deploy)
        self.assertNotIn("docker build", deploy)


class ContainerCheckoutTests(unittest.TestCase):
    CHECKOUT = "actions/checkout@11d5960a326750d5838078e36cf38b85af677262"

    def _assert_checkout_before_download(self, job):
        block = job_block(job)
        checkout = block.index("Checkout del commit certificado")
        download = block.index("Descargar imagen construida")
        verify = block.index("Verificar identidad del artefacto")

        self.assertLess(checkout, download)
        self.assertLess(download, verify)
        self.assertIn(self.CHECKOUT, block)
        self.assertIn("ref: ${{ github.sha }}", block)
        self.assertIn("persist-credentials: false", block)

    def test_dockle_hace_checkout_antes_de_descargar_y_verificar(self):
        self._assert_checkout_before_download("container-lint")
        block = job_block("container-lint")
        self.assertLess(
            block.index("Verificar identidad del artefacto"),
            block.index("Cargar y auditar imagen"),
        )

    def test_trivy_hace_checkout_antes_de_descargar_verificar_y_escanear(self):
        self._assert_checkout_before_download("container-scan")
        block = job_block("container-scan")
        self.assertLess(
            block.index("Verificar identidad del artefacto"),
            block.index("Instalar Trivy fijado por checksum"),
        )
        self.assertLess(
            block.index("Instalar Trivy fijado por checksum"),
            block.index("Reporte completo"),
        )
        self.assertLess(
            block.index("Reporte completo"),
            block.index("Generar SBOM CycloneDX"),
        )


class SupplyChainWorkflowTests(unittest.TestCase):
    def test_la_imagen_se_construye_una_sola_vez_en_el_run(self):
        self.assertEqual(TEXT.count("docker build"), 1)
        docker_build = job_block("docker-build")
        self.assertIn("docker build", docker_build)

    def test_el_deploy_no_reconstruye_ni_reemite_identidad(self):
        deploy = job_block("deploy-azure")
        self.assertNotIn("docker build", deploy)
        self.assertNotIn("docker push", deploy)
        self.assertNotIn("supply_chain.py create", deploy)
        self.assertIn("image_signing.py verify", deploy)

    def test_deploy_descarga_evidencia_de_certificacion(self):
        deploy = job_block("deploy-azure")
        self.assertIn("oci-certification-evidence", deploy)
        self.assertIn("certified/reports/trivy.json", deploy)
        self.assertIn("certified/reports/sbom.cdx.json", deploy)

    def test_sbom_se_conserva_como_artefacto_descargable(self):
        block = job_block("container-scan")
        upload = block.split("Conservar evidencia", 1)[1]
        self.assertIn("name: trivy-container-scan", upload)
        self.assertIn("reports/", upload)
        self.assertIn("image-identity.json", upload)

    def test_ci_productor_conserva_la_verificacion_del_mismo_run(self):
        for token in ("SOURCE_RUN_ID", "SOURCE_SHA", "SOURCE_RUN_ATTEMPT"):
            self.assertNotIn(token, TEXT)

    def test_scan_anota_y_verify_solo_valida(self):
        scan = job_block("container-scan")
        deploy = job_block("deploy-azure")

        self.assertIn("supply_chain.py scan", scan)
        self.assertNotIn("supply_chain.py verify", scan)
        self.assertNotIn("supply_chain.py scan", deploy)
        self.assertNotIn("supply_chain.py verify", deploy)
        self.assertIn("image_signing.py verify", deploy)
        self.assertIn("cosign-sbom.json", deploy)


class ImageSigningWorkflowTests(unittest.TestCase):
    def test_firma_gated_por_variable_explicita(self):
        self.assertIn("confirm_publish", OCI_TEXT)
        self.assertIn("environment: azure-dev", OCI_TEXT)
        self.assertIn("vars.UNIHOME_ENABLE_COSIGN", job_block("deploy-azure"))
        self.assertIn("cosign sign --yes", OCI_TEXT)
        self.assertIn("cosign attest --yes --type slsaprovenance", OCI_TEXT)
        self.assertIn("cosign attest --yes --type cyclonedx", OCI_TEXT)

    def test_cosign_instalado_con_accion_fijada(self):
        self.assertIn(
            "sigstore/cosign-installer@881c63bd87e38389154debd8331404ce7ca8a3ab",
            OCI_TEXT,
        )
        self.assertIn("cosign-release: ${{ env.COSIGN_VERSION }}", OCI_TEXT)
        self.assertIn("COSIGN_VERSION: v2.6.6", OCI_TEXT)

    def test_verificacion_antes_de_actualizar_container_app(self):
        deploy = job_block("deploy-azure")
        verify = deploy.index("Verificar firma, atestaciones e identidad")
        update = deploy.index("az containerapp update")
        self.assertLess(verify, update)

    def test_deploy_tiene_historial_completo_y_lectura_acr(self):
        deploy = job_block("deploy-azure")
        self.assertIn("fetch-depth: 0", deploy)
        self.assertIn("Autenticar lectura de ACR", deploy)
        self.assertIn('az acr login --name "$AZURE_ACR_NAME"', deploy)
        self.assertLess(
            deploy.index("Autenticar lectura de ACR"),
            deploy.index("cosign verify"),
        )
        self.assertLess(
            deploy.index("cosign verify"),
            deploy.index("az containerapp update"),
        )

    def test_identidad_y_emisor_oidc_exactos(self):
        self.assertIn(
            "CERTIFICATE_IDENTITY='https://github.com/unihome0412/unihome-backend/.github/workflows/oci-certification.yml@refs/heads/main'",
            job_block("deploy-azure"),
        )
        self.assertIn("OIDC_ISSUER='https://token.actions.githubusercontent.com'", job_block("deploy-azure"))
        self.assertIn("--certificate-identity", job_block("deploy-azure"))
        self.assertIn("--certificate-oidc-issuer", job_block("deploy-azure"))

    def test_sbom_verificado_contra_el_certificado(self):
        deploy = job_block("deploy-azure")
        self.assertIn("--type cyclonedx", deploy)
        self.assertIn("image_signing.py verify", deploy)
        self.assertIn("cosign-sbom.json", deploy)

    def test_no_hay_claves_privadas_ni_firma_simulada(self):
        for text in (OCI_TEXT, job_block("deploy-azure")):
            self.assertNotIn("COSIGN_PRIVATE_KEY", text)
            self.assertNotIn("cosign.key", text)
            self.assertNotIn("continue-on-error", text)
            self.assertIn("keyless", text.lower())


class WorkflowDeploymentSeparationTests(unittest.TestCase):
    def test_pr_y_push_no_pueden_desplegar(self):
        deploy = job_block("deploy-azure")
        self.assertIn("github.event_name == 'workflow_dispatch'", deploy)
        self.assertIn("github.ref == 'refs/heads/main'", deploy)
        self.assertIn("inputs.deploy_to_azure == true", deploy)
        self.assertIn("vars.UNIHOME_ENABLE_AZURE_CD == 'true'", deploy)
        self.assertIn("environment: azure-dev", deploy)

    def test_solo_el_deploy_autorizado_modifica_container_apps(self):
        workflows = Path(__file__).resolve().parents[2] / ".github" / "workflows"
        for path in workflows.glob("*.yml"):
            text = path.read_text(encoding="utf-8")
            if path.name == "ci.yml":
                continue
            for command in (
                "az containerapp update",
                "az containerapp revision restart",
                "az containerapp ingress",
                "az deployment group create",
            ):
                self.assertNotIn(command, text, msg=f"{path.name} contiene {command}")

    def test_ci_jobs_no_modifican_container_apps(self):
        before_deploy = TEXT.split("  deploy-azure:", 1)[0]
        self.assertNotIn("az containerapp update", before_deploy)
        self.assertNotIn("az containerapp revision restart", before_deploy)
        self.assertNotIn("az deployment group create", before_deploy)
        self.assertNotIn("docker push", before_deploy)

    def test_drift_workflow_no_restaura(self):
        drift = (
            Path(__file__).resolve().parents[2]
            / ".github"
            / "workflows"
            / "production-drift.yml"
        ).read_text(encoding="utf-8")
        for command in (
            "az containerapp update",
            "az containerapp revision restart",
            "az deployment group create",
            "az acr import",
        ):
            self.assertNotIn(command, drift)


class OcrWorkflowTests(unittest.TestCase):
    def setUp(self):
        self.ocr = (
            Path(__file__).resolve().parents[2]
            / ".github"
            / "workflows"
            / "ocr-documental.yml"
        ).read_text(encoding="utf-8")

    def test_instala_tesseract_poppler_y_modelos_reales(self):
        for package in ("tesseract-ocr", "tesseract-ocr-eng", "tesseract-ocr-spa", "poppler-utils"):
            self.assertIn(package, self.ocr)
        self.assertIn("command -v tesseract", self.ocr)
        self.assertIn("command -v pdftoppm", self.ocr)
        self.assertIn("tesseract --list-langs | grep -qx 'spa'", self.ocr)

    def test_timeout_ocr_no_se_omite_silenciosamente(self):
        self.assertIn("TimeoutOcrEnUnix_MataElProcesoYNoDejaTemporales", self.ocr)
        self.assertIn("real-ocr-timeout.trx", self.ocr)
        self.assertIn("if executed != 1 or skipped != 0 or failed != 0", self.ocr)
        self.assertIn("El TRX no corresponde a la prueba de timeout OCR esperada.", self.ocr)
        self.assertIn("UnitTestResult", self.ocr)
        self.assertNotIn('find(".//Counters")', self.ocr)
        self.assertEqual(self.ocr.count('root.find(f".//{ns}Counters")'), 2)
        self.assertIn("no está en el SHA integrado", self.ocr)
        self.assertIn("exit 1", self.ocr)

    def test_publica_evidencia_con_el_pin_correcto_de_upload_artifact(self):
        self.assertIn(
            "actions/upload-artifact@ea165f8d65b6e75b540449e92b4886f43607fa02",
            self.ocr,
        )
        self.assertNotIn(
            "actions/upload-artifact@d3f86a106a0bac45b974a628896c90dbdf5c8093",
            self.ocr,
        )

    def test_checkout_exige_sha_exacto(self):
        self.assertIn("SHA exacto de 40 hex a verificar", self.ocr)
        self.assertIn("[[ \"$REF\" =~ ^[0-9a-f]{40}$ ]]", self.ocr)
        self.assertIn('test "$(git rev-parse HEAD)" = "$REF"', self.ocr)
        self.assertIn("group: ocr-documental-${{ inputs.ref }}", self.ocr)


class ManualControlsGateWorkflowTests(unittest.TestCase):
    def test_gates_reciben_seleccion_manual_explicita(self):
        for job in ("pr-quality-gate", "hardening-report"):
            block = job_block(job)
            self.assertIn(
                "MANUAL_CONTROLS: ${{ inputs.manual_controls }}", block)
            self.assertIn(
                "RUN_MONGO_ONLY: ${{ github.event.inputs.run_mongo_only }}", block)
            self.assertIn("tools/ci/hardening.py", block)

    def test_ningun_cambio_habilita_despliegue(self):
        deploy = job_block("deploy-azure")
        self.assertIn("inputs.deploy_to_azure == true", deploy)
        self.assertIn("vars.UNIHOME_ENABLE_AZURE_CD == 'true'", deploy)
        self.assertNotIn("manual_controls", deploy)


class CurlWorkflowTests(unittest.TestCase):
    def test_todas_las_descargas_con_redirect_fuerzan_https(self):
        for line in TEXT.splitlines():
            if "curl" in line and re.search(r"\s-[a-zA-Z]*L", line):
                self.assertIn(
                    "--proto-redir '=https'", line,
                    msg=f"descarga con -L sin proto-redir: {line.strip()}",
                )


if __name__ == "__main__":
    unittest.main()
