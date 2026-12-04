"""Pruebas del gate de cobertura C# de Semgrep, sin red ni Semgrep instalado."""
import copy
import json
import sys
import tempfile
import unittest
from contextlib import redirect_stderr, redirect_stdout
from io import StringIO
from pathlib import Path
from unittest.mock import patch

from semgrep_guard import (
    GuardError,
    _error_types,
    _scanned_csharp,
    _skipped_paths,
    eligible_csharp,
    evaluate,
    load_partial_allowlist,
    main,
    normalize_path,
)


ELIGIBLE = {"src/A.cs", "src/B.cs"}


def make_report(scanned=None, results=None, errors=None, skipped=None, paths=None):
    if paths is not None:
        return {
            "version": "1.188.0",
            "results": results or [],
            "errors": errors or [],
            "paths": paths,
        }
    return {
        "version": "1.188.0",
        "results": results or [],
        "errors": errors or [],
        "paths": {
            "scanned": sorted(ELIGIBLE) if scanned is None else scanned,
            "skipped": skipped or [],
        },
    }


def make_log(csharp_rules=27, csharp_files=2, total_rules=66, success=True, findings=True):
    lines = [
        "Scan completed successfully." if success else "Scan failed.",
    ]
    if findings:
        lines.append(" • Findings: 0 (0 blocking)")
    lines += [
        f" • Rules run: {total_rules}",
        "  Language      Rules   Files",
        f"  csharp           {csharp_rules}     {csharp_files}",
        f"Ran {total_rules} rules on {csharp_files} files: 0 findings.",
    ]
    return "\n".join(lines) + "\n"


def write_repo(tmp: str, files=("src/A.cs",)):
    root = Path(tmp)
    for relative in files:
        path = root / relative
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text("namespace Fixture; public class A { }\n", encoding="utf-8")
    return root


