# Cierre final DevSecOps - Sesión B (Paquetes G y H)

**Fecha de trabajo:** domingo 6 de diciembre de 2026, hora del centro de México.
**Rama:** `ci/final-devsecops-hardening`.
**SHA de trabajo:** `4638379692c9dae86c0563bb56ac6016533045ac`.
**Repositorio móvil leído:** `C:\Users\Admin\Proyectos\UniHome\unihome-mobile-readonly`
(`007318496b4a5be771b4ec32563ae389a0dc0f99`, limpio, sin modificaciones).
**Alcance:** CI/CD, DevSecOps, cadena de suministro, observabilidad y preparación
de la segunda réplica. No se modificó Azure, ACR, RBAC, identidades, secretos,
variables de GitHub, environments, `src/`, pruebas .NET, Android ni documentación
compartida.

> **Hallazgo crítico de estado actual:** la revisión activa en producción no es
> la que desplegó el último CD. El CD del run `47618312887` desplegó el digest
> `sha256:8de775...` a las 06:43 UTC; a las 07:06 UTC una revisión posterior
> (`unihome-api--verif-pub-20261206`) puso la etiqueta
> `unihome-api` con la etiqueta `0f1411852e1cebd465b4b662ae3763e2aa475acd`,
> cuyo digest es `sha256:77e6a2...`.
>
> La investigación de solo lectura encontró que la imagen fue construida por
> **ACR Tasks QuickRun `ca5`** el 2026-12-06 de 07:04:03 a 07:05:59 UTC, desde
> un contexto local subido con `az acr build` (`listBuildSourceUploadUrl`), y
> desplegada por la **cuenta humana propietaria de la suscripción** mediante un
> `PATCH` a Container Apps a las 07:06:35 UTC. No existe run de GitHub, commit,
> rama, tag ni objeto Git accesible con `0f141185...`; el quick run no registra
> `sourceLocation` ni commit. La imagen no tiene SBOM, Trivy, firma ni
> atestaciones. **Clasificación: `CAMBIO_AUTORIZADO_SIN_CERTIFICACION`**, con
> autorización formal no documentada y contenido funcional no certificado. No
> se corrigió porque esta sesión no puede modificar Azure.

## Resumen ejecutivo

- **Cambios locales listos:** firma/atestación Cosign, guard de escalado en CD,
  Bicep de observabilidad, runbook de 2 réplicas y 435 pruebas Python verdes
(4 omitidas: 2 condicionales a la integración de M16 y 2 preexistentes).
- **Acreditado hoy:** 80% (17 PASS, 6 PARTIAL, 2 FAIL). La línea base era 82%;
  la diferencia es la deriva del artefacto activo, no una relajación de gates.
- **Proyectado:** 94% si se reconcilia el artefacto activo y se ejecutan
  Semgrep, ZAP, RESTler, observabilidad y firma. Sin reconciliar #20, máximo 92%.
- **H:** listo para gate humano, **no para Apply** hasta resolver artefacto
  activo, presupuesto y verificación de Atlas.
- **G:** parcial; ZAP/RESTler no corrieron sobre el SHA final, Semgrep sigue con
  parsing parcial, Pact no tiene contratos y la firma aún no se ejecutó en CI.
- **Cambios remotos:** ninguno.

---

## 1. SHA y rama

| Dato | Valor |
|---|---|
| Rama | `ci/final-devsecops-hardening` |
| HEAD | `4638379692c9dae86c0563bb56ac6016533045ac` |
| `origin/main` | `4638379692c9dae86c0563bb56ac6016533045ac` (mismo commit) |
| Worktree | `C:\Users\Admin\Proyectos\UniHome\unihome-backend-devsecops-final` |
| Árbol de trabajo | Solo cambios locales de la sesión B; sin commits, push ni PR |
| Repositorio móvil | `unihome-mobile-readonly` en `007318496b4a5be771b4ec32563ae389a0dc0f99` |

No se ejecutó `git push`, `gh pr create`, `gh pr merge`, `git commit` ni ningún
cambio remoto.

---

## 2. Estado actual de CI/CD

### 2.1 Workflows y disparadores

| Workflow | Disparador | Observación |
|---|---|---|
| `.github/workflows/ci.yml` | PR a `main`, push a `main`, `workflow_dispatch` | Pipeline principal; deploy manual y protegido |
| `.github/workflows/publish-acr.yml` | `workflow_dispatch` | Publicación ACR-only de un commit histórico fijo (`33ed1b3`); no es el CD actual |
| `.github/workflows/codeql.yml` | PR/push/agenda | CodeQL |
| `.github/workflows/ocr-documental.yml` | `workflow_dispatch` | OCR real con Tesseract; **sin ejecuciones registradas** |
| `.github/workflows/azure-oidc-preflight.yml` | manual | Preflight OIDC de solo lectura |
| `.github/workflows/production-drift.yml` | manual | Compara digest activo vs último deploy certificado; solo lectura |

### 2.2 Gates y permisos relevantes

- `permissions` global: `contents: read`.
- Deploy: `actions: read`, `contents: read`, `id-token: write` (ya existía).
- Environment `azure-dev` con revisor requerido y branch policy.
- `deploy-azure` exige `workflow_dispatch`, `refs/heads/main`,
  `vars.UNIHOME_ENABLE_AZURE_CD=true`, `inputs.deploy_to_azure=true` y el
  environment protegido.
- `PR Quality Gate` trata `skipped` como no aprobado; no se debilitó.
- Semgrep, SonarCloud, Gitleaks, Trivy, Dockle, Container Smoke, OpenAPI,
  Stryker y el gate de hardening se conservan.
- Artefactos principales: `ci-container-image` (TAR + identidad),
  `trivy-container-scan` (Trivy + SBOM + checksum), `semgrep-sast-report`,
  `unihome-hardening-report`, `azure-cd-evidence`, `image-signature-evidence`,
  `production-drift-evidence`, `dast-zap-results`, `restler-fuzzing-results`,
  `ocr-documental-results`.
- Mecanismo de despliegue: se construye una sola vez, se descarga el TAR
  certificado, se publica el tag SHA, se verifica el digest remoto, se actualiza
  la revisión por `@sha256`, se esperan health checks y se conserva rollback a la
  revisión anterior.

### 2.3 Último run relevante

| Dato | Valor |
|---|---|
| Run | `47618312887` (`workflow_dispatch`, `main`) |
| SHA | `4638379692c9dae86c0563bb56ac6016533045ac` |
| Resultado global | `success` |
| Deploy job | `145984725196`, `success` |
| Imagen CI publicada | `acrunihomedev.azurecr.io/unihome-api:4638379...` |
| Digest CI | `sha256:8de77574875a354b46510b1c98950af6f6f42a97f5369eb884e351a3de5fa8f1` (OCI index) |
| Revisión CI | `unihome-api--sha-47618312887-1` (hoy inactiva) |
| ZAP / RESTler / Pact | `skipped` (`UNIHOME_ENABLE_ZAP=false`, `UNIHOME_ENABLE_RESTLER=false`, Pact sin contratos) |
| Cloudinary | `skipped` |

**Estado productivo actual (lectura Azure):**

| Dato | Valor |
|---|---|
| Revisión activa | `unihome-api--verif-pub-20261206` |
| Creada | `2026-12-06T07:06:42Z` |
| Imagen | `acrunihomedev.azurecr.io/unihome-api:0f1411852e1cebd465b4b662ae3763e2aa475acd` (**tag, no digest**) |
| Digest del tag | `sha256:77e6a2f744e3ee87c0869b61d778a5197010a61c8a73034f0317939ea8069cf4` |
| Origen | ACR Tasks QuickRun `ca5` (contexto local `az acr build`), 07:04:03–07:05:59 UTC |
| Media type | `application/vnd.docker.distribution.manifest.v2+json` (schema 2) |
| Réplicas | 1/1, `Healthy`, 100% de tráfico |
| Commit del tag | **No verificable**: `0f141185...` no existe en GitHub, en los worktrees ni en los objetos Git accesibles; ACR QuickRun no registra commit |
| SBOM/Trivy/firma de esa imagen | **No acreditados** |

Esto explica por qué el control #20 de la matriz se reporta como `PARTIAL` en
esta sesión: el mecanismo de CD sí despliega por digest, pero la revisión activa
fue reemplazada fuera del CD por una etiqueta no trazable. La clasificación
detallada y los escenarios de reconciliación están en la sección 2.5.

### 2.4 Variables de repositorio observadas (solo lectura)

`UNIHOME_ENABLE_SONAR=true`, `UNIHOME_ENABLE_DOCKER=true`,
`UNIHOME_ENABLE_MONGO_CI=true`, `UNIHOME_ENABLE_MUTATION=true`,
`UNIHOME_ENABLE_AZURE_CD=true`, `UNIHOME_ENABLE_ZAP=false`,
`UNIHOME_ENABLE_RESTLER=false`. No se modificó ninguna.

### 2.5 Investigación de procedencia de la imagen activa (solo lectura)

#### 2.5.1 Evidencia GitHub

| Consulta | Resultado |
|---|---|
| `origin/main` | `4638379692c9dae86c0563bb56ac6016533045ac` |
| Run `47618312887` | `workflow_dispatch`, `main`, actor `Leslie-Neri`, 06:31:09–06:44:34 UTC, `success` |
| SHA del run | `4638379692c9dae86c0563bb56ac6016533045ac` |
| Deploy job | `145984725196`, `success`, 06:42:52–06:44:33 UTC; environment `azure-dev` |
| Evidencia del deploy | `azure-deploy-summary.txt`: `image_digest=sha256:8de775...`, `new_revision=unihome-api--sha-47618312887-1`, `result=success` |
| Artefactos | `ci-container-image`, `trivy-container-scan` (SBOM+identidad), `azure-cd-evidence`, `semgrep-sast-report`, `test-results`, `mutation-test-results`, `openapi-contract-tests` |
| Workflows después de 06:40 UTC | **Ninguno** (`actions/runs?created=>=2026-12-06T06:40:00Z` vacío) |
| Commits en `main` el 2026-12-06 | **Ninguno** (`commits?since=2026-12-06`) |
| PR #102 | Fusionado 2026-12-05 00:47 UTC; merge `4638379` |
| PR #101 | Abierto, solo documentación; no toca producción |
| Ramas/tags | `main` protegida; ninguna rama/tag apunta a `0f141185...` |
| Commit `0f141185...` en backend/mobile/landing | **No encontrado** (`422 No commit found`) |
| Búsqueda GitHub de commits/código | `total_count=0` |
| Objetos locales accesibles | **No encontrado** en los worktrees ni en los 3 repos Git accesibles de `C:\Users\Admin\Proyectos` |

**Distinción importante:** no es lo mismo “no encontrado” que “no existente”. El commit
`0f141185...` no está en ninguna referencia, objeto o API accesible; no se puede
afirmar que nunca existió en un clon local no accesible. La **procedencia
verificable** sí es inexistente para este repositorio. El token actual no tiene
acceso al audit log de organización de GitHub, por lo que no se pudo verificar
una posible referencia efímera creada y eliminada; esa es una limitación
explícita de la evidencia.

#### 2.5.2 Evidencia Azure Container Apps

| Dato | Valor |
|---|---|
| Revisión activa | `unihome-api--verif-pub-20261206` |
| Creada | `2026-12-06T07:06:42Z` |
| `lastModifiedAt` | `2026-12-06T07:06:35.3463841Z` |
| `lastModifiedBy` | Cuenta humana propietaria de la suscripción (correo redactado); `lastModifiedByType=User` |
| Imagen | `acrunihomedev.azurecr.io/unihome-api:0f1411852e1cebd465b4b662ae3763e2aa475acd` (**tag, no digest**) |
| Digest del tag | `sha256:77e6a2f744e3ee87c0869b61d778a5197010a61c8a73034f0317939ea8069cf4` |
| Réplicas | 1/1, `Running`/`Healthy`, 100% tráfico |
| Health | `/health/live` y `/health/ready` en 200 (runbook `Check`) |
| Activity Log 07:06:35 | `Microsoft.App/containerApps/write`, `PATCH`, `Accepted`, correlation `1c25239e-65ae-4827-9f5b-ebff7507e05c` |
| Caller | Cuenta humana propietaria (correo redactado), `idtyp=user`, appid Azure CLI `04b07795-...`, MFA (`pwd,mfa`) |
| Historial | 30 escrituras previas de Container Apps por la misma cuenta desde 2026-11-30; 3 IPs históricas; la operación de 07:06 es consistente con ese patrón |
| RBAC/cambios de identidad en la ventana 06:45–07:20 del RG | **Ninguno observado**; no hay `roleAssignments/write`, federaciones, managed identities ni secretos modificados |
| Revisión anterior | `unihome-api--sha-47618312887-1`, digest `8de775`, inactiva, `Healthy`, 0 réplicas |

No se imprimieron correo, IP, tokens ni cuerpos de solicitud. El Activity Log se
consultó con proyección explícita.

#### 2.5.3 Evidencia Azure Container Registry

