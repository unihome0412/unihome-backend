# `GET /api/v1/visitas`

| Campo | Valor |
|---|---|
| Módulo | M15 – Visitas a unidades |
| HU | Estudiante y arrendador ven sus visitas |
| Operación OpenAPI | `GET /api/v1/visitas` |
| Controlador | `src/UniHome.Api/Controllers/VisitasController.cs` → `List` (`ListVisitsService.ListAsync`) |

## Autenticación y autorización

`[Authorize]` (Bearer JWT). Solo devuelve visitas donde la cuenta del JWT es el estudiante (`rol=estudiante`) o el arrendador (`rol=arrendador`). Sin sesión válida responde `401`.

## Request

| Parámetro | Obligatorio | Regla |
|---|---|---|
| `rol` | Sí | `estudiante` o `arrendador` (exacto, en minúsculas). |
| `cursor` | No | El `nextCursor` de la página anterior (opaco). |
| `limite` | No | 1 a 50; por defecto 20. |

## Response

`200 OK`:

```json
{
  "items": [ { "requestId": "…", "id": "…", "unitName": "…", "landlord": "…", "requesterName": "…", "day": "Vie 4 dic", "fechaIso": "2026-12-04", "time": "10:00", "status": "Confirmada", "requesterEmail": "…" } ],
  "nextCursor": "MTc2NDg…"
}
```

- Orden: más recientes primero (`creadoEn` desc, luego `_id` desc).
- `nextCursor` es `null` en la última página. Es base64url de `ticksUtc.idN`, sin datos personales; un cursor alterado solo cambia el punto de partida dentro de las visitas propias.
- `note` y `cancelReason` se omiten cuando no hay valor.
- `Cache-Control: no-store`.

## Privacidad

- `requesterName` (nombre visible del estudiante) se devuelve **siempre**.
- `requesterEmail` se devuelve **solo** cuando la visita está `Confirmada` **y** quien consulta es el arrendador. En cualquier otro caso el campo no aparece en el JSON.
- Nunca se expone el correo del arrendador. `landlord` es su nombre visible.
- Una cuenta eliminada aparece como «Usuario no disponible».

## Códigos de error

| Código | Causa |
|---|---|
| 400 | `rol` ausente o distinto de `estudiante`/`arrendador`, `cursor` mal formado, o `limite` fuera de 1–50. |
| 401 | Sesión inválida o ausente. |
| 503 | MongoDB no disponible o `M15-001` sin aplicar (fail-closed). |

## Reglas de negocio

- `day`, `fechaIso` y `time` son la fecha y hora locales de `America/Mexico_City`. En MongoDB las fechas de auditoría (`creadoEn`, `actualizadoEn`, `inicioUtc`) están en UTC.
- Índices de `M15-001` que sirven a este listado: `ix_visitas_estudiante_creado` (`{estudianteId: 1, creadoEn: -1, _id: -1}`) e `ix_visitas_arrendador_creado` (`{arrendadorId: 1, creadoEn: -1, _id: -1}`).

## Controles de seguridad aplicados

- Filtro por cuenta del JWT (API1 BOLA): otra cuenta con el mismo `rol` no ve visitas ajenas (`Listar_ConCursor_PaginaSinRepetirYSoloVisitasPropias`).
- Exposición mínima del correo (API3 exposición excesiva).
- `limite` acotado a 50 (API4).

## Pruebas que la cubren

- Unitarias: `tests/UniHome.UnitTests/Application/VisitServicesTests.cs` (`Listar_PorRolYConCursor_DevuelvePaginasSinRepetir`, `Listar_CorreoDelEstudiante_SoloParaElArrendadorYSoloConfirmada`).
- Integración: `tests/UniHome.IntegrationTests/VisitasEndpointTests.cs` (`Listar_CorreoSoloParaElArrendadorConVisitaConfirmada`, `Listar_ConCursor_PaginaSinRepetirYSoloVisitasPropias`, `Listar_ParametrosInvalidos_DebeResponder400`, `SinSesion_DebeResponder401`).
- Mongo real (opt-in): `MongoVisitsPersistenceTests.Repositorio_ListaConCursorCuentaPendientesYCancelaEnCascada`.
- OpenAPI: `OpenApi_M15_VisitasConBearerYCodigosDeLaSpec` (parámetros `rol`, `cursor`, `limite`).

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
