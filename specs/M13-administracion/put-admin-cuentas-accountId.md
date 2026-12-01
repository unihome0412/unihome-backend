# `PUT /api/v1/admin/cuentas/{accountId}`

| Campo | Valor |
|---|---|
| Módulo | M13 – Administración de cuentas |
| HU | HU-074 |
| Operación OpenAPI | `PUT /api/v1/admin/cuentas/{accountId}` |
| Controlador | `src/UniHome.Api/Controllers/AdminCuentasController.cs` → `Edit` (EP-M13-03) |

## Autenticación y autorización

Policy **Admin** a nivel de clase (ver [`get-admin-cuentas.md`](get-admin-cuentas.md)).
**Parcialmente cerrado en el Bloque 4:** `EditAccountService.EditAsync`
ahora recibe `callerAccountId` (del claim `sub`, nunca del cuerpo) y lo usa
para registrar en `bitacora_admin` (M13-001) quién hizo el cambio y qué
campos tocó (nunca los valores reales de correo/nombre). **Sigue sin
existir una restricción que impida que un administrador edite su propia
cuenta** — a diferencia de `PUT .../estado` (autosuspensión, sí bloqueada)
y de la autoeliminación (`DeleteAccountResult.AdminCannotSelfDelete`),
editar el propio nombre/correo no tiene un efecto destructivo equivalente
(no revoca sesiones, no saca nada del contenido público), así que no se
incluyó en el alcance explícito de este bloque; queda como hallazgo menor
documentado, no corregido.

## Request

Parámetro de ruta `accountId` (`Guid`). Body JSON `EditarCuentaRequest`
con `NombreCompleto` y `Correo`. `RequestSizeLimit(8 * 1024)`.

## Response

`200 OK` con `AdminCuentaResponse.FromDomain(value)`.

## Validaciones

- `accountId` debe existir; si no, `404`.
- `Correo` se normaliza y valida con `EmailAddress.Create`; si es
  inválido, `400` sobre el campo `correo`.
- `NombreCompleto`/`Correo` se validan también en `Account.EditProfile`
  (reglas de dominio); error de argumento → `400` sobre el campo
  correspondiente (`correo` o `nombreCompleto`).
- El nuevo correo no puede coincidir con el de **otra** cuenta
  (`DuplicateEmailException` → `400` sobre `correo`); el propio correo
  sin cambios se acepta explícitamente
  (`Editar_ConElMismoCorreoPropio_DebePermitirlo`... — nombre de prueba
  real: `EditAsync_ConElMismoCorreoPropio_DebePermitirlo`).

## Códigos de error

| Código | Causa |
|---|---|
| 400 | Correo inválido, nombre inválido, o correo ya usado por otra cuenta. |
| 401 | Sin sesión válida. |
| 403 | La cuenta no tiene privilegio administrativo. |
| 404 | La cuenta objetivo no existe. |
| 409 | La cuenta cambió entre la lectura y la escritura (versión optimista obsoleta). |
| 413 | Solicitud excede 8 KB. |
| 503 | Preflight de esquema Mongo fallido. |

## Reglas de negocio

- Reutiliza `cuentas` (`M01-001`) para el propio cambio; sin migración
  nueva para esta operación en sí (la bitácora del Bloque 4 usa `M13-001`,
  compartida con suspender/reactivar/eliminar).
- No dispara revocación de sesiones (a diferencia de suspender): editar
  nombre/correo no invalida el token de acceso ya emitido en esta
  implementación actual.
- **Bloque 4:** si el correo cambia, se resetea `IsEmailConfirmed` y se
  emite/envía un verificador nuevo (ver HU-074 en Memoria.md); el correo
  nuevo nunca heredaba la confirmación del anterior antes de este cierre.

## Controles de seguridad aplicados

- Autorización por función en `/admin/*`.
- Unicidad de correo verificada en escritura (`DuplicateEmailException`),
  no solo en el documento inicial.
- **Bitácora de auditoría (Bloque 4):** cada edición exitosa registra en
  `bitacora_admin` quién la hizo (`callerAccountId`) y qué campos cambiaron
  (`"campos: correo, nombre"`), nunca los valores reales.
- **Gap menor sin cerrar (documentado, no corregido):** no hay restricción
  de que un administrador no pueda editarse a sí mismo; se evaluó y se
  dejó fuera de alcance porque editar el propio nombre/correo no tiene un
  efecto destructivo equivalente al de autosuspenderse o autoeliminarse.

## Pruebas que la cubren

- Unitarias: `tests/UniHome.UnitTests/Application/EditAccountServiceTests.cs`
  (`EditAsync_ConDatosValidos_ActualizaNombreYCorreo`,
  `EditAsync_CuentaInexistente_DevuelveNotFound`,
  `EditAsync_ConCorreoInvalido_DevuelveValidationFailed`,
  `EditAsync_ConNombreInvalido_DevuelveValidationFailed`,
  `EditAsync_ConCorreoYaUsadoPorOtraCuenta_DevuelveValidationFailed`,
  `EditAsync_ConElMismoCorreoPropio_DebePermitirlo`).
- Integración: `tests/UniHome.IntegrationTests/AdminCuentasEndpointTests.cs`
  (`Editar_ComoAdmin_DebeActualizarNombreYCorreo`,
  `Editar_ConCorreoYaUsado_DebeResponder400`,
  `Editar_CuentaInexistente_DebeResponder404`,
  `Editar_SinPrivilegioAdministrativo_DebeResponder403`).
- Seguridad: cubierto por el recorrido dinámico de ZAP y la gramática
  RESTler sobre el documento OpenAPI. **No se encontró ninguna prueba que
  verifique que un administrador no puede editarse a sí mismo**, porque
  esa restricción no existe todavía en el código (ver "Controles de
  seguridad aplicados").
