using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.Udon.Common;

namespace SyncSentry.Runtime
{
    [UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
    public class SyncedTurnSystem : UdonSharpBehaviour
    {
        public Text turnText;
        public SyncSentryMonitor monitor;

        [UdonSynced] private int _currentPlayerId = -1;
        [UdonSynced] private int _turnNumber;
        [UdonSynced] private string _currentPlayerName = "Nadie";

        private void Start()
        {
            ApplyDisplay();
        }

        public override void Interact()
        {
            NextTurn();
        }

        public void NextTurn()
        {
            VRCPlayerApi local = Networking.LocalPlayer;
            if (local == null || !local.IsValid()) return;
            if (!Networking.IsOwner(gameObject))
            {
                Networking.SetOwner(local, gameObject);
            }

            AdvanceTurnInternal();
        }

        public override void OnPlayerLeft(VRCPlayerApi player)
        {
            if (player == null || !Networking.IsOwner(gameObject)) return;
            if (player.playerId == _currentPlayerId)
            {
                AdvanceTurnInternal();
            }
        }

        public override void OnPostSerialization(SerializationResult result)
        {
            if (monitor != null)
            {
                monitor.ReportSerialization(result.byteCount, result.success);
            }
        }

        public override void OnDeserialization()
        {
            ApplyDisplay();
            if (monitor != null)
            {
                monitor.ReportDeserialization();
            }
        }

        private void AdvanceTurnInternal()
        {
            if (!Networking.IsOwner(gameObject)) return;
            int count = VRCPlayerApi.GetPlayerCount();
            if (count <= 0) return;

            VRCPlayerApi[] players = new VRCPlayerApi[count];
            VRCPlayerApi.GetPlayers(players);

            VRCPlayerApi nextGreater = null;
            VRCPlayerApi lowest = null;

            for (int i = 0; i < players.Length; i++)
            {
                VRCPlayerApi p = players[i];
                if (p == null || !p.IsValid()) continue;

                if (lowest == null || p.playerId < lowest.playerId)
                {
                    lowest = p;
                }
                if (p.playerId > _currentPlayerId && (nextGreater == null || p.playerId < nextGreater.playerId))
                {
                    nextGreater = p;
                }
            }

            VRCPlayerApi chosen = nextGreater != null ? nextGreater : lowest;
            if (chosen == null || !chosen.IsValid()) return;

            _currentPlayerId = chosen.playerId;
            _currentPlayerName = chosen.displayName;
            _turnNumber++;
            ApplyDisplay();
            RequestSerialization();
        }

        private void ApplyDisplay()
        {
            if (turnText != null)
            {
                turnText.text =
                    "Turno #" + _turnNumber + "\n" +
                    "Jugador actual: " + _currentPlayerName + " (#" + _currentPlayerId + ")";
            }
        }
    }
}
