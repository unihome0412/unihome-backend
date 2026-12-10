# Auditoría de evaluación v2 — Sección Backend

**Fecha de esta auditoría:** 2026-12-04 (actualización v1.12; la primera
versión es del 2026-12-01, evaluación de la materia: 2026-12-02; la v1.11 es
del 2026-12-03).
**Commit auditado:** `main`@`f3940d7d0ea8fe5370e1089ef205df3f8037c25f`
(v1.11.0 + PR #95 "Semgrep con reglas C# y Trivy" + PR #99 "Paquete B:
hardening de autorización, archivos y cadena de suministro"). Es el commit
que corre en producción.
**Método de la v1.12:** la auditoría se hizo **desde el repositorio**, no a
partir de la versión anterior de este documento: lectura del código
(`src/`), de `infra/main.bicep`, del `Dockerfile` y de los workflows;
conteos con `grep` sobre los controladores, `specs/` y `tests/`; `dotnet
test` y `pytest tools/ci` en local sobre `f3940d7`; resultados de CI con `gh
run view`; y lectura de producción solo con `GET` (`curl` a `/health/live`).
**Runs de CI citados:**
- **`47404272389`** (`workflow_dispatch` sobre `f3940d7`, 2026-12-04T19:03Z
  UTC): build+pruebas, Mongo efímero, mutación, Semgrep, SonarCloud,
  Gitleaks, dependencias, Docker, Dockle, **Trivy + SBOM**, Container Smoke,
  contrato OpenAPI, PR Quality Gate, Hardening Report y **`deploy-azure`**,
  todos en `success`. En este run **ZAP y RESTler quedaron `skipped`**
  (`UNIHOME_ENABLE_ZAP`/`UNIHOME_ENABLE_RESTLER` en `false`), igual que Pact y
  Cloudinary.
- **`47233144396`** (`0c3afd9`, 2026-12-04T00:04Z UTC): **última corrida de
  ZAP y RESTler**. Sus cifras de DAST/fuzzing se conservan abajo y
  corresponden a ese commit, no a `f3940d7`.
- `47303943180` (`c6382ff`, PR #95): primer despliegue de la imagen con
  `aspnet:10.0.15` + `apt-get upgrade`.
**Alcance:** solo backend (`unihome-backend`). No se escribió nada en Azure
ni en MongoDB Atlas al redactar este documento; no se hizo merge ni push a
`main`; no se muestra ningún secreto.
**Fuente de las preguntas:** sección "1. Backend" de `Auditoría de evaluación
v2.pdf` (versión 2, 18/noviembre/2026), entregado por la responsable del
proyecto. El PDF no se copió al repositorio ni se subió a git — solo se citan
aquí sus preguntas, en el mismo orden del documento original.

Cada respuesta incluye: respuesta breve, evidencia concreta (archivo:línea,
prueba, job de CI, comando, o PR) y un estado:
**Cumple** · **Cumple con justificación** · **Pendiente**.

---

## Resumen de las 34 preguntas

| # | Pregunta (resumen) | Respuesta breve | Estado | Evidencia principal |
|---:|---|---|---|---|
| 1 | Nube usada | Microsoft Azure, `rg-unihome-dev` (East US) | Cumple | `infra/main.bicep`; `docs/azure-infraestructura.md` |
| 2 | ¿Se despliega en la nube? | Sí, Azure Container Apps + ACR | Cumple | Run `47404272389`; revisión `unihome-api--sha-47404272389-1` |
| 3 | Servicios externos | MongoDB Atlas, Upstash, Cloudinary, Brevo, Gemini, Expo y GitHub Pages | Cumple con justificación | `docs/azure-infraestructura.md`; código de integraciones |
| 4 | % de seguridad DevSecOps | 82 % (matriz de 25 controles); ASVS 81.82 % separado | Cumple con justificación | `docs/ci-cd-devsecops.md`; `docs/auditoria-owasp.md` |
| 5 | Controles y faltantes OWASP | SAST, DAST, SCA, secretos, validación; faltan MFA, Key Vault, firma, DAST activo | Cumple con justificación | Pregunta 5; `docs/auditoria-owasp.md` |
| 6 | ¿Nivel bancario/fintech? | No | Pendiente | Pregunta 6 |
| 7 | Vulnerabilidades críticas | 0 Critical/High vigentes; 5 High históricas corregidas | Cumple con justificación | Run `47404272389`; §"Evidencias de producción" |
| 8 | Herramientas CI | CodeQL, Semgrep, Sonar, Gitleaks, SCA, Docker, Dockle, Trivy, Smoke, OpenAPI, ZAP, RESTler, Stryker | Cumple | `.github/workflows/ci.yml`; run `47404272389` |
| 9 | Herramientas CD | OIDC, aprobación humana, digest, rollback, health checks | Cumple | Run `47404272389`; `infra/main.bicep` |
| 10 | Endpoints y specs | 86 acciones = 80 de negocio + 6 Swagger; 80 specs | Cumple con justificación | Pregunta 10; `specs/`; `OpenApiTests` |
| 11 | Agentes de IA | 2 agentes (Claude Code, OpenCode) + 1 herramienta (Chrome); Gemini es del producto | Cumple con justificación | Pregunta 11; `docs/ia-desarrollo.md` |
| 12 | Skills | 4: `nuevo-endpoint`, `promocion-migracion`, `despliegue-azure`, `revision-seguridad` | Cumple | `.claude/skills/` |
| 13 | Memoria.md | Sí, 11 incidentes con causa y aprendizaje | Cumple | `Memoria.md` |
| 14 | Pruebas unitarias | 1474/1474 PASS | Cumple | Run `47404272389`; `unit.trx` |
| 15 | Pruebas de seguridad | 251 métodos con patrón amplio; 132 con patrón estricto; no es categoría formal | Cumple con justificación | Pregunta 15; suites dedicadas |
| 16 | Pruebas de integración | 522/546 PASS, 24 skipped opt-in; 22/22 Mongo | Cumple | Run `47404272389`; `integration.trx` |
| 17 | Endpoints sin pruebas | 64/80 con seguridad dedicada; 16 sin negativa 401/403/429 (7 públicas, 9 autenticadas) | Cumple con justificación | Pregunta 17; `docs/matriz-pruebas-endpoints.md` |
| 18 | Otras pruebas | Mutación 60.34 %, Mongo 22/22, ZAP/RESTler, aceptación, arquitectura, OpenAPI, smoke, 346 Python | Cumple | Pregunta 18; runs citados |
| 19 | Instancias | 1 (`min=1`, `max=1`); no cumple "al menos 2" | Pendiente | `infra/main.bicep`; pregunta 19 |
| 20 | Caché | Output cache Redis, denylist, rate limit; sin caché intermedia de Mongo | Cumple con justificación | Pregunta 20 |
| 21 | Redis | Upstash Redis | Cumple | `infra/main.bicep`; `Redis/*` |
| 22 | Logout | Sí, revoca refresh y deniega access token | Cumple | `LogoutService`; `LogoutEndpointTests` |
| 23 | MCP | NV: sin evidencia versionada ni uso efectivo verificado | NV | Pregunta 23; `docs/ia-desarrollo.md` |
| 24 | Bases de datos | MongoDB Atlas y Redis, ambas NoSQL | Cumple | Pregunta 24 |
| 25 | Optimización de BD | Índices, TTL, `$jsonSchema`, pooling, paginación por cursor | Cumple | Pregunta 25; migraciones |
| 26 | Load balancer | Ingress L7 de Container Apps; con 1 réplica no reparte carga | Cumple con justificación | Pregunta 26; `infra/main.bicep` |
| 27 | Terraform/IaC | Bicep; Terraform no implementado; hay drift documentado | Cumple con justificación | Pregunta 27; `infra/main.bicep` |
| 28 | SSL/TLS | Sí, TLS forzado y HSTS | Cumple | Pregunta 28; `curl` producción |
| 29 | Monolito o microservicios | Monolito modular con Clean Architecture | Cumple | Pregunta 29; `ArchitectureTests` |
| 30 | CDN de imágenes | Cloudinary con proxy autenticado | Cumple | Pregunta 30; `docs/dec-04-cloudinary.md` |
| 31 | Observabilidad | Application Insights + OpenTelemetry + Log Analytics; sin alertas | Cumple con justificación | Pregunta 31; `infra/main.bicep` |
| 32 | JWT con Redis | JWT stateless; denylist de revocación en Redis con respaldo Mongo | Cumple | Pregunta 32; `RedisSessionDenylist` |
| 33 | 7 elementos | Caching, rate limiting, middleware, pagination, indexing, JSON, compresión: los 7 | Cumple | Pregunta 33 |
| 34 | Versionamiento | SemVer 1.11.0 + `/api/v1` + `X-UniHome-Version` | Cumple | Pregunta 34; `Directory.Build.props` |

---

## 1. ¿Cuál es el nombre de la nube que se usa en el proyecto?

**Respuesta:** Microsoft Azure, grupo de recursos `rg-unihome-dev` (East US).

**Evidencia:** `infra/main.bicep:24` (`param location string = 'eastus'`) y
sus recursos `Microsoft.OperationalInsights/workspaces`,
`Microsoft.ContainerRegistry/registries`, `Microsoft.Insights/components`,
`Microsoft.App/managedEnvironments` y `Microsoft.App/containerApps`;
certificado TLS de la URL pública emitido por *Microsoft TLS G2 RSA CA OCSP
02* (`curl -v`, 2026-12-04); `docs/azure-infraestructura.md` §"Inventario
real".

**Estado:** Cumple.

## 2. ¿Se despliega el proyecto en la nube?

**Respuesta:** Sí. Azure Container Apps (`unihome-api`, entorno
`cae-unihome-dev`), imagen en Azure Container Registry (`acrunihomedev`),
identidad administrada para el *pull* del ACR. El último despliegue lo hizo
el propio pipeline de CD (job `deploy-azure`, run `47404272389`, commit
`f3940d7`): revisión nueva `unihome-api--sha-47404272389-1`,
`result=success`, reemplazando a `unihome-api--sha-47303943180-1` (la del PR
#95). Verificado el 2026-12-04 con `curl` contra la URL pública:
`/health/live` → `200`, `X-UniHome-Version: 1.11.0`.

**Nota:** producción ya incluye el Paquete B (PR #99), pero sigue
reportando `1.11.0` porque `Directory.Build.props` no se subió de versión;
la cabecera no permite distinguir `0c3afd9`, `c6382ff` y `f3940d7`.

**Evidencia:** log del job `Deploy Azure Container Apps` del run
`47404272389`; `infra/main.bicep` (`Microsoft.App/containerApps`,
`identity: 'system'` para el registro); `docs/azure-infraestructura.md`;
`Memoria.md` incidente 8.

**Estado:** Cumple.

## 3. ¿Existen servicios externos que procesan o almacenan información del proyecto fuera de la nube principal? ¿Cuáles son?

**Respuesta:** Sí, seis (más una página estática):

| Servicio | Qué guarda/procesa | Evidencia |
|---|---|---|
| MongoDB Atlas | Base de datos principal (todas las colecciones operativas) | `docs/azure-infraestructura.md` (Atlas no está en `rg-unihome-dev`, es SaaS externo); `MongoDb__ConnectionString` |
| Upstash Redis | Denylist de sesión, rate limiting distribuido, output cache público | `src/UniHome.Infrastructure/Redis/*`; `Redis__RestUrl`/`Redis__RestToken` |
| Cloudinary (plan Free) | Binario de fotos de unidades/reparaciones, con proxy autenticado propio (nunca se entrega su URL al cliente) | `docs/azure-infraestructura.md` §"CDN de imágenes"; `docs/dec-04-cloudinary.md` |
| Brevo (SMTP) | Envío de correos de confirmación de cuenta y recuperación de contraseña (destinatario, nombre, código/enlace) | `infra/main.bicep` (`Smtp__Host = smtp-relay.brevo.com`, puerto 587 con STARTTLS) |
| Google Gemini (Generative Language API) | Texto libre que el usuario envía a `POST /exploracion/busqueda-ia` y `POST /asistente/redaccion-espacio` | `src/UniHome.Infrastructure/Ai/GeminiGenerativeAiClient.cs` (`generativelanguage.googleapis.com/v1beta`) |
| Expo Push Service | Tokens de dispositivo y contenido de notificaciones push | `src/UniHome.Infrastructure/Push/ExpoPushNotificationSender.cs` (`exp.host/--/api/v2/push/send`) |
| GitHub Pages (página estática) | Solo aloja la pantalla de restablecer contraseña a la que apunta el enlace del correo; no recibe datos del backend | `infra/main.bicep` (`PasswordRecovery__ResetLinkBaseUrl`) |

**Hallazgo v1.12 (drift de IaC):** el código lee las secciones de
configuración `Ai` (clave de Gemini, enviada como `x-goog-api-key` en
`GeminiGenerativeAiClient.cs:172`) y `Push` (`ExpoAccessToken`,
`appsettings.json:12`), pero `infra/main.bicep` no declara ningún secreto ni
variable `Ai__*` ni `Push__*` (0 coincidencias). Si esas claves existen en la
Container App, se configuraron fuera del Bicep; si no existen, los endpoints
de IA responden `503` por diseño. No se consultó Azure para confirmarlo.

**Estado:** Cumple con justificación (la versión anterior de este documento
listaba solo 4 servicios y no identificaba el proveedor SMTP; Gemini y Expo
se agregaron con M04/M05 (IA) y M14 (dispositivos)).

## 4. ¿Qué porcentaje de seguridad tiene el proyecto de acuerdo con las mejores prácticas de DevSecOps?

**Respuesta:** **82 %** como indicador principal de DevSecOps, calculado con
la matriz propia de **25 controles** acordada con el evaluador (18 PASS, 5
PARTIAL y 2 FAIL):

`(18×1 + 5×0.5 + 2×0) / 25 × 100 = 20.5 / 25 = 82 %`.

La matriz completa, con evidencia y limitación por control, está en
`docs/ci-cd-devsecops.md` §"Matriz DevSecOps de 25 controles (2026-12-04)".
No es una certificación oficial ni una métrica de una herramienta: es un
índice interno de cobertura del pipeline y la operación.

**ASVS es un resultado separado.** La matriz histórica de 56 requisitos
ASVS 4.0.3 tenía identificadores y descripciones cruzados (2.1.7, 12.2.1,
12.4.2, 14.2.1, 14.2.5, 14.3.3, 14.4.1, 14.4.4, 14.5.3, entre otros). Se
corrigió contra el texto oficial del tag `v4.0.3` y el resultado recalculado
es **81.82 %** (41 PASS, 8 PARTIAL, 6 FAIL, 1 N/A: 14.5.3 CORS; 45.0/55
aplicables). El
**85.71 %** histórico queda como antecedente documental, no como resultado
acreditado. El detalle, la trazabilidad de las 56 filas y la explicación de
por qué ASVS no otorga un porcentaje oficial están en
[`docs/auditoria-owasp.md`](auditoria-owasp.md).

**Estado:** Cumple con justificación. El 82 % no es 100 %: los controles
PARTIAL/FAIL y sus brechas están en la matriz; el 81.82 % de ASVS no es
certificación L2 y no se presenta como tal.

## 5. Controles de seguridad implementados (SAST, DAST, gestión de secretos, validación de entradas) y cuáles faltan según OWASP

**Implementados:**

| Categoría | Herramienta | Evidencia |
|---|---|---|
| SAST | CodeQL (workflow propio `.github/workflows/codeql.yml` + GitHub Advanced Security *Default setup*, "CodeQL ×2") | `gh api repos/unihome0412/unihome-backend/code-scanning/alerts?state=open` → `0` (2026-12-03); corrigidas 2 *high-severity* en commit `396f352` |
| SAST | Semgrep (`p/security-audit` + `p/csharp` + `p/secrets`, sin filtro de severidad: cualquier hallazgo falla) | Antes: `Targets scanned: 0` (run `47233144396`). Run `47404272389` (`f3940d7`): **"Ran 66 rules on 550 files: 0 findings"** y `semgrep_guard`: **538 C# elegibles, 538 analizados, 6 con parsing parcial justificado**; alcance explícito `src` (tests y tools no se despliegan). El gate `tools/ci/semgrep_guard.py` compara elegibles contra analizados, exige reglas C# en el log y falla con errores operativos. 6 archivos se analizan de forma parcial por limitaciones del parser C# (cadenas `$"""`, collection expressions de C# 12, `partial class Program`); están en una allowlist exacta con medida compensatoria (Roslyn/CodeQL/Sonar) y el gate falla si aparece uno nuevo. El job ejecuta un fixture inseguro de `BinaryFormatter` y uno seguro, y exige que `p/csharp` detecte el primero (1 hallazgo bloqueante esperado) y no marque el segundo (0); verificado en el run `47404272389` |
| SAST + calidad | SonarCloud (.NET + Python) | Run `47404272389` (`f3940d7`): job `SonarCloud SAST (.NET)` en **`success`**. Historial del PR #95 — run `47289974738` sobre `a377046`: **Quality Gate `ERROR`** solo por `new_security_rating=3` (umbral 1), con tres vulnerabilidades `pythonsecurity:S8707` (Path Traversal) en `tools/ci/semgrep_guard.py` líneas 85, 243 y 244. `S6506` ya no aparece. `new_coverage=97.8 %`, `new_duplicated_lines_density=0 %`, `new_reliability_rating=1`, `new_maintainability_rating=1`, `new_security_hotspots_reviewed=100 %`, `ignoredConditions=false`. Corrección local: se eliminaron `--report`, `--log`, `--partial-allowlist` y `--repo-root`; la raíz se deriva del script y las rutas fijas se confinan con resolución canónica y `relative_to`; pruebas negativas de traversal, UNC, unidades Windows, symlinks y esquema. La corrección quedó validada en los runs posteriores del PR y en `main`. La revisión histórica `f3c9435` estaba en `OK` (cobertura 90.4 %, 20 `new_violations` de estilo/falso positivo, ver riesgos) |
| Gestión de secretos | Gitleaks (historial completo, 8.30.1 fijado por checksum) | Job `Gitleaks - historial completo`, run `47404272389`: `success`; `.gitleaks.toml`/`.gitleaksignore` con *allowlist* acotado por regla+patrón+ruta (`Memoria.md` incidentes 4 y 5) |
| Gestión de secretos | User Secrets / variables de entorno de Container Apps, nunca en el repo | `Memoria.md` incidente 5 (única vez que falló: credencial en `scratch/`, rotada y `scratch/` en `.gitignore` desde entonces) |
| Dependencias vulnerables (SCA) | `dotnet list package --vulnerable --include-transitive` (bloquea High/Critical) | Job `Dependencias vulnerables (dotnet list package)`, run `47404272389`: `success` (sin High/Critical directas o transitivas; `ci.yml:264`) |
| Contenedor | Dockle (lint de imagen) + Container Smoke | Jobs `Docker Container Lint (Dockle)` y `Container Smoke (imagen real, Linux)`, run `47404272389`: `success` |
| Contenedor (CVE) | Trivy 0.77.0 (binario fijado por SHA-256), job `container-scan`: falla con CRITICAL/HIGH que tengan corrección disponible (`--ignore-unfixed`); reporte completo de todas las severidades como artefacto | Run `47404272389` (`f3940d7`, imagen desplegada): **`success`, 0 CRITICAL/HIGH con corrección** (`Dockerfile:16` `aspnet:10.0.15`, `Dockerfile:26` `apt-get upgrade`). Historial: la imagen de `0c3afd9` (`aspnet:10.0.14`) tenía **5 HIGH con corrección** — CVE-2026-114146, CVE-2026-114147 y CVE-2026-114149 en `Microsoft.AspNetCore.App.Runtime` 10.0.14 (corregidas en 10.0.15) y CVE-2026-109518 en `apt`/`libapt-pkg6.0t64` 2.8.3 (corregida en 2.8.4ubuntu0.1). Con `aspnet:10.0.15`, `sdk:10.0.404` y `apt-get upgrade`: **0 CRITICAL, 0 HIGH**; el artefacto `trivy.json` del run `47404272389` confirma 84 MEDIUM y 12 LOW, todas sin corrección publicada en esa base |
| Cadena de suministro | SBOM CycloneDX con el mismo Trivy fijado, sobre el mismo tar escaneado; `tools/ci/supply_chain.py` registra la identidad del artefacto (SHA-256 del tar, engine ID, config/manifest/index digest) y la promoción a ACR se hace por digest | `ci.yml:1065-1084` ("Generar SBOM CycloneDX de la imagen real"); run `47404272389`: "Identidad, escaneo y SBOM anotados; checksum generado". **Sin firma ni atestación cosign** (0 coincidencias de `cosign` en `.github/workflows/`) |
| Dependencias (GitHub) | Dependabot alerts + dependency graph + PR de versión (`.github/dependabot.yml`) | Lectura 2026-12-03: `GET /dependabot/alerts` responde `200` con 0 alertas (en la revisión v1.11 respondía `403 Dependabot alerts are disabled`), y `GET /dependency-graph/sbom` devuelve 29 paquetes (NuGet + GitHub Actions). La configuración de *security updates* no se pudo leer: la cuenta usada no es admin del repositorio |
| DAST | OWASP ZAP baseline pasivo | Job `dast-zap`, run `47233144396` (`0c3afd9`): WARN, 80/80 operaciones visitadas, ver sección dedicada abajo. **No corrió sobre `f3940d7`** (`skipped` en `47404272389`, `UNIHOME_ENABLE_ZAP=false`) |
| Fuzzing de API | RESTler | Job `restler-fuzzing`, run `47233144396` (`0c3afd9`): WARN, 80/80 intentadas, ver sección dedicada abajo. **No corrió sobre `f3940d7`** (`skipped` en `47404272389`) |
| Mutación | Stryker.NET | Job `Mutation Test (Stryker.NET, manual)`, run `47404272389`: **60.34 %** (umbral mínimo 60 %, margen de 0.34 puntos; antes 60.09 %) |
| Validación de entradas | DTOs `record` explícitos (nunca *bind* directo a entidad de dominio), validación en `Application`/`Domain`; desde el Paquete B, `ImageContentInspector` rechaza JPEG/PNG truncados (exige marcador de fin `FFD9`/`IEND`) y `VerificationDocumentValidator` endurece la validación de documentos | Convención de todo el proyecto, `.claude/skills/revision-seguridad/SKILL.md` Paso 2.3; `src/UniHome.Application/Common/ImageContentInspector.cs`; `ImageContentInspectorTests`, `UnitPhotoValidatorTests`, `VerificationDocumentValidatorTests` |
| Cabeceras de seguridad | HSTS, CSP, `X-Content-Type-Options`, `X-Frame-Options`, `Referrer-Policy`, `Permissions-Policy` | `src/UniHome.Api/Program.cs:916-930`; confirmado en producción con `curl` (2026-12-04: `strict-transport-security: max-age=31536000; includeSubDomains`, CSP `default-src 'none'`) |
| Cifrado y firma | AES-256-GCM para documentos de verificación; URLs de documento firmadas con HMAC; códigos de verificación protegidos con HMAC | `AesGcmDocumentCipher.cs`, `HmacDocumentUrlSigner.cs`, `HmacVerificationCodeProtector.cs` |
| Rate limiting | Distribuido por Redis, 8 políticas del middleware (`Login`, `Refresh`, `ConfirmEmail`, `Resend`, `PasswordResetRequest`, `PasswordResetConfirm`, `DocumentUpload`, `Register`) más límites por servicio con `IDistributedRateLimiter` en el asistente de IA (`SearchAssistantService`, `ListingDraftAssistantService`), chat (`SendMessageService`), registro de token push (`RegisterPushTokenService`) y solicitudes de visita (`RequestVisitService`) | `src/UniHome.Api/Program.cs:531-720` (8 `AddPolicy` de rate limit, 10 usos de `[EnableRateLimiting]`) |

**Faltantes según OWASP (honesto, sin inventar que se resolvieron):**

- **OWASP ASVS V2.1.1** (contraseña mínima de 12 caracteres): el proyecto
  exige 8 (`RegisterAccountService.cs:13`, `MinPasswordLength = 8`).
- **OWASP ASVS V4.3.1** (segundo factor o paso adicional en interfaces
  administrativas): no hay MFA; `/admin/*` solo depende de la allowlist
  `Admin__AccountIds`.
- **OWASP ASVS V12.4.2** (análisis antimalware de archivos subidos): las
  fotos/documentos se validan por tipo real, integridad
  (`ImageContentInspector`, Paquete B) y tamaño, pero sin *sandboxing* ni
  antivirus (0 coincidencias de `antivirus`/`clamav`/`malware` en `src/`).
  La validación de tipo por contenido es **12.2.1** y sí se cumple; no
  confundir ambas.
- **OWASP API Top 10 2023 — API3 (propiedades del objeto), API6 (flujos de
  negocio sensibles) y API9 (inventario)** tienen revisión documental en
  `docs/auditoria-owasp.md`, pero no una checklist operación por operación
  dentro de `.claude/skills/revision-seguridad/SKILL.md`. **Corrección de la
  clasificación heredada:** en 2023 API6 ya no es asignación masiva; ese
  riesgo pertenece a **API3**. API6 es acceso no restringido a flujos de
  negocio sensibles (registro, publicación, visitas, chat, pagos) y se
  evalúa como PARTIAL por falta de cuotas de negocio/detección de
  automatización.
- **DAST activo (Active Scan) y pruebas de penetración manuales:** el ZAP de
  CI solo corre en modo *baseline pasivo* (`dast-zap` lo declara
  explícitamente: "no se ejecuta Active Scan ni Full Scan"); no hay un
  pentest externo ni un *bug bounty*.
- **Key Vault / HSM para secretos:** los 16 secretos viven como secretos
  nativos de Container Apps, no en Azure Key Vault (`infra/main.bicep`,
  `secretDefinitions`; `docs/sprint-01-hardening-cierre-20261129.md` §2,
  fila "Secretos").
- **Cadena de suministro del contenedor (OWASP SCVS / Top 10 CI/CD):** el
  Paquete B agrega SBOM CycloneDX generado con el mismo Trivy fijado y el
  mismo tar escaneado, identidad SHA-256/engine ID/config digest del artefacto y promoción por
  digest, validados en el run `47404272389`. Sigue faltando firma/atestación
  (cosign/SLSA) y el SBOM no se adjunta al manifiesto OCI en ACR.

**Estado:** Cumple con justificación.

## 6. ¿La seguridad del proyecto está al nivel de aplicaciones bancarias o fintech?

**Respuesta:** No. Honestamente, no — y no se afirma lo contrario en ningún
documento del proyecto. Diferencias concretas frente a un estándar
fintech/bancario real (PCI-DSS, ASVS Nivel 3, o equivalente):

- Sin MFA en ninguna cuenta, incluida la administrativa.
- Contraseña mínima de 8 caracteres (ASVS L2 pide 12; una fintech normalmente
  excede eso).
- Secretos en Container Apps, no en un Key Vault/HSM con rotación
  automática y auditoría de acceso.
- Dos réplicas en producción desde el 2026-12-08 (`minReplicas=2`,
  `maxReplicas=2`), pero sin autoescalado ni zona redundante
  (`zoneRedundant: false`).
- Sin pentest externo recurrente, sin *bug bounty*, sin certificación
  (PCI-DSS, SOC2, ISO 27001).
- Sin alertas/`action groups` configurados en Azure Monitor
  (`docs/sprint-01-hardening-cierre-20261129.md` §2).
- DAST solo pasivo, nunca activo, en CI.
- Hay SBOM CycloneDX de la imagen (run `47404272389`), pero no firma ni
  atestación de la imagen de contenedor.

Lo que sí está al nivel esperado de un backend serio (no fintech, pero
cuidado): Clean Architecture con capas verificadas por prueba, fail-closed
en guards de esquema e identidad, hashing PBKDF2 de contraseñas, tokens
opacos con hash SHA-256, revocación de sesión real, cifrado AES-256-GCM de
documentos de verificación, CI con SAST/DAST/SCA/Gitleaks/mutación en cada
PR sensible, y una bitácora de auditoría administrativa (M13-001).

**Estado:** Pendiente (gap real y reconocido, no se corrige en este bloque).

## 7. ¿Existen vulnerabilidades críticas en la aplicación según las mejores prácticas de DevSecOps? ¿Cuáles son?

**Respuesta:** **No hay ninguna Critical ni High abierta** en el commit
desplegado (`f3940d7`). El antecedente histórico de la v1.11 fue de **5
hallazgos HIGH y 4 CVE únicas**: CVE-2026-114146, CVE-2026-114147 y
CVE-2026-114149 en el runtime ASP.NET Core 10.0.14 (tres hallazgos), más
CVE-2026-109518 en `apt` y `libapt-pkg6.0t64` (el mismo CVE en dos paquetes,
dos hallazgos). Esa imagen ya no está en producción: el `Dockerfile` usa
`aspnet:10.0.15` (línea 16) y `apt-get upgrade` (línea 26); el cambio entró
a `main` con el PR #95 (`c6382ff`), se desplegó primero en el run
`47303943180` y de nuevo con el Paquete B en el run `47404272389`, cuyo
`Container Scan (Trivy)` con `--severity CRITICAL,HIGH --ignore-unfixed
--exit-code 1` pasó antes de `deploy-azure`. El reporte histórico del run
`47233144396` no se reconstruye aquí; las versiones corregidas por paquete
se conservan solo como antecedente documental de la v1.11 y el estado
vigente se acredita con el escaneo del run `47404272389` (0 CRITICAL, 0 HIGH,
84 MEDIUM, 12 LOW).

Estado por herramienta:

- Trivy (imagen): 0 CRITICAL/HIGH con corrección (run `47404272389`).
- Semgrep: 0 hallazgos en 550 archivos (run `47404272389`).
- Dependencias NuGet: 0 High/Critical directas o transitivas
  (`dependency-scan`, run `47404272389`).
- SonarCloud: job `SonarCloud SAST (.NET)` en `success` (run `47404272389`).
- Gitleaks: `success` sobre el historial completo (run `47404272389`).
- CodeQL: 0 alertas abiertas en la última lectura (`gh api
  .../code-scanning/alerts?state=open` → `0`, 2026-12-03; no se releyó en
  la v1.12).
- ZAP: 0 Critical/High; 1 Medium (CSP `unsafe-inline` en Swagger, aceptado
  con justificación). **Corresponde a `0c3afd9` (run `47233144396`)**; no se
  volvió a ejecutar sobre `f3940d7`.
- RESTler: 0 HTTP 5xx inesperados; los 11 *bug buckets* corresponden solo a
  los `503` esperados del asistente de IA sin clave de Gemini en CI. Mismo
  alcance que ZAP (run `47233144396`).

**Riesgos no críticos que siguen abiertos** (detalle en "Riesgos y
pendientes"): Swagger habilitado en producción (`Api__EnableSwagger=true`,
protegido por login propio); panel `/admin/*` sin MFA; contraseña mínima de
8 caracteres; 84 MEDIUM y 12 LOW en la imagen sin corrección publicada.

**Único hallazgo histórico Critical real:** la credencial de MongoDB Atlas
expuesta en texto plano en `scratch/update_passwords.py` (commit `0d7ba2a`),
ya **rotada** (inválida) y eliminada del árbol de trabajo en PR #64. Sigue
siendo recuperable en el historial de git (no se reescribió el historial) —
riesgo residual documentado, no oculto, en `Memoria.md` incidente 5.

**Estado:** Cumple con justificación (0 Critical/High abiertas en
producción; las 5 High de la v1.11 están corregidas y desplegadas; ZAP y
RESTler pendientes de re-ejecutarse sobre el código actual; 1 Critical
histórica, ya mitigada por rotación, con residuo documentado en git
history).

## 8. ¿Qué herramientas de mejores prácticas de DevSecOps se usan en Integración Continua (CI)?

**Respuesta:** `.github/workflows/ci.yml` (DevSecOps) y
`.github/workflows/codeql.yml`:

CodeQL ×2, Semgrep SAST, SonarCloud (SAST + cobertura), Gitleaks, análisis de
dependencias vulnerables (`dotnet list package --vulnerable`), build+formato+
pruebas unitarias/integración (.NET 10), Contract Test (OpenAPI real, nunca
Pact inventado), Docker Build + Dockle (lint) + Container Smoke (imagen real
con control negativo de `Proxy__KnownProxies`), MongoDB efímero real (no
*mocks*), Mutation Testing (Stryker.NET), DAST (OWASP ZAP baseline), RESTler
Fuzzing, PR Quality Gate (consolida todos los anteriores, *skipped* ≠
*passed*) y Hardening Report. Desde el PR #95: Semgrep con `p/csharp` +
`p/secrets` y gate de cobertura C# (`tools/ci/semgrep_guard.py`), y
**Container Scan (Trivy)** sobre la imagen construida, ambos obligatorios en
el PR Quality Gate. Desde el PR #99 (Paquete B): **SBOM CycloneDX** de la
imagen e identidad verificable del artefacto (`tools/ci/supply_chain.py`).
Además: Dependabot (PR de versiones,
`.github/dependabot.yml`), Cloudinary Integration (manual, credenciales
dedicadas), Pact (desactivado hasta tener contratos reales) y el workflow
`ocr-documental.yml` (OCR real con Tesseract).

**Nota operativa:** en `push`/`pull_request` corren los controles base
(Gitleaks, build+pruebas, SonarCloud, dependencias, Semgrep, Docker, Dockle,
Trivy, Container Smoke, contrato OpenAPI, PR Quality Gate). ZAP y RESTler están
apagados por variable desde 2026-12-04T00:21Z (`UNIHOME_ENABLE_ZAP=false`,
`UNIHOME_ENABLE_RESTLER=false`, confirmado con `gh variable list` el
2026-12-04) y, junto con Mongo efímero y mutación, corren en
`workflow_dispatch`. El último run manual (`47404272389`, `f3940d7`) ejecutó
todo salvo ZAP, RESTler, Pact y Cloudinary; la última corrida de ZAP y
RESTler sigue siendo la de `47233144396` (`0c3afd9`).

**Evidencia:** `.github/workflows/ci.yml` (20 jobs: `detect-changes`,
`semgrep-sast`, `build-test`, `dependency-scan`, `secret-scan`,
`contract-test`, `pact-contract`, `sonarcloud-sast`, `mongo-db-test`,
`mutation-test`, `cloudinary-integration`, `docker-build`,
`container-lint`, `container-scan`, `container-smoke`, `dast-zap`,
`restler-fuzzing`, `pr-quality-gate`, `hardening-report`, `deploy-azure`),
`codeql.yml`, `ocr-documental.yml`, `.github/dependabot.yml`; `gh variable
list`; run `47404272389`.

**Estado:** Cumple.

## 9. ¿Qué herramientas de mejores prácticas de DevSecOps se usan en Despliegue Continuo (CD)?

**Respuesta:** El job `deploy-azure` de `ci.yml`: autenticación **OIDC
federada** contra Azure (sin credenciales estáticas de larga vida,
`azure-oidc-preflight.yml` verifica el *preflight* de esa federación),
`environment: azure-dev` (aprobación humana requerida en GitHub), gate
explícito de variables (`UNIHOME_ENABLE_AZURE_CD=true` **y**
`inputs.deploy_to_azure=true`, ambas condiciones a la vez), imagen con *pull*
por identidad administrada (sin usuario admin del ACR, cerrado en Bloque 3),
imagen etiquetada con el SHA del commit, y un guard previo que exige que la
revisión anterior esté `Healthy` y que `activeRevisionsMode=Single`. Tras
crear la revisión nueva verifica `runningState`/`healthState` y
`/health/live` + `/health/ready` por HTTPS; si no queda sana, ejecuta un
**rollback automático** a la imagen anterior (revisión con sufijo
`rb-<run>`) y verifica también que el rollback quede `Healthy`. Otros
controles: desde el PR #95, el despliegue exige también `container-scan`
(Trivy) en `success`; desde el PR #99, la promoción a ACR se hace por
digest verificado contra la identidad del artefacto escaneado;
`publish-acr.yml` (publicar en ACR sin desplegar, con guard de
autorización) y `tools/ci/azure_cd_guard.py` con sus pruebas
(`test_azure_cd_workflow.py`).

**Ejecución real:** tres despliegues por este pipeline el 2026-12-04:
run `47233144396` (`0c3afd9` → `unihome-api--sha-47233144396-1`), run
`47303943180` (`c6382ff`, PR #95 → `unihome-api--sha-47303943180-1`) y run
`47404272389` (`f3940d7`, PR #99 → `unihome-api--sha-47404272389-1`), todos
con `result=success`.

**Observación v1.12:** `UNIHOME_ENABLE_AZURE_CD` está en **`true`** desde
2026-12-04T09:09Z (`gh variable list`). En la v1.11 se regresaba a `false`
después de cada despliegue; ahora el gate depende solo de
`inputs.deploy_to_azure=true` y de la aprobación del environment
`azure-dev`. Sigue sin haber despliegue automático en `push`, pero se pierde
una de las dos llaves.

**Evidencia:** `.github/workflows/ci.yml:2634-3056` (job `deploy-azure`);
logs del job `Deploy Azure Container Apps` de los runs citados; `gh
variable list`.

**Estado:** Cumple (CD automatizado, con aprobación humana y rollback
automático, ya ejecutado contra producción).

## 10. ¿Cuántos endpoints contiene el proyecto? Enlista los que no se crearon con al menos una especificación (spec)

**Respuesta:** **86 acciones de controlador**: **80 operaciones** de la API
de negocio en el catálogo OpenAPI real (`/openapi/v1.json`, 15 módulos
M01–M15) y **6 auxiliares de la sesión de Swagger** que no forman parte del
catálogo. Aparte hay rutas de infraestructura sin controlador
(`/health/live`, `/health/ready`, `/health/degraded`, `/openapi/v1.json`,
`/` → `/swagger`).

- **Conteo desde el código (v1.12):** 86 atributos `[HttpGet|Post|Put|
  Patch|Delete]` en 27 controladores de `src/UniHome.Api/Controllers/`, y 80
  archivos en `specs/` (M01: 9, M02: 3, M03: 5, M04: 5, M05: 12, M06: 11,
  M07: 3, M08: 4, M09: 6, M10: 7, M11: 3, M12: 1, M13: 3, M14: 2, M15: 6).
- **Las 80 operaciones de negocio tienen spec:** hay exactamente 80 archivos
  en `specs/M01…M15/*.md`, y el cruce ruta por ruta entre los atributos
  `[Http*]` de los controladores y los nombres de archivo dio 0 faltantes y
  0 sobrantes. `SpecsCoverageTests.cs` falla en CI si una operación del
  OpenAPI real no tiene su spec.
- **Sin spec (las 6 de Swagger):**
  - `GET /swagger/login`
  - `POST /swagger/login`
  - `GET /swagger/logout`
  - `POST /swagger/logout`
  - `POST /api/v1/auth/swagger-session`
  - `DELETE /api/v1/auth/swagger-session`

**Evidencia:** `src/UniHome.Api/Controllers/*.cs`; `specs/`;
`tests/UniHome.IntegrationTests/OpenApiTests.cs::OpenApi_DebeExponerLas80OperacionesDelCatalogoVigente`;
`SpecsCoverageTests.cs`; `SwaggerLoginController.cs`,
`SwaggerSessionController.cs`.

Desde el PR #99, las 6 rutas tienen documentación de comportamiento en
`docs/swagger-operaciones-auxiliares.md` (controles comunes, códigos de
respuesta, cookies, CSRF y rate limit), pero **no** un archivo de spec en
`specs/`: están marcadas con `ApiExplorerSettings(IgnoreApi = true)` y
`SpecsCoverageTests` solo exige spec para el catálogo OpenAPI.

**Estado:** Cumple con justificación (las 6 rutas de Swagger son
herramienta de documentación, no API de negocio; tienen pruebas de
integración en `SwaggerAccessTests.cs` y documentación propia, pero no
spec).

## 11. ¿Cuál es el número de agentes de IA usados en el proyecto?

**Respuesta:** **2 agentes** de IA de desarrollo (Claude Code y OpenCode) y
**1 herramienta** de automatización de navegador (Claude en Chrome), es
decir, **3 entornos** de IA de desarrollo. Se distingue agente, herramienta
y modelo:

| Entorno | Tipo | Uso real | Evidencia |
|---|---|---|---|
| Claude Code | Agente de terminal | Escribe código/pruebas/docs, corre `dotnet build/format/test`, crea ramas, hace commits y abre PR; nunca mergea ni hace push a `main` | `git log`: 37 commits con `Co-Authored-By` de Claude (24 Sonnet 5, 13 Opus 5.5); `.claude/skills/` |
| Claude en Chrome | Herramienta de automatización de navegador | Sprint Planning, portal de Azure, MongoDB Atlas y GitHub; nunca contra el panel de administración de UniHome en producción | `docs/ia-desarrollo.md`; no deja huella en git |
| OpenCode | Agente de terminal | Sesión de cierre documental del 2026-12-04; lectura de repositorio/artefactos y edición documental, sin cambios funcionales | Sesión actual y `docs/ia-desarrollo.md`; no se atribuye a commits históricos |

**Modelo:** DeepSeek (V4.1 Flash) es el modelo configurado en OpenCode; no es
un agente separado. **IA del producto:** Google Gemini atiende la búsqueda en
lenguaje natural y el asistente de redacción
(`GeminiGenerativeAiClient.cs`); no es un agente de desarrollo.

**Evidencia en el repositorio:** `git log` registra a Claude Code como
coautor en **37 commits** (`Co-Authored-By: Claude Sonnet 5`: 24; `Claude
Opus 5.5`: 13). El uso de Claude en Chrome y de OpenCode no deja rastro en
git: su evidencia es documental y de sesión (`docs/ia-desarrollo.md`). No hay
configuración de otros agentes en el repo (sin `AGENTS.md`, `.cursor/` ni
`copilot-instructions.md`).

**Estado:** Cumple con justificación (3 entornos, 2 agentes y 1 herramienta;
no se inventa historial de uso para OpenCode).

## 12. ¿Cuál es el número de Skills usados en el proyecto?

**Respuesta:** **4**: `nuevo-endpoint`, `promocion-migracion`,
`despliegue-azure`, `revision-seguridad`.

**Evidencia:** `.claude/skills/` (4 subdirectorios, cada uno con su
`SKILL.md`); tabla resumen en `docs/ia-desarrollo.md`.

**Estado:** Cumple.

## 13. ¿Se utilizó un archivo Memoria.md o similar para almacenar el aprendizaje durante el desarrollo?

**Respuesta:** Sí. `Memoria.md` tiene una sección de convenciones del
proyecto y documenta **11 incidentes reales** con causa raíz, resolución y
aprendizaje, cada uno con evidencia verificable (commit, PR o sección de
`docs/sprint-0X-cierre.md`): credencial compartida migrador/API, el 503 del
*schema guard*, el orden de promoción M11/M12, el falso positivo de
Gitleaks con tags de ACR, la credencial expuesta en `scratch/`, el `az acr
repository delete` que borró la etiqueta de producción, el orden de
inicialización estática que vació un validador, `PartiallyApplied` en el
despliegue de v1.9.0 y, desde la v1.11, el Quality Gate del PR #95 (`curl
-L` sin HTTPS y un gate de Semgrep que solo contaba reglas), los tres Path
Traversal de SonarCloud en el guard de Semgrep, y el cierre del Paquete A /
alcance del Paquete B.

**Evidencia:** `Memoria.md` (línea 1 en adelante).

**Estado:** Cumple.

## 14. ¿Se implementaron pruebas unitarias? ¿Cuántas resultaron?

**Respuesta:** Sí. **1474/1474 PASS, 0 Failed, 0 Skipped** en CI (Linux)
(`UniHome.UnitTests.dll`, net10.0). En una máquina local sin Tesseract/Poppler dan
1470 PASS y 4 omitidas (las pruebas de OCR real, `RealOcrFact`/
`RealScannedPdfFact`), también con 0 fallos. Suben 24 respecto a la v1.11
(1450) por las pruebas del Paquete B (`ImageContentInspectorTests`,
`PhotoReferenceTests`, `AccountTests`, validadores y servicios).

**Evidencia:** Job `Build, formato y pruebas (.NET 10)`, run `47404272389`
(commit `f3940d7`): *"Passed! - Failed: 0, Passed: 1474, Skipped: 0, Total:
1474"*; `dotnet test` local sobre `f3940d7` (2026-12-04): *"Superado: 1470,
Omitido: 4, Total: 1474"*.

**Estado:** Cumple.

## 15. ¿Se implementaron pruebas de seguridad? ¿Cuántas resultaron?

**Respuesta:** Sí, en dos niveles:

- **Estáticas/dinámicas de CI** (no son "pruebas" en el sentido de xUnit,
  son *jobs*): CodeQL ×2, Semgrep, SonarCloud, Gitleaks, Dockle, ZAP, RESTler
  — resultados completos en la pregunta 5 y en la sección dedicada de DAST/
  RESTler más abajo.
- **Pruebas dedicadas dentro de la suite xUnit** que ejercitan un riesgo
  OWASP concreto (claim de admin falsificado, acceso cruzado a recurso
  ajeno): ver columna "Seguridad dedicada" de `docs/matriz-pruebas-endpoints.md`.
  Ejemplos: `Crear_ConClaimAdminFalso_DebeResponder403`,
  `CambiarEstado_ConClaimAdminFalso_DebeResponder403`,
  `OperacionesSobreRecursoAjeno_DebenResponder403`. No son todas las 80
  operaciones (el resto solo tiene la cobertura dinámica de base de
  ZAP/RESTler, que en el run `47233144396` visitó/intentó las 80; ver la
  lista de la pregunta 17); la
  columna "Seguridad dedicada" marca específicamente las que tienen una
  prueba *adicional*.

**Cuántas resultaron:** **251 métodos de prueba** cuyo nombre declara un
caso de seguridad, todos en PASS dentro de las suites de las preguntas 14 y
16. Conteo reproducible (v1.12, `f3940d7`): nombres de método en `tests/`
que coinciden, sin distinguir mayúsculas, con
`401|403|429|Unauthorized|Forbidden|TooManyRequests|Ajen|ClaimAdminFalso|Revocad|Invalid|SinSesion|SinToken|Bola|Escal|Csrf|RateLimit`.
Con un patrón más estricto (sin `Invalid`, `429`, `RateLimit`, `Csrf`,
`Bola`) son 132. La v1.11 reportaba ≈207 sin publicar el patrón usado, por
lo que las cifras no son directamente comparables. Hay además suites dedicadas completas:
`JwtSecurityTests`, `AuthRateLimitTests`, `ForwardedHeadersTests`,
`SwaggerAccessTests`, `SwaggerForwardedHeadersTests`,
`RateLimiterBridgePipelineTests`, `DistributedRedisIntegrationTests`,
`MongoPromotionSecurityTests`, `SecureRefreshTokenGeneratorTests` y
`SecurePasswordResetTokenGeneratorTests`. El conteo es por nombre del método
(`grep` sobre `tests/`), no una categoría formal de xUnit.

**Estado:** Cumple con justificación.

## 16. ¿Se implementaron pruebas de integración? ¿Cuántas resultaron?

**Respuesta:** Sí. **522/546 PASS, 0 Failed, 24 Skipped** en CI (los 24
omitidos son *opt-in* reales contra Mongo/Cloudinary, que requieren
`mongod` local o credenciales dedicadas — se omiten explícitamente, no
fallan en silencio). Las pruebas de Mongo real se cubren aparte en el job
`Database Test (MongoDB efímero)`: **22/22 PASS**. En local: 521 PASS, 25
omitidas (las 24 anteriores + 1 de OCR real sin Tesseract), 0 fallos.

**Evidencia:** Job `Build, formato y pruebas (.NET 10)`, run `47404272389`
(`f3940d7`): *"Passed! - Failed: 0, Passed: 522, Skipped: 24, Total: 546"*
(`UniHome.IntegrationTests.dll`); job `Database Test (MongoDB efímero,
manual)`, mismo run: *"Passed: 22, Total: 22"*; `dotnet test` local sobre
`f3940d7`: *"Superado: 521, Omitido: 25, Total: 546"*.

**Estado:** Cumple.

## 17. ¿En qué endpoints no se implementaron pruebas unitarias, de seguridad o de integración? Enlístalos y especifica qué tipo de prueba faltó

**Respuesta:** Según `docs/matriz-pruebas-endpoints.md` (construida
verificando cada fila contra el repo real con Grep, no por inferencia):
**0 operaciones sin alguno de los tres tipos de prueba.** La única excepción
real es de **arquitectura**, no un hueco: `GET /api/v1/fotos/{photoRef}`
marca "N/A (arquitectura)" en Unitarias porque su lógica vive en el
controlador (`UnitPhotosController.Read`) y el proyecto de pruebas unitarias
no referencia `UniHome.Api` por convención (ningún controlador de este repo
tiene prueba unitaria directa); su integración ya cubre la ruta de punta a
punta. Un hueco real sí se encontró y se cerró durante la construcción de
esa matriz: `GET /api/v1/unidades/{unitId}/inquilinos` no tenía prueba
unitaria dedicada — se agregó `ListUnitTenantsServiceTests.cs` (4 casos) en
el mismo bloque.

**Revisión v1.11 (histórica, superada por la revisión de cierre de abajo):**

| Endpoint(s) | Unitaria | Integración | Seguridad dedicada |
|---|---|---|---|
| `GET /api/v1/fotos/{photoRef}` | N/A directa (lógica en el controlador); `PhotoReferenceTests`, `UnitPhotoValidatorTests` e `ImageContentInspectorTests` cubren sus piezas | Sí | `UnitPhotoEndpointTests`: borrador/ocupada solo propietario, ajeno `404`, inexistente `404`, pública sin sesión sin exponer Cloudinary; `ReparacionesEndpointTests`: foto de reparación con owner/tenant/ajeno |
| `POST /api/v1/exploracion/busqueda-ia`, `POST /api/v1/asistente/redaccion-espacio` | Sí (`AiAssistantServicesTests`, `GeminiGenerativeAiClientTests`) | Sí (`AiAssistantEndpointTests`) | Sí (`401` sin sesión, `503` sin filtrar secretos, `400`/`429` por rate limit en `AiAssistantEndpointTests`) |
| Las 6 de Swagger (`/swagger/login`, `/swagger/logout`, `/api/v1/auth/swagger-session`) | **Falta** | Sí (`SwaggerAccessTests`) | Sí (`SwaggerAccessTests`, `SwaggerForwardedHeadersTests`) |
| Resto de operaciones sin fila "Seguridad dedicada" en la matriz v1.11 (p. ej. M06 verificación, M08 chat, M10 renta, M11 reparaciones, M12 notificaciones, M13 administración) | Sí | Sí | En la v1.11 faltaba prueba *adicional*; la revisión de cierre encontró 36 de las 52 con prueba negativa 401/403/429 y 16 sin ella (ver abajo) |
| Las 80 operaciones | — | — | **Pact (contrato de consumidor): falta en las 80** |

**Verificación v1.12 desde el código:**

- **Integración:** las 86 rutas de los controladores aparecen en al menos un
  archivo de `tests/UniHome.IntegrationTests` (búsqueda de cada ruta, con
  sus parámetros como comodín, sobre los literales de las pruebas).
- **Cifra del PR #100:** la matriz marca **52 operaciones con `—`** en
  "Seguridad dedicada". La búsqueda por ruta + verbo + `401`/`403`/`429`
  encontró **31 con prueba negativa** y dejó **21 candidatas sin ella**.
  Esa cifra de 21 **no es definitiva**: el conjunto de 31 no era limpio.
- **Revisión focalizada de cierre (2026-12-04):** de las 21 candidatas,
  **8 sí tienen una prueba negativa dedicada** y quedaron mal clasificadas:

| Operación | Prueba y archivo |
|---|---|
| `PUT /api/v1/perfil/mi-universidad` | `ProfileEndpointTests.cs::CambiarMiUniversidad_SinSesion_DebeResponder401` |
| `PUT /api/v1/admin/universidades/{id}` | `AdminUniversitiesEndpointTests.cs::Editar_SinPrivilegioAdmin_DebeResponder403` |
| `POST /api/v1/publicaciones/primera/terminos` | `PublicationEndpointTests.cs::MenorDeEdad_NoPuedeCrearPropiedadNiAceptarTerminos` (403) |
| `PUT /api/v1/unidades/{unitId}/servicios` | `PublicationEndpointTests.cs::OperacionesSobreRecursoAjeno_DebenResponder403` |
| `PUT /api/v1/unidades/{unitId}/zona-reglas` | `PublicationEndpointTests.cs::OperacionesSobreRecursoAjeno_DebenResponder403` |
| `PUT /api/v1/unidades/{unitId}/renta/{periodo}` | `RentEndpointTests.cs::Configurar_SinSesion_DebeResponder401` y `Configurar_UnidadAjena_DebeResponder403` |
| `PUT /api/v1/unidades/{unitId}/renta/{periodo}/division` | `RentEndpointTests.cs::Dividir_SinSesion_DebeResponder401` y `Dividir_UnidadAjena_DebeResponder403` |
| `PUT /api/v1/admin/cuentas/{accountId}` | `AdminCuentasEndpointTests.cs::Editar_SinPrivilegioAdministrativo_DebeResponder403` |

- **Quedan 9 operaciones autenticadas sin prueba negativa 401/403/429**
  (la autorización existe en código, pero no está acreditada por una prueba
  por operación):

| Módulo | Operación | Cobertura existente (sin 401/403/429) |
|---|---|---|
| M05 | `POST /api/v1/publicaciones/primera/enviar` | `VerificationEndpointTests`: 422/404/200 |
| M06 | `GET /api/v1/expedientes/mi-expediente` | `VerificationEndpointTests`: 404/200 |
| M06 | `POST /api/v1/expedientes/mi-expediente/ine` | `VerificationEndpointTests`: 400/200 |
| M06 | `POST /api/v1/expedientes/mi-expediente/comprobante` | `VerificationEndpointTests`: 400/200 |
| M06 | `POST /api/v1/admin/expedientes/{id}/rechazar` | `VerificationEndpointTests`: 400/200, sin caso no-admin |
| M07 | `DELETE /api/v1/favoritos/{unitId}` | `Favoritos_SinSesion_DebenResponder401` cubre GET/PUT; DELETE solo 404/204 |
| M08 | `GET /api/v1/conversaciones` | `ChatEndpointTests`: 200, sin caso 401 |
| M09 | `PUT /api/v1/unidades/{unitId}/mantenimiento` | `UnitOccupancyEndpointTests`: 400/200 |
| M09 | `DELETE /api/v1/unidades/{unitId}/mi-vinculo` | `UnitOccupancyEndpointTests`: 404/200 |

- **Tres falsos positivos del conjunto de 31:** `GET /exploracion/lista`,
  `GET /exploracion/mapa` y `GET /unidades/{unitId}/tarjeta` son públicas y
  sus métodos de prueba afirman `200/404`, no `401/403/429` para su propia
  ruta. El `401` que el heurístico vio en el mismo método corresponde a
  `GET /unidades/{unitId}/ficha`, que sí exige sesión y sí tiene prueba
  negativa. Por eso estos tres pasan de "con prueba" a "sin prueba".
- **Una operación con cobertura parcial:** `DELETE /api/v1/favoritos/{unitId}`
  ya estaba en las 21; `Favoritos_SinSesion_DebenResponder401` cubre `GET` y
  `PUT`, pero no el `DELETE`. Sigue pendiente y **no** debe sumarse otra vez
  como si fuera un cuarto falso positivo externo a las 21.
- **Otras 7 operaciones son públicas por diseño** y no cabe esperar un
  `401/403` en ellas: `POST /auth/confirmacion-correo/reenvio`,
  `POST /auth/recuperacion/solicitud`,
  `POST /auth/recuperacion/confirmacion`, `GET /universidades`,
  `GET /exploracion/lista`, `GET /exploracion/mapa` y
  `GET /unidades/{unitId}/tarjeta`. Su control relevante es rate
  limiting/anti-enumeración o validación de entrada, no autenticación.

**Resultado reconciliado:** **36 de las 52** tienen al menos una prueba
negativa 401/403/429; quedan **16 sin ella**, de las cuales **7 son públicas
por diseño** y **9 autenticadas**. La aritmética correcta es
`31 − 3 falsos positivos + 8 falsos negativos = 36`, y
`21 − 8 + 3 = 16`; `52 − 31 − 8 = 13` no aplica porque los conjuntos 31/21
no eran disjuntos respecto de la realidad. El 17 anterior sumaba otra vez
`DELETE /favoritos/{unitId}`, que ya estaba dentro de las 21.
Las 36 incluyen pruebas de **autenticación** (401), **autorización**
(403), **BOLA/IDOR**, **rate limiting** (429) y **seguridad general**
(rechazo a menor de edad, validaciones); una operación puede pertenecer a
más de un tipo y no se suman. En el total de 80 operaciones, **64/80** tienen
alguna prueba de seguridad dedicada (28 filas ya marcadas en la matriz + 36
de las 52 con prueba negativa); no se afirma que las 64 sean todas
negativas. El heurístico puede
tener falsos negativos si una prueba arma la ruta desde una constante o un
helper; por eso se registran los métodos y archivos concretos, no solo el
conteo. La matriz se actualizó con esta revisión en
`docs/matriz-pruebas-endpoints.md`.

**Estado:** Cumple con justificación (cobertura negativa amplia, no
exhaustiva; 9 operaciones autenticadas sin prueba negativa dedicada).

## 18. ¿Qué otras pruebas, además de las unitarias, de seguridad e integración, se realizaron?

**Respuesta:**

- **Mutación** (Stryker.NET 5.0.0): **60.34 %** de mutantes detectados en el
  run `47404272389` (umbral mínimo 60 %, `tools/ci/stryker_summary.py`; antes
  60.09 % y 60.90 %).
- **Base de datos real** (`Database Test (MongoDB efímero)`): 22/22 PASS con
  migraciones aplicadas sobre un `mongod` efímero.
- **Fuzzing** (RESTler) y **DAST** (ZAP): ver sección dedicada.
- **Aceptación** con colección Postman
  (`tests/acceptance/unihome-sprints-1-5.postman_collection.json`).
- **Arquitectura** (`tests/UniHome.UnitTests/Architecture/ArchitectureTests.cs`):
  verifica las reglas de Clean Architecture (Domain sin dependencias
  externas, Application solo referencia Domain entre proyectos UniHome,
  etc.) con reflexión (`Assembly.GetReferencedAssemblies`) y lectura directa
  de `ProjectReference` en los `.csproj`, no con una librería de terceros
  tipo NetArchTest.
- **Contrato OpenAPI** (`OpenApiTests`, `SpecsCoverageTests`): el documento
  publicado coincide con el catálogo real y cada operación tiene spec. Job
  `Contract Test (OpenAPI)`, run `47404272389`: 66/66 PASS.
  Pact (contrato de consumidor) existe como job pero está **desactivado**
  (`UNIHOME_ENABLE_PACT` no está configurado) hasta recibir contratos reales
  de la app Android — nunca se generaron contratos falsos desde el propio
  OpenAPI (`pacts/README.md`).
- **Contenedor real** (Container Smoke): arranca la imagen Docker real con
  Mongo efímero y un *stub* HTTPS de Upstash, verifica *liveness*/*readiness*,
  cabeceras HSTS, que Swagger esté apagado, y un control negativo explícito
  (la imagen debe **fallar** si falta `Proxy__KnownProxies`).
- **Lint de contenedor** (Dockle).
- **Python de herramientas internas** (`tools/ci/test_*.py`): **346
  pruebas, 0 fallos** (job `Build, formato y pruebas (.NET 10)`, run
  `47404272389`: "Ran 346 tests"; `pytest tools/ci` local sobre `f3940d7`:
  344 PASS y 2 omitidas). Suben desde 197 por las pruebas del guard de
  Semgrep (`test_semgrep_guard.py`), de la cadena de suministro
  (`test_supply_chain.py`) y de seguridad del workflow
  (`test_ci_security.py`); incluye `test_zap_dast.py` con fixture de
  cobertura 80/80.
- **Semgrep con fixtures:** el job ejecuta `p/csharp` sobre un fixture
  inseguro (`BinaryFormatter`, debe dar 1 hallazgo) y uno seguro (debe dar
  0), para comprobar que las reglas de C# realmente se aplican.
- **OCR/PDF reales** (Tesseract + Poppler) sobre documentos de verificación
  reales en Linux, sin mocks, exigido en CI (`build-test` falla si hay menos
  de 5 pruebas reales o si alguna se omite).

**Estado:** Cumple.

## 19. ¿Cuántas instancias para el despliegue del backend se usan en la nube?

**Respuesta:** **2** (`minReplicas: 2`, `maxReplicas: 2`,
`activeRevisionsMode: Single`). Cumple el requerimiento general del proyecto
de "al menos 2 instancias" (`docs/requerimientos-proyecto.pdf`, punto 15).

**Cambio:** el 2026-12-08 se escaló de 1 a 2 réplicas desde el portal de
Azure (`unihome-api` → Escala). Azure creó la revisión
`unihome-api--0000006`, con 2 réplicas en ejecución, 1/1 listas y 0
reinicios, con el 100 % del tráfico. Después del escalado, `/health/ready`
se verificó desde el navegador y respondió
`{"status":"Healthy","version":"1.11.0"}`, con el almacenamiento en
`Healthy`. El
código ya era compatible con varias réplicas desde el PR #103 (Data
Protection compartido, rate limiting en Redis y antiforgery válido en
cualquier instancia).

**Costo:** aprox. 30 USD/mes **estimado** (no medido) con las 2 réplicas
permanentes, calculado con los precios del plan de consumo de Container
Apps; el presupuesto de Azure se ajusta en consecuencia.

**Evidencia:** portal de Azure → `unihome-api` → Revisiones y réplicas →
Réplicas. Lectura con `az` (solo lectura, 2026-12-08): `az containerapp
show` → `minReplicas=2`, `maxReplicas=2`, `provisioningState=Succeeded`,
`runningStatus=Running`, revisión `unihome-api--0000006`; `az containerapp
replica list` → `unihome-api--0000006-5dd7f57c94-cv6cx` y `…-jxfzj`, ambas
`Running`, `ready=true`, 0 reinicios, creadas 2026-12-09T00:30:53Z UTC.
`infra/main.bicep:61-64` (`param minReplicas int = 2`,
`param maxReplicas int = 2`); `infra/main.parameters.example.json`;
`docs/azure-infraestructura.md` §"Réplicas".

**Estado:** Cumple.

## 20. Dentro del proyecto, ¿en qué lugares se aplica el sistema de caché?

**Respuesta:**

- **Output cache HTTP** (Redis/Upstash) sobre 4 endpoints públicos, con
  `[OutputCache]` en el controlador: `GET /api/v1/exploracion/mapa`
  (`PublicMap`), `GET /api/v1/exploracion/lista` y `GET
  /api/v1/unidades/{unitId}/tarjeta` (`PublicListAndCard`) en
  `ExplorationController`, y `GET /api/v1/universidades`
  (`PublicUniversitySearch`) en `UniversitiesController`. Los de
  exploración se invalidan por *tag* (`PublicCacheTags.Exploration`, vía
  `OutputCachePublicInvalidator`) de inmediato al suspender/reactivar/
  eliminar una cuenta (no espera el TTL).
- **Denylist de sesión** (Redis): acelera el rechazo de un token ya
  revocado sin tener que ir siempre a Mongo.
- **Rate limiting distribuido** (Redis): el estado de los contadores por
  política/IP vive en Redis, no en memoria del proceso, para que sea
  consistente si hubiera más de una réplica.
- Caché de base de datos per se no existe en Mongo (no hay una capa de caché
  intermedia frente a Atlas); el caché del lado de la app móvil (frontend)
  es responsabilidad del repositorio móvil, fuera de este backend.

**Evidencia:** `src/UniHome.Api/Program.cs:148-162` (`AddOutputCache` y sus
políticas); `src/UniHome.Api/Caching/PublicOutputCachePolicy.cs`;
`src/UniHome.Infrastructure/Redis/RedisOutputCacheStore.cs`,
`RedisSessionDenylist.cs`, `UpstashRedisDistributedRateLimiter.cs`,
`OutputCachePublicInvalidator.cs`.

**Estado:** Cumple con justificación (caché a nivel backend y Redis
cumplidos; caché "a nivel base de datos" en el sentido estricto no aplica a
Mongo en este diseño, y el de frontend no es responsabilidad de este repo).

## 21. ¿Se usa Redis o alguna herramienta similar?

**Respuesta:** Sí, Upstash Redis (API REST, `Redis__RestUrl`/`Redis__RestToken`),
obligatorio fuera de `Development`.

**Evidencia:** `src/UniHome.Infrastructure/Redis/UpstashRedisClient.cs`;
`infra/main.bicep:79` (`Redis__Enabled = true`) y `:100-101` (secretos
`upstash-rest-url`/`upstash-rest-token`). Las implementaciones
`InMemory*` de la misma carpeta solo se usan en `Development`/pruebas.

**Estado:** Cumple.

## 22. ¿Se implementa el cierre de sesión (logout)?

**Respuesta:** Sí. `POST /api/v1/auth/logout` revoca la sesión de refresh del
dispositivo actual y deniega de inmediato el access token vía la denylist de
Redis (con Mongo como respaldo autoritativo si Redis no está disponible).
Adicionalmente, suspender/eliminar una cuenta revoca **todas** sus sesiones
en todos los dispositivos.

**Evidencia:** `AuthController.cs` (`[HttpPost("logout")]`);
`src/UniHome.Application/Identity/Logout/LogoutService.cs` (usa `ISessionDenylist`,
igual que `SetAccountStatusService`, `DeleteAccountService` y
`ConfirmPasswordResetService`); `specs/M01-autenticacion/post-auth-logout.md`;
`LogoutEndpointTests.Logout_RevocaDeInmediatoElAccessTokenParaOtrasRutas`.

**Estado:** Cumple.

## 23. ¿Qué MCP (Model Context Protocols) se ocupan en el proyecto?

**Respuesta:** **NV (no verificado).** No hay evidencia versionada de ningún
servidor MCP del proyecto ni de su uso efectivo contra este repositorio o
infraestructura productiva. La automatización de navegador (Claude en Chrome)
y las herramientas de archivos/shell de los agentes cubren el flujo real; no
se instaló ni se declaró ningún MCP en esta sesión. Si en el futuro se
incorpora uno, debe documentarse con evidencia verificable, no antes.

**Evidencia:** el repositorio no tiene `.mcp.json` ni otra configuración de
servidores MCP; de `.claude/` solo se versionan los 4 `SKILL.md` (`git
ls-files .claude`); `docs/ia-desarrollo.md` §"MCP". Los conectores MCP que
trae la app de Claude en la máquina de desarrollo (por ejemplo, Claude in
Chrome) son del entorno del agente, no del proyecto. No se pudo verificar
uso efectivo, por eso NV y no "Cumple".

**Estado:** NV.

## 24. ¿Qué bases de datos se utilizan en el proyecto? ¿Son de tipo NoSQL?

**Respuesta:** Dos, ambas NoSQL: **MongoDB** (Atlas, almacén documental,
base de datos principal) y **Redis** (Upstash, clave-valor, denylist/rate
limit/output cache — no es un almacén de registro de negocio). No hay
paquetes de bases SQL en los `.csproj` de `src/` (solo `MongoDB.Driver
3.13.0`).

**Estado:** Cumple.

## 25. ¿Qué características de optimización de rendimiento tienen los componentes de las bases de datos?

**Respuesta:**

- Índices dedicados por migración versionada (únicos, TTL, compuestos,
  ascendentes/descendentes y uno *hashed*) — 14 migraciones (`M01-001` a
  `M15-001`), cada una con sus índices declarados y verificados en modo
  lectura al arrancar.
- TTL nativo para expiración automática de sesiones de refresh y tokens de
  recuperación de contraseña vencidos (`ttl_restablecimientos_expires`).
- Validadores `$jsonSchema` para integridad de escritura donde aplica
  (`M13-001`, bitácora de auditoría).
- *Connection pooling* nativo del driver `MongoDB.Driver`, con
  `ServerSelectionTimeoutSeconds` acotado para fallar rápido ante
  indisponibilidad en vez de bloquear la petición.
- Redis como caché de lectura frente a Mongo para el contenido público de
  exploración, reduciendo la carga repetida de la misma consulta.
- `ReadPreference.Primary` para decisiones de seguridad (revocación de
  sesión) y `MongoWriteConcernGuard`, que exige `w=majority` fuera de
  Development.
- Paginación por cursor en visitas y mensajes de chat (evita `skip` costoso
  en colecciones que crecen).

**Conteo desde el código (v1.12):** en `src/UniHome.Infrastructure` hay 20
claves `Ascending`, 15 `Descending`, 11 `ExpireAfter` (TTL), 2 `Unique =
true`, 1 `Hashed`, 7 validadores `$jsonSchema`, 4 proyecciones y 9
`Limit(...)`; 14 versiones de migración (`M01-001`, `M01-002`, `M03-001`,
`M05-001` a `M15-001`).

**Evidencia:** `src/UniHome.Infrastructure/Persistence/Mongo/*Indexes.cs` y
`*Migration.cs`; `MongoDbClientProvider.cs:44-66`;
`MongoWriteConcernGuard.cs`.

**Estado:** Cumple.

## 26. ¿Se usa Load Balancer en el proyecto?

**Respuesta:** Sí, el *ingress* administrado de Azure Container Apps actúa
como balanceador L7 (termina TLS, enruta, reenvía). Desde el 2026-12-08 hay
2 réplicas (pregunta 19), así que el ingress ya reparte las peticiones entre
las dos instancias. El reparto real no se ha medido todavía (consulta
preparada en `infra/runbooks/dos-replicas.kql`).

**Evidencia:** `infra/main.bicep:233-237` (`ingress.external: true`,
`targetPort: 8080`, `allowInsecure: false`); `docs/azure-infraestructura.md`
§"Balanceador de carga". No hay recursos `Microsoft.Network/loadBalancers`
ni Application Gateway/Front Door en el Bicep.

**Estado:** Cumple con justificación.

## 27. ¿Se usa Terraform u otra tecnología para Infraestructura como Código (IaC)?

**Respuesta:** Se usa **Bicep** (`infra/main.bicep`), no Terraform —el
documento de requerimientos generales *sugiere* Terraform, no lo exige
("se recomienda"). **Honestamente:** el Bicep documenta el estado real de
`rg-unihome-dev`, pero no todos los recursos se crearon ejecutando ese Bicep
de punta a punta: Application Insights se creó fuera de banda deliberadamente
con `az monitor app-insights component create` (para no re-evaluar en la
misma operación el ACR y la Container App ya corregidos fuera de banda,
`Memoria.md` incidente 8), y el Bicep se actualizó después como
documentación, no como el mecanismo real de creación. No se ejecutó nunca
`az deployment group create` contra el Bicep completo en este proyecto.

**Drift adicional encontrado en la v1.12:** el Bicep no declara las claves
de Gemini (`Ai__*`) ni de Expo (`Push__*`) que el código lee (ver pregunta
3), y conserva el secreto `acrunihomedevazurecrio-acrunihomedev`
(`legacyAcrCredential`) aunque el *pull* ya es por identidad administrada.

**Evidencia:** `infra/main.bicep`; `docs/azure-infraestructura.md`
§"Observabilidad".

**Estado:** Cumple con justificación (hay IaC real, con Bicep en vez de
Terraform; existe una brecha documentada entre el Bicep-como-código y la
infraestructura real desplegada).

## 28. ¿La URL del proyecto cuenta con protocolo SSL/TLS?

**Respuesta:** Sí. `allowInsecure: false` en el *ingress* (rechaza HTTP en
claro), certificado administrado de Azure, HSTS de aplicación
(`max-age=31536000; includeSubDomains`, sin `preload`) en toda respuesta
fuera de `Development`.

**Verificación en producción (2026-12-04, solo `GET`):** `http://…/health/live`
→ `301` a `https://…`; `https://…/health/live` → `200` con
`strict-transport-security: max-age=31536000; includeSubDomains`;
certificado emitido por *Microsoft TLS G2 RSA CA OCSP 02*, vigente hasta
2027-02-13.

**Evidencia:** `infra/main.bicep:237` (`allowInsecure: false`);
`src/UniHome.Api/Security/StrictTransportSecurityMiddleware.cs`;
`Program.cs:1014-1015`; `docs/azure-infraestructura.md` §"TLS y HSTS".

**Estado:** Cumple.

## 29. ¿El proyecto utiliza una arquitectura monolítica con API o microservicios?

**Respuesta:** Monolito modular con **Clean Architecture** (`Domain` →
`Application` → `Infrastructure`/`Api`), un solo servicio desplegado, un solo
contenedor. No hay microservicios.

**Evidencia:** `src/` tiene 4 proyectos (`UniHome.Domain`,
`UniHome.Application`, `UniHome.Infrastructure`, `UniHome.Api`) y el
`Dockerfile` publica solo `UniHome.Api`; `infra/main.bicep` declara una
sola Container App; `ArchitectureTests.cs`; `Memoria.md` §"Convenciones
del proyecto".

**Estado:** Cumple.

## 30. ¿Las imágenes se almacenan en un CDN? ¿Cuál es?

**Respuesta:** Sí, **Cloudinary** (plan Free), con una particularidad
deliberada: el cliente nunca ve la URL de Cloudinary — todo pasa por un
proxy propio autenticado (`GET /api/v1/fotos/{photoRef}`) que verifica
visibilidad/*ownership* antes de generar una URL firmada en el servidor.

**Evidencia:** `CloudinaryDotNet 1.29.3` en `UniHome.Infrastructure`;
`src/UniHome.Infrastructure/.../CloudinaryUnitPhotoStorage.cs`;
`UnitPhotosController.cs`; `docs/azure-infraestructura.md` §"CDN de
imágenes".

**Estado:** Cumple.

## 31. ¿Se tiene configurado algún servicio de observabilidad en la nube utilizada?

**Respuesta:** Sí, dos: **Log Analytics** (`log-unihome-dev`, 30 días de
retención, desde el principio del proyecto) y **Application Insights**
(`appi-unihome-dev`, *workspace-based*, agregado el 2026-11-30 en el Bloque
4) con OpenTelemetry exportando a Azure Monitor. **Honestamente:** sigue sin
haber alertas ni `action groups` configurados — un 503 o un error 5xx en
producción no notifica a nadie automáticamente todavía.

**Evidencia:** `infra/main.bicep:132` (`Microsoft.OperationalInsights/workspaces`)
y `:178` (`Microsoft.Insights/components`); `Program.cs:192`
(`UseAzureMonitor`, activo solo si hay cadena de conexión); paquete
`Azure.Monitor.OpenTelemetry.AspNetCore 1.6.0`. El Bicep no declara
`Microsoft.Insights/metricAlerts`, `scheduledQueryRules` ni
`actionGroups`; `docs/sprint-01-hardening-cierre-20261129.md` §2 (fila
"Alertas").

**Estado:** Cumple con justificación.

## 32. ¿Se realiza el manejo de JWT mediante Redis o similar?

**Respuesta:** El JWT en sí es *stateless* (HS256, firmado, sin estado en
Redis), pero su **revocación** sí se maneja con Redis: la denylist de
sesión (`sid` revocado) vive en Redis para un rechazo rápido, con MongoDB
como respaldo autoritativo si Redis no está disponible (fail-closed, nunca
fail-open).

**Evidencia:** firma con `SecurityAlgorithms.HmacSha256` (paquetes
`Microsoft.AspNetCore.Authentication.JwtBearer` y
`Microsoft.IdentityModel.JsonWebTokens`); `RedisSessionDenylist.cs`;
`SessionAccessValidator.cs`; README §"Seguridad de sesión";
`docs/sprint-01-hardening-cierre-20261129.md` §1.

**Estado:** Cumple.

## 33. De los siguientes elementos, ¿cuáles se implementaron: Caching, Rate limiting, Middleware, Pagination, Indexing, JSON serializers, Payload compression?

**Respuesta:** **Los 7:**

| Elemento | Implementación | Evidencia |
|---|---|---|
| Caching | Output cache Redis + denylist | Pregunta 20 |
| Rate limiting | 8 políticas distribuidas por Redis (`auth-login`, `auth-refresh`, `auth-register`, `auth-confirm-email`, `auth-confirm-email-resend`, `auth-password-reset-request`, `auth-password-reset-confirm` y `verification-document-upload`) más límites por servicio con `IDistributedRateLimiter` | `Program.cs:531-720`; 10 usos de `[EnableRateLimiting]` |
| Middleware | `UseExceptionHandler` (`GlobalExceptionHandler`), `UseStatusCodePages`, `UseForwardedHeaders`, `StrictTransportSecurityMiddleware`, `UseHttpsRedirection`, `UseRateLimiter`, autenticación/autorización, cabeceras de seguridad, `UseResponseCompression` + `UseOutputCache` condicionales (`UseWhen`, solo GET a rutas públicas cacheables), `SwaggerAccessMiddleware` | `src/UniHome.Api/Program.cs:982-1093` |
| Pagination | `pageSize`/`page` con `X-Total-Count` en `AdminCuentasController`, `AdminUniversitiesController`, `AdminVerificationController`, `ExplorationController` y `FavoritesController`; cursor en visitas y mensajes de chat | Esos controladores; `VisitasController.cs`, `ChatController.cs` |
| Indexing | Índices por migración versionada (únicos, TTL, compuestos) | Pregunta 25 |
| JSON serializers | `System.Text.Json`, contratos `record` consistentes; ningún `.csproj` referencia Newtonsoft | Convención de todo el proyecto |
| Payload compression | Brotli + Gzip (`AddResponseCompression`), solo en las rutas públicas cacheables (mitigación de BREACH) | `src/UniHome.Api/Program.cs:170-176`, `:1033-1040` |

**Estado:** Cumple.

## 34. ¿Se tiene manejo de versionamiento (en código y/o en la API)?

**Respuesta:** Sí, en ambos sentidos:

- **Código:** versión SemVer `1.11.0` en `Directory.Build.props`
  (`<Version>`) y tags en git (`v1.6.0`, `v1.7.0`, `v1.8.0`, `v1.9.0`,
  `v1.10.0`, `v1.11.0`).
- **API:** prefijo `/api/v1/*` (versionamiento por URI), documento OpenAPI
  versionado, y cabecera `X-UniHome-Version` que reporta la versión
  realmente desplegada en cada respuesta (incluida en `/health/live`).

**Evidencia:** `Directory.Build.props` (`<Version>1.11.0</Version>`); `git
tag -l`; `src/UniHome.Api/Program.cs:923` (`X-UniHome-Version`); producción
responde `x-unihome-version: 1.11.0` (2026-12-04).

**Observación v1.12:** los PR #95 y #99 se desplegaron sin subir la
versión, así que `1.11.0` hoy identifica tres imágenes distintas
(`0c3afd9`, `c6382ff`, `f3940d7`). El tag de imagen por SHA sí las
distingue en ACR, pero la cabecera no.

**Estado:** Cumple.

---

## Inventario de 80 endpoints y cobertura de pruebas

Ver `docs/matriz-pruebas-endpoints.md` para la tabla por operación
(módulo/operación/unitarias/integración/seguridad dedicada/spec). Resumen
v1.12 (verificado desde el código de `f3940d7`):

- **80 operaciones de negocio** en 15 módulos (M01–M15) + 6 auxiliares de
  Swagger fuera del catálogo (pregunta 10).
- **80/80** con prueba de integración (y las 6 de Swagger también);
  **79/80** con prueba unitaria (`GET /fotos/{photoRef}` es la excepción de
  arquitectura).
- **64/80** con alguna prueba de seguridad dedicada en integración
  (incluye 36 de las 52 con prueba negativa `401`/`403`/`429`); 16 sin prueba
  negativa (7 públicas por diseño y 9 autenticadas; detalle en la pregunta 17).
- **80/80** con spec en `specs/<módulo>/*.md`, verificado por
  `SpecsCoverageTests` y por el cruce ruta↔archivo de esta revisión.
- Cobertura dinámica real, no solo por diseño: en el run `47233144396`
  (`0c3afd9`) ZAP visitó **80/80** operaciones y RESTler intentó **80/80**.
  No se han vuelto a ejecutar sobre `f3940d7`.

## Resultados de seguridad (CodeQL, Semgrep, SonarCloud, Gitleaks, Dockle, ZAP, RESTler, OWASP API Top 10)

Resumen consolidado en la pregunta 5. Detalle de las dos herramientas
dinámicas, ejecutadas por `workflow_dispatch` en el run `47233144396`
(nunca contra producción — ver nota de alcance abajo). **Vigencia:** esos
resultados son de `0c3afd9`; los PR #95 y #99 cambiaron código de la API
(`AuthController`, `UnitPhotosController`, validadores de fotos y
documentos, `StartConversationService`, `ConfirmEmailService`) y ninguno de
los dos jobs corrió después (`skipped` en `47404272389`). Hay que
re-ejecutarlos para que apliquen al código desplegado.

### DAST (OWASP ZAP 2.17.0) — run `47233144396`, commit `0c3afd9`

- **Estado: WARN.** Cobertura **80/80** operaciones documentadas visitadas,
  0 rutas faltantes; `/health/live` y `/health/ready` en `200 Healthy`.
- 0 Critical, 0 High, **1 Medium** (2 instancias), 2 Informational (6
  instancias) — mismo resultado que en la corrida anterior (`46580999014`,
  69 operaciones).

| Severidad | Hallazgo | Evidencia | Decisión |
|---|---|---|---|
| **Medium** | CSP `style-src 'self' 'unsafe-inline'` en `/swagger/index.html` y `/swagger/login` | `src/UniHome.Api/Program.cs:927-928`; ya identificado el 2026-11-29 (`docs/sprint-01-hardening-cierre-20261129.md`), sigue sin corregirse | **Riesgo aceptado** — ver justificación abajo |
| Informational | "Sensitive Information in URL": el correo va en `?buscar=` de `GET /admin/cuentas` | `http://.../admin/cuentas?buscar=dast.d.4d62c2d6...@uni.edu` | Documentado con justificación abajo |
| Informational (5) | "Session Management Response Identified": detecta las cookies `__Host-unihome-swagger`/`__Host-unihome-antiforgery` | Comportamiento esperado | Documentado con justificación abajo |

**Medium — CSP `unsafe-inline` en Swagger — riesgo aceptado (decisión de la
responsable del proyecto, 2026-12-01):** Swagger UI inyecta `<style>` inline
al renderizar; una CSP estricta sin `'unsafe-inline'` rompería su
visualización. El riesgo real está acotado porque `/swagger/*` nunca es
público: exige sesión autenticada y pertenencia a `Admin__AccountIds` o
`DocumentationAccess__AccountIds` (`401`/`403` en cualquier otro caso),
protegido además por CSRF, cookie `__Host-` (`HttpOnly`, `Secure`,
`SameSite=Strict`, 15 minutos) y `RequireHttps`. **Mejora futura propuesta,
no aplicada en este bloque:** sustituir `'unsafe-inline'` por los hashes
`'sha256-...'` de los `<style>` fijos que emite la versión empaquetada de
Swagger UI (son estáticos por versión y se pueden precalcular), lo que
eliminaría la necesidad de `unsafe-inline` sin tocar nonces por petición.

**Informational — correo en `?buscar=` — justificación:** es un parámetro de
búsqueda de un endpoint administrativo (`GET /admin/cuentas?buscar=`), no
una fuga involuntaria: el administrador que lo escribe ya conoce ese correo,
la ruta exige sesión + policy `Admin`, y viaja siempre por HTTPS. Cambiarlo a
un cuerpo `POST` rompería el idioma REST de un listado paginado sin reducir
el riesgo real (el admin autenticado sigue viendo el correo en la UI). Se
documenta, no se corrige.

**Informational — cookies de sesión detectadas — justificación:** es el
comportamiento correcto y esperado: ZAP solo confirma que `/swagger/login` y
`/swagger/index.html` emiten las cookies `__Host-unihome-swagger`/
`__Host-unihome-antiforgery`, ambas con el prefijo `__Host-` (que ya exige
`Secure`, `Path=/` y prohíbe `Domain`, el *hardening* más estricto que ofrece
el estándar de cookies). No es un hallazgo a corregir.

**Alcance declarado del DAST (sin excepción):** API efímera en loopback,
MongoDB efímero, SMTP de captura local; nunca Atlas, Cloudinary ni Azure
reales; solo baseline pasivo, nunca Active/Full Scan.

### RESTler Fuzzing (v9.3.1) — run `47233144396`, commit `0c3afd9`

**Estado: WARN** (no ERROR, no FAIL):

- Compile, Test Main, Test Logout, Test Delete y Fuzz-lean: **todos
  `success` (exit 0)**. `logout` y `DELETE /cuentas/mi-cuenta` siguen
  aislados en pasadas separadas para no invalidar el token compartido.
- Cobertura: **80/80** operaciones intentadas.
- **5799** solicitudes observadas en **142** secuencias RESTler.
- **47/80** operaciones obtuvieron al menos una respuesta 2xx; **33/80**
  fueron intentadas sin obtener 2xx (`400`/`403`/`404`/`429`, o sin
  respuesta registrada en la secuencia, y `503` en los 2 endpoints de IA) —
  esperado en un *smoke/fuzz-lean* con combinaciones acotadas
  (`max_combinations=2..3`, `max_sequence_length=10`): RESTler genera
  valores que no siempre satisfacen una precondición de negocio (por
  ejemplo, un `unitId` que no es de la cuenta sintética, `403`; o un periodo
  de renta inexistente, `400`). Ninguna es un hallazgo de seguridad; la
  lista completa está en el artefacto `restler-fuzzing-results/restler-summary.md`.
- **Errores HTTP:** 1 código `5xx` en total, **0 inesperados**.
- **Bugs y checkers:** 11 ocurrencias en `bug_buckets.txt`, todas
  atribuibles a los `503` esperados del asistente de IA (en CI no hay clave
  de Gemini y el endpoint responde `503` por diseño); el reporte las
  conserva visibles, no las marca como PASS. PR #93 (`0c3afd9`) agregó esa
  clasificación a `tools/ci/restler/restler_report.py`.

**Conclusión de RESTler:** sin hallazgos Medium o superiores y sin `5xx`
inesperados sobre 5799 solicitudes.

**Historial:** la primera corrida de la auditoría anterior (run
`46580999014`, commit `f3c9435`) terminó en ERROR con 0 operaciones
intentadas porque la fixture de CI no elevaba
`Auth__RateLimit__RegisterPermitLimit` y el 6º registro sintético recibía
`429` — evidencia de que el rate limit funcionaba, no una vulnerabilidad. Se
corrigió en PR #83 (`0e83ea8`); la corrida siguiente (`46588738711`) dio
69/69 intentadas, 44/69 con 2xx, 0 `5xx` y 0 *bug buckets*.

## Evidencias de producción y cadena de suministro (2026-12-04)

Esta sección distingue **evidencia histórica acreditada** de **comprobaciones
actuales**. No se realizó otro despliegue al redactarla; los datos de
producción se contrastaron con los artefactos del run `47404272389`
descargados en esta sesión (`azure-cd-evidence`, `trivy-container-scan`,
`test-results`) y con `docs/azure-infraestructura.md`.

### Paquete A (PR #95)

- PR #95 MERGED; commit `c6382ffa64c9d1cfe9c56a966361bbed52b11141`.
- CI de `main`: run `47300076470` (`success`).
- CodeQL de `main`: run `47300076417` (`success`).
- CD: run `47303943180` (`success`), primera imagen con
  `aspnet:10.0.15` + `apt-get upgrade`.

### Paquete B (PR #99)

- PR #99 MERGED; commit productivo `f3940d7d0ea8fe5370e1089ef205df3f8037c25f`.
- CI final del PR: run `47398267642` (`success`, head `ec91537`).
- CI de `main`: run `47401729239` (`success`, head `f3940d7`).
- CodeQL de `main`: run `47401729189` (`success`).
- CD definitivo: run `47404272389` (`success`), revisión
  `unihome-api--sha-47404272389-1`.

### Producción acreditada

| Dato | Valor |
|---|---|
| Commit | `f3940d7d0ea8fe5370e1089ef205df3f8037c25f` |
| Resource group | `rg-unihome-dev` |
| Container App | `unihome-api` |
| ACR | `acrunihomedev` |
| Región | East US |
| Revisión | `unihome-api--sha-47404272389-1` |
| Estado | `Healthy`; `/health/live` y `/health/ready` en 200 |
| Réplicas | 1 (`min=1`, `max=1`); sin alta disponibilidad real |
| CPU / memoria | 0.25 vCPU / 0.5 GiB; perfil Consumption |
| Versión reportada | `1.11.0` |
| IaC | Bicep (`infra/main.bicep`); Terraform no implementado |
| Observabilidad | Application Insights + OpenTelemetry + Log Analytics |
| Alertas | Sin `metricAlerts`/`actionGroups` acreditados en el resource group consultado |
| Redundancia | No implementada (una réplica, sin zona redundante) |

**Digest productivo:** `sha256:5fcdc8ce1083da1f184a5bafc4b9b725483966c8185002f849a70511ae636089`.
**OCI config digest:** `sha256:80d275f0ed1d9b092ff141cc46ff392c545eb6194e9f89aa4d77e64eca413c13`.
**OCI manifest digest:** `sha256:5594f6690956af6540af8351f6263f2b28de35f578e6abed1d3de962b64a0a64`.
**SHA-256 del TAR:** `752f4ff9663d4b284fa7c8e84434260a7256116ce0a92a57ee522199706a2c02`.

**SBOM:** CycloneDX **1.7**, **223 componentes**, SHA-256
`23c3e80ded3201d91a15b89e1c074e3f32156fe183726ccb7e61565380fc156a`.
**Trivy productivo:** CRITICAL **0**, HIGH **0**, MEDIUM **84**, LOW **12**.
Los 84 MEDIUM y 12 LOW se conservan; no se ocultan ni se reclasifican.

**Antecedente histórico de las 5 HIGH:** el reporte de la v1.11 (run
`47233144396`, imagen `aspnet:10.0.14`) registró 5 hallazgos HIGH y 4 CVE
únicas: CVE-2026-114146, CVE-2026-114147 y CVE-2026-114149 en el runtime
ASP.NET Core 10.0.14 (3 hallazgos) y CVE-2026-109518 en `apt` y
`libapt-pkg6.0t64` (2 hallazgos del mismo CVE). Ese es un **antecedente**;
no es el estado vigente. El estado vigente es 0 CRITICAL / 0 HIGH en
`f3940d7`, con el escaneo del run `47404272389`. El reporte histórico del
run `47233144396` no se reconstruyó fila por fila en esta sesión: se conserva
la cifra y la relación 5/4 documentada, y se marca la limitación.

## Arquitectura y infraestructura

**Clean Architecture:** `Domain` sin dependencias externas, `Application`
solo depende de `Domain`, `Infrastructure` depende de `Application`/
`Domain`, `Api` compone ambas — verificado por
`tests/UniHome.UnitTests/Architecture/ArchitectureTests.cs` en cada build.

**Container Apps:** `unihome-api` en `cae-unihome-dev` (`rg-unihome-dev`,
East US), *ingress* administrado como balanceador L7, TLS forzado, 1 réplica
(`min=1`/`max=1`), identidad administrada para el *pull* del ACR (sin
usuario admin, corregido en Bloque 3). Detalle completo:
`docs/azure-infraestructura.md`.

**MongoDB Atlas:** base de datos externa (no vive en `rg-unihome-dev`), con
*schema guards* que fallan cerrado (`503`) si una colección/índice esperado
no existe, verificados en modo lectura al arrancar — nunca `CreateIndex`/
`EnsureCollection` ad hoc desde la API.

**Redis (Upstash):** denylist de sesión, rate limiting distribuido, output
cache público — obligatorio fuera de `Development`.

**Application Insights:** agregado el 2026-11-30 (Bloque 4) sobre el
`log-unihome-dev` existente, vía OpenTelemetry; sin alertas/`action groups`
todavía.

**Bicep (`infra/main.bicep`):** documenta el estado real del grupo de
recursos; no se aplicó nunca de punta a punta con `az deployment group
create` (ver pregunta 27).

## Migraciones versionadas y su ledger

14 migraciones versionadas (`UniHome.MongoMigrator`), cada módulo que crea
colecciones nuevas pasa por una migración propia, nunca por `CreateIndex`/
`EnsureCollection` ad hoc:

| Migración | Colecciones | Módulo |
|---|---|---|
| `M01-001`/`M01-002` | `cuentas`, `sesiones_refresh` | Identidad |
| `M03-001` | `universidades` | Universidades |
| `M05-001` | `propiedades`, `unidades`, `aceptaciones_terminos` | Propiedades/unidades |
| `M06-001` | `expedientes_verificacion`, `documentos_verificacion`, `eventos_expediente` | Verificación |
| `M07-001` | `favoritos` | Favoritos |
| `M08-001` | `conversaciones`, `mensajes` | Chat |
| `M09-001` | `vinculos_ocupacion`, `invitaciones_unidad` | Ocupación |
| `M10-001` | `rentas_periodo`, `pagos_informativos` | Renta |
| `M11-001` | `reparaciones` | Reparaciones |
| `M12-001` | `notificaciones` | Notificaciones |
| `M13-001` | `bitacora_admin` | Auditoría administrativa (Bloque 4) |
| `M14-001` | `dispositivos_push` | Dispositivos / notificaciones push |
| `M15-001` | `horarios_visita`, `visitas` | Visitas |

El ledger (`migraciones`) registra versión y checksum; la promoción a un
entorno real (`unihome_verificacion`) exige `--approval-ref`, credencial
exclusiva y preflight de solo lectura (`audit`/`plan`/`verify`) antes de
cualquier escritura — ver `Memoria.md` incidentes 3 y 8, y
`.claude/skills/promocion-migracion/SKILL.md`. Ninguna migración se promovió
ni se escribió en Atlas al redactar este documento.

## Uso de IA

Ver pregunta 11 y `docs/ia-desarrollo.md` completo: 2 agentes (Claude Code +
Claude en Chrome), 4 skills del proyecto, candados `deny` en
`.claude/settings.local.json` (no versionado) que impiden merges de PR, push
a `main`, operaciones destructivas de git y cambios a la Container App de
producción sin confirmación explícita caso por caso. Coautoría visible en
`git log`: 37 commits con `Co-Authored-By` de Claude (24 `Claude Sonnet 5`,
13 `Claude Opus 5.5`).
`Memoria.md` como memoria institucional de incidentes reales.

## Incidentes con lo aprendido

Los 11 incidentes de `Memoria.md` (resumen; detalle completo en ese
documento): credencial compartida migrador/API, el 503 del *schema guard*
(orden de evaluación autenticación vs. infraestructura), el orden de
promoción M11/M12 (número de módulo ≠ orden de despliegue), el falso
positivo de Gitleaks con etiquetas de imagen ACR, la credencial expuesta en
`scratch/` (rotada, residuo en git history documentado), el `az acr
repository delete` que borró también la etiqueta de producción (restaurado
en minutos, candados `deny` agregados después), el orden de inicialización
estática que vació un validador `$jsonSchema`, `PartiallyApplied` en el
despliegue de v1.9.0 (estado de la base, no de la migración objetivo), el
Quality Gate del PR #95 (`curl -L` sin HTTPS y un gate de Semgrep que solo
contaba reglas), los tres Path Traversal (`S8707`) que SonarCloud marcó en
el propio guard de Semgrep, y el cierre del Paquete A con el alcance
verificable del Paquete B.

## Riesgos y pendientes (honesto)

| Riesgo | Detalle | Evidencia | Estado |
|---|---|---|---|
| **Bitácora sin endpoint de lectura** | `bitacora_admin` (M13-001) registra suspender/reactivar/editar/eliminar, pero no existe ningún `GET` administrativo para consultarla todavía | README §"M13: administración de cuentas" ("Sin endpoint de lectura todavía — queda pendiente para un `GET` administrativo futuro") | Pendiente |
| **Inquilinos no expulsados al suspender/eliminar al propietario** | Decisión deliberada, no un olvido: se vencen las invitaciones y se oculta la unidad del contenido público, pero un inquilino con `OccupancyLink` ya activo conserva su vínculo | `SetAccountStatusService.cs:21-23` (comentario explícito); `specs/M13-administracion/put-admin-cuentas-accountId-estado.md` | Cumple con justificación (decisión de producto documentada) |
| **Log de bitácora sin ids en caso de fallo** | Si la escritura a `bitacora_admin` falla, el `LogError` solo incluye el `TraceId`, nunca `ActorAccountId`/`TargetAccountId` (corregido así a propósito tras 2 alertas *high-severity* de CodeQL por "Clear text storage of sensitive information") | Commit `396f352`; `MongoAdminAuditRepository.cs:48-51` | Cumple con justificación (es una mejora de seguridad, no un defecto; el `TraceId` permite cruzar con Application Insights) |
| **Umbrales de rate limit provisionales** | Las 8 políticas (incluida la nueva `auth-register`, 5/60s) siguen sin aprobación formal de producto/seguridad sobre sus valores exactos | README §"Configuración de seguridad"; `.claude/skills/revision-seguridad/SKILL.md` Paso 4 | Pendiente |
| **`publicNetworkAccess: 'Enabled'` en el ACR** | SKU `Basic` no soporta *private endpoints*; subir a `Premium` es una decisión de costo, no de este Bicep. Mitigación parcial: *pull* productivo solo por identidad administrada | `docs/azure-infraestructura.md` §"Hallazgos de seguridad"; excepción documentada en SonarCloud (`S6329`, `infra/main.bicep`) | Pendiente (mitigado parcialmente) |
| **Vencimiento de créditos el 2026-12-03** | Comunicado directamente por la responsable del proyecto; no hay evidencia de facturación en el repositorio (los créditos estudiantiles pueden cubrir el costo o no, solo la facturación real lo confirma — `docs/azure-cd-preparacion.md`) | Comunicación directa, 2026-12-01 | Pendiente (fuera del control del código) |
| **Admin puede autoeditarse** (no autosuspenderse) | `EditAccountService.EditAsync` no bloquea `callerAccountId == targetAccountId`; a diferencia de `PUT .../estado` (sí bloqueada, `403`), se evaluó y se dejó fuera de alcance del Bloque 4 por no tener un efecto destructivo equivalente | `specs/M13-administracion/put-admin-cuentas-accountId.md` ("Gap menor sin cerrar") | Pendiente |
| ~~**1 sola instancia desplegada**~~ (resuelto el 2026-12-08) | Se escaló a 2/2 réplicas desde el portal de Azure (revisión `unihome-api--0000006`, ambas `Running` y listas) y `infra/main.bicep` se subió a 2/2 | Pregunta 19 | Resuelto |
| **`ci.yml` no aplica `M13-001` en sus fixtures efímeras** | `mongo-db-test`, `dast-zap` y `restler-fuzzing` aplican `M01`–`M12`, `M14` y `M15`, pero no `M13-001` (sigue igual en v1.11); durante esos jobs, cualquier escritura a `bitacora_admin` falla silenciosamente (capturada, sin bloquear la acción administrativa, por diseño) | `.github/workflows/ci.yml` (0 coincidencias de `M13-001`, reverificado en `f3940d7`); `MongoAdminAuditRepository.cs` (catch genérico) | Pendiente (no afecta los códigos HTTP observados en DAST/RESTler del run `47233144396`) |
| **20 `new_violations` en la revisión `f3c9435` (histórico)** | Contradice la convención de "0 avisos nuevos" de sprints anteriores: 5 `BLOCKER` son falso positivo de `S2699` (pruebas con helpers de aserción), 15 son `INFO` de estilo (`CA18xx`, `ASP0015`, `SYSLIB1045`) | SonarCloud API, 2026-12-01T05:13Z; en el PR #95 las condiciones fallidas fueron `S6506` y luego tres `S8707`, corregidos antes del merge | Histórico; el job `SonarCloud SAST (.NET)` pasa en `main` (run `47404272389`). El conteo de `new_violations` no se reverificó en la v1.12 |
| **Mutación con margen estrecho** | 60.34 % sobre un umbral mínimo de 60 % — margen de 0.34 puntos (60.90 % → 60.09 % → 60.34 %); un cambio pequeño sin pruebas puede romper el umbral | Job `Mutation Test (Stryker.NET, manual)`, run `47404272389` | Pendiente |
| ~~**Semgrep no analiza C#**~~ (resuelto en `ci/semgrep-csharp-trivy`) | `Targets scanned: 0`: ninguna de las 48 reglas de `p/security-audit` aplica a los archivos de `src`/`tests`; el job pasa sin aportar análisis real | Job `Semgrep SAST`, run `47233144396` | Resuelto y desplegado (PR #95): `p/csharp` + `p/secrets`, **538/538 archivos C# de `src` analizados, 66 reglas sobre 550 archivos, 0 hallazgos** (run `47404272389`); gate de cobertura y fixtures en `tools/ci/semgrep_guard.py` y `tools/semgrep/` |
| **SBOM y trazabilidad de imagen** | El Paquete B agrega SBOM CycloneDX del mismo tar escaneado, `image-identity.json` (SHA-256/engine ID/config digest/commit/run) y promoción por digest verificado contra ACR. Sigue sin firma cosign/attestation y el SBOM no se adjunta al manifiesto OCI | `.github/workflows/ci.yml:1065-1084`, `tools/ci/supply_chain.py`; run `47404272389` ("Identidad, escaneo y SBOM anotados; checksum generado") | SBOM e identidad: Cumple (validado en CI y desplegado). Firma cosign/attestation: Pendiente |
| ~~**5 High en la imagen de producción**~~ (antecedente histórico, resuelto y desplegado) | Runtime ASP.NET Core 10.0.14 (3 CVE) y `apt` 2.8.3 (1 CVE, 2 paquetes), todas con corrección. El PR #95 subió a `aspnet:10.0.15` y aplicó `apt-get upgrade` | `Dockerfile:16`, `:26`; Trivy en `success` y despliegue en los runs `47303943180` y `47404272389` | Resuelto; no es el estado vigente |
| ~~**Alertas de Dependabot desactivadas**~~ (ya activadas: `GET /dependabot/alerts` responde 200, 0 alertas) | El repositorio no tiene activadas las alertas de seguridad de Dependabot; solo hay PR de versión por `.github/dependabot.yml` | `gh api .../dependabot/alerts` → `403` en v1.11; `200` con 0 alertas en la lectura posterior (2026-12-03) | Resuelto |
| **Swagger habilitado en producción** | `Api__EnableSwagger=true` en el despliegue actual; el valor recomendado fuera de una ventana autorizada es `false`; está protegido (login propio, CSRF, cookie `__Host-`) pero sigue siendo una superficie adicional sin una decisión formal de "dejarlo siempre encendido" | `infra/main.bicep:78`; `docs/sprint-01-hardening-cierre-20261129.md` §2 | Pendiente |
| **ZAP y RESTler no corrieron sobre el código desplegado** (nuevo en v1.12) | Su última corrida es de `0c3afd9`; los PR #95 y #99 cambiaron controladores y validadores. `UNIHOME_ENABLE_ZAP` y `UNIHOME_ENABLE_RESTLER` están en `false` desde 2026-12-04T00:21Z | `gh variable list`; run `47404272389` (`skipped`) | Pendiente (re-ejecutar por `workflow_dispatch`) |
| **`UNIHOME_ENABLE_AZURE_CD` quedó en `true`** (nuevo en v1.12) | Antes se regresaba a `false` tras cada despliegue; desde 2026-12-04T09:09Z sigue en `true`, así que el despliegue depende solo de `inputs.deploy_to_azure` y de la aprobación del environment `azure-dev` | `gh variable list` | Pendiente (decidir si se regresa a `false`) |
| **Drift entre Bicep y configuración real** (nuevo en v1.12) | El código lee `Ai__*` (Gemini) y `Push__*` (Expo), que el Bicep no declara; el Bicep sí conserva `legacyAcrCredential` aunque el *pull* es por identidad | `infra/main.bicep:68-123`; `GeminiGenerativeAiClient.cs:172`; `appsettings.json:12` | Pendiente |
| **Versión sin subir tras los PR #95 y #99** (nuevo en v1.12) | Producción reporta `X-UniHome-Version: 1.11.0` con tres imágenes distintas desde el 2026-12-04 | `Directory.Build.props`; `curl` a `/health/live` | Pendiente |
| **9 operaciones autenticadas sin prueba negativa 401/403/429 dedicada** (corregido en el cierre) | La cifra de 21 del PR #100 incluía 8 operaciones que sí tienen prueba; quedan 9 autenticadas y 8 públicas por diseño. La autorización existe en código, pero no está acreditada por operación | Pregunta 17; `docs/matriz-pruebas-endpoints.md` §3 | Pendiente (cobertura de pruebas, no vulnerabilidad confirmada) |

## Cumplimiento OWASP ASVS Nivel 2

La matriz histórica de 56 requisitos ASVS 4.0.3 tenía identificadores y
descripciones cruzados. Se corrigió contra el texto oficial del tag
`v4.0.3`; el detalle completo, la trazabilidad de las 56 filas, las
correcciones de identificadores y las limitaciones están en
[`docs/auditoria-owasp.md`](auditoria-owasp.md) §2.

**Resultado recalculado:** 41 PASS, 8 PARTIAL, 6 FAIL, 1 N/A; 45.0 puntos
sobre 55 requisitos aplicables = **81.82 %**. El N/A es 14.5.3 (CORS), con
justificación verificable: la API no habilita CORS y el cliente es una app
Android no navegador. El **85.71 %** histórico y el 65 % de la muestra
provisional de 20 controles no se conservan como resultados acreditados.

**Lo que esto no significa:** no es una certificación ASVS L2, no es el
checklist completo (~200 verificaciones) y no convierte el 82 % de DevSecOps
en un porcentaje ASVS. Son métricas distintas y se presentan separadas.

---

## Referencias verificables

- PR #95: <https://github.com/unihome0412/unihome-backend/pull/95>
- PR #99: <https://github.com/unihome0412/unihome-backend/pull/99>
- PR #100: <https://github.com/unihome0412/unihome-backend/pull/100>
- Commit Paquete A: `c6382ffa64c9d1cfe9c56a966361bbed52b11141`
- Commit productivo: `f3940d7d0ea8fe5370e1089ef205df3f8037c25f`
- CI `main` Paquete A: <https://github.com/unihome0412/unihome-backend/actions/runs/47300076470>
- CodeQL Paquete A: <https://github.com/unihome0412/unihome-backend/actions/runs/47300076417>
- CD Paquete A: <https://github.com/unihome0412/unihome-backend/actions/runs/47303943180>
- CI final PR #99: <https://github.com/unihome0412/unihome-backend/actions/runs/47398267642>
- CI `main` Paquete B: <https://github.com/unihome0412/unihome-backend/actions/runs/47401729239>
- CodeQL Paquete B: <https://github.com/unihome0412/unihome-backend/actions/runs/47401729189>
- CD productivo: <https://github.com/unihome0412/unihome-backend/actions/runs/47404272389>
- Run histórico DAST/RESTler: <https://github.com/unihome0412/unihome-backend/actions/runs/47233144396>
- Artefactos del run productivo: <https://github.com/unihome0412/unihome-backend/actions/runs/47404272389/artifacts>
- Auditoría OWASP API/ASVS: [`docs/auditoria-owasp.md`](auditoria-owasp.md)
- Matriz de pruebas: [`docs/matriz-pruebas-endpoints.md`](matriz-pruebas-endpoints.md)

---

*(Este documento se actualiza en el mismo PR cuando cambie algo que describe,
no después — misma convención que `docs/ia-desarrollo.md`.)*
