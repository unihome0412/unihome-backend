# Cierre de simulaciones prepublicación

Fecha: 2026-12-06.
Rama: `ci/final-devsecops-hardening`.
SHA base: `c74b7e3cf92212046e657185fe04c30bcb1b655f`.
Ámbito: simulaciones locales y estáticas, sin Azure, sin ACR, sin servicios
productivos, sin Docker y sin WSL.

## Resumen

| Clasificación | Cantidad |
|---|---:|
| PASS_REAL_LOCAL | 9 |
| PASS_SIMULACION | 5 |
| PASS_ESTATICO | 1 |
| PARTIAL | 0 |
| FAIL | 0 |
| NO_EJECUTADO | 0 |
| **Total** | **15** |

S04 se completó con escritura/lectura real entre dos procesos, autenticación
compartida, refresh, detención de una instancia, continuidad de la otra y
recuperación. Los trabajos Push en memoria siguen siendo best-effort y no se
presentan como persistidos.

## Matriz S01-S15

| ID | Simulación | Clasificación | Evidencia real |
|---|---|---|---|
| S01 | Despliegue candidato | PASS_REAL_LOCAL | API local con Mongo sintético, `/health/live` y `/health/ready` 200; configuración sintética; rechazo de candidato no certificado cubierto por pruebas estáticas de OCI |
| S02 | Dos instancias | PASS_REAL_LOCAL | Dos procesos API (5099/5100), misma base y clave sintéticas; 200/200 requests health OK |
| S03 | Sesiones | PASS_REAL_LOCAL | 585 pruebas de integración con Mongo local, incluye login, JWT, refresh, logout, revocación y expirados |
| S04 | Caída de una instancia | PASS_REAL_LOCAL | Registro/lectura entre procesos, patch y refresh entre instancias, A detenida, B continuó, A reiniciada y estado persistido |
| S05 | Rate limiting distribuido | PASS_SIMULACION | `AuthRateLimitTests` (8 pruebas) y configuración Redis compartida; Redis real productivo no usado |
| S06 | Data Protection | PASS_SIMULACION | Pruebas cross-provider/DI, key ring cifrado, rotación y startup; M16 local; persistencia real Azure pendiente |
| S07 | M16 | PASS_REAL_LOCAL | MongoDB 8.0.37 local: apply M01..M16, verify M16 VÁLIDO, segunda ejecución sin cambios |
| S08 | OCR concurrente | PASS_REAL_LOCAL | 1519 unitarias Windows con Tesseract/Poppler reales; OCR/PDF/timeout Unix; sin exposición de temporales |
| S09 | Expedientes | PASS_REAL_LOCAL | Pruebas Mongo de verificación + auto-decisión y endpoint; 55 pruebas Mongo específicas |
| S10 | Firma/cadena de suministro | PASS_SIMULACION | 40 pruebas de `image_signing`, identidad/digest/SBOM/atestación; sin Cosign real |
| S11 | Rollback | PASS_SIMULACION | Pruebas Python de deploy/rollback/drift y runbook estático; sin Azure |
| S12 | Fallos externos | PASS_SIMULACION | Pruebas de OCR no disponible, health/readiness, sesión fallback y manejo controlado; servicios externos no reales |
| S13 | CI/CD | PASS_ESTATICO | 464 pruebas Python; workflow OCI, gates, concurrencia, CD consume certificación y deploy fail-closed |
| S14 | Regresión funcional | PASS_REAL_LOCAL | 585 integración con Mongo + 66/66 OpenAPI + 80/80 matriz de seguridad; 11/11 ForwardedHeadersTests |
| S15 | Carga y concurrencia | PASS_REAL_LOCAL | 200 requests concurrentes a health en dos procesos; p50 11.55 ms, p95 29.25 ms, p99 148.96 ms, 0 errores; solo health, no rendimiento Azure |

## Detalle relevante

### S01 - arranque y readiness

Se ejecutó una API local en `127.0.0.1:5099` con:

- Mongo sintético en `127.0.0.1:27018`.
- Clave Data Protection sintética de 32 bytes.
- JWT, HMAC, salt y claves documentales sintéticas.
- `Redis__Enabled=false`, sin servicios externos.
- `Api__EnableSwagger=false`.

Resultado:

```text
/health/live  -> 200 Healthy
/health/ready -> 200 Healthy (storage disponible)
```

