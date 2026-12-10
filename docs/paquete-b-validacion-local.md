# Paquete B - evidencia de validación local (2026-12-04)

> **Actualización posterior:** este documento conserva la evidencia local
> previa al push. El PR #99 se integró y sus runs remotos existen:
> CI final del PR `47398267642`, CI de `main` `47401729239`, CodeQL
> `47401729189` y CD `47404272389` (revisión
> `unihome-api--sha-47404272389-1`). La validación manual de Android
> reportada por el usuario el 2026-12-04 fue 18/18 PASS; ver
> `docs/paquete-b-compatibilidad-android.md`. Las frases "pendientes de
> push", "no es evidencia de GitHub Actions" y "validación física diferida"
> describen el momento en que se escribió esta evidencia, no el estado
> vigente.

Esta evidencia corresponde al worktree
`unihome-backend-paquete-b`, rama `security/paquete-b-hardening`, sobre la
línea base `c6382ffa64c9d1cfe9c56a966361bbed52b11141`. En el momento de
esta validación **no era evidencia de GitHub Actions ni de Azure**: los
controles remotos estaban pendientes de push y ejecución humana (ya existen
los runs `47398267642`, `47401729239`, `47401729189` y `47404272389`). Las
pruebas que requieren Mongo/Cloudinary/OCR reales se omitieron y **no se
cuentan como aprobadas**.

## Comandos ejecutados y resultado

| Comando | Resultado |
|---|---|
| `dotnet restore UniHome.Backend.slnx --locked-mode` | Correcto |
| `dotnet build UniHome.Backend.slnx -c Release -warnaserror --no-restore` | 0 advertencias, 0 errores |
| `dotnet format UniHome.Backend.slnx --verify-no-changes --no-restore` | Correcto, sin cambios |
| `dotnet test tests/UniHome.UnitTests/UniHome.UnitTests.csproj -c Release --no-build` | 1474/1474 aprobadas, 0 omitidas |
| `dotnet test tests/UniHome.IntegrationTests/UniHome.IntegrationTests.csproj -c Release --no-build` | 522 aprobadas, 24 omitidas, 546 descubiertas |
| `dotnet test ... --filter "FullyQualifiedName~OpenApi|...~SpecsCoverage|...~Swagger"` | 59/59 aprobadas |
| `python -m unittest discover -s tools/ci -p 'test_*.py'` | 346 descubiertas, 344 aprobadas, 2 omitidas (symlinks Windows) |
| `actionlint` sobre los 5 workflows | Correcto |
| `python -c "yaml.safe_load(...)"` sobre `ci.yml` y `publish-acr.yml` | Correcto |
| `git diff --check` | Correcto |
| `dotnet list UniHome.Backend.slnx package --vulnerable --include-transitive` | Sin paquetes vulnerables |

## Pruebas nuevas o fortalecidas

- `ImageContentInspectorTests`, `PhotoReferenceTests`,
  `UnitPhotoValidatorTests` (PNG/JPEG truncados), `VerificationDocumentValidatorTests`
  (PDF con escapes hexadecimales, `/OpenAction`, nombres bidi).
- `ConfirmEmailServiceTests` y `ConfirmEmailEndpointTests`: cuenta ya confirmada
  con código arbitrario responde igual que correo inexistente; mismo código
  recién consumido conserva idempotencia.
- `VisitServicesTests` y `StartConversationServiceTests`: unidad
  `Aprobada + Ocupado/Mantenimiento` no es visitable ni abre chat.
- `UnitPhotoEndpointTests`: foto pública de dueño suspendido se oculta.
- `ListMyNotificationsServiceTests`: aislamiento por destinatario.
- `test_supply_chain.py`, `test_ci_security.py`,
  `test_azure_cd_workflow.py`: identidad de artefacto, SBOM, digest, Dockle
  checksum, promoción bloqueada por discrepancia/reporte/digest inválido y
  ausencia de reconstrucción en deploy.
- **B.1:** checkout de `container-lint`/`container-scan` antes de descargar,
  separación `scan` (anota y genera checksum) vs `verify` (no modifica la
  evidencia), checksum original del SBOM, metadatos contradictorios/duplicados,
  `run_id`/repositorio y aceptación de `run_attempt` distinto en reejecuciones.
  La corrección SonarCloud de `ImageContentInspectorTests` se compiló y sus 5
  pruebas pasaron; no se repitieron las suites .NET completas porque el resto
  del cambio es CI/Python.
- **B.2 (artefactos reales del run `47383187350`):** el TAR descargado se
  inspeccionó sin extraerlo. Valores observados:
  `docker_engine_id=sha256:7c11210409cd7778158f9a42f4b77ce63c5779722dac046c5b364b2d45346301`
  (índice OCI), `oci_config_digest=sha256:4cf58e441b2a7fc230e29f71760590e30a3541cf90ec7a3330e2af096e86765c`
  (ImageID de Trivy), `oci_manifest_digest=sha256:9448fb13466b24094767d5b513c7f1cf8815ba9996c7084224c90d91bc001e42`,
  `tar_sha256=9721b915daae71794a21a8c738b90086d5dfeb5e96722f37eefc713f8dd3863c`.
  La lógica anterior comparaba el `image_id` de Docker (`7c1121...`) contra el
  `ImageID` de Trivy (`4cf58e...`) y por eso fallaba; la nueva compara el
  `oci_config_digest` (`4cf58e...`) contra Trivy y valida el engine ID contra
  el índice del TAR. La lógica nueva generó identidad schema 2, anotó el SBOM
  real, generó su checksum y `verify` terminó con `0` sin modificar los bytes
  de la evidencia. En el deploy, un ID cargado desconocido se bloquea aunque
  los `rootfs_diff_ids` coincidan; solo se aceptan el engine ID, el índice OCI
  o el config digest certificados, y las capas se comprueban siempre como
  control complementario. El ajuste final añadió 4 pruebas negativas de
  identidad cargada; se ejecutaron solo las pruebas afectadas
  (`test_azure_cd_workflow.py` 35/35 y `test_supply_chain.py` 40/40, 75 en
  total), sin repetir la suite Python completa.

## Limitaciones de la validación local

- No se ejecutó Docker local (prohibido), por lo que no se generó un SBOM real
  ni se ejecutó Trivy/Dockle/Container Smoke. El SBOM está configurado y sus
  invariantes están cubiertas por pruebas Python; la generación real queda para
  el run remoto.
- No se ejecutó Stryker.NET (job manual), ZAP, RESTler, Pact ni Cloudinary
  Integration. No se declaran resultados.
- No se ejecutó `az containerapp update`; la promoción por digest está
  implementada y probada estáticamente, pero no verificada contra Azure.
- No se ejecutó SonarCloud, CodeQL, Semgrep, Gitleaks ni Trivy de imagen sobre
  esta rama.
- La validación física de Android se reportó manualmente el 2026-12-04:
  18/18 escenarios PASS, sin incidencias. No se adjuntó artefacto
  instrumental; es evidencia reportada por el usuario, no automatización ni
  certificación. Ver `docs/paquete-b-compatibilidad-android.md`.
