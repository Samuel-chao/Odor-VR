using UnityEngine;
using UnityEngine.XR;

namespace OdorStudy
{
    internal sealed class HeadsetPreviewRig
    {
        internal const string PackageMarker = "HeadsetPreview.txt";

        private readonly Transform cameraHead;
        private readonly Transform stationOrigin;
        private InputDevice device;
        private bool calibrated;
        private Vector3 seatedPosition;
        private Quaternion seatedYawInverse = Quaternion.identity;

        internal HeadsetPreviewRig(Transform cameraHead)
        {
            this.cameraHead = cameraHead;
            stationOrigin = new GameObject("Headset Station Origin").transform;
            stationOrigin.SetPositionAndRotation(cameraHead.position, cameraHead.rotation);
            cameraHead.SetParent(stationOrigin, false);
            cameraHead.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        }

        internal string HeadsetName =>
            string.IsNullOrWhiteSpace(device.name) ? "OpenXR head-mounted display" : device.name;

        internal void PlaceAt(Transform view)
        {
            stationOrigin.SetPositionAndRotation(view.position, view.rotation);
        }

        internal bool UpdatePose()
        {
            if (!XRSettings.isDeviceActive)
                return false;

            if (!device.isValid)
            {
                device = InputDevices.GetDeviceAtXRNode(XRNode.Head);
                if (!device.isValid)
                    device = InputDevices.GetDeviceAtXRNode(XRNode.CenterEye);
            }

            if (!device.isValid || (device.characteristics & InputDeviceCharacteristics.HeadMounted) == 0 ||
                !device.TryGetFeatureValue(CommonUsages.isTracked, out bool tracked) || !tracked)
                return false;

            if (!device.TryGetFeatureValue(CommonUsages.centerEyePosition, out Vector3 position) ||
                !device.TryGetFeatureValue(CommonUsages.centerEyeRotation, out Quaternion rotation))
            {
                if (!device.TryGetFeatureValue(CommonUsages.devicePosition, out position) ||
                    !device.TryGetFeatureValue(CommonUsages.deviceRotation, out rotation))
                    return false;
            }

            if (!calibrated)
            {
                // Align the first tracked seated pose to the authored viewpoint without flattening pitch or roll.
                seatedPosition = position;
                Vector3 horizontal = Vector3.ProjectOnPlane(rotation * Vector3.forward, Vector3.up);
                if (horizontal.sqrMagnitude > 0.0001f)
                    seatedYawInverse = Quaternion.Inverse(Quaternion.LookRotation(horizontal, Vector3.up));
                calibrated = true;
            }

            cameraHead.SetLocalPositionAndRotation(
                seatedYawInverse * (position - seatedPosition), seatedYawInverse * rotation);
            return true;
        }
    }
}
