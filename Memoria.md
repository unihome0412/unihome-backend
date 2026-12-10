# Memoria del proyecto

Este documento recoge aprendizajes, decisiones e incidentes reales ocurridos
durante el desarrollo de UniHome Backend, con sus commits/PR como evidencia.
Es memoria institucional para quien retome el proyecto (incluido el auditor
de la sección Backend de la «Auditoría de evaluación v2»): no repite lo que
ya documentan `README.md`, `docs/sprint-0X-cierre.md` o `docs/*.md`, solo
señala dónde mirar y qué se aprendió.

## Convenciones del proyecto

- **Idioma:** código, rutas, DTOs y mensajes de error en español (dominio de
  negocio); commits y PR también en español. Comentarios XML/código fuente
  mezclan español e inglés técnico según el archivo existente; no se fuerza
  una migración retroactiva.
- **Arquitectura:** Clean Architecture estricta — `Domain` sin dependencias
  externas, `Application` solo depende de `Domain`, `Infrastructure` depende
  de `Application`/`Domain`, `Api` compone ambas. Verificado por
  `tests/UniHome.UnitTests/Architecture/ArchitectureTests.cs`.
- **Persistencia:** MongoDB vía `MongoDB.Driver`, aislado detrás de puertos
  de `Application`. Cada módulo que crea colecciones nuevas lo hace con una
  migración versionada (`tools/UniHome.MongoMigrator`), nunca con
  `EnsureCollection`/`CreateIndex` ad hoc en la API; los adaptadores
  verifican el esquema en modo lectura al arrancar y **fallan cerrado**
  (`503`) si falta una colección o un índice esperado — ver «El 503 del
  schema guard» abajo.
- **Rama por bloque, PR sin merge automático:** cada unidad de trabajo vive
  en su propia rama desde `main` (`fix/...`, `feature/...`, `docs/...`,
  `security/...`, `infra/...`) y se integra por PR; el merge lo decide la
  responsable de la cuenta (nunca `gh pr merge` automático — está en el
  `deny` de `.claude/settings.local.json`).
- **Puerta de calidad antes de cada commit:** `dotnet build -warnaserror`,
  `dotnet format --verify-no-changes` y la suite completa (unitarias +
  integración + Python de `tools/ci`) en verde. En CI además: CodeQL ×2,
  Semgrep, Gitleaks, SonarCloud (0 avisos nuevos, hotspots revisados,
  cobertura de línea nueva >80 %) y el PR Quality Gate.
- **Nunca secretos en el repo.** Configuración sensible vía User Secrets o
  variables de entorno de Container Apps; `.env*`, `scratch/` y
  `.claude/settings.local.json` están en `.gitignore`. Ver «La credencial
  expuesta en `scratch/`» abajo para la vez que esto falló.
- **Decisiones de producto pendientes se marcan explícitamente** en el
  código/README como «provisional, sin aprobación de producto» en vez de
  fijar un valor silencioso; varias (`DEC-09`, `DEC-10`, `ADR-005`) siguen
  abiertas — ver `README.md` y `docs/sprint-0{3,4,5}-cierre.md`.

## Incidentes y aprendizajes

### 1. La contraseña compartida entre el migrador y la API

**Qué pasó:** el primer despliegue de Sprint 6 (imagen `34c69ae`, sufijo de
revisión `sprint06-20261124`) nunca llegó a `Ready`: el health check de
almacenamiento fallaba con `MongoAuthenticationException`. Un rollback de
control a la imagen que ya corría sana dio exactamente el mismo error,
confirmando que la causa no era el código ni la imagen nueva.

**Causa raíz:** el usuario de Atlas `unihome_verificacion_migrador` estaba
compartido entre `MongoDb__ConnectionString` (secreto de Container Apps, lo
usa la API) y `MongoDb:MigrationConnectionString` (User Secrets local, lo usa
el migrador). La protección del migrador que rechaza promover con la misma
identidad en ambas rutas no cubre este caso: compara las dos cadenas que el
migrador conoce *en el momento de un `promote`*, no un cambio posterior y
directo sobre el usuario de Atlas hecho fuera de esa sesión (alguien rotó o
tocó la contraseña del usuario compartido por otra vía).

**Impacto:** dominio público sin responder; el modo `Single` de revisiones
activas de Container Apps impidió redirigir tráfico a la revisión sana
existente mientras se diagnosticaba.

**Resolución:** corrección del secreto de Container Apps + reinicio de la
revisión activa, sin desplegar una imagen nueva.

**Aprendizaje:** un usuario de base de datos compartido entre dos procesos
con ciclos de vida de credencial distintos (API de larga vida vs. migrador
de ejecución puntual) es una dependencia oculta que ningún `diff` de código
detecta. Queda como pendiente separar el usuario operativo de Atlas del
usuario de migraciones, cada uno con privilegios mínimos.

**Evidencia:** commit `ea1516a` (`docs(sprint-06): registrar despliegue de
Sprint 6 e incidente de credencial compartida`), detalle completo en
`docs/sprint-06-cierre.md`.

### 2. El 503 del schema guard

**Qué pasó:** `GET /api/v1/conversaciones`, `GET /api/v1/notificaciones` y
`GET /api/v1/unidades/{unitId}/renta/mis-pagos` respondían `503` en vez de
`401` cuando se llamaban sin sesión. La causa no era de autorización: el
adaptador de MongoDB de esos módulos falla cerrado con `503` si al arrancar
no encuentra la colección/índice que espera (diseño intencional: nunca
operar silenciosamente contra un esquema divergente). El problema real era
de **orden de evaluación** — el guard de esquema se ejecutaba antes de que
`[Authorize]` tuviera oportunidad de cortar la petición sin sesión con `401`.

**Resolución:** PR #63 ("el fix de Omar") reordena la evaluación para que la
autorización se resuelva primero; confirmado en producción comparando la
revisión anterior (`unihome-api--fix-guard-20261125`, ya con el fix) contra
la revisión de despliegue de Sprint 8: `conversaciones` /`notificaciones`/
`renta/mis-pagos` responden `401` sin sesión, no `503`.

