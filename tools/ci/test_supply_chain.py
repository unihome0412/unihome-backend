"""Pruebas de identidad Docker/OCI y SBOM (sin Docker ni red)."""
from __future__ import annotations

import hashlib
import io
import json
import os
import tarfile
import tempfile
import unittest
from pathlib import Path
from unittest import mock

import supply_chain

COMMIT = "a" * 40
OTHER_COMMIT = "b" * 40
TAG = "unihome-ci:" + COMMIT[:12]
REPOSITORY = "unihome0412/unihome-backend"
RUN_ID = "123456"
OTHER_RUN_ID = "654321"
DIGEST_A = "sha256:" + "1" * 64
DIGEST_B = "sha256:" + "2" * 64
DIGEST_C = "sha256:" + "3" * 64
DIGEST_D = "sha256:" + "4" * 64


def _digest(content: bytes) -> str:
    return "sha256:" + hashlib.sha256(content).hexdigest()


def _identity(**overrides):
    values = {
        "tag": TAG,
        "docker_engine_id": DIGEST_A,
        "docker_engine_id_kind": "oci_index",
        "oci_config_digest": DIGEST_B,
        "oci_manifest_digest": DIGEST_C,
        "oci_index_digest": DIGEST_A,
        "rootfs_diff_ids": [DIGEST_D],
        "tar_sha256": "5" * 64,
        "commit": COMMIT,
        "run_id": RUN_ID,
        "run_attempt": "1",
        "repository": REPOSITORY,
    }
    values.update(overrides)
    return supply_chain.build_identity(**values)


def _add_member(tar: tarfile.TarFile, name: str, content: bytes) -> None:
    info = tarfile.TarInfo(name)
    info.type = tarfile.REGTYPE
    info.mode = 0o644
    info.size = len(content)
    tar.addfile(info, io.BytesIO(content))


def _write_docker_archive(
    path: Path,
    *,
    tag: str = TAG,
    tamper_config: bool = False,
    tamper_layer: bool = False,
    ambiguous_manifest: bool = False,
    duplicate_tags: bool = False,
    extra_member: tuple[str, bytes] | None = None,
) -> dict:
    layer = b"capa-sintetica-segura"
    layer_digest = _digest(layer)
    config = {
        "architecture": "amd64",
        "os": "linux",
        "rootfs": {"type": "layers", "diff_ids": [layer_digest]},
    }
    config_bytes = json.dumps(config, sort_keys=True).encode("utf-8")
    config_digest = _digest(config_bytes)
    config_path = "blobs/sha256/" + config_digest.removeprefix("sha256:")

    manifest = {
        "schemaVersion": 2,
        "mediaType": "application/vnd.oci.image.manifest.v1+json",
        "config": {
            "mediaType": "application/vnd.oci.image.config.v1+json",
            "digest": config_digest,
            "size": len(config_bytes),
        },
        "layers": [
            {
                "mediaType": "application/vnd.oci.image.layer.v1.tar+gzip",
                "digest": layer_digest,
                "size": len(layer),
            }
        ],
    }
    manifest_bytes = json.dumps(manifest, sort_keys=True).encode("utf-8")
    manifest_digest = _digest(manifest_bytes)

    root_index = {
        "schemaVersion": 2,
        "mediaType": "application/vnd.oci.image.index.v1+json",
        "manifests": [
            {
                "mediaType": "application/vnd.oci.image.manifest.v1+json",
                "digest": manifest_digest,
                "size": len(manifest_bytes),
                "platform": {"architecture": "amd64", "os": "linux"},
            }
        ],
    }
    if ambiguous_manifest:
        root_index["manifests"].append(dict(root_index["manifests"][0]))
    root_bytes = json.dumps(root_index, sort_keys=True).encode("utf-8")
    root_digest = _digest(root_bytes)

    index_json = {
        "schemaVersion": 2,
        "mediaType": "application/vnd.oci.image.index.v1+json",
        "manifests": [
            {
                "mediaType": "application/vnd.oci.image.index.v1+json",
                "digest": root_digest,
                "size": len(root_bytes),
            }
        ],
    }
    tags = [tag, "unihome-ci:otro"] if duplicate_tags else [tag]
    manifest_json = [
        {
            "Config": config_path,
            "RepoTags": tags,
            "Layers": ["blobs/sha256/" + layer_digest.removeprefix("sha256:")],
        }
    ]

    stored_config = (
        b"contenido-manipulado" if tamper_config else config_bytes
    )
    stored_layer = (
        bytes([layer[0] ^ 0xFF]) + layer[1:] if tamper_layer else layer
    )

    members = {
        "oci-layout": json.dumps(
            {"imageLayoutVersion": "1.0.0"}, sort_keys=True).encode("utf-8"),
        "manifest.json": json.dumps(manifest_json, sort_keys=True).encode("utf-8"),
        "index.json": json.dumps(index_json, sort_keys=True).encode("utf-8"),
        config_path: stored_config,
        "blobs/sha256/" + layer_digest.removeprefix("sha256:"): stored_layer,
        "blobs/sha256/" + manifest_digest.removeprefix("sha256:"): manifest_bytes,
        "blobs/sha256/" + root_digest.removeprefix("sha256:"): root_bytes,
    }

    with tarfile.open(path, "w") as tar:
        for name, content in members.items():
            _add_member(tar, name, content)
        if extra_member is not None:
            _add_member(tar, extra_member[0], extra_member[1])

    return {
        "tag": tag,
        "config_digest": config_digest,
        "manifest_digest": manifest_digest,
        "index_digest": root_digest,
        "layer_digest": layer_digest,
        "rootfs_diff_ids": [layer_digest],
    }


