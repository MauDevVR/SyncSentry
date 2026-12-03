[English](README.md) | [Español](README.es.md) | [日本語](README.ja.md) | Français | [한국어](README.ko.md) | [简体中文](README.zh.md)

# SyncSentry

**SyncSentry** (`dev.maudevvr.syncsentry`) est un package UPM/VPM open-source sous licence MIT pour VRChat qui détecte, explique et corrige automatiquement de manière sûre les erreurs courantes de réseau et de synchronisation UdonSharp grâce à l'analyse syntaxique Roslyn — avec en plus un moniteur de diagnostic en jeu et des modèles synchronisés prêts à l'emploi.

Conçu pour **VRChat Worlds SDK (`com.vrchat.worlds >= 3.7.0`)** sur **Unity 2022.3.22f1** (PC & Android/Quest).

---

## Fonctionnalités

- **Analyseur AST Roslyn (zéro conflit de DLL) :** Réutilise les assemblages Roslyn fournis avec `com.vrchat.worlds` (`Editor` uniquement), en résolvant l'héritage des scripts, `[UdonSynced]`, `[UdonBehaviourSyncMode]` et `[FieldChangeCallback]` (y compris `nameof(...)`).
- **7 règles réseau et scène (`SS001`–`SS007`) :** Détecte les écritures sans vérification/transfert d'ownership, les appels `RequestSerialization()` oubliés, les variables non gérées dans `OnDeserialization()`, les envois réseau non bridés dans `Update`/`LateUpdate`/`FixedUpdate`, les types incompatibles en mode `Continuous` (tableaux/chaînes), les cibles invalides de `SendCustomNetworkEvent` et les conflits entre le code et `SyncMethod` dans la scène.
- **Auto-corrections AST sûres avec rollback :**
  - Affiche toujours un aperçu diff unifié (`DiffConfirmDialog`) avant de modifier les fichiers.
  - Crée des sauvegardes préalables dans `Library/SyncSentry/Backups` avec restauration en un clic.
  - Vérifie à la fois la compilation C# et `UdonSharpCompilerV1.CompileSync` après chaque correctif — et **restaure automatiquement** en cas d'échec de compilation.
- **Fenêtre d'éditeur (`Tools > SyncSentry`) :** Interface réactive en 6 langues (`EN`/`ES`/`JA`/`FR`/`KO`/`ZH`) ; filtrage par règle (`SS001`–`SS006`), sévérité ou texte ; estimation du Sync Budget de la scène (limite `~200 B` en `Continuous`) et correction en 1 clic pour `SS007` ; vérification pré-build non bloquante (`SyncSentryPreBuildCheck`) ; correction par lot sécurisée et exportation des rapports en JSON et Markdown.
- **Moniteur en jeu (`SyncSentryMonitor`) :** Panneau 3D affichant le propriétaire actuel, l'horodatage et la séquence de la dernière synchronisation, les octets envoyés, les échecs de sérialisation, l'état de congestion `Networking.IsClogged`, la latence de réception (`ms`) et l'historique des 5 derniers événements.
- **4 modèles synchronisés (`GameObject > SyncSentry`) :** `SyncedButton`, `SyncedDoor`, `SyncedScoreboard` et `SyncedTurnSystem` — tous en synchronisation `Manual`, sans aucun avertissement SyncSentry et avec prefabs prêts à l'emploi.

---

## Prérequis

- Unity `2022.3.22f1` (version recommandée par VRChat)
- VRChat Worlds SDK (`com.vrchat.worlds >= 3.7.0`, UdonSharp inclus)

---

## Installation

### Option A — VRChat Creator Companion (VPM)
1. Ouvrez **VRChat Creator Companion > Settings > Packages > Add Repository**.
2. Ajoutez l'URL du dépôt :
   ```text
   https://maudevvr.github.io/SyncSentry/index.json
   ```
3. Dans votre projet World, cliquez sur **Manage Project** et ajoutez **SyncSentry** (`dev.maudevvr.syncsentry`).

### Option B — Unity Package Manager (Git URL)
1. Dans Unity, ouvrez **Window > Package Manager > `+` > Add package from git URL...**.
2. Saisissez :
   ```text
   https://github.com/MauDevVR/SyncSentry.git
   ```

---

## Démarrage rapide

1. Ouvrez **`Tools > SyncSentry`** dans Unity.
2. Cliquez sur **Analyser** pour scanner tous les scripts UdonSharp dans `Assets/`.
3. Filtrez par règle (`SS001`–`SS006`), sévérité (`Info`, `Warning`, `Error`) ou recherche textuelle.
4. Pour chaque résultat :
   - Prévisualisez le diff unifié et cliquez sur **Corriger** pour appliquer le correctif après confirmation.
   - Ou cliquez sur **Corriger tout (Sûrs)** pour appliquer en lot uniquement les correctifs marqués `Safe` (chaque fichier étant sauvegardé et re-compilé).
