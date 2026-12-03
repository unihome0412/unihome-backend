# Despliegue — Habilitación de recuperación de contraseña (`PasswordRecovery__ResetLinkBaseUrl`)

**Fecha de ejecución:** 2026-12-03  
**Estado:** **Aplicado y verificado en `rg-unihome-dev` (`unihome-api--pwd-recovery-20261203`).** Rollback no requerido.

## 1. Resumen del cambio

En producción (`unihome-api` en `rg-unihome-dev`), `SmtpPasswordResetEmailSender` ya está implementado, pero no envía el correo de recuperación mientras falte `PasswordRecovery__ResetLinkBaseUrl`.

- **Variable a configurar (no sensible):**
  `PasswordRecovery__ResetLinkBaseUrl=https://unihome0412.github.io/unihome-landing-page/restablecer`
- **No requiere `PasswordRecovery__AndroidAppScheme`:** la URL base es `https://` pura (`PasswordRecoveryOptions.TryBuildResetUrl` genera `https://unihome0412.github.io/unihome-landing-page/restablecer?token=...`). La página puente `restablecer.html` en GitHub Pages se encarga de limpiar el token de la barra del navegador, intentar abrir `unihome://restablecer?token=...` / `intent://...` (`mx.unihome.app`) y ofrecer copia manual del código durante pruebas cerradas.
- **No requiere secretos nuevos ni migraciones de MongoDB** (la colección de tokens de recuperación `M01-002` y SMTP Brevo ya existen en el entorno).
- **No requiere reconstruir la imagen Docker** si únicamente se habilita la variable sobre la revisión sana vigente; si además se despliega un commit nuevo de `main`, se aplican imagen y variable en una sola revisión (ver Opción B).

---

## 2. Prerrequisitos obligatorios antes de tocar Azure

1. **Publicar la landing page en GitHub Pages (`unihome0412/unihome-landing-page`, rama `main`):**
   ```powershell
   git -C "c:\Users\picaz\Downloads\UniHome_Landing\landing" push origin main
   ```
2. **Confirmar que la página puente responde `200 OK` por HTTPS sin redirección:**
   ```powershell
   curl.exe -I "https://unihome0412.github.io/unihome-landing-page/restablecer"
   ```
   Debe devolver `HTTP/2 200` (GitHub Pages sirve `restablecer.html` directo en `/restablecer`).
3. **Verificar sesión de Azure y estado actual en modo solo lectura (capturar revisión/imagen sana para rollback):**
   ```powershell
   az account show --query "{name:name, id:id, user:user.name}" -o table
   az containerapp show --name unihome-api --resource-group rg-unihome-dev `
     --query "{latestRevision:properties.latestRevisionName, image:properties.template.containers[0].image, activeRevisionsMode:properties.configuration.activeRevisionsMode}" -o table
   az containerapp revision list --name unihome-api --resource-group rg-unihome-dev `
     --query "[?properties.active].{name:name, health:properties.healthState, running:properties.runningState, traffic:properties.trafficWeight}" -o table
   ```
   Confirmar que `activeRevisionsMode` es `Single`, que la revisión actual está `Healthy`, y que la imagen actual existe en `acrunihomedev`.

---

## 3. Ejecución del despliegue (elegir Opción A o B)

### Opción A — Solo habilitar `PasswordRecovery__ResetLinkBaseUrl` (sin nueva imagen, menor riesgo)

`--set-env-vars` agrega la variable sin modificar las demás variables ni los secretos ya configurados:

```powershell
az containerapp update --name unihome-api --resource-group rg-unihome-dev `
  --set-env-vars "PasswordRecovery__ResetLinkBaseUrl=https://unihome0412.github.io/unihome-landing-page/restablecer" `
  --revision-suffix pwd-recovery-20261203
```

### Opción B — Desplegar además una imagen nueva desde `main` (en una sola revisión)

```powershell
$sha = git rev-parse HEAD
az acr login --name acrunihomedev
docker build --tag "acrunihomedev.azurecr.io/unihome-api:$sha" .
docker push "acrunihomedev.azurecr.io/unihome-api:$sha"

# Confirmar digest real en ACR antes de actualizar Container Apps
az acr repository show-manifests --name acrunihomedev --repository unihome-api --orderby time_desc --top 3 -o table

az containerapp update --name unihome-api --resource-group rg-unihome-dev `
  --image "acrunihomedev.azurecr.io/unihome-api:$sha" `
  --set-env-vars "PasswordRecovery__ResetLinkBaseUrl=https://unihome0412.github.io/unihome-landing-page/restablecer" `
  --revision-suffix "pwd-recovery-20261203"
