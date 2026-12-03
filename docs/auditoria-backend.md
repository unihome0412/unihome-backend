# Auditoría de evaluación v2 — Sección Backend

**Fecha de esta auditoría:** 2026-12-01 (evaluación de la materia: 2026-12-02).
**Commit auditado:** `main`@`f3c9435922569475c4fd6bf2496e2ff2b1efacf3` (incluye
el cierre definitivo del Sprint 1 / Bloque 4 de seguridad, PR #80) para los
runs de DAST/RESTler y las cifras de pruebas citadas abajo. La rama
`docs/auditoria-backend` se actualizó después contra `main`@`2434c05`
(PR #83, que agregó de forma independiente el mismo fix de
`Auth__RateLimit__RegisterPermitLimit` en `restler-fuzzing` — convergencia
confirmada, sin cambios de app; las cifras de pruebas unitarias/integración
se reverificaron contra `2434c05` y no cambiaron: 1188/1188 unitarias,
433/450 integración).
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

## 1. ¿Cuál es el nombre de la nube que se usa en el proyecto?

**Respuesta:** Microsoft Azure, grupo de recursos `rg-unihome-dev` (East US).

**Evidencia:** `docs/azure-infraestructura.md` §"Inventario real" (`az
resource list --resource-group rg-unihome-dev`, 2026-11-27/30); `infra/main.bicep`.

**Estado:** Cumple.

## 2. ¿Se despliega el proyecto en la nube?

**Respuesta:** Sí. Azure Container Apps (`unihome-api`, entorno
`cae-unihome-dev`), revisión activa `unihome-api--v1110-20261203` sirviendo
el 100 % del tráfico a la fecha del último despliegue verificado (v1.11.0,
2026-12-03), identidad administrada para el *pull* del ACR.

**Evidencia:** `docs/azure-infraestructura.md`; `docs/despliegue-v1.11.0.md`
(verificación HTTP post-despliegue con `/health/live`/`/health/ready` en
`200`, `X-UniHome-Version: 1.11.0`); `docs/despliegue-v1.10.0.md`; `Memoria.md` incidente 8 (despliegue de
v1.9.0 y Application Insights).

**Estado:** Cumple.

## 3. ¿Existen servicios externos que procesan o almacenan información del proyecto fuera de la nube principal? ¿Cuáles son?

**Respuesta:** Sí, cuatro:

| Servicio | Qué guarda/procesa | Evidencia |
|---|---|---|
| MongoDB Atlas | Base de datos principal (todas las colecciones operativas) | `docs/azure-infraestructura.md` (Atlas no está en `rg-unihome-dev`, es SaaS externo); `MongoDb__ConnectionString` |
| Upstash Redis | Denylist de sesión, rate limiting distribuido, output cache público | README §"Configuración de seguridad"; `Redis__RestUrl`/`Redis__RestToken` |
| Cloudinary (plan Free) | Binario de fotos de unidades/reparaciones, con proxy autenticado propio (nunca se entrega su URL al cliente) | `docs/azure-infraestructura.md` §"CDN de imágenes"; `docs/dec-04-cloudinary.md` |
| SMTP (proveedor configurable, no fijado en código) | Envío de correos de confirmación/recuperación | README §"Configuración de seguridad"; `Smtp__Host`/`Smtp__Port` son configuración de despliegue, no están atados a un proveedor específico en el código |

**Estado:** Cumple con justificación (el proveedor SMTP real no se documenta
en el repositorio por diseño — es configuración de despliegue, no código).

## 4. ¿Qué porcentaje de seguridad tiene el proyecto de acuerdo con las mejores prácticas de DevSecOps?

**Respuesta:** **85.7 %**, calculado contra una muestra representativa de 56
requisitos de **OWASP ASVS 4.0.3 Nivel 2** aplicables a una API REST (11 de
los 14 capítulos del estándar; se excluyen los capítulos sin aplicación
directa a un backend API: V6 criptografía de alto nivel ya cubierta dentro de
V8/V9, V10 código malicioso como proceso de revisión ya cubierto por SAST,
V11 lógica de negocio ya cubierta por las specs operación por operación). No
es el checklist completo de ASVS (~200 verificaciones); es una muestra
deliberada de los puntos más relevantes para esta API. Ver la tabla completa
en la sección **"Cumplimiento OWASP ASVS Nivel 2"** más abajo, con 44
cumplidos, 8 parciales y 4 no cumplidos.

**Estado:** Cumple con justificación (no es 100 % — ver tabla con los
requisitos específicos que no se cumplen).

## 5. Controles de seguridad implementados (SAST, DAST, gestión de secretos, validación de entradas) y cuáles faltan según OWASP

**Implementados:**

| Categoría | Herramienta | Evidencia |
|---|---|---|
| SAST | CodeQL (workflow propio `.github/workflows/codeql.yml` + GitHub Advanced Security *Default setup*, "CodeQL ×2") | `gh api repos/unihome0412/unihome-backend/code-scanning/alerts` → `[]` (0 alertas abiertas hoy, 2026-12-01); corrigidas 2 *high-severity* en commit `396f352` |
| SAST | Semgrep (`p/security-audit`) | Job `Semgrep SAST`, run `46580999014`: "Ran 48 rules... 0 findings" |
| SAST + calidad | SonarCloud (.NET + Python) | Quality Gate `OK` (API pública de SonarCloud, 2026-12-01T05:13Z, revisión `f3c9435`); `new_coverage=90.4 %` (umbral >80 %); `new_security_hotspots=0`; **pero 20 `new_violations`** (5 `BLOCKER` de falso positivo `S2699` — "Add at least one assertion" en pruebas que sí aseveran pero vía helpers propios, no `Assert` directo — y 15 `INFO` de estilo `CA18xx`/`ASP0015`/`SYSLIB1045`) — contradice la convención de "0 avisos nuevos" documentada en sprints anteriores, ver sección de riesgos |
| Gestión de secretos | Gitleaks (historial completo, 8.30.1 fijado por checksum) | Job `Gitleaks`, run `46580999014`: "no leaks found"; `.gitleaks.toml`/`.gitleaksignore` con *allowlist* acotado por regla+patrón+ruta (`Memoria.md` incidentes 4 y 5) |
| Gestión de secretos | User Secrets / variables de entorno de Container Apps, nunca en el repo | `Memoria.md` incidente 5 (única vez que falló: credencial en `scratch/`, rotada y `scratch/` en `.gitignore` desde entonces) |
| Dependencias vulnerables (SCA) | `dotnet list package --vulnerable` (bloquea High/Critical) | Job `Dependencias vulnerables`, run `46580999014`: "Sin vulnerabilidades High/Critical" |
| Contenedor | Dockle (lint de imagen) | Job `Docker Container Lint`, run `46580999014`: éxito |
| DAST | OWASP ZAP baseline pasivo | Job `dast-zap`, run `46580999014`: WARN, ver sección dedicada abajo |
| Fuzzing de API | RESTler | Job `restler-fuzzing`, ver sección dedicada abajo |
| Mutación | Stryker.NET | Job `Mutation Test`, run `46580999014`: **60.90 %** (umbral mínimo 60 %, margen estrecho) |
| Validación de entradas | DTOs `record` explícitos (nunca *bind* directo a entidad de dominio), validación en `Application`/`Domain` | Convención de todo el proyecto, `.claude/skills/revision-seguridad/SKILL.md` Paso 2.3 |
| Cabeceras de seguridad | HSTS, CSP, `X-Content-Type-Options`, `X-Frame-Options` | `src/UniHome.Api/Program.cs:907-913`; confirmado por ZAP en este run |
| Rate limiting | Distribuido por Redis, 8 políticas (`Login`, `Refresh`, `ConfirmEmail`, `Resend`, `PasswordResetRequest`, `PasswordResetConfirm`, `DocumentUpload`, `Register`) | README §"Configuración de seguridad" |

**Faltantes según OWASP (honesto, sin inventar que se resolvieron):**

- **OWASP ASVS V2.1.1** (contraseña mínima de 12 caracteres): el proyecto
  exige 8 (`RegisterAccountService.cs:13`, `MinPasswordLength = 8`).
- **OWASP ASVS V4.3.1** (segundo factor o paso adicional en interfaces
  administrativas): no hay MFA; `/admin/*` solo depende de la allowlist
  `Admin__AccountIds`.
- **OWASP ASVS V12.2.1** (análisis antimalware de archivos subidos): las
  fotos/documentos solo se validan por firma de archivo y tamaño
  (`UnitPhotoValidator`), sin *sandboxing* ni antivirus.
- **OWASP API Top 10 — API6 (asignación masiva/exposición excesiva de
  datos) y API9 (gestión de inventario)** no tienen una revisión dedicada
  documentada aparte del catálogo OpenAPI versionado; se mitigan de forma
  indirecta (contratos `record` explícitos, specs por operación) pero no hay
  una checklist API6/API9 dedicada como sí existe para API1/API2/API5 (ver
  `.claude/skills/revision-seguridad/SKILL.md`).
- **DAST activo (Active Scan) y pruebas de penetración manuales:** el ZAP de
  CI solo corre en modo *baseline pasivo* (`dast-zap` lo declara
  explícitamente: "no se ejecuta Active Scan ni Full Scan"); no hay un
  pentest externo ni un *bug bounty*.
- **Key Vault / HSM para secretos:** los 15+ secretos viven como secretos
  nativos de Container Apps, no en Azure Key Vault (`docs/sprint-01-hardening-cierre-20261129.md`
  §2, fila "Secretos").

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
- Una sola réplica en producción (`minReplicas=1`, `maxReplicas=1`), sin
  alta disponibilidad real ni zona redundante (`zoneRedundant: false`).
- Sin pentest externo recurrente, sin *bug bounty*, sin certificación
  (PCI-DSS, SOC2, ISO 27001).
- Sin alertas/`action groups` configurados en Azure Monitor
  (`docs/sprint-01-hardening-cierre-20261129.md` §2).
- DAST solo pasivo, nunca activo, en CI.

Lo que sí está al nivel esperado de un backend serio (no fintech, pero
cuidado): Clean Architecture con capas verificadas por prueba, fail-closed
en guards de esquema e identidad, hashing PBKDF2 de contraseñas, tokens
opacos con hash SHA-256, revocación de sesión real, cifrado AES-256-GCM de
documentos de verificación, CI con SAST/DAST/SCA/Gitleaks/mutación en cada
PR sensible, y una bitácora de auditoría administrativa (M13-001).

**Estado:** Pendiente (gap real y reconocido, no se corrige en este bloque).

## 7. ¿Existen vulnerabilidades críticas en la aplicación según las mejores prácticas de DevSecOps? ¿Cuáles son?

**Respuesta:** No, ninguna **Critical** o **High** abierta hoy en las
herramientas que las detectarían:

- CodeQL: 0 alertas abiertas (`gh api .../code-scanning/alerts` → `[]`).
- Dependencias: 0 High/Critical (`dependency-scan`, run `46580999014`).
- SonarCloud: `new_security_rating` y `new_reliability_rating` en `OK`
  (condición del Quality Gate, umbral de rating "A").
- ZAP: 0 Critical/High (ver tabla en la pregunta de DAST más abajo); 1
  Medium (CSP, aceptado con justificación, ver sección de riesgos).
- Gitleaks: 0 hallazgos en el historial completo.

**Único hallazgo histórico Critical real:** la credencial de MongoDB Atlas
expuesta en texto plano en `scratch/update_passwords.py` (commit `0d7ba2a`),
ya **rotada** (inválida) y eliminada del árbol de trabajo en PR #64. Sigue
siendo recuperable en el historial de git (no se reescribió el historial) —
riesgo residual documentado, no oculto, en `Memoria.md` incidente 5.

**Estado:** Cumple con justificación (0 vulnerabilidades críticas abiertas
hoy; 1 histórica, ya mitigada por rotación, con residuo documentado en git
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
*passed*) y Hardening Report.

**Evidencia:** `.github/workflows/ci.yml` (2754 líneas); jobs listados arriba,
todos verificados en vivo en los runs `46580999014`/`46588738711` de esta
misma sesión.

**Estado:** Cumple.

## 9. ¿Qué herramientas de mejores prácticas de DevSecOps se usan en Despliegue Continuo (CD)?

**Respuesta:** El job `deploy-azure` de `ci.yml`: autenticación **OIDC
federada** contra Azure (sin credenciales estáticas de larga vida,
`azure-oidc-preflight.yml` verifica el *preflight* de esa federación),
`environment: azure-dev` (aprobación humana requerida en GitHub), gate
explícito de variables (`UNIHOME_ENABLE_AZURE_CD=true` **y**
`inputs.deploy_to_azure=true`, ambas condiciones a la vez), imagen con *pull*
por identidad administrada (sin usuario admin del ACR, cerrado en Bloque 3),
y verificación de salud post-despliegue antes de considerar el despliegue
exitoso (ver `.claude/skills/despliegue-azure/SKILL.md`). Hoy
`UNIHOME_ENABLE_AZURE_CD=false`: el pipeline de CD existe y está probado,
pero el despliegue real a producción sigue siendo manual
(`az containerapp update`, documentado en `Memoria.md` y los
`docs/sprint-0X-cierre.md`), con rollback preparado pero no automatizado.

**Evidencia:** `.github/workflows/ci.yml:2395-2424`; `gh api
repos/.../actions/variables` (confirmado `UNIHOME_ENABLE_AZURE_CD=false` el
2026-12-01).

**Estado:** Cumple con justificación (el mecanismo de CD está implementado y
probado; el despliegue real a producción sigue siendo manual por decisión
explícita de control).

## 10. ¿Cuántos endpoints contiene el proyecto? Enlista los que no se crearon con al menos una especificación (spec)

**Respuesta:** **69 operaciones** en el catálogo OpenAPI real
(`/openapi/v1.json`). **Ninguna** quedó sin spec: hay exactamente 69 archivos
en `specs/<módulo>/*.md` (uno por operación, verificado con
`find specs -name "*.md" ! -name README.md | wc -l` → `69`), y
`tests/UniHome.IntegrationTests/SpecsCoverageTests.cs` falla en CI si alguna
operación del documento OpenAPI real no tiene su spec esperado — es un
*gate*, no una convención de buena fe.

**Evidencia:** `docs/matriz-pruebas-endpoints.md`;
`tests/UniHome.IntegrationTests/OpenApiTests.cs::OpenApi_DebeExponerLas69OperacionesDelCatalogoVigente`;
`SpecsCoverageTests.cs`.

**Estado:** Cumple.

## 11. ¿Cuál es el número de agentes de IA usados en el proyecto?

**Respuesta:** **2**: Claude Code (terminal, agente principal — escribe
código/pruebas/docs, corre `dotnet build/format/test`, crea ramas, hace
commits, abre PR con `gh pr create`, nunca mergea ni hace push a `main`) y
Claude en Chrome (automatización de navegador para Sprint Planning, portal de
Azure, MongoDB Atlas y GitHub — nunca contra el panel de administración de
UniHome en producción). Ningún MCP de terceros contra el repositorio o la
infraestructura productiva (ver pregunta de MCP más abajo).

**Evidencia:** `docs/ia-desarrollo.md` completo.

**Estado:** Cumple.

## 12. ¿Cuál es el número de Skills usados en el proyecto?

**Respuesta:** **4**: `nuevo-endpoint`, `promocion-migracion`,
`despliegue-azure`, `revision-seguridad`.

**Evidencia:** `.claude/skills/` (4 subdirectorios, cada uno con su
`SKILL.md`); tabla resumen en `docs/ia-desarrollo.md`.

**Estado:** Cumple.

## 13. ¿Se utilizó un archivo Memoria.md o similar para almacenar el aprendizaje durante el desarrollo?

**Respuesta:** Sí. `Memoria.md` documenta **8 incidentes reales** con causa
raíz, resolución y aprendizaje, cada uno con evidencia verificable (commit,
PR o sección de `docs/sprint-0X-cierre.md`): credencial compartida
migrador/API, el 503 del *schema guard*, el orden de promoción M11/M12, el
falso positivo de Gitleaks con tags de ACR, la credencial expuesta en
`scratch/`, el `az acr repository delete` que borró la etiqueta de
producción, el orden de inicialización estática que vació un validador, y
`PartiallyApplied` en el despliegue de v1.9.0.

**Evidencia:** `Memoria.md` (línea 1 en adelante).

**Estado:** Cumple.

## 14. ¿Se implementaron pruebas unitarias? ¿Cuántas resultaron?

**Respuesta:** Sí. **1188/1188 PASS, 0 Failed, 0 Skipped**
(`UniHome.UnitTests.dll`, net10.0).

**Evidencia:** Job `Build, formato y pruebas (.NET 10)`, run `46580999014`
(commit `f3c9435`, 2026-12-01T05:12:43Z): *"Passed! - Failed: 0, Passed:
1188, Skipped: 0, Total: 1188"*.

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
  `OperacionesSobreRecursoAjeno_DebenResponder403`. No son todas las 69
  operaciones (la mayoría solo tiene la cobertura dinámica de base de
  ZAP/RESTler, que por diseño cubre las 69 igual); la columna "Seguridad
  dedicada" marca específicamente las que tienen una prueba *adicional*.

**Estado:** Cumple con justificación.

## 16. ¿Se implementaron pruebas de integración? ¿Cuántas resultaron?

**Respuesta:** Sí. **433/450 PASS, 0 Failed, 17 Skipped** (los 17 omitidos
son *opt-in* reales contra Mongo/Cloudinary, que requieren `mongod` local o
credenciales dedicadas de Cloudinary — se omiten explícitamente, no fallan
en silencio).

**Evidencia:** Job `Build, formato y pruebas (.NET 10)`, run `46580999014`:
*"Passed! - Failed: 0, Passed: 433, Skipped: 17, Total: 450"*
(`UniHome.IntegrationTests.dll`).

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

**Estado:** Cumple.

## 18. ¿Qué otras pruebas, además de las unitarias, de seguridad e integración, se realizaron?

**Respuesta:**

- **Mutación** (Stryker.NET 5.0.0): 60.90 % de mutantes detectados (umbral
  mínimo 60 %, `tools/ci/stryker_summary.py`).
- **Arquitectura** (`tests/UniHome.UnitTests/Architecture/ArchitectureTests.cs`):
  verifica las reglas de Clean Architecture (Domain sin dependencias
  externas, Application solo referencia Domain entre proyectos UniHome,
  etc.) con reflexión (`Assembly.GetReferencedAssemblies`) y lectura directa
  de `ProjectReference` en los `.csproj`, no con una librería de terceros
  tipo NetArchTest.
- **Contrato OpenAPI** (`OpenApiTests`, `SpecsCoverageTests`): el documento
  publicado coincide con el catálogo real y cada operación tiene spec.
  Pact (contrato de consumidor) existe como job pero está **desactivado**
  (`UNIHOME_ENABLE_PACT` no está configurado) hasta recibir contratos reales
  de la app Android — nunca se generaron contratos falsos desde el propio
  OpenAPI (`pacts/README.md`).
- **Contenedor real** (Container Smoke): arranca la imagen Docker real con
  Mongo efímero y un *stub* HTTPS de Upstash, verifica *liveness*/*readiness*,
  cabeceras HSTS, que Swagger esté apagado, y un control negativo explícito
  (la imagen debe **fallar** si falta `Proxy__KnownProxies`).
- **Lint de contenedor** (Dockle).
- **Python de herramientas internas** (`tools/ci/test_*.py`): **193 pruebas,
  193 PASS, 0 fail** (job `Build, formato y pruebas (.NET 10)`, run
  `46580999014`, 2026-12-01: "Ran 193 tests ... OK"), incluye
  `test_zap_dast.py` con fixture de cobertura 69/69.
- **OCR/PDF reales** (Tesseract + Poppler) sobre documentos de verificación
  reales en Linux, sin mocks, exigido en CI (`build-test` falla si hay menos
  de 5 pruebas reales o si alguna se omite).

**Estado:** Cumple.

## 19. ¿Cuántas instancias para el despliegue del backend se usan en la nube?

**Respuesta:** **1** (`minReplicas: 1`, `maxReplicas: 1`,
`activeRevisionsMode: Single`). **Esto no cumple** el requerimiento general
del proyecto de "al menos 2 instancias" (`docs/requerimientos-proyecto.pdf`,
punto 15). El diseño ya es compatible con escalar horizontalmente (Redis
compartido para denylist de sesión y output cache, nunca estado en memoria
del proceso — `docs/azure-infraestructura.md` §"Réplicas"), pero
`maxReplicas > 1` nunca se probó en este entorno.

**Evidencia:** `docs/azure-infraestructura.md` §"Réplicas"; `infra/main.bicep`
(`template.scale.minReplicas`/`maxReplicas`).

**Estado:** Pendiente (gap real frente al requerimiento general del
proyecto; no es un defecto de diseño, es una instancia nunca desplegada).

## 20. Dentro del proyecto, ¿en qué lugares se aplica el sistema de caché?

**Respuesta:**

- **Output cache HTTP** (Redis/Upstash) sobre los endpoints públicos de
  exploración (`PublicOutputCachePolicy`, `PublicCacheTags.Exploration`),
  invalidado por *tag* de inmediato al suspender/reactivar/eliminar una
  cuenta (no espera el TTL).
- **Denylist de sesión** (Redis): acelera el rechazo de un token ya
  revocado sin tener que ir siempre a Mongo.
- **Rate limiting distribuido** (Redis): el estado de los contadores por
  política/IP vive en Redis, no en memoria del proceso, para que sea
  consistente si hubiera más de una réplica.
- Caché de base de datos per se no existe en Mongo (no hay una capa de caché
  intermedia frente a Atlas); el caché del lado de la app móvil (frontend)
  es responsabilidad del repositorio móvil, fuera de este backend.

**Evidencia:** README §"Configuración de seguridad"; `src/UniHome.Api/Caching/PublicOutputCachePolicy.cs`.

**Estado:** Cumple con justificación (caché a nivel backend y Redis
cumplidos; caché "a nivel base de datos" en el sentido estricto no aplica a
Mongo en este diseño, y el de frontend no es responsabilidad de este repo).

## 21. ¿Se usa Redis o alguna herramienta similar?

**Respuesta:** Sí, Upstash Redis (API REST, `Redis__RestUrl`/`Redis__RestToken`),
obligatorio fuera de `Development`.

**Estado:** Cumple.

## 22. ¿Se implementa el cierre de sesión (logout)?

**Respuesta:** Sí. `POST /api/v1/auth/logout` revoca la sesión de refresh del
dispositivo actual y deniega de inmediato el access token vía la denylist de
Redis (con Mongo como respaldo autoritativo si Redis no está disponible).
Adicionalmente, suspender/eliminar una cuenta revoca **todas** sus sesiones
en todos los dispositivos.

**Evidencia:** `specs/M01-autenticacion/post-auth-logout.md`;
`LogoutEndpointTests.Logout_RevocaDeInmediatoElAccessTokenParaOtrasRutas`.

**Estado:** Cumple.

## 23. ¿Qué MCP (Model Context Protocols) se ocupan en el proyecto?

**Respuesta:** Ninguno de terceros contra este repositorio ni contra
infraestructura productiva. La automatización de navegador (Claude en
Chrome) y las herramientas de archivos/shell del agente principal cubren el
flujo real; si en el futuro se incorpora un MCP real, debe documentarse con
la misma evidencia verificable, no antes.

**Evidencia:** `docs/ia-desarrollo.md` §"MCP".

**Estado:** Cumple.

## 24. ¿Qué bases de datos se utilizan en el proyecto? ¿Son de tipo NoSQL?

**Respuesta:** Dos, ambas NoSQL: **MongoDB** (Atlas, almacén documental,
base de datos principal) y **Redis** (Upstash, clave-valor, denylist/rate
limit/output cache — no es un almacén de registro de negocio).

**Estado:** Cumple.

## 25. ¿Qué características de optimización de rendimiento tienen los componentes de las bases de datos?

**Respuesta:**

- Índices dedicados por migración versionada (únicos, TTL, compuestos) —
  11 migraciones (`M01-001` a `M13-001`), cada una con sus índices
  declarados y verificados en modo lectura al arrancar.
- TTL nativo para expiración automática de sesiones de refresh y tokens de
  recuperación de contraseña vencidos (`ttl_restablecimientos_expires`).
- Validadores `$jsonSchema` para integridad de escritura donde aplica
  (`M13-001`, bitácora de auditoría).
- *Connection pooling* nativo del driver `MongoDB.Driver`, con
  `ServerSelectionTimeoutSeconds` acotado para fallar rápido ante
  indisponibilidad en vez de bloquear la petición.
- Redis como caché de lectura frente a Mongo para el contenido público de
  exploración, reduciendo la carga repetida de la misma consulta.

**Estado:** Cumple.

## 26. ¿Se usa Load Balancer en el proyecto?

**Respuesta:** Sí, el *ingress* administrado de Azure Container Apps actúa
como balanceador L7 (termina TLS, enruta, reenvía). **Honestamente:** con
`maxReplicas=1` hoy no hay nada que balancear entre instancias — el ingress
hace terminación TLS y enrutamiento, no reparto de carga real, hasta que
exista más de una réplica.

**Evidencia:** `docs/azure-infraestructura.md` §"Balanceador de carga".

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

**Evidencia:** `docs/azure-infraestructura.md` §"TLS y HSTS";
`src/UniHome.Api/Security/StrictTransportSecurityMiddleware.cs`.

**Estado:** Cumple.

## 29. ¿El proyecto utiliza una arquitectura monolítica con API o microservicios?

**Respuesta:** Monolito modular con **Clean Architecture** (`Domain` →
`Application` → `Infrastructure`/`Api`), un solo servicio desplegado, un solo
contenedor. No hay microservicios.

**Evidencia:** `Memoria.md` §"Convenciones del proyecto";
`ArchitectureTests.cs`.

**Estado:** Cumple.

## 30. ¿Las imágenes se almacenan en un CDN? ¿Cuál es?

**Respuesta:** Sí, **Cloudinary** (plan Free), con una particularidad
deliberada: el cliente nunca ve la URL de Cloudinary — todo pasa por un
proxy propio autenticado (`GET /api/v1/fotos/{photoRef}`) que verifica
visibilidad/*ownership* antes de generar una URL firmada en el servidor.

**Evidencia:** `docs/azure-infraestructura.md` §"CDN de imágenes".

**Estado:** Cumple.

## 31. ¿Se tiene configurado algún servicio de observabilidad en la nube utilizada?

**Respuesta:** Sí, dos: **Log Analytics** (`log-unihome-dev`, 30 días de
retención, desde el principio del proyecto) y **Application Insights**
(`appi-unihome-dev`, *workspace-based*, agregado el 2026-11-30 en el Bloque
4) con OpenTelemetry exportando a Azure Monitor. **Honestamente:** sigue sin
haber alertas ni `action groups` configurados — un 503 o un error 5xx en
producción no notifica a nadie automáticamente todavía.

**Evidencia:** `docs/azure-infraestructura.md` §"Observabilidad";
`docs/sprint-01-hardening-cierre-20261129.md` §2 (fila "Alertas").

**Estado:** Cumple con justificación.

## 32. ¿Se realiza el manejo de JWT mediante Redis o similar?

**Respuesta:** El JWT en sí es *stateless* (HS256, firmado, sin estado en
Redis), pero su **revocación** sí se maneja con Redis: la denylist de
sesión (`sid` revocado) vive en Redis para un rechazo rápido, con MongoDB
como respaldo autoritativo si Redis no está disponible (fail-closed, nunca
fail-open).

**Evidencia:** README §"Seguridad de sesión"; `Memoria.md` (tabla de
tolerancia a fallos, `docs/sprint-01-hardening-cierre-20261129.md` §1).

**Estado:** Cumple.

## 33. De los siguientes elementos, ¿cuáles se implementaron: Caching, Rate limiting, Middleware, Pagination, Indexing, JSON serializers, Payload compression?

**Respuesta:** **Los 7:**

| Elemento | Implementación | Evidencia |
|---|---|---|
| Caching | Output cache Redis + denylist | Pregunta 20 |
| Rate limiting | 8 políticas distribuidas por Redis | README §"Configuración de seguridad" |
| Middleware | `GlobalExceptionHandler`, HSTS, CSP, `ForwardedHeaders`, antiforgería | `src/UniHome.Api/Program.cs` |
| Pagination | `pageSize`/`page` con `X-Total-Count`/`X-Page`/`X-Page-Size` en listados administrativos y de búsqueda | `AdminCuentasController.cs`, `AdminUniversitiesController.cs`, `AdminVerificationController.cs` |
| Indexing | Índices por migración versionada (únicos, TTL, compuestos) | Pregunta 25 |
| JSON serializers | `System.Text.Json`, contratos `record` consistentes | Convención de todo el proyecto |
| Payload compression | Brotli + Gzip (`AddResponseCompression`) | `src/UniHome.Api/Program.cs:167-171`, `:1018` |

**Estado:** Cumple.

## 34. ¿Se tiene manejo de versionamiento (en código y/o en la API)?

**Respuesta:** Sí, en ambos sentidos:

- **Código:** tags SemVer en git (`v1.6.0`, `v1.7.0`, `v1.8.0`, `v1.9.0`, `v1.10.0`, `v1.11.0`).
- **API:** prefijo `/api/v1/*` (versionamiento por URI), documento OpenAPI
  versionado, y cabecera `X-UniHome-Version` que reporta la versión
  realmente desplegada en cada respuesta (incluida en `/health/live`).

**Evidencia:** `git tag -l`; `src/UniHome.Api/Program.cs:907`
(`X-UniHome-Version`).

**Estado:** Cumple.

---

## Inventario de 69 endpoints y cobertura de pruebas

Ver `docs/matriz-pruebas-endpoints.md` para la tabla completa
(módulo/operación/unitarias/integración/seguridad dedicada/spec). Resumen:

- **69/69** operaciones con al menos prueba unitaria **o** justificación de
  arquitectura, prueba de integración, y cobertura dinámica de seguridad
  (ZAP + RESTler, por construcción desde el OpenAPI real).
- **69/69** con spec en `specs/<módulo>/*.md`, verificado por
  `SpecsCoverageTests`.
- Cobertura dinámica de seguridad "por diseño de la herramienta", no por un
  run ya ejecutado contra el catálogo completo — ese run real es
  precisamente el de este bloque (ver sección siguiente).

## Resultados de seguridad (CodeQL, Semgrep, SonarCloud, Gitleaks, Dockle, ZAP, RESTler, OWASP API Top 10)

Resumen consolidado en la pregunta 5. Detalle de las dos herramientas
dinámicas, ejecutadas en esta sesión con autorización explícita y
`workflow_dispatch` (nunca contra producción — ver nota de alcance abajo):

### DAST (OWASP ZAP) — run `46580999014`, commit `f3c9435`

- **Estado: WARN.** Cobertura **69/69** operaciones documentadas.
- 0 Critical, 0 High, **1 Medium** (2 instancias), 2 Informational (6
  instancias).

| Severidad | Hallazgo | Evidencia | Decisión |
|---|---|---|---|
| **Medium** | CSP `style-src 'self' 'unsafe-inline'` en `/swagger/index.html` y `/swagger/login` | `src/UniHome.Api/Program.cs:912`; ya identificado el 2026-11-29 (`docs/sprint-01-hardening-cierre-20261129.md`), sigue sin corregirse | **Riesgo aceptado** — ver justificación abajo |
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

### RESTler Fuzzing — dos corridas

**Corrida 1 (run `46580999014`, commit `f3c9435`, sin el fix): Estado ERROR.**
0 operaciones intentadas, 0 solicitudes, 0 HTTP 5xx, sin *bug buckets* — no
llegó a fuzzear nada. Causa raíz confirmada en el traceback: el script de
aprovisionamiento (`tools/ci/restler/restler_prepare.py::_provision_synthetic_data`)
hace 6 llamadas seguidas a `POST /auth/registro` para crear cuentas
sintéticas; la 6ª chocó con `429` porque el job `restler-fuzzing` nunca
sobrescribía `Auth__RateLimit__RegisterPermitLimit` para su API efímera —a
diferencia de los otros 6 límites, que sí se elevan a `10000`— desde que el
límite `auth-register` se cerró en el Bloque 4 (PR #80). **No es una
vulnerabilidad de la aplicación:** es, al revés, evidencia de que el rate
limiter nuevo funciona; el error es un desfase de la fixture de CI que nunca
se actualizó al agregar esa política.

**Corrección aplicada (autorizada, commit `5d07aa5` en
`docs/auditoria-backend` y `fix/restler-register-rate-limit`):** se agregó
`Auth__RateLimit__RegisterPermitLimit: '10000'` a los dos bloques de entorno
del job `restler-fuzzing` (arranque inicial y reinicio con administrador
sintético), igual que ya existía para los otros 6 límites. **Nota de
convergencia:** al abrir el PR, `main` ya había incorporado por otra vía
(PR #83, `fix/sprint-01-mongo-session-fixtures`, commit `0e83ea8`) el mismo
cambio exacto de forma independiente — mismo diagnóstico, misma línea de
configuración. Al fusionar `main` en `docs/auditoria-backend` el conflicto
textual se resolvió tomando la versión de `main`; el comportamiento es
idéntico al verificado en la Corrida 2.

**Corrida 2 (run `46588738711`, rama `fix/restler-register-rate-limit`, con
el fix aplicado): Estado WARN** (no ERROR, no FAIL):

- Compile, Test Main, Test Logout, Test Delete y Fuzz-lean: **todos
  `success` (exit 0)**.
- Cobertura: **69/69** operaciones intentadas (antes: 0/69).
- 5796 solicitudes observadas en 118 secuencias RESTler.
- **44/69** operaciones obtuvieron al menos una respuesta 2xx; **25/69**
  fueron intentadas pero no obtuvieron 2xx (`400`/`403`/`404`/`429`, nunca
  `5xx`) — esperado en un *smoke/fuzz-lean* con combinaciones acotadas
  (`max_combinations=2..3`): RESTler genera valores que no siempre
  satisfacen una precondición de negocio (por ejemplo, un `unitId`
  aleatorio que no es propiedad de la cuenta sintética usada, `403`; o un
  periodo de renta que no existe todavía, `400`). Ninguna de las 25 es un
  hallazgo de seguridad: son los criterios WARN documentados por diseño de
  la herramienta ("si una operación fue intentada pero no obtuvo 2xx").
- **Errores HTTP:** 0 códigos `5xx` sobre 5796 solicitudes.
- **Bugs y checkers:** 0 *bug buckets*, 0 violaciones de *checker* (conjunto
  pasivo por defecto de RESTler, nunca desactivado).

**Conclusión de RESTler:** sin hallazgos Medium o superiores. El fix de rate
limit corrigió el problema de la fixture de CI; el comportamiento real de la
API frente a fuzzing (0 `5xx`, 0 bugs) es sano.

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

11 migraciones versionadas (`UniHome.MongoMigrator`), cada módulo que crea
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
`git log` (`Co-Authored-By: Claude Sonnet 5 <noreply@anthropic.com>`).
`Memoria.md` como memoria institucional de incidentes reales.

## Incidentes con lo aprendido

Los 8 incidentes de `Memoria.md` (resumen; detalle completo en ese
documento): credencial compartida migrador/API, el 503 del *schema guard*
(orden de evaluación autenticación vs. infraestructura), el orden de
promoción M11/M12 (número de módulo ≠ orden de despliegue), el falso
positivo de Gitleaks con etiquetas de imagen ACR, la credencial expuesta en
`scratch/` (rotada, residuo en git history documentado), el `az acr
repository delete` que borró también la etiqueta de producción (restaurado
en minutos, candados `deny` agregados después), el orden de inicialización
estática que vació un validador `$jsonSchema`, y `PartiallyApplied` en el
despliegue de v1.9.0 (estado de la base, no de la migración objetivo).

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
| **1 sola instancia desplegada** | No cumple el "al menos 2 instancias" del requerimiento general del proyecto; el diseño ya es compatible (Redis compartido), pero nunca se probó `maxReplicas > 1` | Pregunta 19 | Pendiente |
| **`ci.yml` no aplica `M13-001` en sus fixtures efímeras** | `mongo-db-test`, `dast-zap` y `restler-fuzzing` solo aplican hasta `M12-001`; durante esos jobs, cualquier escritura a `bitacora_admin` falla silenciosamente (capturada, sin bloquear la acción administrativa, por diseño) | `.github/workflows/ci.yml` (0 coincidencias de `M13-001`); `MongoAdminAuditRepository.cs` (catch genérico) | Pendiente (no afecta los códigos HTTP observados en DAST/RESTler de este bloque, confirmado) |
| **20 `new_violations` en SonarCloud** | Contradice la convención de "0 avisos nuevos" de sprints anteriores: 5 `BLOCKER` son falso positivo de `S2699` (pruebas con helpers de aserción), 15 son `INFO` de estilo (`CA18xx`, `ASP0015`, `SYSLIB1045`) | SonarCloud API, 2026-12-01T05:13Z, revisión `f3c9435` | Pendiente |
| **Mutación con margen estrecho** | 60.90 % sobre un umbral mínimo de 60 % — margen de 0.9 puntos | Job `Mutation Test`, run `46580999014` | Pendiente |
| **Swagger habilitado en producción** | `Api__EnableSwagger=true` en el despliegue actual; el valor recomendado fuera de una ventana autorizada es `false`; está protegido (login propio, CSRF, cookie `__Host-`) pero sigue siendo una superficie adicional sin una decisión formal de "dejarlo siempre encendido" | `docs/sprint-01-hardening-cierre-20261129.md` §2 | Pendiente |

## Cumplimiento OWASP ASVS Nivel 2

Muestra representativa de **56 requisitos** de ASVS 4.0.3 Nivel 2,
aplicables a una API REST, en los 11 capítulos relevantes (se excluyen V6,
V10, V11, V15 por no tener verificaciones propias distintas de las ya
cubiertas en V8/V9 o en el proceso de SAST/specs). **No es el checklist
completo (~200 verificaciones)** — es deliberadamente una muestra de los
puntos más determinantes para esta API, evaluados contra el código real.

**Metodología del porcentaje:** Cumple = 1 punto, Cumple con justificación/
Parcial = 0.5 puntos, Pendiente/No cumple = 0 puntos. `(44×1 + 8×0.5 + 4×0) /
56 = 48/56 = 85.7 %`.

| # ASVS | Requisito (resumen) | Estado | Evidencia |
|---|---|---|---|
| 1.1.1 | SDLC con puntos de control de seguridad | Cumple | Spec-driven dev; `.claude/skills/revision-seguridad` |
| 1.2.1 | Identidades únicas, sin credenciales compartidas entre componentes de distinta confianza | **No cumple** | `Memoria.md` incidente 1 (usuario Atlas compartido API/migrador, sin separar) |
| 1.4.1 | Decisiones de control de acceso forzadas en servidor | Cumple | `AdminAccessChecker` revalida `Admin__AccountIds` |
| 1.5.1 | Un único control de validación de entradas reutilizado | Cumple | DTOs `record` + validadores centralizados |
| 1.6.1 | Política de gestión de claves documentada | Parcial | Rotación de clave de documentos sí; clave de firma JWT sin rotación |
| 1.7.1 | Registro centralizado y resistente a manipulación | Parcial | App Insights recién agregado (2026-11-30), sin alertas |
| 1.9.1 | Arquitectura de comunicaciones documentada | Cumple | `docs/azure-infraestructura.md` |
| 1.14.1 | Segregación de componentes por nivel de confianza | Cumple | Clean Architecture + `ArchitectureTests` |
| 2.1.1 | Contraseña mínima de 12 caracteres | **No cumple** | `RegisterAccountService.cs:13` (`MinPasswordLength = 8`) |
| 2.1.7 | Sin truncar la contraseña | Cumple | `MaxPasswordLength = 128`, respetada entera |
| 2.1.9 | Sin reglas de rotación periódica forzada | Cumple | No existe expiración de contraseña por tiempo |
| 2.2.1 | Antiautomatización en autenticación | Cumple | Rate limit login/registro (umbrales provisionales) |
| 2.4.1 | Hash de contraseña aprobado (PBKDF2/bcrypt/Argon2) | Cumple | `AspNetCorePasswordHasher` (PBKDF2-HMACSHA256) |
| 2.5.1 | Recuperación de contraseña segura, de un solo uso | Cumple | Token opaco 256 bits, hash SHA-256, TTL 30 min |
| 2.5.5 | Revocar otras sesiones al recuperar contraseña | Cumple | `ConfirmPasswordResetService` revoca todas las sesiones |
| 3.2.1 | Tokens de sesión impredecibles (256 bits) | Cumple | Refresh token opaco de 256 bits |
| 3.2.3 | Tokens de sesión almacenados de forma segura (hash) | Cumple | SHA-256 del refresh en Mongo |
| 3.3.1 | Logout invalida la sesión en servidor | Cumple | Revocación + denylist |
| 3.3.2 | Acciones sensibles revocan todas las sesiones | Cumple | Suspender/eliminar/reset de contraseña |
| 3.5.2 | Sin tokens de sesión sensibles en la URL | Cumple | Solo cabecera `Authorization: Bearer` |
| 4.1.1 | Puntos de aplicación confiables, denegar por defecto | Cumple | `[Authorize]`; allowlist vacía deniega todo `/admin/*` |
| 4.1.3 | Principio de mínimo privilegio | Parcial | Autoedición de admin no bloqueada (autosuspensión sí) |
| 4.2.1 | Protección contra IDOR/BOLA en datos/funciones sensibles | Parcial | Cubierto con prueba dedicada en varias operaciones, no en las 69 |
| 4.2.2 | Control de acceso a nivel de registro forzado en servidor | Cumple | `accountId` del claim, nunca del cliente |
| 4.3.1 | MFA o paso adicional en interfaces administrativas | **No cumple** | Solo allowlist de `accountId`, sin segundo factor |
| 5.1.1 | Validación de entradas en servidor, en todas las entradas | Cumple | DTOs + validadores |
| 5.1.3 | Validación contra especificaciones positivas/allowlist | Cumple | Enums estrictos, `record` explícitos |
| 5.2.3 | Nombres de archivo/ruta de usuario saneados | Cumple | `PhotoReference` opaco, nunca ruta real |
| 5.3.3 | Codificación de salida para prevenir XSS | Cumple | API JSON; sin render HTML de datos de usuario (salvo Swagger, con CSP propia) |
| 5.5.3 | Deserialización segura | Cumple | `System.Text.Json`, sin deserialización insegura |
| 7.1.1 | Sin información sensible en logs | Cumple | Confirmado, incl. fix del log de bitácora sin ids |
| 7.1.2 | Sin información sensible en respuestas de error | Cumple | `ProblemDetails` genérico |
| 7.4.1 | Mensajes de error genéricos, sin *stack traces* al cliente | Cumple | `GlobalExceptionHandler` |
| 7.4.3 | Lógica de manejo de errores centralizada | Cumple | `GlobalExceptionHandler.cs` |
| 8.1.1 | Control de acceso a datos sensibles en reposo | Parcial | Documentos con AES-256-GCM; campos básicos de `cuentas` sin cifrado de campo |
| 8.2.1 | Sin datos sensibles cacheados sin intención | Cumple | `Cache-Control: no-store` en datos privados |
| 8.3.4 | Datos sensibles solo por canal cifrado | Cumple | HTTPS forzado en el *ingress* |
| 8.3.7 | Minimizar parámetros/cookies con datos sensibles | Cumple | Cookies mínimas, solo las necesarias |
| 9.1.1 | TLS para toda la conectividad, sin *fallback* inseguro | Cumple | `allowInsecure: false` |
| 9.1.2 | Solo *cipher suites* fuertes y modernas | Cumple | Gestionado por el certificado administrado de Azure |
| 9.1.3 | Versiones antiguas/débiles de TLS deshabilitadas | Cumple | Gestionado por la plataforma (Container Apps) |
| 12.1.1 | Límites de tamaño de archivo aplicados | Cumple | `RequestSizeLimit`, límite de 5 MB en fotos |
| 12.2.1 | Archivos subidos escaneados contra malware | **No cumple** | Solo validación de firma/tamaño, sin AV/sandbox |
| 12.3.1 | Nombre/ruta de archivo de usuario no usado directamente | Cumple | `storageKey`/`PhotoReference` opacos |
| 12.5.2 | Archivos servidos vía proxy seguro, no acceso directo | Cumple | Proxy autenticado de Cloudinary |
| 13.1.1 | Todos los endpoints de la API usan el mismo esquema de auth/control de acceso | Cumple | Policies consistentes, `[Authorize]` |
| 13.1.4 | La URL de la API no incluye información sensible | Parcial | Hallazgo ZAP: correo en `?buscar=` (ver justificación en DAST) |
| 13.2.1 | Se exige *content-type*/esquema de la solicitud | Cumple | Contratos OpenAPI/`record` |
| 13.2.3 | Se valida *content-type* contra *Accept* | Cumple | *Model binding* de ASP.NET Core |
| 13.4.1 | Límite de consumo de recursos por endpoint | Cumple | Rate limiting (umbrales provisionales) |
| 14.1.2 | Sin cuentas por defecto/de ejemplo en producción | Cumple | Cuentas sintéticas solo en CI efímero |
| 14.2.1 | Dependencias libres de vulnerabilidades conocidas | Cumple | `dependency-scan`, 0 High/Critical |
| 14.3.2 | Errores detallados deshabilitados en producción | Parcial | `ProblemDetails` genérico sí, pero Swagger (con su propio riesgo de superficie) sigue habilitado en producción sin decisión formal |
| 14.3.3 | Cabeceras de seguridad HTTP presentes | Cumple | HSTS, CSP, `X-Content-Type-Options`, `X-Frame-Options` |
| 14.4.1 | El servidor no revela información de versión/stack innecesaria | Parcial | `X-UniHome-Version` y cabecera `Server: Kestrel` visibles (confirmado por ZAP) |
| 14.5.1 | CORS configurado de forma restrictiva | Cumple | Sin CORS (cliente único no-navegador, decisión documentada) |

**Total: 44 Cumple, 8 Parcial, 4 No cumple → 48/56 = 85.7 %.**

---

*(Este documento se actualiza en el mismo PR cuando cambie algo que describe,
no después — misma convención que `docs/ia-desarrollo.md`.)*
