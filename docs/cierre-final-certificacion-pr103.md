# Cierre de certificación remota PR #103

Fecha: 2026-12-08.

Rama: `ci/final-devsecops-hardening`.

SHA publicado y certificado como candidato: `cc75af9325194069e2a70292cecd63f3025d2b5b`.

Ámbito: consulta de solo lectura a GitHub, descarga de artifacts y correcciones
locales. No se ejecutó commit, push, PR, merge, `gh run rerun`, `gh workflow
run`, despliegue, escalado ni cambio remoto de variables, secretos,
environments, rulesets o permisos.

## 1. Resultado ejecutivo

La certificación remota encontró dos fallos independientes:

1. **Cloudinary**: la prueba real ejecutó una subida y el proveedor la rechazó.
   El job falló en `CloudinaryUnitPhotoStorage.SaveAsync`; no se llegó a
   lectura ni borrado. El detalle HTTP del proveedor no quedó registrado porque
   el código lo descartaba.
2. **OCR dedicado**: el workflow no llegó a instalar Tesseract. Falló en
   `Set up job` porque el pin de `actions/upload-artifact` era el SHA de
   `actions/download-artifact`.

Además, el **Quality Gate no evaluó `manual_controls`**: Cloudinary falló, pero
`PR Quality Gate` y `Hardening Report` terminaron en success porque el script
seguía usando solo las variables históricas. El PR está `BLOCKED` por el
deployment fallido al environment `cloudinary-integration` en el SHA
`cc75af93`, no por los cuatro checks requeridos, que están en success.

Se corrigieron localmente los tres defectos. Cloudinary y OCR requieren una
reejecución remota focalizada para confirmar la corrección; no se hizo aquí.

## 2. Evidencia remota consultada

| Run | Workflow | Evento | SHA | Resultado |
|---|---|---|---|---|
| `47960467786` | UniHome CI/CD - DevSecOps | `pull_request` | `cc75af93` | **SUCCESS** |
| `47960467744` | CodeQL | `pull_request` | `cc75af93` | **SUCCESS** |
| `47960647714` | UniHome CI/CD - DevSecOps | `workflow_dispatch` | `cc75af93` | **FAILURE** (Cloudinary) |
| `47960665204` | OCR documental M06 | `workflow_dispatch` | `cc75af93` | **FAILURE** (setup) |

El run obligatorio de PR se ejecutó sobre el merge commit de GitHub
(`d4e26b5dff18e84f78db1f6f8cee20eee9aefdff`), no directamente sobre
`cc75af93`. Por eso su artifact de imagen no debe usarse como identidad del SHA
publicado. El run combinado manual sí tiene `headSha=cc75af93` y su artifact de
identidad corresponde a ese SHA.

## 3. Cloudinary

### 3.1 Job, paso y excepción

- Job: `Cloudinary Integration (manual, credenciales dedicadas)`.
- Paso: `Ejecutar prueba real opt-in con limpieza en finally`.
- Prueba: `UniHome.IntegrationTests.CloudinaryPersistenceTests.SubidaLecturaYEliminacionReales_DebenFuncionar`.
- Resultado: **1 ejecutada, 0 aprobadas, 1 fallida, 0 omitidas**.
- Duración del fallo: 610 ms.
- Excepción visible:
  `UniHome.Application.Identity.Exceptions.StorageUnavailableException: El almacenamiento no está disponible.`
- Punto exacto:
  `src/UniHome.Infrastructure/Storage/CloudinaryUnitPhotoStorage.cs:88`.
- La pila llega desde la línea 39 del test (subida). Las líneas 66 y 75
  corresponden al `finally`; no hubo lectura ni borrado exitoso porque no se
  obtuvo `storageKey`.
- Artifact: `cloudinary-integration-results/cloudinary-integration.trx`
  (1.77 KB).

### 3.2 Qué se puede afirmar y qué no