class SemgrepGuardTests(unittest.TestCase):
    def test_reporte_completo_pasa(self):
        problems = evaluate(make_report(), make_log(), ELIGIBLE, set())
        self.assertEqual([], problems)

    def test_archivo_elegible_no_analizado_bloquea(self):
        report = make_report(scanned=["src/A.cs"])
        problems = evaluate(report, make_log(csharp_files=1), ELIGIBLE, set())
        self.assertTrue(any("src/B.cs" in problem for problem in problems))

    def test_cero_archivos_csharp_bloquea(self):
        report = make_report(scanned=[])
        problems = evaluate(report, make_log(csharp_files=0), ELIGIBLE, set())
        self.assertTrue(any("ningun archivo C#" in problem for problem in problems))

    def test_hallazgo_bloquea_aunque_el_scan_diga_exito(self):
        report = make_report(results=[{"check_id": "csharp.x", "path": "src/A.cs"}])
        problems = evaluate(report, make_log(), ELIGIBLE, set())
        self.assertTrue(any("hallazgo" in problem for problem in problems))

    def test_error_operativo_bloquea(self):
        report = make_report(errors=[{
            "type": ["Timeout"],
            "level": "error",
            "path": "src/A.cs",
            "message": "timeout",
        }])
        problems = evaluate(report, make_log(), ELIGIBLE, set())
        self.assertTrue(any("Error operativo" in problem for problem in problems))

    def test_error_mixto_no_se_oculta_como_parsing_parcial(self):
        report = make_report(errors=[{
            "type": ["PartialParsing", "Timeout"],
            "level": "warn",
            "path": "src/A.cs",
            "message": "timeout",
        }])
        problems = evaluate(report, make_log(), ELIGIBLE, {"src/A.cs"})
        self.assertTrue(any("Error operativo" in problem for problem in problems))

    def test_parsing_parcial_nuevo_bloquea(self):
        report = make_report(errors=[{
            "type": ["PartialParsing", []],
            "level": "warn",
            "path": "src/A.cs",
            "message": "Syntax error",
        }])
        problems = evaluate(report, make_log(), ELIGIBLE, set())
        self.assertTrue(any("parsing parcial nuevo" in problem for problem in problems))

    def test_parsing_parcial_justificado_pasa(self):
        report = make_report(errors=[{
            "type": ["PartialParsing", []],
            "level": "warn",
            "path": "src/A.cs",
            "message": "Syntax error",
        }])
        problems = evaluate(report, make_log(), ELIGIBLE, {"src/A.cs"})
        self.assertEqual([], problems)

    def test_allowlist_obsoleta_bloquea(self):
        problems = evaluate(make_report(), make_log(), ELIGIBLE, {"src/A.cs"})
        self.assertTrue(any("desactualizada" in problem for problem in problems))

    def test_archivo_omitido_bloquea(self):
        report = make_report(skipped=["src/A.cs"])
        problems = evaluate(report, make_log(), ELIGIBLE, set())
        self.assertTrue(any("omiti" in problem for problem in problems))

    def test_cero_reglas_csharp_bloquea(self):
        problems = evaluate(make_report(), make_log(csharp_rules=0), ELIGIBLE, set())
        self.assertTrue(any("cero reglas C#" in problem for problem in problems))

    def test_conteo_csharp_del_log_debe_coincidir_con_json(self):
        problems = evaluate(make_report(), make_log(csharp_files=1), ELIGIBLE, set())
        self.assertTrue(any("no coincide" in problem for problem in problems))

    def test_log_sin_exito_bloquea(self):
        problems = evaluate(make_report(), make_log(success=False), ELIGIBLE, set())
        self.assertTrue(any("ejecucion completa" in problem for problem in problems))

    def test_log_sin_rules_run_bloquea(self):
        problems = evaluate(make_report(), "Scan completed successfully.\n", ELIGIBLE, set())
        self.assertTrue(any("Rules run" in problem for problem in problems))

    def test_log_sin_tabla_csharp_bloquea(self):
        log = "\n".join(line for line in make_log().splitlines() if "csharp" not in line)
        problems = evaluate(make_report(), log, ELIGIBLE, set())
        self.assertTrue(any("tabla de reglas" in problem for problem in problems))

    def test_log_csharp_mayor_que_total_bloquea(self):
        problems = evaluate(
            make_report(), make_log(csharp_rules=70, total_rules=66), ELIGIBLE, set()
        )
        self.assertTrue(any("exceden" in problem for problem in problems))

    def test_log_sin_findings_cero_bloquea(self):
        problems = evaluate(
            make_report(), make_log(findings=False), ELIGIBLE, set()
        )
        self.assertTrue(any("Findings: 0" in problem for problem in problems))

    def test_csharp_fuera_de_alcance_bloquea(self):
        scanned = sorted(ELIGIBLE | {"tests/Extra.cs"})
        problems = evaluate(
            make_report(scanned=scanned), make_log(csharp_files=3), ELIGIBLE, set()
        )
        self.assertTrue(any("fuera del alcance" in problem for problem in problems))

    def test_reporte_no_es_objeto_bloquea(self):
        problems = evaluate([], make_log(), ELIGIBLE, set())
        self.assertTrue(problems)

    def test_reporte_sin_paths_bloquea(self):
        problems = evaluate(
            make_report(paths=[]), make_log(csharp_files=0), ELIGIBLE, set()
        )
        self.assertTrue(any("paths" in problem for problem in problems))

    def test_normaliza_separadores_de_ruta(self):
        self.assertEqual("src/A.cs", normalize_path(".\\src\\A.cs"))

    def test_allowlist_ignora_comentarios_y_acepta_inline(self):
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp) / "allow.txt"
            path.write_text(
                "# comentario\nsrc/A.cs  # razon\n\nsrc/B.cs\n", encoding="utf-8"
            )
            self.assertEqual({"src/A.cs", "src/B.cs"}, load_partial_allowlist(path))

    def test_allowlist_inexistente_es_error(self):
        with self.assertRaises(GuardError):
            load_partial_allowlist(Path("no-existe.txt"))

    def test_no_muta_el_reporte(self):
        report = make_report()
        original = copy.deepcopy(report)
        evaluate(report, make_log(), ELIGIBLE, set())
        self.assertEqual(original, report)

    def test_skipped_paths_admite_dict_y_ignora_invalidos(self):
        report = {"paths": {"skipped": [
            "src/A.cs", {"path": "src/B.cs"}, 7, {"otro": "x"},
        ]}}
        self.assertEqual({"src/A.cs", "src/B.cs"}, _skipped_paths(report))

    def test_skipped_paths_no_lista_es_vacio(self):
        self.assertEqual(set(), _skipped_paths({"paths": {"skipped": "x"}}))
        self.assertEqual(set(), _skipped_paths({}))

    def test_error_types_admite_escalar_y_vacio(self):
        self.assertEqual({"Timeout"}, _error_types({"type": "Timeout"}))
        self.assertEqual(set(), _error_types({}))

    def test_scanned_csharp_tolera_paths_ausente(self):
        self.assertEqual(set(), _scanned_csharp({}))
        self.assertEqual(set(), _scanned_csharp({"paths": {"scanned": "x"}}))


