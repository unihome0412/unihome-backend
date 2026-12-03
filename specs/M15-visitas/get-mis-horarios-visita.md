# `GET /api/v1/mis-horarios-visita`

| Campo | Valor |
|---|---|
| Módulo | M15 – Visitas a unidades |
| HU | El arrendador consulta su horario de visitas (contrato acordado con el equipo móvil) |
| Operación OpenAPI | `GET /api/v1/mis-horarios-visita` |
| Controlador | `src/UniHome.Api/Controllers/VisitasController.cs` → `GetMySchedule` (`VisitScheduleService.GetAsync`) |

## Autenticación y autorización

`[Authorize]` (Bearer JWT). El arrendador es **siempre** la cuenta del JWT (`sub`); no hay parámetro de cuenta. Sin sesión válida responde `401`.

## Request

Sin parámetros.

## Response

`200 OK` con `LandlordVisitSchedule`. Siempre trae los tres campos, aunque el arrendador nunca haya guardado un horario:

```json
{
  "days": ["Mié", "Vie"],
  "slots": ["09:00", "10:00", "18:00"],
  "slotsByDay": { "Mié": ["09:00", "10:00"], "Vie": ["18:00"] }
}
```

- `slotsByDay` es la forma canónica que se guarda.
- `days` son los días con al menos un turno, en orden Lun→Dom.
- `slots` es la unión ordenada de los turnos de todos los días.
- Sin horario guardado: `{ "days": [], "slots": [], "slotsByDay": {} }`.
- Los códigos de día salen siempre en Unicode NFC (`Mié`, `Sáb`).
- `Cache-Control: no-store`.

## Códigos de error

| Código | Causa |
|---|---|
| 401 | Sesión inválida o ausente. |
| 503 | MongoDB no disponible, o `horarios_visita` sin la migración `M15-001` aplicada (fail-closed). |

## Reglas de negocio

- El horario es **por arrendador**, no por unidad: aplica a todas sus unidades.
- Turnos de 1 hora que empiezan en hora exacta entre `09:00` y `18:00` (el último termina a las 19:00). Ver [put-mis-horarios-visita.md](put-mis-horarios-visita.md).
- Zona horaria: los turnos son horas locales de `America/Mexico_City`.

## Controles de seguridad aplicados

- Aislamiento por `accountId` del JWT (API1 BOLA): no existe forma de pedir el horario de otra cuenta por esta ruta. El horario de otro arrendador solo se ve como turnos libres en `GET /unidades/{unitId}/horarios-visita`.
- `no-store` desde el middleware global para `/api/v1/mis-horarios-visita` (cubre también `401`).

## Pruebas que la cubren

- Unitarias: `tests/UniHome.UnitTests/Application/VisitServicesTests.cs` (`Horario_SinGuardar_DevuelveVacio`), `tests/UniHome.UnitTests/Domain/VisitDomainTests.cs`.
- Integración: `tests/UniHome.IntegrationTests/VisitasEndpointTests.cs` (`MisHorarios_SinGuardar_DevuelveLosTresCamposVaciosConNoStore`, `SinSesion_DebeResponder401`).
- Mongo real (opt-in): `tests/UniHome.IntegrationTests/MongoVisitsPersistenceTests.cs` (`Horario_GuardaYLeeDiasConAcentoAunqueLleguenEnNfd`).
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
