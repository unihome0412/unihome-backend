# Matriz de pruebas por operación

Las 80 operaciones del catálogo OpenAPI real (`/openapi/v1.json`, confirmado
por `tests/UniHome.IntegrationTests/OpenApiTests.cs::OpenApi_DebeExponerLas80OperacionesDelCatalogoVigente`
y, por construcción, por `tests/UniHome.IntegrationTests/SpecsCoverageTests.cs`),
con su cobertura real de pruebas unitarias, de integración y de seguridad. El
detalle completo de cada fila vive en `specs/<modulo>/<archivo>.md`; esta
tabla resume y enlaza, no sustituye la spec.

## Metodología

- La columna **Unitarias** es "Sí" solo si existe un método de prueba en
  `tests/UniHome.UnitTests` que instancia directamente el servicio de
  `Application` (o, cuando no hay uno, el componente equivalente) que
  implementa la operación — verificado con `Grep` contra el repo real, no
  inferido. **"N/A (arquitectura)"** marca la única excepción real
  encontrada: `GET /api/v1/fotos/{photoRef}`, cuya lógica vive directamente
  en el controlador y no en un servicio de `Application`;
  `tests/UniHome.UnitTests/UniHome.UnitTests.csproj` no referencia
  `UniHome.Api` por convención del proyecto (ningún controlador de este
  repo tiene prueba unitaria directa — todos se prueban por integración),
  así que forzar una prueba de controlador aquí rompería esa convención sin
  cerrar ningún hueco real: la integración ya cubre la ruta de punta a
  punta (ver su spec).
- La columna **Integración** es "Sí" si existe una prueba HTTP real contra
  `WebApplicationFactory` (`tests/UniHome.IntegrationTests`) para la ruta.
- La columna **Seguridad dedicada** solo marca pruebas *adicionales* a la
  cobertura dinámica de base (ver abajo): casos como un claim de admin
  falsificado (`*_ConClaimAdminFalso_DebeResponder403`) o acceso cruzado a
  un recurso ajeno (`OperacionesSobreRecursoAjeno_DebenResponder403`), que
  ejercitan directamente un riesgo OWASP concreto. `—` no significa "sin
  seguridad": significa que esa operación solo tiene la cobertura dinámica
  de base, igual que las demás.
- **Resultado de este bloque: 0 operaciones sin alguno de los tres tipos de
  prueba.** Un hueco real se encontró y se cerró aquí mismo: `GET
  /api/v1/unidades/{unitId}/inquilinos` no tenía prueba unitaria dedicada a
  `ListUnitTenantsService`; se agregó
  `tests/UniHome.UnitTests/Application/ListUnitTenantsServiceTests.cs` (4
  casos: propio/200, ajeno/403, inexistente/404, llamante no elegible/403).

### Por qué todas las filas tienen cobertura de seguridad dinámica

`tools/ci/zap_dast.py` (DAST pasivo con OWASP ZAP) y
`tools/ci/restler/normalize_openapi.py` + `restler_prepare.py` (fuzzing
RESTler) construyen su recorrido/gramática a partir del documento OpenAPI
real en runtime, no de una lista fija — por construcción cubren las 80
operaciones. `POST /api/v1/auth/logout` y `DELETE /api/v1/cuentas/mi-cuenta`
se aíslan en pasadas RESTler separadas (`logout-settings`/`delete-settings`
en `restler_prepare.py`, con `destructive_operations_isolated: true` en su
resumen) para no invalidar la sesión/cuenta que usa el resto de la
secuencia principal; igual quedan cubiertas, solo en una corrida distinta
del mismo job. `tools/ci/test_zap_dast.py` tiene pruebas reales
que fijan la cobertura del fixture local del repo — eso es verificable hoy
ejecutando esa suite Python. Es cobertura **por diseño de la herramienta**,
no el resultado de un run de CI ya ejecutado contra el catálogo completo en
GitHub Actions: ese run real, su *run id* y su reporte son evidencia del
**Bloque 4** de esta auditoría, no de este bloque.

### Pact (contrato de consumidor)

Ninguna de las 80 operaciones tiene hoy un contrato Pact real: `pacts/`
solo contiene `pacts/README.md`, que documenta que los contratos deben
venir de pruebas de consumidor reales de la app Android (nunca generados
desde el propio OpenAPI) y que el job `pact-contract` permanece
desactivado (`UNIHOME_ENABLE_PACT=true` sin activar) hasta recibirlos. No
se inventó ningún contrato para esta auditoría.

## Tabla

