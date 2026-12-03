SyncSentry — Example World Sample
=================================

1. Abrir la escena:
   Abre `ExampleWorld.unity` para explorar una escena preconfigurada con:
   - `VRCWorld` (si está disponible en el proyecto) o `SpawnPoint`
   - `SyncSentryMonitor` vigilando `SyncedButton`
   - `SyncedButton`, `SyncedDoor`, `SyncedScoreboard` y `SyncedTurnSystem` conectados al monitor

2. Probar en multijugador local:
   Abre `VRChat SDK > Show Control Panel > Builder`, selecciona 2 o 3 clientes y pulsa `Build & Test`.
   Consulta `Docs/TestingGuide.md` para validar Late Joiners, transferencia de dueño y salida del jugador en turno.

3. Practicar análisis y autocorrección AST:
   La carpeta `BrokenDemoScripts/` contiene cuatro scripts con errores intencionales (`SS001` a `SS004`):
   - `DemoSS001_BrokenOwnership.cs` -> falta `Networking.SetOwner` / `IsOwner`
   - `DemoSS002_BrokenSerialization.cs` -> falta `RequestSerialization()`
   - `DemoSS003_BrokenDeserialization.cs` -> falta `OnDeserialization()`
   - `DemoSS004_BrokenUpdateNetwork.cs` -> envío de red sin control en `Update()`

   Después de importar este Sample en `Assets/Samples/...`, abre `Tools > SyncSentry`, pulsa `Analizar` y prueba a previsualizar los diffs y aplicar las correcciones.
