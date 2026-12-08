# Remediación consolidada CI - PR #103

Fecha: 2026-12-06 (hora del centro de México).
Repositorio: `unihome0412/unihome-backend`.
PR existente: **#103**.
Rama: `ci/final-devsecops-hardening`.
SHA evaluado: `f4cb322c76ebffd3a6da7afb1cad2e3e0ab18730`.
Directorio: `C:\Users\Admin\Proyectos\UniHome\unihome-backend-devsecops-final`.

No se creó otro PR. No se ejecutó commit, push, merge, despliegue, rerun,
workflow manual ni cambio remoto alguno. La evidencia remota se consultó en
modo lectura con `gh`.

## 1. Evidencia remota

Run de CI/CD del SHA evaluado: `47704765803` (`pull_request`).
Run de CodeQL: `47704765782` (`success`).

Resumen del PR:

- 12 checks exitosos.
- 4 checks fallidos.
- 7 checks omitidos.
- 0 pendientes.
- `MERGE_STATE = BLOCKED`.
- CodeQL aprobado.

Los cuatro checks fallidos y sus jobs fueron:

| Check | Run / job | Paso responsable |
|---|---|---|
| Gitleaks - historial completo | `47704765803` / `146256698500` | Escanear historial completo |
| SonarCloud SAST (.NET) | `47704765803` / `146256698668` | Analizar con SonarScanner for .NET |
| PR Quality Gate (controles obligatorios) | `47704765803` / `146258333541` | Evaluar resultados reales (skipped != passed) |
| SonarCloud Code Analysis | check externo `146257692825` | Quality Gate de SonarCloud |

## 2. Matriz de causas raíz y correcciones

### 2.1 Gitleaks - historial completo

- **Error original:** `generic-api-key` en
  `docs/cierre-final-sesion-b.md:17`, commit `16a2f6c`.
- **Causa raíz:** falso positivo. La regla confundió una etiqueta de imagen
  ACR (`unihome-api` con SHA de 40 hex) con una API key. No era un secreto:
  era el tag público de una imagen ya publicada, sin credenciales.
- **Corrección:**
  - Se añadió el fingerprint exacto a `.gitleaksignore`, documentado como
    etiqueta de imagen.
  - Se reformuló la línea del informe para no volver a escribir el patrón
    `imagen:sha` en documentación nueva.
- **Archivos:** `.gitleaksignore`, `docs/cierre-final-sesion-b.md`.
- **Validación local:** Gitleaks 8.30.1 real sobre las 237 commits del
  historial: **0 findings**. El escaneo del worktree solo reportó los dos
  falsos positivos históricos ya conocidos (tag de ACR y token sintético de
  prueba), ninguno nuevo.
- **Estado remoto:** pendiente de reejecutar CI.

### 2.2 SonarCloud SAST (.NET)

- **Error original:** `QUALITY GATE STATUS: FAILED`; el scanner terminó con
  exit 1 y `Post-processing failed`.
- **Causa raíz:** Quality Gate de SonarCloud con dos condiciones en ERROR:
  - Cobertura de código nuevo: **76.1%**, mínimo 80%.
  - Security Rating de código nuevo: **C**, mínimo A.
- **Issues nuevos que explican Security Rating C:**
  - 4 × `azureresourcemanager:S6378` en `infra/observability.bicep`
    (reglas de alertas sin identidad administrada).
  - 1 × `pythonsecurity:S8707` en `tools/ci/production_drift.py:106`
    (ruta de evidencia tomada de un argumento CLI).
- **Correcciones:**
  - Se añadió `identity: { type: 'SystemAssigned' }` a las cuatro
    `Microsoft.Insights/scheduledQueryRules`; Bicep valida el tipo.
  - Se eliminó la ruta arbitraria del CLI de `production_drift.py`. La
    evidencia se lee ahora de la ruta fija y confinada
    `certified/azure-deploy-summary.txt` bajo el directorio de trabajo.
    El workflow ya no pasa `--expected-evidence`.
  - Se añadieron pruebas de cobertura significativas para los caminos de
    fallo del key ring de Data Protection, el rasterizador PDF, la firma OCI
    y el resumen TRX de MongoDB.