class EligibleFilesTests(unittest.TestCase):
    def test_excluye_bin_obj_y_metadatos(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = write_repo(tmp, (
                "src/A.cs",
                "src/bin/Generado.cs",
                "src/obj/Generado.cs",
                "src/TestResults/Generado.cs",
            ))
            self.assertEqual({"src/A.cs"}, eligible_csharp(root, "src"))

    def test_sin_archivos_falla(self):
        with tempfile.TemporaryDirectory() as tmp:
            (Path(tmp) / "src").mkdir()
            with self.assertRaises(GuardError):
                eligible_csharp(Path(tmp), "src")

    def test_alcance_inexistente_falla(self):
        with tempfile.TemporaryDirectory() as tmp:
            with self.assertRaises(GuardError):
                eligible_csharp(Path(tmp), "src")


class CliTests(unittest.TestCase):
    def _write_inputs(self, root: Path, report_text: str, log_text: str) -> list[str]:
        (root / "reports").mkdir()
        (root / "reports" / "semgrep.json").write_text(report_text, encoding="utf-8")
        (root / "reports" / "semgrep.log").write_text(log_text, encoding="utf-8")
        (root / "allow.txt").write_text("", encoding="utf-8")
        return [
            "semgrep_guard.py",
            "--report", str(root / "reports" / "semgrep.json"),
            "--log", str(root / "reports" / "semgrep.log"),
            "--scan-root", "src",
            "--repo-root", str(root),
            "--partial-allowlist", str(root / "allow.txt"),
        ]

    def test_cli_pasa_con_reporte_valido(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = write_repo(tmp)
            argv = self._write_inputs(
                root,
                json.dumps(make_report(scanned=["src/A.cs"])),
                make_log(csharp_files=1),
            )
            stdout = StringIO()
            with patch.object(sys, "argv", argv), redirect_stdout(stdout):
                self.assertEqual(0, main())
            self.assertIn("PASS", stdout.getvalue())

    def test_cli_falla_con_json_invalido(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = write_repo(tmp)
            argv = self._write_inputs(root, "{no-json", make_log(csharp_files=1))
            stderr = StringIO()
            with patch.object(sys, "argv", argv), redirect_stderr(stderr):
                self.assertEqual(1, main())
            self.assertIn("Semgrep guard", stderr.getvalue())

    def test_cli_falla_si_falta_allowlist(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = write_repo(tmp)
            argv = self._write_inputs(
                root,
                json.dumps(make_report(scanned=["src/A.cs"])),
                make_log(csharp_files=1),
            )
            argv[-1] = str(root / "no-existe.txt")
            stderr = StringIO()
            with patch.object(sys, "argv", argv), redirect_stderr(stderr):
                self.assertEqual(1, main())
            self.assertIn("parsing parcial", stderr.getvalue())


if __name__ == "__main__":
    unittest.main()
