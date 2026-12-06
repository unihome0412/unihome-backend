# Cierre final de integración - Certificación del candidato previo a PR

Fecha: 2026-12-06 (hora del centro de México).
Repositorio: `unihome-backend-devsecops-final`.
Rama: `ci/final-devsecops-hardening`.
Alcance: certificación local de la integración A+B. No es una auditoría nueva ni
un paquete de funcionalidades.

No se modificó Android, Azure, ACR, Atlas, Redis, Cloudinary ni el remoto de
GitHub. No se ejecutó commit, push, PR, merge remoto ni despliegue. No se usaron
secretos reales. El worktree de la sesión A no se tocó.

## 1. Verificación Git

| Dato | Valor |
|---|---|
| Commit base | `4638379692c9dae86c0563bb56ac6016533045ac` |
| Commit sesión A | `8e8b851bf9a394d4570ff00a8806770c6aa89780` |
| Commit sesión B | `16a2f6cb2535a258fb77777b4aec545d595e103d` |
| Merge integrado (HEAD) | `d4dec52779dd12140684f3bb711642ee33d248e5` |
| Asunto HEAD | `merge: integrar seguridad funcional OCR y DevSecOps final` |
| A es ancestro de HEAD | **Sí** (`git merge-base --is-ancestor` exit 0) |
| B es ancestro de HEAD | **Sí** (`git merge-base --is-ancestor` exit 0) |
| `git diff --check base..HEAD` | **PASS**, sin errores |
| `git diff --stat base..HEAD` | **68 archivos, +8748, -268** |
| Cambios remotos | **NINGUNO** |

El merge conserva íntegramente ambos linajes:

```text
*   d4dec52 merge: integrar seguridad funcional OCR y DevSecOps final
|\
| * 8e8b851 security: endurecer API, OCR y compatibilidad distribuida
* | 16a2f6c ci: fortalecer DevSecOps y preparar redundancia Azure
|/
*   4638379 Merge pull request #102 from unihome0412/feat/verification-auto-decision
```

## 2. Evidencias previas y atribución

Se consultaron `docs/cierre-final-sesion-a.md` y
`docs/cierre-final-sesion-b.md`. Los resultados históricos (2072 pruebas .NET,
435 Python, 80/80 endpoints, OCR Windows 6/6, Semgrep 562/0/0, Data Protection,
M16, firma local, Bicep/YAML y segunda réplica preparada) se tomaron como
evidencia previa, no como certificación automática del SHA integrado. Este
informe contiene solo ejecuciones realizadas sobre `d4dec52` o sobre sus
archivos integrados.

## 3. Inventario consolidado

El merge incorpora **40 archivos modificados y 28 nuevos** (68 en total).
Adicionalmente, esta certificación genera `docs/cierre-final-integracion.md` y
modifica cuatro archivos de integración (sección 4).

| Área | Archivos | Contenido |
|---|---:|---|
| CI/CD | 3 | `ci.yml`, `ocr-documental.yml`, `production-drift.yml` |
| Documentación de sesiones | 2 | `cierre-final-sesion-a.md`, `cierre-final-sesion-b.md` |
| Infraestructura | 7 | Bicep principal y observabilidad, parámetros de ejemplo, KQL y runbooks |
| Producción | 25 | API, OCR, Data Protection, M16, push, plantillas, rate limiting y configuración |
| Pruebas .NET | 17 | Unitarias e integración de Data Protection, M16, OCR, seguridad, push y contratos |
| Herramientas CI | 14 | Firma, drift, M16, resumen Mongo, guards, pruebas y documentación Semgrep |

Producción:

