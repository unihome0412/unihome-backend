# Cambios para el equipo móvil — v1.9.0

Cambios de este despliegue (Bloque 4 de la auditoría) que afectan directamente
al cliente Android. No repite el detalle completo de cada operación — ver
`specs/` para la especificación íntegra de cada endpoint citado.

## 1. Re-verificación obligatoria al cambiar el correo de una cuenta (admin)

`PUT /api/v1/admin/cuentas/{accountId}` (EP-M13-03, HU-074). Antes de este
bloque, si un administrador cambiaba el correo de una cuenta, el nuevo correo
heredaba la confirmación del anterior. Ahora, si `correo` cambia, el backend
resetea la confirmación y envía un código de verificación nuevo al correo
nuevo — la cuenta queda con el correo sin confirmar hasta que complete
`POST /api/v1/auth/confirmacion-correo` otra vez.

**Impacto en la app:** si la pantalla de administración edita el correo de un
usuario, debe asumir que ese usuario necesitará volver a confirmar su correo
nuevo (mismo flujo de `confirmacion-correo` que el registro). No hay un campo
nuevo en la respuesta que lo indique explícitamente — es un efecto de dominio,
no un cambio de contrato.

**Request**
```http
PUT /api/v1/admin/cuentas/8f14e45f-ceea-467e-bd42-0c3e5f1cf0a1
Authorization: Bearer <token-admin>
Content-Type: application/json

{
  "nombreCompleto": "Ana Torres",
  "correo": "ana.nueva@correo.com"
}
```

**Response — 200 OK** (correo cambiado; la cuenta queda sin confirmar)
```json
{
  "id": "8f14e45f-ceea-467e-bd42-0c3e5f1cf0a1",
  "nombreCompleto": "Ana Torres",
  "correo": "ana.nueva@correo.com",
  "estado": "Active",
  "etiqueta": null,
  "creadaEn": "2026-03-10T15:22:00Z"
}
```

**Response — 400 Bad Request** (correo ya usado por otra cuenta)
```json
{
  "type": "https://httpstatuses.io/400",
  "title": "La solicitud contiene datos inválidos.",
  "status": 400,
  "detail": "Revise los campos indicados en errors.",
  "traceId": "00-...-01",
  "errors": {
    "correo": ["El correo ya está en uso por otra cuenta."]
  }
}
```

## 2. `400` al configurar renta con un periodo inválido (p. ej. `0000-00`)

`PUT /api/v1/unidades/{unitId}/renta/{periodo}` (EP-M10-01, HU-050/051/052).
El `periodo` de la ruta debe tener el formato `yyyy-MM` con año `19xx`/`20xx`
y mes `01`-`12`. Un periodo fuera de ese formato (`0000-00`, `2026-13`,
cadenas vacías, etc.) siempre responde `400` con el detalle sobre el campo
`renta` — antes este caso podía llegar más lejos en el flujo antes de
fallar; ahora se valida de forma consistente en el dominio
(`RentPeriod.Configure`).

**Request**
```http
PUT /api/v1/unidades/8f14e45f-ceea-467e-bd42-0c3e5f1cf0a1/renta/0000-00
Authorization: Bearer <token-propietario>
Content-Type: application/json

{
  "rentaTotalMxn": 4500.00,
  "diaCorte": 5,
  "conceptos": [
    { "nombre": "Renta", "esFijo": true },
    { "nombre": "Mantenimiento", "esFijo": true },
    { "nombre": "Servicios", "esFijo": false },
    { "nombre": "Internet", "esFijo": true }
  ]
}
```

**Response — 400 Bad Request**
```json
{
  "type": "https://httpstatuses.io/400",
  "title": "La solicitud contiene datos inválidos.",
  "status": 400,
  "detail": "Revise los campos indicados en errors.",
  "traceId": "00-...-01",
  "errors": {
    "renta": ["El periodo debe tener el formato \"yyyy-MM\"."]
  }
}
```

**Recomendación para la app:** validar el formato del periodo en el cliente
(selector de mes/año, nunca texto libre) antes de construir la ruta, para no
depender de este `400` como única defensa.

## 3. Las propiedades de un dueño suspendido se ocultan de inmediato

`PUT /api/v1/admin/cuentas/{accountId}/estado` (EP-M13-01, HU-072). Al
suspender la cuenta de un propietario (`"suspendida": true`), sus unidades y
propiedades **desaparecen de inmediato** de exploración (mapa, lista,
tarjeta) y de la ficha, para cualquier cuenta que las consulte — no hay que
esperar caché ni refrescar más tarde. Al reactivar, reaparecen igual de
inmediato. Dos matices importantes para la app:

- Las invitaciones a unirse a esas unidades que estuvieran vigentes se
  vencen en el momento de suspender y **no se reviven** al reactivar: un
  inquilino con un código de invitación de antes de la suspensión necesita
  que el propietario le genere uno nuevo.
- Los inquilinos que ya tenían un vínculo de ocupación activo **no se
  desalojan** — solo se bloquea que se unan inquilinos *nuevos* y la
  visibilidad pública/exploración. Si la app muestra "mi unidad actual" a un
  inquilino ya vinculado, seguirá viéndola aunque el dueño esté suspendido.

**Request**
```http
PUT /api/v1/admin/cuentas/8f14e45f-ceea-467e-bd42-0c3e5f1cf0a1/estado
Authorization: Bearer <token-admin>
Content-Type: application/json

{
  "suspendida": true
}
```

