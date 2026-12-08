# Cierre prepublicación - Implementación local y simulación

Fecha: 2026-12-06 (hora del centro de México).
Rama: `ci/final-devsecops-hardening`.
SHA base publicado: `c74b7e3cf92212046e657185fe04c30bcb1b655f`.
PR remoto: #103.
Estado remoto: **CLEAN**, CI obligatorio PASS, merge **no ejecutado**.

> Actualización 2026-12-08: la certificación remota del SHA
> `cc75af9325194069e2a70292cecd63f3025d2b5b` detectó el fallo de subida de
> Cloudinary, el pin inválido del workflow OCR y el falso positivo del Quality
> Gate con `manual_controls`. Las correcciones locales, la evidencia y el
> estado remoto actualizado están en
> `docs/cierre-final-certificacion-pr103.md`. Los indicadores de este informe
> se actualizan al estado remoto conocido.

No se ejecutó commit, push, PR, merge, workflow, despliegue, publicación ni
modificación remota. Los cambios de esta sesión son locales y quedan para
revisión humana.

## 1. Verificación inicial

- `git status`: solo cambios locales esperados y el informe de CI remoto
  pendiente de revisión.
- `git rev-parse HEAD`: `c74b7e3cf92212046e657185fe04c30bcb1b655f`.
- `git diff --check`: PASS.
- Worktrees: se consultaron únicamente en modo lectura.
- Docker/WSL: **no utilizados**.
- MongoDB local disponible: `mongod 8.0.37` en `demo-env` (se usó en puerto
  exclusivo 27018 con base sintética y se detuvo al terminar).
- Redis/Cloudinary/Atlas productivos: **no utilizados**.
- Semgrep/Gitleaks: se usaron binarios/venv locales preexistentes, sin
  instalación global.
- Cosign/Trivy/Docker remoto: no se ejecutaron localmente.

## 2. Implementaciones locales

### 2.1 Certificación OCI separada del despliegue

Nuevo workflow: `.github/workflows/oci-certification.yml`.

- Solo `workflow_dispatch`; no `pull_request` ni `push`.
- `environment: azure-dev` y confirmación humana
  `PUBLISH_OCI_<12 hex del SHA>`.
- Exige un run CI **manual** exitoso, del mismo SHA, con:
  - `Build, formato y pruebas`;
  - `Contract Test (OpenAPI)`;
  - `Docker Build`;
  - `Container Scan (Trivy)`;
  - `Semgrep SAST`;
  - `Gitleaks`.
- Descarga `ci-container-image`, `trivy-container-scan`, `test-results` y
  `openapi-contract-tests`.
- Verifica que `image-identity.commit` sea el SHA exacto, que los TRX tengan
  al menos 2000 resultados sin fallos y 66 contratos aprobados.
- Reejecuta `supply_chain.py verify` y valida el tar, SBOM, Trivy e identidad.
- Publica en ACR únicamente después del gate humano, con tag `sha-<SHA>`, y
  comprueba el digest remoto.
- Firma y atesta **por digest**, con Cosign keyless/OIDC; verifica firma,
  identidad, issuer, procedencia y SBOM con `image_signing.py verify`.
- Conserva `oci-certification-evidence`.
- No contiene `az containerapp`, `az deployment group create` ni ninguna
  operación sobre Container Apps.

La ejecución keyless real **no se realizó**. El workflow queda preparado para
que el propietario lo ejecute desde `main` después de autorizar la publicación.

### 2.2 Selección manual explícita de controles

`ci.yml` añade el input `manual_controls`:

- Lista separada por comas:
  `mongo,mutation,zap,restler,cloudinary`.
- Vacío conserva el comportamiento histórico por variables globales.
- `none` no ejecuta controles manuales.
- Cualquier token desconocido falla en `detect-changes`.

Los jobs manuales usan el input como primera opción y las variables solo como
fallback. No es necesario modificar variables globales para una ejecución
explícita. Esto reduce el riesgo de dejar variables habilitadas después de una
prueba.

### 2.3 CD consume certificación OCI, no reconstruye ni firma

