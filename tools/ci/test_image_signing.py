"""Pruebas de firma/atestacion OCI sin Cosign, red ni registro real."""
from __future__ import annotations

import base64
import json
import os
import tempfile
import unittest
from pathlib import Path

import image_signing
from image_signing import (
    SigningError,
    build_provenance,
    image_reference,
    main,
    sha256_file,
    verify_all,
    verify_provenance,
    verify_sbom,
    verify_signatures,
    workflow_identity,
)

REPOSITORY = "acrunihomedev.azurecr.io/unihome-api"
DIGEST = "sha256:" + "a" * 64
COMMIT = "b" * 40
RUN_ID = "123456789"
WORKFLOW_REF = "unihome0412/unihome-backend/.github/workflows/ci.yml@refs/heads/main"
IDENTITY = "https://github.com/" + WORKFLOW_REF
ISSUER = "https://token.actions.githubusercontent.com"

SBOM = {
    "bomFormat": "CycloneDX",
    "specVersion": "1.6",
    "version": 1,
    "components": [
        {"type": "library", "name": "Example", "version": "1.0.0"},
    ],
}


def _payload(statement):
    raw = json.dumps(statement, ensure_ascii=False).encode("utf-8")
    return {
        "payloadType": "application/vnd.in-toto+json",
        "payload": base64.b64encode(raw).decode("ascii"),
        "signatures": [{"sig": "c2ln"}],
    }


def _statement(predicate, predicate_type, digest=DIGEST, repository=REPOSITORY):
    return {
        "_type": "https://in-toto.io/Statement/v1",
        "subject": [{
            "name": repository,
            "digest": {"sha256": digest.split(":", 1)[1]},
        }],
        "predicateType": predicate_type,
        "predicate": predicate,
    }


def _predicate(overrides=None):
    values = {
        "repository": REPOSITORY,
        "digest": DIGEST,
        "commit": COMMIT,
        "run_id": RUN_ID,
        "run_attempt": "2",
        "workflow_ref": WORKFLOW_REF,
        "sbom_sha256": "c" * 64,
        "started_on": "2026-12-06T10:00:00Z",
    }
    if overrides:
        values.update(overrides)
    return build_provenance(**values)


def _signature(digest=DIGEST, identity=IDENTITY, issuer=ISSUER, repository=REPOSITORY):
    return [{
        "critical": {
            "identity": {"docker-reference": repository},
            "image": {"docker-manifest-digest": digest},
            "type": "cosign container image signature",
        },
        "optional": {"Issuer": issuer, "Subject": identity},
    }]


class PredicateTests(unittest.TestCase):
    def test_procedencia_contiene_identidad_commit_run_y_sbom(self):
        predicate = _predicate()
        parameters = predicate["invocation"]["parameters"]
        self.assertEqual(IDENTITY, predicate["builder"]["id"])
        self.assertEqual(COMMIT, parameters["commit"])
        self.assertEqual(RUN_ID, parameters["runId"])
        self.assertEqual(f"{REPOSITORY}@{DIGEST}", parameters["image"])
        self.assertEqual("c" * 64, parameters["sbomSha256"])

    def test_referencia_inmutable_por_digest(self):
        self.assertEqual(
            f"{REPOSITORY}@{DIGEST}",
            image_reference(REPOSITORY, DIGEST),
        )

    def test_digest_invalido_falla(self):
        with self.assertRaises(SigningError):
            image_reference(REPOSITORY, "sha256:1234")

    def test_workflow_ref_solo_main(self):
        with self.assertRaises(SigningError):
            workflow_identity("unihome0412/unihome-backend/.github/workflows/ci.yml@refs/heads/feature/x")

    def test_repositorio_con_puerto_es_valido(self):
        self.assertEqual(
            "localhost:5000/unihome-api",
            image_signing.normalize_repository("localhost:5000/unihome-api"),
        )


