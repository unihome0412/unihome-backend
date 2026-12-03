# `DELETE /api/v1/dispositivos/push-token`

| Campo | Valor |
|---|---|
| Módulo | M14 – Dispositivos (notificaciones push) |
| HU | Notificaciones push en la app móvil (Expo + FCM V1) |
| Operación OpenAPI | `DELETE /api/v1/dispositivos/push-token` |
| Controlador | `src/UniHome.Api/Controllers/DevicesController.cs` → `UnregisterPushToken` (`UnregisterPushTokenService.UnregisterAsync`) |

## Autenticación y autorización

`[Authorize]` (Bearer JWT obligatorio). Solo elimina el token si pertenece a la cuenta del JWT; nunca recibe `accountId` del cliente.

## Request

Body JSON `EliminarPushTokenRequest` (la app móvil lo envía en el body del `DELETE`):

```json
{
  "token": "ExponentPushToken[xxxxxxxxxxxxxxxxxxxxxx]"
}
```

`[RequestSizeLimit(2 KB)]`.

## Response

`204 No Content`, exista o no el token. `Cache-Control: no-store`.

## Validaciones

| Campo | Regla | Error |
|---|---|---|
| `token` | Obligatorio y con el formato de `DevicePushToken.IsValidToken`. | `400` |

## Códigos de error

| Código | Causa |
|---|---|
| 400 | `token` vacío o con formato inválido. |
| 401 | Sesión inválida o ausente. |
| 413 | El cuerpo de la solicitud excede 2 KB. |
| 503 | MongoDB no disponible o la migración `M14-001` sin aplicar (fail-closed). |

## Reglas de negocio

- **Baja idempotente:** responde `204` aunque el token no existiera.
- **Sin efecto sobre otras cuentas:** si el token está ligado a otra cuenta, no se borra y la respuesta sigue siendo `204`, para no revelar a quién pertenece.
- La app lo llama al cerrar sesión y antes de eliminar la cuenta, para que el teléfono deje de recibir notificaciones de la cuenta anterior. `DELETE /api/v1/cuentas/mi-cuenta` además borra en cascada todos los tokens de la cuenta.

## Controles de seguridad aplicados

- Filtro por `accountId` del JWT y por token en la misma operación (mitiga BOLA: una cuenta no puede desvincular el teléfono de otra).
- Respuesta idéntica exista o no el token (sin enumeración).
- `RequestSizeLimit` de 2 KB y `Cache-Control: no-store`.

## Pruebas que la cubren

- Unitarias: `tests/UniHome.UnitTests/Application/RegisterPushTokenServiceTests.cs` (casos de `UnregisterPushTokenService`), `tests/UniHome.UnitTests/Application/DeleteAccountServiceTests.cs` (cascada de tokens).
- Integración: `tests/UniHome.IntegrationTests/DevicesEndpointTests.cs` (baja propia, baja de token ajeno sin efecto, `400`, `401`).
- Seguridad: cubierta dinámicamente por el DAST (`tools/ci/zap_dast.py`) y RESTler sobre el documento OpenAPI real.