El job `deploy-azure` fue redefinido como promoción de una imagen ya
certificada. Nuevos inputs:

- `certified_sha`
- `certified_digest`
- `certification_run_id`
- `confirm_promote` (`PROMOTE_<12 hex>`)

Antes de tocar Container Apps:

1. Exige `workflow_dispatch`, `main`, repositorio autorizado,
   `UNIHOME_ENABLE_AZURE_CD=true`, `UNIHOME_ENABLE_COSIGN=true` y los cuatro
   inputs.
2. Hace checkout con `fetch-depth: 0` y comprueba que el SHA sea ancestro de
   `main` (con profundidad 1 el commit certificado podría no estar presente).
3. Verifica que el run sea exactamente
   `oci-certification.yml`, `workflow_dispatch`, `success`, `main`, con artifact
   `oci-certification-evidence` vigente.
4. Exige `image-identity.commit == certified_sha`, SBOM/Trivy presentes y sin
   CRITICAL/HIGH.
5. Se autentica con OIDC y hace `az acr login` **solo para lectura**: Cosign
   necesita credenciales para consultar la firma y las atestaciones en un ACR
   privado.
6. Verifica con Cosign la firma, la identidad OIDC exacta del workflow de
   certificación y las atestaciones de procedencia y SBOM.
7. Ejecuta `image_signing.py verify` con el run de certificación, el SHA y el
   digest.
8. Confirma que el digest existe en ACR y que no se está usando un tag mutable.
9. Solo entonces actualiza la revisión con `repo@digest`.

El job ya no contiene `docker build`, `docker push`, `cosign sign` ni
`cosign attest`. `az acr login` se usa únicamente para que Cosign pueda leer la
evidencia; no publica ni firma. La ruta legada build+push+sign quedó
**eliminada** del CD. La firma y publicación viven únicamente en
`oci-certification.yml`.

RBAC: la identidad OIDC actual conserva roles de ACR y Container Apps. Para una
separación física de privilegios hacen falta dos identidades federadas:
certificación con `AcrPush` (y sin Container Apps) y promoción con
`Container Apps Contributor` + lectura de ACR (sin `AcrPush`). No se modificó
ningún permiso remoto; queda como requisito de autorización.

### 2.4 Data Protection y M16

Se mantiene el diseño existente:

- `DataProtection__KeyEncryptionKey` de 32 bytes Base64.
- Key ring XML cifrado con AES-256-GCM en `data_protection_keys`.
- Migración M16-001 y guard de esquema.
- Fallback local solo en Development; en Production falta de clave desactiva
  Swagger, no inventa un key ring compartido.
- Rotación mediante `PreviousEncryptionKeys` en orden.
- El runbook de dos réplicas exige secreto y variable antes de escalar.

Procedimientos preparados en este informe:

1. **Instalación inicial:** generar clave con
   `infra/runbooks/generar-data-protection-key.ps1`; guardarla en el almacén
   seguro; aplicarla como secreto del Container App; aplicar M16 con el
   migrador; verificar colección/ledger; arrancar y comprobar Swagger/health.
2. **Reinicio de una réplica:** reiniciar con el mismo secreto y la misma base;
   el key ring debe seguir descifrando. No rotar la clave durante un incidente.
3. **Cambio de imagen:** conservar el mismo secreto y base; el nuevo contenedor
   reutiliza el key ring. M16 es idempotente.
4. **Segunda réplica:** misma clave, misma base y mismo digest; ejecutar el
   runbook H solo con autorización independiente.
5. **Rotación:** añadir la nueva clave como actual y las anteriores en
   `PreviousEncryptionKeys`; desplegar; verificar descifrado; retirar las
   anteriores solo después de una ventana de compatibilidad.
6. **Recuperación de claves anteriores:** restaurar la versión anterior en
   `PreviousEncryptionKeys` sin borrar documentos del key ring.
7. **Fallo de MongoDB:** Swagger/antiforgery falla cerrado; la API móvil no
   depende de Data Protection. No crear un key ring local como sustitución.
8. **Clave ausente:** Production arranca sin Swagger y registra el error; no
   usar clave efímera entre réplicas.
