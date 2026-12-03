[English](README.md) | Español | [日本語](README.ja.md) | [Français](README.fr.md) | [한국어](README.ko.md) | [简体中文](README.zh.md)

# SyncSentry

**SyncSentry** (`dev.maudevvr.syncsentry`) es un paquete VPM/UPM open-source (licencia MIT) para VRChat que detecta, explica y autocorrige de forma segura errores comunes de red y sincronización en UdonSharp mediante análisis AST con Roslyn, además de incluir un monitor en tiempo real y plantillas sincronizadas listas para usar.

Diseñado para **VRChat Worlds SDK (`com.vrchat.worlds >= 3.7.0`)** en **Unity 2022.3.22f1** (PC y Android/Quest).

---

## Características principales

- **Analizador AST con Roslyn (sin conflictos de DLL):** Reutiliza las DLL de Roslyn incluidas en `com.vrchat.worlds` (solo `Editor`), resolviendo herencia entre scripts del proyecto, `[UdonSynced]`, `[UdonBehaviourSyncMode]` y `[FieldChangeCallback]` (incluido `nameof(...)`).
- **7 reglas de red y escena (`SS001`–`SS007`):** Detecta escrituras sin ownership, olvidos de `RequestSerialization()`, variables sincronizadas sin manejo en `OnDeserialization()`, envíos de red sin control en `Update`/`LateUpdate`/`FixedUpdate`, tipos no válidos en `Continuous` (arrays/strings), destinos inválidos de `SendCustomNetworkEvent` y conflictos entre código y `SyncMethod` en escena.
- **Autocorrección AST segura con rollback:**
  - Muestra siempre una vista previa en diff unificado (`DiffConfirmDialog`) antes de tocar archivos.
  - Crea respaldos automáticos en `Library/SyncSentry/Backups` con restauración en un clic.
  - Valida la compilación de C# y `UdonSharpCompilerV1.CompileSync` tras aplicar cambios y **revierte automáticamente** si algo falla al compilar.
- **Ventana de Editor (`Tools > SyncSentry`):** Interfaz responsiva en 6 idiomas (`EN`/`ES`/`JA`/`FR`/`KO`/`ZH`); filtros por regla (`SS001`–`SS006`), severidad y búsqueda; presupuesto de bytes en Escena (`~200 B` en `Continuous`) y fix en 1 clic para `SS007`; chequeo pre-build no bloqueante (`SyncSentryPreBuildCheck`); corrección por lote (`Arreglar todos los seguros`) y exportación en JSON y Markdown.
- **Monitor en mundo (`SyncSentryMonitor`):** Panel in-world con dueño actual, última sincronización/secuencia, bytes enviados, fallos de serialización, congestión (`Networking.IsClogged`), latencia de recepción (`ms`) e historial de los últimos 5 eventos.
- **4 plantillas sincronizadas (`GameObject > SyncSentry`):** `SyncedButton`, `SyncedDoor`, `SyncedScoreboard` y `SyncedTurnSystem`, todas en modo `Manual`, sin alertas en SyncSentry y con prefabs generados.

---

## Requisitos

- Unity `2022.3.22f1` (versión recomendada de VRChat)
- VRChat Worlds SDK (`com.vrchat.worlds >= 3.7.0`, incluye UdonSharp)

---

## Instalación

### Opción A — VRChat Creator Companion (VPM)
1. Abre **VRChat Creator Companion > Settings > Packages > Add Repository**.
2. Agrega la URL del repositorio:
   ```text
   https://maudevvr.github.io/SyncSentry/index.json
   ```
3. En tu proyecto de mundo, entra a **Manage Project** e instala **SyncSentry** (`dev.maudevvr.syncsentry`).

### Opción B — Unity Package Manager (Git URL)
1. En Unity, ve a **Window > Package Manager > `+` > Add package from git URL...**.
2. Pega:
   ```text
   https://github.com/MauDevVR/SyncSentry.git
   ```

---

## Uso rápido

1. Abre **`Tools > SyncSentry`** en Unity.
2. Pulsa **`Analizar`** para escanear los scripts UdonSharp en `Assets/`.
3. Filtra por regla (`SS001`–`SS006`), severidad (`Info`, `Warning`, `Error`) o texto.
4. En cada hallazgo:
   - Revisa la explicación y pulsa **`Arreglar`** para inspeccionar el diff unificado y confirmar antes de escribir en disco.
   - O pulsa **`Arreglar todos los seguros`** para corregir en lote únicamente los marcados como `Safe` (con respaldo y verificación de compilación).
