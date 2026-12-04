"""Pruebas del gate de cobertura C# de Semgrep, sin red ni Semgrep instalado."""
import copy
import json
import os
import sys
import tempfile
import unittest
from contextlib import redirect_stderr, redirect_stdout
from io import StringIO
from pathlib import Path
from unittest.mock import patch

import semgrep_guard
from semgrep_guard import (
    GuardError,
    _confined_path,
    _error_types,
    _read_confined_text,
    _scanned_csharp,
    _skipped_paths,
    eligible_csharp,
    evaluate,
    evaluate_repository,
    load_partial_allowlist,
    main,
    normalize_path,
    parse_partial_allowlist,
    trusted_repo_root,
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


def write_repo(
    root: Path,
    files=("src/A.cs",),
    report=None,
    log=None,
    allowlist="",
) -> Path:
    for relative in files:
        path = root / relative
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text("namespace Fixture; public class A { }\n", encoding="utf-8")
    (root / "reports").mkdir(parents=True, exist_ok=True)
    payload = make_report(scanned=["src/A.cs"]) if report is None else report
    (root / "reports" / "semgrep.json").write_text(
        json.dumps(payload), encoding="utf-8"
    )
    (root / "reports" / "semgrep.log").write_text(
        make_log(csharp_files=1) if log is None else log, encoding="utf-8"
    )
    (root / "tools" / "semgrep").mkdir(parents=True, exist_ok=True)
    (root / "tools" / "semgrep" / "partial-parsing-allowlist.txt").write_text(
        allowlist, encoding="utf-8"
    )
    (root / "UniHome.Backend.slnx").write_text("", encoding="utf-8")
    (root / ".github" / "workflows").mkdir(parents=True, exist_ok=True)
    (root / ".github" / "workflows" / "ci.yml").write_text(
        "name: test\n", encoding="utf-8"
    )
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

    def test_error_sin_mensaje_no_crashea(self):
        report = make_report(errors=[{
            "type": ["Timeout"],
            "path": "src/A.cs",
            "message": "",
        }])
        problems = evaluate(report, make_log(), ELIGIBLE, set())
        self.assertTrue(any("<sin mensaje>" in problem for problem in problems))

    def test_parsing_parcial_sin_ruta_csharp_bloquea(self):
        report = make_report(errors=[{
            "type": ["PartialParsing", []],
            "path": "",
            "message": "Syntax error",
        }])
        problems = evaluate(report, make_log(), ELIGIBLE, set())
        self.assertTrue(any("ruta C# valida" in problem for problem in problems))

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
        problems = evaluate(make_report(), make_log(findings=False), ELIGIBLE, set())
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

    def test_reporte_sin_errors_bloquea(self):
        report = {
            "version": "1.188.0",
            "results": [],
            "paths": {"scanned": sorted(ELIGIBLE), "skipped": []},
        }
        problems = evaluate(report, make_log(), ELIGIBLE, set())
        self.assertTrue(any("errors" in problem for problem in problems))

    def test_resultados_malformados_bloquean(self):
        report = make_report(results=[1])
        problems = evaluate(report, make_log(), ELIGIBLE, set())
        self.assertTrue(any("results" in problem for problem in problems))

    def test_scanned_malformado_bloquea(self):
        report = make_report(paths={"scanned": [1], "skipped": []})
        problems = evaluate(report, make_log(csharp_files=0), ELIGIBLE, set())
        self.assertTrue(any("paths.scanned" in problem for problem in problems))

    def test_results_no_lista_bloquea(self):
        report = {"version": "1.188.0", "results": "x", "errors": [],
                  "paths": {"scanned": sorted(ELIGIBLE)}}
        problems = evaluate(report, make_log(), ELIGIBLE, set())
        self.assertTrue(any("results" in problem for problem in problems))

    def test_scanned_no_lista_bloquea(self):
        report = make_report(paths={"scanned": "x", "skipped": []})
        problems = evaluate(report, make_log(csharp_files=0), ELIGIBLE, set())
        self.assertTrue(any("paths.scanned" in problem for problem in problems))

    def test_errors_con_elemento_no_objeto_bloquea(self):
        report = make_report(errors=[1])
        problems = evaluate(report, make_log(), ELIGIBLE, set())
        self.assertTrue(any("errors" in problem for problem in problems))

    def test_log_cero_reglas_totales_bloquea(self):
        problems = evaluate(make_report(), make_log(total_rules=0), ELIGIBLE, set())
        self.assertTrue(any("cero reglas" in problem for problem in problems))

    def test_normaliza_separadores_de_ruta(self):
        self.assertEqual("src/A.cs", normalize_path(".\\src\\A.cs"))
        self.assertEqual("../src/A.cs", normalize_path("../src/A.cs"))

    def test_parse_allowlist_ignora_comentarios_y_acepta_inline(self):
        text = "# comentario\nsrc/A.cs  # razon\n\nsrc/B.cs\n"
        self.assertEqual({"src/A.cs", "src/B.cs"}, parse_partial_allowlist(text))

    def test_allowlist_de_repositorio_se_lee_confinada(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = write_repo(Path(tmp), allowlist="src/A.cs  # razon\n")
            self.assertEqual({"src/A.cs"}, load_partial_allowlist(root))

    def test_allowlist_inexistente_es_error(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = write_repo(Path(tmp))
            (root / "tools" / "semgrep" / "partial-parsing-allowlist.txt").unlink()
            with self.assertRaises(GuardError):
                load_partial_allowlist(root)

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


class ConfinementTests(unittest.TestCase):
    def test_rechaza_ruta_vacia_o_nula(self):
        with tempfile.TemporaryDirectory() as base:
            root = write_repo(Path(base) / "repo")
            for candidate in ("", "src\\x\x00.cs"):
                with self.assertRaises(GuardError):
                    _confined_path(root, candidate)

    def test_rechaza_traversal(self):
        with tempfile.TemporaryDirectory() as base:
            root = write_repo(Path(base) / "repo")
            with self.assertRaises(GuardError):
                _confined_path(root, "../secret.txt")

    def test_raiz_inexistente_o_archivo_falla(self):
        with tempfile.TemporaryDirectory() as base:
            missing = Path(base) / "no-existe"
            with self.assertRaises(GuardError):
                _confined_path(missing, "archivo.txt")
            file_root = Path(base) / "archivo.txt"
            file_root.write_text("x", encoding="utf-8")
            with self.assertRaises(GuardError):
                _confined_path(file_root, "archivo.txt")

    def test_destino_resuelto_fuera_de_raiz_falla(self):
        with tempfile.TemporaryDirectory() as base:
            root = write_repo(Path(base) / "repo")
            outside = Path(base) / "secret.txt"
            outside.write_text("NO_LEER", encoding="utf-8")
            resolved_root = root.resolve()
            with patch.object(Path, "resolve", side_effect=[resolved_root, outside]):
                with self.assertRaises(GuardError):
                    _confined_path(root, "reports/semgrep.log")

    def test_error_de_lectura_se_envuelve(self):
        with tempfile.TemporaryDirectory() as base:
            root = write_repo(Path(base) / "repo")
            with patch.object(Path, "read_text", side_effect=OSError("fallo")):
                with self.assertRaises(GuardError):
                    _read_confined_text(root, "reports/semgrep.log", "log")

    def test_error_unicode_se_envuelve(self):
        with tempfile.TemporaryDirectory() as base:
            root = write_repo(Path(base) / "repo")
            (root / "reports" / "semgrep.json").write_bytes(b"\xff\xfe\x00")
            with self.assertRaises(GuardError):
                _read_confined_text(root, "reports/semgrep.json", "reporte")

    def test_trusted_repo_root_rechaza_estructura_ajena(self):
        with tempfile.TemporaryDirectory() as base:
            fake = Path(base) / "otro" / "tools" / "ci" / "semgrep_guard.py"
            fake.parent.mkdir(parents=True)
            fake.write_text("", encoding="utf-8")
            with patch.object(semgrep_guard, "__file__", str(fake)):
                with self.assertRaises(GuardError):
                    trusted_repo_root()

    def test_rechaza_ruta_absoluta(self):
        with tempfile.TemporaryDirectory() as base:
            root = write_repo(Path(base) / "repo")
            secret = Path(base) / "secret.txt"
            secret.write_text("NO_LEER", encoding="utf-8")
            with self.assertRaises(GuardError):
                _read_confined_text(root, str(secret), "archivo")

    def test_rechaza_lectura_no_autorizada_dentro_de_raiz(self):
        with tempfile.TemporaryDirectory() as base:
            root = write_repo(Path(base) / "repo")
            (root / "secreto.txt").write_text("NO_LEER", encoding="utf-8")
            with self.assertRaises(GuardError) as context:
                _read_confined_text(root, "secreto.txt", "archivo")
            self.assertIn("no autorizado", str(context.exception))

    def test_rechaza_ruta_windows_y_unc(self):
        with tempfile.TemporaryDirectory() as base:
            root = write_repo(Path(base) / "repo")
            for candidate in (r"C:\Windows\win.ini", r"\\server\share\file.txt"):
                with self.assertRaises(GuardError):
                    _confined_path(root, candidate)

    def test_rechaza_prefijo_similar_y_separadores_alternativos(self):
        with tempfile.TemporaryDirectory() as base:
            root = write_repo(Path(base) / "repo")
            for candidate in ("../repo_evil/secret.txt", "..\\repo_evil\\secret.txt"):
                with self.assertRaises(GuardError):
                    _confined_path(root, candidate)

    def test_rechaza_directorio_cuando_espera_archivo(self):
        with tempfile.TemporaryDirectory() as base:
            root = write_repo(Path(base) / "repo")
            log = root / "reports" / "semgrep.log"
            log.unlink()
            log.mkdir()
            with self.assertRaises(GuardError):
                _read_confined_text(root, "reports/semgrep.log", "log")

    def test_rechaza_inexistente(self):
        with tempfile.TemporaryDirectory() as base:
            root = write_repo(Path(base) / "repo")
            with self.assertRaises(GuardError):
                _read_confined_text(root, "reports/no-existe.json", "archivo")

    def test_mensaje_no_expone_contenido(self):
        with tempfile.TemporaryDirectory() as base:
            root = write_repo(Path(base) / "repo")
            secret = Path(base) / "secret.txt"
            secret.write_text("CONTENIDO_SECRETO", encoding="utf-8")
            with self.assertRaises(GuardError) as context:
                _read_confined_text(root, str(secret), "archivo")
            self.assertNotIn("CONTENIDO_SECRETO", str(context.exception))

    def test_enlace_simbolico_fuera_de_raiz_bloquea(self):
        with tempfile.TemporaryDirectory() as base:
            root = write_repo(Path(base) / "repo")
            secret = Path(base) / "secret.txt"
            secret.write_text("NO_LEER", encoding="utf-8")
            link = root / "reports" / "semgrep.log"
            link.unlink()
            try:
                os.symlink(secret, link)
            except (OSError, NotImplementedError):
                self.skipTest("El entorno no permite crear symlinks.")
            with self.assertRaises(GuardError):
                _read_confined_text(root, "reports/semgrep.log", "log")

    def test_enlace_csharp_fuera_de_raiz_bloquea(self):
        with tempfile.TemporaryDirectory() as base:
            root = write_repo(Path(base) / "repo")
            secret = Path(base) / "secret.txt"
            secret.write_text("NO_LEER", encoding="utf-8")
            link = root / "src" / "Link.cs"
            try:
                os.symlink(secret, link)
            except (OSError, NotImplementedError):
                self.skipTest("El entorno no permite crear symlinks.")
            with self.assertRaises(GuardError):
                eligible_csharp(root)

    def test_scan_root_no_puede_escapar(self):
        with tempfile.TemporaryDirectory() as base:
            root = write_repo(Path(base) / "repo")
            with self.assertRaises(GuardError):
                eligible_csharp(root, "../otro")


class EligibleFilesTests(unittest.TestCase):
    def test_excluye_bin_obj_y_metadatos(self):
        with tempfile.TemporaryDirectory() as base:
            root = write_repo(Path(base) / "repo", files=(
                "src/A.cs",
                "src/bin/Generado.cs",
                "src/obj/Generado.cs",
                "src/TestResults/Generado.cs",
            ))
            self.assertEqual({"src/A.cs"}, eligible_csharp(root))

    def test_sin_archivos_falla(self):
        with tempfile.TemporaryDirectory() as base:
            root = write_repo(Path(base) / "repo", files=())
            (root / "src").mkdir()
            with self.assertRaises(GuardError):
                eligible_csharp(root)

    def test_alcance_inexistente_falla(self):
        with tempfile.TemporaryDirectory() as base:
            root = write_repo(Path(base) / "repo")
            (root / "src").rename(root / "src-renamed")
            with self.assertRaises(GuardError):
                eligible_csharp(root)

    def test_alcance_que_es_archivo_falla(self):
        with tempfile.TemporaryDirectory() as base:
            root = write_repo(Path(base) / "repo")
            (root / "src" / "A.cs").unlink()
            (root / "src").rmdir()
            (root / "src").write_text("no es directorio", encoding="utf-8")
            with self.assertRaises(GuardError):
                eligible_csharp(root)

    def test_alcance_simbolico_fuera_de_raiz_falla(self):
        with tempfile.TemporaryDirectory() as base:
            root = write_repo(Path(base) / "repo")
            outside = Path(base) / "otro"
            outside.mkdir()
            resolved_root = root.resolve()
            with patch.object(Path, "resolve", side_effect=[resolved_root, outside]):
                with self.assertRaises(GuardError):
                    eligible_csharp(root)

    def test_entrada_cs_que_es_directorio_bloquea(self):
        with tempfile.TemporaryDirectory() as base:
            root = write_repo(Path(base) / "repo")
            (root / "src" / "Directorio.cs").mkdir()
            with self.assertRaises(GuardError):
                eligible_csharp(root)


class RepositoryTests(unittest.TestCase):
    def test_evaluate_repository_usa_rutas_fijas(self):
        with tempfile.TemporaryDirectory() as base:
            root = write_repo(Path(base) / "repo")
            problems, eligible, scanned, partial = evaluate_repository(root)
            self.assertEqual([], problems)
            self.assertEqual(1, eligible)
            self.assertEqual(1, scanned)
            self.assertEqual(0, partial)

    def test_trusted_repo_root_es_el_repositorio_real(self):
        root = trusted_repo_root()
        self.assertTrue((root / "UniHome.Backend.slnx").is_file())
        self.assertTrue((root / ".github" / "workflows" / "ci.yml").is_file())

    def test_trusted_repo_root_envuelve_error_de_resolucion(self):
        with patch.object(Path, "resolve", side_effect=OSError("fallo")):
            with self.assertRaises(GuardError):
                trusted_repo_root()


class CliTests(unittest.TestCase):
    def test_cli_sin_argumentos_pasa(self):
        with tempfile.TemporaryDirectory() as base:
            root = write_repo(Path(base) / "repo")
            stdout = StringIO()
            with patch.object(semgrep_guard, "trusted_repo_root", return_value=root):
                with redirect_stdout(stdout):
                    self.assertEqual(0, main([]))
            self.assertIn("PASS", stdout.getvalue())

    def test_cli_rechaza_rutas_arbitrarias_sin_leerlas(self):
        with tempfile.TemporaryDirectory() as base:
            root = write_repo(Path(base) / "repo")
            secret = Path(base) / "secret.txt"
            secret.write_text("CONTENIDO_SECRETO", encoding="utf-8")
            stdout = StringIO()
            stderr = StringIO()
            with patch.object(Path, "read_text", side_effect=AssertionError("no leer")):
                with patch.object(semgrep_guard, "trusted_repo_root", return_value=root):
                    with redirect_stdout(stdout), redirect_stderr(stderr):
                        self.assertEqual(1, main(["--report", str(secret)]))
            output = stdout.getvalue() + stderr.getvalue()
            self.assertIn("no acepta argumentos", output)
            self.assertNotIn("CONTENIDO_SECRETO", output)

    def test_cli_rechaza_help(self):
        with redirect_stderr(StringIO()):
            self.assertEqual(1, main(["--help"]))

    def test_cli_json_malformado_falla(self):
        with tempfile.TemporaryDirectory() as base:
            root = write_repo(Path(base) / "repo")
            (root / "reports" / "semgrep.json").write_text("{no-json", encoding="utf-8")
            stderr = StringIO()
            with patch.object(semgrep_guard, "trusted_repo_root", return_value=root):
                with redirect_stderr(stderr):
                    self.assertEqual(1, main([]))
            self.assertIn("Semgrep guard", stderr.getvalue())

    def test_cli_json_que_no_es_objeto_falla(self):
        with tempfile.TemporaryDirectory() as base:
            root = write_repo(Path(base) / "repo")
            (root / "reports" / "semgrep.json").write_text("[]", encoding="utf-8")
            stderr = StringIO()
            with patch.object(semgrep_guard, "trusted_repo_root", return_value=root):
                with redirect_stderr(stderr):
                    self.assertEqual(1, main([]))
            self.assertIn("objeto JSON", stderr.getvalue())

    def test_cli_falta_allowlist_falla(self):
        with tempfile.TemporaryDirectory() as base:
            root = write_repo(Path(base) / "repo")
            (root / "tools" / "semgrep" / "partial-parsing-allowlist.txt").unlink()
            stderr = StringIO()
            with patch.object(semgrep_guard, "trusted_repo_root", return_value=root):
                with redirect_stderr(stderr):
                    self.assertEqual(1, main([]))
            self.assertIn("parsing parcial", stderr.getvalue())

    def test_cli_hallazgo_falla(self):
        with tempfile.TemporaryDirectory() as base:
            root = write_repo(
                Path(base) / "repo",
                report=make_report(results=[{"check_id": "csharp.x"}]),
            )
            stderr = StringIO()
            with patch.object(semgrep_guard, "trusted_repo_root", return_value=root):
                with redirect_stderr(stderr):
                    self.assertEqual(1, main([]))
            self.assertIn("hallazgo", stderr.getvalue())


if __name__ == "__main__":
    unittest.main()