**Aprendizaje:** "fallar cerrado" ante un esquema inesperado es correcto,
pero el orden de los middlewares/filtros importa tanto como la lógica de
cada uno: un guard de infraestructura nunca debe ejecutarse antes que la
autenticación, o un `503` filtra información (que el backend intentó tocar
Mongo) a un llamador no autenticado.

**Evidencia:** `docs/sprint-08-cierre.md` §13.3, tabla de verificación
posterior al despliegue (líneas con "antes `503`").

### 3. El orden de promoción de M11 frente a M12

**Qué pasó:** al promover la migración `M11-001` (reparaciones) en
producción, el preflight la rechazó: *"Colección no administrada por las
migraciones anteriores: notificaciones. Versión de ledger no registrada o
posterior a la migración: M12-001."* `M12-001` (notificaciones) ya estaba
promovida desde Sprint 7, pero el número de módulo ordena *después* de
`M11-001` alfabéticamente — M11 no existía cuando M12 se diseñó y se
desplegó, así que el número de módulo no refleja el orden real de
despliegue. `MongoPromotionPreflightEvaluator` solo construía las
colecciones permitidas con `registry.GetUpTo(versión)`, que excluye
cualquier migración posterior en el orden del registro aunque ya esté
aplicada y sea válida en la base real.

**Diagnóstico sin tocar Atlas ni imprimir datos sensibles:** se agregó
temporalmente un `Console.Error.WriteLine` de las "issues" del preflight
directamente en el código (no en una copia desplegada), se reconstruyó el
binario localmente, se confirmó la causa exacta, y el cambio de diagnóstico
se revirtió de inmediato antes de cualquier escritura en Atlas.

**Resolución (PR #66, rama `fix/migrator-orden-promocion`):**
`MongoPromotionPreflightEvaluator` ahora también admite las colecciones de
una migración posterior si, y solo si, esa migración está registrada en el
ledger con el checksum esperado y cada una de sus colecciones existe con
exactamente los índices y el validador declarados (`IsAppliedAndValid`).
Cualquier otra colección —desconocida, o de una migración posterior no
aplicada o divergente— sigue rechazada igual que antes. Tres pruebas nuevas
en `MongoPromotionIncrementalTests` cubren los tres casos.

**Aprendizaje:** numerar migraciones por módulo funcional (M01…M13) es
legible para negocio, pero no garantiza el orden real de despliegue; una
herramienta de promoción no debe asumir que "posterior en el número" implica
"posterior en el tiempo". M11-001 no se escribió en Atlas hasta que el fix
estuvo en `main` (disciplina de "nada se promueve sin el fix mergeado").

**Evidencia:** `docs/sprint-08-cierre.md` §13.2; PR #66 (CI verde completo,
SonarCloud `new_coverage` 88.4 %, 0 avisos nuevos).

### 4. El falso positivo de Gitleaks con etiquetas de imagen ACR

**Qué pasó:** el PR #62 falló en Gitleaks (y por tanto en el PR Quality
Gate): la regla `generic-api-key` marcó 4 veces las etiquetas de imagen ACR
(`acrunihomedev.azurecr.io/unihome-api:<SHA de 40 hex>`) dentro de
`docs/sprint-07-cierre.md`. No eran secretos: son referencias de trazabilidad
de despliegue (qué imagen se desplegó), con la misma forma hexadecimal larga
que dispara la heurística genérica.

**Resolución:** `.gitleaks.toml` en la raíz con `[extend] useDefault = true`
(ninguna regla default se desactiva ni se relaja) más un único `allowlist`
acotado con `AND` (`targetRules=["generic-api-key"]`, `regexTarget="line"`,
regex específicas para la etiqueta ACR y el digest `sha256:...`,
`paths=["docs/.*\.md"]`). Probado localmente con el mismo binario fijado en
CI (gitleaks 8.30.1, `--no-git` contra un directorio aislado): la etiqueta y
el digest dentro de `docs/*.md` dejan de marcarse; la misma etiqueta fuera de
`docs/*.md` sigue marcada; un secreto genérico distinto o un token de Stripe
dentro de `docs/*.md` siguen marcados por sus reglas correspondientes.
Repetido el escaneo completo del historial real: 0 hallazgos (antes: 4).

**Aprendizaje:** un *allowlist* de Gitleaks debe acotarse por regla +
patrón + ruta a la vez (`AND`), nunca solo por ruta — de lo contrario se
abre la puerta a que un secreto real futuro en esos mismos archivos pase
desapercibido. Verificar siempre contra el binario y la versión exactos de
CI, no una instalación local distinta.

**Evidencia:** commit `cdb431a` (`ci(gitleaks): permitir etiquetas de imagen
ACR y digests en docs`); un caso previo relacionado (huellas de un commit de
otra rama, también etiqueta de imagen, no secreto) se documentó en
`.gitleaksignore` vía commit `bb7bad9`.

### 5. La credencial expuesta en `scratch/`

**Qué pasó:** el commit `0d7ba2a` (`chore(scratch): add diagnostic scripts,
verification tools, and seed utilities`) agregó a `main` ~20 scripts
temporales de diagnóstico, entre ellos `scratch/update_passwords.py`, que
contenía **en texto plano** la cadena de conexión completa de MongoDB Atlas
(usuario y contraseña del usuario `unihome0412_db_user`) usada para
sembrar/actualizar cuentas de prueba en `unihome_desarrollo`. El commit llegó
a `main` y por tanto al remoto público antes de detectarse.

**Resolución inmediata:** PR #64 (`fix/remove-scratch-from-main`, commit
`b03104a`) eliminó los ~20 scripts de `scratch/` de `main` y agregó
`scratch/` a `.gitignore` para impedir que vuelva a ocurrir. La credencial de
Atlas expuesta se rotó (ya no es válida) una vez detectado el incidente.

**Riesgo residual documentado, no escondido:** eliminar los archivos en un
commit posterior **no borra el historial** — `0d7ba2a` sigue siendo
ancestro de `main` (confirmado con
`git merge-base --is-ancestor 0d7ba2a main`) y la cadena de conexión sigue
presente en el historial de git tal cual se subió. Rotar la credencial quita
el riesgo de uso indebido, pero el texto del secreto (ya inválido) sigue
siendo recuperable por quien clone el repositorio completo.