5. Usa **`Exportar JSON`** o **`Exportar Markdown`** para guardar reportes, o abre la sección de respaldos para deshacer cambios anteriores.

---

## Referencia de reglas (`SS001`–`SS007`)

| Regla | Severidad | Seguridad de fix | Qué detecta | Transformación AST del auto-fix |
| :--- | :--- | :--- | :--- | :--- |
| **`SS001`** | Warning | `RequiresApproval` *(o `Manual` en loops / flujos ambiguos)* | Modificar variables `[UdonSynced]` sin verificar `Networking.IsOwner` ni llamar `Networking.SetOwner`. Los cambios hechos por no-dueños se revierten solos en red. | Inserta `if (!Networking.IsOwner(gameObject)) { Networking.SetOwner(Networking.LocalPlayer, gameObject); }` antes de escribir (no aplicar si solo el Master o quien sostiene el objeto debe ser dueño). |
| **`SS002`** | Warning *(Manual)* / Info *(Any)* | `Safe` *(modo Manual)* / `RequiresApproval` *(Any)* / `Manual` *(loops / ambiguos)* | Modificar `[UdonSynced]` bajo `BehaviourSyncMode.Manual` (o `Any` sin atributo) sin llamar `RequestSerialization()`. | Inserta `RequestSerialization();` tras modificar variables sincronizadas y antes de retornos anticipados con estado sucio. |
| **`SS003`** | Warning | `RequiresApproval` *(o `Manual` si `OnDeserialization` es `=>`)* | Declarar variables `[UdonSynced]` sin leerlas/aplicarlas en `OnDeserialization()` ni mediante `[FieldChangeCallback]`. | Genera o actualiza `OnDeserialization()` llamando a un método de actualización existente o creando `ApplySyncedState()`. |
| **`SS004`** | Warning | `RequiresApproval` *(o `Manual` en flujos ambiguos)* | Llamar `RequestSerialization()` o `SendCustomNetworkEvent(...)` en `Update`, `LateUpdate` o `FixedUpdate` sin timer ni verificación de cambio. | Limita los envíos con un intervalo mínimo de `0.2s` (`Time.time >= _syncSentryNextSendTime`). |
| **`SS005`** | Error *(arrays)* / Warning *(strings)* | `RequiresApproval` *(o `Manual` si es heredado)* | Arrays o `string`/`VRCUrl` `[UdonSynced]` bajo `BehaviourSyncMode.Continuous` (límite ~200 B, arrays no soportados). | Cambia `[UdonBehaviourSyncMode(BehaviourSyncMode.Continuous)]` a `BehaviourSyncMode.Manual`. |
| **`SS006`** | Error | `Safe` *(propio no público)* / `Manual` *(inexistente / `_`)* | `SendCustomNetworkEvent(...)` apuntando a un método privado, inexistente o que inicia con `_` (VRChat lo ignora en silencio). | Promueve el método destino propio a `public`. |
| **`SS007`** | Warning | Fix 1 clic en `Escena` | Conflicto entre `[UdonBehaviourSyncMode]` en C# y el `SyncMethod` configurado en escena/prefab. | Sincroniza el `SyncMethod` del objeto con soporte de Undo. |

Además, la pestaña **Escena** estima el presupuesto de bytes `[UdonSynced]` por objeto (`~200 B` límite en `Continuous`), la interfaz soporta **6 idiomas** (`EN`, `ES`, `JA`, `FR`, `KO`, `ZH`), `SyncSentryMonitor` muestra historial de los últimos **5** eventos (ownership/tx/rx) y `SyncSentryPreBuildCheck` emite un aviso no bloqueante antes de compilar.

> **Nota:** Los scripts con `[UdonBehaviourSyncMode(BehaviourSyncMode.Continuous)]` no disparan `SS002`, ya que VRChat serializa variables continuas automáticamente.

---

## Suprimir alertas puntuales

Cuando un comportamiento sea intencional (por ejemplo, un objeto exclusivo del Master que no debe transferir ownership), puedes suprimir reglas con comentarios:

```csharp
// syncsentry-disable-next-line SS001 -- Solo el Master debe modificar esta variable
_masterScore++;

_counter++; // syncsentry-disable-line SS002 -- Se serializa al final del lote

// syncsentry-disable SS003
// ... sincronización gestionada por otro componente ...
// syncsentry-restore SS003
```