| Dato | Imagen CI certificada | Imagen activa |
|---|---|---|
| Tag | `4638379692c9dae86c0563bb56ac6016533045ac` | `0f1411852e1cebd465b4b662ae3763e2aa475acd` |
| Digest | `sha256:8de77574875a354b46510b1c98950af6f6f42a97f5369eb884e351a3de5fa8f1` | `sha256:77e6a2f744e3ee87c0869b61d778a5197010a61c8a73034f0317939ea8069cf4` |
| Media type | `application/vnd.oci.image.index.v1+json` | `application/vnd.docker.distribution.manifest.v2+json` |
| Config digest | `sha256:d324ec08de81a50905e19933c85d261252428446b6e84be1bbd9704112c49f55` | `sha256:fa61bcf78c336329b848205a4a2949e4a0e628a314d779ef5ed789e9b40a080a` |
| Creada | 2026-12-06T06:43:32Z (push del CD) | 2026-12-06T07:05:33Z (config), push 07:05:56Z |
| Capas | 9 | 9; 6 digests compartidos, 3 distintos |
| Etiquetas OCI | Sin label de commit; solo `org.opencontainers.image.version=24.04` | Igual |
| SBOM | CycloneDX 1.7, 223 componentes, SHA-256 `61029c...` | **No acreditado** |
| Trivy | 0 CRITICAL, 0 HIGH, 108 MEDIUM, 12 LOW | **No acreditado** |
| Firma/atestación/referrers | Sin firma Cosign (el gate no se ejecutó) | **Sin firma, sin atestación, sin referrers** |
| Origen | Run GitHub `47618312887`, commit `4638379`; build BuildKit en CI | ACR Tasks QuickRun `ca5`, contexto local subido con `az acr build`; `sourceLocation=null`, `taskId=null`; builder clásico en el historial |

Para leer el config OCI se usó un token ACR temporal de solo lectura, no
persistido ni impreso; no se descargaron capas de la imagen.

**QuickRun `ca5`:** 07:04:03–07:05:59 UTC, `runType=QuickRun`, contexto
4.491 MB, Dockerfile de 13 pasos, salida
`0f141185... -> sha256:77e6...`, push 07:05:56. Activity Log de ACR:
`listBuildSourceUploadUrl` 07:04:01 (correlation `6fbbcfe5-2a92-409d-a1fa-8f9ebb5c7f46`)
y `scheduleRun` 07:04:03 (correlation `8137629a-9c65-4048-8ab7-6cc7f8abbc5a`),
ambos por la misma cuenta humana propietaria.

El repositorio tiene 31 tags y ninguno contiene `sig`, `att`, `sbom` ni
`sha256-`; el endpoint OCI de referrers devolvió 0 manifiestos para ambos
digests. No hay firma ni atestación que verificar.

**Patrón histórico de quick builds:** `ca4` (tag `23a88d...`), `ca3`
(`5fa9dca...`) y `ca1` (`29096f...`) tampoco existen en GitHub; `ca2`
(`01dcd12...`) sí. Es decir, el uso de tags de 40 hex no publicados es una
práctica previa, no una anomalía única de `0f141185...`. Esto reduce la
hipótesis de intrusión, pero **no certifica** el contenido.

#### 2.5.4 Clasificación

**`PROCEDENCIA_IMAGEN_ACTIVA = CAMBIO_AUTORIZADO_SIN_CERTIFICACION`.**

Justificación:

- **Atribución:** la operación de ACR y la de Container Apps fueron ejecutadas
  por la cuenta humana propietaria de la suscripción, con MFA y un patrón de 30
  escrituras previas. No hay una identidad desconocida ni un service principal
  no autorizado. El actor del run de GitHub es `Leslie-Neri`, distinto del
  caller de Azure; no se asume que sean la misma persona.
- **No hay indicios de intrusión observados:** no hubo cambios de RBAC,
  federación, identidades, secretos ni role assignments; no hubo un run de
  GitHub posterior; el caller es consistente con el propietario.
- **No hay certificación:** la imagen se construyó fuera del pipeline, desde un
  contexto local sin `sourceLocation`/commit, y se desplegó por tag mutable. No
  tiene SBOM, Trivy, firma, atestación ni identidad de artefacto.
- **Autorización formal no documentada:** ser propietario permite la escritura,
  pero no equivale a una aprobación registrada del cambio. El contenido
  funcional no es verificable sin inspeccionar capas/ejecutar la imagen, lo que
  no se hizo por restricción de seguridad.

Se elige esta categoría y no `EVIDENCIA_INSUFICIENTE` porque la identidad y el
permiso están verificados; lo que falta es la certificación del contenido y la
aprobación formal. Si el evaluador exige aprobación documentada, la categoría
debe degradarse a `EVIDENCIA_INSUFICIENTE`.

Limitaciones de la evidencia: el token no permite leer el audit log de
organización de GitHub; ACR no tiene diagnostic settings de data plane; no se
descargaron ni ejecutaron capas de la imagen de procedencia desconocida; ACR
QuickRun no conserva el contexto fuente ni un commit; no se consultó MongoDB
productivo (no se usaron credenciales de base de datos ni se hicieron lecturas
de datos); no hay un registro formal de aprobación del cambio de las 07:06.

`SHA_PRODUCTIVO = NV` (no verificable). `DIGEST_PRODUCTIVO =
sha256:77e6a2...`. `ULTIMO_DIGEST_CERTIFICADO = sha256:8de775...`.
`IDENTIDAD_RESPONSABLE = verificada` (cuenta humana propietaria; aprobación
formal `NV`).

#### 2.5.5 Escenarios de reconciliación (no ejecutados)

**ESCENARIO A — la imagen activa corresponde a código legítimo recuperable.**

- Evidencia requerida: el responsable identifica el árbol/commit exacto usado en
  `az acr build`; el commit se publica en una rama; CI reconstruye y certifica;
  se comparan contratos, migraciones y comportamiento; se revisa el diff contra
  `4638379`.
- Riesgos: el árbol local puede contener cambios no revisados; el commit puede
  no ser el que produjo la imagen; la base ya puede tener migraciones nuevas.
- Recuperación: publicar el commit, ejecutar CI completo, desplegar la imagen
  certificada por digest, no el tag. No se reemplaza la revisión actual hasta
  que la nueva esté Healthy.
- Comandos propuestos (no ejecutar; requieren autorización y un worktree/rama
  autorizados, nunca el worktree de la sesión A):
  ```powershell
  git status --short
  git add <archivos-revisados>
  git commit -m "fix(produccion): reconstruir procedencia de la imagen activa"
  git push origin <rama-autorizada>
  gh workflow run ci.yml --repo unihome0412/unihome-backend `
    --ref <rama-autorizada> -f deploy_to_azure=false -f run_mongo_only=false
  ```
  Tras el CI, el deploy solo se hace por el flujo normal con
  `UNIHOME_ENABLE_AZURE_CD=true` y aprobación del environment.
- Health: `/health/live` y `/health/ready` 200; digest de la revisión =
  digest certificado; rollback a la revisión anterior si falla.

**ESCENARIO B — la imagen activa no tiene procedencia verificable, pero existe
una imagen certificada y funcionalmente compatible (`8de775`).**

- Evidencia requerida: comparación OpenAPI/funcional entre `4638379` y el
  comportamiento actual; revisión de migraciones y esquema de Mongo; smoke
  tests; aceptación humana de funcionalidades que se perderían.
- Riesgos: **alto** si la imagen activa contiene cambios de código o datos que
  `8de775` no entiende; el estado de MongoDB ya puede incluir migraciones
  posteriores. No se debe asumir compatibilidad solo porque el health check
  responde.
- Recuperación: primero en un entorno aislado/staging, nunca directo en
  producción; ejecutar migraciones en modo verificación; probar contratos y
  flujos críticos; luego actualizar producción por digest con revision suffix.
- Comando propuesto (solo después de staging y aprobación):
  ```powershell
  az containerapp update `
    --name unihome-api `
    --resource-group rg-unihome-dev `
    --image "acrunihomedev.azurecr.io/unihome-api@sha256:8de77574875a354b46510b1c98950af6f6f42a97f5369eb884e351a3de5fa8f1" `
    --revision-suffix "recon-b-YYYYMMDDHHMMSS"
  ```
  Verificar digest de la revisión, 1/1 Healthy, health 200 y logs; rollback a
  la revisión `verif-pub-20261206` si falla (aunque su tag no sea certificado).
- Impacto: posible pérdida de funcionalidad introducida después de `4638379`;
  `RIESGO_DE_REGRESION = ALTO` sin comparación funcional.

**ESCENARIO C — indicios suficientes de modificación no autorizada.**

- Evidencia requerida: caller desconocido, cambio de RBAC/credenciales,
  alteración de ACR, tag firmado por identidad no autorizada, o contenido que no
  corresponde a ningún responsable. Hoy **no** se observaron esos indicios.
- Contención propuesta, solo con autorización humana: preservar Activity Log,
  manifiestos/config de ACR, revisión, artefactos; revisar accesos; rotar
  credenciales si hay exposición; restringir escrituras; no borrar imágenes ni
  revisiones.
- Comandos de preservación (solo lectura, no ejecutados):
  ```powershell
  az monitor activity-log list --resource-id <container-app-id> `
    --start-time 2026-12-06T06:30:00Z --end-time 2026-12-06T08:00:00Z `
    -o json > evidencia-activity-log.json
  az acr manifest show -r acrunihomedev `
    -n "unihome-api@sha256:77e6a2f744e3ee87c0869b61d778a5197010a61c8a73034f0317939ea8069cf4" `
    --raw > evidencia-manifest-77e6.json
  az containerapp revision show -n unihome-api -g rg-unihome-dev `
    --revision unihome-api--verif-pub-20261206 -o json > evidencia-revision.json
  ```
- Rollback: solo después del análisis y con aprobación; no se propone restaurar
  a ciegas.

**Autorizaciones humanas mínimas por escenario:**

| Escenario | Autorizaciones |
|---|---|
| A | Responsable del código + revisor de seguridad + aprobación del environment `azure-dev`; commit/PR y CI completo |
| B | Responsable de producto + DBA/operación + seguridad + aprobación del environment; staging previo |
| C | Responsable de seguridad/incidente + propietario del recurso; preservación de evidencia antes de cualquier cambio |

**Verificación común después de cualquier escenario (propuesta, no ejecutada):**

```powershell
$app = az containerapp show -n unihome-api -g rg-unihome-dev `
  --query '{image:properties.template.containers[0].image,revision:properties.latestRevisionName,health:properties.healthState}' -o json | ConvertFrom-Json
$app
$digest = az acr repository show -n acrunihomedev `
  --image "unihome-api:<tag-usado>" --query digest -o tsv
if ($digest -notmatch '^sha256:[0-9a-f]{64}$') { throw 'Digest no verificable' }
Invoke-WebRequest "https://unihome-api.agreeablesky-4cd63e24.eastus.azurecontainerapps.io/health/live" -UseBasicParsing
Invoke-WebRequest "https://unihome-api.agreeablesky-4cd63e24.eastus.azurecontainerapps.io/health/ready" -UseBasicParsing
```

Rollback de una promoción fallida: conservar la revisión anterior y volver a
ella con `az containerapp revision show`/`activate` o un `update` con el digest
anterior, **solo después de confirmar compatibilidad**. No se propone como
automático.

#### 2.5.6 Prevención de nuevas pérdidas de trazabilidad

Se añadió un control local de solo lectura:

- `tools/ci/production_drift.py`: compara el digest activo con el artifact
  `azure-cd-evidence` del último deploy certificado; falla si el digest difiere
  o si la referencia activa es un tag.
- `.github/workflows/production-drift.yml`: `workflow_dispatch` manual, con
  `actions: read`, `contents: read`, `id-token: write` y environment
  `azure-dev`; descarga la evidencia certificada, consulta Container App/ACR y
  no escribe en Azure.
- El job `deploy-azure` bloquea la promoción si la revisión activa usa un tag
  mutable, sin afectar los jobs de CI/PR. La comprobación de digest certificado
  sigue siendo un gate humano previo (runbook).
- Pruebas: 16 casos en `tools/ci/test_production_drift.py` (match, tag, drift,
  evidencia incompleta/fallida, CLI y workflow).
- Ejecución real de solo lectura contra la evidencia `47618312887` y el estado
  actual: **`DRIFT`**, exit 1, `esperado=8de775`, `real=77e6`, revisión
  `verif-pub-20261206`. No se restauró nada.

Riesgos estructurales identificados, sin cambios remotos:

- El propietario conserva permisos amplios de escritura y puede usar Azure CLI
  o Portal fuera de GitHub; el environment solo protege el flujo de GitHub.
- Los tags de ACR son mutables; el CD ya promueve por digest, pero una persona
  puede desplegar un tag.
- No existe una política de Azure que impida `Microsoft.App/containerApps/write`
  fuera del service principal de CI.
- No hay detección programada de drift; el workflow nuevo es manual.
- La firma/atestación aún no se ejecutó; no protege imágenes históricas.

Comando propuesto para el control de drift (no ejecutado):
```powershell
gh workflow run production-drift.yml --repo unihome0412/unihome-backend `
  --ref main -f expected_run_id=47618312887
