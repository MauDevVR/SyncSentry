# Guía de pruebas multijugador — SyncSentry

El análisis estático de Roslyn (`SS001`–`SS004`) detecta errores estructurales en tu código antes de compilar, pero **no puede simular condiciones de red reales** (orden de llegada de paquetes, carreras entre dos jugadores tocando un objeto a la vez, ni estado de unión tardía). Para validar eso usa **Build & Test** con varios clientes.

## 1. Preparar Build & Test con varios clientes

1. Asegúrate de tener una escena con `VRCWorld` (`VRCSceneDescriptor`), el prefab **`SyncSentryMonitor.prefab`** y las plantillas que quieras validar (o usa `Samples~/ExampleWorld`).
2. Abre **`VRChat SDK > Show Control Panel > Builder`**.
3. En **Number of Clients**, selecciona **2** (o **3** si quieres probar salida del dueño mientras otros dos observan).
4. Pulsa **Build & Test** (en Windows PC; para Quest compila el target Android después de validar lógica).

---

## 2. Escenario A — Late Joiners (jugadores que entran tarde)

**Objetivo:** confirmar que un jugador que entra después recibe el último estado sincronizado y actualiza sus visuales en `OnDeserialization()` / `Start()`.

1. Inicia con **Cliente 1** únicamente (o entra primero con Cliente 1 antes de interactuar con Cliente 2).
2. Con **Cliente 1**:
   - Activa `SyncedButton` 3 veces (debe mostrar `ON (3)` o `OFF (3)`).
   - Abre `SyncedDoor` (debe quedar abierta y sin colisión).
   - Suma puntos en `SyncedScoreboard` (ej. `Equipo A: 2`).
   - Avanza el turno en `SyncedTurnSystem`.
3. Observa **`SyncSentryMonitor`**:
   - Verifica que **Dueño** muestra al Cliente 1.
   - Verifica que **Bytes enviados** > 0 y **Fallos serializacion** = `0`.
4. Entra con **Cliente 2** (o recarga/re-une al segundo cliente en la instancia local):
   - **Resultado esperado en Cliente 2 (sin tocar nada):**
     - `SyncedButton` muestra exactamente el mismo estado y contador (`3`).
     - `SyncedDoor` aparece ya abierta al instante (sin animación desde cerrado gracias a `ApplyState(true)` en `OnDeserialization`).
     - `SyncedScoreboard` muestra `Equipo A: 2`.
     - `SyncedTurnSystem` muestra el mismo número de turno y jugador actual.
     - `SyncSentryMonitor` muestra `Ultima sync` recién actualizada y **Latencia rx** medida.

**Fallo típico si falta `SS003`:** Cliente 2 recibe la variable en memoria, pero el texto o la puerta siguen en el estado inicial hasta que alguien vuelve a interactuar.

---

## 3. Escenario B — Cambios de dueño (Ownership Transfer)

**Objetivo:** verificar que cualquier cliente puede tomar ownership con `Networking.SetOwner` antes de escribir variables `[UdonSynced]`, sin reversiones silenciosas.

1. Con **Cliente 1** interactúa con `SyncedButton` y `SyncedDoor`:
   - `SyncSentryMonitor` (si `monitoredTarget` apunta a ese objeto o al propio monitor) muestra `Dueño: Cliente 1`.
2. Con **Cliente 2** interactúa ahora con el mismo `SyncedButton` y `SyncedDoor`:
   - `SyncSentryMonitor` debe cambiar a `Dueño: Cliente 2`.
   - **Cliente 1** debe recibir el cambio de vuelta (`ON`/`OFF`, puerta abierta/cerrada) en menos de ~1 segundo.
3. Alterna rápidamente entre Cliente 1 y Cliente 2:
   - Ninguno debe perder su cambio tras estabilizarse, ni quedar atascado con ownership rechazado.

**Fallo típico si falta `SS001` o `SS002`:**
- Sin `SS001` (`SetOwner`): Cliente 2 cambia su copia local, pero en el siguiente paquete de red el cambio se revierte solo y Cliente 1 nunca lo ve.
- Sin `SS002` (`RequestSerialization`): Cliente 2 toma ownership, cambia su variable local, pero Cliente 1 no ve el cambio hasta que ocurra otra serialización por accidente.

---

## 4. Escenario C — Salida del dueño / jugador en turno

**Objetivo:** comprobar que `SyncedTurnSystem` no queda bloqueado si el jugador en turno abandona la instancia.

1. Con **2 o 3 clientes**, avanza turnos hasta que el turno sea de **Cliente 2**.
2. Cierra la ventana de **Cliente 2** para simular desconexión.
3. Si Cliente 2 era el dueño de `SyncedTurnSystem`, VRChat transfiere el ownership (normalmente al Master/Cliente 1), y `OnPlayerLeft` avanza el turno al siguiente jugador válido.
4. Verifica en **Cliente 1** (y Cliente 3 si hay 3) que el turno avanzó automáticamente y no quedó apuntando a un jugador desconectado.

---

## 5. Escenario D — Congestión y presupuesto de red (PC y Quest)

1. Pulsa varias veces el monitor o las plantillas y observa en `SyncSentryMonitor`:
   - **Red:** debe mantenerse en `Normal` (indicador verde). Si pasa a `CONGESTIONADO` (rojo), `Networking.IsClogged` es `true` — reduce frecuencia de `RequestSerialization()` o usa throttling (`SS004`).
   - **Bytes enviados:** revisa el tamaño por paquete; en Quest evita arrays grandes o strings largos actualizados frecuentemente.
   - **Fallos serializacion:** debe permanecer en `0`. Si sube, alguien está llamando `RequestSerialization()` sin ser dueño o en modo distinto a `Manual`.

---

## 6. Qué cubre el análisis estático vs. qué requiere prueba real

| Aspecto | ¿Lo detecta `Tools > SyncSentry`? | ¿Requiere Build & Test multicliente? |
|---|---|---|
| Escritura a `[UdonSynced]` sin `SetOwner`/`IsOwner` (`SS001`) | Sí | Confirmar conflictos/carreras entre 2 jugadores simultáneos |
| Falta `RequestSerialization()` en sync manual (`SS002`) | Sí | Confirmar que el momento de envío coincide con el diseño del juego |
| Falta aplicar estado en `OnDeserialization()` (`SS003`) | Sí | Confirmar orden visual/audio y experiencia de **late joiners** |
| Envíos en `Update`/`LateUpdate`/`FixedUpdate` (`SS004`) | Sí | Medir congestión real (`Networking.IsClogged`) y latencia con varios jugadores |
| Permisos de negocio (ej. solo Master vs cualquiera) | No (el análisis no conoce tus reglas de juego) | Sí (validar con 2+ clientes y Master/no-Master) |