```text
src/UniHome.Api/Program.cs
src/UniHome.Api/appsettings.json
src/UniHome.Application/Ai/SearchAssistantService.cs
src/UniHome.Application/Verification/AutoDecision/AutomaticVerificationPolicy.cs
src/UniHome.Infrastructure/Analysis/AnalysisTemporaryDirectory.cs
src/UniHome.Infrastructure/Analysis/LocalDocumentAnalyzer.cs
src/UniHome.Infrastructure/Analysis/PdfInspector.cs
src/UniHome.Infrastructure/Analysis/PdfRasterizer.cs
src/UniHome.Infrastructure/Analysis/TesseractCliOcrEngine.cs
src/UniHome.Infrastructure/Configuration/DocumentAnalysisOptions.cs
src/UniHome.Infrastructure/DependencyInjection.cs
src/UniHome.Infrastructure/Email/PasswordResetEmailTemplate.cs
src/UniHome.Infrastructure/Email/VerificationEmailTemplate.cs
src/UniHome.Infrastructure/Persistence/Mongo/AdminAudit/MongoAdminAuditMigration.cs
src/UniHome.Infrastructure/Persistence/Mongo/Migrations/MongoDataProtectionMigration.cs
src/UniHome.Infrastructure/Persistence/Mongo/Migrations/MongoMigrationRegistry.cs
src/UniHome.Infrastructure/Persistence/Mongo/MongoIdentitySchemaGuard.cs
src/UniHome.Infrastructure/Persistence/Mongo/Properties/MongoPropertyRepository.cs
src/UniHome.Infrastructure/Push/PushNotificationQueue.cs
src/UniHome.Infrastructure/Push/PushNotificationWorker.cs
src/UniHome.Infrastructure/Security/DataProtectionKeyCipher.cs
src/UniHome.Infrastructure/Security/DataProtectionKeyRingOptions.cs
src/UniHome.Infrastructure/Security/DataProtectionXmlRepository.cs
src/UniHome.Infrastructure/Security/IDataProtectionKeyStore.cs
src/UniHome.Infrastructure/Security/MongoDataProtectionKeyStore.cs
```

Pruebas:

```text
tests/UniHome.IntegrationTests/AuthRateLimitTests.cs
tests/UniHome.IntegrationTests/DataProtectionStartupTests.cs
tests/UniHome.IntegrationTests/ProductionApiFactory.cs
tests/UniHome.IntegrationTests/RateLimitedApiFactory.cs
tests/UniHome.IntegrationTests/SecurityEndpointMatrixTests.cs
tests/UniHome.IntegrationTests/VerificationAutoDecisionEndpointTests.cs
tests/UniHome.IntegrationTests/VerificationEndpointTests.cs
tests/UniHome.UnitTests/Application/AutomaticVerificationTests.cs
tests/UniHome.UnitTests/Application/UnitPhotosControllerTests.cs
tests/UniHome.UnitTests/Infrastructure/DataProtectionKeyRingTests.cs
tests/UniHome.UnitTests/Infrastructure/DataProtectionRegistrationTests.cs
tests/UniHome.UnitTests/Infrastructure/MongoMigrationRegistryTests.cs
tests/UniHome.UnitTests/Infrastructure/OcrSecurityTests.cs
tests/UniHome.UnitTests/Infrastructure/PushNotificationQueueTests.cs
tests/UniHome.UnitTests/Infrastructure/VerificationOptionsTests.cs
tests/UniHome.UnitTests/UniHome.UnitTests.csproj
tests/UniHome.UnitTests/packages.lock.json
```

Infraestructura y CI:

```text
infra/main.bicep
infra/main.parameters.example.json
infra/observability.bicep
infra/observability.parameters.example.json
infra/runbooks/dos-replicas.kql
infra/runbooks/generar-data-protection-key.ps1
infra/runbooks/habilitar-dos-replicas.ps1
.github/workflows/ci.yml
.github/workflows/ocr-documental.yml
.github/workflows/production-drift.yml
tools/UniHome.MongoMigrator/README.md
tools/ci/hardening.py
tools/ci/image_signing.py
tools/ci/mongo_ci_summary.py
tools/ci/production_drift.py
tools/ci/test_azure_cd_workflow.py
tools/ci/test_ci_security.py
tools/ci/test_hardening.py
tools/ci/test_image_signing.py
tools/ci/test_m16_migration.py
tools/ci/test_mongo_ci_summary.py
tools/ci/test_production_drift.py
tools/ci/test_replica_observability.py
tools/semgrep/README.md
```

## 4. Correcciones de integración

No se modificó código productivo (`src/`) durante esta certificación. El merge
A+B compiló y pasó las suites sin correcciones funcionales.

### 4.1 Cierre de la allowlist Semgrep

La ejecución real confirmó **0 `PartialParsing`**. Se retiraron las seis
entradas obsoletas de `tools/semgrep/partial-parsing-allowlist.txt`; la lista
quedó vacía con la explicación de por qué. No se eliminó ninguna otra entrada y
no se añadieron exclusiones.

### 4.2 Corrección real del gate OCR

Al validar el TRX se encontró un defecto de integración: el workflow buscaba
`Counters` sin el namespace de TRX, por lo que un TRX válido se habría
interpretado como “Sin contadores”. Se corrigió en los dos bloques del gate:

```python
ns = "{http://microsoft.com/schemas/VisualStudio/TeamTest/2010}"
counters = root.find(f".//{ns}Counters")
```

