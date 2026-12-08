using UnityEngine;
using UnityEngine.XR;
using InputSystem = UnityEngine.InputSystem.InputSystem;
using InputUsages = UnityEngine.InputSystem.CommonUsages;
using ViveController = OdorStudy.FocusVisionControllerProfile.FocusVisionController;

namespace OdorStudy
{
    internal sealed class HeadsetRatingInput
    {
        private readonly Controller left = new Controller(XRNode.LeftHand);
        private readonly Controller right = new Controller(XRNode.RightHand);

        internal void Reset()
        {
            left.Reset();
            right.Reset();
        }

        internal void Poll(out int direction, out bool confirm)
        {
            left.Poll(out int leftDirection, out bool leftConfirm);
            right.Poll(out int rightDirection, out bool rightConfirm);
            if (leftDirection != 0 && rightDirection == -leftDirection)
                direction = 0;
            else
                direction = leftDirection != 0 ? leftDirection : rightDirection;
            confirm = leftConfirm || rightConfirm;
        }

        private sealed class Controller
        {
            private const float StickNeutral = 0.25f;
            private const float StickPress = 0.65f;
            private const float TriggerReleased = 0.20f;
            private const float TriggerPressed = 0.80f;

            private readonly XRNode hand;
            private InputDevice device;
            private ViveController viveDevice;
            private bool stickReady;
            private bool triggerReady;

            internal Controller(XRNode hand)
            {
                this.hand = hand;
            }

            internal void Reset()
            {
                stickReady = false;
                triggerReady = false;
            }

            internal void Poll(out int direction, out bool confirm)
            {
                direction = 0;
                confirm = false;

                // The custom VIVE profile publishes controls through the Input System.
                var currentVive = InputSystem.GetDevice<ViveController>(
                    hand == XRNode.LeftHand ? InputUsages.LeftHand : InputUsages.RightHand);
                if (currentVive != null && !currentVive.enabled)
                    currentVive = null;
                if (viveDevice != currentVive)
                {
                    viveDevice = currentVive;
                    Reset();
                    if (viveDevice != null)
                        Debug.Log($"VIVE rating input {hand}: {viveDevice.description.product}");
                }

                bool hasStick, hasButton, hasAxis, pressed;
                Vector2 stick;
                float trigger;
                if (viveDevice != null)
                {
                    hasStick = hasButton = hasAxis = true;
                    stick = viveDevice.thumbstick.ReadValue();
                    pressed = viveDevice.triggerPressed.isPressed;
                    trigger = viveDevice.trigger.ReadValue();
                }
                else
                {
                    if (!device.isValid)
                    {
                        Reset();
                        device = InputDevices.GetDeviceAtXRNode(hand);
                    }
                    if (!device.isValid)
                        return;

                    hasStick = device.TryGetFeatureValue(CommonUsages.primary2DAxis, out stick);
                    hasButton = device.TryGetFeatureValue(CommonUsages.triggerButton, out pressed);
                    hasAxis = device.TryGetFeatureValue(CommonUsages.trigger, out trigger);
                }

                if (hasStick)
                {
                    if (stick.sqrMagnitude <= StickNeutral * StickNeutral)
                        stickReady = true;
                    else if (stickReady && Mathf.Abs(stick.x) >= StickPress && Mathf.Abs(stick.x) >= Mathf.Abs(stick.y))
                    {
                        direction = stick.x < 0f ? -1 : 1;
                        stickReady = false;
                    }
                }
                else
                {
                    stickReady = false;
                }

                if (!hasButton && !hasAxis)
                    triggerReady = false;
                else if (!pressed && (!hasAxis || trigger <= TriggerReleased))
                    triggerReady = true;
                else if (triggerReady && (pressed || (hasAxis && trigger >= TriggerPressed)))
                {
                    confirm = true;
                    triggerReady = false;
                }
            }
        }
    }
}
