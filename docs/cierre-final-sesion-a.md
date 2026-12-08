# Cierre final — Sesión A — Paquetes E/F y compatibilidad distribuida

Fecha: 2026-12-06 (hora del centro de México).
Rama: `security/final-api-ocr-hardening`.
SHA base: `4638379692c9dae86c0563bb56ac6016533045ac`.
Este es el único documento de documentación generado por esta sesión.

No se crearon commits, no se hizo push/PR/merge y no se modificó Azure, ACR,
GitHub Actions, Dockerfile, Bicep, `tools/ci`, el repositorio móvil ni
`Memoria.md`.

## 1. Objetivo y línea base de esta sesión

Se conservaron íntegramente los cambios de la entrega anterior y se atacaron
únicamente los pendientes de:

1. Data Protection compartido entre réplicas y Swagger.
2. Cola push en memoria y su comportamiento distribuido.
3. Política de aprobación automática de expedientes.
4. Rate limiting documental y compatibilidad con Android.
5. Pruebas focalizadas y consolidación.

Línea base acumulada de esta sesión:

- Unitarias: **1510 aprobadas, 0 fallos, 1 omitida, 1511 totales**.
- Integración: **561 aprobadas, 0 fallos, 24 omitidas, 585 totales**.
- Total: **2071 aprobadas, 0 fallos, 25 omitidas**.
- 80/80 endpoints con seguridad dedicada.
- OCR real 6/6 en Windows.
- Data Protection distribuido y M16-001 preparados.

## 2. Hallazgos y decisiones

### 2.1 Data Protection no compartido

`AddAntiforgery` usaba el `IDataProtectionProvider` por defecto. En varias
réplicas, la cookie antiforgery podía generarse en una instancia y validarse en
otra con un key ring distinto, causando fallos de login/logout de Swagger.

**Decisión:** key ring persistido en MongoDB (servicio ya existente), con:

- nombre de aplicación explícito `UniHome`;
- cifrado del XML en reposo con AES-256-GCM y una clave **exclusiva** de Data
  Protection;
- colección `data_protection_keys` creada por la migración `M16-001`;
- aplicación de la migración por el migrador, no DDL en la API;
- fallback a sistema de archivos **solo en Development** cuando Mongo no está
  configurado (fábricas de prueba);
- si falta la clave en Producción, la API arranca pero Swagger se desactiva; no
  se usa un key ring local como sustituto entre réplicas;
- si Mongo está configurado y la colección falta, el key ring falla cerrado en
  Swagger; la API móvil no depende de Data Protection;
- rotación de la clave de cifrado con versiones anteriores;
- sin reutilizar JWT ni claves documentales.

### 2.2 Cola push en memoria

La cola actual es un `Channel` acotado por proceso. Se documentó y probó su
comportamiento real:

- No es durable: un reinicio pierde trabajos pendientes.
- No deduplica: el mismo trabajo encolado dos veces se entrega dos veces.
- No reintenta: el worker registra el fallo y continúa.
- No tiene confirmación de procesamiento.
- Dos réplicas no procesan el mismo trabajo porque cada una tiene su propia
  cola; no hay un consumidor compartido que duplique trabajos.
- El mensaje o la visita ya están persistidos antes de encolar; la pérdida del
  push no revierte la operación de negocio.

No se introdujo un Outbox durable: requeriría una migración nueva, claim
atómico, reintentos, confirmación y una ventana de observación; es una
modificación arquitectónica mayor y desproporcionada para un aviso best-effort.
Se clasifica como riesgo residual, no como bloqueo de consistencia para dos
réplicas.

### 2.3 Aprobación automática por tiempo

La opción de compatibilidad `RequireEvidenceForTimeoutFallback=false` permitía
reactivar por configuración la aprobación sin evidencia. Se **eliminó** el
interruptor y su rama de compatibilidad. Ahora el tiempo es necesario pero nunca
suficiente: se exige OCR completado en ambos documentos, comparación
orientativa de nombres, ausencia de edición y ausencia de señales de riesgo.
Los expedientes que no cumplen permanecen `EnRevision` para revisión humana.
No se revocaron expedientes históricos ni se tocaron datos productivos.

### 2.4 Transferencias Semgrep C#

