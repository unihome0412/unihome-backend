# Auditoría OWASP — API Security Top 10 (2023) y ASVS 4.0.3

**Fecha:** 2026-12-04.
**Commit auditado:** `main`@`f3940d7d0ea8fe5370e1089ef205df3f8037c25f`
(v1.11.0 + PR #95 + PR #99), el mismo que corre en producción.
**Alcance:** solo backend `unihome-backend`. No se modificó código, pruebas,
infraestructura, Android ni datos. No se ejecutaron pruebas destructivas ni
DAST activo.
**Fuentes oficiales:**
[OWASP API Security Top 10 2023](https://owasp.org/API-Security/editions/2023/en/0x11-t10/)
y [OWASP ASVS v4.0.3](https://github.com/OWASP/ASVS/tree/v4.0.3).

Este documento separa dos estándares que no son intercambiables:

1. **OWASP API Security Top 10 2023**: catálogo de riesgos, sin porcentaje
   oficial de certificación. El índice ponderado de abajo es propio y sirve
   solo para comparar el estado interno.
2. **OWASP ASVS 4.0.3**: requisitos verificables. La matriz de 56 filas es
   una **muestra deliberada** de Nivel 2, no el checklist completo (~200
   verificaciones) y no una certificación ASVS L2.

Ninguno de los dos resultados es una certificación formal, un pentest ni una
declaración de seguridad bancaria.

---

## 1. OWASP API Security Top 10 — edición 2023

### 1.1 Método

Se usó la clasificación oficial de 2023, no la de 2019. Cada categoría se
evaluó contra código, configuración y pruebas existentes en `f3940d7`:

- Controles y puntos de aplicación reales (no solo herramientas de CI).
- Evidencia concreta: archivo, prueba, job o documento.
- Endpoints representativos, no una lista exhaustiva de las 80 operaciones.
- Brecha pendiente y estado: **PASS**, **PARTIAL**, **FAIL**, **NV** o
  **N/A**.

Criterio aplicado:

- **PASS:** el control existe, está desplegado y tiene evidencia de prueba o
  verificación concreta para el riesgo.
- **PARTIAL:** hay mitigaciones reales, pero falta cobertura, prueba o
  configuración para acreditarlo por completo.
- **FAIL:** no hay control o el control es meramente nominal.
- **NV:** no se pudo verificar en esta revisión.
- **N/A:** el riesgo no aplica con justificación verificable.

**Corrección expresa de una clasificación obsoleta:** en API Top 10 2019,
API6 era *Mass Assignment*. En la edición **2023**, API6 es *Unrestricted
Access to Sensitive Business Flows*; la asignación masiva y la exposición
excesiva de propiedades pertenecen a **API3:2023 Broken Object Property Level
Authorization**. Este documento usa la clasificación 2023.

### 1.2 Resumen

| # | Categoría oficial 2023 | Estado | Puntos | Brecha principal |
|---|---|---|---|---|
| API1 | Broken Object Level Authorization | PARTIAL | 0.5 | 9 operaciones autenticadas sin prueba negativa 401/403 dedicada; respuestas 403/404 inconsistentes entre módulos |
| API2 | Broken Authentication | PARTIAL | 0.5 | Contraseña mínima de 8, sin verificación de contraseñas filtradas y sin MFA administrativo |
| API3 | Broken Object Property Level Authorization | PARTIAL | 0.5 | DTOs explícitos y pruebas anti-asignación masiva, pero sin prueba automatizada de esquema de respuesta para las 80 operaciones |
| API4 | Unrestricted Resource Consumption | PARTIAL | 0.5 | Rate limiting real, pero umbrales provisionales y no todas las rutas públicas tienen límite propio |
| API5 | Broken Function Level Authorization | PARTIAL | 0.5 | Allowlist administrativa y pruebas de claim falso; autoedición de admin documentada como gap, no como política permitida |
| API6 | Unrestricted Access to Sensitive Business Flows | PARTIAL | 0.5 | Límites por servicio en auth/IA/chat/visitas, pero sin cuotas de negocio por usuario ni detección de automatización |
| API7 | Server Side Request Forgery | PASS | 1.0 | Sin fetch de URLs de usuario; host exacto de Cloudinary, rechazo de 3xx y hosts fijos en Gemini/Brevo/Expo |
| API8 | Security Misconfiguration | PARTIAL | 0.5 | Cabeceras/TLS correctos, pero Swagger en producción, ACR público y drift Bicep/configuración |
| API9 | Improper Inventory Management | PARTIAL | 0.5 | 80 specs y OpenAPI versionado, pero sin política de deprecación y con `1.11.0` para tres imágenes |
| API10 | Unsafe Consumption of APIs | PARTIAL | 0.5 | Integraciones por TLS y hosts fijos, sin validación formal de esquemas de respuesta de terceros |

**Conteo:** 10 categorías evaluadas; 10 con alguna mitigación verificada;
**1 en PASS** (API7); **1 plenamente acreditada** (API7); **9 PARTIAL**;
0 FAIL; 0 NV; 0 N/A.
**Índice ponderado interno:** `(1×1 + 9×0.5) / 10 × 100 = 55 %`.
No es un porcentaje oficial de OWASP ni una certificación. API5 baja a
PARTIAL porque la autoedición administrativa está documentada como gap sin
cerrar, no como una política expresamente permitida.

### 1.3 Detalle por categoría

#### API1:2023 — Broken Object Level Authorization

**Controles existentes.** Las operaciones que reciben un identificador
resuelven la pertenencia en el servidor, no en el cliente: el `accountId`
sale del claim, nunca del cuerpo; los servicios de propiedades, unidades,
renta, reparaciones, chat, visitas y fotos comprueban propietario,
inquilino o participación antes de leer o escribir. Varias operaciones
devuelven `404` para no revelar la existencia de un recurso ajeno.

**Evidencias.**
`tests/UniHome.IntegrationTests/PublicationEndpointTests.cs::OperacionesSobreRecursoAjeno_DebenResponder403`;
`RentEndpointTests.cs::ListarPagos_UnidadAjena_DebeResponder403`;
`ReparacionesEndpointTests.cs::Crear_CuentaSinAccesoALaUnidad_DebeResponder403`;
`UnitOccupancyEndpointTests.cs::ListarInquilinos_UnidadAjena_DebeResponder403`;
`ChatEndpointTests.cs::ListarMensajes_NoParticipante_DebeResponder403`;
`UnitPhotoEndpointTests.cs::FotoBorrador_SoloDebeEntregarseAlPropietario`.
También `docs/matriz-pruebas-endpoints.md` y las specs de cada operación.

**Endpoints representativos.** `GET/PUT /api/v1/unidades/{unitId}/...`,
`PUT /api/v1/favoritos/{unitId}`, `GET /api/v1/unidades/{unitId}/renta/...`,
`POST /api/v1/unidades/{unitId}/reparaciones`,
`GET /api/v1/conversaciones/{conversationId}/mensajes`,
`GET /api/v1/fotos/{photoRef}`.

**Brecha pendiente.** Nueve operaciones autenticadas no tienen una prueba
negativa dedicada de `401/403` (ver §3 de `docs/matriz-pruebas-endpoints.md`):
`POST /publicaciones/primera/enviar`, `GET /expedientes/mi-expediente`,
`POST /expedientes/mi-expediente/ine`,
`POST /expedientes/mi-expediente/comprobante`,
`POST /admin/expedientes/{id}/rechazar`, `GET /conversaciones`,
`PUT /unidades/{unitId}/mantenimiento`,
`DELETE /unidades/{unitId}/mi-vinculo` y
`DELETE /favoritos/{unitId}`. La autorización existe en código, pero no está
acreditada con una prueba negativa por operación. No hay una matriz
automatizada de autorización para las 80 operaciones.

**Estado:** PARTIAL.

#### API2:2023 — Broken Authentication

**Controles existentes.** Contraseñas con PBKDF2-HMACSHA256 y salt; refresh
token opaco de 256 bits con hash SHA-256 en Mongo; rotación y detección de
reuso; access token JWT firmado HS256; denylist de sesión en Redis con Mongo
como respaldo autoritativo; logout que revoca el refresh y deniega el access
token; recuperación de contraseña con token opaco de un solo uso, TTL y
revocación de todas las sesiones; rate limiting en login, refresh, registro,
confirmación, reenvío y recuperación; respuestas anti-enumeración.

**Evidencias.**
`src/UniHome.Application/Identity/RegisterAccount/RegisterAccountService.cs`
(PBKDF2, `MinPasswordLength = 8`);
`src/UniHome.Application/Identity/PasswordRecovery/ConfirmPasswordResetService.cs`;
`JwtSecurityTests`, `AuthRateLimitTests`, `LogoutEndpointTests`,
`RefreshEndpointTests`, `SessionFallbackEndpointTests`;
`Memoria.md` incidente 8 (revocación y rotación).

**Endpoints representativos.** `POST /api/v1/auth/login`,
`POST /api/v1/auth/refresh`, `POST /api/v1/auth/logout`,
`POST /api/v1/auth/registro`,
`POST /api/v1/auth/recuperacion/solicitud`,
`POST /api/v1/auth/recuperacion/confirmacion`.

**Brecha pendiente.** La contraseña mínima es 8 (ASVS 2.1.1 exige 12), no se
comprueba contra listas de contraseñas filtradas (ASVS 2.1.7) y no hay MFA en
la cuenta administrativa. La clave de firma JWT no tiene rotación
documentada.

**Estado:** PARTIAL.

#### API3:2023 — Broken Object Property Level Authorization

**Controles existentes.** DTOs `record` explícitos por operación; nunca se
enlaza directamente una entidad de dominio; las proyecciones de respuesta
seleccionan campos; el `accountId`, rol y estado no se aceptan desde el
cuerpo. Hay pruebas específicas de asignación masiva.

**Evidencias.**
`DevicesEndpointTests.cs::Registrar_IgnoraCualquierAccountIdEnElBody`;
`VisitasEndpointTests.cs::Solicitar_IgnoraCualquierCuentaEnElBody`;
`ProfileEndpointTests.cs::ActualizarMiPerfil_IgnoraIdentificadorDeOtraCuentaDelCuerpo`;
`RegisterEndpointTests.cs::Registro_ConCamposDePrivilegioDelCliente_NoDebeCrearAdministrador`;
specs de M01–M15 y el documento OpenAPI.

**Endpoints representativos.** `POST /api/v1/auth/registro`,
`PATCH /api/v1/perfil/mi-perfil`,
`POST /api/v1/dispositivos/push-token`,
`POST /api/v1/unidades/{unitId}/visitas`,
`POST /api/v1/propiedades`.

**Brecha pendiente.** No hay una prueba automatizada de esquema de respuesta
para las 80 operaciones que garantice que un campo nuevo no se exponga por
accidente; la revisión es por DTO y por operación. La categoría API3 no se
declara plenamente acreditada por disponer de DTOs: falta la verificación
sistemática de propiedades.

**Estado:** PARTIAL.

#### API4:2023 — Unrestricted Resource Consumption

**Controles existentes.** Ocho políticas distribuidas de rate limiting
(`Login`, `Refresh`, `ConfirmEmail`, `Resend`, `PasswordResetRequest`,
`PasswordResetConfirm`, `DocumentUpload`, `Register`), más límites por
servicio con `IDistributedRateLimiter` en IA, chat, registro de token push y
solicitudes de visita; límites de tamaño de petición y de archivo (5 MB por
foto); paginación y límites de consulta; compresión solo en rutas públicas
cacheables.

**Evidencias.** `src/UniHome.Api/Program.cs:531-720` (8 `AddPolicy`, 10 usos
de `[EnableRateLimiting]`); `AuthRateLimitTests`;
`AiAssistantEndpointTests::EndpointsIa_ConDatosInvalidosYRateLimit_Responden400Y429`;
`UnitPhotoValidator.MaxBytesPerPhoto`; `docs/auditoria-backend.md` preguntas
20 y 33.

**Endpoints representativos.** `POST /api/v1/auth/login`,
`POST /api/v1/auth/registro`, `POST /api/v1/exploracion/busqueda-ia`,
`POST /api/v1/asistente/redaccion-espacio`,
`POST /api/v1/conversaciones/{conversationId}/mensajes`,
`POST /api/v1/unidades/{unitId}/visitas`,
`POST /api/v1/unidades/{unitId}/fotos`.

**Brecha pendiente.** Los umbrales siguen siendo provisionales y no todos
los endpoints públicos tienen un límite propio; no hay cuotas por usuario
para publicaciones, mensajes o visitas. No se ejecutó una prueba de carga
sostenida.

**Estado:** PARTIAL.

#### API5:2023 — Broken Function Level Authorization

**Controles existentes.** `[Authorize]` por defecto, policies de
administrador, allowlist `Admin__AccountIds` revalidada en
`AdminAccessChecker`, y pruebas de claim de admin falsificado y de usuario
sin privilegio. Las rutas `/admin/*` no dependen de un rol autoafirmado por
el cliente.

**Evidencias.**
`AdminUniversitiesEndpointTests.cs::Crear_ConClaimAdminFalso_DebeResponder403`;
`AdminCuentasEndpointTests.cs::Buscar_SinPrivilegioAdministrativo_DebeResponder403`,
`Editar_SinPrivilegioAdministrativo_DebeResponder403`;
`AdminCuentasEndpointTests.cs::CambiarEstado_UnAdminSobreSuPropiaCuenta_DebeResponder403`;
`docs/auditoria-backend.md` preguntas 5 y 17.

**Endpoints representativos.** `GET/PUT /api/v1/admin/cuentas`,
`GET/POST/PUT /api/v1/admin/universidades`,
`GET/POST /api/v1/admin/expedientes/...`.

**Brecha pendiente.** Un administrador puede editar su propia cuenta
(nombre/correo), aunque no autosuponerse. El spec
`specs/M13-administracion/put-admin-cuentas-accountId.md` lo describe
expresamente como **"gap menor sin cerrar (documentado, no corregido)"**, no
como una política permitida; tampoco existe una prueba que impida la
autoedición. No es una escalada de función ni un BOLA clásico, pero es una
brecha relevante de autorización administrativa. No hay MFA administrativo
(se evalúa en API2/ASVS 4.3.1).

**Estado:** PARTIAL.

#### API6:2023 — Unrestricted Access to Sensitive Business Flows

**Controles existentes.** Rate limiting en registro, login, recuperación,
IA, chat y solicitudes de visita; confirmación de correo; reglas de negocio
de publicación (documentos, términos, edad, unidad disponible); idempotencia
en favoritos y algunas operaciones; paginación por cursor en chat y visitas.

**Evidencias.** `Program.cs:531-720`; `RequestVisitService`;
`SendMessageService`; `RegisterPushTokenService`;
`VisitServicesTests`; `StartConversationServiceTests`; specs M05, M08, M15.

**Endpoints representativos.** `POST /api/v1/auth/registro`,
`POST /api/v1/publicaciones/primera/enviar`,
`POST /api/v1/unidades/{unitId}/visitas`,
`POST /api/v1/unidades/{unitId}/conversaciones`,
`POST /api/v1/unidades/{unitId}/renta/{periodo}/pagos/...`.

**Brecha pendiente.** No hay cuotas de negocio por cuenta (por ejemplo,
máximo de publicaciones, mensajes o visitas por día), ni detección de
automatización o *bot*; el rate limiting es por IP/política y los umbrales
son provisionales. **Esta categoría no es Mass Assignment**; ese riesgo se
evalúa en API3.

**Estado:** PARTIAL.

#### API7:2023 — Server Side Request Forgery

**Controles existentes.** La API no acepta URLs arbitrarias para hacer
*fetch*. Cloudinary se invoca con un `public_id` almacenado y una URL firmada
generada en el servidor; `CloudinaryPhotoClient.CreateTrustedDeliveryUri`
exige HTTPS y host exacto `res.cloudinary.com`, y el cliente rechaza
cualquier respuesta `3xx` antes de leer el cuerpo. No hay un endpoint
genérico de proxy o importación por URL. Gemini, Brevo y Expo usan hosts
fijos (`generativelanguage.googleapis.com`, `smtp-relay.brevo.com`,
`exp.host`).

**Evidencias.** `CloudinaryPhotoClient.cs` (`CreateTrustedDeliveryUri`,
rechazo de `3xx`, límite de descarga y `image/*`);
`CloudinaryUnitPhotoStorage.cs`; `UnitPhotosController.Read`;
`GeminiGenerativeAiClient.cs`; `ExpoPushNotificationSender.cs`;
`Dockerfile`/`infra/main.bicep` para hosts.

**Endpoints representativos.** `GET /api/v1/fotos/{photoRef}`,
`POST /api/v1/exploracion/busqueda-ia`,
`POST /api/v1/asistente/redaccion-espacio`,
`POST /api/v1/dispositivos/push-token`.

**Brecha pendiente.** No hay una allowlist de salida genérica porque no
existe fetch de URLs de usuario; la allowlist es por integración (host fijo y
validación de URL firmada). Si en el futuro se agrega un importador por URL,
deberá crearse una allowlist de destinos y pruebas negativas de redirección.
El riesgo residual es la dependencia del SDK de Cloudinary para construir la
URL firmada, no un destino controlado por el atacante.

**Estado:** PASS. La evidencia no es solo "hosts fijos": hay validación de
host exacto y rechazo de redirecciones en la descarga de Cloudinary.

#### API8:2023 — Security Misconfiguration

**Controles existentes.** TLS forzado (`allowInsecure: false`), HSTS,
CSP, `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`,
`Referrer-Policy`, `Permissions-Policy`, sin CORS para la app, Swagger
protegido por login/CSRF/cookie `__Host-`, ACR sin usuario admin, identidad
administrada para el *pull*, contenedor no-root y Trivy/Dockle.

**Evidencias.** `src/UniHome.Api/Program.cs:916-930`;
`StrictTransportSecurityMiddleware`; `infra/main.bicep`;
`docs/azure-infraestructura.md`; `SwaggerAccessTests`;
`docs/auditoria-backend.md` preguntas 5, 27 y 28.

**Endpoints representativos.** Toda la API y `/swagger/*`.

**Brecha pendiente.** Swagger sigue habilitado en producción
(`Api__EnableSwagger=true`), el ACR es público (`publicNetworkAccess:
Enabled`, SKU Basic), el Bicep no declara `Ai__*`/`Push__*` y conserva un
secreto legado del ACR. No hay alertas de Azure Monitor. Son riesgos
documentados, no fallos ocultos.

**Estado:** PARTIAL.

#### API9:2023 — Improper Inventory Management

**Controles existentes.** Catálogo OpenAPI 3.1.1 con 80 operaciones de
negocio, 80 archivos de spec, 6 operaciones auxiliares de Swagger
documentadas aparte, versionamiento por `/api/v1`, cabecera
`X-UniHome-Version`, y pruebas que fallan si una operación del OpenAPI no
tiene spec (`SpecsCoverageTests`).

**Evidencias.** `docs/auditoria-backend.md` pregunta 10;
`docs/matriz-pruebas-endpoints.md`;
`docs/swagger-operaciones-auxiliares.md`;
`OpenApiTests::OpenApi_DebeExponerLas80OperacionesDelCatalogoVigente`;
`SpecsCoverageTests`.

**Endpoints representativos.** Los 80 de negocio y las 6 auxiliares de
Swagger.

**Brecha pendiente.** No hay política formal de deprecación/retiro de
versiones; Swagger está expuesto en producción aunque protegido; la versión
`1.11.0` identifica tres imágenes distintas (`0c3afd9`, `c6382ff`,
`f3940d7`) porque no se subió el SemVer. La lista de hosts/versiones no se
automatiza fuera del OpenAPI.

**Estado:** PARTIAL.

#### API10:2023 — Unsafe Consumption of APIs

**Controles existentes.** Integraciones con MongoDB Atlas, Upstash Redis,
Cloudinary, Brevo, Gemini y Expo mediante TLS; hosts fijos; timeouts y
manejo de errores; respuestas de IA/Expo se parsean antes de usarse;
credenciales en configuración/secretos, no en el cliente.

**Evidencias.** `GeminiGenerativeAiClient.cs`,
`ExpoPushNotificationSender.cs`, `CloudinaryUnitPhotoStorage.cs`,
`BrevoEmailSender`/`SmtpEmailSender`; `docs/azure-infraestructura.md`
pregunta 3; `docs/auditoria-backend.md` pregunta 3.

**Endpoints representativos.** `POST /api/v1/exploracion/busqueda-ia`,
`POST /api/v1/asistente/redaccion-espacio`,
`POST /api/v1/dispositivos/push-token`,
`GET /api/v1/fotos/{photoRef}`, envío de correo de confirmación/recuperación.

**Brecha pendiente.** No hay una revisión formal de seguridad de cada
proveedor ni validación de esquema de todas las respuestas de terceros; se
confía en el SDK/cliente y en el contrato observado. No se documenta un
plan de contingencia por caída o cambio incompatible de un proveedor.

**Estado:** PARTIAL.

---

## 2. OWASP ASVS 4.0.3 — matriz corregida de 56 requisitos

### 2.1 Método y denominador

Se conserva la **edición 4.0.3** para comparabilidad histórica. Existe una
versión posterior del estándar (ASVS 5.0); sus identificadores no se mezclan
con los de 4.0.3. Cada fila se contrastó con el texto oficial del tag
`v4.0.3` y con el código/configuración de `f3940d7`.

Puntuación:

- **PASS = 1**
- **PARTIAL = 0.5**
- **FAIL = 0**
- **NV = 0**
- **N/A = excluido del denominador** solo con justificación verificable.

`Porcentaje = puntos obtenidos / requisitos aplicables × 100`. ASVS no
define por sí mismo un porcentaje oficial de certificación: este cálculo es
de la muestra evaluada y no del estándar completo.

La muestra sigue teniendo **56 filas** para no inflar ni deflactar el
denominador histórico. Es una evaluación de **Nivel 2**, que incluye los
requisitos L1 aplicables; la columna "Nivel" indica el nivel oficial de cada
fila. Una fila es **N/A** (14.5.3), por lo que el denominador aplicable es
**55**. No se eliminaron requisitos incumplidos.

### 2.2 Resultado

| Estado | Filas | Puntos |
|---|---:|---:|
| PASS | 41 | 41.0 |
| PARTIAL | 8 | 4.0 |
| FAIL | 6 | 0.0 |
| NV | 0 | 0.0 |
| N/A (excluida) | 1 | — |
| **Total** | **56** | **45.0 / 55** |

**Resultado corregido: `45.0 / 55 × 100 = 81.82 %`.**

El único **N/A** es **14.5.3 (CORS)**: la API no llama a `AddCors`/`UseCors`,
el cliente es una app Android no navegador y Swagger UI es same-origin. Se
excluye del denominador con esa justificación verificable; no se usa N/A para
ocultar un FAIL.

El histórico **85.71 %** no se conserva como resultado acreditado: provenía
de una matriz con identificadores y descripciones cruzados. Se conserva solo
como antecedente documental. El 65 % de la muestra provisional de 20
controles tampoco se fuerza: era una muestra distinta y no se usa como
resultado.

### 2.3 Correcciones de identificadores

| Fila histórica | Descripción histórica | Identificador oficial correcto | Tratamiento en esta matriz |
|---|---|---|---|
| 2.1.7 | "Sin truncar la contraseña" | L1 | 2.1.7 se evalúa como contraseñas filtradas (FAIL); 2.1.3 no forma parte de la muestra |
| 3.2.1 | "Tokens de 256 bits" | L1 | 3.2.1 se evalúa como token nuevo (PASS); 3.2.2 no forma parte de la muestra |
| 3.2.3 | "Hash del refresh en Mongo" | **3.2.3** es almacenamiento de sesión en navegador; el hash en reposo no es ese requisito | 3.2.3 no se retuvo; el hash en reposo se documenta en 3.5.2/2.10.3 fuera de la muestra |
| 3.3.2 | "Acciones sensibles revocan todas las sesiones" | **3.3.3** (revocar otras sesiones tras cambio de contraseña); **3.3.2** es reautenticación periódica | 3.3.3 se evalúa (PASS); 3.3.2 no forma parte de la muestra |
| 4.2.2 | "Control de acceso a nivel de registro" | L1 | 4.2.1 se evalúa (PARTIAL); 4.2.2 se evalúa como anti-CSRF (PASS) |
| 5.2.3 | "Nombre de archivo saneado" | **12.3.1** (path traversal); **5.2.3** es inyección SMTP/IMAP | 12.3.1 se evalúa (PASS); 5.2.3 no forma parte de la muestra |
| 12.2.1 | "Archivos escaneados contra malware" | L2 | 12.2.1 se evalúa como validación de contenido (PASS); 12.4.2 se evalúa como antivirus (FAIL) |
| 13.1.1 | "Mismo esquema de autenticación" | L1 | 13.1.1 se evalúa como parsers (PASS); 13.1.4 como autorización (PARTIAL) |
| 13.1.4 | "URL sin información sensible" | L2 | 13.1.3 se evalúa (PARTIAL); 13.1.4 se evalúa (PARTIAL) |
| 13.2.1 | "Content-Type requerido" | **13.2.5** (comprobar Content-Type); 13.2.1 es métodos HTTP válidos | 13.2.5 se evalúa (PASS); 13.2.1 no forma parte de la muestra |
| 13.2.3 | "Content-Type vs Accept" | L1 | 13.2.3 se evalúa como CSRF (PASS); 13.2.5 como Content-Type (PASS) |
| 13.4.1 | "Límite de consumo por endpoint" | **13.4.1** es GraphQL (límites de consulta); el consumo de recursos se evalúa en API4 | 13.4.1 no se retuvo; el control de consumo se documenta en API4 |
| 14.1.2 | "Sin cuentas por defecto" | **2.5.4** (cuentas por defecto); **14.1.2** son flags de compilador | 14.1.2 no se retuvo; 2.5.4 no forma parte de la muestra |
| 14.2.1 | "Dependencias sin vulnerabilidades" | L1 | 14.2.1 se evalúa como componentes actualizados (PASS) |
| 14.3.3 | "Cabeceras de seguridad" | L1 | 14.3.3 se evalúa como no revelar versión (PARTIAL); 14.4.1/14.4.4 cubren cabeceras |
| 14.4.1 | "No revela versión" | L1 | 14.4.1 se evalúa como Content-Type (PASS); 14.3.3 como versión (PARTIAL) |
| 14.5.1 | "CORS restrictivo" | **14.5.3** (CORS allowlist); 14.5.1 son métodos HTTP permitidos | 14.5.3 se evalúa (N/A justificado); 14.5.1 no forma parte de la muestra |

Además se incorporan **14.2.5** (SBOM) y **14.4.4** (`nosniff`), que no
estaban en la tabla histórica, y **12.4.2** (antivirus), que estaba mal
etiquetada como 12.2.1.

### 2.4 Matriz de 56 filas

| # ASVS | Descripción oficial (resumen) | Nivel | Aplicabilidad | Evidencia | Estado | Pts | Limitación |
|---|---|---|---|---|---|---|---|
| 1.1.1 | SDLC seguro con controles en todas las etapas | L2 | API backend | Specs por operación, `.claude/skills/revision-seguridad`, PR Quality Gate, CodeQL/Sonar/Semgrep/Gitleaks | PASS | 1.0 | Proceso documentado, no certificación formal |
| 1.2.1 | Cuentas únicas/especiales de bajo privilegio para componentes | L2 | API + migrador + Atlas | `Memoria.md` incidente 1: usuario Atlas compartido API/migrador | FAIL | 0.0 | No se separó la credencial de Atlas por componente |
| 1.4.1 | Puntos de aplicación confiables aplican control de acceso | L2 | API | `[Authorize]`, policies, `AdminAccessChecker`, pruebas de claim falso | PASS | 1.0 | La allowlist administrativa es la única capa para `/admin/*` |
| 1.5.1 | Requisitos de entrada/salida definidos por tipo y contenido | L2 | API | Specs M01–M15, DTOs `record`, validadores, OpenAPI | PASS | 1.0 | La completitud depende de la disciplina de specs |
| 1.6.1 | Política explícita de gestión y ciclo de vida de claves | L2 | API | AES-256-GCM para documentos; HMAC para URLs/códigos; clave JWT sin rotación | PARTIAL | 0.5 | No hay política de rotación de la clave JWT ni KMS/HSM |
| 1.7.1 | Formato y enfoque de logging común | L2 | API | `ILogger`, `GlobalExceptionHandler`, Application Insights/OpenTelemetry | PASS | 1.0 | Sin alertas automáticas (se evalúa en 1.7.2/observabilidad) |
| 1.9.1 | Cifrado de comunicaciones entre componentes | L2 | API + SaaS | HTTPS público, TLS a Atlas/Redis/SMTP/Cloudinary/Gemini/Expo; ingress interno HTTP dentro de Azure | PASS | 1.0 | Salto ingress→app es HTTP dentro de la red administrada |
| 1.14.1 | Segregación de componentes por nivel de confianza | L2 | API | Clean Architecture, identidad administrada, ACR, Container Apps; `ArchitectureTests` | PASS | 1.0 | Un solo servicio; no hay microsegmentación |
| 2.1.1 | Contraseñas de al menos 12 caracteres | L1 | API | `RegisterAccountService.cs:13` (`MinPasswordLength = 8`); `ConfirmPasswordResetService` | FAIL | 0.0 | Política de producto no aprobada para subir a 12 |
| 2.1.7 | Comprobar contraseñas contra filtraciones conocidas | L1 | API | 0 referencias a HaveIBeenPwned/lista de filtradas en `src/` | FAIL | 0.0 | No implementado |
| 2.1.9 | Sin reglas de composición que limiten caracteres | L1 | API | Solo longitud 8–128; sin exigencia de mayúscula/dígito/símbolo | PASS | 1.0 | La longitud mínima se evalúa en 2.1.1 |
| 2.2.1 | Antiautomatización contra fuerza bruta y credential stuffing | L1 | API | `AuthRateLimitTests`; 8 políticas; límites por IP y por cuenta | PASS | 1.0 | Umbrales provisionales; no hay CAPTCHA/lockout |
| 2.4.1 | Hash de contraseña aprobado con salt y coste | L2 | API | `AspNetCorePasswordHasher` PBKDF2-HMACSHA256; pruebas de identidad | PASS | 1.0 | El coste no se revisó contra hardware actual |
| 2.5.1 | Secreto de recuperación no se envía en claro | L1 | API | Token opaco de 256 bits, hash SHA-256, enlace HTTPS; `ConfirmPasswordResetService` | PASS | 1.0 | El enlace usa GitHub Pages como página estática |
| 2.5.5 | Notificar al usuario cuando cambia un factor de autenticación | L1 | API | `ConfirmPasswordResetService` revoca sesiones, pero no envía correo de notificación | FAIL | 0.0 | No hay notificación de cambio de contraseña |
| 3.2.1 | Nuevo token de sesión al autenticar | L1 | API | Login/refresh emiten tokens nuevos; `RefreshEndpointTests`, `FullAuthFlowTests` | PASS | 1.0 | El refresh reutilizado se detecta y revoca la familia |
| 3.3.1 | Logout/expiración invalidan el token de sesión | L1 | API | `LogoutEndpointTests`; denylist Redis + Mongo; `LogoutService` | PASS | 1.0 | Redis caído usa Mongo como respaldo autoritativo |
| 3.3.3 | Opción de terminar otras sesiones tras cambio de contraseña | L2 | API | `ConfirmPasswordResetService` revoca todas las sesiones; `PasswordRecoveryEndpointTests` | PASS | 1.0 | Aplica al flujo de recuperación; no hay cambio de contraseña autenticado separado |
| 3.5.2 | Tokens de sesión en lugar de secretos/API keys estáticas | L2 | API | JWT de acceso + refresh opaco; no hay API keys de usuario | PASS | 1.0 | Integraciones usan secretos de servicio, no sesiones de usuario |
| 4.1.1 | Control de acceso en capa de servicio confiable | L1 | API | `[Authorize]`, policies, `AdminAccessChecker`, pruebas 401/403 | PASS | 1.0 | Allowlist administrativa sin MFA |
| 4.1.3 | Principio de mínimo privilegio | L1 | API | Policies por operación; autosuspensión bloqueada; autoedición de admin permitida | PARTIAL | 0.5 | `EditAccountService` no bloquea `caller == target` |
| 4.2.1 | Protección IDOR/BOLA en creación/lectura/edición/borrado | L1 | API | Pruebas de recurso ajeno en propiedades, renta, reparaciones, chat, ocupación, fotos | PARTIAL | 0.5 | 9 operaciones autenticadas sin prueba negativa dedicada |
| 4.2.2 | Anti-CSRF para funcionalidad autenticada | L1 | API + Swagger | API usa Bearer, no cookies; Swagger usa antiforgery + `__Host-`; `CookieNoSeAceptaEnRutasDeApi` | PASS | 1.0 | Swagger es la única superficie con cookies |
| 4.3.1 | MFA en interfaces administrativas | L1 | API | `/admin/*` solo allowlist `Admin__AccountIds`; sin segundo factor | FAIL | 0.0 | No implementado |
| 5.1.1 | Defensa contra HTTP parameter pollution | L1 | API | Binding de ASP.NET Core; sin prueba dedicada de parámetros duplicados | PARTIAL | 0.5 | No hay validación explícita de duplicados |
| 5.1.3 | Validación positiva (allowlist) de toda entrada | L1 | API | DTOs, enums estrictos, validadores de Application/Domain, OpenAPI | PASS | 1.0 | Cobertura por operación, no un esquema JSON formal global |
| 5.3.3 | Escape de salida contra XSS reflejado/almacenado/DOM | L1 | API | API JSON; sin render HTML de datos de usuario; Swagger con CSP propia | PASS | 1.0 | Swagger UI usa `unsafe-inline` aceptado |
| 5.5.3 | Deserialización de datos no confiables evitada/protegida | L1 | API | `System.Text.Json`; sin `BinaryFormatter` en producción; fixture de Semgrep | PASS | 1.0 | Dependencias de terceros no revisadas una por una |
| 7.1.1 | No registrar credenciales ni datos de pago | L1 | API | Revisión CodeQL; logs de bitácora sin ids; `MongoAdminAuditRepository` | PASS | 1.0 | No hay prueba automatizada de contenido de logs |
| 7.1.2 | No registrar otros datos sensibles | L1 | API | Logs con TraceId; sin correo/teléfono en errores; revisión manual | PASS | 1.0 | Cobertura por revisión, no por prueba de cada logger |
| 7.4.1 | Mensaje genérico ante error inesperado/sensible | L1 | API | `GlobalExceptionHandler` + `ProblemDetails`; pruebas `ProblemDetailsTests` | PASS | 1.0 | El `TraceId` se expone para soporte |
| 7.4.3 | Manejador de último recurso para excepciones | L2 | API | `UseExceptionHandler`/`GlobalExceptionHandler`; `GlobalExceptionHandlerTests` | PASS | 1.0 | — |
| 8.1.1 | Protección de datos sensibles en cachés de servidor | L2 | API | Output cache solo rutas públicas; datos privados `no-store`; `Cache-Control` | PARTIAL | 0.5 | No hay inventario formal de datos sensibles por caché |
| 8.2.1 | Cabeceras anti-caché para datos sensibles en navegador | L1 | API | `Cache-Control: no-store` en datos privados; `OutputCacheEndpointTests` | PASS | 1.0 | Swagger tiene su propia política |
| 8.3.4 | Identificación de datos sensibles y política de tratamiento | L1 | API | Documentos de verificación cifrados; clasificación en specs/README | PASS | 1.0 | No hay inventario centralizado de datos personales |
| 8.3.7 | Cifrado con confidencialidad e integridad para datos sensibles | L2 | API | AES-256-GCM para documentos; HMAC para URLs/códigos | PASS | 1.0 | Campos básicos de `cuentas` no se cifran a nivel de campo |
| 9.1.1 | TLS para toda conectividad de cliente, sin fallback inseguro | L1 | API | `allowInsecure: false`; HSTS; `curl` producción 301→HTTPS | PASS | 1.0 | Certificado administrado por Azure |
| 9.1.2 | Solo cipher suites fuertes y modernas | L1 | API | Terminación TLS gestionada por Azure Container Apps | PASS | 1.0 | No se ejecutó un escáner TLS externo en esta revisión |
| 9.1.3 | Solo versiones TLS recomendadas (1.2/1.3) | L1 | API | Plataforma Azure gestionada; TLS 1.2+ | PASS | 1.0 | No se auditó la configuración del borde con herramienta externa |
| 12.1.1 | No aceptar archivos grandes que agoten almacenamiento | L1 | API | `MaxBytesPerPhoto = 5 MB`, `MaxRequestBytes = 52 MB`, `RequestSizeLimit` | PASS | 1.0 | Límite por foto, no cuota global por cuenta |
| 12.2.1 | Validar el tipo de archivo por su contenido | L2 | API | `UnitPhotoValidator.DetectContentType` (magic bytes JPEG/PNG) + `ImageContentInspector` | PASS | 1.0 | Solo JPEG/PNG; PDF de documentos tiene validador propio |
| 12.3.1 | No usar metadatos de nombre de archivo del usuario en el sistema | L1 | API | `PhotoReference` opaco; `storageKey` generado por el servidor | PASS | 1.0 | — |
| 12.4.2 | Archivos de origen no confiable escaneados con antivirus | L1 | API | 0 referencias a antivirus/ClamAV/malware en `src/` | FAIL | 0.0 | Solo validación de tipo/integridad, no antimalware |
| 12.5.2 | Solicitudes directas a archivos subidos no se ejecutan como HTML/JS | L1 | API | Proxy `GET /fotos/{photoRef}` devuelve imagen; solo JPEG/PNG; `nosniff` | PASS | 1.0 | Cloudinary entrega el binario, no HTML |
| 13.1.1 | Mismos encodings/parsers en todos los componentes | L1 | API | `System.Text.Json`, ASP.NET Core, sin parsers alternativos | PASS | 1.0 | — |
| 13.1.3 | URLs de API sin información sensible (claves, tokens) | L1 | API | Tokens solo en `Authorization`; ZAP detectó correo en `?buscar=` administrativo | PARTIAL | 0.5 | Hallazgo informativo aceptado; no hay token en URL |
| 13.1.4 | Autorización en URI y a nivel de recurso | L2 | API | Policies + comprobaciones de pertenencia; 9 operaciones sin prueba negativa dedicada | PARTIAL | 0.5 | Cobertura de pruebas incompleta |
| 13.2.3 | Servicios REST con cookies protegidos contra CSRF | L1 | API + Swagger | Swagger: antiforgery, `__Host-`, SameSite=Strict; API no acepta cookies | PASS | 1.0 | Solo aplica a Swagger |
| 13.2.5 | Comprobar el Content-Type entrante esperado | L2 | API | ASP.NET Core devuelve 415; `OpenApiMultipartContractTests` | PASS | 1.0 | No hay prueba 415 para todas las rutas |
| 14.2.1 | Componentes actualizados con dependency checker | L1 | API + imagen | `dependency-scan` 0 High/Critical; Trivy 0 Critical/High con fix; Dependabot 0 alertas | PASS | 1.0 | 84 MEDIUM y 12 LOW residuales sin fix |
| 14.2.5 | SBOM de todas las bibliotecas de terceros | L2 | Imagen | CycloneDX 1.7, 223 componentes, SHA-256 `23c3e80d...`; run `47404272389` | PASS | 1.0 | No firmado ni adjunto al manifiesto OCI |
| 14.3.2 | Modos debug deshabilitados en producción | L1 | API | `ASPNETCORE_ENVIRONMENT=Production`; `ProblemDetails` genérico; Swagger protegido | PASS | 1.0 | Swagger habilitado es superficie adicional, no debug |
| 14.3.3 | Respuestas HTTP sin información detallada de versión | L1 | API | `Server: Kestrel` y `X-UniHome-Version: 1.11.0` visibles | PARTIAL | 0.5 | Se decidió conservar la versión para trazabilidad |
| 14.4.1 | Content-Type en toda respuesta, con charset seguro | L1 | API | ASP.NET Core fija `application/json; charset=utf-8`; imágenes con su tipo | PASS | 1.0 | No se probó cada código de error |
| 14.4.4 | `X-Content-Type-Options: nosniff` en todas las respuestas | L1 | API | `Program.cs:916`; `UnitPhotosController` también lo fija | PASS | 1.0 | — |
| 14.5.3 | CORS con allowlist estricta, sin `null` | L1 | API | No hay `AddCors`/`UseCors`; app Android no navegador; Swagger same-origin | N/A | — | N/A justificado: no se emite CORS; si se habilita, deberá allowlist |

### 2.5 Limitaciones de la matriz ASVS

- Es una **muestra de 56 filas** de Nivel 2, no el checklist completo de
  ASVS 4.0.3 (~200 verificaciones). No se declara cumplimiento integral L2.
- La evaluación es documental y de código; no sustituye una auditoría ASVS
  formal con evidencia independiente.
- Algunas filas se marcan PARTIAL porque el control existe pero no tiene
  prueba negativa por operación o inventario formal.
- La edición 5.0 de ASVS existe y tiene otra numeración; no se mezcló con
  4.0.3.
- El resultado **81.82 %** es el recalculado de esta muestra; el **85.71 %**
  histórico queda como antecedente no acreditado.

---

## 3. Referencias verificables

- OWASP API Security Top 10 2023:
  <https://owasp.org/API-Security/editions/2023/en/0x11-t10/>
- OWASP ASVS v4.0.3:
  <https://github.com/OWASP/ASVS/tree/v4.0.3>
- Run de producción `47404272389` (commit `f3940d7`):
  <https://github.com/unihome0412/unihome-backend/actions/runs/47404272389>
- Run histórico DAST/RESTler `47233144396` (commit `0c3afd9`):
  <https://github.com/unihome0412/unihome-backend/actions/runs/47233144396>
- PR #95: <https://github.com/unihome0412/unihome-backend/pull/95>
- PR #99: <https://github.com/unihome0412/unihome-backend/pull/99>
- PR #100: <https://github.com/unihome0412/unihome-backend/pull/100>

---

*Documento de auditoría documental. No es una certificación OWASP, no es un
pentest y no declara seguridad bancaria. Se actualiza en el mismo PR que
cambie los controles que describe.*