9. **Clave inválida:** la validación de opciones falla; corregir el secreto.
10. **Colección ausente:** aplicar M16 con el migrador; no crear DDL en caliente
    desde la API.
11. **Migración parcial:** ejecutar `verify` y reintentar `apply`; no borrar la
    colección ni el ledger.
12. **Rollback de imagen:** conservar `data_protection_keys` y el mismo secreto;
    una imagen anterior compatible puede seguir descifrando.

La clave nunca se imprime en logs, argumentos, archivos versionados ni
artefactos. Las pruebas usan claves sintéticas.

### 2.5 Redundancia y balanceo

- `infra/main.bicep` vuelve a **1 réplica inicial** (`minReplicas=1`,
  `maxReplicas=1`). El estado 2/2 es una operación humana separada mediante
  `infra/runbooks/habilitar-dos-replicas.ps1`.
- El runbook conserva `Check`/`Apply`/`Verify`/`Rollback`, presupuesto,
  compatibilidad, autorización, digest esperado y health checks.
- El CD no cambia el escalado efectivo; ya validaba min/max antes y después.
- Ambas réplicas deben usar el mismo digest, secretos, base y clave de Data
  Protection.
- Las migraciones se aplican con el migrador, no al arrancar la API.

### 2.6 Observabilidad

`infra/observability.bicep` conserva ocho alertas:

- 4 métricas: CPU, memoria, reinicios y réplicas bajas.
- 4 consultas Log Analytics: 5xx, latencia p95, dependencias fallidas y
  réplicas no saludables.

Se añadieron identidades `SystemAssigned` a las cuatro reglas de consulta y
cuatro asignaciones de `Log Analytics Reader` acotadas al workspace. El Action
Group sigue recibiendo el correo por parámetro externo. El Bicep compila.

No se desplegaron alertas ni se probó su disparo. La validez de dimensiones,
KQL y permisos efectivos queda pendiente del `what-if`/despliegue autorizado.

## 3. Reconciliación productiva local

Búsqueda focalizada y no destructiva:

- Se revisaron los worktrees locales, reflogs, objetos no alcanzables y copias
  locales de documentación.
- No se encontró código fuente ni commit git identificable para el tag
  `0f1411852e1cebd465b4b662ae3763e2aa475acd` ni para el digest
  `sha256:77e6a2...`.
- Los únicos hits locales son informes y el runbook de dos réplicas.
- Los commits no alcanzables encontrados son bumps de dependencias antiguos,
  no relacionados.
- El worktree de respaldo `unihome-backend-respaldo-20261106-170441` está en un
  commit histórico anterior (`8f9e636`), no en la imagen activa.

No se recuperó el origen. Se conserva `SHA_PRODUCTIVO = NV` y no se declara
resuelto el bloqueo. La reconciliación futura requiere una fuente de confianza
del propietario, comparación de contratos/migraciones y una decisión humana.

### 3.1 Ruta excepcional de reconciliación (bloqueada)

No se implementa un bypass automático. Una reconciliación solo podrá
considerarse cuando un responsable humano:

1. Identifique el digest activo esperado y el SHA de la fuente autorizada.
2. Demuestre que la imagen activa es compatible en contratos, DTO, códigos HTTP,
   autorización, migraciones y funcionalidad.
3. Ejecute un CI completo y una certificación OCI sobre ese candidato exacto.
4. Compare el digest activo antes/después y rechace cualquier cambio
   inesperado de imagen, revisión o escalado.
5. Registre una autorización formal con nombre, fecha, digest y evidencia.
6. Use una operación de promoción manual; no un tag mutable, no un bypass
   permanente y no una restauración automática.

Mientras no exista la fuente de confianza y la comparación funcional, la ruta
permanece **BLOQUEADA** y `SHA_PRODUCTIVO=NV`. El guard de drift y el bloqueo de
tag mutable se conservan. El rollback conserva el secreto, el key ring M16 y la
colección `data_protection_keys`; nunca restaura una imagen histórica no
certificada de forma automática.

## 4. Validación local consolidada

