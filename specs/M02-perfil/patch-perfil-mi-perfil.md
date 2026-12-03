# `PATCH /api/v1/perfil/mi-perfil`

| Campo | Valor |
|---|---|
| Módulo | M02 – Perfil |
| HU | Edición del perfil propio (nombre completo y teléfono) |
| Operación OpenAPI | `PATCH /api/v1/perfil/mi-perfil` |
| Controlador | `src/UniHome.Api/Controllers/ProfileController.cs` → `UpdateMyProfile`, bajo `[Authorize]` a nivel de controlador |

## Autenticación y autorización
Requiere `Authorization: Bearer`. El titular se obtiene exclusivamente del claim `sub` del JWT; el cuerpo no acepta ni usa identificadores de cuenta. La operación solo modifica la cuenta autenticada (activa y con correo confirmado).

## Request
Body JSON (`ActualizarMiPerfilRequest`), límite de 8 KB:

| Campo | Tipo | Obligatorio | Semántica |
|---|---|---|---|
| `nombreCompleto` | string | No | Si se omite, el nombre no cambia. Si se envía, se recorta y se valida con la misma regla del registro/edición administrativa (2–120 caracteres, sin controles). `null`, vacío o solo espacios devuelve `400`. |
| `telefono` | string o null | No | Si se omite, el teléfono no cambia. `null` elimina el teléfono. Si se envía un string, debe cumplir el formato internacional E.164 descrito abajo. |

Debe enviarse al menos uno de los dos campos; `{}` devuelve `400`. Los campos desconocidos (por ejemplo `correo`, `fechaNacimiento`, `genero`, `contrasena`, `universidadId` o `cuentaId`) se ignoran y no modifican la cuenta.

## Response
`200 OK` con `PerfilResponse` completo, igual que `GET /perfil/mi-perfil`: `nombreCompleto`, `correo`, `telefono` (nullable), `fechaNacimiento`, `genero`, `universidadActual`, `etiquetaCuenta`, `vinculadoAUnidad`, `puedePublicar` y `estadoPrimeraPublicacion`.

## Validaciones
- Al menos un campo editable presente.
- `nombreCompleto` no puede ser `null`, vacío ni contener caracteres de control; se recorta antes de persistir.
- `telefono` no puede ser una cadena vacía. Un string debe ser E.164: `+` seguido de 8 a 15 dígitos, sin espacios, guiones, paréntesis ni letras; el primer dígito no puede ser `0`. Se recortan los espacios exteriores.
- La cuenta debe existir, estar activa y tener el correo confirmado.
- Si un campo enviado coincide con el valor actual, no se escribe el documento ni se incrementa la versión.

## Códigos de error
| Código | Causa |
|---|---|
| 400 | Cuerpo sin campos editables, nombre inválido o teléfono con formato inválido. |
| 401 | Token inválido/ausente, o la cuenta detrás del claim ya no está habilitada. |
| 409 | La cuenta cambió entre la lectura y la escritura (versión optimista obsoleta). |
| 413 | Cuerpo > 8 KB. |
| 503 | Dependencia no disponible. |

## Reglas de negocio
- Solo se modifican `nombreCompleto` y `telefono`; correo, contraseña, fecha de nacimiento, género, permisos y universidad permanecen intactos.
- La semántica parcial es explícita: campo omitido = conservar; `telefono: null` = eliminar; `nombreCompleto: null` = inválido.
- La concurrencia optimista se conserva mediante `Account.Version` y `IAccountRepository.UpdateAsync`; un conflicto responde `409` para reintentar con datos frescos.
- El endpoint administrativo `PUT /api/v1/admin/cuentas/{accountId}` sigue siendo independiente y conserva su contrato (nombre y correo).
- El borrado lógico existente (`Delete`) limpia el teléfono junto con el nombre visible y el correo, para no conservar datos personales de la cuenta eliminada.

## Persistencia MongoDB
`AccountDocument` incorpora el campo opcional `telefono` (string E.164 o null/ausente). La colección `cuentas` de `M01-001` no tiene validador `$jsonSchema`, por lo que no se requiere cambio de esquema, migración ni índice. Los documentos existentes sin el campo se leen como `null` y siguen operando. No se aplicó ningún cambio en Atlas.

## Controles de seguridad aplicados
- Requiere Bearer; usa exclusivamente el claim de sesión, nunca un id de cuenta recibido del cliente (previene BOLA/IDOR).
- La respuesta no expone hash de contraseña ni claims administrativos.
- `Cache-Control: no-store` aplicada por el middleware global para el prefijo `/api/v1/perfil`.
- Límite de tamaño de cuerpo.

## Pruebas que la cubren
- Unitarias: `tests/UniHome.UnitTests/Application/UpdateMyProfileServiceTests.cs`, `tests/UniHome.UnitTests/Domain/PhoneNumberTests.cs`, `tests/UniHome.UnitTests/Domain/AccountTests.cs` y `tests/UniHome.UnitTests/Infrastructure/MongoIdentityBsonMappingTests.cs`.
- Integración: `tests/UniHome.IntegrationTests/ProfileEndpointTests.cs`, `tests/UniHome.IntegrationTests/ConcurrencyConflictEndpointTests.cs` y `tests/UniHome.IntegrationTests/OpenApiTests.cs`.
- Seguridad: recorrido dinámico de ZAP sobre el catálogo OpenAPI real y gramática RESTler generada del mismo documento.
