using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon.Common;

namespace SyncSentry.Runtime
{
    [UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
    public class SyncedDoor : UdonSharpBehaviour
    {
        public Transform doorPivot;
        public Vector3 closedLocalEuler = Vector3.zero;
        public Vector3 openLocalEuler = new Vector3(0f, 90f, 0f);
        public float smoothSpeed = 8f;
        public Collider blockingCollider;
        public SyncSentryMonitor monitor;

        [UdonSynced] private bool _isOpen;

        private Quaternion _targetRotation;

        private void Start()
        {
            ApplyState(true);
        }

        private void Update()
        {
            if (doorPivot != null)
            {
                doorPivot.localRotation = Quaternion.Slerp(doorPivot.localRotation, _targetRotation, Time.deltaTime * smoothSpeed);
            }
        }

        public override void Interact()
        {
            ToggleDoor();
        }

        public void ToggleDoor()
        {
            VRCPlayerApi local = Networking.LocalPlayer;
            if (local == null || !local.IsValid()) return;
            if (!Networking.IsOwner(gameObject))
            {
                Networking.SetOwner(local, gameObject);
            }

            _isOpen = !_isOpen;
            ApplyState(false);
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
            ApplyState(true);
            if (monitor != null)
            {
                monitor.ReportDeserialization();
            }
        }

        private void ApplyState(bool snap)
        {
            _targetRotation = Quaternion.Euler(_isOpen ? openLocalEuler : closedLocalEuler);
            if (snap && doorPivot != null)
            {
                doorPivot.localRotation = _targetRotation;
            }
            if (blockingCollider != null)
            {
                blockingCollider.enabled = !_isOpen;
            }
        }
    }
}