Además se añadió la comprobación de que el TRX corresponda exactamente a
`TimeoutOcrEnUnix_MataElProcesoYNoDejaTemporales`, no solo al conteo. Esto
refuerza el gate, no lo debilita.

### 4.3 Documentación Semgrep

`tools/semgrep/README.md` se actualizó para dejar de describir la limitación
como vigente y documentar el cierre real, la allowlist vacía y el historial de
los seis archivos corregidos.

## 5. Validación consolidada

| # | Validación | Resultado |
|---:|---|---|
| 1 | `dotnet restore UniHome.Backend.slnx --locked-mode` | **PASS** |
| 2 | Compilación Release con `-warnaserror` | **PASS**: 0 advertencias, 0 errores |
| 3 | `dotnet format --verify-no-changes` | **PASS** |
| 4 | Pruebas unitarias .NET | **PASS**: 1510 aprobadas, 1 omitida, 0 fallos |
| 5 | Pruebas de integración locales | **PASS**: 562 aprobadas, 24 omitidas, 0 fallos |
| 6 | OpenAPI y contratos (filtro CI) | **PASS**: 66/66 |
| 7 | Suite Python `tools/ci` | **PASS**: 435 consideradas, 433 aprobadas, 2 omitidas, 0 fallos |
| 8 | Semgrep real | **PASS**: 562 archivos, 0 hallazgos, 0 `PartialParsing` |
| 9 | YAML de los 6 workflows | **PASS** |
| 10 | Bicep local | **PASS**: `main.bicep` y `observability.bicep` |
| 11 | Runbooks PowerShell | **PASS**: ambos parsean |
| 12 | Secretos y `git diff --check` | **PASS local**; Gitleaks remoto pendiente |

### 5.1 Totales .NET

- Unitarias: **1510 aprobadas, 0 fallos, 1 omitida, 1511 totales**.
- Integración: **562 aprobadas, 0 fallos, 24 omitidas, 586 totales**.
- Total: **2072 aprobadas, 0 fallos, 25 omitidas, 2097 totales**.

Clasificación de omitidas:

- 1 unitaria: `TimeoutOcrEnUnix_MataElProcesoYNoDejaTemporales`, que solo se
  ejecuta en Linux.
- 23 de integración: pruebas `[MongoIntegrationFact]` contra MongoDB real.
- 1 de integración: `[CloudinaryIntegrationFact]` contra Cloudinary real.

No se ejecutaron contra Atlas ni contra Cloudinary; no se reportan como
aprobadas. La cobertura local equivalente se ejecutó con Tesseract/Poppler
reales en Windows: **6/6 pruebas OCR** (5 unitarias + 1 integración), sin
omisiones.

### 5.2 Totales Python

- **435 pruebas consideradas**.
- **433 aprobadas**.
- **2 omitidas**: creación de symlinks no permitida en Windows
  (`test_semgrep_guard.ConfinementTests`).
- **0 fallos**.

No se instaló ninguna herramienta global. Semgrep se ejecutó desde el venv
temporal ya existente.

## 6. Semgrep - cierre definitivo

Comando real ejecutado sobre el candidato integrado:

```powershell
semgrep scan --config p/security-audit --config p/csharp --config p/secrets `
  --error --metrics=off --json --output reports/semgrep.json src
```

Resultado:

| Métrica | Valor |
|---|---|
| Archivos escaneados | 562 |
| Reglas ejecutadas | 66 |
| Hallazgos | 0 |
| Errores | 0 |
| `PartialParsing` | **0** |
| Archivos C# elegibles/analizados | 550/550 |
| Allowlist | **VACÍA** |

Los seis archivos corregidos están incluidos en el reporte:

```text
src/UniHome.Api/Program.cs
src/UniHome.Application/Ai/SearchAssistantService.cs
src/UniHome.Infrastructure/Email/PasswordResetEmailTemplate.cs
src/UniHome.Infrastructure/Email/VerificationEmailTemplate.cs
src/UniHome.Infrastructure/Persistence/Mongo/AdminAudit/MongoAdminAuditMigration.cs
src/UniHome.Infrastructure/Persistence/Mongo/Properties/MongoPropertyRepository.cs
```

Evidencia del gate:

- Con la allowlist antigua, `semgrep_guard.py` falló correctamente indicando
  entradas obsoletas.
- Con la allowlist vacía: `550 C# elegibles, 550 analizados, 0 parciales`,
  **PASS**.