**Cierre (Bloque 4):** se agregó a `.gitleaks.toml` la regla
`mongodb-connection-string-credential` (URIs `mongodb(+srv)://usuario:contraseña@host`)
con un allowlist acotado por el *host* de la URI (`localhost`/`127.0.0.1`/
dominios reservados `.invalid`/`.example`, RFC 2606), no por ruta de
archivo — así una credencial sintética de prueba contra un host reservado
se descarta, pero una credencial real (que siempre apunta a un host real)
nunca puede coincidir con ese patrón, sin importar qué tan "de prueba" se
vea el usuario o la contraseña (verificado con un caso adversario:
`synthetic-user:synthetic-secret@` contra un host real sigue marcándose).
Probado con el mismo binario fijado en CI (gitleaks 8.30.1) contra el
historial completo: 0 hallazgos antes y después de agregar la regla (los
6 que la regla nueva encontró en pruebas legítimas de
`MongoPromotionSecurityTests`/`MongoTestConfigurationSafetyTests`/
`MongoWriteConcernGuardTests` quedan cubiertos por el allowlist).
**Limitación conocida, no corregida:** la regla es de una sola línea,
como todas las de gitleaks; el secreto original de este incidente estaba
partido en dos literales de Python consecutivos
(`"mongodb+srv://...:contraseña"` + `"@host/"` en la línea siguiente), así
que ni esta regla nueva ni ninguna regla por defecto lo habría detectado
en el momento exacto en que se habría necesitado. La credencial ya fue
rotada (es inválida); este residuo queda documentado, no oculto.

**Aprendizaje:** `scratch/`, por definición, no debería existir en `main`.
Cualquier script de diagnóstico o seed con una credencial real debe vivir
fuera del repositorio (o usar una variable de entorno/placeholder) desde el
primer commit, no corregirse después de que ya es público. Un secreto en
git history es, a efectos prácticos, un secreto que no se puede "borrar" sin
reescribir el historial (`filter-repo`/BFG) — algo que este proyecto no ha
hecho y que no se hace sin aprobación explícita.

**Evidencia:** commits `0d7ba2a` (introduce el secreto) y `b03104a` / PR #64
(lo elimina del árbol de trabajo); verificación de ancestría con
`git merge-base --is-ancestor`.

### 6. El `az acr repository delete` que borró también la etiqueta de producción

**Qué pasó:** durante el Bloque 3 de la auditoría (infraestructura como
código), al corregir de verdad el hallazgo de `adminUserEnabled: true` en el
ACR (`infra/main.bicep` → `false`, aplicado con `az acr update` tras
verificar que nada usaba esa credencial), se verificó que `docker push`
seguía funcionando por identidad administrada retiqueando la imagen
productiva ya desplegada (`acrunihomedev.azurecr.io/unihome-api:6af478e9f2b5d7857db35f41d994221637c1823d`)
bajo un tag temporal (`verificacion-admin-deshabilitado-temporal`) y
empujándola. Al limpiar ese tag con `az acr repository delete --image
unihome-api:verificacion-admin-deshabilitado-temporal --yes`, el comando
imprimió una advertencia (ignorada en el momento) de que borraría el
*manifest* completo — y con él, **toda** etiqueta que apunte a ese mismo
manifest. Como el tag temporal era un retag de la imagen real, el comando
borró también `acrunihomedev.azurecr.io/unihome-api:6af478e9f2b5d7857db35f41d994221637c1823d`, la
etiqueta que la Container App de producción tiene declarada como imagen del
contenedor.

**Detección y resolución:** se detectó de inmediato (segundos después) con
`az acr repository show-tags`, sin esperar a un síntoma en producción. La
imagen seguía en caché local de Docker (se había hecho `docker pull` de ella
minutos antes para la misma verificación), así que se restauró con `docker
push` de la misma imagen bajo el tag original; el digest restaurado
(`sha256:ef756ee0...`) es idéntico al original. La Container App no se vio
afectada (la réplica activa ya tenía la imagen cargada en el nodo), pero una
revisión nueva o un reinicio durante esa ventana de minutos habría fallado
al hacer *pull* de un tag que ya no existía en el registro.

**Aprendizaje:** `az acr repository delete --image <repo>:<tag>` no borra
solo esa etiqueta — borra el *manifest* y por tanto cualquier otra etiqueta
que comparta el mismo contenido (frecuente cuando una etiqueta de prueba es
un retag de una imagen real, exactamente para no tener que reconstruir
nada). Verificar siempre `az acr repository show-manifests` o
`show-tags --query` antes de un `delete` contra un registro con tráfico
real; para una limpieza de verificación, usar una imagen *dummy* sin
relación con el contenido de producción, nunca un retag de la imagen real,
precisamente para que un `delete` apresurado no pueda alcanzar nada
productivo.