**Response — 200 OK**
```json
{
  "id": "8f14e45f-ceea-467e-bd42-0c3e5f1cf0a1",
  "nombreCompleto": "Ana Torres",
  "correo": "ana.nueva@correo.com",
  "estado": "Suspended",
  "etiqueta": null,
  "creadaEn": "2026-03-10T15:22:00Z"
}
```

**Efecto observable para otra cuenta que explora** (antes 200 con la unidad,
ahora ya no aparece en los resultados — no hay un código de error específico,
simplemente deja de estar en la lista/mapa de
`GET /api/v1/exploracion/...`).

## 4. `429` al exceder el límite de registro

`POST /api/v1/auth/registro`. Límite real verificado en este despliegue:
**5 solicitudes por minuto** (por IP/salto de hash, configurado en
`Auth__RateLimit__RegisterPermitLimit`/`RegisterWindowSeconds`). La 6ª
solicitud dentro de la misma ventana de 60 segundos responde `429`, sin
importar si el cuerpo es válido o no.

**Request (6ª solicitud en menos de 60s desde la misma IP)**
```http
POST /api/v1/auth/registro
Content-Type: application/json

{
  "nombreCompleto": "Luis Pérez",
  "correo": "luis.perez@correo.com",
  "fechaNacimiento": "2002-05-14",
  "genero": "Masculino",
  "contrasena": "ContraseñaSegura123!",
  "confirmarContrasena": "ContraseñaSegura123!",
  "aceptoAvisoPrivacidad": true,
  "versionAvisoPrivacidad": "2026-01-01"
}
```

**Response — 429 Too Many Requests**
```json
{
  "type": "https://httpstatuses.io/429",
  "title": "Demasiadas solicitudes.",
  "status": 429,
  "detail": "Demasiadas solicitudes. Intenta de nuevo más tarde.",
  "traceId": "00-...-01"
}
```

**Recomendación para la app:** no reintentar automáticamente un `429` de
registro; mostrar el mensaje y dejar que la persona lo intente más tarde
(no hay cabecera `Retry-After` todavía).

## 5. Enums corregidos en el documento OpenAPI (sin cambio de formato real)

El documento OpenAPI generado describía algunos enums públicos (por ejemplo
`AccountStatus`, `AccountSearchFilter`) como **enteros**, aunque el backend
siempre los serializa como **cadenas** en tiempo de ejecución
(`JsonStringEnumConverter`). Esto se corrigió solo en la documentación
(`PublicApiEnums.cs` es la lista que fuerza el esquema correcto en Swagger);
**la representación real en el JSON de las respuestas no cambió** — ya era
string antes de este fix.

**Si la app generó su código de cliente (p. ej. OpenAPI Generator/Swagger
Codegen) a partir del documento viejo**, puede tener modelos que esperan un
entero para estos campos y nunca han funcionado correctamente contra el
backend real. Vale la pena regenerar el cliente contra el OpenAPI actual y
confirmar que los enums afectados se tratan como string:

```json
{ "estado": "Suspended" }
```
en vez de
```json
{ "estado": 1 }
```

Valores reales de `AccountStatus`: `"Active"`, `"Suspended"`, `"Deleted"`.

## 6. Endpoint para descargar fotos de reparaciones

`GET /api/v1/fotos/{photoRef}`. Antes de este bloque, un reporte de
reparación (`GET .../reparaciones`) devolvía `contentType`/`sizeBytes` de su
foto pero **no había forma de descargarla** — faltaba el campo para construir
la URL. Ahora `ReparacionFotoResponse` incluye `photoRef`, y esa misma ruta
de fotos (ya usada para fotos de unidades) también resuelve fotos de
reparación.

Una foto de reparación **nunca es pública**: solo el titular de la unidad o
un inquilino con vínculo activo pueden descargarla (mismo criterio que crear
el reporte), siempre con `Cache-Control: private, no-store`. Sin sesión
responde `401`; con sesión pero sin acceso a la unidad, `404` (no distingue
de "no existe", para no filtrar que la foto existe).

**Request — listar reparaciones (ya incluye `photoRef`)**
```http
GET /api/v1/unidades/8f14e45f-ceea-467e-bd42-0c3e5f1cf0a1/reparaciones
Authorization: Bearer <token>
```

**Response — 200 OK** (fragmento relevante)
```json
[
  {
    "id": "3c9a1e2b-....",
    "unitId": "8f14e45f-ceea-467e-bd42-0c3e5f1cf0a1",
    "titulo": "Fuga en la llave de la cocina",
    "descripcion": "Gotea constantemente desde ayer.",
    "estado": "Pendiente",
    "foto": {
      "photoRef": "cmVwYXJhY2lvbmVzL2FiYzEyMw",
      "contentType": "image/jpeg",
      "sizeBytes": 184320
    },
    "reportadoPorAccountId": "...",
    "reportadoPorNombreCompleto": "Ana Torres",
    "creadoEn": "2026-03-01T10:00:00Z",
    "actualizadoEn": "2026-03-01T10:00:00Z"
  }
]
```

**Request — descargar la foto, con el `photoRef` anterior**
```http
GET /api/v1/fotos/cmVwYXJhY2lvbmVzL2FiYzEyMw
Authorization: Bearer <token>
```

**Response — 200 OK**
```
Content-Type: image/jpeg
Cache-Control: private, no-store
X-Content-Type-Options: nosniff

<binario de la imagen>
```

**Response — 404 Not Found** (sin acceso a la unidad, o referencia inválida)
```json
{
  "type": "https://httpstatuses.io/404",
  "title": "Recurso no encontrado.",
  "status": 404,
  "detail": "La fotografía no existe.",
  "traceId": "00-...-01"
}
```