5. Exportez un rapport en **JSON** ou **Markdown**, ou ouvrez l'onglet Sauvegardes pour restaurer un fichier précédent.

---

## Référence des règles (`SS001`–`SS007`)

| Règle | Sévérité | Sûreté du fix | Ce qui est détecté | Transformation AST de l'auto-fix |
| :--- | :--- | :--- | :--- | :--- |
| **`SS001`** | Warning | `RequiresApproval` *(ou `Manual` en boucle / flux ambigu)* | Modification de variables `[UdonSynced]` sans vérifier `Networking.IsOwner` ni appeler `Networking.SetOwner`. Les modifications par des non-propriétaires sont écrasées silencieusement sur les autres clients. | Insère `if (!Networking.IsOwner(gameObject)) { Networking.SetOwner(Networking.LocalPlayer, gameObject); }` avant l'écriture (ne pas appliquer si seul le Master ou le porteur doit être propriétaire). |
| **`SS002`** | Warning *(Manual)* / Info *(Any)* | `Safe` *(mode Manual)* / `RequiresApproval` *(Any)* / `Manual` *(boucle / flux ambigu)* | Modification de champs `[UdonSynced]` en mode `BehaviourSyncMode.Manual` (ou `Any` implicite) sans appel à `RequestSerialization()`. | Insère `RequestSerialization();` après les écritures synchronisées et avant les `return` anticipés lorsque l'état a changé. |
| **`SS003`** | Warning | `RequiresApproval` *(ou `Manual` si `OnDeserialization` est en `=>`)* | Déclaration de champs `[UdonSynced]` sans lecture/application dans `OnDeserialization()` (ou via `[FieldChangeCallback]`), laissant les nouveaux arrivants avec des visuels obsolètes. | Génère ou met à jour `OnDeserialization()` en appelant un helper visuel existant ou en créant `ApplySyncedState()`. |
| **`SS004`** | Warning | `RequiresApproval` *(ou `Manual` en flux ambigu)* | Appel à `RequestSerialization()` ou `SendCustomNetworkEvent(...)` dans `Update`, `LateUpdate` ou `FixedUpdate` sans minuterie ni garde de changement de valeur. | Limite les envois réseau avec un intervalle minimum de `0.2s` (`Time.time >= _syncSentryNextSendTime`). |
| **`SS005`** | Error *(tableaux)* / Warning *(chaînes)* | `RequiresApproval` *(ou `Manual` si hérité)* | Utilisation de tableaux ou de `string`/`VRCUrl` `[UdonSynced]` sous `BehaviourSyncMode.Continuous` (limite ~200 B, tableaux non supportés). | Bascule `[UdonBehaviourSyncMode(BehaviourSyncMode.Continuous)]` vers `BehaviourSyncMode.Manual`. |
| **`SS006`** | Error | `Safe` *(méthode interne non publique)* / `Manual` *(absente / `_`)* | `SendCustomNetworkEvent(...)` ciblant une méthode privée, inexistante ou commençant par `_` (ignorée silencieusement par VRChat). | Passe la méthode cible interne non publique en `public`. |
| **`SS007`** | Warning | Correction 1 clic (`Scène`) | Conflit entre `[UdonBehaviourSyncMode]` en C# et `SyncMethod` configuré sur l'`UdonBehaviour` dans la scène/le prefab. | Met à jour `SyncMethod` dans la scène/le prefab (avec prise en charge de Undo) pour correspondre au C#. |

De plus, l'onglet **Scène** estime le budget en octets `[UdonSynced]` par objet (limite `~200 B` en `Continuous`), l'interface prend en charge **6 langues** (`EN`, `ES`, `JA`, `FR`, `KO`, `ZH`), `SyncSentryMonitor` conserve les **5** derniers événements d'ownership/tx/rx et `SyncSentryPreBuildCheck` journalise un résumé non bloquant avant le build.

> **Astuce :** Les scripts portant `[UdonBehaviourSyncMode(BehaviourSyncMode.Continuous)]` ne déclenchent pas `SS002`, car VRChat sérialise automatiquement les variables continues.

---

## Ignorer des avertissements spécifiques

Ajoutez des commentaires C# sur une ligne lorsqu'un comportement est intentionnel (par exemple, un objet réservé au Master qui ne doit pas transférer l'ownership) :

```csharp
// syncsentry-disable-next-line SS001 -- Seul le Master de l'instance peut modifier ce champ
_masterScore++;

_counter++; // syncsentry-disable-line SS002 -- Envoyé par l'appelant groupé

// syncsentry-disable SS003
// ... gestion personnalisée sur plusieurs lignes ...
// syncsentry-restore SS003
```

Vous pouvez indiquer plusieurs identifiants de règles séparés par des espaces ou des virgules (ou `ALL`), suivis d'une raison facultative après `--`.

