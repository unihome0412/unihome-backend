# Paquete B — evidencia de validación local (2026-12-04)

Esta evidencia corresponde al worktree
`unihome-backend-paquete-b`, rama `security/paquete-b-hardening`, sobre la
línea base `c6382ffa64c9d1cfe9c56a966361bbed52b11141`. **No es evidencia de
GitHub Actions ni de Azure**: los controles remotos siguen pendientes de push
y ejecución humana. Las pruebas que requieren Mongo/Cloudinary/OCR reales se
omitieron y **no se cuentan como aprobadas**.

## Comandos ejecutados y resultado

| Comando | Resultado |
|---|---|
| `dotnet restore UniHome.Backend.slnx --locked-mode` | Correcto |
| `dotnet build UniHome.Backend.slnx -c Release -warnaserror --no-restore` | 0 advertencias, 0 errores |
| `dotnet format UniHome.Backend.slnx --verify-no-changes --no-restore` | Correcto, sin cambios |
| `dotnet test tests/UniHome.UnitTests/UniHome.UnitTests.csproj -c Release --no-build` | 1474/1474 aprobadas, 0 omitidas |
| `dotnet test tests/UniHome.IntegrationTests/UniHome.IntegrationTests.csproj -c Release --no-build` | 522 aprobadas, 24 omitidas, 546 descubiertas |
| `dotnet test ... --filter "FullyQualifiedName~OpenApi|...~SpecsCoverage|...~Swagger"` | 59/59 aprobadas |
| `python -m unittest discover -s tools/ci -p 'test_*.py'` | 318 descubiertas, 316 aprobadas, 2 omitidas (symlinks Windows) |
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
- La validación física de Android queda diferida por decisión del usuario.