| Categoría | Evidencia |
|---|---|
| Credenciales ausentes | **No**. El paso de preflight encontró las tres variables; los secretos existen en el environment. |
| Environment ausente | **No**. `cloudinary-integration` existe y está asociado al job. |
| Prueba omitida | **No**. La prueba se ejecutó y falló. |
| Subida | **Sí**. El fallo ocurre en `SaveAsync` antes de leer o borrar. |
| Descarga / eliminación | **No se alcanzaron**. |
| Error de código demostrado | **No demostrado**. La transformación `fl_strip_profile` se serializa correctamente; no hay evidencia de un fallo de construcción de la petición. |
| HTTP 401 / 403 / 400 / red | **No determinable con la evidencia actual**. El código convertía cualquier error del proveedor en `CloudinaryProviderException` sin status ni mensaje, y luego en `StorageUnavailableException` sin `InnerException`. |
| Rol de la API Key | **No se presume**. No hay status 403 ni mensaje del proveedor que lo demuestre. |

Los tres secretos `CLOUDINARY_INTEGRATION_CLOUD_NAME`,
`CLOUDINARY_INTEGRATION_API_KEY` y `CLOUDINARY_INTEGRATION_API_SECRET` existen
y fueron creados el 2026-12-07 entre 19:57 y 19:58 UTC. No se accedió a sus
valores.

### 3.3 Corrección local

Se corrigió la trazabilidad, no se inventó una causa externa. El ajuste
posterior de seguridad sustituyó el mensaje libre por un diagnóstico
estructurado:

- `CloudinaryProviderException` conserva `StatusCode` (`int?`) y una
  `CloudinaryFailureCategory` fija.
- Las categorías son: `InvalidRequest` (400), `AuthenticationRejected` (401),
  `AuthorizationRejected` (403), `NotFound` (404), `RateLimited` (429),
  `ProviderFailure` (5xx) y `TransportOrUnidentified` (sin HTTP o respuesta no
  identificada).
- Los mensajes son fijos y seguros. **No se incorpora
  `result.Error.Message`** a ninguna excepción ni log.
- `CloudinaryPhotoClient` descarta la excepción original: no la conserva como
  `InnerException`. Solo propaga el status y la categoría.
- `CloudinaryUnitPhotoStorage` conserva como `InnerException` únicamente el
  `CloudinaryProviderException` seguro; la causa original sensible no se
  propaga.
- El mensaje público de `StorageUnavailableException` sigue siendo
  `El almacenamiento no está disponible.` y el handler global mantiene el 503.
- Se añadieron pruebas de categorías, saneamiento de `Exception.ToString()`,
  excepciones anidadas sintéticas y contrato HTTP 503.
- `CloudinaryPersistenceTests` captura la causa segura y muestra en el TRX
  `HTTP=<código o "sin respuesta">; Categoría=<categoría>; Detalle=<mensaje
  fijo>`. No imprime el mensaje crudo ni la excepción original.
- La limpieza de huérfanos no cambió: sigue usando el `public_id` exclusivo y
  el `finally` del test.

La limpieza del test ya era correcta:

- `public_id` exclusivo: `unihome/integration-tests/<GUID>`.
- El `public_id` se registra en `storageKey` inmediatamente después de la
  subida.
- El `finally` elimina exactamente ese `storageKey` y comprueba que la lectura
  posterior devuelve `null`.
- No se borra por prefijo, tag ni carpeta; no puede afectar otros recursos.
- Si la subida falla antes de asignar `storageKey`, no hay borrado amplio.

### 3.4 Instrucciones humanas exactas

No se debe modificar la clave Root ni usar credenciales productivas. En el
environment `cloudinary-integration`, usando una cuenta/product environment
exclusivamente de pruebas:

1. Confirmar que `CLOUDINARY_INTEGRATION_CLOUD_NAME` es el **cloud name** del
   product environment de pruebas, no el nombre de la cuenta ni una URL.
2. Confirmar que `CLOUDINARY_INTEGRATION_API_KEY` y
   `CLOUDINARY_INTEGRATION_API_SECRET` son una pareja generada en ese mismo
   product environment. No mezclar key/secret de otro environment.