Puedes indicar una o varias reglas separadas por coma o espacio (o `ALL`), y una explicación opcional después de `--`.

---

## Monitor en mundo y plantillas sincronizadas

Instancia cualquiera desde el menú **`GameObject > SyncSentry`**:

- **`SyncSentry Monitor`** (`Runtime/Monitor/SyncSentryMonitor.prefab`): Muestra dueño actual (`[Local]`, `[Master]`), tiempo y secuencia de última sync, bytes enviados, fallos de serialización, eventos de congestión (`Networking.IsClogged`), latencia de recepción (`ms`) e historial de los últimos 5 eventos. Permite vigilar otro objeto mediante `monitoredTarget`.
- **`SyncedButton`** (`Runtime/Templates/SyncedButton.prefab`): Botón sincronizado con estado ON/OFF, contador de pulsaciones y texto en mundo.
- **`SyncedDoor`** (`Runtime/Templates/SyncedDoor.prefab`): Puerta con rotación suave, toggle de collider al abrir y ajuste instantáneo en `OnDeserialization` / `Start` para late joiners.
- **`SyncedScoreboard`** (`Runtime/Templates/SyncedScoreboard.prefab`): Marcador por equipos (Equipo A / Equipo B) con último anotador.
- **`SyncedTurnSystem`** (`Runtime/Templates/SyncedTurnSystem.prefab`): Sistema de turnos que maneja `OnPlayerLeft` para no bloquearse si el jugador en turno sale de la instancia.

Todas las plantillas son compatibles con **PC** y **Android / Meta Quest**.

---

## Escena de ejemplo (`Example World`)

En **Window > Package Manager > SyncSentry > Samples**, pulsa **Import** en **Example World** (`Samples~/ExampleWorld`).
Incluye:
- `ExampleWorld.unity` con `SyncSentryMonitor` y las 4 plantillas sincronizadas conectadas entre sí.
- `BrokenDemoScripts/` (`DemoSS001`–`DemoSS004`) para probar la detección, vista de diff y autocorrección en `Tools > SyncSentry`.

---

## Límites del análisis estático y pruebas reales en multijugador

El análisis AST con Roslyn detecta fallos estructurales antes de compilar, pero **no sustituye las pruebas con múltiples clientes**.

### Qué *no* puede verificar el análisis estático
- **Resolución semántica completa estilo `MSBuildWorkspace`:** Analiza árboles sintácticos de scripts en `Assets/` e herencia entre ellos, sin compilar soluciones externas; llamadas dinámicas como `SetProgramVariable("campo", val)` o eventos por string entre referencias genéricas a `UdonBehaviour` no se rastrean.
- **Sobrescrituras solo en Inspector:** Clases sin atributo `[UdonBehaviourSyncMode]` se evalúan como `Any`; si el modo se cambió solo en el prefab/escena a `None` o `Continuous`, el analizador toma una postura conservadora según el código.
- **Lógica de permisos del mundo:** `SS001` avisa si falta `SetOwner`, pero solo el creador sabe si *cualquier jugador* puede tomar ownership o si únicamente debe hacerlo el Master / árbitro / portador.

### Qué requiere pruebas reales en multijugador (`Build & Test`)
- **Late Joiners:** Entrar con el Cliente 2 después de que el Cliente 1 haya cambiado botones, puertas, marcador y turnos.
- **Condiciones de carrera de ownership:** Dos clientes interactuando casi al mismo tiempo con el mismo objeto.
- **Congestión y latencia:** Supervisar en `SyncSentryMonitor` si `Networking.IsClogged` sube, si hay fallos de serialización y cuánta latencia (`ms`) hay entre clientes.
- **Salida del dueño o Master:** Cerrar el Cliente 1 mientras posee el turno activo o el ownership.
- **Compatibilidad Quest:** Probar el build en Android antes de publicar el mundo.

Consulta la guía paso a paso en [Docs/TestingGuide.md](Docs/TestingGuide.md) para validar con 2 o 3 clientes en **Build & Test**.

---

## Soporte y contribuciones

Si encuentras algún problema, tienes dudas o quieres proponer una mejora:
- Escríbeme por Discord: **`.mauwii.`**
- O abre directamente un [Issue](https://github.com/MauDevVR/SyncSentry/issues) o [Pull Request](https://github.com/MauDevVR/SyncSentry/pulls) en GitHub.

---

## Licencia

Licencia MIT — Copyright (c) 2026 [MauDevVR](https://github.com/MauDevVR). Ver [LICENSE](LICENSE).
