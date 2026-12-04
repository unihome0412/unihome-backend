# Operaciones auxiliares de Swagger (fuera del catálogo de negocio)

Estas seis rutas existen para operar la documentación interactiva. No forman
parte de las 80 operaciones de negocio del OpenAPI (`/openapi/v1.json`) porque
están marcadas con `ApiExplorerSettings(IgnoreApi = true)`; esa exclusión es
deliberada y no un hueco de contrato. Su comportamiento se verificó contra el
código y las pruebas reales, no por inferencia.

## Controles comunes

- **Swagger apagado:** si `Api:EnableSwagger=false`, todas responden `404`
  antes de evaluar credenciales o cookies (`SwaggerLoginController.cs:58-61,
  91-94, 140-143, 155-158`; `SwaggerSessionController.cs:39-42, 64-67`).
- **HTTPS:** el controlador de login/logout usa `[SwaggerRequireHttps]`; las
  rutas de sesión heredan la política de la aplicación y no emiten cookies
  fuera de HTTPS (la cookie es `__Host-`, `Secure`, `HttpOnly`,
  `SameSite=Strict`, `Path=/`, 15 minutos).
- **Permiso documental:** solo administradores (`Admin:AccountIds`) o lectores
  de `DocumentationAccess:AccountIds`. Un usuario autenticado sin permiso
  recibe `403`; sin sesión, `401`. No se confía en claims de rol.
- **CSRF:** los formularios exigen antiforgery y cookie `__Host-`. Las rutas
  Bearer (`/api/v1/auth/swagger-session`) no usan formularios.
- **Cookies:** `SwaggerAccessCookie` emite un ticket HMAC de corta vida; el
  JWT nunca se guarda en la cookie ni se devuelve al navegador.
- **Rate limit:** `POST /swagger/login` comparte la política `auth-login`
  (Redis, fail-closed si el almacén no responde: `503`).

## Matriz

| Operación | Acceso | Condiciones | Respuestas | Pruebas |
|---|---|---|---|---|
| `GET /swagger/login` | Anónimo | `EnableSwagger=true`; emite tokens antiforgery; si ya hay cookie documental válida redirige a `/swagger`. | `200` HTML; `302` a `/swagger`; `404` si Swagger está apagado. | `SwaggerAccessTests`, `SwaggerBrowserLoginTests`, `SwaggerUiTests` |
| `POST /swagger/login` | Anónimo + rate limit | `EnableSwagger=true`; `Content-Type` de formulario; antiforgery válido; credenciales válidas vía `LoginService`; cuenta con permiso documental. Mensaje genérico para credenciales inválidas, cuenta no habilitada o sin permiso. | `302` a `/swagger`; `400` HTML si antiforgery falla; `401` HTML si credenciales/permiso fallan; `429`/`503` del rate limit; `404` si Swagger está apagado. | `SwaggerAccessTests`, `SwaggerBrowserLoginTests`, `AuthRateLimitTests` |
| `GET /swagger/logout` | Cookie documental | `EnableSwagger=true`; exige `SwaggerAccess`; muestra formulario de confirmación con antiforgery. | `200` HTML; `401`/`403` sin permiso; `404` si Swagger está apagado. | `SwaggerAccessTests` |
| `POST /swagger/logout` | Cookie documental | `EnableSwagger=true`; exige `SwaggerAccess` y antiforgery; borra la cookie. | `302` a `/swagger/login?logout=1`; `400` HTML si antiforgery falla; `401`/`403` sin permiso; `404` si Swagger está apagado. | `SwaggerAccessTests`, `SwaggerBrowserLoginTests` |
| `POST /api/v1/auth/swagger-session` | Bearer JWT o cookie documental | `EnableSwagger=true`; exige `SwaggerAccess`; el `sub` del JWT debe ser un GUID; no recibe credenciales ni cuerpo. Canjea el Bearer por la cookie de corta vida. | `204`; `401` sin sujeto válido; `403` sin permiso; `404` si Swagger está apagado. | `SwaggerAccessTests`, `SwaggerForwardedHeadersTests`, `SwaggerTrustedProxyApiFactory` |
| `DELETE /api/v1/auth/swagger-session` | Bearer JWT o cookie documental | `EnableSwagger=true`; exige `SwaggerAccess`; borra la cookie. | `204`; `401`/`403` sin permiso; `404` si Swagger está apagado. | `SwaggerAccessTests` |

## Por qué no están en `specs/`

`SpecsCoverageTests` exige una spec por cada operación publicada en el OpenAPI
real. Estas seis rutas están excluidas del documento por diseño
(`IgnoreApi = true`) y se documentan aquí. Añadirlas a `specs/` sin publicarlas
haría creer que forman parte del contrato de negocio; publicarlas cambiaría el
catálogo que consume Android y rompería la cobertura 80/80. No se modificó esa
protección.