Se leyeron las transferencias de la sesión B y se aplicaron los seis parches
mínimos, sin exclusiones ni `nosemgrep`:

| Archivo | Problema comprobado | Cambio mínimo | Evidencia |
|---|---|---|---|
| `src/UniHome.Api/Program.cs` | `public partial class Program;` no parseado | `public partial class Program { }` | build + host de pruebas |
| `src/UniHome.Application/Ai/SearchAssistantService.cs` | collection expressions C# 12 en valores de diccionario e inicializador de índice `[field] = ...` | `new[] { ... }` y, en la corrección final, `{ field, new[] { message } }` | `AiAssistantServicesTests`, 8/8; Semgrep real sin `PartialParsing` |
| `src/UniHome.Infrastructure/Email/PasswordResetEmailTemplate.cs` | raw string `$$"""` | plantilla verbatim `@$"..."` con comillas escapadas | `PasswordResetEmailTemplateTests` |
| `src/UniHome.Infrastructure/Email/VerificationEmailTemplate.cs` | raw string `$$"""` | plantilla verbatim `@$"..."` con comillas escapadas | `VerificationEmailTemplateTests` |
| `src/UniHome.Infrastructure/Persistence/Mongo/AdminAudit/MongoAdminAuditMigration.cs` | raw string JSON del validador | plantilla verbatim con marcadores y `BsonDocument.Parse` | `MongoMigrationRegistryTests`, M13 y checksum |
| `src/UniHome.Infrastructure/Persistence/Mongo/Properties/MongoPropertyRepository.cs` | collection expressions C# 12 | `List<double>` / `Array.Empty<Property>()` | build + suites de publicación |

La sesión B verificó con Semgrep 1.188.0 que cinco de los seis archivos ya no
emitían `PartialParsing`; el único restante era
`SearchAssistantService.cs:274`. La causa no era `[message]` sino el
inicializador de índice `[field] = ...`, que el parser C# de Semgrep 1.188.0
tampoco reconoce. La corrección final aplicada en esta sesión fue el cambio
mínimo equivalente:

```csharp
ValidationFailed(new Dictionary<string, string[]>(StringComparer.Ordinal)
{
    { field, new[] { message } }
});
```

La semántica, el tipo `Dictionary<string, string[]>`, la comparación
`StringComparer.Ordinal`, el contenido y el comportamiento no cambian: se
sustituye un inicializador de índice por un inicializador de colección
equivalente.

**Semgrep real ejecutado localmente (2026-12-06):** Semgrep 1.188.0 en un venv
temporal (sin instalación global), con `p/security-audit`, `p/csharp` y
`p/secrets`, sobre `src`: **562 archivos escaneados, 0 hallazgos, 0 errores
`PartialParsing`**, exit 0. La allowlist compartida de `tools/semgrep` **no se
tocó**: sigue intacta y debe vaciarla la sesión B/humano después del scan real
del candidato integrado, porque ahora sus seis entradas son obsoletas.

## 3. Archivos modificados

### Producción

- `src/UniHome.Api/Program.cs`
- `src/UniHome.Api/appsettings.json`
- `src/UniHome.Application/Ai/SearchAssistantService.cs`
- `src/UniHome.Application/Verification/AutoDecision/AutomaticVerificationPolicy.cs`
- `src/UniHome.Application/Verification/AutoDecision/VerificationAutoDecisionOptions.cs`
- `src/UniHome.Infrastructure/Analysis/AnalysisTemporaryDirectory.cs` (nuevo)
- `src/UniHome.Infrastructure/Analysis/LocalDocumentAnalyzer.cs`
- `src/UniHome.Infrastructure/Analysis/PdfInspector.cs`
- `src/UniHome.Infrastructure/Analysis/PdfRasterizer.cs`
- `src/UniHome.Infrastructure/Analysis/TesseractCliOcrEngine.cs`
- `src/UniHome.Infrastructure/Configuration/DocumentAnalysisOptions.cs`
- `src/UniHome.Infrastructure/DependencyInjection.cs`
- `src/UniHome.Infrastructure/Email/PasswordResetEmailTemplate.cs`
- `src/UniHome.Infrastructure/Email/VerificationEmailTemplate.cs`
- `src/UniHome.Infrastructure/Persistence/Mongo/AdminAudit/MongoAdminAuditMigration.cs`
- `src/UniHome.Infrastructure/Persistence/Mongo/Properties/MongoPropertyRepository.cs`
- `src/UniHome.Infrastructure/Push/PushNotificationQueue.cs`
- `src/UniHome.Infrastructure/Push/PushNotificationWorker.cs`
- `src/UniHome.Infrastructure/Persistence/Mongo/Migrations/MongoDataProtectionMigration.cs` (nuevo)
- `src/UniHome.Infrastructure/Persistence/Mongo/Migrations/MongoMigrationRegistry.cs`
- `src/UniHome.Infrastructure/Persistence/Mongo/MongoIdentitySchemaGuard.cs`
- `src/UniHome.Infrastructure/Security/DataProtectionKeyCipher.cs` (nuevo)
- `src/UniHome.Infrastructure/Security/DataProtectionKeyRingOptions.cs` (nuevo)
- `src/UniHome.Infrastructure/Security/DataProtectionXmlRepository.cs` (nuevo)
- `src/UniHome.Infrastructure/Security/IDataProtectionKeyStore.cs` (nuevo)
- `src/UniHome.Infrastructure/Security/MongoDataProtectionKeyStore.cs` (nuevo)

