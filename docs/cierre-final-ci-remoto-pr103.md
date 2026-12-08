# Certificación remota adicional - PR #103

Fecha: 2026-12-06 (hora del centro de México).
Repositorio: `unihome0412/unihome-backend`.
PR: **#103**.
Rama: `ci/final-devsecops-hardening`.
SHA de cabeza certificado: `c74b7e3cf92212046e657185fe04c30bcb1b655f`.
Run CI: `47708176055`.
Run CodeQL: `47708176026`.
MergeStateStatus: **CLEAN**.

No se ejecutaron workflows, reruns, variables, secretos, despliegues ni cambios
remotos. Toda la evidencia se recuperó en modo lectura con `gh` y la API de
SonarCloud.

## 1. CI obligatorio

El run `47708176055` terminó en **success**:

- 16 checks exitosos.
- 0 fallidos.
- 7 omitidos por diseño.
- 0 pendientes.
- CodeQL `47708176026`: success.
- PR Quality Gate: success.
- SonarCloud Code Analysis: success.

Jobs automáticos relevantes:

| Job | Resultado | Duración aproximada |
|---|---|---|
| Build, formato y pruebas (.NET 10) | success | 3.7 min |
| SonarCloud SAST (.NET) | success | 4.0 min |
| Semgrep SAST | success | 0.5 min |
| Gitleaks | success | 0.1 min |
| Docker Build | success | 1.2 min |
| Trivy | success | 0.5 min |
| Dockle | success | 0.7 min |
| Container Smoke | success | 1.4 min |
| Contract Test OpenAPI | success | 1.3 min |
| Dependencias vulnerables | success | 0.5 min |

Tiempo de pared observado: **5 min 22 s**. Suma de minutos de job observados:
**14.2 minutos** (sin contar los omitidos).

Checks omitidos en el run aprobado, todos por diseño:

```text
Database Test (MongoDB efímero, manual)
Mutation Test (Stryker.NET, manual)
Cloudinary Integration (manual, credenciales dedicadas)
DAST (OWASP ZAP) - baseline pasivo aislado
Contract Test (Pact, requiere contratos reales)
RESTler Fuzzing - API efímera aislada
Deploy Azure Container Apps (manual y aprobado)
```

No se omitieron por fallos de dependencias.

## 2. Artefactos reales del run

Se descargaron y leyeron los artefactos del run `47708176055`. No se descargó
la imagen completa de 300 MB; su identidad está en `image-identity.json`.

### 2.1 SonarCloud

Consulta API del PR #103, posterior al análisis del run:

| Métrica | Valor |
|---|---:|
| Quality Gate | **OK** |
| Cobertura de código nuevo | **81.7%** (mínimo 80%) |
| Security Rating nuevo | **A** |
| Reliability Rating nuevo | **A** |
| Maintainability Rating nuevo | **A** |
| Vulnerabilidades nuevas | **0** |
| Security Hotspots revisados | **100%** |
| Duplicación nuevo código | **0.0%** |
| Líneas nuevas a cubrir | 1,827 |
| Líneas nuevas sin cubrir | 337 |
| Code Smells nuevos | 2 (INFO) |
| Bugs nuevos | 0 |

Issues nuevos restantes: 2 code smells INFO (`ASP0027` en `Program.cs` y
`CA1859` en `DataProtectionKeyCipher.cs`). No afectan el Quality Gate.

### 2.2 Semgrep

Artefacto `semgrep-sast-report`:

- 562 archivos analizados.
- 66 reglas ejecutadas.
- 550 archivos C# elegibles/analizados.
- 0 hallazgos.
- 0 errores.
- 0 `PartialParsing`.
- Parseo: ~100%.
- Allowlist de parsing parcial: **vacía**.
- Gate `semgrep_guard.py`: PASS.

### 2.3 Trivy

Artefacto `trivy-container-scan`:

| Severidad | Cantidad |
|---|---:|
| CRITICAL | **0** |
| HIGH | **0** |
| MEDIUM | **121** |
| LOW | **12** |
| Total | **133** (82 CVE únicos) |