- Se inyectó un `PartialParsing` sintético en el reporte: el guard **falló**
  con “parsing parcial nuevo no justificado”; restaurado el reporte, volvió a
  **PASS**.
- Fixture inseguro: 1 hallazgo
  `csharp.lang.security.insecure-deserialization.binary-formatter...`.
- Fixture seguro: 0 hallazgos.
- `test_semgrep_guard.py`: **71 pruebas, 0 fallos, 2 omitidas por symlinks**.

No se añadieron exclusiones ni `nosemgrep`.

## 7. MongoDB M16 y Data Protection

| Componente | Estado |
|---|---|
| `MongoDataProtectionMigration` | Integrada, aditiva, sin índices ni borrados |
| `MongoMigrationRegistry` | M16-001 registrada como decimoquinta migración |
| `MongoIdentitySchemaGuard` | Incluye `data_protection_keys` |
| Workflow Mongo efímero | Inicializa y verifica M16-001 |
| DAST ZAP | Inicializa y verifica M16-001 en base aislada |
| RESTler | Inicializa y verifica M16-001 en base aislada |
| Resumen TRX | Exige 23 pruebas Mongo reales |
| `DataProtection__KeyEncryptionKey` | Variable y secreto declarados en Bicep |
| Runbook de 2 réplicas | Exige secreto y variable antes de escalar |

Pruebas ejecutadas:

- `test_m16_migration.py`: **8/8**, sin omisiones. Las dos pruebas de código
  fuente que antes se omitían por ausencia de archivos de la sesión A ahora se
  ejecutan.
- `test_mongo_ci_summary.py`: **7/7**.
- Pruebas .NET de Data Protection y M16 dentro de las 2072 aprobadas.

Bases sintéticas de CI:

```text
Mongo CI:      unihome_ci_verificacion  (127.0.0.1, sin credenciales)
ZAP:           unihome_dast             (127.0.0.1, sin credenciales)
RESTler:       unihome_restler          (127.0.0.1, sin credenciales)
```

No se ejecutó M16 en Atlas ni se usó ninguna cadena de producción. La clave de
Data Protection no se generó ni se configuró en Azure; solo existen el
placeholder y el procedimiento seguro de generación.

## 8. OCR Linux

El workflow `ocr-documental.yml` instala Tesseract, modelos `eng`/`spa` y
Poppler reales. El gate:

- Falla si la prueba no existe en el SHA.
- Ejecuta el filtro exacto de `TimeoutOcrEnUnix_MataElProcesoYNoDejaTemporales`.
- Falla si no se genera el TRX.
- Falla si el TRX no contiene `Counters`.
- Falla si `executed != 1`, `notExecuted != 0` o `failed != 0`.
- Falla si el nombre de la prueba del TRX no es el esperado.
- Falla si no se ejecutan al menos 5 pruebas OCR reales o si alguna se omite.

Se validó el código Python embebido del workflow extrayéndolo del YAML y
ejecutándolo contra TRX sintéticos:

| Caso | Resultado esperado | Resultado real |
|---|---|---|
| TRX válido, 1 ejecutada | PASS | PASS |
| TRX de otra prueba | FAIL | FAIL |
| TRX con prueba omitida | FAIL | FAIL |
| TRX con prueba fallida | FAIL | FAIL |
| Sin TRX | FAIL | FAIL |

La prueba Linux real **no se ejecutó en Windows** y queda pendiente de GitHub
Actions. La evidencia Windows actual sí se ejecutó: 6/6 OCR reales.

## 9. CI/CD y cadena de suministro

| Control | Estado local | Evidencia |
|---|---|---|
| CI de PR sin despliegue | PASS | `test_azure_cd_workflow` y `test_ci_security` |
| Push/merge sin promoción automática | PASS | deploy solo `workflow_dispatch` en `main` |
| Aprobación humana para desplegar | PASS | input manual, variable CD y environment `azure-dev` |
| Firma Cosign por digest | Implementada, no ejecutada | workflow y `test_image_signing` 29/29 |
| Atestación vinculada al SHA | Implementada, no ejecutada | procedencia exige commit, run, digest y SBOM |
| Permisos mínimos | PASS | `contents: read`; `id-token: write` solo en deploy/drift |
| Identidad OIDC estricta | PASS | identidad y emisor exactos en workflow y verificador |
| SBOM CycloneDX | PASS local de código | generación CI pendiente |
| Trivy CRITICAL/HIGH corregibles | PASS local de código | ejecución CI pendiente |
| Dockle | PASS local de código | ejecución CI pendiente |
| Escalado preservado al cambiar imagen | PASS | gate antes/después y rollback en deploy |
| ZAP y RESTler aislados | PASS estático | solo manual, ramas autorizadas y base efímera |
| Secretos en artifacts | PASS estático | no se publican secretos; Gitleaks pendiente |
| Drift sin restauración | PASS | workflow de solo lectura y `production_drift.py` |
| Tag mutable no bloquea CI | PASS | bloqueo dentro de `deploy-azure`, no en jobs CI |