3. En Cloudinary Console → Settings → API Keys, verificar que la key está
   **activa**. En el modelo de permisos vigente, una key nueva puede crearse
   sin rol y no tendrá permisos de Upload/Delete. Asignar únicamente el rol
   necesario en el environment de pruebas:
   - si el plan permite roles personalizados, limitar a Upload y Delete sobre
     `unihome/integration-tests`;
   - si solo hay roles de sistema, usar el rol de administración **solo dentro
     del product environment de pruebas aislado**, nunca en producción.
   - si se usa `Media Library User`, asignar los folder roles por Admin API;
     sin ellos la subida puede devolver 403.
4. Revisar restricciones de upload, strict transformations y límites del plan.
   Si strict transformations está activo, permitir la transformación
   `fl_strip_profile` en el environment de pruebas o desactivarlo solo allí.
5. Revisar que los secretos no tengan espacios o saltos de línea al final; si
   hay duda, regenerar la pareja y actualizar ambos secretos.
6. Reejecutar **solo Cloudinary**:

```powershell
gh workflow run ci.yml --repo unihome0412/unihome-backend `
  --ref ci/final-devsecops-hardening `
  -f deploy_to_azure=false `
  -f run_mongo_only=false `
  -f manual_controls="cloudinary"
```

El nuevo TRX mostrará, si el proveedor responde, el código y la categoría
segura, por ejemplo `Cloudinary rechazó la autenticación (HTTP 401)` o
`Cloudinary rechazó la autorización (HTTP 403)`. No mostrará el mensaje crudo
del proveedor. Con ese status se distingue credencial/pareja (401),
rol/folder/restricción (403), petición (400) o conectividad. No se debe ampliar
ningún permiso antes de ver ese status.

## 4. OCR documental dedicado

### 4.1 Job, paso y causa

- Workflow: `OCR documental M06 (manual, motor real)`.
- Job: `OCR real con Tesseract (sin servicios externos)`.
- Paso que falla: `Set up job`.
- Error exacto:
  `Unable to resolve action actions/upload-artifact@d3f86a106a0bac45b974a628896c90dbdf5c8093, unable to find version d3f86a106a0bac45b974a628896c90dbdf5c8093`.
- Causa raíz: se usó el SHA de `actions/download-artifact@v4.3.0` en el
  `uses` de `actions/upload-artifact`. GitHub no pudo resolver la acción antes
  de hacer checkout, instalar Tesseract, restaurar, compilar o ejecutar una
  sola prueba.
- No se generó artifact `ocr-documental-results`; no hay TRX de ese run.

### 4.2 Comparación con el CI que sí pasó

El run combinado `47960647714` ejecutó en `Build, formato y pruebas (.NET 10)`
las pruebas OCR reales sobre Linux y pasaron:

- 6 pruebas unitarias: `RealOcrTests`, `RealScannedPdfTests` y
  `OcrSecurityTests.TimeoutOcrEnUnix_MataElProcesoYNoDejaTemporales`.
- 1 prueba de integración: `RealOcrVerificationEndpointTests`.
- Total: **7/7 aprobadas, 0 omitidas**.
- Tesseract, Tesseract `eng`/`spa`, Poppler y las rutas ya estaban cubiertos
  por el CI principal.
- El workflow dedicado ya tenía los filtros, el TRX, el namespace XML, la
  exigencia de timeout exactamente 1 y la comprobación de al menos 5 pruebas
  reales. El único defecto demostrado era el pin de la acción.

### 4.3 Corrección local

- `actions/upload-artifact` se fijó en
  `ea165f8d65b6e75b540449e92b4886f43607fa02` (v4), el mismo pin válido que ya
  usa `ci.yml`.
- El input `ref` ahora exige un SHA exacto de 40 hex; se valida antes del
  checkout y se comprueba `git rev-parse HEAD` después.
- La concurrencia usa el SHA solicitado, no la rama.
- No se cambiaron límites de OCR, timeout, filtros, limpieza temporal ni
  política de verificación.
- No se hardcodearon datos del INE.
- No se deshabilitó el timeout Unix.
- No se convirtieron pruebas omitidas en aprobadas.

### 4.4 Reejecución exacta

Después del commit/push del candidato:

```powershell
gh workflow run ocr-documental.yml --repo unihome0412/unihome-backend `
  --ref ci/final-devsecops-hardening `
  -f ref=<SHA_DE_40_HEX_DEL_CANDIDATO>
```

La ejecución correcta debe mostrar 7 pruebas OCR reales, 0 omitidas, 0
fallidas, y publicar `ocr-documental-results`.

## 5. Quality Gate y `manual_controls`

### 5.1 Causa raíz

`manual_controls="mongo,mutation,zap,restler,cloudinary"` seleccionó los jobs
en el workflow, pero `tools/ci/hardening.py` no recibía ni interpretaba ese
input. Solo miraba variables históricas. Como
`UNIHOME_ENABLE_CLOUDINARY_INTEGRATION` no estaba en `true`:

- Cloudinary se ejecutó por la selección explícita.
- El gate lo consideró **no exigido**.
- `Quality Gate` y `Hardening Report` pasaron aunque Cloudinary falló.

El artifact `unihome-hardening-report` del run fallido lo evidencia:
`cloudinary-integration | failure | no`.

### 5.2 Corrección local

- `tools/ci/hardening.py` recibe `MANUAL_CONTROLS` y distingue:
  - vacío: fallback histórico por variables;
  - `none`: ningún control manual;
  - lista explícita: solo esos controles son obligatorios, aunque la variable
    histórica esté apagada;
  - un control solicitado que falle, se cancele, se omita o falte bloquea;
  - un control no solicitado puede omitirse;
  - un token desconocido bloquea;
  - `run_mongo_only=true` con controles incompatibles bloquea.
- `pr-quality-gate` y `hardening-report` reciben `MANUAL_CONTROLS` y
  `RUN_MONGO_ONLY`.
- Los PR ordinarios conservan su comportamiento porque `manual_controls` solo
  se evalúa en `workflow_dispatch`.
- No se añadió ninguna ruta de despliegue.

### 5.3 Evidencia local de la corrección

Con el `NEEDS_JSON` reconstruido del run combinado, el estado real de los jobs
y `manual_controls=mongo,mutation,zap,restler,cloudinary`:

```text
Quality Gate: FAIL
cloudinary-integration: esperado success; encontrado failure
gate_exit=1
```

Con el fallback histórico (sin `manual_controls`) y la variable de Cloudinary
apagada, el comportamiento antiguo reproducía el falso positivo:

```text
Quality Gate: PASS
cloudinary-integration | failure | no
gate_exit=0
```

La simulación del run obligatorio de PR (`pull_request`, manuales skipped,
variables históricas apagadas) sigue dando `Quality Gate: PASS`: los controles
no solicitados no bloquean un PR ordinario. La corrección está cubierta por 59
pruebas de `test_hardening.py` y las pruebas de contrato del workflow. La
reejecución remota sigue pendiente.

## 6. Motivo real de `BLOCKED`

Consultas realizadas:

- PR #103: **16 checks en success, 7 skipped, 0 failed, 0 pendientes**;
  `mergeStateStatus=BLOCKED`, `mergeable=MERGEABLE`,
  `reviewDecision=null`, `reviewRequests=[]`, `reviewThreads=0`.
- `gh pr checks 103 --required`: 4 checks, todos `pass`:
  `Build, formato y pruebas (.NET 10)`, `CodeQL - análisis C#`,
  `Dependencias vulnerables (dotnet list package)` y
  `Gitleaks - historial completo`.
- `gh api repos/.../rules/branches/main` y `repos/.../rulesets`: sin reglas
  legibles.
- `repos/.../branches/main/protection`: 404 con el token actual; limitación de
  permisos, no se modificó nada.
- `repos/.../deployments?sha=cc75af...`: deployment
  `8365565765`, environment `cloudinary-integration`, estado **failure** a las
  `2026-12-08T01:14:10Z`.
- La página del PR muestra: `This branch had an error being deployed - 1 failed
  deployment` para `cloudinary-integration`.