| Módulo | Operación | Unitarias | Integración | Seguridad dedicada* | Spec |
|---|---|---|---|---|---|
| M01-autenticacion | `POST /api/v1/auth/confirmacion-correo` | Sí | Sí | `Confirmar_CuentaConfirmadaConCodigoArbitrario_RespondeIgualQueCorreoInexistente`, `Confirm_SobreCuentaYaConfirmada_ConCodigoArbitrario_NoRevelaLaCuenta` (anti-enumeración) | [M01-autenticacion/post-auth-confirmacion-correo.md](../specs/M01-autenticacion/post-auth-confirmacion-correo.md) |
| M01-autenticacion | `POST /api/v1/auth/confirmacion-correo/reenvio` | Sí | Sí | — | [M01-autenticacion/post-auth-confirmacion-correo-reenvio.md](../specs/M01-autenticacion/post-auth-confirmacion-correo-reenvio.md) |
| M01-autenticacion | `POST /api/v1/auth/login` | Sí | Sí | — | [M01-autenticacion/post-auth-login.md](../specs/M01-autenticacion/post-auth-login.md) |
| M01-autenticacion | `POST /api/v1/auth/logout` | Sí | Sí | ruta incluida en `AUTHENTICATED_OPERATIONS` de `tools/ci/zap_dast.py` (caso explícito de operación autenticada para el DAST) | [M01-autenticacion/post-auth-logout.md](../specs/M01-autenticacion/post-auth-logout.md) |
| M01-autenticacion | `POST /api/v1/auth/recuperacion/confirmacion` | Sí | Sí | — | [M01-autenticacion/post-auth-recuperacion-confirmacion.md](../specs/M01-autenticacion/post-auth-recuperacion-confirmacion.md) |
| M01-autenticacion | `POST /api/v1/auth/recuperacion/solicitud` | Sí | Sí | — | [M01-autenticacion/post-auth-recuperacion-solicitud.md](../specs/M01-autenticacion/post-auth-recuperacion-solicitud.md) |
| M01-autenticacion | `POST /api/v1/auth/refresh` | Sí | Sí | — | [M01-autenticacion/post-auth-refresh.md](../specs/M01-autenticacion/post-auth-refresh.md) |
| M01-autenticacion | `POST /api/v1/auth/registro` | Sí | Sí | — | [M01-autenticacion/post-auth-registro.md](../specs/M01-autenticacion/post-auth-registro.md) |
| M01-autenticacion | `DELETE /api/v1/cuentas/mi-cuenta` | Sí | Sí | ruta incluida en `AUTHENTICATED_OPERATIONS` de `tools/ci/zap_dast.py` | [M01-autenticacion/delete-cuentas-mi-cuenta.md](../specs/M01-autenticacion/delete-cuentas-mi-cuenta.md) |
| M02-perfil | `GET /api/v1/perfil/mi-perfil` | Sí | Sí | — | [M02-perfil/get-perfil-mi-perfil.md](../specs/M02-perfil/get-perfil-mi-perfil.md) |
| M02-perfil | `PATCH /api/v1/perfil/mi-perfil` | Sí | Sí | Sí | [M02-perfil/patch-perfil-mi-perfil.md](../specs/M02-perfil/patch-perfil-mi-perfil.md) |
| M02-perfil | `PUT /api/v1/perfil/mi-universidad` | Sí | Sí | — | [M02-perfil/put-perfil-mi-universidad.md](../specs/M02-perfil/put-perfil-mi-universidad.md) |
| M03-universidades | `GET /api/v1/admin/universidades` | Sí | Sí | — | [M03-universidades/get-admin-universidades.md](../specs/M03-universidades/get-admin-universidades.md) |
| M03-universidades | `POST /api/v1/admin/universidades` | Sí | Sí | `Crear_ConClaimAdminFalso_DebeResponder403` (escalamiento de privilegio, OWASP API5) | [M03-universidades/post-admin-universidades.md](../specs/M03-universidades/post-admin-universidades.md) |
| M03-universidades | `PUT /api/v1/admin/universidades/{id}` | Sí | Sí | — | [M03-universidades/put-admin-universidades-id.md](../specs/M03-universidades/put-admin-universidades-id.md) |
| M03-universidades | `PUT /api/v1/admin/universidades/{id}/estado` | Sí | Sí | `CambiarEstado_ConClaimAdminFalso_DebeResponder403` (escalamiento de privilegio, OWASP API5) | [M03-universidades/put-admin-universidades-id-estado.md](../specs/M03-universidades/put-admin-universidades-id-estado.md) |
| M03-universidades | `GET /api/v1/universidades` | Sí | Sí | — | [M03-universidades/get-universidades.md](../specs/M03-universidades/get-universidades.md) |
| M04-exploracion | `POST /api/v1/exploracion/busqueda-ia` | Sí | Sí | `EndpointsIa_SinApiKeyConfigurada_Responden503SinFiltrarSecretos` (sin fuga de secretos), `EndpointsIa_ConDatosInvalidosYRateLimit_Responden400Y429` (consumo de recursos, OWASP API4) | [M04-exploracion/post-exploracion-busqueda-ia.md](../specs/M04-exploracion/post-exploracion-busqueda-ia.md) |
| M04-exploracion | `GET /api/v1/exploracion/lista` | Sí | Sí | — | [M04-exploracion/get-exploracion-lista.md](../specs/M04-exploracion/get-exploracion-lista.md) |
| M04-exploracion | `GET /api/v1/exploracion/mapa` | Sí | Sí | — | [M04-exploracion/get-exploracion-mapa.md](../specs/M04-exploracion/get-exploracion-mapa.md) |
| M04-exploracion | `GET /api/v1/unidades/{unitId}/ficha` | Sí | Sí | — | [M04-exploracion/get-unidades-unitId-ficha.md](../specs/M04-exploracion/get-unidades-unitId-ficha.md) |
| M04-exploracion | `GET /api/v1/unidades/{unitId}/tarjeta` | Sí | Sí | — | [M04-exploracion/get-unidades-unitId-tarjeta.md](../specs/M04-exploracion/get-unidades-unitId-tarjeta.md) |
| M05-propiedades-unidades | `POST /api/v1/asistente/redaccion-espacio` | Sí | Sí | `RedaccionEspacio_SinSesionResponde401_YConSesionDevuelveBorrador` (autenticación, OWASP API2), `EndpointsIa_SinApiKeyConfigurada_Responden503SinFiltrarSecretos`, `EndpointsIa_ConDatosInvalidosYRateLimit_Responden400Y429` (OWASP API4) | [M05-propiedades-unidades/post-asistente-redaccion-espacio.md](../specs/M05-propiedades-unidades/post-asistente-redaccion-espacio.md) |
| M05-propiedades-unidades | `GET /api/v1/fotos/{photoRef}` | N/A (arquitectura); `PhotoReferenceTests` cubre la referencia opaca y `UnitPhotoValidatorTests`/`ImageContentInspectorTests` el contenido, no el controlador | Sí | `FotoBorrador_SoloDebeEntregarseAlPropietario`, `FotoOcupada_SoloDebeEntregarseAlPropietario`, `FotoPublica_DeDuenoSuspendido_DebeOcultarse`, `FotoInexistente_DebeResponder404`, `FotoPublica_DebeEntregarseSinSesionSinExponerCloudinary` | [M05-propiedades-unidades/get-fotos-photoRef.md](../specs/M05-propiedades-unidades/get-fotos-photoRef.md) |
| M05-propiedades-unidades | `GET /api/v1/mi-resumen` | Sí | Sí | — | [M05-propiedades-unidades/get-mi-resumen.md](../specs/M05-propiedades-unidades/get-mi-resumen.md) |
| M05-propiedades-unidades | `GET /api/v1/mis-propiedades` | Sí | Sí | — | [M05-propiedades-unidades/get-mis-propiedades.md](../specs/M05-propiedades-unidades/get-mis-propiedades.md) |
| M05-propiedades-unidades | `POST /api/v1/propiedades` | Sí | Sí | — | [M05-propiedades-unidades/post-propiedades.md](../specs/M05-propiedades-unidades/post-propiedades.md) |
| M05-propiedades-unidades | `POST /api/v1/propiedades/{propertyId}/unidades` | Sí | Sí | `OperacionesSobreRecursoAjeno_DebenResponder403` (BOLA/IDOR) | [M05-propiedades-unidades/post-propiedades-propertyId-unidades.md](../specs/M05-propiedades-unidades/post-propiedades-propertyId-unidades.md) |
| M05-propiedades-unidades | `POST /api/v1/publicaciones/primera/terminos` | Sí | Sí | — | [M05-propiedades-unidades/post-publicaciones-primera-terminos.md](../specs/M05-propiedades-unidades/post-publicaciones-primera-terminos.md) |
| M05-propiedades-unidades | `GET /api/v1/unidades/{unitId}/detalle` | Sí | Sí | — | [M05-propiedades-unidades/get-unidades-unitId-detalle.md](../specs/M05-propiedades-unidades/get-unidades-unitId-detalle.md) |
| M05-propiedades-unidades | `POST /api/v1/unidades/{unitId}/fotos` | Sí | Sí | `Add_UnidadAjena_DebeDevolverForbidden`, `Fotos_ConContenidoFalsoODemasiadas_DebenResponder400`, `Validate_PngTruncado_DebeRechazarse`, `Validate_JpegSinMarcadorDeFin_DebeRechazarse` | [M05-propiedades-unidades/post-unidades-unitId-fotos.md](../specs/M05-propiedades-unidades/post-unidades-unitId-fotos.md) |
| M05-propiedades-unidades | `PUT /api/v1/unidades/{unitId}/servicios` | Sí | Sí | — | [M05-propiedades-unidades/put-unidades-unitId-servicios.md](../specs/M05-propiedades-unidades/put-unidades-unitId-servicios.md) |
| M05-propiedades-unidades | `GET /api/v1/unidades/{unitId}/vista-previa` | Sí | Sí | — | [M05-propiedades-unidades/get-unidades-unitId-vista-previa.md](../specs/M05-propiedades-unidades/get-unidades-unitId-vista-previa.md) |
| M05-propiedades-unidades | `PUT /api/v1/unidades/{unitId}/zona-reglas` | Sí | Sí | — | [M05-propiedades-unidades/put-unidades-unitId-zona-reglas.md](../specs/M05-propiedades-unidades/put-unidades-unitId-zona-reglas.md) |
| M06-verificacion | `GET /api/v1/admin/expedientes` | Sí | Sí | — | [M06-verificacion/get-admin-expedientes.md](../specs/M06-verificacion/get-admin-expedientes.md) |
| M06-verificacion | `GET /api/v1/admin/expedientes/{id}` | Sí | Sí | `IndicadorSospechoso_OrdenaPrimeroYExigeAdministrador` (rol administrativo) | [M06-verificacion/get-admin-expedientes-id.md](../specs/M06-verificacion/get-admin-expedientes-id.md) |
| M06-verificacion | `POST /api/v1/admin/expedientes/{id}/aprobar` | Sí | Sí | — | [M06-verificacion/post-admin-expedientes-id-aprobar.md](../specs/M06-verificacion/post-admin-expedientes-id-aprobar.md) |
| M06-verificacion | `GET /api/v1/admin/expedientes/{id}/documentos/{tipo}` | Sí | Sí | — | [M06-verificacion/get-admin-expedientes-id-documentos-tipo.md](../specs/M06-verificacion/get-admin-expedientes-id-documentos-tipo.md) |
| M06-verificacion | `POST /api/v1/admin/expedientes/{id}/rechazar` | Sí | Sí | — | [M06-verificacion/post-admin-expedientes-id-rechazar.md](../specs/M06-verificacion/post-admin-expedientes-id-rechazar.md) |
| M06-verificacion | `GET /api/v1/expedientes/documentos/{token}` | Sí | Sí | `EnlaceDeDocumento_EsTemporalExigeAdminYAuditaElAcceso` (token firmado + rol) | [M06-verificacion/get-expedientes-documentos-token.md](../specs/M06-verificacion/get-expedientes-documentos-token.md) |
| M06-verificacion | `GET /api/v1/expedientes/mi-expediente` | Sí | Sí | — | [M06-verificacion/get-expedientes-mi-expediente.md](../specs/M06-verificacion/get-expedientes-mi-expediente.md) |
| M06-verificacion | `POST /api/v1/expedientes/mi-expediente/comprobante` | Sí | Sí | — | [M06-verificacion/post-expedientes-mi-expediente-comprobante.md](../specs/M06-verificacion/post-expedientes-mi-expediente-comprobante.md) |
| M06-verificacion | `POST /api/v1/expedientes/mi-expediente/ine` | Sí | Sí | — | [M06-verificacion/post-expedientes-mi-expediente-ine.md](../specs/M06-verificacion/post-expedientes-mi-expediente-ine.md) |
| M06-verificacion | `GET /api/v1/mi-publicacion/estado-mapa` | Sí | Sí | — | [M06-verificacion/get-mi-publicacion-estado-mapa.md](../specs/M06-verificacion/get-mi-publicacion-estado-mapa.md) |
| M06-verificacion | `POST /api/v1/publicaciones/primera/enviar` | Sí | Sí | — | [M06-verificacion/post-publicaciones-primera-enviar.md](../specs/M06-verificacion/post-publicaciones-primera-enviar.md) |
| M07-favoritos | `GET /api/v1/favoritos` | Sí | Sí | — | [M07-favoritos/get-favoritos.md](../specs/M07-favoritos/get-favoritos.md) |
| M07-favoritos | `DELETE /api/v1/favoritos/{unitId}` | Sí | Sí | — | [M07-favoritos/delete-favoritos-unitId.md](../specs/M07-favoritos/delete-favoritos-unitId.md) |
| M07-favoritos | `PUT /api/v1/favoritos/{unitId}` | Sí | Sí | — | [M07-favoritos/put-favoritos-unitId.md](../specs/M07-favoritos/put-favoritos-unitId.md) |
| M08-chat | `GET /api/v1/conversaciones` | Sí | Sí | — | [M08-chat/get-conversaciones.md](../specs/M08-chat/get-conversaciones.md) |
| M08-chat | `GET /api/v1/conversaciones/{conversationId}/mensajes` | Sí | Sí | `ListarMensajes_NoParticipante_DebeResponder403`, `ListAsync_NoParticipante_DebeDevolverForbidden` | [M08-chat/get-conversaciones-conversationId-mensajes.md](../specs/M08-chat/get-conversaciones-conversationId-mensajes.md) |
| M08-chat | `POST /api/v1/conversaciones/{conversationId}/mensajes` | Sí | Sí | `EnviarMensaje_NoParticipante_DebeResponder403`, `SendAsync_NoParticipante_DebeDevolverForbidden` | [M08-chat/post-conversaciones-conversationId-mensajes.md](../specs/M08-chat/post-conversaciones-conversationId-mensajes.md) |
| M08-chat | `POST /api/v1/unidades/{unitId}/conversaciones` | Sí | Sí | `StartAsync_UnidadAprobadaPeroNoDisponible_DebeDevolverNotFound`, `IniciarConversacion_ConSuPropiaUnidad_DebeResponder403` | [M08-chat/post-unidades-unitId-conversaciones.md](../specs/M08-chat/post-unidades-unitId-conversaciones.md) |
| M09-ocupacion | `POST /api/v1/unidades/unirse` | Sí | Sí | — | [M09-ocupacion/post-unidades-unirse.md](../specs/M09-ocupacion/post-unidades-unirse.md) |
| M09-ocupacion | `GET /api/v1/unidades/{unitId}/inquilinos` | Sí (agregada en este bloque) | Sí | — | [M09-ocupacion/get-unidades-unitId-inquilinos.md](../specs/M09-ocupacion/get-unidades-unitId-inquilinos.md) |
| M09-ocupacion | `DELETE /api/v1/unidades/{unitId}/inquilinos/{tenantAccountId}` | Sí | Sí | — | [M09-ocupacion/delete-unidades-unitId-inquilinos-tenantAccountId.md](../specs/M09-ocupacion/delete-unidades-unitId-inquilinos-tenantAccountId.md) |
| M09-ocupacion | `GET /api/v1/unidades/{unitId}/invitacion` | Sí | Sí | — | [M09-ocupacion/get-unidades-unitId-invitacion.md](../specs/M09-ocupacion/get-unidades-unitId-invitacion.md) |
| M09-ocupacion | `PUT /api/v1/unidades/{unitId}/mantenimiento` | Sí | Sí | — | [M09-ocupacion/put-unidades-unitId-mantenimiento.md](../specs/M09-ocupacion/put-unidades-unitId-mantenimiento.md) |
| M09-ocupacion | `DELETE /api/v1/unidades/{unitId}/mi-vinculo` | Sí | Sí | — | [M09-ocupacion/delete-unidades-unitId-mi-vinculo.md](../specs/M09-ocupacion/delete-unidades-unitId-mi-vinculo.md) |
| M10-renta | `GET /api/v1/mi-resumen-renta/{periodo}` | Sí | Sí | — | [M10-renta/get-mi-resumen-renta-periodo.md](../specs/M10-renta/get-mi-resumen-renta-periodo.md) |
| M10-renta | `GET /api/v1/unidades/{unitId}/renta/mis-pagos` | Sí | Sí | — | [M10-renta/get-unidades-unitId-renta-mis-pagos.md](../specs/M10-renta/get-unidades-unitId-renta-mis-pagos.md) |
| M10-renta | `PUT /api/v1/unidades/{unitId}/renta/{periodo}` | Sí | Sí | — | [M10-renta/put-unidades-unitId-renta-periodo.md](../specs/M10-renta/put-unidades-unitId-renta-periodo.md) |
| M10-renta | `PUT /api/v1/unidades/{unitId}/renta/{periodo}/division` | Sí | Sí | — | [M10-renta/put-unidades-unitId-renta-periodo-division.md](../specs/M10-renta/put-unidades-unitId-renta-periodo-division.md) |
| M10-renta | `GET /api/v1/unidades/{unitId}/renta/{periodo}/mi-renta` | Sí | Sí | — | [M10-renta/get-unidades-unitId-renta-periodo-mi-renta.md](../specs/M10-renta/get-unidades-unitId-renta-periodo-mi-renta.md) |
| M10-renta | `GET /api/v1/unidades/{unitId}/renta/{periodo}/pagos` | Sí | Sí | — | [M10-renta/get-unidades-unitId-renta-periodo-pagos.md](../specs/M10-renta/get-unidades-unitId-renta-periodo-pagos.md) |
| M10-renta | `POST /api/v1/unidades/{unitId}/renta/{periodo}/pagos/{tenantAccountId}` | Sí | Sí | `RegistrarPago_UnidadAjena_DebeResponder403`, `RegisterAsync_UnidadAjena_DebeDevolverForbidden` (BOLA/IDOR) | [M10-renta/post-unidades-unitId-renta-periodo-pagos-tenantAccountId.md](../specs/M10-renta/post-unidades-unitId-renta-periodo-pagos-tenantAccountId.md) |
| M11-reparaciones | `GET /api/v1/unidades/{unitId}/reparaciones` | Sí | Sí | — | [M11-reparaciones/get-unidades-unitId-reparaciones.md](../specs/M11-reparaciones/get-unidades-unitId-reparaciones.md) |
| M11-reparaciones | `POST /api/v1/unidades/{unitId}/reparaciones` | Sí | Sí | — | [M11-reparaciones/post-unidades-unitId-reparaciones.md](../specs/M11-reparaciones/post-unidades-unitId-reparaciones.md) |
| M11-reparaciones | `PUT /api/v1/unidades/{unitId}/reparaciones/{reparacionId}/estado` | Sí | Sí | `CambiarEstado_ComoInquilino_DebeResponder403`, `ChangeStatusAsync_ComoInquilino_DevuelveForbidden` (rol + pertenencia) | [M11-reparaciones/put-unidades-unitId-reparaciones-reparacionId-estado.md](../specs/M11-reparaciones/put-unidades-unitId-reparaciones-reparacionId-estado.md) |
| M12-notificaciones | `GET /api/v1/notificaciones` | Sí | Sí | `ListAsync_SoloDevuelveNotificacionesDelDestinatarioAutenticado` (aislamiento horizontal) | [M12-notificaciones/get-notificaciones.md](../specs/M12-notificaciones/get-notificaciones.md) |
| M13-administracion | `GET /api/v1/admin/cuentas` | Sí | Sí | — | [M13-administracion/get-admin-cuentas.md](../specs/M13-administracion/get-admin-cuentas.md) |
| M13-administracion | `PUT /api/v1/admin/cuentas/{accountId}` | Sí | Sí | — | [M13-administracion/put-admin-cuentas-accountId.md](../specs/M13-administracion/put-admin-cuentas-accountId.md) |
| M13-administracion | `PUT /api/v1/admin/cuentas/{accountId}/estado` | Sí | Sí | `CambiarEstado_SinPrivilegioAdministrativo_DebeResponder403`, `CambiarEstado_UnAdminSobreSuPropiaCuenta_DebeResponder403`, `SetStatusAsync_UnAdminIntentaCambiarSuPropioEstado_DevuelveForbidden` (vertical + autoprotección) | [M13-administracion/put-admin-cuentas-accountId-estado.md](../specs/M13-administracion/put-admin-cuentas-accountId-estado.md) |
| M14-dispositivos | `POST /api/v1/dispositivos/push-token` | Sí | Sí | `Registrar_IgnoraCualquierAccountIdEnElBody` | [M14-dispositivos/post-dispositivos-push-token.md](../specs/M14-dispositivos/post-dispositivos-push-token.md) |
| M14-dispositivos | `DELETE /api/v1/dispositivos/push-token` | Sí | Sí | `Eliminar_TokenDeOtraCuenta_Responde204SinBorrarlo` | [M14-dispositivos/delete-dispositivos-push-token.md](../specs/M14-dispositivos/delete-dispositivos-push-token.md) |
| M15-visitas | `GET /api/v1/mis-horarios-visita` | Sí | Sí | `SinSesion_DebeResponder401` | [M15-visitas/get-mis-horarios-visita.md](../specs/M15-visitas/get-mis-horarios-visita.md) |
| M15-visitas | `PUT /api/v1/mis-horarios-visita` | Sí | Sí | `MisHorarios_PutInvalido_DebeResponder400ConElCampo` | [M15-visitas/put-mis-horarios-visita.md](../specs/M15-visitas/put-mis-horarios-visita.md) |
| M15-visitas | `GET /api/v1/unidades/{unitId}/horarios-visita` | Sí | Sí | `Solicitar_UnidadAprobadaPeroNoDisponible_DebeResponder404` (Aprobada+Ocupado/Mantenimiento), `HorariosDeUnidad_UnidadInexistenteONoAprobada_DebeResponder404` | [M15-visitas/get-unidades-unitId-horarios-visita.md](../specs/M15-visitas/get-unidades-unitId-horarios-visita.md) |
| M15-visitas | `POST /api/v1/unidades/{unitId}/visitas` | Sí | Sí | `Solicitar_IgnoraCualquierCuentaEnElBody`, `Solicitar_UnidadAprobadaPeroNoDisponible_DebeResponder404` (no escribe visita sobre unidad oculta) | [M15-visitas/post-unidades-unitId-visitas.md](../specs/M15-visitas/post-unidades-unitId-visitas.md) |
| M15-visitas | `GET /api/v1/visitas` | Sí | Sí | `Listar_ConCursor_PaginaSinRepetirYSoloVisitasPropias` | [M15-visitas/get-visitas.md](../specs/M15-visitas/get-visitas.md) |
| M15-visitas | `PATCH /api/v1/visitas/{requestId}/estado` | Sí | Sí | `CambiarEstado_VisitaAjenaOInexistente_DebeResponder404` | [M15-visitas/patch-visitas-requestId-estado.md](../specs/M15-visitas/patch-visitas-requestId-estado.md) |

