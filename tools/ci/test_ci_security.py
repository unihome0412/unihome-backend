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
    def test_container_scan_es_dependencia_obligatoria(self):
        self.assertIn("container-scan", DEPLOY_JOB_DEPENDENCIES)
        deploy = job_block("deploy-azure")
        self.assertIn("needs.container-scan.result == 'success'", deploy)

    def test_despliegue_usa_la_imagen_escaneada(self):
        deploy = job_block("deploy-azure")
        self.assertIn("name: ci-container-image", deploy)
        self.assertIn("docker load --input unihome-ci.tar", deploy)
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
        self.assertNotIn("supply_chain.py create", deploy)
        self.assertIn("supply_chain.py verify", deploy)

    def test_deploy_descarga_imagen_y_evidencia_certificada(self):
        deploy = job_block("deploy-azure")
        self.assertIn("name: ci-container-image", deploy)
        self.assertIn("name: trivy-container-scan", deploy)
        self.assertIn("certified-scan", deploy)

    def test_sbom_se_conserva_como_artefacto_descargable(self):
        block = job_block("container-scan")
        upload = block.split("Conservar evidencia", 1)[1]
        self.assertIn("name: trivy-container-scan", upload)
        self.assertIn("reports/", upload)
        self.assertIn("image-identity.json", upload)

    def test_scan_anota_y_verify_solo_valida(self):
        scan = job_block("container-scan")
        deploy = job_block("deploy-azure")

        self.assertIn("supply_chain.py scan", scan)
        self.assertNotIn("supply_chain.py verify", scan)
        self.assertIn("supply_chain.py verify", deploy)
        self.assertNotIn("supply_chain.py scan", deploy)
        self.assertIn("sbom.cdx.json.sha256", deploy)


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