### Pruebas

- `tests/UniHome.IntegrationTests/AuthRateLimitTests.cs`
- `tests/UniHome.IntegrationTests/RateLimitedApiFactory.cs`
- `tests/UniHome.IntegrationTests/SecurityEndpointMatrixTests.cs` (nuevo)
- `tests/UniHome.IntegrationTests/DataProtectionStartupTests.cs` (nuevo)
- `tests/UniHome.IntegrationTests/VerificationAutoDecisionEndpointTests.cs`
- `tests/UniHome.IntegrationTests/VerificationEndpointTests.cs`
- `tests/UniHome.UnitTests/Application/AutomaticVerificationTests.cs`
- `tests/UniHome.UnitTests/Application/UnitPhotosControllerTests.cs` (nuevo)
- `tests/UniHome.UnitTests/Infrastructure/DataProtectionKeyRingTests.cs` (nuevo)
- `tests/UniHome.UnitTests/Infrastructure/DataProtectionRegistrationTests.cs` (nuevo)
- `tests/UniHome.UnitTests/Infrastructure/MongoMigrationRegistryTests.cs`
- `tests/UniHome.UnitTests/Infrastructure/OcrSecurityTests.cs` (nuevo)
- `tests/UniHome.UnitTests/Infrastructure/PushNotificationQueueTests.cs` (nuevo)
- `tests/UniHome.UnitTests/Infrastructure/VerificationOptionsTests.cs`
- `tests/UniHome.UnitTests/UniHome.UnitTests.csproj`
- `tests/UniHome.UnitTests/packages.lock.json`

## 4. Data Protection distribuido

### 4.1 Diseño implementado

- `DataProtectionKeyRingOptions` (`DataProtection`):
  - `KeyEncryptionKey` Base64 de 32 bytes.
  - `CurrentKeyVersion` y `PreviousEncryptionKeys` para rotación.
  - Generación efímera solo en Development; fuera de Development es obligatoria
    y falla el arranque si falta.
- `DataProtectionKeyCipher`: AES-256-GCM, nonce aleatorio, tag de 16 bytes y AAD
  que incluye la versión. No usa JWT ni claves documentales.
- `MongoDataProtectionKeyStore`: colección `data_protection_keys`; `_id` es el
  nombre amigable de la clave; el XML nunca se guarda en claro.
- `DataProtectionXmlRepository`: implementa `IXmlRepository`; cifra antes de
  persistir y descifra al leer; falla cerrado ante XML corrupto.
- `M16-001`: crea la colección con el migrador. La API no ejecuta DDL; el guard
  de esquema reconoce la colección.
- Registro en DI con `SetApplicationName("UniHome")` y
  `KeyManagementOptions.XmlRepository`; la app usa el mismo nombre en todas las
  réplicas.

### 4.2 Comprobaciones

