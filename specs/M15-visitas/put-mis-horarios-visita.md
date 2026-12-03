# `PUT /api/v1/mis-horarios-visita`

| Campo | Valor |
|---|---|
| Módulo | M15 – Visitas a unidades |
| HU | El arrendador define su horario de visitas (contrato acordado con el equipo móvil) |
| Operación OpenAPI | `PUT /api/v1/mis-horarios-visita` |
| Controlador | `src/UniHome.Api/Controllers/VisitasController.cs` → `ReplaceMySchedule` (`VisitScheduleService.ReplaceAsync`) |

## Autenticación y autorización

`[Authorize]` (Bearer JWT). El horario que se reemplaza es **siempre** el de la cuenta del JWT. Sin sesión válida responde `401`.

## Request

Body JSON `LandlordVisitSchedule`. `[RequestSizeLimit(8 KB)]`.

```json
{
  "days": ["Lun", "Mié"],
  "slots": ["09:00", "18:00"],
  "slotsByDay": { "Vie": ["10:00", "11:00"] }
}
```

- Si viene `slotsByDay` (aunque sea `{}`), **manda ese** y se ignoran `days` y `slots`.
- Si no viene, el horario es `days` × `slots`: cada día de `days` con todos los turnos de `slots`.
- El reemplazo es total: lo que no viene se borra. `{}` o `{ "days": [], "slots": [] }` deja al arrendador sin horario.
- `WeekdayCode`: `Lun`, `Mar`, `Mié`, `Jue`, `Vie`, `Sáb`, `Dom`. Antes de comparar se normaliza a **Unicode NFC**, así que `Mié` y `Sáb` se aceptan aunque lleguen descompuestos (NFD). La comparación es exacta: no se recortan espacios ni se ignoran mayúsculas.

## Response

`200 OK` con el horario guardado, siempre con los tres campos (`days`, `slots`, `slotsByDay`), igual que el `GET`. Un día de `slotsByDay` con lista vacía se omite. `Cache-Control: no-store`.

## Validaciones

| Campo | Regla | Error |
|---|---|---|
| `slots`, cada lista de `slotsByDay` | Turnos de 1 hora que empiezan en hora exacta entre `09:00` y `18:00`, formato exacto `HH:00` (el último turno termina a las 19:00). `08:00`, `19:00`, `9:00`, `10:30` → inválidos. | `400` |
| `slots`, cada lista de `slotsByDay` | Sin repetidos; como máximo 10 turnos por día. | `400` |
| `days`, claves de `slotsByDay` | Solo los 7 códigos (tras NFC); sin repetidos, incluidos los que quedan iguales al normalizar. Como máximo 7. | `400` |

El `400` es `ValidationProblemDetails` con la clave del campo (`days`, `slots` o `slotsByDay`).

## Códigos de error

| Código | Causa |
|---|---|
| 400 | Algún día o turno inválido o repetido (tabla de arriba). |
| 401 | Sesión inválida o ausente. |
| 413 | El cuerpo excede 8 KB. |
| 503 | MongoDB no disponible, o `horarios_visita` sin la migración `M15-001` aplicada (fail-closed). |

## Reglas de negocio

- El horario aplica a **todas** las unidades del arrendador.
- Cambiar el horario **no** toca las visitas ya solicitadas: una visita Pendiente o Confirmada fuera del horario nuevo sigue vigente hasta que alguien la cambie de estado.
- Zona horaria: los turnos son horas locales de `America/Mexico_City`. En MongoDB solo se guardan los códigos de día y las horas `HH:00`, más `actualizadoEn` en UTC.

## Persistencia

Colección `horarios_visita` (migración `M15-001`), un documento por arrendador: `_id` = `accountId` (formato `N`), `turnosPorDia` = `{ "<día NFC>": ["HH:00", …] }`, `actualizadoEn` (UTC). Validador `$jsonSchema` strict/error: solo las 7 claves de día, turnos con patrón `^(09|1[0-8]):00$`, sin repetidos y máximo 10 por día.

## Controles de seguridad aplicados