---

## Moniteur en jeu et modèles synchronisés

Créez n'importe quel prefab dans votre scène via **`GameObject > SyncSentry`** :

- **`SyncSentry Monitor`** (`Runtime/Monitor/SyncSentryMonitor.prefab`) : Affiche le propriétaire de l'objet cible (`[Local]`, `[Master]`), l'heure et la séquence de la dernière synchro, les octets envoyés (dernier / total), les échecs de sérialisation, les congestions `Networking.IsClogged`, la latence de réception (`ms`) et l'historique des 5 derniers événements. Prend en charge un objet cible via `monitoredTarget`.
- **`SyncedButton`** (`Runtime/Templates/SyncedButton.prefab`) : Bouton ON/OFF synchronisé avec compteur d'appuis, état visuel et texte en monde.
- **`SyncedDoor`** (`Runtime/Templates/SyncedDoor.prefab`) : Porte battante animée en douceur avec état ouvert/fermé synchronisé, bascule du collider et alignement instantané pour les late joiners dans `OnDeserialization` / `Start`.
- **`SyncedScoreboard`** (`Runtime/Templates/SyncedScoreboard.prefab`) : Tableau des scores Team A / Team B affichant le dernier marqueur.
- **`SyncedTurnSystem`** (`Runtime/Templates/SyncedTurnSystem.prefab`) : Gestionnaire de tours gérant automatiquement `OnPlayerLeft` pour éviter tout blocage si le joueur actif quitte l'instance.

Tous les modèles fonctionnent de manière identique sur **PC** et **Android / Meta Quest**.

---

## Scène d'exemple (`Example World`)

Dans **Window > Package Manager > SyncSentry > Samples**, cliquez sur **Import** sur **Example World** (`Samples~/ExampleWorld`).
Contenu inclus :
- `ExampleWorld.unity` avec `SyncSentryMonitor` et les 4 modèles synchronisés câblés ensemble.
- `BrokenDemoScripts/` (`DemoSS001`–`DemoSS004`) pour tester la détection, l'aperçu diff et les auto-corrections dans `Tools > SyncSentry`.

---

## Limites de l'analyse statique et tests multijoueurs réels

L'analyse syntaxique Roslyn détecte les bogues structurels tôt, mais **l'analyse statique ne remplace pas les tests multi-clients en conditions réelles**.

### Ce que l'analyse statique SyncSentry ne vérifie *pas*
- **Résolution sémantique inter-assemblages (`MSBuildWorkspace`) :** L'analyse travaille sur les arbres syntaxiques C# (`Assets/`) et l'héritage résolu sans compiler un projet MSBuild externe complet ; les appels dynamiques comme `SetProgramVariable("name", val)` ou les chaînes `SendCustomEvent` via des références `UdonBehaviour` non typées ne sont pas tracés.
- **Surcharges uniquement dans l'Inspector :** Les classes sans `[UdonBehaviourSyncMode(...)]` sont évaluées en mode `Any` ; si l'Inspector d'un prefab ou d'une scène force `None` ou `Continuous`, SyncSentry reste conservateur d'après le code (vérifiable via `SS007` dans l'onglet Scène).
- **Autorisations de gameplay :** SyncSentry détecte l'absence de `SetOwner` (`SS001`), mais vous seul savez si *n'importe quel joueur* peut prendre l'ownership ou uniquement le Master / le porteur / l'arbitre.

### Ce qui doit être testé en multijoueur réel (`Build & Test`)
- **Synchronisation des Late Joiners :** Rejoignez avec le Client 2 après que le Client 1 a manipulé boutons, portes et scores.
- **Conditions de course d'ownership :** Faites interagir 2+ clients simultanément sur le même objet.
- **Congestion réseau et perte de paquets :** Surveillez `Networking.IsClogged`, les échecs de sérialisation et la latence (`ms`) dans `SyncSentryMonitor`.
- **Déconnexion du propriétaire / transfert Master :** Quittez l'instance avec le Client 1 pendant qu'il détient l'ownership ou le tour actif.
- **Builds Android / Quest :** Effectuez toujours un build et test sur casque Quest après la validation PC.

Consultez [Docs/TestingGuide.md](Docs/TestingGuide.md) (en anglais) pour la checklist pas à pas **Build & Test** avec 2–3 clients (la même checklist est traduite en français directement dans l'interface de l'éditeur).

---

## Support et contributions

En cas de problème, de question ou de suggestion :
- Envoyez-moi un message sur Discord : **`.mauwii.`**
- Ou ouvrez directement une [Issue](https://github.com/MauDevVR/SyncSentry/issues) ou une [Pull Request](https://github.com/MauDevVR/SyncSentry/pulls) sur GitHub.

---

## Licence

Licence MIT — Copyright (c) 2026 [MauDevVR](https://github.com/MauDevVR). Voir [LICENSE](LICENSE).