Los 133 hallazgos están sin versión de corrección (`FixedVersion` vacío). El
gate de Trivy solo bloquea CRITICAL/HIGH con corrección disponible; no hay
ninguno. Los residuales MEDIUM/LOW de la base Ubuntu/Tesseract/Poppler/C# se
mantienen como riesgo aceptado y visible.

Imagen escaneada: `unihome-ci.tar`, ImageID
`sha256:9d9f13927c758bacb7391354b29e94c112237db773635831786566986163fd13`,
tag local `unihome-ci:e4f22b710ffb`.

### 2.4 SBOM

Artefacto `sbom.cdx.json`:

- Formato CycloneDX **1.7**.
- **223 componentes**: 219 `library`, 3 `application`, 1 `operating-system`.
- 224 entradas de dependencias.
- SHA-256 del SBOM:
  `9b468b851a864f598e8026adf4be6851653440f67d0448804c9ef5947bb4068f`.
- Generado por el mismo Trivy y sobre el mismo `unihome-ci.tar` escaneado.

### 2.5 Gitleaks

- Reporte `gitleaks-report.json`: arreglo vacío.
- **0 findings**.
- Job de historial completo: success.

### 2.6 Pruebas .NET

TRX `test-results/unit/unit.trx`:

- Total: **1520**.
- Aprobadas: **1520**.
- Fallidas: **0**.
- Omitidas: **0**.

Incluye en Linux:

```text
UniHome.UnitTests.Infrastructure.OcrSecurityTests.TimeoutOcrEnUnix_MataElProcesoYNoDejaTemporales
UniHome.UnitTests.Infrastructure.RealOcrTests.*
UniHome.UnitTests.Infrastructure.RealScannedPdfTests.*
```

Todas pasaron, incluyendo el timeout Unix y OCR/PDF reales.

TRX `test-results/integration/integration.trx`:

- Total: **586**.
- Aprobadas: **562**.
- Fallidas: **0**.
- Resultados `NotExecuted`: **24** (23 MongoDB real + 1 Cloudinary).
- El contador XML de TRX reporta `notExecuted=0` por una particularidad del
  logger, pero los 24 elementos `UnitTestResult` tienen outcome
  `NotExecuted`; se clasifican como omitidos, no aprobados.

Total .NET: **2082 aprobadas, 24 omitidas, 0 fallidas** en este run Linux.

### 2.7 Contratos OpenAPI

TRX `openapi-contract.trx`:

- Total: **66**.
- Aprobadas: **66**.
- Fallidas: **0**.
- Omitidas: **0**.

### 2.8 Identidad de imagen

`image-identity.json`, schema 2:

| Campo | Valor |
|---|---|
| Commit de la imagen | `e4f22b710ffb3de75d1485a8a4b49a0d70e6c644` (merge de PR) |
| OCI index | `sha256:15159d6433be02a8d70614da5c9269bca8ae47675c0c331f42aaa1a32a44a07b` |
| OCI manifest | `sha256:658222251c51d39608cc0e61181ee193df003c66b8d363bc4530a4dd85a27589` |
| OCI config | `sha256:9d9f13927c758bacb7391354b29e94c112237db773635831786566986163fd13` |
| Tar SHA-256 | `08888e4b42c6bbd39721d22c5fb61fab62a2af86329fe9a2d01daa56651414a7` |
| Plataforma | `linux/amd64` |
| Capas rootfs | 9 |

Nota importante: en un `pull_request`, `GITHUB_SHA` es el merge commit
`e4f22b...`, no el head `c74b7e3...`. La imagen CI está ligada al merge que
contiene a c74b. Un `workflow_dispatch` sobre la rama construiría con
`GITHUB_SHA=c74b...` y generaría una identidad distinta.

### 2.9 Smoke de contenedor

- `/health/live`: **Healthy**, versión `1.11.0`.
- `/health/ready`: **Healthy**, almacenamiento disponible.
- Contenedor real Linux + MongoDB efímero + stub HTTPS de Upstash: success.

## 3. Comandos manuales

### 3.1 Estado actual de variables

Consultado con `gh variable list`, sin modificarlo:

| Variable | Valor actual | Uso |
|---|---|---|
| `UNIHOME_ENABLE_MONGO_CI` | `true` | Habilita MongoDB manual |
| `UNIHOME_ENABLE_MUTATION` | `true` | Habilita Stryker manual |
| `UNIHOME_ENABLE_ZAP` | `false` | Habilita ZAP manual |
| `UNIHOME_ENABLE_RESTLER` | `false` | Habilita RESTler manual |
| `UNIHOME_ENABLE_DOCKER` | `true` | Docker/Trivy/Dockle/smoke |
| `UNIHOME_ENABLE_SONAR` | `true` | Sonar en PR/main |
| `UNIHOME_ENABLE_AZURE_CD` | `true` | **No tocar**; el deploy se bloquea con `deploy_to_azure=false` y porque la rama no es `main` |
| `UNIHOME_ENABLE_CLOUDINARY_INTEGRATION` | ausente | Cloudinary bloqueado |
| `UNIHOME_ENABLE_PACT` | ausente | Pact bloqueado |
| `UNIHOME_ENABLE_COSIGN` | ausente | Firma no disponible en este flujo |

No existe el environment `cloudinary-integration`; solo existe `azure-dev`.
Tampoco hay secretos dedicados de Cloudinary en el repositorio.

### 3.2 Estrategia de paralelismo

El workflow `ci.yml` tiene un grupo de concurrencia por rama y
`cancel-in-progress=true` para ejecuciones manuales que no son deploy. Por eso
**no se deben lanzar dos `gh workflow run ci.yml` simultáneos sobre la misma
rama**: el segundo cancelaría al primero.

La estrategia correcta es **una sola ejecución manual combinada** con:

- `UNIHOME_ENABLE_MONGO_CI=true` (ya está).
- `UNIHOME_ENABLE_MUTATION=true` (ya está).
- `UNIHOME_ENABLE_ZAP=true` (cambio temporal).
- `UNIHOME_ENABLE_RESTLER=true` (cambio temporal).
- `deploy_to_azure=false`.
- `run_mongo_only=false`.

Los jobs `mongo-db-test`, `mutation-test`, `dast-zap` y `restler-fuzzing`
correrán en paralelo en runners separados. ZAP espera a `build-test` y RESTler
a `contract-test`; Mongo y Stryker arrancan antes. El workflow OCR es
independiente y tiene su propio grupo de concurrencia; puede correr en paralelo
con el CI.

### 3.3 MongoDB

Incluido en la ejecución combinada; no se requiere comando separado. El job
inicializa M01-001…M16-001, verifica M16 y exige 23 pruebas reales.

Si se necesita un reintento aislado, después de terminar la ejecución
combinada:

```powershell
gh workflow run ci.yml --repo unihome0412/unihome-backend `
  --ref ci/final-devsecops-hardening `
  -f deploy_to_azure=false -f run_mongo_only=true
```

No lanzar este comando mientras la ejecución combinada esté en curso.

### 3.4 Stryker.NET

Incluido en la ejecución combinada porque `UNIHOME_ENABLE_MUTATION=true` y
`run_mongo_only=false`. No hay input específico para Stryker.

### 3.5 OCR Linux

```powershell
gh workflow run ocr-documental.yml --repo unihome0412/unihome-backend `
  --ref ci/final-devsecops-hardening `
  -f ref=c74b7e3cf92212046e657185fe04c30bcb1b655f
```

El workflow:

- instala Tesseract, modelos `eng`/`spa` y Poppler;
- ejecuta `TimeoutOcrEnUnix_MataElProcesoYNoDejaTemporales`;
- exige TRX con 1 ejecutada, 0 omitidas y 0 fallidas;
- ejecuta las pruebas OCR reales de unidad e integración;
- falla si falta el TRX o si el TRX no corresponde a la prueba esperada.

El timeout Unix y las pruebas OCR reales **ya pasaron** en el job `build-test`
del run `47708176055`. El workflow OCR agrega la validación end-to-end dedicada
y su gate TRX.

### 3.6 ZAP y RESTler

Se ejecutan en la ejecución combinada después de activar temporalmente:

```powershell
gh variable set UNIHOME_ENABLE_ZAP --repo unihome0412/unihome-backend --body true
gh variable set UNIHOME_ENABLE_RESTLER --repo unihome0412/unihome-backend --body true
```

Estado anterior y restauración:

```powershell
# Estado anterior: ambos false, actualizado 2026-12-04T00:21Z.
gh variable set UNIHOME_ENABLE_ZAP --repo unihome0412/unihome-backend --body false
gh variable set UNIHOME_ENABLE_RESTLER --repo unihome0412/unihome-backend --body false
```

Alcance del cambio: solo habilita los jobs manuales `dast-zap` y
`restler-fuzzing` en `workflow_dispatch`; no habilita el deploy. Impacto:
consumo temporal de dos runners Ubuntu y dos MongoDB efímeros; no toca
producción.

### 3.7 Cloudinary

**No ejecutable ahora.** Falta el environment `cloudinary-integration` y los
secretos dedicados. No se debe activar la variable.

Si un humano crea el environment y los secretos con nombres exactos del
workflow (`CLOUDINARY_INTEGRATION_CLOUD_NAME`, `CLOUDINARY_INTEGRATION_API_KEY`,
`CLOUDINARY_INTEGRATION_API_SECRET`), el comando sería:

```powershell
gh variable set UNIHOME_ENABLE_CLOUDINARY_INTEGRATION `
  --repo unihome0412/unihome-backend --body true
gh workflow run ci.yml --repo unihome0412/unihome-backend `
  --ref ci/final-devsecops-hardening `
  -f deploy_to_azure=false -f run_mongo_only=false
# Después del run:
gh variable set UNIHOME_ENABLE_CLOUDINARY_INTEGRATION `
  --repo unihome0412/unihome-backend --body false
```

No usar este bloque hasta que existan el environment y las credenciales
dedicadas. No se crean aquí.

### 3.8 Firma OCI

**BLOQUEADA para este candidato sin una publicación separada en ACR.** No
existe una ruta segura dentro del workflow actual:

- El artefacto CI `ci-container-image` es local y no está publicado.
- El único job que ejecuta `cosign sign/attest` es `deploy-azure`.
- `deploy-azure` exige `refs/heads/main`, `deploy_to_azure=true`,
  `UNIHOME_ENABLE_AZURE_CD=true` y environment `azure-dev`; además actualiza
  Container Apps. No es una ruta de firma sin promoción.
- `publish-acr.yml` está fijado al commit histórico
  `33ed1b3fd770a5435302b54c01ee139ab65f8949`, no firma y no corresponde a
  c74b.
- La imagen del run PR está ligada al merge `e4f22b...`, no directamente a
  c74b.

Por tanto no se entrega un comando de publicación/firma. Hacerlo requeriría
una operación humana separada de publicación en ACR y un flujo de firma
aprobado; queda fuera de esta certificación.

## 4. Bloque PowerShell consolidado

El siguiente bloque ejecuta únicamente controles adicionales, sin deploy. No
incluye Cloudinary ni firma. Revisar el estado de variables antes y después.

```powershell
$repo = "unihome0412/unihome-backend"
$branch = "ci/final-devsecops-hardening"
$sha = "c74b7e3cf92212046e657185fe04c30bcb1b655f"

# 1) Verificar candidato y estado actual (solo lectura)
gh pr view 103 --repo $repo --json number,state,headRefOid,mergeStateStatus
gh variable list --repo $repo

# 2) Habilitar solo los dos jobs manuales que faltan.
#    Estado anterior: ambos false. Restaurar al final.
gh variable set UNIHOME_ENABLE_ZAP --repo $repo --body true
gh variable set UNIHOME_ENABLE_RESTLER --repo $repo --body true

# 3) Una sola ejecución CI combinada: Mongo + Stryker + ZAP + RESTler.
#    deploy_to_azure=false impide el job de deploy.
gh workflow run ci.yml --repo $repo --ref $branch `
  -f deploy_to_azure=false -f run_mongo_only=false

