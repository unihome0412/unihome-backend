# Semgrep C# - fixtures y allowlist

Este directorio contiene controles del job `semgrep-sast`:

- `partial-parsing-allowlist.txt`: archivos que el parser C# de Semgrep solo
  cubre parcialmente. No se excluyen del escaneo. El gate
  `tools/ci/semgrep_guard.py` falla si aparece un archivo nuevo o si la lista
  deja de coincidir con el reporte real.
- `fixtures/insecure/BinaryFormatterFixture.cs.txt`: fixture sintetico con
  `BinaryFormatter`, una regla vigente de `p/csharp`. CI lo copia a un
  directorio temporal con extension `.cs` y exige que Semgrep lo detecte.
- `fixtures/secure/JsonSerializerFixture.cs.txt`: contraparte segura; CI exige
  cero hallazgos.

Los fixtures se guardan con extension `.txt` para que el compilador, CodeQL y
los analizadores del producto no los traten como codigo. No contienen secretos
ni se publican en la imagen final.