| Comprobación | Resultado |
|---|---|
| Persistencia compartida | Mongo, colección `data_protection_keys` |
| Identificador de aplicación | Constante `UniHome`, no content root |
| Protección en reposo | AES-256-GCM con clave exclusiva |
| Persistencia ante reinicios | Sí, en Mongo; fallback de archivo solo Development |
| Expiración/expulsión | Data Protection conserva sus claves; no hay TTL de colección. La rotación de la clave de cifrado requiere conservar anteriores |
| Cookies | Nombre/ruta/atributos sin cambios; payload ahora compartido |
| Antiforgery | Generado en instancia A y validado en B (prueba real) |
| Login/logout Swagger | Pruebas existentes y focalizadas pasan |
| Sesiones existentes | JWT móvil no cambia; cookies antiforgery antiguas pueden invalidarse una vez por el cambio de app name/key ring; Swagger las reemite |
| Dependencia no disponible | Con Mongo configurado, una lectura/escritura fallida o una colección ausente falla cerrado en Swagger; la API móvil no usa Data Protection |
| Arranque sin clave en Producción | **La API arranca**; Swagger se desactiva (404) y se registra un error explícito. Probado en `DataProtectionStartupTests` |
| Arranque con Mongo sin M16 | La API puede arrancar; el primer uso de antiforgery falla cerrado. No debe desplegarse sin aplicar M16 |
| M16 idempotente/no destructiva | Solo crea la colección; el runner tolera `NamespaceExists`; no elimina datos ni índices |
| Separación de claves | `DataProtection`, `Jwt` y `DocumentSecurity` son claves distintas |

### 4.3 Evidencia de pruebas

- `DosProveedoresIndependientes_CompartenKeyRingYPuedenDescifrarElMismoToken`:
  dos `IDataProtectionProvider` distintos con el mismo repositorio; el segundo
  descifra el valor protegido por el primero; el repositorio no contiene XML ni
  el valor en claro.
- `Antiforgery_GeneradoEnUnaInstancia_SeValidaEnOtra`: token antiforgery real de
  `IAntiforgery` generado en un proveedor y validado en otro.
- `KeyRingCipher_RotaClavesYRechazaContenedorManipulado`: rotación y detección
  de manipulación.
- `ConMongoConfigurado_ElKeyRingUsaElRepositorioCompartido` y
  `SinMongoConfigurado_NoSeRegistraElRepositorioCompartido`: cableado DI.
- `DataProtectionStartupTests`: en Producción sin clave, `/health/live` responde
  200 y `/swagger/login` responde 404; la API móvil no queda bloqueada.
- `SwaggerAccessTests`, `SwaggerBrowserLoginTests`,
  `SwaggerForwardedHeadersTests`: sin regresiones.

## 5. Política de aprobación automática

Regla efectiva, sin opción de reactivación insegura:

- `Enabled=false` o estado distinto de `EnRevision`: no decide.
- `RejectOnSuspiciousSignals=true`:
  - edición detectada → rechazo;
  - nombres diferentes → rechazo;
  - OCR fallido → rechazo.
- Aprobación inmediata por ML: ambos OCR completados, nombres coincidentes, sin
  edición, sin señales de riesgo.
- Respaldo por tiempo: solo con ambos OCR completados, nombres coincidentes, sin
  edición y sin señales de riesgo. Si no hay evidencia, permanece pendiente.
- Expedientes aprobados/rechazados no se reevalúan ni se revocan.

Se añadieron pruebas para aprobado/rechazado, OCR no disponible, nombres
diferentes, edición, ilegible, timeout con y sin evidencia, cola de pendientes y
dos réplicas compitiendo por el mismo expediente.

## 6. Rate limiting documental y Android

- Configuración vigente: `DocumentUploadPermitLimit=10`,
  `DocumentUploadWindowSeconds=60`, configurable por entorno.
- Redis distribuido obligatorio fuera de Development; no hay contadores locales
  por réplica ni evasión cambiando de instancia.
- La política se aplica antes del controlador: un 429 no deja estados parciales
  ni documentos a medio guardar.
- Reintentos normales: una INE y un comprobante por flujo caben en 10/60 s; el
  límite es por IP y no por cuenta.
- El backend devuelve `429 application/problem+json` y `Retry-After`.
- La app Android (lectura en `unihome-mobile-readonly`) ya interpreta `429` y
  `Retry-After`, muestra el mensaje y no borra el formulario; no requiere cambio
  de contrato.
