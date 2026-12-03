# `PATCH /api/v1/visitas/{requestId}/estado`

| Campo | Valor |
|---|---|
| Módulo | M15 – Visitas a unidades |
| HU | El arrendador confirma, rechaza o cancela; el estudiante cancela |
| Operación OpenAPI | `PATCH /api/v1/visitas/{requestId}/estado` |
| Controlador | `src/UniHome.Api/Controllers/VisitasController.cs` → `ChangeStatus` (`ChangeVisitStatusService.ChangeAsync`) |

## Autenticación y autorización

`[Authorize]` (Bearer JWT). El papel sale de la propia visita: si la cuenta del JWT es su arrendador actúa como arrendador; si es su estudiante, como estudiante. Cualquier otra cuenta recibe `404` (no se revela que la visita existe). Sin sesión válida responde `401`.

## Request

- Parámetro de ruta: `requestId` (`Guid`).
- Body JSON, `[RequestSizeLimit(8 KB)]`:

```json
{ "status": "Rechazada", "cancelReason": "Ese día no estaré" }
```

- `status`: exactamente `Pendiente`, `Confirmada`, `Rechazada` o `Cancelada` (sin valores numéricos ni otras mayúsculas).
- `cancelReason`: obligatorio al pasar a `Rechazada` o `Cancelada`, máximo 120 caracteres. Al confirmar se ignora.

## Response

`200 OK` con el `VisitRequestItem` actualizado (para quien hizo el cambio; aplica la regla de privacidad de [get-visitas.md](get-visitas.md): al confirmar, el arrendador ya recibe `requesterEmail`). `Cache-Control: no-store`.

## Transiciones

| Papel | Desde | Hacia | Aviso push |
|---|---|---|---|
| Arrendador | Pendiente | Confirmada | Al estudiante: «Tu visita fue confirmada» |
| Arrendador | Pendiente | Rechazada | Al estudiante: «Tu solicitud de visita fue rechazada» |
| Arrendador | Confirmada | Cancelada | Al estudiante: «Tu visita fue cancelada» |
| Estudiante | Pendiente | Cancelada | Al arrendador: «Una visita fue cancelada» |
| Estudiante | Confirmada | Cancelada | Al arrendador: «Una visita fue cancelada» |

Cualquier otra combinación responde `409` con `code: "transicion_invalida"`, incluido pasar al mismo estado, que el arrendador cancele una pendiente (debe rechazarla), que el estudiante confirme o rechace, y cualquier cambio desde `Rechazada` o `Cancelada`.

El push lleva `title` `Visitas`, `data` = `{ tipo: "visita", visitaId }` y un `body` fijo: nunca nombres, correo, la nota ni el motivo.

## Códigos de error

| Código | `code` | Causa |
|---|---|---|
| 400 | — | `status` ausente o inválido; `cancelReason` ausente al rechazar/cancelar o con más de 120 caracteres. |
| 401 | — | Sesión inválida o ausente. |
| 404 | — | La visita no existe o la cuenta no es su estudiante ni su arrendador. |
| 409 | `transicion_invalida` | Transición no permitida para el papel, o otra petición cambió el estado primero (CAS). |
| 413 | — | El cuerpo excede 8 KB. |
| 503 | — | MongoDB no disponible o `M15-001` sin aplicar (fail-closed). |

## Reglas de negocio

- **CAS.** La escritura es `updateOne({ _id, estado: <estado leído> })`. Si otra petición cambió el estado entre la lectura y la escritura, no se modifica nada y responde `409`.
- **Liberar turno.** Al pasar a `Rechazada` o `Cancelada` se escribe `activa: false`, lo que saca la visita del índice único parcial y libera el turno del arrendador. `Confirmada` sigue `activa: true`.
- `actualizadoEn` se guarda en UTC.

## Controles de seguridad aplicados

- Autorización por pertenencia a la visita, con `404` para cuentas ajenas (API1 BOLA, sin enumeración).
- Matriz de transiciones cerrada en el dominio (`VisitRequest.IsAllowedTransition`) y validador `$jsonSchema` que exige `activa` coherente con `estado`.
- `status` solo por nombre exacto; `RequestSizeLimit` 8 KB; `no-store` global.

## Pruebas que la cubren

- Unitarias: `tests/UniHome.UnitTests/Domain/VisitDomainTests.cs` (`Transition_MatrizCompleta_SoloPermiteLasCincoAcordadas` recorre las 32 combinaciones, `Transition_RechazarOCancelarSinMotivo_DebeExigirlo`, `Transition_MotivoDe121Caracteres_DebeRechazarse`), `tests/UniHome.UnitTests/Application/VisitServicesTests.cs` (`Arrendador_*`, `Estudiante_*`, `TransicionNoPermitida_DebeResponder409SinAvisar`, `EstadoFinal_NoAdmiteMasCambios`, `CuentaAjena_DebeResponder404`).
- Integración: `tests/UniHome.IntegrationTests/VisitasEndpointTests.cs` (`CambiarEstado_FlujoCompleto_LiberaElTurnoAlCancelar`, `CambiarEstado_VisitaAjenaOInexistente_DebeResponder404`, `CambiarEstado_TransicionNoPermitida_DebeResponder409`, `CambiarEstado_CuerpoInvalido_DebeResponder400`, `SuspenderArrendador_CancelaSusVisitasActivas`).
- Mongo real (opt-in): `MongoVisitsPersistenceTests.SolicitudesSimultaneasAlMismoTurnoDelArrendador_SoloUnaSeInserta` (CAS: la segunda actualización con el estado viejo devuelve `false`).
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