def _identity_from_archive(path: Path, **overrides) -> dict:
    archive = supply_chain.inspect_docker_archive(path, expected_tag=TAG)
    values = {
        "tag": archive["tag"],
        "docker_engine_id": archive["docker_engine_id"],
        "docker_engine_id_kind": archive["docker_engine_id_kind"],
        "oci_config_digest": archive["oci_config_digest"],
        "oci_manifest_digest": archive["oci_manifest_digest"],
        "oci_index_digest": archive["oci_index_digest"],
        "rootfs_diff_ids": archive["rootfs_diff_ids"],
        "tar_sha256": supply_chain.sha256_file(path),
        "commit": COMMIT,
        "run_id": RUN_ID,
        "run_attempt": "1",
        "repository": REPOSITORY,
    }
    values.update(overrides)
    return supply_chain.build_identity(**values)


def _write_json(path: Path, payload) -> None:
    path.write_text(json.dumps(payload, indent=2, sort_keys=True) + "\n",
                    encoding="utf-8")


def _write_hash(path: Path, file_path: Path) -> None:
    path.write_text(
        f"{supply_chain.sha256_file(file_path)}  {file_path.name}\n",
        encoding="utf-8")


class IdentityTests(unittest.TestCase):
    def test_identidad_valida_distingue_engine_config_y_manifest(self):
        identity = _identity()

        self.assertEqual(DIGEST_A, identity["docker_engine_id"])
        self.assertEqual(DIGEST_B, identity["oci_config_digest"])
        self.assertEqual(DIGEST_C, identity["oci_manifest_digest"])
        self.assertEqual("oci_index", identity["docker_engine_id_kind"])

    def test_rechaza_campos_invalidos(self):
        invalid = (
            {"docker_engine_id": "sha256:abc"},
            {"docker_engine_id_kind": "otro"},
            {"oci_config_digest": "abc"},
            {"oci_manifest_digest": "abc"},
            {"oci_index_digest": "abc"},
            {"rootfs_diff_ids": []},
            {"rootfs_diff_ids": ["abc"]},
            {"tar_sha256": "xyz"},
            {"commit": "corto"},
            {"run_id": "run-1"},
            {"run_attempt": ""},
            {"repository": ""},
        )
        for case in invalid:
            with self.subTest(case=case):
                with self.assertRaises(supply_chain.SupplyChainError):
                    _identity(**case)

    def test_verifica_tar_commit_repositorio_y_run(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            tar = root / "unihome-ci.tar"
            _write_docker_archive(tar)
            identity = _identity_from_archive(tar)

            supply_chain.verify_identity(
                identity,
                tar_path=tar,
                expected_commit=COMMIT,
                expected_repository=REPOSITORY,
                expected_run_id=RUN_ID,
            )

            tar.write_bytes(b"tar sustituido")
            with self.assertRaisesRegex(
                    supply_chain.SupplyChainError, "no coincide"):
                supply_chain.verify_identity(
                    identity, tar_path=tar, expected_commit=COMMIT)

    def test_rechaza_identidad_de_otro_commit_repositorio_o_run(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            tar = root / "unihome-ci.tar"
            _write_docker_archive(tar)
            identity = _identity_from_archive(tar)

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
            _write_docker_archive(tar)
            identity = _identity_from_archive(tar, run_attempt="7")

            supply_chain.verify_identity(
                identity,
                tar_path=tar,
                expected_commit=COMMIT,
                expected_repository=REPOSITORY,
                expected_run_id=RUN_ID,
            )

    def test_consumidor_cruzado_puede_exigir_el_intento_exacto(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            tar = root / "unihome-ci.tar"
            _write_docker_archive(tar)
            identity = _identity_from_archive(tar, run_attempt="7")

            supply_chain.verify_identity(
                identity,
                tar_path=tar,
                expected_commit=COMMIT,
                expected_repository=REPOSITORY,
                expected_run_id=RUN_ID,
                expected_run_attempt="7",
            )

            with self.assertRaisesRegex(
                    supply_chain.SupplyChainError, "otro intento"):
                supply_chain.verify_identity(
                    identity,
                    tar_path=tar,
                    expected_commit=COMMIT,
                    expected_repository=REPOSITORY,
                    expected_run_id=RUN_ID,
                    expected_run_attempt="8",
                )

    def test_run_id_esperado_invalido_falla(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            tar = root / "unihome-ci.tar"
            _write_docker_archive(tar)
            identity = _identity_from_archive(tar)

            with self.assertRaisesRegex(
                    supply_chain.SupplyChainError, "run_id esperado"):
                supply_chain.verify_identity(
                    identity,
                    tar_path=tar,
                    expected_commit=COMMIT,
                    expected_run_id="run-1",
                )

            with self.assertRaisesRegex(
                    supply_chain.SupplyChainError, "run_attempt esperado"):
                supply_chain.verify_identity(
                    identity,
                    tar_path=tar,
                    expected_commit=COMMIT,
                    expected_run_id=RUN_ID,
                    expected_run_attempt="intento-1",
                )

    def test_reproduce_run_47383187350_engine_index_y_config_distintos(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            tar = root / "unihome-ci.tar"
            fixture = _write_docker_archive(tar)
            identity = _identity_from_archive(tar)

            self.assertNotEqual(
                identity["docker_engine_id"],
                identity["oci_config_digest"])
            self.assertEqual(
                fixture["index_digest"], identity["docker_engine_id"])
            self.assertEqual(
                fixture["config_digest"], identity["oci_config_digest"])

    def test_config_manipulada_es_rechazada(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            tar = root / "unihome-ci.tar"
            fixture = _write_docker_archive(tar, tamper_config=True)

            with self.assertRaisesRegex(
                    supply_chain.SupplyChainError, "no coincide con sus bytes"):
                supply_chain.inspect_docker_archive(
                    tar,
                    expected_tag=TAG,
                    expected_engine_id=fixture["index_digest"],
                )

    def test_capa_manipulada_es_rechazada(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            tar = root / "unihome-ci.tar"
            fixture = _write_docker_archive(tar, tamper_layer=True)

            with self.assertRaisesRegex(
                    supply_chain.SupplyChainError, "no coincide con sus bytes"):
                supply_chain.inspect_docker_archive(
                    tar,
                    expected_tag=TAG,
                    expected_engine_id=fixture["index_digest"],
                )

    def test_manifiesto_ambiguo_es_rechazado(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            tar = root / "unihome-ci.tar"
            _write_docker_archive(tar, ambiguous_manifest=True)

            with self.assertRaisesRegex(
                    supply_chain.SupplyChainError, "exactamente un manifiesto"):
                supply_chain.inspect_docker_archive(tar, expected_tag=TAG)

    def test_tag_duplicado_es_rechazado(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            tar = root / "unihome-ci.tar"
            _write_docker_archive(tar, duplicate_tags=True)

            with self.assertRaisesRegex(
                    supply_chain.SupplyChainError, "exactamente un RepoTag"):
                supply_chain.inspect_docker_archive(tar, expected_tag=TAG)

    def test_ruta_insegura_dentro_del_tar_es_rechazada(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            tar = root / "unihome-ci.tar"
            _write_docker_archive(
                tar, extra_member=("../fuera-del-tar", b"x"))

            with self.assertRaisesRegex(
                    supply_chain.SupplyChainError, "inseguro"):
                supply_chain.inspect_docker_archive(tar, expected_tag=TAG)

    def test_engine_id_de_config_tambien_es_aceptado(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            tar = root / "unihome-ci.tar"
            fixture = _write_docker_archive(tar)

            archive = supply_chain.inspect_docker_archive(
                tar,
                expected_tag=TAG,
                expected_engine_id=fixture["config_digest"],
            )

            self.assertEqual("config", archive["docker_engine_id_kind"])
            self.assertEqual(
                fixture["config_digest"], archive["docker_engine_id"])


class ScanIdentityTests(unittest.TestCase):
    def setUp(self):
        self._tmp = tempfile.TemporaryDirectory()
        self.root = Path(self._tmp.name)
        self.tar = self.root / "unihome-ci.tar"
        self.trivy = self.root / "trivy.json"
        self.sbom = self.root / "sbom.cdx.json"
        self.fixture = _write_docker_archive(self.tar)
        self.identity = _identity_from_archive(self.tar)
        self._write_reports()

    def tearDown(self):
        self._tmp.cleanup()

    def _write_reports(self, *, image_id=None, artifact="unihome-ci.tar",
                       tags=None, components=None):
        report = {
            "ArtifactName": artifact,
            "Metadata": {
                "ImageID": image_id or self.identity["oci_config_digest"],
                "RepoTags": tags if tags is not None else [self.identity["tag"]],
            },
        }
        _write_json(self.trivy, report)
        _write_json(self.sbom, {
            "bomFormat": "CycloneDX",
            "specVersion": "1.5",
            "components": (
                components
                if components is not None
                else [{"type": "library", "name": "dotnet"}]
            ),
        })

    def _verify(self):
        return supply_chain.verify_scan(
            self.identity,
            trivy_path=self.trivy,
            sbom_path=self.sbom,
            expected_artifact="unihome-ci.tar",
        )

    def test_acepta_reporte_con_config_digest(self):
        self.assertIn("components", self._verify())

    def test_rechaza_el_engine_id_index_como_si_fuera_trivy(self):
        self._write_reports(image_id=self.identity["docker_engine_id"])
        with self.assertRaisesRegex(
                supply_chain.SupplyChainError, "config digest"):
            self._verify()

    def test_rechaza_artefacto_escaneado_distinto(self):
        self._write_reports(artifact="otra-imagen.tar")
        with self.assertRaisesRegex(
                supply_chain.SupplyChainError, "artefacto distinto"):
            self._verify()

    def test_rechaza_config_digest_distinto(self):
        self._write_reports(image_id=DIGEST_B)
        with self.assertRaisesRegex(
                supply_chain.SupplyChainError, "config digest"):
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
    def test_anota_identidades_sin_perder_componentes(self):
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
        self.assertEqual(DIGEST_A, properties["unihome:docker-engine-id"])
        self.assertEqual("oci_index", properties["unihome:docker-engine-id-kind"])
        self.assertEqual(DIGEST_B, properties["unihome:oci-config-digest"])
        self.assertEqual(DIGEST_C, properties["unihome:oci-manifest-digest"])
        self.assertEqual(DIGEST_D, properties["unihome:rootfs-diff-ids"])
        self.assertEqual("linux/amd64", properties["unihome:platform"])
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
            if item["name"] == "unihome:oci-config-digest":
                item["value"] = DIGEST_C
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
        fixture = _write_docker_archive(self.tar_file)
        identity = _identity_from_archive(self.tar_file)
        _write_json(self.identity_file, identity)
        _write_json(self.trivy_report, {
            "ArtifactName": "unihome-ci.tar",
            "Metadata": {
                "ImageID": identity["oci_config_digest"],
                "RepoTags": [identity["tag"]],
            },
        })
        _write_json(self.sbom_file, {
            "bomFormat": "CycloneDX",
            "specVersion": "1.5",
            "components": [{"type": "library", "name": "dotnet"}],
        })
        return fixture, identity

    def _environment(self):
        return {
            "GITHUB_SHA": COMMIT,
            "GITHUB_REPOSITORY": REPOSITORY,
            "GITHUB_RUN_ID": RUN_ID,
        }

    def test_create_escribe_identidades_desde_tar_y_entorno(self):
        fixture = _write_docker_archive(self.tar_file)
        environment = {
            "IMAGE_TAG": TAG,
            "IMAGE_ID": fixture["index_digest"],
            "TAR_SHA256": supply_chain.sha256_file(self.tar_file),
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
        self.assertEqual(fixture["index_digest"], identity["docker_engine_id"])
        self.assertEqual(fixture["config_digest"], identity["oci_config_digest"])
        self.assertEqual(fixture["manifest_digest"], identity["oci_manifest_digest"])

    def test_scan_anota_sbom_y_escribe_su_hash(self):
        self._seed()

        with mock.patch.dict(os.environ, self._environment(), clear=False):
            self.assertEqual(0, supply_chain.main(["supply_chain.py", "scan"]))

        annotated = json.loads(self.sbom_file.read_text(encoding="utf-8"))
        names = {item["name"] for item in annotated["metadata"]["properties"]}
        self.assertIn("unihome:oci-config-digest", names)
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

    def _scan_with_base_environment(self):
        with mock.patch.dict(os.environ, self._environment(), clear=True):
            self.assertEqual(0, supply_chain.main(["supply_chain.py", "scan"]))

    def test_verify_cruzado_usa_source_run_id_validado_por_el_guard(self):
        self._seed()
        self._scan_with_base_environment()

        cross_run = dict(self._environment())
        cross_run["GITHUB_RUN_ID"] = OTHER_RUN_ID
        cross_run["SOURCE_RUN_ID"] = RUN_ID
        with mock.patch.dict(os.environ, cross_run, clear=True):
            self.assertEqual(0, supply_chain.main(["supply_chain.py", "verify"]))

    def test_verify_cruzado_usa_source_sha_validado_por_el_guard(self):
        self._seed()
        self._scan_with_base_environment()

        cross_sha = dict(self._environment())
        cross_sha["GITHUB_SHA"] = OTHER_COMMIT
        cross_sha["SOURCE_SHA"] = COMMIT
        cross_sha["SOURCE_RUN_ID"] = RUN_ID
        with mock.patch.dict(os.environ, cross_sha, clear=True):
            self.assertEqual(0, supply_chain.main(["supply_chain.py", "verify"]))

        wrong_sha = dict(cross_sha)
        wrong_sha["SOURCE_SHA"] = OTHER_COMMIT
        with mock.patch.dict(os.environ, wrong_sha, clear=True):
            self.assertEqual(1, supply_chain.main(["supply_chain.py", "verify"]))

    def test_verify_sin_source_sha_conserva_el_commit_actual_del_ci(self):
        self._seed()
        self._scan_with_base_environment()

        current_sha = dict(self._environment())
        current_sha["GITHUB_SHA"] = OTHER_COMMIT
        with mock.patch.dict(os.environ, current_sha, clear=True):
            self.assertEqual(1, supply_chain.main(["supply_chain.py", "verify"]))

    def test_verify_sin_source_run_id_conserva_el_run_actual_del_ci(self):
        self._seed()
        self._scan_with_base_environment()

        current_run = dict(self._environment())
        current_run["GITHUB_RUN_ID"] = OTHER_RUN_ID
        with mock.patch.dict(os.environ, current_run, clear=True):
            self.assertEqual(1, supply_chain.main(["supply_chain.py", "verify"]))

    def test_verify_source_run_id_incorrecto_no_cae_en_github_run_id(self):
        self._seed()
        self._scan_with_base_environment()

        wrong_source = dict(self._environment())
        wrong_source["SOURCE_RUN_ID"] = OTHER_RUN_ID
        with mock.patch.dict(os.environ, wrong_source, clear=True):
            self.assertEqual(1, supply_chain.main(["supply_chain.py", "verify"]))

    def test_verify_source_run_attempt_opcional_debe_coincidir(self):
        self._seed()
        self._scan_with_base_environment()

        exact = dict(self._environment())
        exact["SOURCE_RUN_ID"] = RUN_ID
        exact["SOURCE_RUN_ATTEMPT"] = "1"
        with mock.patch.dict(os.environ, exact, clear=True):
            self.assertEqual(0, supply_chain.main(["supply_chain.py", "verify"]))

        wrong = dict(exact)
        wrong["SOURCE_RUN_ATTEMPT"] = "2"
        with mock.patch.dict(os.environ, wrong, clear=True):
            self.assertEqual(1, supply_chain.main(["supply_chain.py", "verify"]))

    def test_verify_sin_run_de_evidencia_definido_falla(self):
        self._seed()
        environment = {
            "GITHUB_SHA": COMMIT,
            "GITHUB_REPOSITORY": REPOSITORY,
        }
        with mock.patch.dict(os.environ, environment, clear=True):
            self.assertEqual(1, supply_chain.main(["supply_chain.py", "verify"]))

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