- Riesgo residual: el límite por IP puede compartir cuota entre usuarios detrás
  de un NAT; es una decisión de seguridad/operación ya existente.

## 7. Pruebas ejecutadas

### 7.1 Comandos principales

```powershell
dotnet build UniHome.Backend.slnx -c Release --nologo
dotnet format UniHome.Backend.slnx --verify-no-changes --no-restore --verbosity minimal
dotnet test tests/UniHome.UnitTests/UniHome.UnitTests.csproj -c Release --no-build
dotnet test tests/UniHome.IntegrationTests/UniHome.IntegrationTests.csproj -c Release --no-build

# Corrección final Semgrep (ejecutada después del cierre de la suite completa)
dotnet format UniHome.Backend.slnx --verify-no-changes `
  --include src/UniHome.Application/Ai/SearchAssistantService.cs --no-restore
dotnet test tests/UniHome.UnitTests/UniHome.UnitTests.csproj -c Release --no-build `
  --filter "FullyQualifiedName~AiAssistantServicesTests"
```

### 7.2 Resultados consolidados

- Unitarias: **1510 aprobadas, 0 fallos, 1 omitida, 1511 totales**.
- Integración: **562 aprobadas, 0 fallos, 24 omitidas, 586 totales**.
- Total: **2072 aprobadas, 0 fallos, 25 omitidas**.
- Build Release: **0 advertencias, 0 errores**.
- Formato: **limpio**.
- `git diff --check`: **sin errores**.
- Restore `--locked-mode`: **correcto**.
- OpenAPI/specs filtrados: **31/31 aprobadas**.
- Corrección final Semgrep: build Release **0 advertencias/0 errores**;
  `AiAssistantServicesTests` **8/8**; formato del archivo **limpio**.
- Semgrep real local: **562 archivos, 0 hallazgos, 0 `PartialParsing`**.

La suite completa de 2072 pruebas corresponde al cierre previo a la corrección
final; no se repitió por instrucción explícita. La corrección posterior es un
cambio sintáctico equivalente y se validó con compilación Release, formato y
las 8 pruebas focalizadas de `AiAssistantServicesTests`.

La omitida unitaria es `TimeoutOcrEnUnix_MataElProcesoYNoDejaTemporales`, que
solo se ejecuta en Linux. Las 24 omitidas de integración son MongoDB/Cloudinary
reales; no se ejecutaron contra Atlas ni se reportan como aprobadas.

### 7.3 Pruebas nuevas relevantes

- Data Protection: 4 pruebas de key ring + 2 de registro DI.
- Push: 4 pruebas de cola (deshabilitada, capacidad, duplicado y consumidor
  único).
- Aprobación: evidencia de timeout, no evidencia, aprobado/rechazado y dos
  réplicas.
- Migración M16: colección, checksum y guard de esquema.
- Rate limiting: `Retry-After` en el 429 documental.
- Semgrep/transferencias: 33 unitarias (IA, plantillas, migraciones) y 62 de
  integración (OpenAPI, exploración, seguridad) focalizadas, sin fallos.
  Semgrep 1.188.0 real sobre `src`: 562 archivos, 0 hallazgos y 0
  `PartialParsing`.

## 8. Comparación con la línea base

| Indicador | Línea base de esta sesión | Cierre |
|---|---:|---:|
| Unitarias aprobadas | 1510 | 1510 |
| Unitarias omitidas | 1 | 1 |
| Integración aprobadas | 561 | 562 |
| Integración omitidas | 24 | 24 |
| Total aprobadas | 2071 | 2072 |
| Fallos | 0 | 0 |
| Seguridad de endpoints | 80/80 | 80/80 |
| OCR real | 6/6 | 6/6 (Windows) |

No se redujeron umbrales ni se deshabilitaron pruebas. Se retiró una prueba de
compatibilidad que fijaba el comportamiento inseguro de aprobación por tiempo,
porque la opción que la habilitaba ya no existe.

## 9. Riesgos para dos réplicas