No se usaron secretos reales. La configuración se pasó por variables de entorno
del proceso de prueba y se descartó al detenerlo.

### S02 - dos procesos

Se levantaron dos procesos independientes con la misma base sintética y la
misma clave sintética, puertos 5099 y 5100. Se enviaron 200 solicitudes
concurrentes a `/health/live`, alternando ambos procesos:

```text
requests=200 ok=200 errors=0
p50=11.55 ms p95=29.25 ms p99=148.96 ms max=152.55 ms
```

Esto demuestra que dos procesos pueden coexistir y responder. No demuestra
failover de datos ni trabajos en segundo plano.

### S04 - caída de una instancia

Se usaron dos procesos API (5099 y 5100), la misma base Mongo sintética y la
misma configuración JWT/Data Protection de prueba. Escenario ejecutado:

```text
1. Registro de cuenta sintética por A (5099): 201.
2. Login por A y por B (5100): OK.
3. Perfil leído en B usando el token de A: OK.
4. PATCH de teléfono por B: +525551234567 persistido.
5. A detenida; B sigue leyendo el perfil y el teléfono: OK.
6. Refresh de la sesión de A ejecutado en B: OK.
7. A reiniciada; lectura del mismo perfil y teléfono por A: OK.
8. A y B detenidas al terminar; puertos liberados.
```

No se probaron trabajos Push en memoria ni una caída de Mongo/Redis; la
continuidad de datos persistidos y sesiones sí quedó verificada. El riesgo
residual de Push best-effort se mantiene documentado, no se presenta como
persistente.

### S07 - M16 real local

MongoDB local 8.0.37, puerto 27018, base `unihome_prepub_sim`, sin auth:

```text
M16-001: Registrada=True
Checksum coincide=True
Índices M16-001 coinciden=True
Escrituras pendientes=0
Resultado=VÁLIDO
Segunda ejecución: Sin cambios pendientes.
data_protection_keys: existe, 0 documentos iniciales.
```

No se ejecutó en Atlas. No se probaron permisos insuficientes ni fallo parcial
porque el Mongo local no usa autenticación.

### S14 - regresión y contratos

- Integración sin Mongo: **562 aprobadas, 24 omitidas, 0 fallidas**.
- Integración con Mongo local: **585 aprobadas, 1 omitida, 0 fallidas**
  (586 total; 23 pruebas Mongo y 11/11 `ForwardedHeadersTests` ejecutadas).
- La causa del conflicto anterior se corrigió en el fixture
  `ProductionApiFactory`: ya no fija una clave Data Protection que, combinada
  con la variable global de Mongo, intentaba registrar un key ring contra un
  Mongo vacío. No se deshabilitó el paralelismo global ni se añadieron
  exclusiones permanentes.
- OpenAPI/contract: **66/66**.
- Seguridad dedicada: incluida en la suite de integración.

### S15 - carga local

La prueba fue exclusivamente de health, no de endpoints de negocio. No se
presenta como throughput de Azure. El equipo local no es representativo de la
capacidad de Container Apps.

## Limitaciones de herramientas

- Docker/WSL no se usaron.
- Redis productivo no se usó; rate limiting distribuido se validó con dobles y
  pruebas existentes.
- Cloudinary no se ejecutó: no hay environment de pruebas dedicado.
- Atlas no se usó; M16 solo se probó en Mongo local sin auth.
- Cosign/Trivy reales no se ejecutaron; firma/atestación son simulaciones con
  fixtures, no certificación OCI.
- ZAP/RESTler/Stryker/OCR workflow dedicado siguen pendientes de GitHub Actions.

## Evidencia de no producción

- Todas las conexiones Mongo fueron a `127.0.0.1:27018`.
- No se usaron credenciales de Atlas, Redis, Cloudinary ni Azure.
- No se publicaron imágenes.
- No se ejecutaron comandos `az containerapp`, `gh workflow run` ni `gh run rerun`.
- Los procesos locales se detuvieron al terminar.

## Conclusión

Las simulaciones locales cubren arranque, dos procesos, sesiones, caída y
recuperación de una instancia con estado persistido, M16, OCR, expedientes,
cadena de suministro, rollback, fallos externos, CI/CD, regresión y carga
básica. La firma OCI real, los reintentos Push y el failover de infraestructura
Azure siguen fuera del alcance local y no se declaran aprobados. No se declara
certificación productiva.
