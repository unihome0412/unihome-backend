# `POST /api/v1/exploracion/busqueda-ia`

| Campo | Valor |
|---|---|
| Módulo | M04 – Exploración |
| Operación OpenAPI | `POST /api/v1/exploracion/busqueda-ia` |
| Controlador | `src/UniHome.Api/Controllers/AiAssistantController.cs` → `SearchWithAi` (EP-M04-IA) |

## Autenticación y autorización
Pública (`[AllowAnonymous]`). Si llega un `Authorization: Bearer` válido, calcula `esFavorito` en cada tarjeta igual que `GET /api/v1/exploracion/lista`.

## Request
Body JSON (`BusquedaIaRequest`, límite 8 KB):
- `consulta` (string requerido, 3..300 caracteres, sin caracteres de control).
- `universidadId` (GUID opcional; se usa como respaldo si la consulta no nombra una universidad).
- `page` (int opcional ≥ 1, default 1).
- `pageSize` (int opcional 1..20, default 10).

## Response
`200 OK` (`BusquedaIaResponse`), cabecera `Cache-Control: no-store`:
- `resumen`: resumen breve generado únicamente con base en los resultados reales encontrados.
- `filtrosAplicados`: filtros estructurados interpretados (`universidadId`, `universidadNombre`, `distanciaMaxKm`, `precioMaxMxn`, `soloIndividual`, `paraQuien`).
- `resultados`: arreglo `UnidadTarjetaResponse[]` consultado sobre la persistencia real.
- `total`: total de unidades coincidentes.

## Códigos de error
| Código | Causa |
|---|---|
| 400 | `consulta`, `page`, `pageSize` o `universidadId` inválidos. |
| 413 | Cuerpo > 8 KB. |
| 429 | Límite de frecuencia excedido (10 solicitudes / 60 s por cuenta o IP hasheada). |
| 503 | Proveedor de IA generativa no configurado o temporalmente no disponible. |

## Controles de seguridad aplicados
- La clave del proveedor (`Ai:ApiKey`) reside únicamente en el servidor (variables de entorno / secretos de Azure); cero claves en el cliente móvil o en el repositorio.
- La clave se envía en la cabecera `x-goog-api-key`, nunca en la URL.
- No se envían datos personales (PII) al modelo externo.
- Las unidades y precios provienen siempre de `ExploreUnitsService` (MongoDB real), nunca generados por el LLM.
