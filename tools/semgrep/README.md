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

## Limitacion vigente del parser C# (Semgrep 1.188.0)

La version fijada es la ultima publicada en PyPI al 2026-12-06; no existe una
version posterior que elimine el parsing parcial. El run `47618312887`
(`4638379`) reporta los seis archivos siguientes, con la linea/columna exacta
del error `PartialParsing`:

| Archivo | Linea:col | Sintaxis que el parser no reconoce | Correccion segura |
|---|---|---|---|
| `src/UniHome.Api/Program.cs` | 1110:1 | `public partial class Program;` (tipo con punto y coma, C# 12) | `public partial class Program { }` |
| `src/UniHome.Application/Ai/SearchAssistantService.cs` | 272:86 | collection expression `[message]` | `new[] { message }` |
| `src/UniHome.Infrastructure/Email/PasswordResetEmailTemplate.cs` | 50:16 | raw string interpolada `$$"""` | plantilla verbatim `@$"..."` con comillas dobles escapadas, o recurso embebido |
| `src/UniHome.Infrastructure/Email/VerificationEmailTemplate.cs` | 48:16 | raw string interpolada `$$"""` | idem |
| `src/UniHome.Infrastructure/Persistence/Mongo/AdminAudit/MongoAdminAuditMigration.cs` | 31:28 | raw string interpolada `$$"""` con JSON | construir el JSON con `JsonSerializer`/`BsonDocument` o verbatim escapado |
| `src/UniHome.Infrastructure/Persistence/Mongo/Properties/MongoPropertyRepository.cs` | 169:36 | collection expression `[lon, lat]` | `new[] { lon, lat }` |

Estos cambios son de codigo productivo (`src/`). La sesion B no los aplica:
se transfieren a la sesion A con la tabla anterior. Mientras no se apliquen,
el control Semgrep permanece **PARTIAL** aunque el gate este verde; no se debe
reclasificar. Al aplicarlos, el reporte dejara de emitir `PartialParsing` y el
gate fallara por allowlist obsoleta hasta vaciarla: ese fallo es la senal
correcta de que la cobertura ya es completa.

**Verificacion real post-parches de A (2026-12-06):** Semgrep 1.188.0 sobre el
worktree de A, 562 archivos, 0 hallazgos y **1** `PartialParsing` restante:
`SearchAssistantService.cs:274:14`. A cambio el valor `[message]` por
`new[] { message }`, pero dejo el inicializador de indice `[field] = ...`, que
el parser tampoco reconoce. La correccion adicional es usar inicializador de
coleccion:

```csharp
ValidationFailed(new Dictionary<string, string[]>(StringComparer.Ordinal)
{
    { field, new[] { message } }
});
```

Se probo esa forma en un fixture local con Semgrep 1.188.0: 0 `PartialParsing`.
Los otros cinco archivos ya no aparecen en `errors`. La allowlist no debe
vaciarse hasta que A aplique esta correccion y el scan real del candidato
integrado lo confirme.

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
