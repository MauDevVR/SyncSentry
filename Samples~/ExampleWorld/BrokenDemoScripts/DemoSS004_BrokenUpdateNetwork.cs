using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

namespace SyncSentry.Samples
{
    [UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
    public class DemoSS004_BrokenUpdateNetwork : UdonSharpBehaviour
    {
        [UdonSynced] private float _tick;

        private void Update()
        {
            RequestSerialization();
        }

        public override void Interact()
        {
            VRCPlayerApi local = Networking.LocalPlayer;
            if (local == null || !local.IsValid()) return;
            if (!Networking.IsOwner(gameObject))
            {
                Networking.SetOwner(local, gameObject);
            }

            _tick = Time.time;
            RequestSerialization();
        }

        public override void OnDeserialization()
        {
            Debug.Log("[DemoSS004] Tick = " + _tick);
        }
    }
}