class SignatureTests(unittest.TestCase):
    def test_firma_valida(self):
        count = verify_signatures(
            _signature(), repository=REPOSITORY, digest=DIGEST, identity=IDENTITY)
        self.assertEqual(1, count)

    def test_firma_ausente_falla(self):
        with self.assertRaises(SigningError):
            verify_signatures([], repository=REPOSITORY, digest=DIGEST, identity=IDENTITY)

    def test_digest_incorrecto_falla(self):
        with self.assertRaises(SigningError):
            verify_signatures(
                _signature(digest="sha256:" + "d" * 64),
                repository=REPOSITORY, digest=DIGEST, identity=IDENTITY)

    def test_identidad_incorrecta_falla(self):
        with self.assertRaises(SigningError):
            verify_signatures(
                _signature(identity="https://github.com/otro/repo/.github/workflows/ci.yml@refs/heads/main"),
                repository=REPOSITORY, digest=DIGEST, identity=IDENTITY)

    def test_emisor_incorrecto_falla(self):
        with self.assertRaises(SigningError):
            verify_signatures(
                _signature(issuer="https://example.com"),
                repository=REPOSITORY, digest=DIGEST, identity=IDENTITY)

    def test_repositorio_con_tag_se_normaliza(self):
        count = verify_signatures(
            _signature(repository=f"{REPOSITORY}:main"),
            repository=REPOSITORY, digest=DIGEST, identity=IDENTITY)
        self.assertEqual(1, count)

    def test_entrada_malformada_falla(self):
        with self.assertRaises(SigningError):
            verify_signatures(
                [{"critical": "no", "optional": {}}],
                repository=REPOSITORY, digest=DIGEST, identity=IDENTITY)


class ProvenanceTests(unittest.TestCase):
    def _entries(self, predicate):
        return [_payload(_statement(predicate, "https://slsa.dev/provenance/v0.2"))]

    def test_procedencia_valida(self):
        count = verify_provenance(
            self._entries(_predicate()),
            repository=REPOSITORY,
            digest=DIGEST,
            commit=COMMIT,
            run_id=RUN_ID,
            workflow_ref=WORKFLOW_REF,
            sbom_sha256="c" * 64,
        )
        self.assertEqual(1, count)

    def test_commit_incorrecto_falla(self):
        with self.assertRaises(SigningError):
            verify_provenance(
                self._entries(_predicate({"commit": "d" * 40})),
                repository=REPOSITORY,
                digest=DIGEST,
                commit=COMMIT,
                run_id=RUN_ID,
                workflow_ref=WORKFLOW_REF,
                sbom_sha256="c" * 64,
            )

    def test_run_incorrecto_falla(self):
        with self.assertRaises(SigningError):
            verify_provenance(
                self._entries(_predicate({"run_id": "999"})),
                repository=REPOSITORY,
                digest=DIGEST,
                commit=COMMIT,
                run_id=RUN_ID,
                workflow_ref=WORKFLOW_REF,
                sbom_sha256="c" * 64,
            )

    def test_sbom_hash_incorrecto_falla(self):
        with self.assertRaises(SigningError):
            verify_provenance(
                self._entries(_predicate()),
                repository=REPOSITORY,
                digest=DIGEST,
                commit=COMMIT,
                run_id=RUN_ID,
                workflow_ref=WORKFLOW_REF,
                sbom_sha256="d" * 64,
            )

    def test_sujeto_de_otro_digest_falla(self):
        statement = _statement(
            _predicate(),
            "https://slsa.dev/provenance/v0.2",
            digest="sha256:" + "d" * 64,
        )
        with self.assertRaises(SigningError):
            verify_provenance(
                [_payload(statement)],
                repository=REPOSITORY,
                digest=DIGEST,
                commit=COMMIT,
                run_id=RUN_ID,
                workflow_ref=WORKFLOW_REF,
                sbom_sha256="c" * 64,
            )

    def test_payload_base64_invalido_falla(self):
        with self.assertRaises(SigningError):
            verify_provenance(
                [{"payload": "no-base64", "payloadType": "x"}],
                repository=REPOSITORY,
                digest=DIGEST,
                commit=COMMIT,
                run_id=RUN_ID,
                workflow_ref=WORKFLOW_REF,
                sbom_sha256="c" * 64,
            )

    def test_predicado_slsa_v1_tambien_es_aceptado(self):
        predicate = {
            "buildDefinition": {
                "externalParameters": {
                    "commit": COMMIT,
                    "runId": RUN_ID,
                    "image": f"{REPOSITORY}@{DIGEST}",
                    "sbomSha256": "c" * 64,
                },
                "buildType": IDENTITY,
            },
            "runDetails": {"builder": {"id": IDENTITY}},
        }
        entries = [_payload(_statement(predicate, "https://slsa.dev/provenance/v1"))]
        count = verify_provenance(
            entries,
            repository=REPOSITORY,
            digest=DIGEST,
            commit=COMMIT,
            run_id=RUN_ID,
            workflow_ref=WORKFLOW_REF,
            sbom_sha256="c" * 64,
        )
        self.assertEqual(1, count)