```

---

## 3. Archivos modificados

| Archivo | Cambio | Prueba |
|---|---|---|
| `.github/workflows/ci.yml` | Firma/atestación Cosign keyless por digest; verificación antes de desplegar; guard de escalado; M16 en Mongo/DAST/RESTler; bloqueo de promoción con tag; ZAP/RESTler aceptan `ci/*` | `test_ci_security.py`, `test_azure_cd_workflow.py`, `test_hardening.py`, `test_m16_migration.py` |
| `.github/workflows/production-drift.yml` | Detección manual de drift productivo, solo lectura | `test_production_drift.py`, `test_ci_security.py` |
| `.github/workflows/ocr-documental.yml` | Ejecuta el timeout OCR Unix si existe; si falta, falla; valida el TRX | `test_ci_security.py` |
| `tools/ci/production_drift.py` | Compara digest activo vs artifact certificado | 16 pruebas |
| `tools/ci/test_production_drift.py` | Casos match/tag/drift/evidencia/CLI/workflow | Ejecutado |
| `tools/ci/test_m16_migration.py` | M16 en workflows, resumen y código de A | 8 pruebas |
| `tools/ci/mongo_ci_summary.py` | Exige 23 pruebas Mongo reales e inicialización M16 | `test_mongo_ci_summary.py` |
| `tools/ci/test_mongo_ci_summary.py` | Actualiza expectativa a 23 pruebas | Ejecutado |
| `tools/UniHome.MongoMigrator/README.md` | Documenta M16, privilegios y rotación | `test_m16_migration.py` |
| `infra/main.bicep` | Objetivo `minReplicas=2`/`maxReplicas=2`; secretos `gemini-api-key` y Data Protection; variables de auto-decisión y modelo IA | `test_replica_observability.py`; `az bicep build` |
| `infra/main.parameters.example.json` | `minReplicas=2`, `maxReplicas=2`, `geminiApiKey`, `dataProtectionKeyEncryptionKey`; retira `legacyAcrCredential` | `test_replica_observability.py` |
| `infra/runbooks/generar-data-protection-key.ps1` | Genera 32 bytes sin imprimir el secreto; portapapeles opcional y limpieza | `test_replica_observability.py`; parser |
| `infra/observability.bicep` | Action Group y 8 alertas (5xx, latencia p95, dependencias, CPU, memoria, reinicios, réplicas y eventos no saludables) | `az bicep build` |
| `infra/observability.parameters.example.json` | Parámetros externos de ejemplo; correo placeholder | Revisión local |
| `infra/runbooks/habilitar-dos-replicas.ps1` | Runbook `Check`/`Apply`/`Verify`/`Rollback` | Parser PowerShell + `-Mode Check` real |
| `infra/runbooks/dos-replicas.kql` | Consultas de distribución, 5xx, latencia, dependencias y sesiones | `test_replica_observability.py` |
| `tools/ci/image_signing.py` | Procedencia SLSA v0.2 + verificación estricta de firma/atestaciones/SBOM | 29 pruebas nuevas |
| `tools/ci/test_image_signing.py` | Casos positivos y negativos de firma, identidad, digest, atestación y SBOM | Ejecutado |
| `tools/ci/test_replica_observability.py` | Invariantes de H, Bicep y runbook | 21 pruebas |
| `tools/ci/test_ci_security.py` | Firma OCI, OCR, separación CI/deploy y drift | 38 pruebas |
| `tools/ci/test_azure_cd_workflow.py` | No cambiar escalado y bloquear tag mutable | 37 pruebas |
| `tools/ci/test_hardening.py` | Ref `ci/*` para DAST/RESTler manual | Ejecutado |
| `tools/ci/hardening.py` | Permite `ci/*` en los jobs manuales | Ejecutado |
| `tools/semgrep/README.md` | Evidencia exacta de los 6 archivos con parsing parcial y transferencia a A | Revisión local |
| `docs/cierre-final-sesion-b.md` | Este informe | - |

No se modificó `src/`, `tests/`, `Memoria.md`, `docs/` compartidos, Android,
`publish-acr.yml` ni `codeql.yml`. `ocr-documental.yml` se modificó solo para
añadir la ejecución condicional y la validación TRX del timeout OCR; no se
alteró ninguna prueba.

---

## 4. Controles corregidos

### 4.1 Firma y atestación OCI (G3)

- Se añadió firma **keyless** con Cosign `v2.6.6` (instalador
  `sigstore/cosign-installer@881c63bd...`, acción fijada por SHA).
- La firma se hace sobre `${ACR}/${repo}@${digest}`, nunca sobre el tag móvil.
- Se genera un predicado SLSA v0.2 con commit, run, intento, workflow,
  identidad, imagen y SHA-256 del SBOM.
- Se atestigua la procedencia (`--type slsaprovenance`) y el SBOM
  (`--type cyclonedx`).
- Antes de `az containerapp update` se ejecuta `cosign verify` y
  `cosign verify-attestation` con identidad exacta
  (`https://github.com/unihome0412/unihome-backend/.github/workflows/ci.yml@refs/heads/main`)
  y emisor `https://token.actions.githubusercontent.com`.
- `tools/ci/image_signing.py` falla cerrado si falta firma, el digest no
  coincide, la identidad/emisor es incorrecta, la atestación no corresponde o
  el SBOM atestiguado difiere del certificado.
- El gate se activa solo con `UNIHOME_ENABLE_COSIGN=true`; si está apagado, el
  despliegue conserva digest, SBOM y Trivy, y el resumen declara que la firma
  **no se acredita**. En el job de deploy no se añadieron permisos: se
  reutiliza `id-token: write`. El workflow nuevo de drift declara sus propios
  permisos de solo lectura + OIDC y se documenta en 2.5.6.
- Viabilidad ACR: ACR Basic respondió al endpoint OCI `/v2/unihome-api/referrers/`
  con 0 manifiestos para `77e6` y `8de775` (consulta de solo lectura), es decir,
  no hay firmas previas. El service principal de CI ya tiene `AcrPush`, que
  cubre empujar la firma/atestación al mismo repositorio; no se requiere RBAC
  nuevo. La firma keyless usa OIDC de GitHub, no una identidad de Azure.
- Bypass residual: un humano con permisos de Container Apps puede desplegar por
  CLI/Portal sin pasar por el gate. La firma no lo impide; el workflow de drift
  lo detecta después. Cerrar esa vía requiere una política de Azure o separación
  de roles, no ejecutada.
- Rollback: si el rollback restaura una imagen histórica no firmada, se declara
  explícitamente; no se simula una firma ni se bloquea la recuperación.
- No se usan claves privadas persistentes ni se modificó RBAC/federación.

### 4.2 Guard de escalado en CD (H1)

El job de deploy registra `minReplicas`/`maxReplicas` antes de actualizar la
imagen y exige que sigan iguales después. Un CD ya no puede restaurar
accidentalmente 1/1; el cambio a 2/2 queda como acto humano del runbook.

### 4.3 Bicep y secretos (G4)

- `main.bicep` ahora declara el secreto real `gemini-api-key` (referenciado por
  `Ai__ApiKey`) y deja de recrear el secreto legado de ACR, que ya no existe en
  el recurso.
- Se agregaron las variables no secretas `Ai__Model` y las cuatro de
  `Verification__AutoDecision__*` observadas en la revisión activa.
- `minReplicas`/`maxReplicas` quedaron en 2 como estado objetivo documentado;
  el recurso desplegado sigue en 1/1 hasta el runbook.
- No se creó Key Vault ni se movieron secretos.

### 4.4 Observabilidad (G4)

`infra/observability.bicep` prepara, sin desplegar:

- Action Group con correo externo (parámetro obligatorio).
- CPU alta (`UsageNanoCores` > 200,000,000 = 80% de 0.25 vCPU).
- Memoria alta (`WorkingSetBytes` > 450,000,000 ≈ 84% de 0.5 GiB).
- Reinicios (`RestartCount` > 0 en 15 min).
- Réplicas por debajo de `expectedReplicas`.
- Eventos `Unhealthy`/`KillingContainer`/`BackOff` en
  `ContainerAppSystemLogs_CL` (requiere validar el nombre de columna del
  workspace antes de desplegar).
- HTTP 5xx (`AppRequests`, > 5 en 5 min).
- Latencia p95 (`AppRequests`, > 2,000 ms).
- Fallos de dependencias (`AppDependencies`, > 5 en 5 min).

`az bicep build` pasa sin errores. No se creó ningún Action Group ni alerta.
La alerta de eventos no saludables es la única que depende del esquema real de
`ContainerAppSystemLogs_CL`; su consulta debe validarse en el workspace antes
del `create`.

### 4.5 ZAP/RESTler (G2)

No se debilitó nada. Se permitió que los jobs manuales se ejecuten también desde
`ci/*`, para poder correrlos sobre el SHA candidato antes del merge. Siguen
exigiendo `workflow_dispatch`, repositorio autorizado, variable explícita y
`run_mongo_only != true`. Se conservan el aislamiento loopback, MongoDB
efímero, SMTP de captura, Cloudinary efímero y ausencia de proveedores reales.
RESTler compila la gramática desde el `/openapi/v1.json` real (normalización
3.1→3.0), no desde una gramática inventada; las operaciones destructivas
(logout y borrado de cuenta) se ejecutan en pasadas separadas.

### 4.6 Data Protection y M16-001 (transferencias de A)

**Bicep:** `infra/main.bicep` declara el secreto
`data-protection-key-encryption-key` con la variable de entorno
`DataProtection__KeyEncryptionKey`. El valor se recibe como
`containerAppSecretValues.dataProtectionKeyEncryptionKey` y **no** tiene valor
por defecto. `main.parameters.example.json` solo contiene un placeholder.

**Generación segura:** `infra/runbooks/generar-data-protection-key.ps1` genera
32 bytes con `RandomNumberGenerator`, valida Base64 y muestra únicamente la
longitud y un fingerprint SHA-256. Con `-CopyToClipboard` copia el valor al
portapapeles de la estación del operador, espera Enter y lo limpia; no imprime
el secreto, no usa argumentos, logs, archivos temporales ni Git. No se ejecutó
para generar secretos productivos.

**Procedimiento de despliegue (humano, no ejecutado):**

1. Generar la clave en una estación controlada con el script anterior.
2. Guardarla en el almacén seguro acordado y crear el secreto de Container App
   `data-protection-key-encryption-key` y la referencia
   `DataProtection__KeyEncryptionKey` desde Azure Portal o un canal que no deje
   el valor en argumentos/logs. No usar `az containerapp secret set` con el
   valor en la línea de comandos.
3. Aplicar `M16-001` con el migrador **antes** de habilitar Swagger o la
   segunda réplica; verificar colección, checksum e idempotencia.
4. Desplegar la imagen certificada por digest; si la clave falta, la API móvil
   arranca y Swagger responde 404, pero no se debe habilitar Swagger ni 2/2.
5. Verificar `/health/live` 200, endpoint móvil público, Swagger autenticado y
   que `data_protection_keys` contiene documentos cifrados.
6. Rollback: conservar el secreto y la colección. No borrar `data_protection_keys`
   ni las claves anteriores; la imagen previa no depende de ellas y la nueva
   puede seguir descifrando el key ring.
7. Rotación: nueva clave en `DataProtection:KeyEncryptionKey`, claves anteriores
   en `DataProtection:PreviousEncryptionKeys` en orden, `CurrentKeyVersion`
   incrementado; no eliminar las anteriores hasta completar la ventana de
   rollback. La rotación no debe destruir claves previas.

**M16-001, comandos propuestos (no ejecutados; nunca contra Atlas desde esta
sesión):**

```powershell
# Solo lectura/verificación con credencial técnica
dotnet run --project tools/UniHome.MongoMigrator -- audit `
  --database unihome_verificacion --migration-credential
dotnet run --project tools/UniHome.MongoMigrator -- plan `
  --database unihome_verificacion --migration-credential --version M16-001
dotnet run --project tools/UniHome.MongoMigrator -- verify `
  --database unihome_verificacion --migration-credential --version M16-001

# Aplicación real: solo por promoción aprobada, con respaldo y referencia
$env:UNIHOME_PROMOTION_AUTHORIZED_DATABASE = 'unihome_verificacion'
dotnet run --project tools/UniHome.MongoMigrator -- promote `
  --database unihome_verificacion `
  --confirm-database unihome_verificacion `
  --approval-ref "<REFERENCIA_DE_APROBACION>" `
  --version M16-001
```

**Permisos mínimos:** el usuario operativo de la API necesita `find`,
`insert`/`update` y lectura de metadatos (`listIndexes`) sobre
`data_protection_keys`; después de M16 no necesita `createCollection`. El
migrador es el único que crea la colección. No se ejecutó contra Atlas.

**CI:** no se usa ninguna clave productiva. Las pruebas de Data Protection usan
claves sintéticas/efímeras y las de arranque sin clave verifican que la API
móvil responde y Swagger se desactiva. No se añadió una clave real a fixtures.

---

## 5. Pruebas ejecutadas

| Prueba | Resultado |
|---|---|
| `python -m unittest discover -s tools/ci -p 'test_*.py'` | **435 pruebas, 0 fallos, 4 omitidas** (2 condicionales M16) |
| `test_production_drift.py` | 16 pruebas: match, tag, drift, evidencia, CLI y workflow |
| Detector con evidencia real `47618312887` vs producción | `DRIFT`, exit 1; `8de775` vs `77e6`; sin cambios |
| `test_m16_migration.py` | 8 pruebas; 2 condicionales al código M16 de A |
| `test_ci_security.py` | 38 pruebas, incluye OCR/Tesseract/Poppler/TRX y separación de deploy |
| `test_mongo_ci_summary.py` | 23 pruebas Mongo reales esperadas en el TRX |
| YAML de los 6 workflows | Parseo correcto |
| `az bicep build infra/main.bicep` | Exit 0 |
| `az bicep build infra/observability.bicep` | Exit 0, sin warnings |
| Parser PowerShell del runbook | `PARSE_OK` |
| `generar-data-protection-key.ps1` sin clipboard | 32 bytes/44 caracteres Base64; solo fingerprint, sin secreto |
| Runbook `-Mode Check` (solo lectura) | 1/1 réplicas, digest `77e6...`, health 200/200, budget leído |
| `git diff --check` | Sin errores |
| `image_signing.py provenance` con el SBOM real del run `47618312887` | Exit 0, SBOM SHA-256 `61029c...` |
| Semgrep 1.188.0 sobre worktree A | 562 archivos, 0 hallazgos, **1 PartialParsing** (`SearchAssistantService.cs:274`) |
| Fixture con inicializador `{ field, new[] { message } }` | 0 PartialParsing |
| GitHub/Azure/ACR | Consultas de solo lectura: run, artefactos, Activity Log, ACR Tasks, manifiestos y config; sin escrituras |

No se ejecutaron suites .NET completas, Docker, WSL, ZAP, RESTler ni Cosign
remoto. No se ejecutó DAST activo ni fuzzing contra producción. La validación
Bicep se hizo con `az bicep build` (Bicep CLI 0.49.2); no se instalaron Docker,
WSL ni escáneres.

### 5.1 Inventario del consumidor móvil (G5, solo lectura)

El consumidor es una app **React Native/Expo** (`mx.unihome.app`), no Kotlin
nativo. Se inspeccionó `unihome-mobile-readonly` en
`007318496b4a5be771b4ec32563ae389a0dc0f99`; no se modificó. La fuente principal
es `src/services/authApi.ts` (2,300+ líneas) y `src/services/sessionStorage.ts`.

**Endpoints directos documentados en `authApi.ts` (71 únicos):**

```text
M01: POST   /api/v1/auth/registro
M01: POST   /api/v1/auth/confirmacion-correo
M01: POST   /api/v1/auth/confirmacion-correo/reenvio
M01: POST   /api/v1/auth/login
M01: POST   /api/v1/auth/logout
M01: POST   /api/v1/auth/refresh
M01: POST   /api/v1/auth/recuperacion/solicitud
M01: POST   /api/v1/auth/recuperacion/confirmacion
M01: DELETE /api/v1/cuentas/mi-cuenta
M02: GET    /api/v1/perfil/mi-perfil
M02: PUT    /api/v1/perfil/mi-universidad
M03: GET    /api/v1/universidades?buscar=...
M03: GET    /api/v1/admin/universidades
M03: POST   /api/v1/admin/universidades
M03: PUT    /api/v1/admin/universidades/{id}
M03: PUT    /api/v1/admin/universidades/{id}/estado
M04: GET    /api/v1/exploracion/mapa
M04: GET    /api/v1/exploracion/lista
M04: POST   /api/v1/exploracion/busqueda-ia
M04: GET    /api/v1/unidades/{unitId}/tarjeta
M04: GET    /api/v1/unidades/{unitId}/ficha
M05: POST   /api/v1/asistente/redaccion-espacio
M05: POST   /api/v1/publicaciones/primera/terminos
M05: POST   /api/v1/propiedades
M05: POST   /api/v1/propiedades/{propertyId}/unidades
M05: POST   /api/v1/unidades/{unitId}/fotos
M05: PUT    /api/v1/unidades/{unitId}/servicios
M05: PUT    /api/v1/unidades/{unitId}/zona-reglas
M05: GET    /api/v1/unidades/{unitId}/vista-previa
M05: POST   /api/v1/publicaciones/primera/enviar
M05: GET    /api/v1/mi-publicacion/estado-mapa
M05: GET    /api/v1/mis-propiedades
M05: GET    /api/v1/unidades/{unitId}/detalle
M05: GET    /api/v1/mi-resumen
M06: GET    /api/v1/expedientes/mi-expediente
M06: POST   /api/v1/expedientes/mi-expediente/ine
M06: POST   /api/v1/expedientes/mi-expediente/comprobante
M06: GET    /api/v1/admin/expedientes
M06: GET    /api/v1/admin/expedientes/{id}
M06: GET    /api/v1/admin/expedientes/{id}/documentos/{tipo}
M06: POST   /api/v1/admin/expedientes/{id}/aprobar
M06: POST   /api/v1/admin/expedientes/{id}/rechazar
M07: GET    /api/v1/favoritos
M07: PUT    /api/v1/favoritos/{unitId}
M07: DELETE /api/v1/favoritos/{unitId}
M08: POST   /api/v1/unidades/{unitId}/conversaciones
M08: GET    /api/v1/conversaciones
M08: GET    /api/v1/conversaciones/{conversationId}/mensajes
M08: POST   /api/v1/conversaciones/{conversationId}/mensajes
M09: GET    /api/v1/unidades/{unitId}/inquilinos
M09: GET    /api/v1/unidades/{unitId}/invitacion
M09: POST   /api/v1/unidades/unirse
M09: PUT    /api/v1/unidades/{unitId}/mantenimiento
M09: DELETE /api/v1/unidades/{unitId}/inquilinos/{tenantAccountId}
M09: DELETE /api/v1/unidades/{unitId}/mi-vinculo
M10: PUT    /api/v1/unidades/{unitId}/renta/{periodo}
M10: PUT    /api/v1/unidades/{unitId}/renta/{periodo}/division
M10: POST   /api/v1/unidades/{unitId}/renta/{periodo}/pagos/{tenantAccountId}
M10: GET    /api/v1/unidades/{unitId}/renta/{periodo}/pagos
M10: GET    /api/v1/unidades/{unitId}/renta/{periodo}/mi-renta
M10: GET    /api/v1/unidades/{unitId}/renta/mis-pagos
M10: GET    /api/v1/mi-resumen-renta/{periodo}
M11: POST   /api/v1/unidades/{unitId}/reparaciones
M11: GET    /api/v1/unidades/{unitId}/reparaciones
M11: PUT    /api/v1/unidades/{unitId}/reparaciones/{reparacionId}/estado
M12: GET    /api/v1/notificaciones
M13: GET    /api/v1/admin/cuentas
M13: PUT    /api/v1/admin/cuentas/{accountId}
M13: PUT    /api/v1/admin/cuentas/{accountId}/estado
M14: POST   /api/v1/dispositivos/push-token
M14: DELETE /api/v1/dispositivos/push-token
```

**Rutas usadas por constructores, no por `authApi`:**

- `GET /api/v1/fotos/{photoRef}`: `buildPhotoUrl()` y `listingsCatalog.ts`.
- `GET /api/v1/expedientes/documentos/{token}`: `normalizeVerificationDocumentPath()`
  y `obtenerUrlDocumentoExpediente()`.

**Comparación contra OpenAPI (80 operaciones):**

- 71 operaciones tienen llamada directa y documentada.
- 2 se consumen por URL (fotos y documento firmado).
- 7 no se usan en mobile: `PATCH /api/v1/perfil/mi-perfil` y las 6 operaciones
  M15 (`GET /visitas`, `GET /mis-horarios-visita`, `PUT /mis-horarios-visita`,
  `GET /unidades/{unitId}/horarios-visita`, `POST /unidades/{unitId}/visitas`,
  `PATCH /visitas/{requestId}/estado`).
- En la comparación estática no se encontró una incompatibilidad de contrato en
  las 73 rutas usadas: los nombres de campos, métodos y códigos observados
  coinciden con las specs. No se ejecutaron las pruebas del repositorio móvil.

**DTOs y campos clave observados:**

- `TokenResponse`: `accessToken`, `refreshToken`, `expiraEn`.
- `LoginRequest`: `correo`, `contrasena`.
- `RegistroRequest`: `nombreCompleto`, `correo`, `fechaNacimiento`, `genero`,
  `contrasena`, `confirmarContrasena`, `aceptoAvisoPrivacidad`,
  `versionAvisoPrivacidad`.
- `MiPerfilResponse`: `nombreCompleto`, `correo`, `fechaNacimiento`, `genero`,
  `universidadActual`, `etiquetaCuenta`, `vinculadoAUnidad`, `puedePublicar`,
  `estadoPrimeraPublicacion`.
- `MiExpedienteResponse`: `id`, `folio`, `estado`,
  `documentosRecibidos{ine,comprobante}`, `revisionAutomaticaCompletada`,
  `decisionPendiente`, `fechaSolicitud`, `avisoAlmacenamiento`, `decision`.
- `ExpedienteDetalleResponse`: incluye `ineUrlMiniatura`,
  `comprobanteUrlMiniatura`, `nombreOcrIne`, `nombreOcrComprobante`,
  `resultadoComparacionNombres`, `indicadorEdicion`, `esSospechoso`,
  `senalesRiesgo`, `revisionAutomaticaCompletada`, `motivoRechazo`.
- `DocumentoUrlResponse`: `url`, `expiraEn`, `tipo`.
- `DocumentoBinarioResponse`: `url`, `contentType`, `blob`.
- `ExpedienteResumenResponse`: `id`, `folio`, `solicitanteNombre`, `fecha`,
  `estado`, `esSospechoso`.

**Manejo de errores:** `ApiClientError` con `status`, `detail`, `traceId`,
`fieldErrors` y `retryAfterSeconds`; mapea 400/401/403/404/409/410/429/5xx.
El 409 de registro se trata como correo ya registrado; el 429 usa
`Retry-After`; el 5xx muestra un mensaje genérico.

**JWT/refresh/logout:** access token solo en memoria; refresh token en
`expo-secure-store` (Android Keystore); refresh single-flight, guarda el nuevo
refresh antes de reintentar; ante 401 renueva una vez y reintenta; logout llama
`POST /auth/logout`, limpia la sesión local incluso si falla la red; el borrado
de cuenta limpia el estado local.

**Expedientes/OCR:** subida `multipart/form-data` con `archivo` y
`nombreArchivoOriginal`; el backend acepta `Archivo` (binding case-insensitive),
JPG/PNG/PDF por firma binaria, 10 MB, y devuelve `MiExpedienteResponse`; la
descarga de documento usa `*/*`, recibe blob y construye URL con token firmado.
El OCR y la decisión automática son del backend; mobile solo consulta estado,
decisión y miniaturas.

**URLs:** producción por defecto
`https://unihome-api.agreeablesky-4cd63e24.eastus.azurecontainerapps.io`; las
URLs HTTP (`10.0.2.2`, `192.168.x.x`) son solo overrides de desarrollo.

