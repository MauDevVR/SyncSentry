using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

namespace SyncSentry.Samples
{
    [UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
    public class DemoSS001_BrokenOwnership : UdonSharpBehaviour
    {
        [UdonSynced] private int _count;

        public override void Interact()
        {
            _count++;
            RequestSerialization();
            ApplyCount();
        }

        public override void OnDeserialization()
        {
            ApplyCount();
        }

        private void ApplyCount()
        {
            Debug.Log("[DemoSS001] Count = " + _count);
        }
    }
}
