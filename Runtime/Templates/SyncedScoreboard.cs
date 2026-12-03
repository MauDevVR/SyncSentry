using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.Udon.Common;

namespace SyncSentry.Runtime
{
    [UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
    public class SyncedScoreboard : UdonSharpBehaviour
    {
        public Text scoreText;
        public SyncSentryMonitor monitor;

        [UdonSynced] private int _teamAScore;
        [UdonSynced] private int _teamBScore;
        [UdonSynced] private string _lastScorer = "-";

        private void Start()
        {
            ApplyState();
        }

        public override void Interact()
        {
            AddTeamA();
        }

        public void AddTeamA()
        {
            VRCPlayerApi local = Networking.LocalPlayer;
            if (local == null || !local.IsValid()) return;
            if (!Networking.IsOwner(gameObject))
            {
                Networking.SetOwner(local, gameObject);
            }

            _teamAScore++;
            _lastScorer = local.displayName;
            ApplyState();
            RequestSerialization();
        }

        public void AddTeamB()
        {
            VRCPlayerApi local = Networking.LocalPlayer;
            if (local == null || !local.IsValid()) return;
            if (!Networking.IsOwner(gameObject))
            {
                Networking.SetOwner(local, gameObject);
            }

            _teamBScore++;
            _lastScorer = local.displayName;
            ApplyState();
            RequestSerialization();
        }

        public void ResetScores()
        {
            VRCPlayerApi local = Networking.LocalPlayer;
            if (local == null || !local.IsValid()) return;
            if (!Networking.IsOwner(gameObject))
            {
                Networking.SetOwner(local, gameObject);
            }

            _teamAScore = 0;
            _teamBScore = 0;
            _lastScorer = "-";
            ApplyState();
            RequestSerialization();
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
            ApplyState();
            if (monitor != null)
            {
                monitor.ReportDeserialization();
            }
        }

        private void ApplyState()
        {
            if (scoreText != null)
            {
                scoreText.text =
                    "Marcador\n" +
                    "Equipo A: " + _teamAScore + "  |  Equipo B: " + _teamBScore + "\n" +
                    "Ultimo punto: " + _lastScorer;
            }
        }
    }
}