## Reconciliación 52 vs 21 (cierre 2026-12-04)

La columna **Seguridad dedicada** marca **52 operaciones con `—`**. El PR
#100 hizo una búsqueda por ruta + verbo + `401`/`403`/`429` y encontró **31
con prueba negativa**, dejando **21 candidatas sin ella**. Esa cifra de 21
**no es definitiva**: el heurístico de literales de ruta no distingue
endpoints públicos por diseño y puede tener falsos negativos si la prueba
arma la ruta desde una constante o un helper.

La revisión focalizada de cierre encontró que **8 de las 21 sí tienen una
prueba negativa dedicada**:

| Operación | Método de prueba y archivo |
|---|---|
| `PUT /api/v1/perfil/mi-universidad` | `CambiarMiUniversidad_SinSesion_DebeResponder401` — `ProfileEndpointTests.cs` |
| `PUT /api/v1/admin/universidades/{id}` | `Editar_SinPrivilegioAdmin_DebeResponder403` — `AdminUniversitiesEndpointTests.cs` |
| `POST /api/v1/publicaciones/primera/terminos` | `MenorDeEdad_NoPuedeCrearPropiedadNiAceptarTerminos` (403) — `PublicationEndpointTests.cs` |
| `PUT /api/v1/unidades/{unitId}/servicios` | `OperacionesSobreRecursoAjeno_DebenResponder403` — `PublicationEndpointTests.cs` |
| `PUT /api/v1/unidades/{unitId}/zona-reglas` | `OperacionesSobreRecursoAjeno_DebenResponder403` — `PublicationEndpointTests.cs` |
| `PUT /api/v1/unidades/{unitId}/renta/{periodo}` | `Configurar_SinSesion_DebeResponder401` y `Configurar_UnidadAjena_DebeResponder403` — `RentEndpointTests.cs` |
| `PUT /api/v1/unidades/{unitId}/renta/{periodo}/division` | `Dividir_SinSesion_DebeResponder401` y `Dividir_UnidadAjena_DebeResponder403` — `RentEndpointTests.cs` |
| `PUT /api/v1/admin/cuentas/{accountId}` | `Editar_SinPrivilegioAdministrativo_DebeResponder403` — `AdminCuentasEndpointTests.cs` |

