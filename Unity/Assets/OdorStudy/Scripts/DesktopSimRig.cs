using UnityEngine;

namespace OdorStudy
{
    internal sealed class DesktopSimRig
    {
        private const float LookSensitivity = 2f;
        private const float PitchLimit = 80f;

        private readonly Transform head;
        private Quaternion stationRotation;
        private float yaw;
        private float pitch;

        internal DesktopSimRig(Transform head)
        {
            this.head = head;
        }

        internal void PlaceAt(Transform view)
        {
            head.SetPositionAndRotation(view.position, view.rotation);
            stationRotation = view.rotation;
            yaw = 0f;
            pitch = 0f;
        }

        internal void PollLook(bool canLook)
        {
            if (Input.GetKeyDown(KeyCode.Escape))
                ReleaseMouse();
            else if (Input.GetMouseButtonDown(0))
                CaptureMouse();

            if (!canLook || Cursor.lockState != CursorLockMode.Locked)
                return;

            yaw = Mathf.Repeat(yaw + Input.GetAxisRaw("Mouse X") * LookSensitivity + 180f, 360f) - 180f;
            pitch = Mathf.Clamp(pitch - Input.GetAxisRaw("Mouse Y") * LookSensitivity, -PitchLimit, PitchLimit);
            head.rotation = stationRotation * Quaternion.Euler(pitch, yaw, 0f);
        }

        internal static int SelectedRating()
        {
            for (int value = 1; value <= 5; value++)
            {
                if (Input.GetKeyDown((KeyCode)((int)KeyCode.Alpha0 + value)) ||
                    Input.GetKeyDown((KeyCode)((int)KeyCode.Keypad0 + value)))
                    return value;
            }

            return 0;
        }

        internal static void CaptureMouse()
        {
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        internal static void ReleaseMouse()
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }
    }
}