| Área | Estado | Detalle |
|---|---|---|
| JWT | OK | Clave compartida obligatoria fuera de Development |
| Revocación de sesión | OK | Redis obligatorio; `FailClosed` |
| Refresh concurrente | OK | Rotación atómica por hash vigente |
| Rate limiting | OK | Redis distribuido; sin contadores locales |
| Caché de salida | OK | Redis compartido cuando está habilitado |
| Data Protection | OK | Key ring Mongo cifrado; app name consistente |
| Swagger sin clave en Producción | OK, degradado | Swagger se desactiva; API móvil y `/health/live` siguen disponibles |
| Antiforgery/Swagger | OK | Token generado en A validado en B |
| Auto-decisión | OK | CAS del expediente; prueba de dos réplicas |
| Push | Parcial | Cola por réplica; no duplica, pero no es durable ni reintenta |
| Migraciones al inicio | OK | M16 se aplica con el migrador; la API no hace DDL |
| Temporales OCR | OK | Directorio único por operación |
| Pool Mongo | OK | Cliente singleton por proceso |
| Estado local | Solo Development | Denylist/rate limiter/fallback de archivos |

El API móvil queda listo a nivel de código para dos réplicas **si** se aplica
`M16-001` y se configura la clave de Data Protection; no se declara certificado
ni disponible en producción porque no se desplegaron ni probaron dos réplicas.

## 10. Transferencias exactas a sesión B

1. **Secreto de Data Protection**
   - Variable: `DataProtection__KeyEncryptionKey` en Container Apps.
   - Valor: 32 bytes aleatorios en Base64; nunca en el repositorio.
   - Debe ser idéntica en todas las réplicas y estable ante reinicios.
   - Rotación: nueva clave en `DataProtection:KeyEncryptionKey` y las anteriores
     en `DataProtection:PreviousEncryptionKeys`, en orden.
   - Si falta en Producción: la API móvil arranca, `/health/live` responde 200 y
     Swagger se desactiva con 404; se registra un error sin imprimir la clave.
2. **Migración M16-001**
   - Ejecutar el migrador existente para crear `data_protection_keys` antes o
     junto con el despliegue.
   - Verificar que el usuario operativo de la API tenga lectura/escritura y
     `listIndexes` sobre la colección; no requiere `createCollection` después de
     la migración.
   - Confirmar que las dos réplicas apuntan a la misma base Mongo; si Mongo no
     está configurado, Data Protection usa archivos locales y no es HA.
3. **Semgrep real**
   - **Ejecutado localmente:** 562 archivos, 0 hallazgos y 0 `PartialParsing`
     con Semgrep 1.188.0 sobre el worktree de A.
   - Falta el scan del candidato **integrado** en CI y vaciar
     `tools/semgrep/partial-parsing-allowlist.txt`; al estar obsoleta, el gate
     fallará hasta que la sesión B/humano la vacíe. No se tocó desde A.
   - No se agregaron exclusiones ni `nosemgrep`; el gate debe validar el
     resultado real.
4. **CI Linux**
   - Ejecutar `TimeoutOcrEnUnix_MataElProcesoYNoDejaTemporales` y las pruebas
     OCR reales con Tesseract/Poppler.
5. **CI de integración**
   - Ejecutar las 24 pruebas MongoDB/Cloudinary reales con infraestructura
     efímera autorizada.
   - Si falta `data_protection_keys` con la clave configurada, Swagger (no la
     API móvil) responde con error cerrado hasta aplicar M16.
6. **Opcional, no bloqueante**
   - Evaluar un Outbox push durable si el producto exige entrega tras reinicios;
     no es necesario para la consistencia del API.
7. **No se requiere** afinidad de sesión para Swagger con el key ring compartido;
   no se debe usar como sustituto del key ring.

## 11. Riesgos residuales

1. Push best-effort: pérdida en reinicio, sin deduplicación ni reintentos; no
   afecta mensajes/visitas persistidos.
2. Si se pierde o rota mal la clave de Data Protection, las cookies antiforgery
   existentes dejan de validar; Swagger vuelve a pedir login. El API móvil no usa
   esa clave. Sin clave en Producción, Swagger se desactiva; sin M16, Swagger
   falla cerrado, pero la API móvil puede arrancar.
3. Semgrep 1.188.0 se ejecutó localmente sobre `src` con 0 hallazgos y 0
   `PartialParsing`. Queda pendiente el scan del candidato integrado en CI y el
   vaciado de la allowlist obsoleta; ese vaciado corresponde a B/humano y no se
   hizo desde A.
