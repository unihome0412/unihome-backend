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
REPOSITORY = "unihome0412/unihome-backend"
RUN_ID = "123456"


def _identity(**overrides):
    values = {
        "tag": "unihome-ci:" + COMMIT[:12],
        "image_id": DIGEST_A,
        "tar_sha256": "3" * 64,
        "commit": COMMIT,
        "run_id": RUN_ID,
        "run_attempt": "1",
        "repository": REPOSITORY,
    }
    values.update(overrides)
    return supply_chain.build_identity(**values)


def _write_json(path: Path, payload: dict) -> None:
    path.write_text(json.dumps(payload, indent=2, sort_keys=True) + "\n",
                    encoding="utf-8")


def _write_hash(path: Path, file_path: Path) -> None:
    path.write_text(
        f"{supply_chain.sha256_file(file_path)}  {file_path.name}\n",
        encoding="utf-8")


class IdentityTests(unittest.TestCase):
    def test_identidad_valida_incluye_commit_run_y_hash(self):
        identity = _identity()

        self.assertEqual(COMMIT, identity["commit"])
        self.assertEqual(RUN_ID, identity["run_id"])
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

    def test_verifica_hash_del_tar_commit_repositorio_y_run(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            tar = root / "unihome-ci.tar"
            tar.write_bytes(b"imagen certificada")
            tar_hash = hashlib.sha256(tar.read_bytes()).hexdigest()
            identity = _identity(tar_sha256=tar_hash)

            supply_chain.verify_identity(
                identity,
                tar_path=tar,
                expected_commit=COMMIT,
                expected_repository=REPOSITORY,
                expected_run_id=RUN_ID,
            )

            tar.write_bytes(b"imagen sustituida")
            with self.assertRaisesRegex(
                    supply_chain.SupplyChainError, "no coincide"):
                supply_chain.verify_identity(
                    identity, tar_path=tar, expected_commit=COMMIT)

    def test_rechaza_identidad_de_otro_commit_repositorio_o_run(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            tar = root / "unihome-ci.tar"
            tar.write_bytes(b"imagen")
            identity = _identity(tar_sha256=hashlib.sha256(b"imagen").hexdigest())

            cases = (
                ({"expected_commit": OTHER_COMMIT}, "otro commit"),
                ({"expected_commit": COMMIT,
                  "expected_repository": "otro/repo"}, "otro repositorio"),
                ({"expected_commit": COMMIT,
                  "expected_run_id": "999999"}, "otro run"),
            )
            for kwargs, message in cases:
                with self.subTest(message=message):
                    with self.assertRaisesRegex(
                            supply_chain.SupplyChainError, message):
                        supply_chain.verify_identity(
                            identity, tar_path=tar, **kwargs)

    def test_reejecucion_con_intento_distinto_del_mismo_run_es_aceptada(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            tar = root / "unihome-ci.tar"
            tar.write_bytes(b"imagen")
            identity = _identity(
                tar_sha256=hashlib.sha256(b"imagen").hexdigest(),
                run_attempt="7",
            )

            supply_chain.verify_identity(
                identity,
                tar_path=tar,
                expected_commit=COMMIT,
                expected_repository=REPOSITORY,
                expected_run_id=RUN_ID,
            )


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
        _write_json(self.trivy, report)
        sbom = {
            "bomFormat": "CycloneDX",
            "specVersion": "1.5",
            "components": (
                components
                if components is not None
                else [{"type": "library", "name": "dotnet"}]
            ),
        }
        _write_json(self.sbom, sbom)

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

        _write_json(self.sbom, {"bomFormat": "SPDX", "components": [{"name": "x"}]})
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
        self.assertEqual(RUN_ID, properties["unihome:run-id"])
        self.assertEqual("1", properties["unihome:run-attempt"])
        self.assertEqual(identity["tar_sha256"], properties["unihome:artifact-sha256"])
        self.assertEqual(DIGEST_A, properties["unihome:image-id"])
        self.assertEqual(identity["tag"], properties["unihome:image-tag"])
        self.assertEqual(1, len(annotated["components"]))

    def test_rechaza_reanotar_un_sbom_ya_firmado_con_identidad(self):
        identity = _identity()
        sbom = {"bomFormat": "CycloneDX", "specVersion": "1.5", "components": []}
        supply_chain.annotate_sbom(sbom, identity)

        with self.assertRaisesRegex(
                supply_chain.SupplyChainError, "ya contiene propiedades"):
            supply_chain.annotate_sbom(sbom, identity)

    def test_rechaza_documento_que_no_es_cyclonedx(self):
        with self.assertRaises(supply_chain.SupplyChainError):
            supply_chain.annotate_sbom({"bomFormat": "SPDX"}, _identity())


class SbomEvidenceTests(unittest.TestCase):
    def setUp(self):
        self._tmp = tempfile.TemporaryDirectory()
        self.root = Path(self._tmp.name)
        self.identity = _identity()
        self.sbom = self.root / "sbom.cdx.json"
        self.hash_file = self.root / "sbom.cdx.json.sha256"
        self._write_evidence()

    def tearDown(self):
        self._tmp.cleanup()

    def _write_evidence(self, identity=None):
        identity = identity or self.identity
        sbom = {
            "bomFormat": "CycloneDX",
            "specVersion": "1.5",
            "components": [{"type": "library", "name": "dotnet"}],
        }
        supply_chain.annotate_sbom(sbom, identity)
        _write_json(self.sbom, sbom)
        _write_hash(self.hash_file, self.sbom)

    def _verify(self, identity=None):
        return supply_chain.verify_sbom_evidence(
            identity or self.identity,
            sbom_path=self.sbom,
            hash_path=self.hash_file,
        )

    def test_evidencia_valida_pasa_sin_modificar_bytes(self):
        sbom_before = self.sbom.read_bytes()
        hash_before = self.hash_file.read_bytes()

        self.assertIn("components", self._verify())

        self.assertEqual(sbom_before, self.sbom.read_bytes())
        self.assertEqual(hash_before, self.hash_file.read_bytes())

    def test_verify_no_llama_a_write_text(self):
        with mock.patch.object(
                Path,
                "write_text",
                side_effect=AssertionError("verify no debe escribir archivos")):
            self._verify()

    def test_checksum_ausente_bloquea(self):
        self.hash_file.unlink()
        with self.assertRaisesRegex(
                supply_chain.SupplyChainError, "Falta el SHA-256"):
            self._verify()

    def test_checksum_alterado_bloquea(self):
        self.hash_file.write_text(
            "0" * 64 + "  sbom.cdx.json\n", encoding="utf-8")
        with self.assertRaisesRegex(
                supply_chain.SupplyChainError, "no coincide"):
            self._verify()

    def test_nombre_de_archivo_del_checksum_alterado_bloquea(self):
        self.hash_file.write_text(
            f"{supply_chain.sha256_file(self.sbom)}  otro.json\n",
            encoding="utf-8")
        with self.assertRaisesRegex(
                supply_chain.SupplyChainError, "otro archivo"):
            self._verify()

    def test_sbom_modificado_despues_del_checksum_bloquea(self):
        sbom = json.loads(self.sbom.read_text(encoding="utf-8"))
        sbom["components"].append({"type": "library", "name": "extra"})
        _write_json(self.sbom, sbom)

        with self.assertRaisesRegex(
                supply_chain.SupplyChainError, "no coincide"):
            self._verify()

    def test_metadato_contradictorio_bloquea(self):
        sbom = json.loads(self.sbom.read_text(encoding="utf-8"))
        for item in sbom["metadata"]["properties"]:
            if item["name"] == "unihome:image-id":
                item["value"] = DIGEST_B
        _write_json(self.sbom, sbom)
        _write_hash(self.hash_file, self.sbom)

        with self.assertRaisesRegex(
                supply_chain.SupplyChainError, "contradictoria"):
            self._verify()

    def test_propiedad_duplicada_bloquea(self):
        sbom = json.loads(self.sbom.read_text(encoding="utf-8"))
        properties = sbom["metadata"]["properties"]
        properties.append(dict(properties[0]))
        _write_json(self.sbom, sbom)
        _write_hash(self.hash_file, self.sbom)

        with self.assertRaisesRegex(
                supply_chain.SupplyChainError, "duplicada"):
            self._verify()

    def test_propiedad_faltante_bloquea(self):
        sbom = json.loads(self.sbom.read_text(encoding="utf-8"))
        sbom["metadata"]["properties"] = [
            item for item in sbom["metadata"]["properties"]
            if item["name"] != "unihome:commit"
        ]
        _write_json(self.sbom, sbom)
        _write_hash(self.hash_file, self.sbom)

        with self.assertRaisesRegex(
                supply_chain.SupplyChainError, "Faltan propiedades"):
            self._verify()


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

    def _seed(self):
        self.tar_file.write_bytes(b"tar")
        tar_hash = hashlib.sha256(b"tar").hexdigest()
        identity = _identity(tar_sha256=tar_hash)
        _write_json(self.identity_file, identity)
        _write_json(self.trivy_report, {
            "ArtifactName": "unihome-ci.tar",
            "Metadata": {"ImageID": DIGEST_A, "RepoTags": [identity["tag"]]},
        })
        _write_json(self.sbom_file, {
            "bomFormat": "CycloneDX",
            "specVersion": "1.5",
            "components": [{"type": "library", "name": "dotnet"}],
        })
        return identity

    def _environment(self):
        return {
            "GITHUB_SHA": COMMIT,
            "GITHUB_REPOSITORY": REPOSITORY,
            "GITHUB_RUN_ID": RUN_ID,
        }

    def test_create_escribe_identidad_desde_entorno(self):
        self.tar_file.write_bytes(b"tar certificado")
        tar_hash = hashlib.sha256(b"tar certificado").hexdigest()
        environment = {
            "IMAGE_TAG": "unihome-ci:" + COMMIT[:12],
            "IMAGE_ID": DIGEST_A,
            "TAR_SHA256": tar_hash,
            "GITHUB_SHA": COMMIT,
            "GITHUB_RUN_ID": RUN_ID,
            "GITHUB_RUN_ATTEMPT": "2",
            "GITHUB_REPOSITORY": REPOSITORY,
        }

        with mock.patch.dict(os.environ, environment, clear=False):
            self.assertEqual(0, supply_chain.main(["supply_chain.py", "create"]))

        identity = json.loads(self.identity_file.read_text(encoding="utf-8"))
        self.assertEqual(COMMIT, identity["commit"])
        self.assertEqual("2", identity["run_attempt"])
        self.assertEqual(tar_hash, identity["tar_sha256"])

    def test_scan_anota_sbom_y_escribe_su_hash(self):
        self._seed()

        with mock.patch.dict(os.environ, self._environment(), clear=False):
            self.assertEqual(0, supply_chain.main(["supply_chain.py", "scan"]))

        annotated = json.loads(self.sbom_file.read_text(encoding="utf-8"))
        names = {item["name"] for item in annotated["metadata"]["properties"]}
        self.assertIn("unihome:commit", names)
        self.assertTrue(self.sbom_hash.is_file())

    def test_verify_no_modifica_la_evidencia_y_valida_el_checksum(self):
        self._seed()
        with mock.patch.dict(os.environ, self._environment(), clear=False):
            self.assertEqual(0, supply_chain.main(["supply_chain.py", "scan"]))

        sbom_before = self.sbom_file.read_bytes()
        hash_before = self.sbom_hash.read_bytes()

        with mock.patch.dict(os.environ, self._environment(), clear=False):
            self.assertEqual(0, supply_chain.main(["supply_chain.py", "verify"]))

        self.assertEqual(sbom_before, self.sbom_file.read_bytes())
        self.assertEqual(hash_before, self.sbom_hash.read_bytes())

    def test_verify_falla_si_falta_el_reporte(self):
        self._seed()
        self.trivy_report.unlink()

        with mock.patch.dict(os.environ, self._environment(), clear=False):
            self.assertEqual(1, supply_chain.main(["supply_chain.py", "verify"]))

    def test_verify_falla_si_falta_el_checksum(self):
        self._seed()
        with mock.patch.dict(os.environ, self._environment(), clear=False):
            self.assertEqual(0, supply_chain.main(["supply_chain.py", "scan"]))
        self.sbom_hash.unlink()

        with mock.patch.dict(os.environ, self._environment(), clear=False):
            self.assertEqual(1, supply_chain.main(["supply_chain.py", "verify"]))

    def test_scan_rechaza_un_sbom_ya_anotado(self):
        self._seed()
        with mock.patch.dict(os.environ, self._environment(), clear=False):
            self.assertEqual(0, supply_chain.main(["supply_chain.py", "scan"]))
            self.assertEqual(1, supply_chain.main(["supply_chain.py", "scan"]))

    def test_comando_desconocido_no_ejecuta_nada(self):
        self.assertEqual(2, supply_chain.main(["supply_chain.py", "rm-rf"]))


class FixedPathContractTests(unittest.TestCase):
    def test_la_cli_solo_usa_nombres_fijos_del_workflow(self):
        self.assertEqual(Path("image-identity.json"), supply_chain.IDENTITY_FILE)
        self.assertEqual(Path("unihome-ci.tar"), supply_chain.TAR_FILE)
        self.assertEqual(Path("reports/trivy.json"), supply_chain.TRIVY_REPORT)
        self.assertEqual(Path("reports/sbom.cdx.json"), supply_chain.SBOM_FILE)
        self.assertEqual(
            Path("reports/sbom.cdx.json.sha256"),
            supply_chain.SBOM_HASH_FILE)


if __name__ == "__main__":
    unittest.main()