class SbomTests(unittest.TestCase):
    def _entries(self, sbom):
        return [_payload(_statement(sbom, "https://cyclonedx.org/bom"))]

    def test_sbom_identico_pasa(self):
        count = verify_sbom(
            self._entries(SBOM), repository=REPOSITORY, digest=DIGEST, sbom=SBOM)
        self.assertEqual(1, count)

    def test_sbom_alterado_falla(self):
        altered = json.loads(json.dumps(SBOM))
        altered["components"][0]["version"] = "9.9.9"
        with self.assertRaises(SigningError):
            verify_sbom(
                self._entries(altered), repository=REPOSITORY, digest=DIGEST, sbom=SBOM)

    def test_sbom_vacio_falla(self):
        with self.assertRaises(SigningError):
            verify_sbom(
                self._entries({}), repository=REPOSITORY, digest=DIGEST, sbom=SBOM)

    def test_sbom_como_data_envuelto_pasa(self):
        predicate = {"Data": json.dumps(SBOM, ensure_ascii=False)}
        entries = [_payload(_statement(predicate, "https://cyclonedx.org/bom"))]
        count = verify_sbom(
            entries, repository=REPOSITORY, digest=DIGEST, sbom=SBOM)
        self.assertEqual(1, count)


class VerifyAllTests(unittest.TestCase):
    def _write_sbom(self, directory: Path) -> Path:
        path = directory / "sbom.cdx.json"
        path.write_text(json.dumps(SBOM), encoding="utf-8")
        return path

    def _arguments(self, sbom_path: Path):
        sbom_sha = sha256_file(sbom_path)
        return dict(
            signature_entries=_signature(),
            provenance_entries=[_payload(_statement(
                _predicate({"sbom_sha256": sbom_sha}),
                "https://slsa.dev/provenance/v0.2"))],
            sbom_entries=[_payload(_statement(SBOM, "https://cyclonedx.org/bom"))],
            repository=REPOSITORY,
            digest=DIGEST,
            commit=COMMIT,
            run_id=RUN_ID,
            workflow_ref=WORKFLOW_REF,
            sbom_path=sbom_path,
        )

    def test_todo_coincide_pasa(self):
        with tempfile.TemporaryDirectory() as directory:
            sbom_path = self._write_sbom(Path(directory))
            counts = verify_all(**self._arguments(sbom_path))
        self.assertEqual({"firmas": 1, "procedencia": 1, "sbom": 1}, counts)

    def test_artefactos_inconsistentes_fallan(self):
        with tempfile.TemporaryDirectory() as directory:
            sbom_path = self._write_sbom(Path(directory))
            arguments = self._arguments(sbom_path)
            arguments["signature_entries"] = _signature(digest="sha256:" + "e" * 64)
            with self.assertRaises(SigningError):
                verify_all(**arguments)