Por tanto, el bloqueo real es el **deployment fallido al environment
`cloudinary-integration` en el SHA `cc75af93`**, arrastrado por el fallo de la
prueba Cloudinary. No es un check requerido fallido, no es una revisión
pendiente y no hay conversaciones sin resolver. El environment no tiene reglas
de protección visibles. No se modificaron rulesets ni branch protection.

Para desbloquearlo se necesita un deployment exitoso al mismo environment y
SHA, lo que ocurrirá cuando la prueba Cloudinary pase en una reejecución
focalizada. No se autoriza `--admin`, bypass ni cambio de protección.

## 7. Evidencia de controles aprobados

### 7.1 MongoDB y M16

Artifact `mongodb-ci-results`, MongoDB **8.0.34**, base
`unihome_ci_verificacion`:

- 24 pruebas ejecutadas, 24 aprobadas, 0 fallidas, 0 omitidas.
- 12.66 s.
- Inicialización M01-001 a M16-001 correcta.
- M16-001: registrada, checksum correcto, índices correctos, 0 escrituras
  pendientes, `data_protection_keys` creada.
- Segunda verificación M16-001: `VÁLIDO`, 0 pendientes.
- M15-001: `VÁLIDO`.
- El run usa la versión exacta de CI, 8.0.34 (no la 8.0.37 local).

M16 queda **acreditado en MongoDB efímero de CI**. Siguen pendientes las
pruebas de permisos insuficientes, fallo parcial y persistencia en Atlas real.

### 7.2 Stryker.NET

Artifact `stryker-mutation-report`:

| Métrica | Valor |
|---|---:|
| Mutantes en el reporte | 1396 |
| Evaluados | 1055 |
| Detectados (killed + timeout) | 637 |
| Sobrevivientes | 316 |
| Sin cobertura | 102 |
| Ignorados | 161 |
| Errores de compilación | 180 |
| Errores de ejecución | 0 |
| Mutation score | **60.38%** |
| Umbral CI | 60% |

Resultado: **PASS** con margen de 0.38 puntos. Los 180 `CompileError` no se
cuentan como evaluados; el gate solo exige 0 errores de ejecución y score
mínimo.

### 7.3 ZAP

Artifact `dast-zap-results`, ZAP 2.17.0 fijado por digest:

- Objetivo aislado `http://127.0.0.1:5088`, sin Azure/Atlas/Brevo.
- Baseline pasivo; sin Active Scan, sin `-I`, sin listas de exclusión.
- **80/80 operaciones OpenAPI visitadas**, 0 rutas faltantes.
- 167 mensajes escaneados.
- Critical 0, High 0, Medium 1 (2 instancias), Low 0, Informational 2
  (6 instancias).
- Medium: `CSP: style-src unsafe-inline`, aceptado y documentado.
- Sin errores técnicos.
- Resultado global `WARN` por el Medium aceptado; el job terminó success.

### 7.4 RESTler

Artifact `restler-fuzzing-results`, RESTler v9.3.1:

- Compilación, TestMain, TestLogout, TestDelete y fuzz-lean con exit 0.
- 80 rutas/operaciones, 80/80 intentadas, 0 operaciones faltantes.
- 47 operaciones con 2xx; 33 sin 2xx obligatorio por autenticación/estado,
  pero todas fueron ejercitadas.
- 5,789 solicitudes observadas y 142 secuencias.
- Códigos HTTP observados: 200, 201, 202, 204, 400, 401, 403, 404, 409, 429,
  503.
- 2 respuestas 503 esperadas en los endpoints de IA externa
  (`/asistente/redaccion-espacio` y `/exploracion/busqueda-ia`).
- 0 respuestas 5xx inesperadas.
- 4 entradas de bug bucket, todas `main_driver_503` esperadas; 0 bugs
  inesperados.
- Resultado global `WARN` por los 503 externos aceptados; el job terminó
  success.

### 7.5 SonarCloud, Semgrep, Trivy, SBOM y pruebas