Pruebas focalizadas:

- `test_azure_cd_workflow.py`: **37/37**.
- `test_hardening.py`: **48/48**.
- `test_ci_security.py`: **38/38**.
- `test_image_signing.py`: **29/29**.
- `test_production_drift.py`: **16/16**.
- `test_replica_observability.py`: **21/21**.

No se creó ningún bypass permanente para la reconciliación productiva. El
bloqueo por tag mutable sigue siendo un gate de promoción, no de validación.

## 10. Compatibilidad productiva

| Bloqueo | Estado |
|---|---|
| SHA_PRODUCTIVO | **NV** |
| Digest activo | `sha256:77e6a2f744e3ee87c0869b61d778a5197010a61c8a73034f0317939ea8069cf4` |
| Último digest certificado | `sha256:8de77574875a354b46510b1c98950af6f6f42a97f5369eb884e351a3de5fa8f1` |
| Riesgo de regresión productiva | **ALTO** |
| Autorización formal del despliegue | **NV** |
| Presupuesto de dos réplicas | Insuficiente según estimación anterior |
| Límite de conexiones Atlas | Pendiente de verificar |

Estos bloqueos impiden desplegar o escalar, pero **no impiden la certificación
local ni el CI del candidato**. No se restauró ninguna imagen ni se modificó
ningún recurso.

## 11. Validaciones remotas pendientes

1. CI completo de GitHub Actions sobre la rama integrada.
2. Semgrep dentro del job oficial (el local ya dio 0/0).
3. Pruebas MongoDB reales en el servicio efímero de CI.
4. `TimeoutOcrEnUnix...` en Linux.
5. Firma Cosign y verificación de atestaciones en un run real.
6. ZAP baseline y RESTler fuzz-lean sobre el SHA integrado.
7. Trivy, Dockle, SBOM y smoke de contenedor.
8. Gitleaks sobre historial completo.
9. Despliegue de observabilidad y prueba de alertas.
10. Runbook de dos réplicas en modo `Apply`/`Verify`.
11. Verificación del límite de conexiones de Atlas.
12. Reconciliación de la procedencia de la imagen productiva.

## 12. Riesgos residuales

- La cola push sigue siendo best-effort: puede perder avisos al reiniciar una
  réplica; no afecta mensajes ni visitas persistidos.
- Dos réplicas no acreditan alta disponibilidad zonal ni regional.
- El rollback a `8de775` mantiene riesgo alto si no se compara funcionalidad y
  esquema.
- La validación OCR Linux y la firma OCI aún no tienen artefacto remoto.
- La autorización formal del cambio productivo de las 07:06 UTC sigue sin
  documentarse.
- La procedencia del artefacto activo no está certificada (`SHA_PRODUCTIVO=NV`).

## 13. Comandos

### 13.1 Commit adicional de la certificación

Los cambios de esta sesión son:

```text
.github/workflows/ocr-documental.yml
tools/ci/test_ci_security.py
tools/semgrep/README.md
tools/semgrep/partial-parsing-allowlist.txt
docs/cierre-final-integracion.md
```

Comandos propuestos, no ejecutados:

```powershell
git status --short
git diff --check
git add .github/workflows/ocr-documental.yml `
  tools/ci/test_ci_security.py `
  tools/semgrep/README.md `
  tools/semgrep/partial-parsing-allowlist.txt `
  docs/cierre-final-integracion.md
git diff --cached --stat
git commit -m "ci(devsecops): certificar integracion y cerrar parsing Semgrep"
```

### 13.2 Push y PR consolidado

Solo después de revisar el commit y con aprobación humana:

```powershell
git push -u origin ci/final-devsecops-hardening
gh pr create --repo unihome0412/unihome-backend `
  --base main --head ci/final-devsecops-hardening `
  --title "ci(devsecops): integracion A+B certificada" `
  --body "Ver docs/cierre-final-integracion.md"
