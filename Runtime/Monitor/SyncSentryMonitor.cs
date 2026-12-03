using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.Udon.Common;

namespace SyncSentry.Runtime
{
    [UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
    public class SyncSentryMonitor : UdonSharpBehaviour
    {
        private const int MaxHistory = 5;

        [Header("Target & UI")]
        public GameObject monitoredTarget;
        public Text statusText;
        public Image congestionIndicator;

        [Header("Sampling")]
        public float uiRefreshInterval = 0.25f;
        public bool enableHeartbeatProbe = false;
        public float heartbeatInterval = 2.0f;
        public bool showEventHistory = true;

        [UdonSynced] private int _probeSeq;
        [UdonSynced] private double _lastSendServerTime;

        private float _nextUiRefreshTime;
        private float _nextProbeTime;
        private float _lastSyncLocalTime;
        private bool _hasSynced;
        private int _lastBytesSent;
        private int _totalBytesSent;
        private int _serializationFailures;
        private int _cloggedSamples;
        private double _lastLatencySec;

        private string[] _history;
        private int _historyCount;

        private void Start()
        {
            _nextUiRefreshTime = Time.time + uiRefreshInterval;
            _nextProbeTime = Time.time + heartbeatInterval;
            RefreshDisplay();
        }

        private void Update()
        {
            if (Time.time >= _nextUiRefreshTime)
            {
                _nextUiRefreshTime = Time.time + uiRefreshInterval;
                if (Networking.IsClogged)
                {
                    _cloggedSamples++;
                }
                RefreshDisplay();
            }

            if (enableHeartbeatProbe && Networking.IsOwner(gameObject) && Time.time >= _nextProbeTime)
            {
                _nextProbeTime = Time.time + heartbeatInterval;
                SendProbeSync();
            }
        }

        public override void Interact()
        {
            SendProbeSync();
        }

        public void SendProbeSync()
        {
            VRCPlayerApi local = Networking.LocalPlayer;
            if (local == null || !local.IsValid()) return;
            if (!Networking.IsOwner(gameObject))
            {
                Networking.SetOwner(local, gameObject);
            }

            _probeSeq++;
            _lastSendServerTime = Networking.GetServerTimeInSeconds();
            RequestSerialization();
            RefreshDisplay();
        }

        public void ReportSerialization(int byteCount, bool success)
        {
            _lastSyncLocalTime = Time.time;
            _hasSynced = true;
            _lastBytesSent = byteCount;
            if (success)
            {
                _totalBytesSent += byteCount;
                RecordEvent("Tx " + byteCount + "B");
            }
            else
            {
                _serializationFailures++;
                RecordEvent("Tx FAIL");
            }
            RefreshDisplay();
        }

        public void ReportDeserialization()
        {
            _lastSyncLocalTime = Time.time;
            _hasSynced = true;
            RecordEvent("Target Rx");
            RefreshDisplay();
        }

        public override void OnPostSerialization(SerializationResult result)
        {
            ReportSerialization(result.byteCount, result.success);
        }

        public override void OnDeserialization(DeserializationResult result)
        {
            _lastSyncLocalTime = Time.time;
            _hasSynced = true;
            _lastLatencySec = result.receiveTime - result.sendTime;
            RecordEvent("Rx " + (_lastLatencySec * 1000.0).ToString("F0") + "ms");
            if (_probeSeq < 0 && _lastSendServerTime < 0)
            {
                RefreshDisplay();
                return;
            }
            RefreshDisplay();
        }

        public override void OnOwnershipTransferred(VRCPlayerApi player)
        {
            string playerName = (player != null && player.IsValid()) ? player.displayName : "?";
            RecordEvent("Owner -> " + playerName);
            RefreshDisplay();
        }

        private void RecordEvent(string entry)
        {
            if (_history == null)
            {
                _history = new string[MaxHistory];
            }

            int totalSec = Mathf.FloorToInt(Time.time);
            int mins = totalSec / 60;
            int secs = totalSec % 60;
            string stamp = "[" + (mins < 10 ? "0" + mins : mins.ToString()) + ":" + (secs < 10 ? "0" + secs : secs.ToString()) + "] " + entry;

            int limit = _historyCount < MaxHistory ? _historyCount : MaxHistory - 1;
            for (int i = limit; i > 0; i--)
            {
                _history[i] = _history[i - 1];
            }
            _history[0] = stamp;
            if (_historyCount < MaxHistory)
            {
                _historyCount++;
            }
        }

        public void RefreshDisplay()
        {
            GameObject target = monitoredTarget != null ? monitoredTarget : gameObject;
            VRCPlayerApi owner = Networking.GetOwner(target);
            string ownerLabel = "N/A";
            if (owner != null && owner.IsValid())
            {
                ownerLabel = owner.displayName + " (#" + owner.playerId + ")";
                if (owner.isLocal) ownerLabel += " [Local]";
                if (owner.isMaster) ownerLabel += " [Master]";
            }

            string sinceLast = _hasSynced
                ? (Time.time - _lastSyncLocalTime).ToString("F2") + "s"
                : "Nunca";

            bool clogged = Networking.IsClogged;
            string congestionLabel = clogged ? "CONGESTIONADO" : "Normal";

            if (congestionIndicator != null)
            {
                congestionIndicator.color = clogged ? new Color(0.92f, 0.25f, 0.25f, 1f) : new Color(0.25f, 0.85f, 0.4f, 1f);
            }

            if (statusText != null)
            {
                string historyBlock = string.Empty;
                if (showEventHistory)
                {
                    historyBlock = "\nHistorial:";
                    if (_historyCount == 0 || _history == null)
                    {
                        historyBlock += "\n  (sin eventos)";
                    }
                    else
                    {
                        for (int i = 0; i < _historyCount; i++)
                        {
                            historyBlock += "\n  " + _history[i];
                        }
                    }
                }

                statusText.text =
                    "SyncSentry Monitor (" + target.name + ")\n" +
                    "Dueno: " + ownerLabel + "\n" +
                    "Ultima sync: " + sinceLast + " (seq #" + _probeSeq + ")\n" +
                    "Bytes enviados: " + _lastBytesSent + " B (total " + _totalBytesSent + " B)\n" +
                    "Fallos serializacion: " + _serializationFailures + "\n" +
                    "Red: " + congestionLabel + " (eventos: " + _cloggedSamples + ")\n" +
                    "Latencia rx: " + (_lastLatencySec * 1000.0).ToString("F0") + " ms" +
                    historyBlock;
            }
        }
    }
}