- Aislamiento por `accountId` del JWT (API1 BOLA); el body no admite cuenta (API3).
- Validación estricta en dominio y, como segunda barrera, validador `$jsonSchema` en MongoDB.
- `RequestSizeLimit` de 8 KB (API4) y `no-store` global para la ruta.

## Pruebas que la cubren

- Unitarias: `tests/UniHome.UnitTests/Domain/VisitDomainTests.cs` (`Horario_ConSlotsByDay_DebeMandarSobreDaysPorSlots`, `Horario_SinSlotsByDay_DebeExpandirDaysPorSlots`, `Horario_TurnoInvalido_DebeLanzarConElCampo`, `Horario_DiaRepetidoTrasNormalizar_DebeLanzar`, `TryParseWeekday_CodigosDescompuestosNfd_DebenNormalizarseANfc`), `tests/UniHome.UnitTests/Application/VisitServicesTests.cs` (`Horario_Reemplazar_ConTurnoInvalido_DevuelveValidacionSinGuardar`).
- Integración: `tests/UniHome.IntegrationTests/VisitasEndpointTests.cs` (`MisHorarios_PutConSlotsByDayEnNfd_MandaSobreDaysYDevuelveLosTresCampos`, `MisHorarios_PutDaysPorSlots_AceptaElTurnoDeLas1800`, `MisHorarios_PutInvalido_DebeResponder400ConElCampo`, `SinSesion_DebeResponder401`).
- Mongo real (opt-in): `MongoVisitsPersistenceTests.Horario_GuardaYLeeDiasConAcentoAunqueLleguenEnNfd`.
- OpenAPI: `OpenApi_M15_VisitasConBearerYCodigosDeLaSpec`.

## Revisión de seguridad (skill `revision-seguridad`, 2026-12-03)

| Control | Resultado | Evidencia |
|---|---|---|
| API1 BOLA/IDOR | OK | `accountId` solo del claim `sub` (`AuthenticatedControllerBase.TryGetAccountId`); visitas y horarios se filtran o se autorizan contra la cuenta del JWT; visita ajena → `404` (`CambiarEstado_VisitaAjenaOInexistente_DebeResponder404`, `Listar_ConCursor_PaginaSinRepetirYSoloVisitasPropias`). |
| API2 autenticación | OK | `[Authorize]` a nivel de clase en `VisitasController`; `security: Bearer` en el OpenAPI real (`OpenApi_M15_VisitasConBearerYCodigosDeLaSpec`); `401` sin sesión (`SinSesion_DebeResponder401`). |
| API3 asignación masiva / exposición | OK | DTOs `record` explícitos sin ids de cuenta ni `activa`; `requesterEmail` solo para el arrendador con visita `Confirmada`; push sin nombres, correo, nota ni motivo. |
| API4 consumo de recursos | OK | `RequestSizeLimit` 8 KB, `limite` ≤ 50, rate limit 10/600 s por cuenta en `POST` (fail-open) y límite suave de 5 `Pendiente`. |
| API5 autorización por función | N/A | Ninguna ruta `/admin/*`; la cascada desde `PUT /admin/cuentas/{id}/estado` reutiliza la policy `Admin` existente. |
| API8 configuración | OK | `Cache-Control: no-store` global para `/api/v1/visitas`, `/api/v1/mis-horarios-visita` y `/api/v1/unidades/{id}/horarios-visita` y `/api/v1/unidades/{id}/visitas` (incluye `401`); sin cambios de CORS ni cabeceras. |
| Inyección NoSQL | OK | Filtros tipados (`Builders<>.Filter`) con GUIDs, enums y fechas formateadas por el dominio; el cursor se valida (longitud, base64url, `ticks.idN`). |
| Secretos | OK | `git diff` sin cadenas de conexión, claves ni tokens reales. |
| Revisión estática (`/security-review`) | Sin hallazgos ≥ 8/10 | Revisión del diff completo de M15. |

Pendientes conocidos que este cambio no toca y siguen abiertos (ver `README.md`): DEC-09, DEC-10, ADR-005, autosuspensión/autoeliminación de administrador y `ForwardedHeaders`. El rate limit de M15 es por cuenta, así que no depende de `ForwardedHeaders`.