**Pact:** no hay dependencia Pact ni pruebas de consumidor en mobile; `pacts/`
solo contiene README. El control sigue **FAIL** y no se generaron contratos
desde el proveedor.

---

## 6. Pruebas pendientes en CI

Estas pruebas **no** se declaran aprobadas:

1. CI completo del SHA que resulte del commit de la sesión B (build, formato,
   unitarias, integración, OpenAPI, Semgrep, Sonar, Trivy, Dockle, smoke).
2. ZAP baseline autenticado sobre el SHA candidato/final (80/80 rutas).
3. RESTler Compile + Test + Fuzz-lean sobre el SHA candidato/final.
4. Firma Cosign keyless y verificación de firma/procedencia/SBOM en `main`.
5. Despliegue de `infra/observability.bicep` y prueba de que las alertas
   disparan (aún no desplegado).
6. Runbook H en modo `Apply` y `Verify` (solo se ejecutó `Check`).
7. Workflow OCR real (`ocr-documental.yml`): **0 ejecuciones registradas**.
   El workflow ya instala y verifica Tesseract/Poppler reales; el nuevo paso
   ejecuta `TimeoutOcrEnUnix_MataElProcesoYNoDejaTemporales` cuando el test
   existe en el SHA y exige TRX con 1 ejecutada/0 omitidas/0 fallidas. Si el
   test no está en el SHA integrado, **falla**; no se considera PASS.
8. Pact real del consumidor: bloqueado por ausencia de contratos.
9. `production-drift.yml`: control manual nuevo; no ejecutado. Requiere un
   `expected_run_id` certificado y aprobación del environment `azure-dev`.
10. Data Protection: secreto productivo y `M16-001` no configurados/aplicados.
11. Semgrep 6/6: A resolvió 5; falta el parche de
    `SearchAssistantService.cs:274` y la ejecución real del candidato.

Active Scan y fuzz integral no se incorporaron al gate en esta sesión: la
configuración vigente es baseline pasivo y fuzz-lean, y no se validó un modo
activo autenticado ni un presupuesto de fuzz integral. Se mantienen como
pendientes para no declarar cobertura integral.

### 6.1 Timeout OCR Linux

