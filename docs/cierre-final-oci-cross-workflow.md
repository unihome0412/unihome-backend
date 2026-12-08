# Remediación OCI: evidencia entre workflows

Fecha: 2026-12-08 (hora del centro de México).
Repositorio: `unihome0412/unihome-backend`.
Rama local: `fix/oci-cross-workflow-evidence`.
Base exacta: `7140669260d33ad3d6807bee4624a643117c1ced` (`main`).
Directorio: `C:\Users\Admin\Proyectos\UniHome\unihome-backend-devsecops-final`.

No se ejecutó commit, push, PR, merge, `workflow_dispatch`, rerun, publicación
en ACR, firma Cosign ni despliegue. La evidencia remota se descargó en modo
lectura con `gh` y se conservó fuera del repositorio.

## 1. Falla observada

| Dato | Valor |
|---|---|
| Run OCI fallido | `47995745983` |
| Run CI de origen | `47993250779` |
| SHA esperado | `7140669260d33ad3d6807bee4624a643117c1ced` |
| Workflow OCI | `.github/workflows/oci-certification.yml` |
| Job fallido | `Publicar y firmar por digest` |
| Paso fallido | `Verificar SHA, pruebas, contratos e identidad del artefacto` |
| Comando | `python3 tools/ci/supply_chain.py verify` |
| Error | `La identidad fue creada para otro run.` |

La falla ocurría antes de Azure login, `docker push` y Cosign. No llegó a
publicarse ni firmarse ninguna imagen candidata.

## 2. Causa raíz

`supply_chain.py` verificaba la identidad de la imagen contra
`GITHUB_RUN_ID`, es decir, contra el run de OCI Certification. La evidencia
había sido producida por el run CI de origen, por lo que su `run_id` era
`47993250779` y nunca podía coincidir con `47995745983`.

El guard de OCI sí validaba el run de origen contra la API de GitHub, pero esa
identidad validada no se pasaba al verificador. El consumidor reutilizaba el
run equivocado.

Reproducción local con la evidencia real descargada:

```text
GITHUB_RUN_ID=47995745983, sin SOURCE_RUN_ID
::error::La identidad fue creada para otro run.
exit=1

GITHUB_RUN_ID=47995745983, SOURCE_RUN_ID=47993250779
Identidad, escaneo y SBOM verificados sin modificar la evidencia.
exit=0
```

## 3. Contrato de identidades

La corrección separa explícitamente cinco identidades que antes se confundían:

| Identidad | Origen | Uso |
|---|---|---|
| `SOURCE_RUN_ID` | Input de OCI, validado por el guard contra la API | Run CI dueño de la imagen, escaneo, SBOM y pruebas |
| `SOURCE_RUN_ATTEMPT` | Input opcional de OCI | Intento exacto del run CI; vacío conserva la tolerancia a reruns |
| `SOURCE_SHA` | Input `expected_sha`, validado contra `.head_sha` del run CI | Commit dueño de la evidencia y de la imagen |
| `CERTIFICATION_RUN_ID` | `${{ github.run_id }}` del workflow OCI | Run que publica, firma y atesta el digest |
| `PROMOTION_RUN_ID` | `${{ github.run_id }}` del CI/CD manual | Run que consume la certificación y crea la revisión de Container Apps |

`GITHUB_RUN_ID` y `GITHUB_SHA` no se reescriben ni se sobreescriben. En el CI
que produce la evidencia siguen siendo la autoridad por defecto. En OCI
Certification, `SOURCE_RUN_ID` y `SOURCE_SHA` prevalecen porque el guard ya los
confirmó contra la API de GitHub. El archivo `image-identity.json` nunca se usa
como autoridad para decidir qué run o commit se espera.

## 4. Cambios realizados

### 4.1 `tools/ci/supply_chain.py`

- `verify_identity()` acepta `expected_run_attempt` opcional y falla cerrado si
  no coincide con el `run_attempt` de la identidad.
- `_expected_evidence_commit()` usa `SOURCE_SHA` si existe; si no, `GITHUB_SHA`.
- `_expected_evidence_run_id()` usa `SOURCE_RUN_ID` si existe; si no,
  `GITHUB_RUN_ID`. Falla si ninguno está definido.
- `_expected_evidence_run_attempt()` usa `SOURCE_RUN_ATTEMPT` opcional.
- `_load_identity()` pasa las tres expectativas a `verify_identity()`.
- Se conserva sin cambios la verificación de tar, commit, repositorio, digest
  de config/manifiesto/índice, `rootfs_diff_ids`, Trivy, SBOM y checksum.

### 4.2 `.github/workflows/oci-certification.yml`

- Nuevo input opcional `source_run_attempt`.
- El guard valida contra la API: nombre, `.path` exacto
  `.github/workflows/ci.yml`, evento `workflow_dispatch`, rama `main`, SHA,
  estado `completed`, conclusión `success`, repositorio y, si se indicó, el
  intento exacto.
- El job `certify` define `SOURCE_RUN_ID` y `SOURCE_RUN_ATTEMPT` a nivel de job.
- El paso de verificación define `SOURCE_SHA`, `SOURCE_RUN_ID` y
  `SOURCE_RUN_ATTEMPT`; `supply_chain.py verify` los consume sin tocar
  `GITHUB_RUN_ID`.
- El chequeo inline refuerza commit, `run_id`, repositorio e intento antes de
  leer pruebas y contratos.