class CliTests(unittest.TestCase):
    def _run_in_temp(self, root: Path, arguments: list[str]) -> int:
        previous = Path.cwd()
        try:
            os.chdir(root)
            return main(arguments)
        finally:
            os.chdir(previous)

    def _write_required_files(self, root: Path) -> None:
        reports = root / "reports"
        reports.mkdir(parents=True)
        (reports / "sbom.cdx.json").write_text(json.dumps(SBOM), encoding="utf-8")
        for name in (
            "cosign-verify.json",
            "cosign-provenance.json",
            "cosign-sbom.json",
        ):
            (root / name).write_text("[]", encoding="utf-8")

    def test_provenance_escribe_predicado(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            reports = root / "reports"
            reports.mkdir(parents=True)
            (reports / "sbom.cdx.json").write_text(json.dumps(SBOM), encoding="utf-8")
            code = self._run_in_temp(root, [
                "provenance",
                "--repository", REPOSITORY,
                "--digest", DIGEST,
                "--commit", COMMIT,
                "--run-id", RUN_ID,
                "--run-attempt", "1",
                "--workflow-ref", WORKFLOW_REF,
                "--started-on", "2026-12-06T10:00:00Z",
            ])
            self.assertEqual(0, code)
            predicate = json.loads((root / "provenance.json").read_text(encoding="utf-8"))
            self.assertEqual(IDENTITY, predicate["builder"]["id"])

    def test_verify_detecta_firma_ausente(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            self._write_required_files(root)
            code = self._run_in_temp(root, [
                "verify",
                "--repository", REPOSITORY,
                "--digest", DIGEST,
                "--commit", COMMIT,
                "--run-id", RUN_ID,
                "--workflow-ref", WORKFLOW_REF,
            ])
        self.assertEqual(1, code)

    def test_verify_sin_archivo_falla(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            code = self._run_in_temp(root, [
                "verify",
                "--repository", REPOSITORY,
                "--digest", DIGEST,
                "--commit", COMMIT,
                "--run-id", RUN_ID,
                "--workflow-ref", WORKFLOW_REF,
            ])
        self.assertEqual(1, code)

    def test_cli_no_acepta_rutas_arbitrarias(self):
        with self.assertRaises(SystemExit) as raised:
            image_signing.parse_args([
                "provenance",
                "--repository", REPOSITORY,
                "--digest", DIGEST,
                "--commit", COMMIT,
                "--run-id", RUN_ID,
                "--run-attempt", "1",
                "--workflow-ref", WORKFLOW_REF,
                "--started-on", "2026-12-06T10:00:00Z",
                "--sbom", "otra/ruta.json",
            ])
        self.assertEqual(2, raised.exception.code)


class BranchCoverageTests(unittest.TestCase):
    def test_sha256_archivo_inexistente_falla(self):
        with self.assertRaises(SigningError):
            sha256_file(Path(tempfile.gettempdir()) / "no-existe-sbom.json")

    def test_json_lines_acepta_objeto_unico_y_rechaza_linea_invalida(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            single = root / "single.json"
            single.write_text(json.dumps({"firma": "ok"}), encoding="utf-8")
            self.assertEqual(
                [{"firma": "ok"}],
                image_signing._load_json_lines(single, "prueba"),
            )

            invalid = root / "invalid.json"
            invalid.write_text("no-json\n", encoding="utf-8")
            with self.assertRaises(SigningError):
                image_signing._load_json_lines(invalid, "prueba")

            with self.assertRaises(SigningError):
                image_signing._load_json_lines(root / "missing.json", "prueba")

    def test_firma_con_repositorio_vacio_no_coincide(self):
        with self.assertRaises(SigningError):
            verify_signatures(
                _signature(repository=""),
                repository=REPOSITORY,
                digest=DIGEST,
                identity=IDENTITY,
            )

    def test_payload_con_json_invalido_falla(self):
        payload = base64.b64encode(b"no-json").decode("ascii")
        with self.assertRaises(SigningError):
            verify_provenance(
                [{"payload": payload, "payloadType": "x"}],
                repository=REPOSITORY,
                digest=DIGEST,
                commit=COMMIT,
                run_id=RUN_ID,
                workflow_ref=WORKFLOW_REF,
                sbom_sha256="c" * 64,
            )

    def test_procedencia_rechaza_tipo_sujeto_predicado_y_parametros_invalidos(self):
        def verify(entries):
            return verify_provenance(
                entries,
                repository=REPOSITORY,
                digest=DIGEST,
                commit=COMMIT,
                run_id=RUN_ID,
                workflow_ref=WORKFLOW_REF,
                sbom_sha256="c" * 64,
            )

        wrong_type = _payload(_statement(_predicate(), "https://example.com/otro"))
        with self.assertRaises(SigningError):
            verify([wrong_type])

        bad_subject = _statement(_predicate(), "https://slsa.dev/provenance/v0.2")
        bad_subject["subject"] = "no-es-lista"
        with self.assertRaises(SigningError):
            verify([_payload(bad_subject)])

        bad_predicate = _statement("no-es-objeto", "https://slsa.dev/provenance/v0.2")
        with self.assertRaises(SigningError):
            verify([_payload(bad_predicate)])

        no_parameters = _statement({}, "https://slsa.dev/provenance/v0.2")
        with self.assertRaises(SigningError):
            verify([_payload(no_parameters)])

    def test_load_json_rechaza_archivo_ausente_y_json_invalido(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            with self.assertRaises(SigningError):
                image_signing._load_json(root / "missing.json", "prueba")

            invalid = root / "invalid.json"
            invalid.write_text("no-json", encoding="utf-8")
            with self.assertRaises(SigningError):
                image_signing._load_json(invalid, "prueba")

    def test_json_lines_acepta_lineas_validas_y_omite_vacias(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "lines.jsonl"
            path.write_text('{"a": 1}\n\n{"b": 2}\n', encoding="utf-8")

            self.assertEqual(
                [{"a": 1}, {"b": 2}],
                image_signing._load_json_lines(path, "prueba"),
            )

    def test_sujeto_con_elementos_invalidos_se_ignora(self):
        statement = _statement(_predicate(), "https://slsa.dev/provenance/v0.2")
        statement["subject"] = [
            "no-es-objeto",
            {"name": "otro/repo", "digest": {"sha256": "d" * 64}},
        ]
        with self.assertRaises(SigningError):
            verify_provenance(
                [_payload(statement)],
                repository=REPOSITORY,
                digest=DIGEST,
                commit=COMMIT,
                run_id=RUN_ID,
                workflow_ref=WORKFLOW_REF,
                sbom_sha256="c" * 64,
            )

    def test_sbom_con_data_invalida_falla(self):
        predicate = {"Data": "no-json"}
        entries = [_payload(_statement(predicate, "https://cyclonedx.org/bom"))]
        with self.assertRaises(SigningError):
            verify_sbom(
                entries,
                repository=REPOSITORY,
                digest=DIGEST,
                sbom=SBOM,
            )

    def test_verify_cli_exitoso_no_modifica_evidencia(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            reports = root / "reports"
            reports.mkdir()
            sbom_path = reports / "sbom.cdx.json"
            sbom_path.write_text(json.dumps(SBOM), encoding="utf-8")
            sbom_sha = sha256_file(sbom_path)
            (root / "cosign-verify.json").write_text(
                json.dumps(_signature()), encoding="utf-8")
            (root / "cosign-provenance.json").write_text(
                json.dumps([_payload(_statement(
                    _predicate({"sbom_sha256": sbom_sha}),
                    "https://slsa.dev/provenance/v0.2"))]),
                encoding="utf-8")
            (root / "cosign-sbom.json").write_text(
                json.dumps([_payload(_statement(
                    SBOM, "https://cyclonedx.org/bom"))]),
                encoding="utf-8")

            previous = Path.cwd()
            try:
                os.chdir(root)
                code = main([
                    "verify",
                    "--repository", REPOSITORY,
                    "--digest", DIGEST,
                    "--commit", COMMIT,
                    "--run-id", RUN_ID,
                    "--workflow-ref", WORKFLOW_REF,
                ])
            finally:
                os.chdir(previous)

        self.assertEqual(0, code)

    def test_sbom_rechaza_tipo_y_sujeto_invalidos(self):
        wrong_type = _payload(_statement(SBOM, "https://example.com/otro"))
        with self.assertRaises(SigningError):
            verify_sbom(
                [wrong_type],
                repository=REPOSITORY,
                digest=DIGEST,
                sbom=SBOM,
            )

        bad_subject = _statement(SBOM, "https://cyclonedx.org/bom")
        bad_subject["subject"] = [{"name": "otro/repo", "digest": {"sha256": "d" * 64}}]
        with self.assertRaises(SigningError):
            verify_sbom(
                [_payload(bad_subject)],
                repository=REPOSITORY,
                digest=DIGEST,
                sbom=SBOM,
            )


if __name__ == "__main__":
    unittest.main()