La prueba `TimeoutOcrEnUnix_MataElProcesoYNoDejaTemporales` **no está en el SHA
actual**; existe en el worktree de la sesión A
(`tests/UniHome.UnitTests/Infrastructure/OcrSecurityTests.cs:187`) y está marcada
`[UnixOnlyFact]`: en Windows se omite, en Linux debe ejecutarse. No se copió ni
modificó el test.

El workflow `ocr-documental.yml`:

- instala `tesseract-ocr`, `tesseract-ocr-eng`, `tesseract-ocr-spa` y
  `poppler-utils`;
- verifica `command -v tesseract`, `command -v pdftoppm` y
  `tesseract --list-langs | grep -qx 'spa'`;
- si el método existe en el SHA, ejecuta exactamente ese filtro y valida el TRX
  `real-ocr-timeout.trx` con `executed=1`, `notExecuted=0`, `failed=0`;
- si no existe en el SHA integrado, emite `::error::` y falla; no lo omite.

Comando de coordinación (no ejecutado):
```powershell
gh workflow run ocr-documental.yml --repo unihome0412/unihome-backend `
  --ref main -f ref=main
```

Si la prueba falla, se transfiere a la sesión A el TRX, el log del job y la
salida de `tesseract --version`/`pdftoppm -v`; **no se altera la prueba** para
obtener verde.

### 6.2 Evidencia necesaria para cerrar ZAP y RESTler

| Control | Evidencia mínima | Estado |
|---|---|---|
| ZAP | Run `workflow_dispatch` sobre el SHA final; artifact `dast-zap-results`; 80/80 operaciones visitadas; 0 Critical/High; 0 rutas faltantes; target loopback; reportes HTML/JSON/Markdown; `UNIHOME_ENABLE_ZAP=true` | Pendiente |
| RESTler | Run `workflow_dispatch` sobre el SHA final; artifact `restler-fuzzing-results`; Compile/Test/Fuzz-lean exit 0; 80/80 intentadas; 0 HTTP 5xx inesperados; operaciones destructivas aisladas; target loopback | Pendiente |

Si se exige Active Scan o fuzz integral, el estado seguirá `PARTIAL` aunque el
baseline/fuzz-lean pase; no se confundirá con cobertura integral.

### 6.3 Clasificación de las 24 pruebas omitidas

| Grupo | Cantidad | Motivo | Ejecución aislada |
|---|---:|---|---|
| Mongo real (`[MongoIntegrationFact]`) | 23 | Requieren Mongo real; por defecto se omiten | `mongo-db-test` con Mongo 8.0.34 efímero, base `unihome_ci_verificacion`, loopback sin credenciales; ahora exige las 23 en el TRX |
| Cloudinary real (`[CloudinaryIntegrationFact]`) | 1 | Requiere credenciales dedicadas y bandera explícita | Job `cloudinary-integration` con environment protegido y cuenta de pruebas; **nunca** Cloudinary productivo |
| OCR Unix (`[UnixOnlyFact]`) | 1 unitaria | En Windows se omite; debe correr en Linux | `ocr-documental.yml` con Tesseract/Poppler reales; si falta, el job falla |

Las 23 Mongo están cubiertas por el job `mongo-db-test` (filtro y
`EXPECTED_TESTS` actualizados): no se declaran aprobadas hasta que el TRX real
las muestre como `Passed`. La de Cloudinary no se ejecuta sin autorización de
credenciales de prueba; se mantiene PENDIENTE. La unitaria Unix no cuenta como
PASS en Windows y el workflow OCR ya no la omite silenciosamente.

Comandos propuestos (no ejecutados):
```powershell
# Mongo efímero: lo ejecuta el job mongo-db-test del CI; no Atlas.
gh workflow run ci.yml --repo unihome0412/unihome-backend `
  --ref <rama-integrada> -f deploy_to_azure=false -f run_mongo_only=true

# Cloudinary: solo con environment protegido y credenciales dedicadas.
gh variable set UNIHOME_ENABLE_CLOUDINARY_INTEGRATION --body true
gh workflow run ci.yml --repo unihome0412/unihome-backend `
  --ref <rama-integrada> -f deploy_to_azure=false -f run_mongo_only=false
gh variable set UNIHOME_ENABLE_CLOUDINARY_INTEGRATION --body false

# OCR Linux
gh workflow run ocr-documental.yml --repo unihome0412/unihome-backend `
  --ref <rama-integrada> -f ref=<rama-integrada>
```

### 6.4 Semgrep real sobre el candidato integrado

No se ejecutó Semgrep localmente. La allowlist **no se vació**. El orden
correcto es:

```powershell
python -m venv .venv-semgrep
.\.venv-semgrep\Scripts\python -m pip install --disable-pip-version-check semgrep==1.188.0
New-Item -ItemType Directory -Force reports | Out-Null
.\.venv-semgrep\Scripts\semgrep scan `
  --config p/security-audit --config p/csharp --config p/secrets `
  --error --metrics=off --json --output reports/semgrep.json src `
  *> reports/semgrep.log