# 4) OCR Linux en paralelo, con el SHA exacto.
gh workflow run ocr-documental.yml --repo $repo --ref $branch `
  -f ref=$sha

# 5) Obtener los run IDs (esperar unos segundos si aún no aparecen).
Start-Sleep -Seconds 15
$ciRun = gh run list --repo $repo --workflow ci.yml `
  --event workflow_dispatch --branch $branch `
  --limit 1 --json databaseId --jq '.[0].databaseId'
$ocrRun = gh run list --repo $repo --workflow ocr-documental.yml `
  --event workflow_dispatch --branch $branch --limit 1 `
  --json databaseId --jq '.[0].databaseId'
Write-Host "CI run: $ciRun | OCR run: $ocrRun"

# 6) Esperar ambos. No lanzar otro CI manual mientras corre.
gh run watch $ciRun --repo $repo --exit-status
gh run watch $ocrRun --repo $repo --exit-status

# 7) Restaurar las variables a su estado anterior, incluso si algo falló.
gh variable set UNIHOME_ENABLE_ZAP --repo $repo --body false
gh variable set UNIHOME_ENABLE_RESTLER --repo $repo --body false

# 8) Descargar evidencia de los jobs manuales.
gh run download $ciRun --repo $repo --name mongodb-ci-results `
  --dir artifacts/mongodb
gh run download $ciRun --repo $repo --name stryker-mutation-report `
  --dir artifacts/stryker
gh run download $ciRun --repo $repo --name mutation-test-results `
  --dir artifacts/stryker-trx
gh run download $ciRun --repo $repo --name dast-zap-results `
  --dir artifacts/zap
gh run download $ciRun --repo $repo --name restler-fuzzing-results `
  --dir artifacts/restler
gh run download $ocrRun --repo $repo --name ocr-documental-results `
  --dir artifacts/ocr

# 9) Confirmar restauración.
gh variable list --repo $repo
```

No ejecutar dos veces el paso 3 en paralelo: la concurrencia del workflow
cancelaría una de las ejecuciones. ZAP y RESTler no deben apuntar a producción;
el workflow levanta API y MongoDB efímeros.

## 5. Costos y recursos

- Run automático observado: **14.2 job-min**, **5 min 22 s** de pared.
- Cota superior de los jobs manuales: Mongo 25 + Stryker 45 + ZAP 30 + RESTler
  45 = **145 job-min**.
- OCR: hasta 25 job-min.
- Cota superior aproximada del paquete completo: **~184 job-min** incluyendo
  la revalidación automática observada; el tiempo real suele ser menor.
- Paralelismo: hasta 4 jobs manuales CI + 1 OCR simultáneos; MongoDB efímero en
  Mongo, ZAP, RESTler y smoke; runners Ubuntu estándar.
- Repositorio público: los runners estándar de GitHub Actions no generan cargo
  por minuto; el costo monetario es 0 para esos runners. Si se facturara, serían
  ~184 minutos.
- Artefacto `ci-container-image`: 300,080,292 bytes (~286 MiB), retención 7
  días; el resto de artefactos es pequeño.

## 6. Puntuación DevSecOps

Se parte de la matriz de 25 controles y del 80% acreditado (20.0/25).

Único cambio de puntuación sustentado por el nuevo run:

- **#8 Semgrep C#: PARTIAL → PASS (+2 puntos)**.
  Evidencia: 562 archivos, 66 reglas, 0 hallazgos, 0 `PartialParsing`,
  allowlist vacía y gate PASS en el run `47708176055`.

No se acreditan los jobs omitidos (Mongo manual, Stryker manual, Cloudinary,
ZAP, Pact, RESTler, deploy). No se acreditan configuraciones preparadas
(observabilidad, firma) como implementaciones efectivas.

Resultado:

```text
18 PASS + 5 PARTIAL × 0.5 + 2 FAIL × 0 = 20.5 / 25 = 82%
```

Controles que permanecen sin PASS completo:

- #15 ZAP: PARTIAL (sigue sin baseline manual sobre este SHA).
- #16 RESTler: PARTIAL.
- #17 Pact: FAIL (sin contratos reales).
- #20 Despliegue por digest: PARTIAL (la revisión productiva activa sigue sin
  certificación de pipeline; no se repitió la investigación).