La columna **Seguridad dedicada** no se reescribe para estas 8: su definición
original marca casos *adicionales* (claim de admin falso, BOLA/IDOR,
anti-enumeración), no toda prueba ordinaria de `401/403`. Esta reconciliación
es sobre la métrica del PR #100 (ruta + verbo + 401/403/429), no sobre esa
columna. La distinción evita contar dos veces la misma prueba.

**La diferencia de cuatro operaciones.** El conjunto de 31 del PR #100
incluía **tres falsos positivos**: `GET /exploracion/lista`,
`GET /exploracion/mapa` y `GET /unidades/{unitId}/tarjeta`. Son públicas y
sus métodos afirman `200/404`, no `401/403/429` para su propia ruta; el
`401` que el heurístico detectó en el mismo método pertenece a
`GET /unidades/{unitId}/ficha`, que sí exige sesión. La cuarta,
`DELETE /api/v1/favoritos/{unitId}`, **ya estaba en las 21** y solo tiene
cobertura compartida `GET`/`PUT`; no debe sumarse otra vez como si fuera
externa a las 21. Por eso `21 − 8 + 3 = 16`, no 17; y
`31 − 3 + 8 = 36`, no 35.

**Quedan 9 operaciones autenticadas sin prueba negativa 401/403/429**
(la autorización existe en código, pero no está acreditada por operación):

