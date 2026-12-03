using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

namespace SyncSentry.Samples
{
    [UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
    public class DemoSS003_BrokenDeserialization : UdonSharpBehaviour
    {
        [UdonSynced] private int _level;

        public override void Interact()
        {
            VRCPlayerApi local = Networking.LocalPlayer;
            if (local == null || !local.IsValid()) return;
            if (!Networking.IsOwner(gameObject))
            {
                Networking.SetOwner(local, gameObject);
            }

            _level++;
            RequestSerialization();
            Debug.Log("[DemoSS003] Level = " + _level);
        }
    }
}