- #23 Secretos: PARTIAL (sin Key Vault/HSM ni rotación automática).
- #24 Observabilidad: PARTIAL (Bicep preparado; no desplegado).
- #25 Firma/atestación OCI: FAIL (sin imagen firmada).

`DEVSECOPS_ACREDITADO = 82%`.

Proyección condicionada:

```text
82% + #20 (2) + ZAP (2) + RESTler (2) + observabilidad (2) + firma (4) = 94%
```

El 94% sigue siendo condicionado. Si ZAP exige Active Scan y RESTler exige fuzz
integral, el máximo baja a 90%; si solo uno no cumple, 92%. Sin reconciliar
#20, el máximo es 92%.

## 7. Indicadores de entrega

```text
CI_OBLIGATORIO = PASS (16 success, 0 failed, 7 skipped, 0 pending)
SONARCLOUD = QG OK; cobertura nuevo 81.7%; Security A; Reliability A; Maintainability A; 0 vulnerabilidades; 0.0% duplicación; 100% hotspots revisados
SEMGREP = PASS (562 archivos, 66 reglas, 550 C#, 0 hallazgos, 0 errores, 0 PartialParsing, allowlist vacía)
TRIVY = 0 CRITICAL, 0 HIGH, 121 MEDIUM, 12 LOW (133 total, 82 CVE únicos, todos sin fix)
SBOM = CycloneDX 1.7; 223 componentes (219 library, 3 application, 1 OS); 224 dependencias; SHA-256 9b468b...
DEVSECOPS_ACREDITADO = 82%
DEVSECOPS_PROYECTADO = 94% condicionado
COMANDOS_MONGODB = incluido en la ejecución combinada; reintento aislado con run_mongo_only=true
COMANDOS_STRYKER = incluido en la ejecución combinada con UNIHOME_ENABLE_MUTATION=true
COMANDOS_OCR_LINUX = gh workflow run ocr-documental.yml --ref ci/final-devsecops-hardening -f ref=c74b7e3cf92212046e657185fe04c30bcb1b655f
COMANDOS_ZAP = activar UNIHOME_ENABLE_ZAP=true y ejecutar el CI combinado con deploy_to_azure=false
COMANDOS_RESTLER = activar UNIHOME_ENABLE_RESTLER=true y ejecutar el CI combinado con deploy_to_azure=false
COMANDOS_CLOUDINARY = BLOQUEADO: falta environment cloudinary-integration y secretos dedicados
FIRMA_OCI = BLOQUEADA sin publicación separada aprobada en ACR; deploy-azure no es una ruta segura
PARALELISMO_CI = un solo run CI combinado (Mongo+Stryker+ZAP+RESTler) + OCR en paralelo; no lanzar dos CI manuales por cancel-in-progress
COSTOS_CI = ~14.2 job-min observados; cota ~184 job-min; repo público sin cargo por runners estándar; 4-5 runners y MongoDB efímeros
BLOQUEOS = jobs manuales no ejecutados; Cloudinary sin environment/secretos; firma sin ruta segura; #20 productivo sin certificar; observabilidad no desplegada; presupuesto de dos réplicas insuficiente; límite Atlas pendiente
CAMBIOS_REMOTOS = NINGUNO
```

## 8. Bloqueos exactos

1. MongoDB, Stryker, ZAP y RESTler siguen omitidos en el run aprobado; el plan
   combinado los ejecuta, pero no están certificados hasta que se lance.
2. Cloudinary no puede ejecutarse: el environment `cloudinary-integration` no
   existe y no hay secretos dedicados visibles.
3. La firma OCI no tiene ruta segura sin ACR y sin promoción; el único job de
   firma es `deploy-azure`.
4. La revisión productiva activa sigue sin certificación de pipeline; no se
   reabrió la investigación de procedencia.
5. La observabilidad está preparada en Bicep, no desplegada.
6. El presupuesto de dos réplicas sigue insuficiente y el límite de conexiones
   de Atlas sigue pendiente de verificación.
7. No se declara ningún check manual como PASS hasta que exista un run real.