| Módulo | Operación | Cobertura existente |
|---|---|---|
| M05 | `POST /api/v1/publicaciones/primera/enviar` | `VerificationEndpointTests`: 422/404/200 |
| M06 | `GET /api/v1/expedientes/mi-expediente` | `VerificationEndpointTests`: 404/200 |
| M06 | `POST /api/v1/expedientes/mi-expediente/ine` | `VerificationEndpointTests`: 400/200 |
| M06 | `POST /api/v1/expedientes/mi-expediente/comprobante` | `VerificationEndpointTests`: 400/200 |
| M06 | `POST /api/v1/admin/expedientes/{id}/rechazar` | `VerificationEndpointTests`: 400/200, sin caso no-admin |
| M07 | `DELETE /api/v1/favoritos/{unitId}` | `Favoritos_SinSesion_DebenResponder401` cubre GET/PUT; DELETE solo 404/204 |
| M08 | `GET /api/v1/conversaciones` | `ChatEndpointTests`: 200, sin caso 401 |
| M09 | `PUT /api/v1/unidades/{unitId}/mantenimiento` | `UnitOccupancyEndpointTests`: 400/200 |
| M09 | `DELETE /api/v1/unidades/{unitId}/mi-vinculo` | `UnitOccupancyEndpointTests`: 404/200 |

