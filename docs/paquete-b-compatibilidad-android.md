# Paquete B - compatibilidad estática con Android

> **Actualización 2026-12-04:** el usuario reportó una validación manual en
> dispositivo de **18/18 escenarios PASS**, sin incidencias. Es evidencia
> manual reportada por el usuario, no automatización, no pentest y no
> certificación móvil. El análisis estático de este documento se conserva
> como antecedente; las celdas de validación se actualizaron con el
> resultado reportado y no con una prueba instrumental.

Repositorio móvil inspeccionado en solo lectura:
`unihome-mobile-readonly`, rama `main`, SHA
`007318496b4a5be771b4ec32563ae389a0dc0f99` (sin cambios locales). No se
compiló, publicó ni modificó nada del móvil.

El inventario previo de **73/73 combinaciones de ruta y método** se conserva:
este paquete no agrega, elimina ni renombra rutas. La matriz siguiente cubre
solo los contratos afectados por cambios de comportamiento; el resto de las 73
llamadas no cambia. La validación manual en dispositivo se reportó el
2026-12-04 con **18/18 PASS**; la versión exacta instalada desde Google Play
no se verificó y se registra como limitación, no como PASS.

| Consumidor móvil | Archivo y ubicación | Endpoint backend | Contrato previo | Contrato posterior | Diferencia detectada | Riesgo | Resultado |
|---|---|---|---|---|---|---|---|
| Confirmación de correo | `src/services/authApi.ts:1217-1235`; `src/screens/ConfirmEmailScreen.tsx:54-90` | `POST /api/v1/auth/confirmacion-correo` | Mismo DTO `{correo,codigo}` → `200 {correo,correoConfirmado,confirmado}`; cuenta ya confirmada + cualquier código → `200` | Mismo DTO y respuesta; cuenta ya confirmada + **mismo código recién consumido (≤10 min)** → `200`; código arbitrario → `400` igual que correo inexistente | Cambio deliberado anti-enumeración. El móvil ya trata `400` como código incorrecto (`ConfirmEmailScreen.tsx:67-72`). Un reintento legítimo con el mismo código conserva `200`. | Bajo | Aceptado con justificación; sin cambio de propiedades/tipos. Validación manual 2026-12-04: PASS (reportada) |
| Fotos de unidad | `src/services/authApi.ts:23-36`, `src/data/listingsCatalog.ts:100-105` | `GET /api/v1/fotos/{photoRef}` | URL absoluta o ruta relativa; proxy autorizado | Igual; si `Cloudinary:PublicBaseUrl` falta, el backend devuelve **ruta relativa** en vez de construirla con la cabecera `Host` | Endurecimiento contra Host header poisoning. El móvil resuelve rutas relativas con `getActiveApiBaseUrl()` (`authApi.ts:28-31`). Producción configura `Cloudinary__PublicBaseUrl` (`infra/main.bicep:80`). | Bajo | Compatible; validación manual 2026-12-04: PASS (reportada) |
| Subida de fotos | `src/screens/PublicationScreens` / `authApi` multipart; contrato OpenAPI | `POST /api/v1/unidades/{unitId}/fotos` | Multipart `Fotos`; JPEG/PNG hasta 5 MB; 10 por unidad | Igual, pero se rechazan JPEG/PNG **truncados o sin marcador de fin** | Archivos legítimos del móvil son imágenes completas; no se reducen límites ni formatos. | Bajo | Compatible; pruebas nuevas de archivo inválido |
| Visitas | `src/services/authApi.ts` (`horarios-visita`, `visitas`); pantallas de visita | `GET /api/v1/unidades/{unitId}/horarios-visita`, `POST /api/v1/unidades/{unitId}/visitas` | Unidad `Aprobada` era visitable aunque estuviera `Ocupado`/`Mantenimiento` | Exige `Aprobada` **y** `Disponible`; si no, `404` | Cierra inconsistencia con tarjeta/ficha. El móvil solo llega desde unidades visibles en exploración (`Aprobada+Disponible`). | Bajo para usuarios legítimos; bloquea acceso a unidades ocultas | Compatible; validación manual 2026-12-04: PASS (reportada) |
| Chat | `src/services/authApi.ts:1851-1861`; pantallas de chat | `POST /api/v1/unidades/{unitId}/conversaciones` | Unidad `Aprobada` abría conversación aunque estuviera oculta | Exige `Aprobada` **y** `Disponible`; si no, `404` | Mismo criterio que ficha pública. El botón de mensaje solo se muestra para unidades visibles. | Bajo | Compatible; validación manual 2026-12-04: PASS (reportada) |
| Notificaciones | `src/services/authApi.ts` (`listarNotificaciones`); `ChatNotificationsScreens.tsx` | `GET /api/v1/notificaciones` | Lista de notificaciones propias | Sin cambio de DTO ni de ruta; se agrega prueba de aislamiento | Ninguna funcional | N/A | Sin regresión |
| Sesión / refresh / logout | `src/services/authApi.ts`; `src/context/AuthContext` (renovación) | `POST /api/v1/auth/login`, `/refresh`, `/logout` | Contratos existentes | Sin cambios de DTO, claims, expiración ni códigos | Ninguna funcional; solo pruebas adicionales | N/A | Sin regresión |

## Evidencia de no modificación

- `git -C unihome-mobile-readonly status --porcelain` vacío antes y después de
  la inspección.
- No se ejecutaron comandos de escritura, build, EAS, Play Console ni Android.
- El backend conserva nombres de propiedades JSON, tipos, rutas y códigos para
  usuarios legítimos; los `404/400` nuevos solo aplican a recursos ocultos,
  archivos truncados o intentos de enumeración.

## Validación manual reportada por el usuario (2026-12-04)

**Naturaleza de la evidencia:** pruebas manuales en dispositivo, reportadas
por el usuario. No son pruebas automatizadas, no son un pentest, no son una
certificación móvil y no sustituyen una regresión instrumentada. No se
solicitó repetirlas.

| # | Escenario | Resultado |
|---:|---|---|
| 1 | Acceso con sesión existente | PASS |
| 2 | Registro y confirmación de correo | PASS |
| 3 | Inicio de sesión | PASS |
| 4 | Recuperación de contraseña | PASS |
| 5 | Consulta y edición del perfil | PASS |
| 6 | Exploración de propiedades y fotografías | PASS |
| 7 | Búsquedas, filtros y paginación | PASS |
| 8 | Agregar y eliminar favoritos | PASS |
| 9 | Publicación y carga de fotografías | PASS |
| 10 | Carga de documentos de verificación | PASS |
| 11 | Conversaciones y mensajes | PASS |
| 12 | Notificaciones push | PASS |
| 13 | Solicitudes de renta | PASS |
| 14 | Solicitudes de visitas | PASS |
| 15 | Solicitudes de reparación | PASS |
| 16 | Asistente de búsqueda IA | PASS |
| 17 | Renovación de sesión | PASS reportado |
| 18 | Logout y nuevo inicio de sesión | PASS |

**Resultado informado:** 18/18 PASS, sin incidencias reportadas. El escenario
17 se registra como "PASS reportado" porque la renovación de sesión es
sensible al tiempo y no se adjuntó un artefacto instrumental; se conserva la
distinción. No se atribuye este resultado a automatización, a pruebas de
penetración ni a una certificación.
