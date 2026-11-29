# `POST /api/v1/auth/logout`

| Campo | Valor |
|---|---|
| Módulo | M01 – Autenticación y cuenta |
| HU | HU-005 |
| Operación OpenAPI | `POST /api/v1/auth/logout` |
| Controlador | `src/UniHome.Api/Controllers/AuthController.cs` → `Logout` (EP-M01-05) |

## Autenticación y autorización
Requiere `Authorization: Bearer` (`[Authorize]`). Usa los claims `sub` (cuenta) y `sid` (sesión) del propio JWT; no acepta un identificador de sesión enviado por el cliente.

## Request
Sin body. Requiere cabecera `Authorization: Bearer <jwt>`.

## Response
`204 No Content`, sin cuerpo. Cabecera `Cache-Control: no-store`.

## Validaciones
- Claims `sub`/`sid` deben parsear como `Guid` en formato `"N"`; si no, `401`.

## Códigos de error
| Código | Causa |
|---|---|
| 401 | Token inválido/ausente, sesión inexistente, o sesión revocada que ya no puede alcanzar el controlador. |
| 413 | Cuerpo > 8 KB (no aplica cuerpo, defensivo). |
| 503 | Dependencia no disponible. |

## Reglas de negocio
- **Revoca únicamente la sesión del dispositivo actual** (a diferencia de la eliminación de cuenta, que revoca todas las sesiones).
- Revoca la sesión en MongoDB y denylistea el `sid` en Redis. MongoDB es autoritativa: el middleware valida en cada petición la sesión durable (`revokedAt`, titular y expiración); Redis solo permite denegar antes si ya contiene el bloqueo. La ausencia o pérdida de la clave Redis no concede acceso. Si MongoDB no puede verificar la sesión, responde `503`, no `401`.
- Si una solicitud concurrente o reintentada alcanza el servicio con la sesión ya revocada y perteneciente a la misma cuenta, el servicio la considera idempotente y reescribe la denylist. Una sesión de otra cuenta o inexistente sigue devolviendo `401`. Si el middleware ya observó la sesión revocada, el reintento responde `401`: el cliente debe interpretarlo como sesión ya cerrada, no como un fallo que exija conservar tokens.

## Controles de seguridad aplicados
- Requiere Bearer válido; usa claims del propio token, nunca un id de sesión del cliente (evita que un usuario cierre la sesión de otro).
- `Cache-Control: no-store`.

## Pruebas que la cubren
- Unitarias: `tests/UniHome.UnitTests/Application/LogoutServiceTests.cs`.
- Integración: `tests/UniHome.IntegrationTests/LogoutEndpointTests.cs`, `tests/UniHome.IntegrationTests/FullAuthFlowTests.cs`.
- Seguridad: recorrido dinámico de ZAP; esta ruta además está en el set `AUTHENTICATED_OPERATIONS` de `tools/ci/zap_dast.py` como caso explícito de operación autenticada relevante para el DAST.
