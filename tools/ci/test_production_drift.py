"""Pruebas de deteccion de drift productivo, sin Azure ni GitHub."""
from __future__ import annotations

import os
import tempfile
import unittest
from pathlib import Path

from production_drift import (
    DRIFT,
    MATCH,
    UNCERTIFIED_TAG,
    DriftError,
    classify,
    image_is_digest,
    main,
    parse_evidence,
)

DIGEST = "sha256:" + "a" * 64
OTHER = "sha256:" + "b" * 64
EVIDENCE = f"""image=acrunihomedev.azurecr.io/unihome-api:4638379
image_digest={DIGEST}
image_reference=acrunihomedev.azurecr.io/unihome-api@{DIGEST}
previous_revision=unihome-api--doc-diag-20261205
new_revision=unihome-api--sha-47618312887-1
health_fqdn=unihome-api--sha-47618312887-1.example
result=success
"""


class EvidenceTests(unittest.TestCase):
    def test_parsea_evidencia_certificada(self):
        values = parse_evidence(EVIDENCE)
        self.assertEqual(DIGEST, values["image_digest"])
        self.assertEqual("success", values["result"])

    def test_evidencia_incompleta_falla(self):
        with self.assertRaises(DriftError):
            parse_evidence("image_digest=" + DIGEST + "\nresult=success\n")

    def test_deploy_fallido_no_es_evidencia(self):
        with self.assertRaises(DriftError):
            parse_evidence(EVIDENCE.replace("result=success", "result=failure"))

    def test_digest_invalido_falla(self):
        with self.assertRaises(DriftError):
            parse_evidence(EVIDENCE.replace(DIGEST, "sha256:1234"))


class ClassifyTests(unittest.TestCase):
    def _expected(self):
        return parse_evidence(EVIDENCE)

    def test_digest_mismo_y_referencia_inmutable_es_match(self):
        result = classify(
            expected=self._expected(),
            actual_image=f"acrunihomedev.azurecr.io/unihome-api@{DIGEST}",
            actual_digest=DIGEST,
        )
        self.assertEqual(MATCH, result["status"])
        self.assertTrue(result["actual_reference_is_digest"])

    def test_tag_con_mismo_digest_es_no_certificado(self):
        result = classify(
            expected=self._expected(),
            actual_image="acrunihomedev.azurecr.io/unihome-api:0f141185",
            actual_digest=DIGEST,
        )
        self.assertEqual(UNCERTIFIED_TAG, result["status"])
        self.assertTrue(result["same_digest"])

    def test_digest_distinto_es_drift(self):
        result = classify(
            expected=self._expected(),
            actual_image=f"acrunihomedev.azurecr.io/unihome-api@{OTHER}",
            actual_digest=OTHER,
        )
        self.assertEqual(DRIFT, result["status"])
        self.assertFalse(result["same_digest"])

    def test_tag_con_digest_distinto_es_drift(self):
        result = classify(
            expected=self._expected(),
            actual_image="acrunihomedev.azurecr.io/unihome-api:0f141185",
            actual_digest=OTHER,
        )
        self.assertEqual(DRIFT, result["status"])

    def test_imagen_vacia_falla(self):
        with self.assertRaises(DriftError):
            classify(expected=self._expected(), actual_image="", actual_digest=DIGEST)

    def test_digest_real_invalido_falla(self):
        with self.assertRaises(DriftError):
            classify(
                expected=self._expected(),
                actual_image="acrunihomedev.azurecr.io/unihome-api@sha256:1234",
                actual_digest="sha256:1234",
            )

    def test_referencia_digest(self):
        self.assertTrue(image_is_digest(f"repo@{DIGEST}"))
        self.assertFalse(image_is_digest("repo:tag"))


class WorkflowTests(unittest.TestCase):
    def test_workflow_es_manual_y_solo_lectura(self):
        path = (
            Path(__file__).resolve().parents[2]
            / ".github"
            / "workflows"
            / "production-drift.yml"
        )
        text = path.read_text(encoding="utf-8")
        self.assertIn("workflow_dispatch:", text)
        self.assertIn("actions: read", text)
        self.assertIn("id-token: write", text)
        self.assertIn("azure-cd-evidence", text)
        self.assertIn("production_drift.py", text)
        self.assertIn("environment: azure-dev", text)
        self.assertNotIn("--expected-evidence", text)
        for forbidden in (
            "az containerapp update",
            "az containerapp revision restart",
            "az containerapp ingress",
            "az acr import",
            "az acr delete",
            "az deployment group create",
        ):
            self.assertNotIn(forbidden, text)


class CliTests(unittest.TestCase):
    def _write(self, root: Path, text: str = EVIDENCE) -> Path:
        certified = root / "certified"
        certified.mkdir(parents=True)
        path = certified / "azure-deploy-summary.txt"
        path.write_text(text, encoding="utf-8")
        return path

    def test_match_sale_cero(self):
        with tempfile.TemporaryDirectory() as directory:
            path = self._write(Path(directory))
            code = main(
                ["--actual-image", f"repo@{DIGEST}", "--actual-digest", DIGEST],
                evidence_base=Path(directory),
            )
        self.assertEqual(0, code)

    def test_cli_usa_la_ruta_fija_del_artefacto_certificado(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            self._write(root)
            previous = Path.cwd()
            try:
                os.chdir(root)
                code = main([
                    "--actual-image", f"repo@{DIGEST}",
                    "--actual-digest", DIGEST,
                ])
            finally:
                os.chdir(previous)
        self.assertEqual(0, code)

    def test_drift_sale_uno(self):
        with tempfile.TemporaryDirectory() as directory:
            path = self._write(Path(directory))
            code = main(
                ["--actual-image", f"repo@{OTHER}", "--actual-digest", OTHER],
                evidence_base=Path(directory),
            )
        self.assertEqual(1, code)

    def test_tag_sale_uno(self):
        with tempfile.TemporaryDirectory() as directory:
            path = self._write(Path(directory))
            code = main(
                ["--actual-image", "repo:tag", "--actual-digest", DIGEST],
                evidence_base=Path(directory),
            )
        self.assertEqual(1, code)

    def test_evidencia_ausente_sale_dos(self):
        with tempfile.TemporaryDirectory() as directory:
            code = main(
                ["--actual-image", f"repo@{DIGEST}", "--actual-digest", DIGEST],
                evidence_base=Path(directory),
            )
        self.assertEqual(2, code)


if __name__ == "__main__":
    unittest.main()
