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

## Cierre del parsing parcial (Semgrep 1.188.0)

El 2026-12-06 se ejecuto Semgrep 1.188.0 real sobre el candidato integrado
(merge de las sesiones A y B): **562 archivos, 0 hallazgos y 0
`PartialParsing`**. Los seis archivos que antes estaban en la allowlist siguen
dentro del alcance `src`, no hay exclusiones nuevas y el reporte real se
correspondio con las reglas C# efectivas.

`partial-parsing-allowlist.txt` quedo **vacia a proposito**. El guard falla si
Semgrep vuelve a emitir parsing parcial no justificado o si la lista contiene
entradas obsoletas. El historico queda solo como referencia:

| Archivo | Sintaxis corregida | Correccion aplicada |
|---|---|---|
| `src/UniHome.Api/Program.cs` | `public partial class Program;` | `public partial class Program { }` |
| `src/UniHome.Application/Ai/SearchAssistantService.cs` | collection expression e inicializador de indice | `new[] { ... }` y `{ field, new[] { message } }` |
| `src/UniHome.Infrastructure/Email/PasswordResetEmailTemplate.cs` | raw string interpolada | plantilla verbatim |
| `src/UniHome.Infrastructure/Email/VerificationEmailTemplate.cs` | raw string interpolada | plantilla verbatim |
| `src/UniHome.Infrastructure/Persistence/Mongo/AdminAudit/MongoAdminAuditMigration.cs` | raw string interpolada con JSON | plantilla verbatim y `BsonDocument.Parse` |
| `src/UniHome.Infrastructure/Persistence/Mongo/Properties/MongoPropertyRepository.cs` | collection expression | `new[] { ... }` |

Medidas compensatorias vigentes: compilacion Roslyn con `-warnaserror`,
CodeQL C# y SonarCloud analizan los mismos archivos; el job de Semgrep sigue
recorriendo y reportando hallazgos en ellos.

## Frontera de confianza del guard

`tools/ci/semgrep_guard.py` se ejecuta sin argumentos:

```bash
python3 tools/ci/semgrep_guard.py
```

La raiz del repositorio se deriva de la ubicacion del script versionado, no de
`argv` ni del directorio actual. El guard solo lee rutas fijas del contrato con
el workflow: `reports/semgrep.json`, `reports/semgrep.log`, `src` y este mismo
archivo de allowlist. Cada destino se resuelve de forma canonica y se exige que
permanezca dentro de la raiz; se rechazan rutas absolutas, traversal, unidades
Windows, UNC, enlaces que salgan de la raiz y destinos que no sean archivos
regulares. Las pruebas usan raices temporales a traves de funciones internas,
sin abrir una interfaz CLI de rutas.