python tools/ci/semgrep_guard.py
```

Después del scan real, revisar `reports/semgrep.json` y confirmar que los seis
archivos corregidos por A ya no aparecen en `errors` con `PartialParsing`.
Solo entonces retirar sus seis líneas de
`tools/semgrep/partial-parsing-allowlist.txt` y volver a ejecutar el guard. No
se vacía la allowlist completa a ciegas, no se agregan exclusiones y no se usan
`nosemgrep`. Los fixtures inseguro/seguro siguen vigentes.

Criterio de cierre: `semgrep_guard` PASS con allowlist vacía, 0 hallazgos y
confirmación de los seis archivos; mientras no exista esa ejecución,
`SEMGREP_GATE = PENDIENTE_PARCHE_A_Y_CI`.

### Evidencia remota vigente (no nueva)

- Run `47618312887` (`4638379`): 1,483 unitarias PASS; 525 integración PASS,
  24 omitidas, 549 total; OpenAPI 66/66; Stryker 60.67%; SonarCloud Quality Gate
  `OK` con cobertura global 86.8%, cobertura nueva 91.3%, 0 vulnerabilidades
  nuevas, 0 hotspots nuevos; Trivy 0 CRITICAL, 0 HIGH, 108 MEDIUM, 12 LOW;
  SBOM CycloneDX 1.7 con 223 componentes y SHA-256 `61029c...`; Semgrep 543
  C# elegibles, 543 analizados, 6 con parsing parcial.
- CodeQL: 0 alertas abiertas; Dependabot: 0 alertas abiertas (lectura de hoy).
- ZAP/RESTler: última corrida real `47233144396` (`0c3afd9`), no el SHA actual.
- Pact: job `skipped`; `pacts/` solo contiene README.

---

## 7. Evaluación DevSecOps acreditada y proyectada

### 7.1 Matriz de 25 controles (metodología histórica conservada)

PASS = 1, PARTIAL = 0.5, FAIL = 0. Cada control completo = 4 puntos
porcentuales; PARTIAL = 2 puntos.

| # | Control | Estado | Evidencia actual | Limitación |
|---:|---|---|---|---|
| 1 | Especificaciones y revisión de seguridad | PASS | 80 specs; skill de revisión; PRs | Proceso humano |
| 2 | Quality Gates y protección de integración | PASS | PR Quality Gate; `skipped != passed`; environment protegido | Ruleset no legible con el token actual |
| 3 | Compilación y formato | PASS | Run `47618312887`, build/format en success | - |
| 4 | Pruebas unitarias | PASS | 1,483/1,483 | - |
| 5 | Pruebas de integración | PASS | 525 PASS, 24 omitidas, 549 total; Mongo efímero | 24 omitidas no cuentan como PASS |
| 6 | Contratos OpenAPI | PASS | 66/66 | No sustituye Pact |
| 7 | SonarCloud y CodeQL | PASS | Sonar Gate OK; CodeQL 0 alertas abiertas (API) | CodeQL no se releyó el detalle de cada alerta porque no hay abiertas |
| 8 | Semgrep C# | PARTIAL | A: 562 archivos, 0 hallazgos, 1 parcial; base: 543/543, 6 parciales | `SearchAssistantService.cs:274` aún requiere parche de A |
| 9 | Gitleaks | PASS | Historial completo en success | Residuo histórico rotado |
| 10 | SCA | PASS | `dotnet list package --vulnerable` success; Dependabot 0 | No cubre base Ubuntu por sí solo |
| 11 | Trivy | PASS | 0 CRITICAL/HIGH; 108 MEDIUM, 12 LOW visibles | Residuales sin fix |
| 12 | Dockle | PASS | Job success | `--exit-level FATAL` |
| 13 | Container Smoke | PASS | Imagen real + Mongo efímero + stub HTTPS | No es pentest |
| 14 | Stryker.NET | PASS | 60.67% (umbral 60%) | Margen 0.67 |
| 15 | DAST OWASP ZAP | PARTIAL | Baseline pasivo 80/80, 0 Critical/High, 1 Medium aceptado | Última corrida `0c3afd9`; hoy `skipped`; sin Active Scan |
| 16 | Fuzzing RESTler | PARTIAL | Fuzz-lean 80/80, 5,799 solicitudes, 0 5xx inesperados | Última corrida `0c3afd9`; hoy `skipped`; no es fuzz integral |
| 17 | Contratos Pact reales | FAIL | `pacts/` sin contratos; job desactivado | No hay consumidor Pact |
| 18 | SBOM | PASS | CycloneDX 1.7, 223 componentes, SHA-256 `61029c...` | Corresponde a la imagen CI `8de775`, no a la activa `77e6` |
| 19 | Identidad e integridad de artefactos | PASS | `image-identity.json` schema 2: TAR, engine, config/manifest/index | Misma salvedad: artefacto CI, no el activo |
| 20 | Despliegue por digest | **PARTIAL** | El CD despliega `@sha256:8de775...` y verifica health; el PATCH de 07:06 fue atribuido al propietario con MFA | **La revisión activa usa tag `0f141185...`, no digest; sin certificación de pipeline** |
| 21 | OIDC y aprobación humana | PASS | Federación `repo:...:environment:azure-dev`; environment con revisor; roles AcrPush + Container Apps Contributor acotados | Una sola llave lógica |
| 22 | Rollback y health checks | PASS | Rollback automático; revisión anterior `8de775` disponible; `/health/live` y `/health/ready` | No se probó en producción esta sesión |
| 23 | Gestión centralizada y ciclo de vida de secretos | PARTIAL | 16 secretos nativos de Container Apps; Gitleaks; sin secretos en repo | Sin Key Vault/HSM ni rotación automática |
| 24 | Observabilidad y alertas automáticas | PARTIAL | App Insights workspace-based, Log Analytics 30 días, presupuesto $5 con avisos 50/80/100% | Sin metricAlerts/scheduledQueryRules/Action Group de alertas |
| 25 | Firma criptográfica y atestación de imágenes | FAIL | Implementación local + 29 pruebas; aún sin imagen firmada | No se ejecutó Cosign en CI |

**Cálculo acreditado:** `17 PASS + 6 PARTIAL×0.5 + 2 FAIL×0 = 20.0 / 25 = 80%`.
La línea base histórica era 82% (18 PASS, 5 PARTIAL, 2 FAIL). La diferencia de
2 puntos es exclusivamente por el control #20: el artefacto activo fue
reemplazado fuera del CD por un tag no trazable. No se reclasificó ningún otro
control por conveniencia.

### 7.2 Puntuación proyectada

| Condición | Puntos | Proyectado |
|---|---:|---:|
| Base acreditada | 20.0/25 | 80% |
| Reconciliar #20 (revisión activa por digest trazable) | +2 | 82% |
| Cerrar Semgrep (parches de A + run) | +2 | 84% |
| Cerrar ZAP (baseline autenticado en SHA final) | +2 | 86% |
| Cerrar RESTler (fuzz-lean en SHA final, alcance declarado) | +2 | 88% |
| Desplegar y probar observabilidad | +2 | 90% |
| Firmar/verificar imagen en CI | +4 | **94%** |

**94% es condicionado**, no acreditado. Si ZAP exige Active Scan **y** RESTler
exige fuzz integral (ambos siguen PARTIAL), el máximo es **90%** al cerrar
#20, Semgrep, observabilidad y firma. Si solo uno de los dos no cumple, el
máximo es **92%**. Si no se reconcilia #20, el máximo es **92%** incluso
cerrando los cinco huecos restantes. El 94% también supone que la
reconciliación no degrada funcionalidad; un rollback técnico a `8de775` con
pérdida de features mantiene el riesgo de producto alto aunque suba el score.

### 7.3 Controles pendientes y condiciones para 90/94

- **90% mínimo:** reconciliar #20 + firma + dos de {Semgrep, ZAP, RESTler,
  observabilidad}.
- **94%:** reconciliar #20 + Semgrep + ZAP + RESTler + observabilidad + firma.
  Semgrep incluye el parche adicional de `SearchAssistantService.cs:274` y el
  scan real con allowlist vacía.
- **No se declara 94%** hasta que existan runs/artefactos de esas seis
  condiciones.

---

## 8. Inventario Azure (solo lectura)

Suscripción activa: `Azure subscription 1` (`6d553636-...`), Resource Group
`rg-unihome-dev`, región East US.

| Recurso | Estado |
|---|---|
| Container Apps Environment | `cae-unihome-dev`; workload profile `Consumption`; `zoneRedundant=false`; sin VNet |
| Container App | `unihome-api`; `Succeeded`; `activeRevisionsMode=Single`; revisión `verif-pub-20261206`; 1 réplica `Running`/`Healthy`; 100% tráfico |
| CPU/RAM | `0.25` vCPU / `0.5Gi` por réplica |
| Escalado | `minReplicas=1`, `maxReplicas=1`, sin reglas |
| Ingress | externo, HTTPS, target port `8080`, `allowInsecure=false`, FQDN `unihome-api.agreeablesky-4cd63e24.eastus.azurecontainerapps.io` |
| Probes | Liveness `/health/live` y Readiness `/health/ready`, puerto 8080 |
| Identidad | SystemAssigned (`ed105e32-...`); pull ACR por identidad, sin usuario admin |
| Imagen activa | tag `0f141185...`, digest `sha256:77e6a2...`, media type schema 2 |
| Origen imagen | ACR Tasks QuickRun `ca5` (contexto local `az acr build`), no GitHub Actions |
| ACR | `acrunihomedev`, Basic, `adminUserEnabled=false`, `anonymousPull=false`, red pública habilitada, sin retención/soft delete/zone redundancy |
| Secretos | 16 nombres actuales; objetivo 17 con Data Protection; no se imprimieron valores; no hay Key Vault |
| App Insights | `appi-unihome-dev`, workspace-based, retención 90 días |
| Log Analytics | `log-unihome-dev`, PerGB2018, retención 30 días, sin daily cap |
| Diagnostic settings | No configurados a nivel de Container App |
| Alertas | 0 metricAlerts, 0 scheduledQueryRules; solo Action Group de Smart Detection |
| Presupuesto | `unihome-dev-budget`, $5 USD/mes, avisos al 50/80/100% por correo |
| RBAC OIDC | Federación limitada a `environment:azure-dev`; roles AcrPush y Container Apps Contributor acotados a ACR/App |
| Rollback | Revisiones e imágenes históricas preservadas; `8de775`, `5fcdc8`, `db87fb`, `60fa9e` recuperables en ACR |

### 8.1 Quotas

No se pudo verificar una cuota numérica de Container Apps con las herramientas
de solo lectura disponibles. El entorno es Consumption, sin workload profile
dedicado. No se afirma que haya cuota gratuita ni que la segunda réplica sea
gratuita.

### 8.2 Divergencia Bicep ↔ recursos

Corregida localmente en `infra/main.bicep`:

- Se declara `gemini-api-key` (real) en lugar del secreto legado de ACR.
- Se agregan `Ai__Model` y las variables de auto-decisión.
- `minReplicas`/`maxReplicas` quedan en 2 como objetivo; el recurso real sigue
  en 1/1 hasta el runbook. Es una divergencia intencional y documentada.

Key Vault se evaluó y **no se impuso**: migrar los 16 secretos exigiría RBAC,
cambios de configuración, ventanas de rotación y costo, con riesgo para JWT,
claves de documentos y disponibilidad. No se creó ningún Key Vault ni se movió
ningún secreto. Queda como iniciativa separada, no como parte de este cierre.

---

## 9. Viabilidad y costo estimado de la segunda réplica

### 9.1 Configuración efectiva

- 2 réplicas de la misma revisión y el mismo digest.
- 0.25 vCPU y 0.5 GiB por réplica, sin cambiar CPU/RAM.
- `minReplicas=2`, `maxReplicas=2`; sin autoescalado a más de 2.
- Ingress, URL, dominio, secretos, base y caché sin cambios.
- Plan Consumption (no Dedicated).

### 9.2 Tarifas oficiales consultadas (Azure Retail Prices API, East US)

| Medidor | Precio |
|---|---:|
| vCPU activo | $0.000024 / segundo |
| Memoria activa | $0.000003 / GiB-segundo |
| vCPU idle | $0.000003 / segundo |
| Memoria idle | $0.000003 / GiB-segundo |
| Requests | $0.40 / millón (primeros 2 millones gratis) |
| Log Analytics ingestion | $2.30 / GiB (sujeto a free tier) |

Crédito mensual: 180,000 vCPU-s, 360,000 GiB-s y 2 millones de requests por
suscripción.

### 9.3 Cálculo (30 días, 24×7)

| Concepto | 1 réplica | 2 réplicas |
|---|---:|---:|
| vCPU-s | 648,000 | 1,296,000 |
| GiB-s | 1,296,000 | 2,592,000 |
| vCPU facturable tras crédito | 468,000 | 1,116,000 |
| Memoria facturable tras crédito | 936,000 | 2,232,000 |
| Costo activo | $14.04 | $33.48 |
| Costo idle | $4.21 | $10.04 |
| Incremento activo | - | **+$19.44/mes** |
| Incremento idle | - | **+$5.83/mes** |

Rango estimado para 2 réplicas: **$10.04 a $33.48/mes**, más logs, egreso y
requests por encima del free tier. El presupuesto actual de **$5/mes** es
insuficiente incluso para el escenario activo de una réplica; debe revisarse
antes de `Apply`. No se afirma que sea gratuito. `PRESUPUESTO = ESTIMADO`
(tarifas oficiales; consumo real no verificado).

### 9.4 Impacto adicional

- Conexiones MongoDB: el pool por defecto es 100 por réplica; 2 réplicas pueden
  llegar a ~200 conexiones. Verificar el límite del clúster Atlas antes de
  aplicar.
- Redis: Upstash REST; el número de comandos se duplica con el tráfico, no por
  réplica en reposo.
- Logs: aumentan aproximadamente con el número de réplicas y requests; el
  workspace no tiene daily cap.
- ACR: sin cambio de SKU; las firmas/atestaciones añaden artefactos OCI
  pequeños.

---

## 10. Riesgos de ejecución distribuida

| Área | Evaluación | Estado |
|---|---|---|
| JWT | Misma `Jwt__SigningKey` en la revisión; ambos validan igual | Compatible |
| Refresh/sesiones | MongoDB compartido; refresh con rotación y CAS | Compatible |
| Revocación | Redis compartido obligatorio en Production + MongoDB autoritativo | Compatible |
| Data Protection | Key ring Mongo cifrado con AES-256-GCM; app name `UniHome` | **PREPARADO (A)**; falta secreto y M16 en el entorno |
| Swagger/antiforgery | Antiforgery generado en una instancia y validado en otra | **PREPARADO (A)**; probado en código, no desplegado |
| Rate limiting | Upstash Redis con Lua atómico; fallo de Redis es fail-closed | **COMPATIBLE (A)** |
| Output cache | Redis compartido | Compatible |
| Push | `PushNotificationQueue` es en memoria por réplica; no hay duplicados entre réplicas, pero un reinicio puede perder avisos encolados | **PARCIAL**: A acepta best-effort como riesgo residual |
| Auto-decisión | Worker en cada réplica; `DecideExpedienteService` aplica CAS por `UpdatedAt`; solo una réplica gana | Compatible; falta prueba de carga con 2 réplicas |
| OCR | Tesseract y PDF rasterizan a directorios temporales únicos por GUID | Compatible |
| Migraciones | Migrador separado; no se ejecutan al arrancar la API | Compatible |
| MongoDB | Pool 100 por réplica; 2 réplicas ≈ 200 conexiones | Verificar Atlas |
| Readiness/liveness | Probes por réplica; Container Apps no envía tráfico a no-ready | Compatible |
| Notificaciones | Persistencia en Mongo; el push es best-effort | Riesgo de pérdida, no de duplicado |
| Zona/región | `zoneRedundant=false`; 2 réplicas no acreditan HA zonal ni regional | Limitación explícita |
| `publish-acr.yml` | Publica un commit histórico fijo sin firma; no es el CD actual | No usar para imágenes nuevas; retirar o firmar en una iniciativa aparte |

**Evidencia de A recibida (local, no desplegada):** Data Protection con key
ring Mongo cifrado, antiforgery cruzado, rate limiting Redis, CAS de
auto-decisión y 2072 pruebas .NET aprobadas. La cola Push sigue siendo
best-effort aceptada como riesgo residual. Aún se requiere el secreto de Data
Protection, aplicar M16 y desplegar 2 réplicas para acreditar el
comportamiento distribuido en Azure; no se declara disponibilidad productiva.

El riesgo principal sigue siendo operativo: artefacto activo no trazable,
presupuesto insuficiente y evidencia de 2 réplicas aún no desplegada. La cola de
push en memoria no es un bloqueo de arranque, pero sí un riesgo de pérdida de
avisos.

---

## 11. Runbook PowerShell

Archivo: `infra/runbooks/habilitar-dos-replicas.ps1`.
Consultas: `infra/runbooks/dos-replicas.kql`.

### 11.0 Orden definitivo de promoción

| # | Paso | Ejecuta | Condición |
|---:|---|---|---|
| 1 | Integrar ramas localmente | Humano | A y B revisadas/commit locales |
| 2 | Ejecutar CI sobre el candidato | CI | Sin despliegue |
| 3 | Recuperar o reconciliar procedencia de la imagen activa | Humano | Escenario A/B aprobado |
| 4 | Verificar compatibilidad funcional y de esquema | Humano | Contratos, M16, Mongo |
| 5 | Obtener aprobación humana | Responsables | Presupuesto, producto, seguridad |
| 6 | Configurar Data Protection | Humano | Clave 32B y secreto estable |
| 7 | Aplicar M16-001 con el migrador | Humano | Respaldo, `promote` aprobado |
| 8 | Promover imagen certificada por digest, 1 réplica | Humano/CD | CI y firma aprobados |
| 9 | Verificar funcionamiento | Humano | Health, Swagger, móvil |
| 10 | Obtener aprobación de escalado | Responsables | 1 réplica estable |
| 11 | Habilitar dos réplicas | Humano | Runbook `Apply` |
| 12 | Verificar 2/2, tráfico y sesiones | Humano | KQL + pruebas |
| 13 | Validaciones finales | Humano/CI | Drift, observabilidad, rollback |

**La integración y el CI pueden avanzar mientras se investiga la procedencia
funcional.** No se despliega hasta resolver el bloqueo de procedencia. No se
restaura automáticamente la imagen certificada anterior.

La habilitación de dos réplicas queda condicionada a **siete** requisitos:

1. Procedencia productiva reconciliada (escenario A o B aprobado).
2. Imagen candidata certificada por digest, con SBOM/Trivy/firma.
3. Compatibilidad distribuida acreditada (incluye Data Protection compartido,
   sesiones Swagger, cola Push y rate limiting de la sesión A).
4. Presupuesto autorizado y ampliado si aplica.
5. CI completo aprobado sobre el SHA candidato.
6. Runbook y rollback revisados por una persona.
7. Gate humano explícito; `-Mode Apply` solo después de 1–6.

### 11.1 Comprobación inicial (solo lectura)

```powershell
pwsh ./infra/runbooks/habilitar-dos-replicas.ps1 -Mode Check
```

Registra en `artifacts/h-two-replicas/pre-change-state.json`:
suscripción, Resource Group, App, región, estado, revisión, imagen, digest,
CPU/RAM, min/max, réplicas, ingress, FQDN, identidad, probes y `Redis__Enabled`.
No imprime secretos. Falla si el digest no es el esperado, si la app no está
`Healthy`, si el ingress cambió o si Redis no está habilitado.

### 11.2 Autorización y cambio

```powershell
pwsh ./infra/runbooks/habilitar-dos-replicas.ps1 -Mode Apply `
  -ExecuteChange `
  -BudgetApproved `
  -CompatibilityApproved `
  -AuthorizedBy "nombre-del-responsable" `
  -ExpectedDigest "sha256:77e6a2f744e3ee87c0869b61d778a5197010a61c8a73034f0317939ea8069cf4"
```

Si la reconciliación aprueba otro digest, actualizar `-ExpectedDigest` y volver a
ejecutar `-Mode Check` antes de `Apply`.

Pasos que ejecuta:

1. Verifica suscripción, estado, digest, revisión, ingress y health.
2. Guarda el estado inicial.
3. Exige presupuesto y compatibilidad aprobados.
4. Ejecuta `az containerapp update --min-replicas 2 --max-replicas 2` con un
   `revision-suffix` nuevo.
5. Espera con timeout (15 min por defecto) a que existan **2 réplicas Running**
   y **todas ready**.
6. Exige `/health/live` y `/health/ready` en 200.
7. Exige que el digest y el ingress no hayan cambiado.
8. Exige 100% de tráfico a la revisión más reciente.
9. Guarda `post-change-state.json`.

### 11.3 Verificación posterior a otro CD

```powershell
pwsh ./infra/runbooks/habilitar-dos-replicas.ps1 -Mode Verify
```

Falla si el escalado no está en 2/2, si no hay 2 réplicas saludables o si el
digest/ingress cambiaron. No modifica Azure.

### 11.4 Rollback de escalado

```powershell
pwsh ./infra/runbooks/habilitar-dos-replicas.ps1 -Mode Rollback -ExecuteChange
```