```

---

## 4. Verificación posterior obligatoria

1. **Estado de la nueva revisión:**
   ```powershell
   az containerapp revision list --name unihome-api --resource-group rg-unihome-dev `
     --query "[?properties.active].{name:name, health:properties.healthState, running:properties.runningState, traffic:properties.trafficWeight}" -o table
   ```
   Esperado: `health: Healthy`, `running: RunningAtMaxScale`, `traffic: 100`.
2. **Probes HTTPS:**
   ```powershell
   curl.exe -i "https://unihome-api.agreeablesky-4cd63e24.eastus.azurecontainerapps.io/health/live"
   curl.exe -i "https://unihome-api.agreeablesky-4cd63e24.eastus.azurecontainerapps.io/health/ready"
   ```
   Esperado: ambos `200 OK`.
3. **Prueba funcional de extremo a extremo (con cuenta de prueba controlada):**
   - Invocar `POST /api/v1/auth/recuperacion/solicitud` con un correo registrado de pruebas.
   - Confirmar llegada del correo con enlace `https://unihome0412.github.io/unihome-landing-page/restablecer?token=...`.
   - Abrir el enlace en navegador/móvil y verificar que `?token=...` desaparece de la barra de direcciones.
   - Completar el cambio de contraseña en la app (`POST /api/v1/auth/recuperacion/confirmacion`) y comprobar login con la nueva contraseña.

---

## 5. Rollback preparado (no ejecutar salvo fallo)

Si la nueva revisión no alcanza `Healthy` o falla `/health/ready`:

```powershell
# Si solo se aplicó Opción A (quitar la variable):
az containerapp update --name unihome-api --resource-group rg-unihome-dev `
  --remove-env-vars "PasswordRecovery__ResetLinkBaseUrl" `
  --revision-suffix rollback-pwd-recovery-20261203

# Si se aplicó Opción B (restaurar además la imagen sana previa):
az containerapp update --name unihome-api --resource-group rg-unihome-dev `
  --image "acrunihomedev.azurecr.io/unihome-api:<sha-anterior-sano>" `
  --remove-env-vars "PasswordRecovery__ResetLinkBaseUrl" `
  --revision-suffix rollback-pwd-recovery-20261203
```

---

## 6. Registro de ventana ejecutada (2026-12-03)

| Control | Resultado observado |
|---|---|
| Suscripción Azure activa | `Azure subscription 1` (`6d553636-41d1-4c29-bbb3-418894b0b659`, `unihome0412@gmail.com`) |
| `HEAD https://unihome0412.github.io/unihome-landing-page/restablecer` | `HTTP/1.1 200 OK` (13,898 bytes, `text/html; charset=utf-8`, sin redirección) |
| `HEAD https://unihome0412.github.io/unihome-landing-page/privacy.html` | `HTTP/1.1 200 OK` (19,198 bytes, `text/html; charset=utf-8`) |
| Revisión previa (objetivo de rollback) | `unihome-api--ai-20261203` (`Healthy`, `RunningAtMaxScale`, `traffic: 100`) |
| Imagen conservada (Opción A) | `acrunihomedev.azurecr.io/unihome-api:05d19545f076e822649b8492ec602bdabf9c5e48` |
| Operación ejecutada | `az containerapp update --name unihome-api --resource-group rg-unihome-dev --set-env-vars "PasswordRecovery__ResetLinkBaseUrl=https://unihome0412.github.io/unihome-landing-page/restablecer" --revision-suffix pwd-recovery-20261203` |
| Revisión nueva | `unihome-api--pwd-recovery-20261203` (`provisioningState: Succeeded`, `health: Healthy`, `running: RunningAtMaxScale`, `traffic: 100`) |
| Variable verificada en Container App | `PasswordRecovery__ResetLinkBaseUrl=https://unihome0412.github.io/unihome-landing-page/restablecer` |
| `GET /health/live` | `200 OK` (`status: Healthy`, `version: 1.9.0`) |
| `GET /health/ready` | `200 OK` (`status: Healthy`, `storage: Healthy`, `8.2 ms`) |
| Rollback | No requerido |
| Pruebas locales | `PasswordRecoveryOptionsTests` 26/26 PASS; `test_azure_cd_workflow.py` 24/24 PASS |
