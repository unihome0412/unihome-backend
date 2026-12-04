# `GET /api/v1/unidades/{unitId}/horarios-visita`

| Campo | Valor |
|---|---|
| Módulo | M15 – Visitas a unidades |
| HU | El estudiante ve los horarios libres para visitar una unidad |
| Operación OpenAPI | `GET /api/v1/unidades/{unitId}/horarios-visita` |
| Controlador | `src/UniHome.Api/Controllers/VisitasController.cs` → `GetUnitAvailability` (`GetUnitVisitAvailabilityService.GetAsync`) |

## Autenticación y autorización

`[Authorize]` (Bearer JWT). Cualquier cuenta con sesión puede consultarlo, incluido el dueño. Sin sesión válida responde `401`.

## Request

- Parámetro de ruta: `unitId` (`Guid`).

## Response

`200 OK`:

```json
{
  "unitId": "3f2c…",
  "timeZone": "America/Mexico_City",
  "days": [
    { "fechaIso": "2026-12-04", "day": "Vie 4 dic", "slots": ["10:00", "11:00", "18:00"] }
  ]
}
```

- Cubre **hoy y los 13 días siguientes** (14 días), contados en hora de la Ciudad de México.
- Para cada fecha, los turnos del horario del dueño para ese día de la semana, **menos**:
  - los turnos con una visita activa (Pendiente o Confirmada) del mismo dueño en **cualquiera** de sus unidades;
  - los turnos que ya empezaron (`inicio ≤ ahora`).
- Los días sin turnos libres no aparecen. Si el dueño no tiene horario, `days` es `[]`.
- `day` lo genera el backend en español (`Lun`…`Dom` + día + mes abreviado sin punto: `ene`…`dic`).
- `Cache-Control: no-store`.

## Códigos de error

| Código | Causa |
|---|---|
| 401 | Sesión inválida o ausente. |
| 404 | La unidad no existe, no está `Aprobada` y `Disponible` (no es visible en exploración) o su dueño está suspendido o eliminado. Todos los casos dan la misma respuesta. |
| 503 | MongoDB no disponible, o `M15-001` sin aplicar (fail-closed). |

## Reglas de negocio

- **Zona horaria.** Las fechas y horas se interpretan en `America/Mexico_City` (`VisitCalendar.TimeZoneId`). Desde octubre de 2022 no hay horario de verano (UTC−6 fijo); si el sistema no tiene la base de zonas, se usa UTC−6 como respaldo equivalente.
- Turnos de 1 hora que empiezan en hora exacta entre `09:00` y `18:00` (el último termina a las 19:00).
- La ocupación es por arrendador + fecha + hora: una visita activa en una unidad bloquea ese turno en todas las unidades del mismo dueño. Una visita Cancelada o Rechazada libera el turno.

## Controles de seguridad aplicados

- No expone datos personales: ni quién ocupa un turno ni el horario completo, solo los turnos libres.
- Unidades ocultas y dueños suspendidos/eliminados responden igual que una unidad inexistente (no revela su estado).
- `no-store` global para la ruta (`IsUnitVisitPath` en `Program.cs`).

## Pruebas que la cubren

- Unitarias: `tests/UniHome.UnitTests/Application/VisitServicesTests.cs` (`Disponibilidad_DebeQuitarOcupadosYPasadosEIncluirElTurnoDeLas1800`, `Disponibilidad_SoloDiasDelHorario`, `Disponibilidad_SinHorario_DevuelveListaVacia`, `Disponibilidad_DuenoSuspendido_DebeResponder404`), `tests/UniHome.UnitTests/Domain/VisitDomainTests.cs` (`ToUtc_DebeInterpretarLaHoraEnCiudadDeMexico`, `LocalToday_DebeUsarLaFechaDeCiudadDeMexicoYNoLaUtc`, `FormatDay_DebeGenerarLaEtiquetaEnEspanolSinPunto`).
- Integración: `tests/UniHome.IntegrationTests/VisitasEndpointTests.cs` (`HorariosDeUnidad_DevuelveCatorceDiasSinOcupadosEnHoraDeCdmx`, `HorariosDeUnidad_UnidadInexistenteONoAprobada_DebeResponder404`, `Solicitar_DuenoSuspendidoOEliminado_DebeResponder404`, `SinSesion_DebeResponder401`).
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