| Prueba | Resultado |
|---|---|
| `dotnet restore --locked-mode` | PASS |
| Build Release con `-warnaserror` | PASS: 0 advertencias, 0 errores |
| `dotnet format --verify-no-changes` | PASS |
| Unitarias .NET | **1519 aprobadas, 1 omitida, 0 fallidas** |
| Integración sin Mongo | **562 aprobadas, 24 omitidas, 0 fallidas** |
| Integración con Mongo local | **585 aprobadas, 1 omitida, 0 fallidas** (586 total; incluye las 23 Mongo y las 11 `ForwardedHeadersTests`) |
| Pruebas Mongo específicas | **23/23 esperadas** (55/55 casos Mongo relacionados) |
| OpenAPI/contratos | **66/66** |
| Python `tools/ci` | **479 consideradas, 477 aprobadas, 2 omitidas, 0 fallidas** |
| Semgrep real | **562 archivos, 0 hallazgos, 0 `PartialParsing`; allowlist vacía** |
| Gitleaks real | **239 commits, 0 findings** |
| Gitleaks worktree | **2 falsos positivos históricos ya documentados, 0 nuevos** (tag ACR en `infra/main.bicep` y token sintético en una prueba) |
| YAML | 7 workflows parsean |
| Bicep | `main.bicep` y `observability.bicep` PASS |
| Runbooks PowerShell | Ambos parsean |

Las 2 omisiones Python son symlinks no permitidos en Windows. Las omisiones .NET
son el timeout OCR Unix (Windows) y Cloudinary real (sin credenciales dedicadas).

## 5. M16 real local

Se levantó MongoDB 8.0.37 en `127.0.0.1:27018` con dbpath temporal y base
`unihome_prepub_sim`. La CI fija 8.0.34; la diferencia de parche local no se
oculta y la ejecución en la versión exacta de CI sigue pendiente. Se aplicaron
M01-001…M16-001 y se verificó:

```text
M16-001: Registrada=True, Checksum=True, Índices=True,
         Escrituras pendientes=0, Resultado=VÁLIDO
Segunda ejecución: Sin cambios pendientes.
Colección data_protection_keys: existe, 0 documentos iniciales.
```

La migración es aditiva e idempotente en el entorno local. No se probaron
permisos insuficientes ni fallo parcial porque el MongoDB local no usa
autenticación; quedan como `PENDIENTE_AZURE`.

## 6. Costos estimados

Tarifas conservadas de la estimación existente (Azure Retail Prices API, East
US), con 0.25 vCPU / 0.5 GiB y sin asumir free tier ilimitado:

| Escenario | 1 réplica | 2 réplicas |
|---|---:|---:|
| 24 h, activo | $0.47 | $1.12 |
| 24 h, idle | $0.14 | $0.33 |
| 7 días, activo | $3.28 | $7.81 |
| 7 días, idle | $0.98 | $2.34 |
| 30 días, activo | $14.04 | $33.48 |
| 30 días, idle | $4.21 | $10.04 |

- Presupuesto actual: **$5/mes**.
- Incluso una réplica activa puede superar $5; dos réplicas activas no caben.
- Alertas: Action Group y consultas no tienen una tarifa fija verificada en el
  repositorio; Log Analytics se cobra por ingesta ($2.30/GiB, sujeto a free
  tier). No se inventa un importe.
- MongoDB Atlas y Upstash Redis son externos y usage-based; no se incluyen.
- El bloqueo económico se mantiene: **PRESUPUESTO_DOS_REPLICAS = INSUFICIENTE**.

## 7. Procedimiento futuro de publicación

1. Revisar el diff local y ejecutar la validación consolidada.
2. Commit local con staging selectivo; push/PR solo con autorización humana.
3. Integrar el PR #103 y esperar CI obligatorio + SonarCloud + CodeQL.
4. Desde `main`, lanzar un CI manual del candidato con los controles deseados:
   `manual_controls=mongo,mutation,zap,restler` (Cloudinary solo si existe el
   entorno dedicado).
5. Ejecutar `oci-certification.yml` desde `main` con `source_run_id`,
   `expected_sha` y `confirm_publish`.