Además, **7 operaciones son públicas por diseño** y no cabe esperar un
`401/403`: `POST /auth/confirmacion-correo/reenvio`,
`POST /auth/recuperacion/solicitud`,
`POST /auth/recuperacion/confirmacion`, `GET /universidades`,
`GET /exploracion/lista`, `GET /exploracion/mapa` y
`GET /unidades/{unitId}/tarjeta`. Su control relevante es rate
limiting/anti-enumeración o validación de entrada, no autenticación.
`GET /unidades/{unitId}/ficha` **no** es pública: exige sesión y tiene prueba
`401`, por eso cuenta entre las 36.

**Resultado reconciliado:** **36 de las 52** tienen al menos una prueba
negativa 401/403/429; quedan **16**, de las cuales **7 son públicas por
diseño** y **9 autenticadas**. En el total de 80 operaciones, **64/80**
tienen alguna prueba de seguridad dedicada (28 filas ya marcadas + 36 de las
52 con prueba negativa); no se afirma que las 64 sean todas negativas. No se
agregaron pruebas ficticias ni se declaró cobertura por similitud de
nombres: cada fila anterior cita el método y el archivo.

**Tipos de prueba dentro de las 36** (una operación puede pertenecer a más de
uno; no se suman):

| Tipo | Ejemplos |
|---|---|
| Autenticación `401` | `GET /perfil/mi-perfil`, `GET /mi-resumen`, `GET/PUT /favoritos/...`, `GET /mi-resumen-renta/...`, `GET /ficha` |
| Autorización `403` | `PUT /admin/universidades/{id}`, `POST /admin/expedientes/...`, `PUT /servicios`, `PUT /zona-reglas`, `PUT /admin/cuentas/{id}` |
| BOLA/IDOR | `GET /unidades/{unitId}/detalle`, `PUT /renta/...`, `GET/POST /reparaciones`, `GET /inquilinos`, `GET /pagos` |
| Rate limiting `429` | `POST /auth/login`, `POST /auth/refresh`, `POST /auth/registro` |
| Seguridad general | `POST /propiedades` y `POST /publicaciones/primera/terminos` (rechazo a menor de edad, 403), validaciones de entrada de los DTOs |