| Control | Evidencia |
|---|---|
| SonarCloud PR | Quality Gate **OK**; new coverage **83.2%**; new security rating **A (1)**; new reliability **1**; new maintainability **1**; duplicación nueva **0.0%**; hotspots revisados **100%**. 2 code smells INFO (`ASP0027`, `CA1859`). |
| CodeQL | Run `47960467744`: **SUCCESS**. |
| Semgrep | 562 archivos, 0 hallazgos, 0 errores, 0 `PartialParsing`; allowlist vacía. |
| Trivy | 4 resultados, 133 vulnerabilidades: 121 Medium, 12 Low, **0 Critical/High**. |
| SBOM | CycloneDX 1.7, 223 componentes; SHA-256 `58166a3d787d67e3d109510662d4e6c8f10e6fddddd0ef5cee91618f0e32c584` para la imagen `cc75af93`. |
| Imagen | `image-identity.json` con commit `cc75af93`, schema 2, digest de índice/config. |
| .NET unitarias | 1,520 ejecutadas/aprobadas, 0 fallidas. |
| .NET integración | 586 total, 562 ejecutadas/aprobadas, 24 omitidas, 0 fallidas. |
| OpenAPI | 66/66 contratos. |
| Gitleaks | Historial completo (239 commits), 0 findings. |
| Gitleaks worktree | 2 falsos positivos históricos ya documentados, 0 nuevos. |
| Paquetes vulnerables | 4 entradas en el reporte, sin bloqueo del job. |

## 8. Puntuación DevSecOps

Se mantiene la matriz de 25 controles. Los únicos cambios acreditados por la
evidencia remota del 2026-12-08 son:

| # | Control | Antes | Ahora | Evidencia |
|---:|---|---|---|---|
| 15 | DAST OWASP ZAP | PARTIAL | **PASS** | 80/80, 0 Critical/High, 1 Medium aceptado, artifact real |
| 16 | Fuzzing RESTler | PARTIAL | **PASS** | 80/80, 5,789 solicitudes, 0 5xx inesperados, 0 bugs inesperados |

No se acreditan Cloudinary, OCR dedicado, gate corregido sin rerun, firma OCI,
observabilidad desplegada, reconciliación productiva ni M16 en Atlas.

Cálculo:

```text
20 PASS + 3 PARTIAL x 0.5 + 2 FAIL x 0
= 20 + 1.5 + 0
= 21.5 / 25
= 86%
```

Controles que siguen sin PASS completo:

- #17 Pact: FAIL (sin contratos reales).
- #20 Despliegue por digest: PARTIAL (reconciliación productiva `NV`).
- #23 Gestión de secretos: PARTIAL (sin Key Vault/HSM ni rotación automática).
- #24 Observabilidad: PARTIAL (Bicep preparado, no desplegado).
- #25 Firma/atestación OCI: FAIL (no ejecutada).

```text
DEVSECOPS_ACREDITADO = 86%
DEVSECOPS_PROYECTADO = 94% condicionado
```

El 94% sigue condicionado a #20 + observabilidad desplegada + firma OCI real.
No se suman puntos por los jobs verdes de Cloudinary/OCR ni por la corrección
local del gate.

## 9. Inventario de cambios locales

- `.github/workflows/ci.yml`: `MANUAL_CONTROLS` en ambos gates.
- `.github/workflows/ocr-documental.yml`: pin válido de `upload-artifact`,
  input SHA exacto, validación previa y posterior al checkout, concurrencia
  por SHA.
- `src/UniHome.Application/Identity/Exceptions/StorageUnavailableException.cs`:
  constructor con causa interna.
- `src/UniHome.Infrastructure/Storage/CloudinaryPhotoClient.cs`: conserva el
  status real y descarta el mensaje y la excepción original.
- `src/UniHome.Infrastructure/Storage/CloudinaryProviderException.cs`: estado
  HTTP, categoría fija y mensajes internos seguros; sin `InnerException`.
- `src/UniHome.Infrastructure/Storage/CloudinaryUnitPhotoStorage.cs`: conserva
  únicamente la causa segura.
- `tests/UniHome.UnitTests/Infrastructure/CloudinaryUnitPhotoStorageTests.cs`:
  exige categoría/status seguro y mensaje público.
- `tests/UniHome.UnitTests/Infrastructure/CloudinaryDiagnosticSafetyTests.cs`:
  pruebas negativas de secretos, `Exception.ToString()`, excepciones anidadas
  y contrato HTTP 503.