6. Revisar `oci-certification-evidence`: digest, SBOM, Trivy, firma,
   atestaciones y verificación OIDC.
7. Desde `main`, ejecutar `ci.yml` con `deploy_to_azure=true` y los inputs
   `certified_sha`, `certified_digest`, `certification_run_id` y
   `confirm_promote=PROMOTE_<12 hex>`. El job `deploy-azure` consume la
   certificación, verifica firma/atestaciones y actualiza por digest; no
   reconstruye, no publica y no firma.
8. Antes del primer uso, separar las identidades RBAC: certificación con
   `AcrPush` y promoción con `Container Apps Contributor` + lectura de ACR,
   sin `AcrPush` en promoción.
9. Aplicar M16 y configurar Data Protection antes de habilitar Swagger.
10. Mantener 1 réplica; el cambio a 2/2 requiere presupuesto, compatibilidad y
    autorización independiente.
11. Rollback: conservar la revisión y el digest anteriores; cambiar la imagen
    por digest y comprobar health, sin borrar `data_protection_keys`.

## 8. Bloqueos y riesgos

- La firma OCI real no se ejecutó; el workflow es local y requiere revisión y
  autorización.
- La separación de identidades RBAC certificación/promoción sigue pendiente; no
  se modificaron roles remotos.
- M16 se ejecutó solo en Mongo local sin autenticación; permisos, fallo parcial
  y Atlas siguen pendientes.
- Data Protection real entre réplicas Azure no se desplegó; la persistencia
  end-to-end del key ring en Mongo queda pendiente.
- Observabilidad no desplegada ni probada con alertas reales.
- ZAP, RESTler y Stryker se ejecutaron en el run combinado `47960647714`;
  Cloudinary falló en la subida y el OCR dedicado falló antes de ejecutar
  pruebas por un pin inválido de acción. Correcciones locales en
  `docs/cierre-final-certificacion-pr103.md`; rerun pendiente.
- El Quality Gate no evaluaba `manual_controls`; se corrigió localmente y se
  validó con pruebas positivas/negativas. Rerun pendiente.
- El PR #103 está `BLOCKED` por el deployment fallido al environment
  `cloudinary-integration` en `cc75af93`; los 4 checks requeridos pasan.
- Reconciliación productiva: `SHA_PRODUCTIVO=NV`.
- Presupuesto de dos réplicas insuficiente; límite Atlas no verificado.
- Cola Push best-effort: pérdida posible al reiniciar; riesgo residual.
- Sin redundancia zonal/regional.

## 9. Indicadores