4. La colección del key ring crece con las claves de Data Protection; no tiene
   TTL. Es un volumen pequeño y se rota por política de Data Protection.
5. El fallback de archivos de Development no es compartido entre máquinas; es
   deliberadamente solo Development.
6. Si M16 no se aplica y el usuario de API no puede crear la colección, Swagger
   falla cerrado; el despliegue debe aplicar la migración.
7. Antivirus documental sigue ausente; el análisis actual cubre firma, MIME,
   tamaño, PDF activo y OCR/ELA, pero no malware para otros visores.
8. Metadatos PII (nombre original/nombre OCR) siguen en Mongo para revisión
   administrativa; el binario está cifrado.
9. No se ejecutaron dos réplicas reales en Azure; la prueba es de código/DI.
10. No se ejecutaron Stryker, Trivy, ZAP/RESTler ni SonarCloud localmente.

## 12. Rollback

No hay commits ni despliegues. Para revertir localmente, sin ejecutar ahora:

```powershell
git status --short
git diff --stat

# Revertir archivos rastreados (lista completa en la sección 3)
git restore -- src tests

# Retirar únicamente los archivos nuevos de esta sesión, tras revisarlos
Remove-Item src/UniHome.Infrastructure/Analysis/AnalysisTemporaryDirectory.cs
Remove-Item src/UniHome.Infrastructure/Persistence/Mongo/Migrations/MongoDataProtectionMigration.cs
Remove-Item src/UniHome.Infrastructure/Security -Recurse
Remove-Item tests/UniHome.IntegrationTests/SecurityEndpointMatrixTests.cs
Remove-Item tests/UniHome.UnitTests/Application/UnitPhotosControllerTests.cs
Remove-Item tests/UniHome.UnitTests/Infrastructure/DataProtectionKeyRingTests.cs
Remove-Item tests/UniHome.UnitTests/Infrastructure/DataProtectionRegistrationTests.cs
Remove-Item tests/UniHome.UnitTests/Infrastructure/OcrSecurityTests.cs
Remove-Item tests/UniHome.UnitTests/Infrastructure/PushNotificationQueueTests.cs
Remove-Item docs/cierre-final-sesion-a.md
```

Si se despliega, el rollback operativo es volver al digest anterior de Container
Apps; no ejecutar `git reset --hard`, `git clean -fd` ni force push. La colección
`data_protection_keys` puede conservarse (no afecta al código anterior) o
eliminarse con el migrador tras confirmar que no hay cookies pendientes.

## 13. Comandos de staging/commit para revisión humana (no ejecutados)

```powershell
git status --short --branch
git diff --check
git diff -- src/UniHome.Application/Ai/SearchAssistantService.cs
dotnet build UniHome.Backend.slnx -c Release --nologo
dotnet format UniHome.Backend.slnx --verify-no-changes --no-restore --verbosity minimal
dotnet test tests/UniHome.UnitTests/UniHome.UnitTests.csproj -c Release --no-build
dotnet test tests/UniHome.IntegrationTests/UniHome.IntegrationTests.csproj -c Release --no-build

# Incluye la corrección final y todos los cambios de esta sesión; no hay archivos de B.
git add src tests docs/cierre-final-sesion-a.md
git diff --cached --name-only | Select-String 'SearchAssistantService.cs'
git commit -m "security(api-ocr): compartir Data Protection y cerrar hardening E/F"
git show --stat --oneline HEAD
git status --short --branch
```

No se propone `git push`, `gh pr create`, merge ni despliegue desde esta sesión.

## 14. Estado de entrega