```

No se propone merge ni despliegue desde esta sesión.

### 13.3 ZAP y RESTler

```powershell
gh variable set UNIHOME_ENABLE_ZAP --repo unihome0412/unihome-backend --body true
gh variable set UNIHOME_ENABLE_RESTLER --repo unihome0412/unihome-backend --body true
gh workflow run ci.yml --repo unihome0412/unihome-backend `
  --ref ci/final-devsecops-hardening `
  -f deploy_to_azure=false -f run_mongo_only=false
gh run list --repo unihome0412/unihome-backend --limit 5
```

Con el run ID obtenido:

```powershell
gh run download <RUN_ID> --repo unihome0412/unihome-backend `
  --name dast-zap-results --dir artifacts/zap
gh run download <RUN_ID> --repo unihome0412/unihome-backend `
  --name restler-fuzzing-results --dir artifacts/restler
gh run download <RUN_ID> --repo unihome0412/unihome-backend `
  --name openapi-contract-tests --dir artifacts/contracts
gh run download <RUN_ID> --repo unihome0412/unihome-backend `
  --name image-signature-evidence --dir artifacts/signature
```

Revisar en ZAP: 80/80 operaciones visitadas, 0 Critical/High, 0 rutas
faltantes y target loopback. En RESTler: compile, test y fuzz-lean sin fallos
críticos. Al terminar, si no se desea mantenerlos:

```powershell
gh variable set UNIHOME_ENABLE_ZAP --repo unihome0412/unihome-backend --body false
gh variable set UNIHOME_ENABLE_RESTLER --repo unihome0412/unihome-backend --body false
```

### 13.4 Rollback local

Antes de publicar, para deshacer el merge integrado sin tocar el worktree A:

```powershell
git branch backup/integracion-d4dec52 d4dec52
git status --short
git reset --hard 16a2f6cb2535a258fb77777b4aec545d595e103d
```

Después de publicar, el rollback debe ser un revert explícito, no un reset:

```powershell
git revert -m 1 d4dec52779dd12140684f3bb711642ee33d248e5
```

Para descartar solo las correcciones de esta certificación antes del commit:

```powershell
git restore .github/workflows/ocr-documental.yml `
  tools/ci/test_ci_security.py `
  tools/semgrep/README.md `
  tools/semgrep/partial-parsing-allowlist.txt
```

El rollback local no modifica Azure ni la imagen productiva. El rollback de
escalado de dos réplicas es un procedimiento separado del runbook H.

## 14. Indicadores de entrega

```text
INTEGRACION = PASS
SEMGREP = PASS
PARTIAL_PARSING = 0
ALLOWLIST = VACIA
M16_INTEGRADO = PASS
M16_EJECUCION_REAL = PENDIENTE_CI (no se ejecutó contra Atlas ni Mongo efímero)
DATA_PROTECTION = PREPARADO_LOCAL; secreto y M16 no aplicados en Azure
OCR_LINUX_GATE = PASS_ESTATICO; ejecucion Linux pendiente de GitHub Actions
COMPILACION = PASS (Release, 0 advertencias, 0 errores)
PRUEBAS_DOTNET = 2072 aprobadas, 25 omitidas, 0 fallidas
PRUEBAS_PYTHON = 435 consideradas, 433 aprobadas, 2 omitidas, 0 fallidas
CONTRATOS_BACKEND = PRESERVADOS (66/66 en el filtro OpenAPI/contratos)
CI_SIN_DESPLIEGUE = PASS
FIRMA_OCI = IMPLEMENTADA_LOCAL; no ejecutada en remoto
BICEP = PASS
SECRETOS = PASS_LOCAL; Gitleaks remoto pendiente
CANDIDATO_PARA_PR = READY
DEVSECOPS_ACREDITADO = 80%
DEVSECOPS_PROYECTADO = 94% condicionado
DESPLIEGUE = BLOCKED
SEGUNDA_REPLICA = BLOCKED
CAMBIOS_REMOTOS = NINGUNO
```

## 15. Conclusión

La integración A+B es consistente, compila sin advertencias, conserva los
contratos públicos y pasa la consolidación local .NET, Python, Semgrep, Bicep,
YAML y runbooks. El candidato está **READY** para commit y PR.

No está autorizado para despliegue: la procedencia de la imagen activa sigue
sin certificar, la autorización formal es NV, el presupuesto de dos réplicas es
insuficiente y el límite de Atlas no está verificado. La ejecución remota de
CI, Semgrep, OCR Linux, firma, ZAP/RESTler y escáneres de contenedor queda
pendiente y debe revisarse antes de promover.
