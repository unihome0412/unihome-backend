"""Invariantes de integración de M16-001 (Data Protection) en CI y migrador."""
from __future__ import annotations

import re
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
WORKFLOW = (ROOT / ".github" / "workflows" / "ci.yml").read_text(encoding="utf-8")
SUMMARY = (ROOT / "tools" / "ci" / "mongo_ci_summary.py").read_text(encoding="utf-8")
README = (ROOT / "tools" / "UniHome.MongoMigrator" / "README.md").read_text(
    encoding="utf-8"
)


def job_block(name: str) -> str:
    start = WORKFLOW.index(f"  {name}:")
    match = re.search(r"\n  [a-z0-9-]+:\n", WORKFLOW[start + 1:])
    end = start + 1 + match.start() if match else len(WORKFLOW)
    return WORKFLOW[start:end]


class M16WorkflowTests(unittest.TestCase):
    def test_mongo_ci_inicializa_y_verifica_m16(self):
        block = job_block("mongo-db-test")
        self.assertIn("--database unihome_ci_verificacion --confirm --version M16-001", block)
        self.assertIn("verify --database unihome_ci_verificacion --version M16-001", block)
        self.assertIn("M16-001 coinciden: True", block)
        self.assertIn("migration-verify-m16.txt", block)
        self.assertIn("FullyQualifiedName~DeleteAccountLinkedCouplesTests", block)

    def test_dast_y_restler_incluyen_m16_aislado(self):
        for job, database in (
            ("dast-zap", "$MONGO_DAST_DATABASE"),
            ("restler-fuzzing", "$MONGO_RESTLER_DATABASE"),
        ):
            block = job_block(job)
            self.assertIn(
                f'--database "{database}" --confirm --version M16-001', block)
            self.assertIn(f'verify --database "{database}" --version M16-001', block)
            self.assertIn("migration-verify-m16.txt", block)

    def test_no_hay_m16_contra_atlas_ni_cloudinary(self):
        block = "\n".join(
            job_block(name) for name in ("mongo-db-test", "dast-zap", "restler-fuzzing")
        )
        m16_lines = "\n".join(
            line for line in block.splitlines()
            if "M16-001" in line or "migration-apply-m16" in line
            or "migration-verify-m16" in line
        )
        self.assertNotIn("atlas", m16_lines.lower())
        self.assertNotIn("cloudinary", m16_lines.lower())

    def test_resumen_mongo_menciona_m16(self):
        self.assertIn("M01-001 a M16-001", SUMMARY)


@unittest.skipUnless(
    (ROOT / "src" / "UniHome.Infrastructure" / "Persistence" / "Mongo" / "Migrations"
     / "MongoDataProtectionMigration.cs").exists(),
    "M16-001 no está en este SHA; se valida al integrar la sesión A",
)
class M16SourceTests(unittest.TestCase):
    def setUp(self):
        self.source = (
            ROOT / "src" / "UniHome.Infrastructure" / "Persistence" / "Mongo"
            / "Migrations" / "MongoDataProtectionMigration.cs"
        ).read_text(encoding="utf-8")
        self.registry = (
            ROOT / "src" / "UniHome.Infrastructure" / "Persistence" / "Mongo"
            / "Migrations" / "MongoMigrationRegistry.cs"
        ).read_text(encoding="utf-8")

    def test_m16_es_aditiva_y_sin_indices(self):
        self.assertIn("M16-001", self.source)
        self.assertIn("data_protection_keys", self.source)
        self.assertIn("[]", self.source)
        for forbidden in ("DropCollection", "DeleteMany", "drop(", "CreateIndex"):
            self.assertNotIn(forbidden, self.source)

    def test_m16_esta_registrada(self):
        self.assertIn("MongoDataProtectionMigration.Definition", self.registry)


class M16MigratorDocsTests(unittest.TestCase):
    def test_readme_documenta_coleccion_y_privilegios(self):
        self.assertIn("M16-001", README)
        self.assertIn("data_protection_keys", README)
        self.assertIn("listIndexes", README)
        self.assertIn("idempotente", README)
        self.assertIn("PreviousEncryptionKeys", README)

    def test_readme_no_aplica_m16_a_produccion(self):
        for line in README.splitlines():
            if "apply" in line.lower() and "M16-001" in line:
                self.fail(f"No se debe proponer apply M16 en README: {line}")


if __name__ == "__main__":
    unittest.main()