Restaura `minReplicas`/`maxReplicas` desde `pre-change-state.json`, espera las
réplicas anteriores, valida health y confirma que el digest y el ingress no
cambiaron. No restaura ni modifica datos. No elimina revisiones ni imágenes.

### 11.5 Diferencia entre configuración y realidad

El runbook no considera éxito solo por `minReplicas=2`: exige **2 réplicas
reales, Running, ready y con health 200**. Un estado `2/2` con una réplica no
lista se reporta como fallo.

### 11.6 Comprobaciones humanas después de `Apply`

- Iniciar sesión con cuenta sintética y refrescar dos veces.
- Hacer logout y confirmar que el access token revocado deja de servir en otra
  réplica.
- Ejecutar `infra/runbooks/dos-replicas.kql`:
  - `AppRequests` por `AppRoleInstance` (deben aparecer 2 instancias).
  - 5xx por réplica, p95, fallos de dependencias y errores de refresh/logout.
- Revisar 5xx, latencia, CPU/memoria y reinicios durante 15 minutos.
- Ejecutar `-Mode Verify` después del siguiente CD.

### 11.7 Estrategia de pruebas H6 (no ejecutadas)

| Prueba | Cómo se haría | Estado |
|---|---|---|
| Solicitudes atendidas por ambas réplicas | KQL `AppRequests` por `AppRoleInstance` | Pendiente |
| Continuidad de sesión/refresh | cuenta sintética, refresh dos veces, verificar 200 | Pendiente |
| Revocación distribuida | logout y reutilizar access token en otra réplica | Pendiente |
| Trabajos duplicados | CAS de auto-decisión + KQL de decisiones/notificaciones | Parcial: CAS probado en unitarias |
| Consistencia de consultas | lecturas de Mongo primario y comparación de respuestas | Pendiente |
| OCR concurrente | 2 cargas simultáneas, verificar resultados y temporales | Pendiente |
| Fallo de una réplica | **solo en entorno aislado**, matar una réplica y medir continuidad | No ejecutado; no se hará en producción sin autorización |
| Recuperación de capacidad | Container Apps repone réplica con `min=2` | Pendiente |
| Ausencia de errores atribuibles | 5xx, latencia, dependencias y reinicios durante 15 min | Pendiente |

No se detuvieron instancias productivas ni se forzaron fallos. Dos réplicas
tampoco acreditan tolerancia a caída de zona o región.

---

## 12. Rollback

### 12.1 Escalado

`-Mode Rollback -ExecuteChange` restaura el `min/max` registrado. No toca la
imagen ni los datos.

### 12.2 Imagen

La revisión anterior `unihome-api--sha-47618312887-1` y su digest
`sha256:8de775...` siguen en ACR. **No se propone restaurarla a ciegas:** la
imagen activa difiere en 3 capas y no se compararon contratos, migraciones ni
funcionalidad; el escenario B exige staging y aceptación humana. La referencia
es la última certificada, no una garantía de compatibilidad.

Solo como escenario B, después de ese análisis:

```powershell
az containerapp update `
  --name unihome-api `
  --resource-group rg-unihome-dev `
  --image "acrunihomedev.azurecr.io/unihome-api@sha256:8de77574875a354b46510b1c98950af6f6f42a97f5369eb884e351a3de5fa8f1" `
  --revision-suffix "rb-manual-YYYYMMDDHHMMSS"
```

No ejecutado. No se eliminan imágenes ni revisiones. Las imágenes históricas
`f3940d7` (`5fcdc8...`), `0c3afd9` (`db87fb...`) y `23a88d` (`60fa9e...`)
también están recuperables.

### 12.3 Firma

Si `UNIHOME_ENABLE_COSIGN=true` y la firma falla, el job se detiene **antes** de
`az containerapp update`; la revisión anterior permanece. Si la firma pasa pero
el update falla, el rollback existente restaura la imagen anterior (aunque sea
histórica y no firmada); la disponibilidad tiene prioridad sobre la firma en el
rollback. Esto está documentado y no se simula una firma.

---

## 13. Solicitudes de transferencia a la sesión A

### 13.1 Semgrep: seis archivos con parsing parcial

Semgrep 1.188.0 es la última versión en PyPI; no hay actualización que elimine
la limitación. Los parches son de `src/` y debe aplicarlos la sesión A:

| Archivo | Línea:col | Cambio sugerido |
|---|---|---|
| `src/UniHome.Api/Program.cs` | 1110:1 | `public partial class Program;` → `public partial class Program { }` |
| `src/UniHome.Application/Ai/SearchAssistantService.cs` | 272:86 → 274:14 | `[field] = [message]` → `new[] { message }`; A lo aplicó, pero **queda** el inicializador de índice `[field]`; usar `{ field, new[] { message } }` |
| `src/UniHome.Infrastructure/Email/PasswordResetEmailTemplate.cs` | 50:16 | reemplazar `$$"""` por plantilla verbatim `@$"..."` (comillas dobles escapadas) o recurso embebido |
| `src/UniHome.Infrastructure/Email/VerificationEmailTemplate.cs` | 48:16 | idem |
| `src/UniHome.Infrastructure/Persistence/Mongo/AdminAudit/MongoAdminAuditMigration.cs` | 31:28 | construir el JSON con `JsonSerializer`/`BsonDocument` o verbatim escapado, sin `$$"""` |
| `src/UniHome.Infrastructure/Persistence/Mongo/Properties/MongoPropertyRepository.cs` | 169:36 | `[lon, lat]` → `new[] { lon, lat }` |

**Verificación real post-parches de A (2026-12-06):** se instaló Semgrep
1.188.0 en un venv temporal y se escaneó el worktree de A: 562 archivos, 0
hallazgos y **1 `PartialParsing` restante** en
`SearchAssistantService.cs:274:14`. Los otros cinco archivos ya no aparecen.
A sustituyó `[message]` por `new[] { message }`, pero dejó el inicializador de
índice `[field] = ...`; el parser tampoco lo reconoce. La corrección adicional
mínima es:

```csharp
ValidationFailed(new Dictionary<string, string[]>(StringComparer.Ordinal)
{
    { field, new[] { message } }
});
```

Esa forma se probó en un fixture local y en una copia temporal del archivo real
con Semgrep 1.188.0: **0 `PartialParsing`**. La allowlist no se vació; debe
vaciarse solo cuando el candidato integrado confirme 0 errores en los seis
archivos.

**Causa raíz común:** el parser C# de Semgrep 1.188.0 no reconoce declaraciones
de tipo con punto y coma (`class Program;`), collection expressions de C# 12
(`[...]`) ni raw string literals interpoladas (`$$"""`). El escaneo no se
excluye: Semgrep recorre y reporta esos archivos, pero emite `PartialParsing`.

**Impacto semántico esperado:** los cambios propuestos son equivalentes:
`class Program { }` no cambia el tipo; `new[] { ... }` produce el mismo array;
las plantillas verbatim/recurso embebido producen el mismo HTML/texto; el JSON
del validador se construye con la misma estructura. No se cambia lógica de
negocio, contratos ni datos.

**Evidencia de que no se oculta código:** los seis archivos siguen en el alcance
`src`; no se añaden exclusiones ni `.semgrepignore`; la allowlist se mantiene
exacta y el gate falla si aparece un archivo nuevo o si la lista queda obsoleta.
Roslyn/`-warnaserror`, CodeQL y SonarCloud siguen analizando los mismos archivos
mientras Semgrep está parcial.

**Pruebas necesarias por parche:** volver a ejecutar Semgrep sobre `src` y
confirmar que el reporte ya no emite `PartialParsing` para el archivo; vaciar la
entrada correspondiente de la allowlist; ejecutar
`PasswordResetEmailTemplateTests`, `VerificationEmailTemplateTests`,
`MongoMigrationRegistryTests`, las pruebas de integración de propiedades/
exploración y las de `WebApplicationFactory`/Program. El gate debe quedar verde
con allowlist vacía.

Al aplicarlos, el gate fallará por allowlist obsoleta hasta vaciar
`tools/semgrep/partial-parsing-allowlist.txt`; ese fallo es la señal correcta
de cobertura completa. No se debe vaciar antes de que el reporte deje de emitir
`PartialParsing`. El job conserva los fixtures `BinaryFormatter` inseguro y
`JsonSerializer` seguro, y sigue exigiendo que el primero se detecte y el
segundo no.

### 13.2 Artefacto productivo no trazable

Solicitar a A/humano confirmar el origen del tag `0f141185...` y del digest
`77e6...`. Si corresponde a trabajo de A, debe commitearse y reconstruirse por
el pipeline para tener SBOM/Trivy/firma. Si no, la revisión activa debe
reconciliarse a un digest CI trazable antes de habilitar 2 réplicas.

### 13.3 Pruebas distribuidas

A entregó evidencia local de Data Protection compartido, antiforgery cruzado,
rate limiting Redis, CAS de auto-decisión y 2072 pruebas .NET. No se solicita
rehacer ese trabajo. Para acreditar el comportamiento **en Azure** todavía se
requiere:

- configurar el secreto de Data Protection y aplicar M16;
- desplegar la imagen certificada y ejecutar 2 réplicas;
- probar sesión/refresh/logout y antiforgery entre réplicas reales;
- verificar que el push best-effort no duplica y documentar la pérdida aceptada;
- prueba de carga/concurrencia de 2 réplicas si el evaluador la exige (no se
  ejecutó en producción).

### 13.4 Timeout OCR

`TimeoutOcrEnUnix_MataElProcesoYNoDejaTemporales` existe en el worktree de A
(`OcrSecurityTests.cs:187`) pero no en el SHA actual. El workflow OCR lo
ejecutará automáticamente cuando se integre; si falla, se transfiere a A el TRX,
el log y las versiones de Tesseract/Poppler. No se modifica la prueba.

### 13.5 Pact del consumidor

No es posible incorporar contratos reales sin modificar el repositorio móvil:
`package.json` no tiene Pact, no hay pruebas de consumidor ni artefactos
`pacts/` (solo README). Generar contratos desde OpenAPI y presentarlos como del
consumidor sería ficticio. El control permanece **FAIL** y la evidencia faltante
es: pruebas Pact en mobile, contratos JSON reales del cliente y, si aplica,
estados de proveedor.

---

## 14. Comandos propuestos (no ejecutados)

### 14.0 Orden exacto de integración (local, no ejecutado)

1. La sesión A/humano revisa y **commitea** su rama
   `security/final-api-ocr-hardening` (A ya está `READY_PARA_COMMIT`). No se
   commitea desde esta sesión.
2. La sesión B/humano revisa y **commitea** `ci/final-devsecops-hardening`.
3. En el worktree B se integra A con un merge local `--no-ff`; no se toca el
   worktree de A.
4. Se resuelven conflictos solo en archivos revisados; no se acepta ningún
   cambio de `src/`/`tests/` de A dentro de B por edición manual.
5. Se ejecuta build y pruebas focalizadas del candidato; después el CI completo
   sobre la rama integrada.
6. Solo tras CI y revisión humana se hace push/PR; el merge a `main` y el
   despliegue son actos humanos posteriores.

Comandos propuestos:

```powershell
# 1) En el worktree de A, ejecutado por A/humano (no por B):
git -C C:\Users\Admin\Proyectos\UniHome\unihome-backend-seguridad-final status --short
git -C C:\Users\Admin\Proyectos\UniHome\unihome-backend-seguridad-final add src tests docs/cierre-final-sesion-a.md
git -C C:\Users\Admin\Proyectos\UniHome\unihome-backend-seguridad-final commit -m "security(api-ocr): compartir Data Protection y cerrar hardening E/F"

# 2) En el worktree B, tras revisar el diff:
git status --short --branch
git add .github/workflows/ci.yml .github/workflows/ocr-documental.yml `
  .github/workflows/production-drift.yml `
  infra/main.bicep infra/main.parameters.example.json `
  infra/observability.bicep infra/observability.parameters.example.json `
  infra/runbooks tools/ci/image_signing.py tools/ci/test_image_signing.py `
  tools/ci/production_drift.py tools/ci/test_production_drift.py `
  tools/ci/test_m16_migration.py tools/ci/mongo_ci_summary.py `
  tools/ci/test_mongo_ci_summary.py tools/ci/test_ci_security.py `
  tools/ci/test_azure_cd_workflow.py tools/ci/test_hardening.py `
  tools/ci/test_replica_observability.py tools/ci/hardening.py `
  tools/UniHome.MongoMigrator/README.md tools/semgrep/README.md `
  docs/cierre-final-sesion-b.md
git commit -m "ci(devsecops): reconciliar procedencia, firma, alertas y dos réplicas"

# 3) Integración local de A en B (sin tocar el worktree de A):
git merge --no-ff security/final-api-ocr-hardening `
  -m "merge: integrar sesión A en cierre DevSecOps"
git diff --check
dotnet build UniHome.Backend.slnx -c Release --nologo
# Pruebas focalizadas del candidato (no repetir la suite completa local si CI la cubre):
dotnet test tests/UniHome.UnitTests/UniHome.UnitTests.csproj -c Release --no-build `
  --filter "FullyQualifiedName~DataProtection|FullyQualifiedName~OcrSecurity|FullyQualifiedName~MongoMigrationRegistry"