- `tools/ci/hardening.py`: evaluación de `manual_controls`.
- `tools/ci/test_hardening.py`: pruebas positivas/negativas del gate.
- `tools/ci/test_ci_security.py`: contratos del gate y pin/ SHA exacto de OCR.
- `docs/cierre-final-certificacion-pr103.md`: este informe.
- `docs/cierre-final-prepublicacion.md`: actualización de estado.
- `Memoria.md`: registro de la certificación remota.

## 10. Validación local ejecutada

| Prueba | Resultado |
|---|---|
| `python -m unittest tools/ci/test_hardening.py` | **59/59 OK** |
| `python -m unittest tools/ci/test_ci_security.py` | **43/43 OK** |
| Suite completa `tools/ci` | **479 consideradas, 477 aprobadas, 2 omitidas, 0 fallidas** |
| Build Release `-warnaserror` | PASS, 0 advertencias, 0 errores |
| `dotnet format --verify-no-changes` | PASS |
| `CloudinaryUnitPhotoStorageTests` | **10/10** |
| Pruebas Cloudinary focalizadas | **40/40** (incluye saneamiento y handler 503) |
| `RegisterWithoutStorageTests` (HTTP 503 real) | **1/1** |
| YAML de los 7 workflows | PASS |
| Simulación del gate con el run fallido | **FAIL esperado**, solo Cloudinary |
| Simulación del gate con `manual_controls=none` | PASS, sin exigir manuales |

No se repitieron las 2,104 pruebas locales ni las 15 simulaciones porque los
cambios son de CI, diagnóstico Cloudinary y pruebas del gate.

## 11. Staging y commit humano (no ejecutado)

```powershell
git status --short --branch
git diff --check
git diff --stat

git add .github/workflows/ci.yml `
  .github/workflows/ocr-documental.yml `
  src/UniHome.Application/Identity/Exceptions/StorageUnavailableException.cs `
  src/UniHome.Infrastructure/Storage/CloudinaryPhotoClient.cs `
  src/UniHome.Infrastructure/Storage/CloudinaryProviderException.cs `
  src/UniHome.Infrastructure/Storage/CloudinaryUnitPhotoStorage.cs `
  tests/UniHome.IntegrationTests/CloudinaryPersistenceTests.cs `
  tests/UniHome.UnitTests/TestSupport/CloudinaryTestDoubles.cs `
  tests/UniHome.UnitTests/Infrastructure/CloudinaryUnitPhotoStorageTests.cs `
  tests/UniHome.UnitTests/Infrastructure/CloudinaryDiagnosticSafetyTests.cs `
  tools/ci/hardening.py `
  tools/ci/test_hardening.py `
  tools/ci/test_ci_security.py `
  docs/cierre-final-certificacion-pr103.md `
  docs/cierre-final-prepublicacion.md `
  Memoria.md

git diff --cached --stat
git commit -m "fix(ci): corregir OCR, gate manual y diagnostico Cloudinary"
```

No se ejecutó el commit ni el push.

## 12. Comandos de reejecución focalizada

Tras el commit/push:

```powershell
# 1. Solo Cloudinary, para obtener el status exacto del proveedor.
gh workflow run ci.yml --repo unihome0412/unihome-backend `
  --ref ci/final-devsecops-hardening `
  -f deploy_to_azure=false `
  -f run_mongo_only=false `
  -f manual_controls="cloudinary"

# 2. Solo OCR dedicado, con el SHA exacto del candidato.
gh workflow run ocr-documental.yml --repo unihome0412/unihome-backend `
  --ref ci/final-devsecops-hardening `
  -f ref=<SHA_DE_40_HEX_DEL_CANDIDATO>

# 3. Certificación combinada final, después de que Cloudinary pase.
gh workflow run ci.yml --repo unihome0412/unihome-backend `
  --ref ci/final-devsecops-hardening `
  -f deploy_to_azure=false `
  -f run_mongo_only=false `
  -f manual_controls="mongo,mutation,zap,restler,cloudinary"