- La procedencia y la verificación de firma usan `SOURCE_SHA` como commit y
  `CERTIFICATION_RUN_ID` como run. `--run-id "$GITHUB_RUN_ID"` ya no se usa en
  la cadena de certificación.
- No se modifican identidad, checksums, SBOM ni reporte Trivy descargados.

### 4.3 `.github/workflows/ci.yml`

- `deploy-azure` distingue `PROMOTION_RUN_ID` (run actual) de
  `CERTIFICATION_RUN_ID` (input que identifica la certificación OCI).
- Las revisiones de promoción y rollback usan `PROMOTION_RUN_ID`; el valor es
  el mismo que antes, pero la identidad queda explícita.
- La evidencia de certificación se valida además contra esquema, repositorio,
  `run_id` y `run_attempt` bien formados antes de consumirla.
- No se reconstruye, publica ni firma desde el job de promoción.

## 5. Matriz de fallo cerrado

Todos los casos se probaron con la evidencia real del run
`47993250779` y el código corregido:

| Caso | Variables | Resultado |
|---|---|---|
| Consumo cruzado correcto | `GITHUB_RUN_ID=47995745983`, `SOURCE_RUN_ID=47993250779` | PASS |
| Run de origen incorrecto | `SOURCE_RUN_ID=47993250780` | FAIL: otro run |
| Intento exacto correcto | `SOURCE_RUN_ATTEMPT=1` | PASS |
| Intento exacto incorrecto | `SOURCE_RUN_ATTEMPT=2` | FAIL: otro intento |
| Sin `SOURCE_RUN_ID` | Solo `GITHUB_RUN_ID=47995745983` | FAIL: mismo-run estricto |
| `main` avanzó, SHA de origen correcto | `GITHUB_SHA` distinto, `SOURCE_SHA=7140669...` | PASS |
| Sin `SOURCE_SHA`, `GITHUB_SHA` distinto | Solo `GITHUB_SHA` distinto | FAIL: otro commit |
| `SOURCE_SHA` incorrecto | `SOURCE_SHA` distinto | FAIL: otro commit |

También se conservan las pruebas negativas existentes para tar sustituido,
configuración o capa manipuladas, manifiesto ambiguo, tag duplicado, ruta
insegura, artefacto Trivy distinto, config digest distinto, tag distinto, SBOM
ausente/vacío, checksum alterado, propiedad contradictoria, propiedad duplicada
y propiedad faltante.

## 6. Validación local

| Validación | Resultado |
|---|---|
| Pruebas focalizadas (`test_supply_chain`, `test_image_signing`, `test_oci_certification`, `test_ci_security`) | **152 aprobadas, 0 fallos** |
| Suite Python completa (`tools/ci`) | **492 consideradas, 490 aprobadas, 2 omitidas, 0 fallos** |
| YAML de los 7 workflows | **7/7 parsean** |
| `actionlint` sobre los 7 workflows | **0 hallazgos, exit 0** |
| Gitleaks historial completo | **244 commits, 0 findings** |
| Gitleaks worktree | 2 falsos positivos históricos ya conocidos: tag de imagen ACR en `infra/main.bicep` y token sintético en `PasswordRecoveryOptionsTests.cs`; 0 nuevos |
| `git diff --check` | **PASS** |
| Reproducción con evidencia real | **PASS** en el caso cruzado; FAIL en run/SHA/intento incorrectos |

No se ejecutó `dotnet build` ni pruebas .NET: no se modificó código de
producto, migraciones, API, Android, OCR, Cloudinary ni infraestructura.

## 7. Archivos modificados

```text
.github/workflows/ci.yml
.github/workflows/oci-certification.yml
tools/ci/supply_chain.py
tools/ci/test_ci_security.py
tools/ci/test_oci_certification.py
tools/ci/test_supply_chain.py
docs/cierre-final-oci-cross-workflow.md
```

No se modificaron secretos, federación OIDC, RBAC, Azure, ACR, Container Apps,
escala, MongoDB, Redis, Cloudinary, `src/`, migraciones ni contratos.

## 8. Estado y siguientes pasos

Estado local: cambios sin commit sobre
`fix/oci-cross-workflow-evidence`, con base exacta en `main`
`7140669260d33ad3d6807bee4624a643117c1ced`. El árbol estaba limpio antes de
crear la rama y no se alteró la rama previa.

Para validar en remoto, un humano debe:

1. Revisar el diff local y ejecutar `git diff --check`.
2. Hacer commit y push de la rama.
3. Abrir PR contra `main` y esperar los checks.
4. Tras el merge, ejecutar `oci-certification.yml` desde `main` con el
   `source_run_id` del CI manual exitoso, el `expected_sha` exacto y
   `confirm_publish`; opcionalmente fijar `source_run_attempt`.
5. Verificar que el job de certificación llegue a publicar y firmar el digest.

No se declara PASS remoto: la certificación OCI no se reejecutó en este
trabajo.

## 9. Riesgo residual

- La rama no se ha publicado; el workflow remoto aún ejecuta la versión
  anterior hasta el merge.
- La promoción sigue confiando en el run de certificación validado por API y en
  la firma keyless del digest; no se añadió una consulta separada del run CI de
  origen en el job de promoción.
- Gitleaks worktree conserva los dos falsos positivos históricos documentados;
  el historial completo está limpio.