**Evidencia:** sesión de este bloque — `docker pull`/`docker tag`/`docker
push` del tag temporal, `az acr repository delete`, detección con `az acr
repository show-tags`, restauración con `docker push` y verificación de
digest idéntico antes/después; detalle también en
`docs/azure-infraestructura.md` ("Hallazgos de seguridad notados al
escribir el Bicep").

**Cierre (Bloque 4):** se agregaron a los candados `deny` de
`.claude/settings.local.json` las reglas `az acr repository delete`,
`az acr manifest delete`, `az acr repository untag` y `az acr update`
para que una operación de escritura contra el ACR real nunca vuelva a
ejecutarse sin que la usuaria lo apruebe explícitamente caso por caso (se
retira el candado solo el tiempo de una operación puntual, aprobada, y se
repone de inmediato). Con esa aprobación se quitó temporalmente el
candado de `az containerapp secret`, se ejecutó `az containerapp secret
remove --name unihome-api --secret-names acrunihomedevazurecrio-acrunihomedev`
(el secreto huérfano ya señalado arriba, sin ninguna variable de entorno
que lo referenciara) y se repuso el candado. Verificado después: la
revisión activa sigue siendo `unihome-api--sprint08-20261125`
(`Running`/`Succeeded`), `/health/live` y `/health/ready` responden `200`,
y `registries[0]` de la Container App sigue con `identity: "system"` y
`passwordSecretRef: ""` — nada cambió salvo la eliminación del secreto sin
uso.

### 7. El orden de inicialización estática que vació el validador de la bitácora

**Qué pasó:** al escribir la migración `M13-001` (bitácora de auditoría
administrativa, Bloque 4), el código declaraba `Definition` (una propiedad
estática que referencia `Validator`, otra propiedad estática) *antes* que
la propia `Validator` en el archivo fuente. `dotnet build` no marcó nada:
el tipo es correcto, solo el *valor en tiempo de ejecución* está mal.

**Causa raíz:** la inicialización de propiedades/campos estáticos en C#
corre en el orden textual en que aparecen en el archivo. Como
`Definition`'s initializer leía `Validator` antes de que el initializer de
`Validator` se hubiera ejecutado, capturaba el valor por defecto
(`null`) en vez del validador real. El compilador no avisa porque la
referencia es válida — el problema es puramente de orden de ejecución.

**Detección:** aplicando la migración contra un MongoDB local real
(`unihome_modelo_pruebas`, el mismo mongod de desarrollo que ya corría en
el equipo) con `dotnet run --project tools/UniHome.MongoMigrator --
apply`, y verificando después con `mongosh` que `db.getCollectionInfos()`
mostraba `options: {}` — sin `validator` — a pesar de que el código
declaraba uno. Las pruebas unitarias con dobles no lo habrían detectado
nunca: construyen el repositorio directamente, sin pasar por
`CreateCollectionAsync`.

**Resolución:** se reordenaron los miembros (`Validator` antes que
`Definition`) y se repitió `apply` contra la misma base de prueba: el
validador quedó attached correctamente (confirmado con `mongosh`,
incluyendo que rechaza un valor de `accion` fuera del enum y un documento
sin `cuentaObjetivoId`, y acepta uno válido). Se agregó
`M13_DebeDeclararElValidadorJsonSchema` en
`MongoMigrationRegistryTests.cs` para que una migración futura con el
mismo error de orden falle en la suite unitaria en vez de esperar a una
prueba real contra Mongo. No se ejecutó `promote` ni se escribió en
`unihome_desarrollo`; la base de prueba local quedó limpia al terminar
(colecciones eliminadas).

**Hallazgo adicional, no un bug:** `MongoValidatorDefinition` y el soporte
de validadores en `MongoMigrationRunner`/`MongoPromotionPreflightEvaluator`
ya existían completos desde antes (comentario XML: "se incorpora para que
las futuras migraciones puedan materializar y verificar los validadores
aprobados"), pero **ningún módulo anterior (M01-M12) lo había usado
nunca** — `M13-001` es la primera migración real que declara un
validador. El 503 cuando una migración no está aplicada lo sigue dando la
verificación de índices de `MongoIdentitySchemaGuard` (que no revisa
validadores); el validador aporta integridad de escritura, no el guard de
disponibilidad.

**Aprendizaje:** un initializer de propiedad estática que referencia otra
propiedad estática del mismo tipo es frágil al reordenamiento del archivo
fuente; declarar primero toda dependencia y después quien la consume
evita que el compilador acepte en silencio una referencia a `null`. Y en
general: una funcionalidad "preparada pero nunca ejercida" (como este
validador) es exactamente el tipo de código que más vale la pena probar
contra una base real la primera vez que se usa, no solo con dobles de
prueba.

**Evidencia:** sesión de este bloque — `dotnet run -- apply/verify` contra
`unihome_modelo_pruebas` con `MongoDb__ConnectionString` apuntando al
mongod local (nunca Atlas), diagnóstico temporal con `Console.Error.WriteLine`
revertido de inmediato tras confirmar la causa (mismo patrón que el
incidente 3), verificación manual con `mongosh` de inserciones válidas e
inválidas, y limpieza final de la base de prueba.

### 8. El despliegue de v1.9.0: `PartiallyApplied` no es "migración a medias", y el secreto en dos pasos

**Qué pasó:** al promover `M13-001` (bitácora de auditoría administrativa)
contra `unihome_verificacion` como parte del despliegue de v1.9.0, el comando
`promote` imprimió `Estado inicial: PartiallyApplied` *antes* de aplicar
ninguna escritura, lo que parecía sugerir que parte de la migración ya
existía. No era el caso: un `audit` de solo lectura antes y después del
`promote` confirmó que `bitacora_admin` no existía (20 → 21 colecciones,
`migraciones` 11 → 12 documentos) — las 4 escrituras pendientes (la
colección, sus 2 índices y el registro en el ledger) se aplicaron completas
en esa sola operación.

**Causa (no es un bug):** `MongoPromotionPreflightEvaluator.cs:251-259`
define `PartiallyApplied` como un estado de **la base**, no de la migración
objetivo: se marca en cuanto *cualquier* colección de *cualquier* migración
anterior del registro ya existe (aquí, M01-001…M12-001, aplicadas en sprints
previos), independientemente de si la migración que se está promoviendo
tiene algo escrito. Solo `Empty` (0 colecciones) y `Applied` (la migración
objetivo ya en el ledger con índices completos) describen casos sin
ambigüedad; cualquier base de producción real con historial cae en
`PartiallyApplied` para la siguiente migración pendiente.

**Aprendizaje:** antes de interpretar el estado inicial de un `promote` como
señal de un problema, comparar `audit` antes/después es más confiable que
el nombre del estado — la máquina de estados prioriza distinguir "divergente,
hay que auditar" de "vacía"/"ya aplicada" y agrupa todo lo demás (incluido
"no tiene nada propio pero la base ya tiene otras migraciones") bajo el
mismo nombre.

**Application Insights (recurso nuevo, mismo bloque):** se creó
`appi-unihome-dev` con `az monitor app-insights component create` apuntando
al workspace existente `log-unihome-dev`, deliberadamente sin aplicar
`infra/main.bicep` completo vía `az deployment group create` — hacerlo habría
re-evaluado también el ACR y la Container App, ya corregidos fuera de banda
en el Bloque 3 (incidentes 6 y la nota de `adminUserEnabled` en
`docs/azure-infraestructura.md`), con riesgo de que `what-if`/`create`
propusiera revertir algo ya corregido. El Bicep se actualizó solo como
documentación del estado real (recurso `appInsights`, secreto #16), no se
aplicó.

Guardar la cadena de conexión como secreto de la Container App
(`appinsights-connection-string`) y agregar la variable de entorno que lo
referencia (`Observability__ApplicationInsightsConnectionString`, por
`secretRef`) se hicieron en dos operaciones separadas a propósito: guardar
un secreto por sí solo no reinicia la Container App ni crea una revisión
nueva (confirmado leyendo `latestRevisionName` antes/después del `secret
set`: sin cambio; Azure lo advierte explícitamente — *"must be restarted in
order for secret changes to take effect"*). La variable de entorno se
agregó en la misma `az containerapp update --set-env-vars` que desplegó la
imagen de v1.9.0, para que ambos cambios (imagen nueva + observabilidad)
llegaran en una sola revisión (`unihome-api--v190-20261130`), nunca con
`--replace-env-vars` (que habría borrado las ~30 variables existentes de
Mongo/Redis/Cloudinary/SMTP/JWT en vez de solo añadir la nueva).

**Evidencia:** sesión de este bloque — `audit`/`plan`/`promote`/`verify`
contra `unihome_verificacion` con `--migration-credential` (nunca se imprimió
la cadena de conexión), `az monitor app-insights component create`,
`az containerapp secret set` seguido de verificación de `latestRevisionName`
sin cambio, `az containerapp update --set-env-vars` con `--revision-suffix
v190-20261130`, y verificación posterior: `/health/live`/`/health/ready`
`200`, header `X-UniHome-Version: 1.9.0`, rutas protegidas `401` (no
`404`/`503`), `POST /auth/registro` en `429` al superar el límite, logs de la
revisión nueva sin errores, y una consulta Kusto confirmando telemetría real
en Application Insights.

### 9. El PR #95 no podía pasar el Quality Gate: `curl -L` sin HTTPS y un gate de Semgrep que solo contaba archivos

**Qué pasó:** el 2026-12-04, con el PR #95 (`ci/semgrep-csharp-trivy`,
commit `c3392ac`) abierto, el run `47252733290` mostró SonarCloud en
`ERROR`: la única condición fallida era `new_security_rating=3` (umbral 1)
por un solo issue `githubactions:S6506` en `.github/workflows/ci.yml:968`.
El resto del gate estaba bien (`new_coverage=100 %`, duplicación 0 %,
reliability/maintainability 1, hotspots revisados 100 %). Semgrep y Trivy sí
pasaban: Semgrep 1.188.0 analizó 537 archivos C# de `src` con 66 reglas
(27 de C#) y 0 hallazgos; Trivy 0.77.0 sobre la imagen final
(`aspnet:10.0.15`, `sdk:10.0.404`) reportó 0 CRITICAL/HIGH y 96 residuales
(84 MEDIUM, 12 LOW), todas sin corrección publicada.

**Causa raíz:** la descarga de Trivy usaba `curl -fsSL` sin restringir el
protocolo; `-L` permite que una redirección baje a HTTP. Sonar lo marca como
vulnerabilidad, no como hotspot. Además, el paso de cobertura de Semgrep
solo comprobaba `scanned_cs >= 1`: no comparaba elegibles contra analizados,
no exigía reglas C# en el log y no fallaba si el parser dejaba archivos
parciales. Un job verde podía no demostrar lo que decía demostrar.

**Decisión y corrección:** forzar HTTPS en las tres descargas con `-L`
(Gitleaks, Dockle, Trivy) con `--proto '=https' --proto-redir '=https'`;
fijar Semgrep en `1.188.0`; escanear explícitamente `src` (código
productivo; tests/tools no se despliegan); agregar
`tools/ci/semgrep_guard.py`, que compara los 537 C# elegibles contra los
analizados, exige al menos una regla C# y cero errores operativos, y mantiene
una allowlist exacta de los 6 archivos con parsing parcial (razones: raw
strings `$$"""`, collection expressions de C# 12 y `partial class Program`).
Se agregaron fixtures sintéticos seguro/inseguro para probar `p/csharp` y
pruebas estáticas de los invariantes de CI. No se relajó ningún umbral ni se
excluyó código productivo; `--ignore-unfixed` sigue solo en el gate de
Trivy, mientras el reporte completo conserva las 96 vulnerabilidades.

**Pruebas:** `dotnet build -c Release` 0 warnings/0 errores; unitarias
1450/1450; integración 520 pasadas y 24 omitidas (Mongo/Cloudinary reales
fuera del entorno local); contrato OpenAPI 66/66; 247 pruebas Python con
cobertura 95 % del guard nuevo; `actionlint` y YAML válidos; el guard real
sobre el artefacto de Semgrep del run `47252733290` dio PASS 537/537;
inventario móvil 73/73 rutas coincidentes contra 80 operaciones de negocio
del backend.

**Riesgos y pendientes:** la verificación remota de SonarCloud y del nuevo
run de CI queda pendiente de que el usuario haga push (no se hicieron
operaciones remotas de escritura). Los 6 archivos con parsing parcial no
están totalmente cubiertos por el parser de Semgrep, aunque sí por el
compilador, CodeQL y Sonar. En el momento de este incidente, producción seguía con la imagen `10.0.14`
hasta desplegar una construida desde `main`. **Superado:** el PR #95 se
desplegó en `47303943180` y el PR #99 en `47404272389` con
`aspnet:10.0.15`; el estado vigente es 0 CRITICAL/0 HIGH. Las 96
vulnerabilidades residuales de la imagen histórica eran MEDIUM/LOW sin fix
publicado.

**Aprendizaje:** un SAST en verde no equivale a cobertura; el gate debe
verificar qué archivos y reglas se ejecutaron, no solo que el proceso terminó
con código 0. Una bandera como `curl -L` es parte de la superficie de
seguridad de la cadena de suministro y Sonar la bloquea correctamente.

**Evidencia:** rama `ci/semgrep-csharp-trivy`, SHA `c3392ac` + cambios
locales del 2026-12-04; PR #95; run `47252733290`; artefactos
`semgrep-sast-report`, `trivy-container-scan` y `test-results`; carpeta
local `_evidencia-paquete-a-20261204` fuera del repositorio.

### 10. El guard de Semgrep pasó el gate funcional pero SonarCloud marcó tres Path Traversal

**Qué pasó:** después del commit `a377046` (mensaje
`ci(seguridad): cerrar gate C# de Semgrep y hallazgo S6506`), el run
`47289974738` volvió a fallar solo por SonarCloud: `new_security_rating=3`
(umbral 1), con tres issues `pythonsecurity:S8707` en
`tools/ci/semgrep_guard.py`, líneas 85, 243 y 244. La cobertura nueva era
97.8 % y el resto de condiciones estaba bien. Semgrep y Trivy siguieron en
verde. El issue ya no era `S6506`: era Path Traversal en el propio guard.

**Causa raíz:** el guard aceptaba `--report`, `--log`, `--partial-allowlist` y
`--repo-root` por argparse. SonarCloud trata los argumentos CLI de un flujo
agéntico como entrada no confiable (regla S8707) y siguió el flujo hasta
`Path.read_text()` y la enumeración de archivos. Además, `--repo-root` podía
redefinir la raíz de confianza y anular cualquier confinamiento. No era una
vulnerabilidad remota de la API UniHome; era riesgo de cadena de suministro
en un script de CI, pero real: un argumento manipulado podía leer archivos
fuera del workspace.

**Corrección:** se eliminó la entrada de rutas por CLI. La raíz se deriva de
`Path(__file__).resolve().parents[2]` y se valida contra la estructura del
repositorio (`UniHome.Backend.slnx`, `.github/workflows/ci.yml` y la
allowlist). Las únicas entradas son las rutas fijas del contrato con el
workflow: `reports/semgrep.json`, `reports/semgrep.log`, `src` y
`tools/semgrep/partial-parsing-allowlist.txt`. `_confined_path()` rechaza
rutas absolutas, traversal, unidades Windows, UNC y byte nulo; resuelve el
destino canónico, exige que quede bajo la raíz y que sea un archivo regular.
La allowlist se lee por la misma vía. Se agregó validación estricta del
esquema del reporte (`results`, `paths`, `paths.scanned`, `errors`) y manejo
seguro de mensajes vacíos.

**Pruebas:** 285 pruebas Python descubiertas: 283 aprobadas y 2 omitidas
localmente en Windows por restricciones de symlinks; la ejecución Linux
acreditada del Paquete A dio 285/285 sin omitidas. Cobertura 99 % de
`semgrep_guard.py`. Casos negativos: traversal, rutas absolutas,
Windows/UNC, prefijo similar, directorio donde se espera archivo, inexistente,
symlink fuera de raíz, JSON malformado, reporte incompleto, tipos inesperados
y mensaje vacío. El guard corregido se ejecutó contra el artefacto real del
run `47289974738` y conservó 537/537 C#, 6 parciales y 0 hallazgos. No se
modificó código .NET, por lo que no se repitieron las suites .NET completas.

**Riesgos y pendientes:** la validación remota de SonarCloud queda pendiente
del siguiente push. Persiste el riesgo residual de TOCTOU entre la validación
y la lectura si un atacante ya controla el runner; el workspace de CI es
confiable y el riesgo se documenta. **Superado:** producción ya actualizó la
imagen con las correcciones HIGH en `47303943180` y `47404272389`; el estado
vigente es 0 CRITICAL/0 HIGH.

**Aprendizaje:** un gate de seguridad también es superficie de ataque. La
configurabilidad por CLI que parecía útil para pruebas se convirtió en un
flujo de Path Traversal; la interfaz de producción debe tener la menor
entrada posible y las pruebas deben usar funciones internas con raíces
temporales, no una CLI insegura.

**Evidencia:** rama `ci/semgrep-csharp-trivy`, SHA remoto `a377046`, run
`47289974738`, issues `AaI_-0HBTScZcyTRRiO9`, `AaI_-0HBTScZcyTRRiO8` y
`AaI_-0HBTScZcyTRRiO-`, artefactos `semgrep-sast-report` y
`_evidencia-paquete-a-20261204/semgrep-guard-a1-actual.txt`.

### 11. El cierre del Paquete A y el alcance verificable del Paquete B

**Paquete A (cerrado y acreditado):** el PR #95 se integró en `main` con SHA
`c6382ffa64c9d1cfe9c56a966361bbed52b11141`. Evidencia remota real: CI del PR
run `47293857955` intento 3 SUCCESS; CI de `main` run `47300076470` SUCCESS;
CodeQL de `main` run `47300076417` SUCCESS; CI/CD de producción run
`47303943180` SUCCESS con job de despliegue `144945004940` SUCCESS. SonarCloud
del PR: Rating A en código nuevo, cobertura 99.1 %, cero issues abiertos;
SonarCloud de `main`: Rating A, cobertura nueva 90.9 %, duplicación nueva
0.3 %, hotspots revisados 100 %. Los tres `pythonsecurity:S8707` y el
`githubactions:S6506` quedaron corregidos; Semgrep, Trivy, CodeQL, Gitleaks,
OpenAPI, Dockle, compilación y Container Smoke aprobaron.

**Producción observada en ese cierre:** revisión
`unihome-api--sha-47303943180-1` (anterior
`unihome-api--sha-47233144396-1`), `Healthy`, modo `Single`, una réplica,
versión reportada 1.11.0, `/health/live` y `/health/ready` en 200. Digest del
manifiesto publicado en ACR:
`sha256:5cddb4539be1f3764cdc69f249cc5a440442cc07fde866cb828a376615e1a698`.
El `ImageID` que reportó Trivy en el run de despliegue fue
`sha256:d28a937dbd0107c296aa65e0b139587ee53aa97971a7f84fd0f00e34b7490eb5`:
son identificadores distintos (config de Docker vs. manifiesto OCI) y no deben
compararse como si fueran el mismo. Trivy reportó 0 CRITICAL, 0 HIGH, 84 MEDIUM
y 12 LOW, todas sin corrección publicada en ese momento.

**Paquete B (PR #99, integrado en `main` como `f3940d7`):** se implementó
SBOM CycloneDX del tar real escaneado, identidad SHA-256/ImageID/commit/run del
artefacto, verificación de esa identidad en Dockle/Trivy/Smoke/deploy,
comparación del digest remoto del ACR y promoción de Container Apps por
`repo@sha256:...`. También se endureció la validación de imágenes JPEG/PNG
(archivos truncados o sin marcador de fin) sin cambiar límites ni formatos
legítimos, y se agregaron pruebas de referencia de foto, aislamiento de
notificaciones y validación de contenido. **Los resultados remotos ya están
adjudicados:** CI final del PR `47398267642`, CI de `main` `47401729239`,
CodeQL `47401729189` y CD `47404272389`, todos en `success`. No se declara
firma/attestation cosign, ASVS L2 integral, seguridad bancaria ni alta
disponibilidad: la instancia desplegada sigue siendo una.

**Redis y sesiones (lo que se verificó, sin cambiar umbrales):** las políticas
de autenticación, recuperación y carga documental son fail-closed: si Upstash
no responde en el tiempo acotado, el middleware devuelve `503`, no `429`, y no
se inventa un fallback local. La denylist de sesión usa Mongo como fuente
autoritativa; Redis solo acelera el rechazo. El rate limit del chat y de
solicitudes de visita es fail-open por decisión documentada (no son controles
de autorización), y se registra como riesgo residual. Dos refresh concurrentes
con el mismo token dejan un ganador y revocan la familia al detectar reuso: es
contención de robo de token, no un bypass, y está probado; la contrapartida es
que un reintento de red duplicado puede cerrar la sesión. No se añadió una
ventana de gracia ni se redujo la expiración.

**Validación local del Paquete B (no es evidencia remota):** `dotnet restore
--locked-mode` correcto; build Release con `-warnaserror` 0 advertencias/0
errores; `dotnet format --verify-no-changes` correcto; unitarias 1474/1474;
integración 522 aprobadas, 24 omitidas (546 descubiertas; las omitidas son
Mongo/Cloudinary/OCR reales fuera del entorno local y no se cuentan como
aprobadas); Python 346 descubiertas, 344 aprobadas y 2 omitidas por symlinks
en Windows; OpenAPI/Swagger 59/59 en el filtro local; `actionlint` y YAML
válidos; `git diff --check` limpio; `dotnet list package --vulnerable
--include-transitive` sin paquetes vulnerables. La corrección B.1 agregó
checkout en Dockle/Trivy, separó `scan` de `verify` (verify no reescribe el
SBOM), verificó el checksum publicado y la coherencia de repositorio/run sin
exigir el mismo `run_attempt`, y corrigió el aviso SonarCloud de
`ImageContentInspectorTests` con `AsSpan`. La corrección B.2 verificó sobre el
TAR real del run `47383187350` que el ID de Docker
(`sha256:7c1121...`), el config digest OCI (`sha256:4cf58e...`, el ImageID que
reporta Trivy) y el manifiesto (`sha256:9448fb...`) son identificadores
distintos; la identidad schema 2 los conserva por separado y Trivy se compara
solo contra el config digest. Tras `docker load`, la promoción solo acepta el
engine ID, el índice OCI o el config digest certificados; un ID desconocido se
bloquea aunque las capas coincidan, y los `rootfs_diff_ids` quedan como control
complementario. El ajuste final añadió cuatro pruebas negativas de identidad
cargada y ejecutó solo las 35 pruebas de `test_azure_cd_workflow.py` y las 40
de `test_supply_chain.py` (75/75). En el run `47404272389` ya corrieron
SonarCloud, CodeQL, Semgrep, Trivy, Dockle, Stryker y Container Smoke;
DAST/RESTler quedaron `skipped` porque sus variables estaban en `false`, y
Pact/Cloudinary también. No se presentan como ejecutados sobre `f3940d7`.

**Cierre productivo del 2026-12-04:** revisión
`unihome-api--sha-47404272389-1`, `Healthy`, una réplica, `/health/live` y
`/health/ready` en 200, versión reportada 1.11.0. Imagen promovida por
digest `sha256:5fcdc8ce1083da1f184a5bafc4b9b725483966c8185002f849a70511ae636089`
(índice OCI); config digest
`sha256:80d275f0ed1d9b092ff141cc46ff392c545eb6194e9f89aa4d77e64eca413c13`;
manifest digest
`sha256:5594f6690956af6540af8351f6263f2b28de35f578e6abed1d3de962b64a0a64`;
SHA-256 del TAR
`752f4ff9663d4b284fa7c8e84434260a7256116ce0a92a57ee522199706a2c02`.
SBOM CycloneDX 1.7 con 223 componentes y SHA-256
`23c3e80ded3201d91a15b89e1c074e3f32156fe183726ccb7e61565380fc156a`.
Trivy productivo: 0 CRITICAL, 0 HIGH, 84 MEDIUM y 12 LOW. Los 84/12 se
conservan como riesgo residual; no se ocultan. El antecedente de las 5 HIGH
de `aspnet:10.0.14` (4 CVE únicas) queda como histórico y no como estado
vigente.

**Android:** el inventario estático de 73/73 combinaciones de ruta y método se
conserva. El usuario reportó el 2026-12-04 una validación manual en
dispositivo de **18/18 escenarios PASS**, sin incidencias. Es evidencia
manual reportada por el usuario, no automatización, pentest ni certificación
móvil. No se modificó el repositorio móvil. La matriz de los contratos
afectados y el registro de los 18 escenarios están en
`docs/paquete-b-compatibilidad-android.md`.

## Cierre prepublicación local (2026-12-06)

El propietario suspendió toda publicación remota hasta terminar la
implementación y las simulaciones locales. El trabajo se hizo exclusivamente en
Git local, sin commits, push, PR, workflows, ACR, Azure ni servicios
productivos.

- SHA base publicado y certificado: `c74b7e3cf92212046e657185fe04c30bcb1b655f`;
  PR #103 `CLEAN`, CI 16/0/7, SonarCloud 81.7% y Security A.
- Se separó la certificación OCI del despliegue en
  `.github/workflows/oci-certification.yml`: dispatch manual, gate humano,
  evidencia CI exacta, publicación ACR por SHA, firma/atestación Cosign por
  digest y verificación OIDC; no modifica Container Apps.
- `ci.yml` incorpora `manual_controls` para elegir Mongo/Stryker/ZAP/RESTler/
  Cloudinary sin depender de variables globales. El CD ya no construye,
  publica ni firma: se autentica con OIDC, hace `az acr login` solo para leer
  ACR, consume `oci-certification-evidence`, verifica firma, atestaciones, SHA
  y digest, y actualiza Container Apps por digest. La ruta legada
  build+push+sign quedó eliminada.
- La separación de identidades RBAC entre certificación (`AcrPush`) y
  promoción (`Container Apps Contributor` + lectura ACR) sigue pendiente de
  autorización remota.
- `infra/main.bicep` vuelve al estado inicial de una réplica; el cambio a 2/2
  sigue siendo un acto humano independiente con el runbook H.
- Observabilidad: identidades administradas y `Log Analytics Reader` acotado
  para las cuatro reglas de consulta; no desplegada.
- M16-001 se aplicó y verificó de forma idempotente en MongoDB 8.0.37 local
  (puerto 27018, base sintética). Data Protection end-to-end en Azure sigue
  pendiente.
- S04 se completó con dos procesos, escritura/lectura de estado persistido,
  sesiones compartidas, caída de una instancia y recuperación: PASS_REAL_LOCAL.
  Las 11 ForwardedHeadersTests y las 23 pruebas Mongo se ejecutaron juntas en
  una integración local de 585 aprobadas/1 omitida. Simulaciones: 15/15 con
  evidencia (9 PASS_REAL_LOCAL, 5 PASS_SIMULACION, 1 PASS_ESTATICO). En esa
  sesión no se incrementó la puntuación acreditada: 82% respaldado y 94%
  condicionado; la certificación remota posterior la eleva a 86% (ver la
  sección siguiente).
- Reconciliación productiva: no se recuperó código fuente del tag/digest
  activo; `SHA_PRODUCTIVO=NV`. Presupuesto de dos réplicas insuficiente.
- Evidencia completa: `docs/cierre-final-prepublicacion.md` y
  `docs/cierre-final-simulaciones.md`. No hubo cambios remotos.

## Certificación remota PR #103 (2026-12-08)

La certificación del SHA `cc75af9325194069e2a70292cecd63f3025d2b5b` confirmó
los checks obligatorios y CodeQL en success, y ejecutó MongoDB, Stryker, ZAP y
RESTler con evidencia real. Encontró dos fallos y un defecto de gate:

- Cloudinary falló en `CloudinaryUnitPhotoStorage.SaveAsync` (subida, no
  lectura/borrado). El TRX no conservó el status del proveedor porque el código
  lo descartaba; no se presume rol de la API Key. Se añadió diagnóstico
  estructurado con status y categoría fija, sin mensaje crudo ni excepción
  original; el rerun focalizado queda pendiente.
- El workflow OCR dedicado falló en `Set up job` por usar el SHA de
  `actions/download-artifact` en `actions/upload-artifact`. Se corrigió el pin
  y se exigió SHA exacto; las 7 pruebas OCR del CI principal ya pasaban.
- `hardening.py` solo evaluaba variables históricas, no `manual_controls`; por
  eso Cloudinary falló pero el Quality Gate pasó. Ahora una selección
  explícita es obligatoria, `none` no exige manuales y el fallback histórico se
  conserva.
- El PR está `BLOCKED` por el deployment fallido al environment
  `cloudinary-integration` (deployment `8365565765`) en `cc75af93`, no por los
  cuatro checks requeridos, que pasan.
- Continuación sobre `afed1b8f369222a6fe5e505ae9fcc691e9f9cee8`: tras corregir
  el 403, la prueba real avanzó a la eliminación y falló al comprobar la
  ausencia mediante una URL firmada CDN. Se sustituyó el borrado Admin bulk
  por `DestroyAsync` con `Invalidate=true`, se valida `ok`/`not found`/404 y se
  comprueba el almacenamiento con Admin API, no con la CDN. Las URLs firmadas
  pueden seguir en caché por contrato de Cloudinary; el endpoint revalida
  referencia, autorización y almacenamiento. Rerun real pendiente.
- En `3335147e9f1162a2a05b96beb61e430925ae9f21` la prueba avanzó hasta la
  lectura, pero comparaba bytes exactos. `fl_strip_profile` reencodea el PNG
  RGB8 a indexed2; el contrato es equivalencia visual, no binaria. Se añadió
  comparación SkiaSharp de dimensiones, píxeles RGBA y transparencia, hash de
  entrada en metadatos y controles negativos. La prueba real completa sigue
  pendiente de ejecución local del usuario.

Evidencia: `docs/cierre-final-certificacion-pr103.md`. Puntuación acreditada:
**86%** (ZAP y RESTler pasan de PARTIAL a PASS; 20 PASS + 3 PARTIAL × 0.5 +
2 FAIL = 21.5/25). El 94% sigue condicionado. No se ejecutó commit, push,
workflow, rerun, despliegue ni cambio remoto.

## Dónde mirar para más contexto

- Decisiones de producto/seguridad abiertas: `DEC-09`, `DEC-10`, `ADR-005`
  (buscar en `README.md` y `docs/sprint-03-cierre.md`,
  `docs/sprint-04-cierre.md`, `docs/sprint-05-cierre.md`).
- Cierre y matriz de HU por sprint: `docs/sprint-01-cierre.md` …
  `docs/sprint-08-cierre.md`.
- Especificación operación por operación (HU, seguridad, pruebas): `specs/`.
- Matriz de pruebas y seis operaciones auxiliares de Swagger:
  `docs/matriz-pruebas-endpoints.md` y
  `docs/swagger-operaciones-auxiliares.md`.
- Cadena CI/CD, SBOM y promoción por digest: `docs/ci-cd-devsecops.md`.
- Auditoría OWASP API Top 10 2023 y matriz ASVS 4.0.3 corregida:
  `docs/auditoria-owasp.md`.
- Evidencia local del Paquete B y compatibilidad Android:
  `docs/paquete-b-validacion-local.md` y
  `docs/paquete-b-compatibilidad-android.md`.
- Agentes de IA, skills y MCP usados en este proyecto: `docs/ia-desarrollo.md`.