- **Archivos:** `infra/observability.bicep`, `tools/ci/production_drift.py`,
  `.github/workflows/production-drift.yml`, pruebas unitarias y Python.
- **Validación local:** Bicep build correcto; pruebas focalizadas y suite
  Python completas; no se redujo ningún umbral.
- **Estado remoto:** pendiente de reanálisis en SonarCloud.

### 2.3 PR Quality Gate (controles obligatorios)

- **Error original:**
  - `secret-scan: esperado success; encontrado failure`
  - `sonarcloud-sast: esperado success; encontrado failure`
  - `Process completed with exit code 1`
- **Causa raíz:** consecuencia de los dos fallos anteriores. El gate no tiene
  un defecto independiente: exige `success` en `secret-scan` y
  `sonarcloud-sast`, y ambos fallaron.
- **Corrección:** no requiere cambio directo. Se resuelve al corregir Gitleaks
  y SonarCloud SAST.
- **Validación local:** `test_hardening.py` y `test_azure_cd_workflow.py`
  siguen aprobando; el gate conserva su comportamiento fail-closed.
- **Estado remoto:** pendiente de reejecutar CI.

### 2.4 SonarCloud Code Analysis

- **Error original:** check externo con título **Quality Gate failed**.
  Mismas condiciones: cobertura 76.1% y Security Rating C.
- **Causa raíz:** idéntica al SonarCloud SAST; es el estado externo publicado
  por SonarCloud para el mismo análisis.
- **Corrección:** las mismas correcciones de seguridad y cobertura de 2.2.
- **Estado remoto:** pendiente de reanálisis.

## 3. SonarCloud - detalle

Condiciones del Quality Gate del PR:

| Condición | Valor | Umbral | Estado |
|---|---:|---:|---|
| Cobertura de código nuevo | 76.1% | ≥ 80% | **ERROR** |
| Security Rating nuevo | C (3) | A (1) | **ERROR** |
| Reliability Rating nuevo | A (1) | A | OK |
| Maintainability Rating nuevo | A (1) | A | OK |
| Duplicación nuevo código | 0.0% | ≤ 3% | OK |
| Security Hotspots revisados | 100% | 100% | OK |

No se modificó el Quality Gate ni ningún umbral. No se excluyó código
productivo. No se suprimió ninguna regla.

Cobertura nueva insuficiente (evidencia de Sonar):

- `infra/runbooks/generar-data-protection-key.ps1`: 25 líneas sin cubrir.
- `infra/runbooks/habilitar-dos-replicas.ps1`: 215 líneas sin cubrir.
- `src/UniHome.Infrastructure/Security/MongoDataProtectionKeyStore.cs`:
  68 líneas sin cubrir.
- `src/UniHome.Infrastructure/Security/DataProtectionXmlRepository.cs`:
  20 líneas sin cubrir.
- `tools/ci/image_signing.py`: 37 líneas sin cubrir.
- Otros archivos con brechas menores.

Se añadieron pruebas para los caminos de fallo que no dependen de MongoDB ni
de servicios externos:

- `DataProtectionXmlRepository`: 20 líneas cubiertas (producción sin Mongo,
  fallback de Development, key ring corrupto, guardas de `StoreElement`).
- `DataProtectionKeyCipher`: 5 líneas cubiertas (Base64 inválido, nonce/tag
  inválido y versión desconocida).
- `DataProtectionKeyRingOptions`: 6 líneas cubiertas (rotación incompleta y
  versión inexistente).
- `PdfRasterizer`: camino de error del proceso rasterizador.
- `image_signing.py`: 33 líneas cubiertas adicionales (JSON inválido,
  payload inválido, sujetos y predicados inválidos, CLI exitoso).