```

No usar `gh run rerun` ni `--admin`. No se ejecutaron estos comandos.

## 13. Estado final solicitado

```text
CI_OBLIGATORIO = PASS (run 47960467786, PR; 4/4 checks requeridos PASS)
CODEQL = PASS (run 47960467744)
MONGODB = PASS_ACREDITADO (24/24, MongoDB 8.0.34, 12.66 s)
M16 = PASS_ACREDITADO (M16-001 apply/verify; data_protection_keys)
STRYKER = PASS (60.38%, umbral 60%)
ZAP = PASS/WARN (80/80, 0 Critical/High, 1 Medium aceptado)
RESTLER = PASS/WARN (80/80, 5,789 solicitudes, 0 5xx/bugs inesperados)
CLOUDINARY_CAUSA_RAIZ = UPLOAD_RECHAZADO_POR_CLOUDINARY; status/mensaje no preservados en el run histórico
CLOUDINARY_CORRECCION = DIAGNOSTICO_ESTRUCTURADO_SEGURO; RERUN_CLOUDINARY_PENDIENTE
OCR_CAUSA_RAIZ = PIN_INVALIDO_DE_UPLOAD_ARTIFACT (SHA de download-artifact)
OCR_CORRECCION = PIN_CORREGIDO + SHA_EXACTO_VALIDADO; RERUN_OCR_PENDIENTE
MANUAL_CONTROLS_GATE = CORREGIDO_LOCAL; RERUN_PENDIENTE
PR_BLOCKED_CAUSA = DEPLOYMENT_FALLIDO_A_CLOUDINARY_INTEGRATION (deployment 8365565765) EN cc75af93; checks requeridos 4/4 PASS
DEVSECOPS_ACREDITADO = 86%
DEVSECOPS_PROYECTADO = 94% condicionado
CANDIDATO_PARA_PUSH = READY (cambios locales listos; push no ejecutado)
CANDIDATO_PARA_MERGE = BLOCKED
DESPLIEGUE = NO_AUTORIZADO
CAMBIOS_REMOTOS = NINGUNO
```

### 13.1 Resultado del ajuste de seguridad

```text
DIAGNOSTICO_HTTP_CLOUDINARY = PASS
SANEAMIENTO_EXCEPCIONES = PASS
EXPOSICION_DE_SECRETOS_EN_PRUEBAS = 0
CONTRATO_HTTP_503 = PRESERVADO
PRUEBAS_FOCALIZADAS = 40/40 Cloudinary (incluye handler 503 y Exception.ToString con anidamiento) + 1/1 HTTP 503 real (RegisterWithoutStorageTests)
COMPILACION = PASS
CANDIDATO_PARA_COMMIT = READY
CAMBIOS_REMOTOS = NINGUNO
```

El contrato 503 se comprobó en dos niveles: el handler global (503,
`application/problem+json`, título `Servicio no disponible.`, sin detalle
Cloudinary) y el endpoint real de registro sin almacenamiento
(`RegisterWithoutStorageTests`: 503, ProblemDetails, traceId, sin stack ni
cadenas Mongo). No cambió el mensaje público.

Las 2 coincidencias de Gitleaks worktree (`infra/main.bicep:52` y
`PasswordRecoveryOptionsTests.cs:33`) son los falsos positivos históricos ya
documentados; no provienen de este ajuste. Las pruebas sintéticas de Cloudinary
no exponen ningún valor: `EXPOSICION_DE_SECRETOS_EN_PRUEBAS = 0`.

## 14. Limitaciones declaradas

- No se accedió a los valores de los secretos Cloudinary.
- No se pudo distinguir el HTTP exacto de Cloudinary en el run histórico. La
  corrección local conserva el status y la categoría segura, pero descarta
  deliberadamente el mensaje crudo y la excepción original.
- No se reejecutó ningún workflow remoto ni la prueba Cloudinary real;
  Cloudinary y OCR quedan pendientes de confirmación.
- La protección de `main` no fue legible completamente con el token actual
  (404 en el endpoint de protección); no se modificó.
- No se acreditó el deployment, la firma OCI ni la observabilidad desplegada.
