# `POST /api/v1/dispositivos/push-token`

| Campo | Valor |
|---|---|
| Módulo | M14 – Dispositivos (notificaciones push) |
| HU | Notificaciones push en la app móvil (Expo + FCM V1) |
| Operación OpenAPI | `POST /api/v1/dispositivos/push-token` |
| Controlador | `src/UniHome.Api/Controllers/DevicesController.cs` → `RegisterPushToken` (`RegisterPushTokenService.RegisterAsync`) |

## Autenticación y autorización

`[Authorize]` (Bearer JWT obligatorio). El `accountId` se toma **siempre** del token; el body nunca lo recibe. Sin sesión válida responde `401`.

## Request

Body JSON `RegistrarPushTokenRequest`:

```json
{
  "token": "ExponentPushToken[xxxxxxxxxxxxxxxxxxxxxx]",
  "plataforma": "android"
}
```

- `token`: `ExpoPushToken` emitido por `expo-notifications`. Formato aceptado: `ExponentPushToken[...]` o `ExpoPushToken[...]`, con 1 a 200 caracteres `[A-Za-z0-9_-]` entre corchetes.
- `plataforma`: `"android"` o `"ios"` (sin distinguir mayúsculas).
- `[RequestSizeLimit(2 KB)]`.

## Response

`204 No Content`. `Cache-Control: no-store`.

## Validaciones

| Campo | Regla | Error |
|---|---|---|
| `token` | Obligatorio y con el formato de `DevicePushToken.IsValidToken`. | `400` |
| `plataforma` | Obligatoria, `android` o `ios`. | `400` |

## Códigos de error

| Código | Causa |
|---|---|
| 400 | `token` vacío o con formato inválido, o `plataforma` fuera de `android`/`ios`. |
| 401 | Sesión inválida o ausente. |
| 413 | El cuerpo de la solicitud excede 2 KB. |
| 429 | Más de 20 registros por cuenta en 60 segundos. |
| 503 | MongoDB no disponible, o la colección `dispositivos_push` sin la migración `M14-001` aplicada (fail-closed). |

## Reglas de negocio

- **Upsert por token.** El token es la llave (`_id` de `dispositivos_push`): registrar el mismo token otra vez solo actualiza `plataforma` y `actualizadoEn`.
- **Reasignación entre cuentas.** Si el token ya estaba ligado a otra cuenta (mismo teléfono, otra sesión), pasa a la cuenta del JWT actual. La cuenta anterior deja de recibir notificaciones en ese teléfono.
- **Tope por cuenta.** Una cuenta conserva como máximo `RegisterPushTokenService.MaxTokensPerAccount` (10) tokens; al superarlo se eliminan los más antiguos por `actualizadoEn`.
- **Contenido del aviso de chat.** `title`: `Nuevo mensaje de <nombre>`; `body`: `Toca para ver el mensaje`; `data`: `conversationId`, `otherName`, `unitTitle` (se omite si la unidad ya no existe). La app abre `ChatThread` con `conversationId`.
- **Uso.** Al enviar un mensaje de chat (`POST /api/v1/conversaciones/{conversationId}/mensajes`) se encola una notificación push para el otro participante. El envío se hace en segundo plano (`PushNotificationWorker`) con un `POST` a `https://exp.host/--/api/v2/push/send`: si Expo falla o tarda, el mensaje ya quedó guardado y la respuesta del chat no cambia.
- **Limpieza automática.** Si Expo responde `DeviceNotRegistered` para un token, se elimina de `dispositivos_push`.
- **Cascada.** `DELETE /api/v1/cuentas/mi-cuenta` borra todos los tokens de la cuenta.

## Controles de seguridad aplicados

- Aislamiento por `accountId` del JWT (sin `accountId` en el body; mitiga BOLA).
- Validación estricta del formato del token (evita guardar contenido arbitrario o enviar a destinos que no sean Expo).
- Límite de frecuencia por cuenta con el `IDistributedRateLimiter` compartido (20 por minuto, fail-open si el almacén no está disponible, igual que el chat).
- `RequestSizeLimit` de 2 KB y `Cache-Control: no-store`.
- El backend **no** guarda credenciales de Firebase: Expo entrega vía FCM V1 con la llave subida a `expo.dev`. `Push:ExpoAccessToken` es opcional (solo si se activa "Enhanced Push Security" en Expo) y se lee de configuración, nunca del repositorio.
- Los logs del envío nunca incluyen el token ni el texto del mensaje.
- Privacidad: el aviso **no lleva el texto del mensaje**. A Expo y FCM solo viajan `title` = `Nuevo mensaje de <nombre>`, `body` fijo `Toca para ver el mensaje` y `data` = `conversationId`, `otherName` (nombre visible) y `unitTitle` (tipo y ocupación de la unidad, p. ej. `Habitación Individual`; nunca dirección). Nunca se envía correo ni teléfono.

