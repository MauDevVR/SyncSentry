using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

namespace SyncSentry.Samples
{
    [UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
    public class DemoSS002_BrokenSerialization : UdonSharpBehaviour
    {
        [UdonSynced] private bool _active;

        public override void Interact()
        {
            VRCPlayerApi local = Networking.LocalPlayer;
            if (local == null || !local.IsValid()) return;
            if (!Networking.IsOwner(gameObject))
            {
                Networking.SetOwner(local, gameObject);
            }

            _active = !_active;
            ApplyActive();
        }

        public override void OnDeserialization()
        {
            ApplyActive();
        }

        private void ApplyActive()
        {
            Debug.Log("[DemoSS002] Active = " + _active);
        }
    }
}
