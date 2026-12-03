using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.Udon.Common;

namespace SyncSentry.Runtime
{
    [UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
    public class SyncedButton : UdonSharpBehaviour
    {
        public GameObject onVisual;
        public GameObject offVisual;
        public Text statusText;
        public SyncSentryMonitor monitor;

        [UdonSynced] private bool _isOn;
        [UdonSynced] private int _pressCount;

        private void Start()
        {
            ApplyVisuals();
        }

        public override void Interact()
        {
            Toggle();
        }

        public void Toggle()
        {
            VRCPlayerApi local = Networking.LocalPlayer;
            if (local == null || !local.IsValid()) return;
            if (!Networking.IsOwner(gameObject))
            {
                Networking.SetOwner(local, gameObject);
            }

            _isOn = !_isOn;
            _pressCount++;
            ApplyVisuals();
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
            ApplyVisuals();
            if (monitor != null)
            {
                monitor.ReportDeserialization();
            }
        }

        private void ApplyVisuals()
        {
            if (onVisual != null) onVisual.SetActive(_isOn);
            if (offVisual != null) offVisual.SetActive(!_isOn);
            if (statusText != null)
            {
                statusText.text = (_isOn ? "ON" : "OFF") + " (" + _pressCount + ")";
            }
        }
    }
}
