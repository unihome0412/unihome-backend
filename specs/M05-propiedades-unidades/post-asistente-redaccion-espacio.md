# `POST /api/v1/asistente/redaccion-espacio`

| Campo | Valor |
|---|---|
| Módulo | M05 – Propiedades y unidades |
| Operación OpenAPI | `POST /api/v1/asistente/redaccion-espacio` |
| Controlador | `src/UniHome.Api/Controllers/AiAssistantController.cs` → `GenerateListingDraft` (EP-M05-IA) |

## Autenticación y autorización
Requiere `Authorization: Bearer` (`[Authorize]`).

## Request
Body JSON (`RedaccionEspacioRequest`, límite 8 KB):
- `tipoPropiedad` (`PropertyType`: `Casa`, `Departamento`, `Edificio`).
- `colonia` (string opcional, máx 150 caracteres).
- `universidadId` (GUID opcional; resuelve el nombre del campus para contextualizar la descripción).
- `notasZona` (string opcional, máx 500 caracteres).
- `notasReglas` (string opcional, máx 500 caracteres).

## Response
`200 OK` (`RedaccionEspacioResponse`), cabecera `Cache-Control: no-store`:
- `informacionZona`: borrador claro en español (máx 1000 caracteres).
- `reglasConvivencia`: borrador claro en español (máx 2000 caracteres).

## Códigos de error
| Código | Causa |
|---|---|
| 400 | Campos fuera de rango o `tipoPropiedad` inválido. |
| 401 | Sesión ausente o inválida. |
| 413 | Cuerpo > 8 KB. |
| 429 | Límite de frecuencia excedido (10 solicitudes / 60 s por cuenta). |
| 503 | Proveedor de IA generativa no configurado o temporalmente no disponible. |

## Controles de seguridad aplicados
- La clave del proveedor (`Ai:ApiKey`) reside únicamente en el servidor; cero claves en el cliente móvil o en el repositorio.
- No se envían datos personales (PII) ni direcciones exactas con número exterior al proveedor externo.
- El arrendador siempre revisa y confirma los textos antes de guardarlos mediante `PUT /api/v1/unidades/{unitId}/zona-reglas`.