dotnet test tests/UniHome.IntegrationTests/UniHome.IntegrationTests.csproj -c Release --no-build `
  --filter "FullyQualifiedName~DataProtectionStartup|FullyQualifiedName~SecurityEndpointMatrix|FullyQualifiedName~Swagger"

# 4) Push/PR solo con aprobación humana:
git push -u origin ci/final-devsecops-hardening
gh pr create --repo unihome0412/unihome-backend `
  --base main --head ci/final-devsecops-hardening `
  --title "ci(devsecops): cierre sesión B - reconciliación, firma y dos réplicas" `
  --body "Ver docs/cierre-final-sesion-b.md"
```

No se ejecutó ninguno de estos comandos. El merge y el PR deben revisarse antes
de tocar `main`.

**Corrección adicional obligatoria antes del commit de A:** reemplazar en
`SearchAssistantService.cs:274` el inicializador de índice por
`{ field, new[] { message } }`. Sin ese parche, el candidato integrado seguirá
con 1 `PartialParsing` y `SEMGREP_GATE` no puede cerrar.

### 14.1 Revisión y commit local

```powershell
git status --short
git diff --check
git diff --stat
git add .github/workflows/ci.yml .github/workflows/ocr-documental.yml `
  .github/workflows/production-drift.yml `
  infra/main.bicep infra/main.parameters.example.json `
  infra/observability.bicep infra/observability.parameters.example.json `
  infra/runbooks tools/ci/image_signing.py tools/ci/test_image_signing.py `
  tools/ci/production_drift.py tools/ci/test_production_drift.py `
  tools/ci/test_m16_migration.py tools/ci/mongo_ci_summary.py `
  tools/ci/test_mongo_ci_summary.py tools/ci/test_ci_security.py `
  tools/ci/test_azure_cd_workflow.py tools/ci/test_hardening.py `
  tools/ci/test_replica_observability.py tools/ci/hardening.py `
  tools/UniHome.MongoMigrator/README.md tools/semgrep/README.md `
  docs/cierre-final-sesion-b.md
git commit -m "ci(devsecops): reconciliar procedencia, firma, alertas y dos réplicas"
git push -u origin ci/final-devsecops-hardening
```

No ejecutar el commit ni el push hasta la revisión humana.

### 14.2 Pull request

```powershell
gh pr create --repo unihome0412/unihome-backend `
  --base main --head ci/final-devsecops-hardening `
  --title "ci(devsecops): cierre sesión B - reconciliación, firma y dos réplicas" `
  --body "Ver docs/cierre-final-sesion-b.md"
```

### 14.3 CI manual sin desplegar

```powershell
gh workflow run ci.yml --repo unihome0412/unihome-backend `
  --ref ci/final-devsecops-hardening `
  -f deploy_to_azure=false -f run_mongo_only=false
```

### 14.4 ZAP y RESTler aislados

```powershell
gh variable set UNIHOME_ENABLE_ZAP --repo unihome0412/unihome-backend --body true
gh variable set UNIHOME_ENABLE_RESTLER --repo unihome0412/unihome-backend --body true
gh workflow run ci.yml --repo unihome0412/unihome-backend `
  --ref ci/final-devsecops-hardening `
  -f deploy_to_azure=false -f run_mongo_only=false
# Al terminar, si no se desea mantenerlos en cada run:
gh variable set UNIHOME_ENABLE_ZAP --repo unihome0412/unihome-backend --body false
gh variable set UNIHOME_ENABLE_RESTLER --repo unihome0412/unihome-backend --body false
```

Esto es un cambio remoto de variables; requiere autorización humana. No se
ejecutó. Después del merge, usar `--ref main` en el `gh workflow run`.

### 14.5 Firma OCI

Después de merge y revisión:

```powershell
gh variable set UNIHOME_ENABLE_COSIGN --repo unihome0412/unihome-backend --body true
gh workflow run ci.yml --repo unihome0412/unihome-backend `
  --ref main -f deploy_to_azure=true -f run_mongo_only=false
```

El environment `azure-dev` exige aprobación. Solo con ese run se podrá declarar
`FIRMA_OCI = PASS`. Si el run falla por Cosign, volver a poner
`UNIHOME_ENABLE_COSIGN=false` antes de reintentar: el gate no debe quedar
bloqueando la última imagen estable.

### 14.6 Observabilidad

```powershell
az deployment group what-if `
  --resource-group rg-unihome-dev `
  --template-file infra/observability.bicep `
  --parameters @infra/observability.parameters.example.json
# Tras revisar el what-if y sustituir el correo placeholder:
az deployment group create `
  --resource-group rg-unihome-dev `
  --template-file infra/observability.bicep `
  --parameters alertEmail="<correo-responsable>" expectedReplicas=2
```

No se creó nada. El what-if es de solo lectura; el `create` requiere aprobación
humana.

### 14.7 OCR real

```powershell
gh workflow run ocr-documental.yml --repo unihome0412/unihome-backend `
  --ref main -f ref=main
```

No hay ejecuciones previas; no se declara PASS.

### 14.8 Segunda réplica

```powershell
pwsh ./infra/runbooks/habilitar-dos-replicas.ps1 -Mode Check
pwsh ./infra/runbooks/habilitar-dos-replicas.ps1 -Mode Apply `
  -ExecuteChange -BudgetApproved -CompatibilityApproved `
  -AuthorizedBy "nombre-del-responsable"
pwsh ./infra/runbooks/habilitar-dos-replicas.ps1 -Mode Verify
```

No ejecutar `Apply` hasta reconciliar el artefacto activo y aprobar el
presupuesto.

### 14.9 Detección de drift productivo

```powershell
gh workflow run production-drift.yml --repo unihome0412/unihome-backend `
  --ref main -f expected_run_id=47618312887
```

El run debe **fallar** hoy con `DRIFT` (activo `77e6...` vs certificado
`8de775...`); si el tag apuntara al digest certificado, sería
`UNCERTIFIED_TAG`. Es exactamente la discrepancia a revisar. El artifact
`production-drift-evidence` conserva estado y reporte. No restaura nada.

---

## 15. Matriz de aceptación

| Condición | Estado |
|---|---|
| Gates existentes conservados | Sí |
| Cambios de CI/seguridad con pruebas | Sí, 435 pruebas locales (4 omitidas) |
| Escáneres/thresholds no debilitados | Sí; se añadió firma; no se bajó nada |
| Workflows con ejecución aislada de DAST/fuzzing | Sí; loopback, Mongo efímero, SMTP de captura, Cloudinary efímero |
| Cadena de suministro con verificación por digest | Sí en el mecanismo; **no en la revisión activa** (deriva) |
| Procedencia productiva reconciliada | **No**: clasificada como `CAMBIO_AUTORIZADO_SIN_CERTIFICACION`; escenarios listos, ninguno ejecutado |
| Detección de drift productivo | Preparada (`production-drift.yml` + `production_drift.py`); no ejecutada |
| Data Protection en Bicep/runbook | Preparado; secreto productivo no configurado |
| M16 en CI y migrador | Preparado; pendiente de integrar el código de A y ejecutar CI |
| Semgrep 6/6 sin PartialParsing | **5/6**; falta el parche de índice en `SearchAssistantService.cs:274` |
| Firma implementada y probada o bloqueo documentado | Implementada y probada localmente; ejecución remota pendiente |
| Propuesta reproducible de dos réplicas | Sí: Bicep 2/2 + runbook + guard de CD |
| Impacto económico identificado | Sí, estimado con tarifas oficiales; presupuesto actual insuficiente |
| Runbook de habilitación y rollback | Sí |
| Sin cambios remotos | Sí |
| Sin modificaciones fuera de alcance | Sí |
| Ejecuciones pendientes diferenciadas | Sí |

---

## 16. Estado final solicitado

```text
SESION_B = READY_PARA_COMMIT
PAQUETE_G = PARTIAL
PAQUETE_H = READY_PARA_GATE_HUMANO
PROCEDENCIA_IMAGEN_ACTIVA = CAMBIO_AUTORIZADO_SIN_CERTIFICACION
SHA_PRODUCTIVO = NV
ULTIMO_SHA_CERTIFICADO = 4638379692c9dae86c0563bb56ac6016533045ac
DIGEST_PRODUCTIVO = sha256:77e6a2f744e3ee87c0869b61d778a5197010a61c8a73034f0317939ea8069cf4
ULTIMO_DIGEST_CERTIFICADO = sha256:8de77574875a354b46510b1c98950af6f6f42a97f5369eb884e351a3de5fa8f1
CAMBIO_AZURE_0706_UTC = ACR QuickRun ca5 07:04:03-07:05:59 UTC (tag 0f141185 -> digest 77e6) + Container Apps PATCH 07:06:35 UTC correlation 1c25239e-65ae-4827-9f5b-ebff7507e05c
IDENTIDAD_RESPONSABLE = verificada (cuenta humana propietaria, correo redactado, MFA; aprobación formal NV)
RECONCILIACION = READY_PARA_GATE_HUMANO
RIESGO_DE_REGRESION = ALTO
DATA_PROTECTION_CONFIG = BICEP_PREPARADO_NO_CONFIGURADO
M16_CI = PREPARADO_PENDIENTE_INTEGRACION_Y_CI
M16_DESPLIEGUE = PREPARADO_NO_EJECUTADO
SEMGREP = PARTIAL
SEMGREP_GATE = PENDIENTE_PARCHE_A_Y_CI
SEMGREP_TRANSFERENCIA_A = 5/6 verificados; 1 corrección adicional en SearchAssistantService.cs:274 (inicializador de índice)
OCR_LINUX_GATE = FAIL_CLOSED_PENDIENTE_INTEGRACION
FIRMA_OCI = IMPLEMENTADA_LOCAL_PENDIENTE_CI
DRIFT_GATE = PREPARADO_NO_EJECUTADO
CI_SIN_DESPLIEGUE = PASS
INTEGRACION = READY
ZAP = PARTIAL
RESTLER = PARTIAL
OBSERVABILIDAD = BICEP_PREPARADO_NO_DESPLEGADO
SEGUNDA_REPLICA = PREPARADA_NO_HABILITADA
REPLICAS_ACTUALES = 1
REPLICAS_OBJETIVO = 2
PRESUPUESTO = ESTIMADO
DEVSECOPS_ACREDITADO = 80%
DEVSECOPS_PROYECTADO = 94%
PRUEBAS_NUEVAS = 435 Python OK (4 omitidas: 2 M16 condicionales + 2 preexistentes); 16 de drift; 2 checks estáticos de OCR/Tesseract
PRUEBAS_ACUMULADAS = A: 2072 .NET aprobadas, 25 omitidas, 0 fallos; B: 435 Python aprobadas, 4 omitidas, 0 fallos; total local 2507 aprobadas; CI integrado pendiente
ARCHIVOS_MODIFICADOS = 12 modificados + 13 nuevos; inventario en §3
COMANDOS_COMMIT = ver §14.0/§14.1 (staging selectivo y commit propuesto; no ejecutado)
BLOQUEOS = 1) procedencia productiva no certificada (SHA NV, tag 0f141185, sin SBOM/Trivy/firma); 2) autorización formal del cambio 07:06 no documentada; 3) compatibilidad funcional de 8de775 no verificada y rollback de riesgo alto; 4) Semgrep: 5/6 resueltos; queda 1 PartialParsing en SearchAssistantService.cs:274 y requiere el parche adicional de A; 5) ZAP/RESTler no ejecutados sobre el SHA final; 6) Pact sin contratos reales; 7) firma Cosign no ejecutada; 8) observabilidad no desplegada; 9) presupuesto $5/mes insuficiente para 2 réplicas; 10) límite de conexiones Atlas no verificado; 11) cola push en memoria; 12) sin redundancia zonal; 13) timeout OCR depende del SHA integrado; 14) evidencia de 2 réplicas reales en Azure pendiente (A entregó código/pruebas locales)
CAMBIOS_REMOTOS = NINGUNO
```

### Lectura corta

- **Procedencia:** atribuida a la cuenta humana propietaria, con MFA y patrón
  previo; **no** hay indicios de intrusión observados. Pero el contenido no está
  certificado: la imagen se construyó en ACR QuickRun desde contexto local, usó
  tag mutable y no tiene SBOM/Trivy/firma. `SHA_PRODUCTIVO = NV`.
- **Reconciliación:** hay tres escenarios y comandos listos; no se ejecutó
  ninguno. Rollback a `8de775` tiene riesgo alto sin comparar contratos,
  migraciones y funcionalidad.
- **Acreditado hoy:** 80% (17 PASS, 6 PARTIAL, 2 FAIL). **Proyectado:** 94% si se
  reconcilia #20 y se cierran Semgrep, ZAP, RESTler, observabilidad y firma;
  sin reconciliar #20, máximo 92%.
- **Semgrep real:** A resolvió 5 de 6; queda `SearchAssistantService.cs:274` por
  el inicializador de índice. No se vació la allowlist.
- **Segunda réplica:** preparada (Bicep 2/2, runbook, guard de CD), **no
  habilitada**; faltan las siete condiciones de la sección 11.
- **No se declara** firma, ZAP, RESTler, Pact ni observabilidad como PASS.
