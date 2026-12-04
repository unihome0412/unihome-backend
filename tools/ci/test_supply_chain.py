"""Pruebas de identidad verificable de imagen y SBOM (sin Docker ni red)."""
from __future__ import annotations

import hashlib
import json
import os
import tempfile
import unittest
from pathlib import Path
from unittest import mock

import supply_chain

COMMIT = "a" * 40
OTHER_COMMIT = "b" * 40
DIGEST_A = "sha256:" + "1" * 64
DIGEST_B = "sha256:" + "2" * 64


def _identity(**overrides):
    values = {
        "tag": "unihome-ci:" + COMMIT[:12],
        "image_id": DIGEST_A,
        "tar_sha256": "3" * 64,
        "commit": COMMIT,
        "run_id": "123456",
        "run_attempt": "1",
        "repository": "unihome0412/unihome-backend",
    }
    values.update(overrides)
    return supply_chain.build_identity(**values)


class IdentityTests(unittest.TestCase):
    def test_identidad_valida_incluye_commit_run_y_hash(self):
        identity = _identity()

        self.assertEqual(COMMIT, identity["commit"])
        self.assertEqual("123456", identity["run_id"])
        self.assertEqual("3" * 64, identity["tar_sha256"])
        self.assertEqual(1, identity["schema_version"])

    def test_rechaza_image_id_sha_commit_run_o_tag_invalidos(self):
        invalid = (
            {"image_id": "sha256:abc"},
            {"tar_sha256": "xyz"},
            {"commit": "corto"},
            {"run_id": "run-1"},
            {"run_attempt": ""},
            {"tag": ""},
        )
        for case in invalid:
            with self.subTest(case=case):
                with self.assertRaises(supply_chain.SupplyChainError):
                    _identity(**case)

    def test_verifica_hash_del_tar_y_commit_esperado(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            tar = root / "unihome-ci.tar"
            tar.write_bytes(b"imagen certificada")
            tar_hash = hashlib.sha256(tar.read_bytes()).hexdigest()
            identity = _identity(tar_sha256=tar_hash)

            supply_chain.verify_identity(
                identity, tar_path=tar, expected_commit=COMMIT)

            tar.write_bytes(b"imagen sustituida")
            with self.assertRaisesRegex(
                    supply_chain.SupplyChainError, "no coincide"):
                supply_chain.verify_identity(
                    identity, tar_path=tar, expected_commit=COMMIT)

    def test_rechaza_identidad_de_otro_commit(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            tar = root / "unihome-ci.tar"
            tar.write_bytes(b"imagen")
            identity = _identity(tar_sha256=hashlib.sha256(b"imagen").hexdigest())

            with self.assertRaisesRegex(
                    supply_chain.SupplyChainError, "otro commit"):
                supply_chain.verify_identity(
                    identity, tar_path=tar, expected_commit=OTHER_COMMIT)


class ScanIdentityTests(unittest.TestCase):
    def setUp(self):
        self._tmp = tempfile.TemporaryDirectory()
        self.root = Path(self._tmp.name)
        self.identity = _identity()
        self.trivy = self.root / "trivy.json"
        self.sbom = self.root / "sbom.cdx.json"
        self._write_reports()

    def tearDown(self):
        self._tmp.cleanup()

    def _write_reports(self, *, image_id=DIGEST_A, artifact="unihome-ci.tar",
                       tags=None, components=None):
        report = {
            "ArtifactName": artifact,
            "Metadata": {
                "ImageID": image_id,
                "RepoTags": tags if tags is not None else [self.identity["tag"]],
            },
        }
        self.trivy.write_text(json.dumps(report), encoding="utf-8")
        sbom = {
            "bomFormat": "CycloneDX",
            "specVersion": "1.5",
            "components": (
                components
                if components is not None
                else [{"type": "library", "name": "dotnet"}]
            ),
        }
        self.sbom.write_text(json.dumps(sbom), encoding="utf-8")

    def _verify(self):
        return supply_chain.verify_scan(
            self.identity,
            trivy_path=self.trivy,
            sbom_path=self.sbom,
            expected_artifact="unihome-ci.tar",
        )

    def test_acepta_reporte_del_mismo_artefacto_e_imagen(self):
        self.assertIn("components", self._verify())

    def test_rechaza_artefacto_escaneado_distinto(self):
        self._write_reports(artifact="otra-imagen.tar")
        with self.assertRaisesRegex(
                supply_chain.SupplyChainError, "artefacto distinto"):
            self._verify()

    def test_rechaza_image_id_distinto(self):
        self._write_reports(image_id=DIGEST_B)
        with self.assertRaisesRegex(
                supply_chain.SupplyChainError, "ImageID"):
            self._verify()

    def test_rechaza_tag_distinto(self):
        self._write_reports(tags=["unihome-ci:otro"])
        with self.assertRaisesRegex(
                supply_chain.SupplyChainError, "tag escaneado"):
            self._verify()

    def test_reporte_ausente_bloquea(self):
        self.trivy.unlink()
        with self.assertRaisesRegex(
                supply_chain.SupplyChainError, "Falta el reporte de Trivy"):
            self._verify()

    def test_sbom_ausente_bloquea(self):
        self.sbom.unlink()
        with self.assertRaisesRegex(
                supply_chain.SupplyChainError, "Falta el SBOM"):
            self._verify()

    def test_sbom_vacio_o_formato_incorrecto_bloquea(self):
        self._write_reports(components=[])
        with self.assertRaisesRegex(
                supply_chain.SupplyChainError, "no contiene componentes"):
            self._verify()

        self.sbom.write_text(json.dumps(
            {"bomFormat": "SPDX", "components": [{"name": "x"}]}),
            encoding="utf-8")
        with self.assertRaisesRegex(
                supply_chain.SupplyChainError, "no es CycloneDX"):
            self._verify()


class SbomAnnotationTests(unittest.TestCase):
    def test_anota_commit_run_hash_e_identidad_sin_perder_componentes(self):
        identity = _identity()
        sbom = {
            "bomFormat": "CycloneDX",
            "specVersion": "1.5",
            "components": [{"type": "library", "name": "dotnet"}],
            "metadata": {"component": {"type": "container", "name": "unihome"}},
        }

        annotated = supply_chain.annotate_sbom(sbom, identity)
        properties = {
            item["name"]: item["value"]
            for item in annotated["metadata"]["properties"]
        }

        self.assertEqual(COMMIT, properties["unihome:commit"])
        self.assertEqual("123456", properties["unihome:run-id"])
        self.assertEqual("1", properties["unihome:run-attempt"])
        self.assertEqual(identity["tar_sha256"], properties["unihome:artifact-sha256"])
        self.assertEqual(DIGEST_A, properties["unihome:image-id"])
        self.assertEqual(identity["tag"], properties["unihome:image-tag"])
        self.assertEqual(1, len(annotated["components"]))

    def test_anotacion_es_idempotente(self):
        identity = _identity()
        sbom = {"bomFormat": "CycloneDX", "specVersion": "1.5", "components": []}
        once = supply_chain.annotate_sbom(sbom, identity)
        twice = supply_chain.annotate_sbom(once, identity)

        self.assertEqual(
            len(once["metadata"]["properties"]),
            len(twice["metadata"]["properties"]))

    def test_rechaza_documento_que_no_es_cyclonedx(self):
        with self.assertRaises(supply_chain.SupplyChainError):
            supply_chain.annotate_sbom({"bomFormat": "SPDX"}, _identity())


class CliContractTests(unittest.TestCase):
    def setUp(self):
        self._tmp = tempfile.TemporaryDirectory()
        self.root = Path(self._tmp.name)
        self.identity_file = self.root / "image-identity.json"
        self.tar_file = self.root / "unihome-ci.tar"
        self.trivy_report = self.root / "trivy.json"
        self.sbom_file = self.root / "sbom.cdx.json"
        self.sbom_hash = self.root / "sbom.cdx.json.sha256"
        self.patches = [
            mock.patch.object(supply_chain, "IDENTITY_FILE", self.identity_file),
            mock.patch.object(supply_chain, "TAR_FILE", self.tar_file),
            mock.patch.object(supply_chain, "TRIVY_REPORT", self.trivy_report),
            mock.patch.object(supply_chain, "SBOM_FILE", self.sbom_file),
            mock.patch.object(supply_chain, "SBOM_HASH_FILE", self.sbom_hash),
        ]
        for patch in self.patches:
            patch.start()

    def tearDown(self):
        for patch in reversed(self.patches):
            patch.stop()
        self._tmp.cleanup()

    def test_create_escribe_identidad_desde_entorno(self):
        self.tar_file.write_bytes(b"tar certificado")
        tar_hash = hashlib.sha256(b"tar certificado").hexdigest()
        environment = {
            "IMAGE_TAG": "unihome-ci:" + COMMIT[:12],
            "IMAGE_ID": DIGEST_A,
            "TAR_SHA256": tar_hash,
            "GITHUB_SHA": COMMIT,
            "GITHUB_RUN_ID": "123456",
            "GITHUB_RUN_ATTEMPT": "2",
            "GITHUB_REPOSITORY": "unihome0412/unihome-backend",
        }

        with mock.patch.dict(os.environ, environment, clear=False):
            self.assertEqual(0, supply_chain.main(["supply_chain.py", "create"]))

        identity = json.loads(self.identity_file.read_text(encoding="utf-8"))
        self.assertEqual(COMMIT, identity["commit"])
        self.assertEqual("2", identity["run_attempt"])
        self.assertEqual(tar_hash, identity["tar_sha256"])

    def test_verify_anota_sbom_y_escribe_su_hash(self):
        self.tar_file.write_bytes(b"tar")
        tar_hash = hashlib.sha256(b"tar").hexdigest()
        identity = _identity(tar_sha256=tar_hash)
        self.identity_file.write_text(json.dumps(identity), encoding="utf-8")
        self.trivy_report.write_text(json.dumps({
            "ArtifactName": "unihome-ci.tar",
            "Metadata": {"ImageID": DIGEST_A, "RepoTags": [identity["tag"]]},
        }), encoding="utf-8")
        self.sbom_file.write_text(json.dumps({
            "bomFormat": "CycloneDX",
            "specVersion": "1.5",
            "components": [{"type": "library", "name": "dotnet"}],
        }), encoding="utf-8")

        with mock.patch.dict(os.environ, {"GITHUB_SHA": COMMIT}, clear=False):
            self.assertEqual(0, supply_chain.main(["supply_chain.py", "verify"]))

        annotated = json.loads(self.sbom_file.read_text(encoding="utf-8"))
        names = {item["name"] for item in annotated["metadata"]["properties"]}
        self.assertIn("unihome:commit", names)
        recorded_hash = self.sbom_hash.read_text(encoding="utf-8").split()[0]
        self.assertEqual(
            supply_chain.sha256_file(self.sbom_file),
            recorded_hash)

    def test_verify_falla_si_falta_el_reporte(self):
        self.tar_file.write_bytes(b"tar")
        identity = _identity(
            tar_sha256=hashlib.sha256(b"tar").hexdigest())
        self.identity_file.write_text(json.dumps(identity), encoding="utf-8")

        with mock.patch.dict(os.environ, {"GITHUB_SHA": COMMIT}, clear=False):
            self.assertEqual(1, supply_chain.main(["supply_chain.py", "verify"]))

    def test_comando_desconocido_no_ejecuta_nada(self):
        self.assertEqual(2, supply_chain.main(["supply_chain.py", "rm-rf"]))


class FixedPathContractTests(unittest.TestCase):
    def test_la_cli_solo_usa_nombres_fijos_del_workflow(self):
        self.assertEqual(Path("image-identity.json"), supply_chain.IDENTITY_FILE)
        self.assertEqual(Path("unihome-ci.tar"), supply_chain.TAR_FILE)
        self.assertEqual(Path("reports/trivy.json"), supply_chain.TRIVY_REPORT)
        self.assertEqual(Path("reports/sbom.cdx.json"), supply_chain.SBOM_FILE)


if __name__ == "__main__":
    unittest.main()