| Indicador | Estado |
|---|---|
| SESION_A | **READY_PARA_COMMIT** (sin commit; corrección final validada localmente, CI integrado pendiente) |
| SEMGREP_PARCHES | **6/6** parches aplicados + corrección final del inicializador de índice |
| SEMGREP_REAL | **PASS local**: 562 archivos, 0 hallazgos, 0 `PartialParsing`; CI integrado y vaciado de allowlist pendientes |
| COMPILACION | **PASS** Release: 0 advertencias, 0 errores |
| PRUEBAS_FOCALIZADAS | **PASS**: `AiAssistantServicesTests` 8/8; formato del archivo limpio |
| DATA_PROTECTION | **PASS local** (código/pruebas); requiere secreto y M16 en despliegue |
| MIGRACION_M16 | **READY_LOCAL**; no aplicada en Atlas |
| STARTUP_SIN_CONFIGURACION | API móvil arranca y `/health/live` 200; Swagger se desactiva (404) sin clave. Con M16 ausente, Swagger falla cerrado |
| COMPATIBILIDAD_ANDROID | **PRESERVADA** (sin cambios de contrato; JWT intacto; 429/Retry-After compatible) |
| ARCHIVOS_MODIFICADOS | Ver sección 3; 28 archivos rastreados modificados + 15 archivos nuevos |
| TRANSFERENCIAS_SESION_B | Ver sección 10 |
| RIESGOS_RESIDUALES | Ver sección 11 |
| BLOQUEOS | Semgrep del candidato integrado y vaciado de allowlist, M16 y secreto de Data Protection, timeout Linux, 24 pruebas Mongo/Cloudinary, push no durable, segunda réplica no desplegada |
| DATA_PROTECTION_DISTRIBUIDO | **PASS** (código y pruebas; requiere secreto y M16 en despliegue) |
| SWAGGER_ENTRE_REPLICAS | **PASS** (antiforgery cruzado probado; no desplegado) |
| PUSH_DISTRIBUIDO | **PARTIAL** (best-effort por réplica; sin durabilidad/reintentos) |
| POLITICA_APROBACION_OCR | **PASS** (sin opt-out inseguro) |
| RATE_LIMITING_ANDROID | **COMPATIBLE** (429 + Retry-After; Android lo interpreta) |
| CONTRATOS_BACKEND | **PRESERVADOS** |
| PREPARACION_DOS_REPLICAS | **READY** a nivel de código; no certificado en Azure |
| PRUEBAS_NUEVAS | 1 integración nueva (`DataProtectionStartupTests`) + pruebas focalizadas de Semgrep/DataProtection; 0 fallos |
| PRUEBAS_ACUMULADAS | 2072 aprobadas, 25 omitidas, 0 fallos (suite completa previa a la corrección final; la corrección se validó con 8 focalizadas) |
| CAMBIOS_REMOTOS | **NINGUNO** |

## 15. Corrección final Semgrep (2026-12-06)

Archivo único modificado en esta corrección:
`src/UniHome.Application/Ai/SearchAssistantService.cs`, línea 274.

```diff
-            [field] = new[] { message }
+            { field, new[] { message } }
```

El cambio sustituye un inicializador de índice por un inicializador de
colección equivalente. No cambia claves, valores, tipos, comparador,
validación ni respuesta pública.

Verificación ejecutada:

| Comprobación | Resultado |
|---|---|
| `dotnet build UniHome.Backend.slnx -c Release --nologo` | PASS: 0 advertencias, 0 errores |
| `dotnet test ... --filter "FullyQualifiedName~AiAssistantServicesTests"` | PASS: 8/8, 0 fallos, 0 omitidas |
| `dotnet format ... --verify-no-changes --include SearchAssistantService.cs` | PASS: exit 0 |
| Semgrep 1.188.0 real sobre `src` | PASS: 562 archivos, 0 hallazgos, 0 `PartialParsing`, exit 0 |
| `git diff --check` | PASS: sin errores |

No se modificaron allowlists, workflows, Android, Azure, infraestructura ni el
worktree B. No se instaló Semgrep globalmente: se usó el venv temporal de la
sesión B. La validación definitiva del candidato integrado y el vaciado de la
allowlist obsoleta quedan en CI/B, no en esta sesión.

```text
SEMGREP_CORRECCION_FINAL = APLICADA ({ field, new[] { message } })
COMPILACION = PASS (Release, 0 advertencias, 0 errores)
PRUEBAS_FOCALIZADAS = PASS (AiAssistantServicesTests 8/8; formato limpio)
SEMGREP_REAL = PASS (562 archivos, 0 hallazgos, 0 PartialParsing)
CONTRATOS_BACKEND = PRESERVADOS
SESION_A = READY_PARA_COMMIT
CAMBIOS_REMOTOS = NINGUNO
```
