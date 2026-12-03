# Despliegue de v1.11.0 a producción (2026-12-03)

| Campo | Valor |
|---|---|
| Versión | `1.11.0` (`Directory.Build.props`) |
| Contenido | M15: visitas a unidades (horario del arrendador, turnos libres, solicitar, listar y cambiar estado; PR #90) |
| Commit desplegado | `f1c2ce9842db4a541721bed203890b26a6878aa7` (merge del PR #90 en `main`) |
| CI del commit | Verde: `UniHome CI/CD - DevSecOps` #465 (13 jobs en éxito, 6 omitidos por ser manuales, 0 fallidos) y `CodeQL` #377. El PR #90 tuvo 15 checks en éxito y 7 omitidos |
| Tag | `v1.11.0` (anotado, objeto `692cb4041f09bda8af0ec7d3b7b63d43714b07c4`) → `f1c2ce9842db4a541721bed203890b26a6878aa7`, subido a `origin` con confirmación |
| Revisión nueva | `unihome-api--v1110-20261203` |
| Revisión anterior | `unihome-api--v1100-ai-20261203` (imagen `29096f72d1f748de372ad17ce36b11e3cde6c3b5`) |
| Skill | `despliegue-azure`, con aprobación explícita de la responsable de la cuenta en cada escritura a Atlas y Azure |

## 1. Lectura previa

- `main` actualizado con `git pull --ff-only`; HEAD
  `f1c2ce9842db4a541721bed203890b26a6878aa7`, versión `1.11.0`.
- El número `M15-001` no choca con ninguna otra migración: ni `main`, ni las
  75 ramas remotas, ni los 5 PR abiertos declaran otra versión `M15` o mayor.
- `plan --migration-credential` contra `unihome_verificacion`, versión por
  versión: `M01-001` a `M14-001` con 0 escrituras pendientes; `M15-001` como
  única pendiente, con 6 escrituras (crear `horarios_visita` y `visitas`, los
  índices `ux_visitas_arrendador_fecha_hora_activa`,
  `ix_visitas_estudiante_creado` e `ix_visitas_arrendador_creado`, y registrar
  `M15-001` en `migraciones`, checksum
  `84085BC858CB3E7467A7765C47151DEDA03955BB89F6980A734744C4B28114A4`).
- **Objetivo de rollback.** `az containerapp show` mostró la revisión
  `unihome-api--v1100-ai-20261203` (`Running`, tráfico `100` %, modo
  `Single`) con la imagen `29096f72d1f748de372ad17ce36b11e3cde6c3b5`, presente
  en ACR con digest
  `sha256:b0eb029f7b9cd22c9093b4222be89c7cd31c6c27e88ff711b86a98748900bcce`.
- **Origen de esa imagen.** `29096f7` es un commit de la rama
  `feat/generative-ai-assistant` (PR #89) que integra `main` (v1.10.0) en esa
  rama; se desplegó antes del merge del PR #89 (`ed30397`) y reporta versión
  `1.10.0`. `git merge-base --is-ancestor 29096f7 f1c2ce9` → sí es ancestro.
  Frente a v1.10.0 (`6e414ce`) agrega el asistente de IA (búsqueda en lenguaje
  natural y redacción de anuncios con Gemini), la vigencia de 10 minutos del
  token de recuperación y `PasswordRecovery__ResetLinkBaseUrl`. Lo que entró
  después a `main` con el merge del PR #89 (`d95bfa5`) son solo pruebas y
  `.gitleaksignore`. v1.11.0 contiene todo lo que corría más M15.
- **Variables de entorno (solo nombres).** La revisión activa tenía 36
  variables y 16 secretos. `docs/despliegue-v1.10.0.md` registra 33
  variables en `unihome-api--v1100-20261203`. No se pudo comparar nombre por
  nombre con esa revisión porque `az containerapp revision` sigue bajo
  candado (incluida la lectura) y no se buscó rodearlo. Las 3 de diferencia
  corresponden a lo registrado o esperado: `PasswordRecovery__ResetLinkBaseUrl`
  (`docs/despliegue-password-recovery.md`, revisión `pwd-recovery-20261203`) y
  `Ai__ApiKey` (secretRef) y `Ai__Model`, del despliegue
  `v1100-ai-20261203`, que no tiene registro propio en `docs/`. Como el update
  solo cambia la imagen, las 36 se conservan.

## 2. Promoción de M15-001

```powershell
$env:UNIHOME_PROMOTION_AUTHORIZED_DATABASE = "unihome_verificacion"
dotnet run --project tools/UniHome.MongoMigrator -- promote --database unihome_verificacion `
  --confirm-database unihome_verificacion `
  --approval-ref "M15-001-PROD-20261203-01" --version M15-001
```

| Migración | `--approval-ref` | Estado inicial | Escrituras planificadas | Escrituras aplicadas | Verificación interna |
|---|---|---|---|---|---|
| `M15-001` | `M15-001-PROD-20261203-01` | `PartiallyApplied` | 6 | 7 | **VÁLIDA** |

`PartiallyApplied` describe la base (ya tiene colecciones de migraciones
anteriores), no la migración objetivo. La escritura extra es el conteo de la
colección del ledger, igual que en M14-001 (3 → 4).

`verify --database unihome_verificacion --migration-credential --version <v>`
después de la promoción:

| Versiones | Registrada | Checksum coincide | Índices coinciden | Escrituras pendientes | Resultado |
|---|---|---|---|---|---|
| `M01-001`, `M01-002`, `M03-001`, `M05-001`, `M06-001`, `M07-001`, `M08-001`, `M09-001`, `M10-001`, `M11-001`, `M12-001`, `M13-001`, `M14-001`, `M15-001` | `True` | `True` | `True` | 0 | **VÁLIDO** (las 14) |

La primera corrida de `verify` se interrumpió a mano y se repitió completa;
`verify` es de solo lectura.

## 3. Imagen y Container App

```powershell
az acr login --name acrunihomedev
docker build --tag acrunihomedev.azurecr.io/unihome-api:f1c2ce9842db4a541721bed203890b26a6878aa7 .
docker push acrunihomedev.azurecr.io/unihome-api:f1c2ce9842db4a541721bed203890b26a6878aa7
```

Imagen confirmada en ACR (`az acr repository show`): digest
`sha256:f502dba886fe3c0bda6acca9d8c6051ff075e29935376308e67e25b3d05e7111`,
creada el 2026-12-03 21:30 UTC.

```powershell
az containerapp update --name unihome-api --resource-group rg-unihome-dev `
  --image acrunihomedev.azurecr.io/unihome-api:f1c2ce9842db4a541721bed203890b26a6878aa7 `
  --revision-suffix v1110-20261203
```

Solo se cambió la imagen. Una instantánea de solo lectura antes y después
(`az containerapp show`, solo nombres, nunca valores) salió idéntica: CPU
`0.25`, memoria `0.5Gi`, réplicas `1`–`1`, ingress externo al puerto `8080`,
identidad `SystemAssigned`, modo `Single`, 2 sondas, las mismas 36 variables
de entorno y los mismos 16 secretos. M15 no requiere variables nuevas.

## 4. Verificación posterior

| Comprobación | Resultado |
|---|---|
| Revisión `unihome-api--v1110-20261203` | `latestReadyRevisionName` en unos 40 s; `runningStatus: Running`, `provisioningState: Succeeded`, tráfico `100` % (modo `Single`) |
| `GET /health/live` | `200` |
| `GET /health/ready` | `200` |
| Cabecera `X-UniHome-Version` | `1.11.0` |
| `GET /api/v1/mis-horarios-visita` sin sesión | `401`, `Cache-Control: no-store` |
| `PUT /api/v1/mis-horarios-visita` sin sesión | `401`, `Cache-Control: no-store` |
| `GET /api/v1/unidades/{unitId}/horarios-visita` sin sesión | `401`, `Cache-Control: no-store` |
| `POST /api/v1/unidades/{unitId}/visitas` sin sesión | `401`, `Cache-Control: no-store` |
| `GET /api/v1/visitas?rol=estudiante` sin sesión | `401`, `Cache-Control: no-store` |
| `PATCH /api/v1/visitas/{requestId}/estado` sin sesión | `401`, `Cache-Control: no-store` |
| Logs de consola de la revisión nueva | Sin errores ni excepciones |
| Application Insights (`appi-unihome-dev`) | Traces y requests de `unihome-api--v1110-20261203` (requests desde 21:45:43 UTC); 0 excepciones y 0 traces de nivel error |

Ninguna ruta nueva respondió `404` ni `503`, así que el schema guard
encuentra `horarios_visita` y `visitas` con M15-001 aplicada.

Avisos de arranque (nivel `Warning`, no errores), los mismos cuatro que en
v1.10.0: `HttpsRedirectionMiddleware` (`Failed to determine the https port for
redirect`), `Hosting.Diagnostics` (`Overriding HTTP_PORTS`) y los dos de
DataProtection (`No XML encryptor configured` y el repositorio en disco).

## 5. Rollback

**No se necesitó.** El comando quedó preparado sin ejecutarse, apuntando a la
imagen que corría antes del despliegue:

```powershell
az containerapp update --name unihome-api --resource-group rg-unihome-dev `
  --image acrunihomedev.azurecr.io/unihome-api:29096f72d1f748de372ad17ce36b11e3cde6c3b5 `
  --revision-suffix rollback-v1110-20261203
```

## 6. Candados temporales

Para esta ventana la responsable de la cuenta quitó de
`.claude/settings.local.json` (no versionado) las reglas `deny` de
`dotnet run --project tools/UniHome.MongoMigrator*promote*` y
`az containerapp update`, y las repuso al terminar. Se verificó en modo
lectura que el JSON es válido y que ambas reglas están de nuevo (18 reglas,
las mismas que antes de la ventana). `az containerapp revision`
nunca se destapó (por eso la comparación de variables de la sección 1 es por
conteo y registro, no nombre por nombre). El resto de los candados nunca se
tocó.

## 7. Pendiente

- Prueba en dispositivo con el equipo móvil: horario del arrendador, solicitar,
  confirmar, rechazar y cancelar una visita, y recibir los avisos push.
- Registrar aparte el despliegue `v1100-ai-20261203` (asistente de IA), que se
  hizo desde la rama del PR #89 antes de su merge y no tiene documento propio.
- Revisar aparte los avisos de arranque de la sección 4.