```text
IMPLEMENTACION_LOCAL = READY
FIRMA_OCI_INDEPENDIENTE = PREPARADA_NO_EJECUTADA
CI_CD_SEPARADOS = PASS (workflow OCI aislado; CD consume certificación y no reconstruye/publica/firma)
CD_CONSUME_CERTIFICACION_OCI = PASS
RUTA_LEGADA_BUILD_PUSH_SIGN = ELIMINADA
RBAC_SEPARACION = PENDIENTE_AUTORIZACION (identidad actual conserva AcrPush + Container Apps)
FIRMA_OCI_REAL = PENDIENTE_PUBLICACION
SIMULACION_S04 = PASS_REAL_LOCAL (escritura/lectura entre procesos, sesión y recuperación)
PERSISTENCIA_ENTRE_REPLICAS = PASS_REAL_LOCAL (Mongo local compartido)
RECUPERACION_INSTANCIA_LOCAL = PASS_REAL_LOCAL (A detenida y reiniciada; B siguió)
FORWARDED_HEADERS_TESTS = 11/11
MONGODB_REAL_LOCAL = 23/23 esperadas (55/55 casos Mongo)
M16 = PASS_REAL_LOCAL (8.0.37; permisos y fallo parcial PENDIENTE_AZURE)
DATA_PROTECTION = PASS_SIMULACION (DI/key ring/cross-provider); persistencia real Azure PENDIENTE
OCR = PASS_REAL_LOCAL Windows + 7/7 pruebas OCR en CI remoto; workflow dedicado CORREGIDO_LOCAL, RERUN_PENDIENTE
REDUNDANCIA_LOCAL = PASS_REAL_LOCAL_LIMITADO (dos procesos + estado funcional; sin Azure)
OBSERVABILIDAD = PASS_ESTATICO_NO_DESPLEGADA
RECONCILIACION_PRODUCTIVA = NV_NO_RECUPERADA
SIMULACIONES_TOTALES = 15
SIMULACIONES_APROBADAS = 15/15 (9 PASS_REAL_LOCAL, 5 PASS_SIMULACION, 1 PASS_ESTATICO)
SIMULACIONES_PARCIALES = 0
SIMULACIONES_FALLIDAS = 0
SIMULACIONES_NO_EJECUTADAS = 0
PRUEBAS_DOTNET = 1519 unitarias + 585 integración = 2104 aprobadas; 2 omitidas; 0 fallidas
PRUEBAS_PYTHON = 479 consideradas, 477 aprobadas, 2 omitidas, 0 fallidas
SEMGREP = PASS (562 archivos, 0 hallazgos, 0 PartialParsing; allowlist vacía)
GITLEAKS = PASS (239 commits, 0 findings)
GITLEAKS_WORKTREE = 2 FP CONOCIDOS, 0 NUEVOS
CONTRATOS_BACKEND = PRESERVADOS (66/66)
DEVSECOPS_ACREDITADO = 86%
DEVSECOPS_PROYECTADO = 94% condicionado
PRESUPUESTO_DOS_REPLICAS = INSUFICIENTE
CANDIDATO_PARA_COMMIT_LOCAL = READY
CANDIDATO_PARA_PUBLICACION = BLOCKED (Cloudinary + OCR + rerun del gate)
DESPLIEGUE = NO_AUTORIZADO
SEGUNDA_REPLICA_PRODUCTIVA = NO_AUTORIZADA
BLOQUEOS = Cloudinary 403 resuelto; integridad visual (fl_strip_profile reencodea) y borrado con DestroyAsync/Invalidate pendientes de rerun real; OCR dedicado falló por pin inválido (corregido, rerun pendiente); Quality Gate no evaluaba manual_controls (corregido, rerun pendiente); PR BLOCKED por deployment fallido a cloudinary-integration; firma OCI real no ejecutada; RBAC certificación/promoción sin separar; M16 requiere permisos/fallo parcial en Azure; Data Protection end-to-end pendiente; observabilidad no desplegada; reconciliación SHA_PRODUCTIVO=NV; presupuesto de dos réplicas insuficiente; límite Atlas no verificado; push best-effort
CAMBIOS_REMOTOS = NINGUNO
```

La puntuación acreditada sube de 82% a **86%** exclusivamente por la evidencia
real de ZAP y RESTler en el SHA `cc75af93`: 20 PASS + 3 PARTIAL × 0.5 + 2 FAIL
= 21.5/25. No se acreditan Cloudinary, OCR, el gate corregido sin rerun, la
firma OCI ni la observabilidad desplegada. El 94% continúa condicionado a
reconciliación, observabilidad desplegada y firma real verificada.

## 10. Staging selectivo y commit local (no ejecutado)

```powershell
git status --short --branch
git diff --check
git diff --stat

git add .github/workflows/ci.yml `
  .github/workflows/oci-certification.yml `
  infra/main.bicep `
  infra/main.parameters.example.json `
  infra/observability.bicep `
  tests/UniHome.IntegrationTests/ProductionApiFactory.cs `
  tools/ci/azure_cd_guard.py `
  tools/ci/test_azure_cd_workflow.py `
  tools/ci/test_ci_security.py `
  tools/ci/test_oci_certification.py `
  tools/ci/test_replica_observability.py `
  docs/cierre-final-prepublicacion.md `
  docs/cierre-final-simulaciones.md `
  docs/cierre-final-ci-remoto-pr103.md `
  Memoria.md

git diff --cached --stat
git commit -m "security(ci): separar publicacion OCI y preparar prepublicacion local"
```

No se ejecutó el commit. El propietario debe revisar antes de publicar.