- `mongo_ci_summary.py`: 10 líneas cubiertas adicionales (duración inválida,
  TRX sin Times, prueba fallida, `GITHUB_STEP_SUMMARY`).

La cobertura local es una aproximación; el valor definitivo lo publicará
SonarCloud en el siguiente análisis. No se declara PASS remoto.

## 4. Checks omitidos

Los siete checks se omitieron **por diseño**, no por dependencias fallidas:

| # | Check | Motivo |
|---:|---|---|
| 1 | Database Test (MongoDB efímero, manual) | El job exige `workflow_dispatch` y variable habilitada; el run fue `pull_request` |
| 2 | Mutation Test (Stryker.NET, manual) | Solo manual |
| 3 | Cloudinary Integration (manual) | Solo manual y con credenciales dedicadas |
| 4 | DAST (OWASP ZAP) | Solo manual; `UNIHOME_ENABLE_ZAP=false` |
| 5 | Contract Test (Pact) | Sin contratos reales; variable no habilitada |
| 6 | RESTler Fuzzing | Solo manual; `UNIHOME_ENABLE_RESTLER=false` |
| 7 | Deploy Azure Container Apps | Solo manual desde `main` con aprobación y variable CD |

Ninguno de los siete se omitió como consecuencia de Gitleaks o SonarCloud.
El PR Quality Gate sí evaluó correctamente los obligatorios y falló por los dos
checks realmente fallidos.

## 5. Inventario de cambios locales

Modificados:

```text
.github/workflows/production-drift.yml
.gitleaksignore
docs/cierre-final-sesion-b.md
infra/observability.bicep
tests/UniHome.UnitTests/Infrastructure/OcrSecurityTests.cs
tools/ci/production_drift.py
tools/ci/test_image_signing.py
tools/ci/test_mongo_ci_summary.py
tools/ci/test_production_drift.py
```

Nuevos:

```text
tests/UniHome.UnitTests/Infrastructure/DataProtectionRepositoryHardeningTests.cs
docs/cierre-final-remediacion-pr103.md
```

No se modificó Android, Azure, ACR, Atlas, Redis, Cloudinary, el remoto de
GitHub, `src/` de producción, migraciones M16, Semgrep ni allowlists.

## 6. Validación local

| Validación | Resultado |
|---|---|
| `dotnet build UniHome.Backend.slnx -c Release --no-restore -warnaserror` | PASS: 0 advertencias, 0 errores |
| `dotnet format --verify-no-changes` | PASS |
| Pruebas unitarias .NET | **1519 aprobadas, 1 omitida, 0 fallos** |
| Pruebas focalizadas nuevas | 14 aprobadas, 1 omitida (timeout Unix) |
| Pruebas de integración | 562 aprobadas, 24 omitidas (no se repitieron: sin cambios en producción ni en ese proyecto) |
| Total .NET acumulado | **2081 aprobadas, 25 omitidas, 0 fallos** |
| Suite Python completa | **451 consideradas, 449 aprobadas, 2 omitidas, 0 fallos** |
| Gitleaks historial completo | 237 commits, **0 findings** |
| Gitleaks worktree | Solo 2 falsos positivos históricos ya conocidos; 0 nuevos |
| Semgrep real | 562 archivos, 0 hallazgos, 0 `PartialParsing`; allowlist vacía |
| YAML de workflows | 6/6 parsean |
| Bicep | `main.bicep` y `observability.bicep` PASS |
| Runbooks PowerShell | Ambos parsean |
| `git diff --check` | PASS |

Las 2 omisiones Python son las pruebas de symlinks no permitidas en Windows.
La omisión .NET es `TimeoutOcrEnUnix_MataElProcesoYNoDejaTemporales`, que se
ejecuta en Linux. No se declara validación Linux desde Windows.

## 7. Preservación de avances

Se mantienen sin cambios:

- 80 endpoints de negocio y contratos públicos.
- Compatibilidad Android.
- 66/66 contratos OpenAPI del candidato.
- Política segura de aprobación documental.
- OCR real y configurable.
- Data Protection distribuido.
- Migración M16-001.
- Rate limiting distribuido.
- Semgrep con cero `PartialParsing` y allowlist vacía.
- Firma y atestación OCI.
- Detección de drift sin restauración.
- Preparación de dos réplicas.
- Gates y umbrales existentes.

## 8. Comandos exactos para el humano

Revisar y ejecutar desde el worktree autorizado. No se ejecutaron aquí.

```powershell
git status --short --branch
git diff --check
git diff --stat

git add .github/workflows/production-drift.yml `
  .gitleaksignore `
  docs/cierre-final-sesion-b.md `
  docs/cierre-final-remediacion-pr103.md `
  infra/observability.bicep `
  tests/UniHome.UnitTests/Infrastructure/OcrSecurityTests.cs `
  tests/UniHome.UnitTests/Infrastructure/DataProtectionRepositoryHardeningTests.cs `
  tools/ci/production_drift.py `
  tools/ci/test_image_signing.py `
  tools/ci/test_mongo_ci_summary.py `
  tools/ci/test_production_drift.py

git diff --cached --stat
git commit -m "fix(ci): remediar gitleaks y quality gate SonarCloud del PR 103"

git push origin ci/final-devsecops-hardening
```

El push actualiza el PR #103 existente; no se debe crear otro PR. Después del
push, GitHub Actions reejecutará los checks automáticamente. Para seguimiento:

```powershell
gh pr checks 103 --repo unihome0412/unihome-backend --watch
gh run list --repo unihome0412/unihome-backend `
  --branch ci/final-devsecops-hardening --limit 5
```

No se debe usar `gh run rerun`, `gh workflow run`, ni habilitar despliegue para
forzar los checks pendientes.

## 9. Indicadores

```text
PR = 103
SHA_ANALIZADO = f4cb322c76ebffd3a6da7afb1cad2e3e0ab18730
CHECKS_FALLIDOS_IDENTIFICADOS = 4/4
CAUSAS_RAIZ_IDENTIFICADAS = 4/4 (2 independientes: Gitleaks FP y SonarCloud; 2 consecuentes)
CORRECCIONES_LOCALES = 4/4 (3 paquetes de cambio; PR Quality Gate se resuelve con los otros)
SONARCLOUD = REMEDIADO_LOCAL_PENDIENTE_REANALISIS
CHECK_1 = Gitleaks - historial completo - failure remoto; corregido localmente
CHECK_2 = SonarCloud SAST (.NET) - failure remoto; corregido localmente
CHECK_3 = PR Quality Gate (controles obligatorios) - failure consecuente; corregido localmente
CHECK_4 = SonarCloud Code Analysis - failure remoto; corregido localmente
CHECKS_OMITIDOS = 7/7 por diseño; 0 por dependencia fallida
PRUEBAS_FOCALIZADAS = 14 .NET aprobadas/1 omitida; 451 Python (449 aprobadas/2 omitidas); Gitleaks 0; Semgrep 0
CONTRATOS_BACKEND = PRESERVADOS
SEMGREP = PASS (562 archivos, 0 hallazgos, 0 PartialParsing)
CI_SIN_DESPLIEGUE = PASS
CANDIDATO_PARA_NUEVO_PUSH = READY
BLOQUEOS = reejecución remota de CI/SonarCloud pendiente; SHA_PRODUCTIVO=NV; digest activo sha256:77e6a2...; autorización formal de despliegue NV; presupuesto de dos réplicas insuficiente; límite de conexiones Atlas pendiente
CAMBIOS_REMOTOS = NINGUNO
```

No se declara ninguno de los cuatro checks como aprobado hasta que GitHub
Actions y SonarCloud vuelvan a ejecutarse sobre el nuevo push.