**Limitaciones que se conservan:** ZAP solo cubre baseline pasivo y su
última corrida es de `0c3afd9`, no de `f3940d7`; RESTler es fuzz-lean y su
última corrida también es de `0c3afd9`; Pact no tiene contratos reales y
sigue desactivado; Semgrep analiza 6 archivos C# de forma parcial por
limitaciones del parser. Nada de esto se presenta como cobertura completa.

## Hallazgos de seguridad detectados al construir esta matriz (actualizados en Paquete B)

- **Autosuspensión de administrador:** cerrada. `SetAccountStatusService`
  rechaza `callerAccountId == targetAccountId` con `403`; hay prueba de
  servicio y de endpoint (`SetStatusAsync_UnAdminIntentaCambiarSuPropioEstado_DevuelveForbidden`,
  `CambiarEstado_UnAdminSobreSuPropiaCuenta_DebeResponder403`).
- **Autoedición de administrador:** sigue permitida (gap menor documentado en
  `specs/M13-administracion/put-admin-cuentas-accountId.md`); no es BOLA
  porque el llamante ya está autorizado como admin. Se mantiene como decisión
  pendiente, no como vulnerabilidad oculta.
- **Visibilidad de unidades no disponibles:** corregida en Paquete B. Visitas
  y chat exigen `Aprobada && Disponible`, igual que tarjeta/ficha; antes una
  unidad `Aprobada + Ocupado/Mantenimiento` seguía siendo visitable o abría
  conversación. Pruebas nuevas en `VisitServicesTests` y
  `StartConversationServiceTests`.
- **Foto pública de dueño suspendido/eliminado:** corregida. El proxy de fotos
  consulta el estado del propietario antes de servir una foto pública; una
  cuenta no activa devuelve `404`. Prueba
  `FotoPublica_DeDuenoSuspendido_DebeOcultarse`.
