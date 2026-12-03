# Despliegue de v1.10.0 a producción (2026-12-03)

| Campo | Valor |
|---|---|
| Versión | `1.10.0` (`Directory.Build.props`) |
| Contenido | M14: registro de tokens push (`POST`/`DELETE /api/v1/dispositivos/push-token`) y aviso push al recibir un mensaje de chat (PR #87) |
| Commit desplegado | `6e414ce0aa1806ed2064e4cfb30a529dcb5ce7ca` (merge del PR #87 en `main`) |
| CI del commit | Verde: `UniHome CI/CD - DevSecOps` #452 y `CodeQL` #364 (20 checks en éxito, 7 omitidos por ser manuales, 0 fallidos) |
| Tag | `v1.10.0` (anotado) → `6e414ce0aa1806ed2064e4cfb30a529dcb5ce7ca` |
| Revisión nueva | `unihome-api--v1100-20261203` |
| Revisión anterior | `unihome-api--del-fix-20261202` (imagen `eb87aa883a7d484197f6164c394ae8078dad67ba`, merge del PR #86) |
| Skill | `despliegue-azure`, con aprobación explícita de la responsable de la cuenta en cada escritura a Atlas y Azure |

## 1. Lectura previa

- `main` actualizado con `git pull --ff-only`; HEAD
  `6e414ce0aa1806ed2064e4cfb30a529dcb5ce7ca`, versión `1.10.0`.
- Antes del merge se comprobó que el número `M14-001` no chocaba con ninguna
  otra migración: ni `main`, ni las 73 ramas remotas, ni los PR abiertos
  declaraban otra versión `M14` o mayor (solo el `M99-001` ficticio de las
  pruebas del migrador).
- `plan --migration-credential` contra `unihome_verificacion`, versión por
  versión: `M01-001` a `M13-001` con 0 escrituras pendientes; `M14-001` como
  única pendiente, con 3 escrituras (crear `dispositivos_push`, crear
  `ix_dispositivos_push_cuenta_actualizado` y registrar `M14-001` en
  `migraciones`, checksum
  `86A3DDC169F5991E6C5A6E81E82C8339015CEE18A9FB00AE82351838F2C82522`).
- **Objetivo de rollback.** El plan original apuntaba a la imagen de v1.9.0
  (`5ad2930ec68c98a6d62fd1d503981f22d45669a6`), pero
  `az containerapp show` mostró que producción ya corría una imagen posterior:
  `eb87aa883a7d484197f6164c394ae8078dad67ba` (merge del PR #86, corrección del
  borrado de cuenta en cascada), revisión `unihome-api--del-fix-20261202`. El
  rollback se apuntó a **esa** imagen, la que corría sana justo antes del
  despliegue. Se confirmó presente en ACR con digest
  `sha256:07a18fe889fedb7a4850a2f7db8396f12a20db2ccc1b9d0059e611c2d43db143`.

## 2. Promoción de M14-001

```powershell
$env:UNIHOME_PROMOTION_AUTHORIZED_DATABASE = "unihome_verificacion"
dotnet run --project tools/UniHome.MongoMigrator -- promote --database unihome_verificacion `
  --confirm-database unihome_verificacion `
  --approval-ref "M14-001-PROD-20261203-01" --version M14-001
```

| Migración | `--approval-ref` | Estado inicial | Escrituras planificadas | Escrituras aplicadas | Verificación interna |
|---|---|---|---|---|---|
| `M14-001` | `M14-001-PROD-20261203-01` | `PartiallyApplied` | 3 | 4 | **VÁLIDA** |

`PartiallyApplied` describe la base (ya tiene colecciones de migraciones
anteriores), no la migración objetivo (ver `Memoria.md`, incidente 8). La
escritura extra frente a las planificadas es el conteo de la colección del
ledger, igual que en M08-001 (5 → 6), M09-001 (7 → 8) y M11-001 (4 → 5).

`verify --database unihome_verificacion --migration-credential --version <v>`
después de la promoción:

| Versiones | Registrada | Checksum coincide | Escrituras pendientes | Resultado |
|---|---|---|---|---|
| `M01-001`, `M01-002`, `M03-001`, `M05-001`, `M06-001`, `M07-001`, `M08-001`, `M09-001`, `M10-001`, `M11-001`, `M12-001`, `M13-001`, `M14-001` | `True` | `True` | 0 | **VÁLIDO** (las 13) |

## 3. Imagen y Container App

```powershell
az acr login --name acrunihomedev
docker build --tag acrunihomedev.azurecr.io/unihome-api:6e414ce0aa1806ed2064e4cfb30a529dcb5ce7ca .
docker push acrunihomedev.azurecr.io/unihome-api:6e414ce0aa1806ed2064e4cfb30a529dcb5ce7ca
```

Imagen confirmada en ACR (`az acr repository show`): digest
`sha256:c1db95a826c558ae8afe62b55528f12087cc0949c07a07eb65a5e6669479ac7c`,
creada el 2026-12-03 05:51 UTC.

```powershell
az containerapp update --name unihome-api --resource-group rg-unihome-dev `
  --image acrunihomedev.azurecr.io/unihome-api:6e414ce0aa1806ed2064e4cfb30a529dcb5ce7ca `
  --revision-suffix v1100-20261203
```

Solo se cambió la imagen. Una instantánea de solo lectura antes y después
(`az containerapp show`, solo nombres de variables, nunca valores) confirmó
que lo único distinto es el nombre de la revisión: CPU `0.25`, memoria
`0.5Gi`, réplicas `1`–`1`, ingress externo al puerto `8080`, identidad
`SystemAssigned`, modo `Single` y las mismas 33 variables de entorno. M14 no
requiere variables nuevas (`Push:Enabled` es `true` en `appsettings.json` y
`Push:ExpoAccessToken` es opcional).

## 4. Verificación posterior

| Comprobación | Resultado |
|---|---|
| Revisión `unihome-api--v1100-20261203` | `latestReadyRevisionName` en unos 60 s; `runningStatus: Running`, `provisioningState: Succeeded`, tráfico `100` % (modo `Single`) |
| `GET /health/live` | `200` |
| `GET /health/ready` | `200` |
| Cabecera `X-UniHome-Version` | `1.10.0` |
| `POST /api/v1/dispositivos/push-token` sin sesión | `401` (no `404` ni `503`), `Cache-Control: no-store` |
| `DELETE /api/v1/dispositivos/push-token` sin sesión | `401` (no `404` ni `503`), `Cache-Control: no-store` |
| Logs de consola de la revisión nueva | Sin errores ni excepciones |
| Application Insights (`appi-unihome-dev`) | Telemetría de `unihome-api--v1100-20261203` (requests y traces desde 06:00:23 UTC); 0 excepciones |

Avisos de arranque observados (nivel `Warning`, no errores):
`Failed to determine the https port for redirect` (lo disparan las sondas
internas por `http://localhost:8080`; `UseHttpsRedirection` no cambió en esta
versión), `No XML encryptor configured` y `Overriding HTTP_PORTS`. Application
Insights no conserva los mensajes de arranque de revisiones anteriores, así
que no hay línea base para compararlos; quedan anotados para revisarlos
aparte.

## 5. Rollback

**No se necesitó.** El comando quedó preparado sin ejecutarse, apuntando a
la imagen que corría antes del despliegue (`eb87aa8…`, merge del PR #86), no
a la de v1.9.0:

```powershell
az containerapp update --name unihome-api --resource-group rg-unihome-dev `
  --image acrunihomedev.azurecr.io/unihome-api:eb87aa883a7d484197f6164c394ae8078dad67ba `
  --revision-suffix rollback-v1100-20261203
```

## 6. Candados temporales

Para esta ventana la responsable de la cuenta quitó de
`.claude/settings.local.json` (no versionado) las reglas `deny` de
`dotnet run --project tools/UniHome.MongoMigrator*promote*` y
`az containerapp update`, y las repuso al terminar. Se verificó en modo
lectura que el JSON es válido y que ambas reglas están de nuevo (18 reglas,
las mismas que antes de la ventana). El resto de los candados nunca se tocó.

## 7. Pendiente

- Prueba en dispositivo con el equipo móvil: registrar un token real y
  recibir el aviso de un mensaje de chat.
- Revisar aparte los avisos de arranque de la sección 4.