## Revisión de seguridad (PR #87, `revision-seguridad`)

| OWASP API | Resultado |
|---|---|
| API1 BOLA | `accountId` solo del JWT. La baja filtra por token **y** cuenta: un token ajeno no se borra y la respuesta es igual (`Eliminar_TokenDeOtraCuenta_Responde204SinBorrarlo`). |
| API2 Autenticación | `[Authorize]` en ambas operaciones y `security: Bearer` en el OpenAPI real (`OpenApi_DebeIncluirRegistroYBajaDeTokenPushConBearerYBody`); `401` sin sesión (`SinSesion_AmbasOperaciones_Responden401`). |
| API3 Asignación masiva | DTOs `record` con solo `token`/`plataforma`; un `accountId` extra en el body se ignora (`Registrar_IgnoraCualquierAccountIdEnElBody`). |
| API4 Consumo de recursos | `RequestSizeLimit` 2 KB (`413`), 20 registros/min y 10 tokens por cuenta, cola acotada a 1000 avisos. |
| API5 Autorización por función | No aplica: no es ruta `/admin`. |
| API8 Configuración | `no-store` también desde el middleware global para `/api/v1/dispositivos` (cubre `400`/`401`); endpoint de Expo solo desde configuración y solo `https` (sin SSRF). |
| Inyección NoSQL | Token validado con regex estricta y consultas con `Builders<>.Filter` tipados. |
| Datos personales | El aviso no lleva el texto del mensaje (`FlujoCompleto_ElTextoDelMensajeDeChatNuncaLlegaAlJsonQueSeEnviaAExpo`); nunca correo ni teléfono; los logs no incluyen tokens ni contenido. |

**Riesgo aceptado (bajo):** registrar un token ya ligado a otra cuenta lo reasigna. Es el comportamiento esperado cuando otra persona inicia sesión en el mismo teléfono. Para abusarlo, un atacante necesitaría el ExpoPushToken de la víctima (un secreto del dispositivo). Lo peor que lograría es que ese teléfono deje de recibir los avisos de la víctima y reciba avisos de la cuenta del atacante; nunca recibe los avisos de la víctima. Endurecimiento posible a futuro: ligar el token a la sesión que lo registró.

## Configuración

| Clave | Valor por defecto | Uso |
|---|---|---|
| `Push:Enabled` | `true` en `appsettings.json`, `false` en `appsettings.Development.json` | Apaga el envío (DAST/RESTler en CI corren en `Development`). Los endpoints siguen guardando tokens. |
| `Push:ExpoAccessToken` | vacío | Opcional, `Authorization: Bearer` hacia Expo. |
| `Push:Endpoint` | `https://exp.host/--/api/v2/push/send` | Solo se acepta `https`. |
| `Push:TimeoutSeconds` | `10` | Tiempo máximo por llamada a Expo. |

## Pruebas que la cubren

- Unitarias: `tests/UniHome.UnitTests/Domain/DevicePushTokenTests.cs`, `tests/UniHome.UnitTests/Application/RegisterPushTokenServiceTests.cs`, `tests/UniHome.UnitTests/Application/PushNotificationDispatcherTests.cs` (incluye `FlujoCompleto_ElTextoDelMensajeDeChatNuncaLlegaAlJsonQueSeEnviaAExpo`), `tests/UniHome.UnitTests/Infrastructure/ExpoPushNotificationSenderTests.cs`.
- Integración: `tests/UniHome.IntegrationTests/DevicesEndpointTests.cs` (registro, reasignación, `400`, `401`, `413`, y entrega de la notificación push al enviar un mensaje de chat).
- OpenAPI: `tests/UniHome.IntegrationTests/OpenApiTests.cs` (conteo de operaciones del catálogo).
- Seguridad: cubierta dinámicamente por el DAST (`tools/ci/zap_dast.py`) y RESTler sobre el documento OpenAPI real.
