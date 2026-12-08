using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.Layouts;
using UnityEngine.InputSystem.XR;
using UnityEngine.Scripting;
using UnityEngine.XR;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features;
using InputSystem = UnityEngine.InputSystem.InputSystem;

#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.XR.OpenXR.Features;
#endif

namespace OdorStudy
{
#if UNITY_EDITOR
    [OpenXRFeature(
        UiName = "VIVE Focus Controller",
        BuildTargetGroups = new[] { BuildTargetGroup.Standalone },
        Company = "Odor Study",
        Desc = "Provides thumbstick and trigger input using Focus 3 or Cosmos bindings over VIVE PC streaming.",
        DocumentationLink = "https://registry.khronos.org/OpenXR/specs/1.1/html/xrspec.html",
        OpenxrExtensionStrings = FocusExtension + " " + CosmosExtension,
        Version = "1.0.0",
        Category = FeatureCategory.Interaction,
        FeatureId = "org.odor-study.openxr.focus-controller")]
#endif
    public sealed class FocusVisionControllerProfile : OpenXRInteractionFeature
    {
        private const string FocusExtension = "XR_HTC_vive_focus3_controller_interaction";
        private const string CosmosExtension = "XR_HTC_vive_cosmos_controller_interaction";
        private const string FocusProfile = "/interaction_profiles/htc/vive_focus3_controller";
        private const string CosmosProfile = "/interaction_profiles/htc/vive_cosmos_controller";
        private const string DeviceLabel = "Odor Study VIVE Controller";
        private const string CosmosLabel = "Odor Study VIVE Cosmos";
        private const string FocusLabel = "Odor Study VIVE Focus";
        private const InputDeviceCharacteristics HandController = InputDeviceCharacteristics.HeldInHand |
            InputDeviceCharacteristics.TrackedDevice | InputDeviceCharacteristics.Controller;

        [Preserve, InputControlLayout(displayName = DeviceLabel, commonUsages = new[] { "LeftHand", "RightHand" })]
        public sealed class FocusVisionController : XRController
        {
            [Preserve, InputControl(usage = "Primary2DAxis", aliases = new[] { "primary2DAxis", "joystick" })]
            public Vector2Control thumbstick { get; private set; }

            [Preserve, InputControl(usage = "Trigger", alias = "triggerAxis")]
            public AxisControl trigger { get; private set; }

            [Preserve, InputControl(usage = "TriggerButton", alias = "triggerButton")]
            public ButtonControl triggerPressed { get; private set; }

            protected override void FinishSetup()
            {
                base.FinishSetup();
                thumbstick = GetChildControl<Vector2Control>(nameof(thumbstick));
                trigger = GetChildControl<AxisControl>(nameof(trigger));
                triggerPressed = GetChildControl<ButtonControl>(nameof(triggerPressed));
                Debug.Log("VIVE rating controls initialized: " + description.product);
            }
        }

        protected override string GetDeviceLayoutName() => nameof(FocusVisionController);

        protected override void RegisterDeviceLayout()
        {
            InputSystem.RegisterLayout<FocusVisionController>(
                matches: new InputDeviceMatcher()
                    .WithInterface(XRUtilities.InterfaceMatchAnyVersion)
                    .WithProduct("^Odor Study VIVE (Cosmos|Focus)$"));
        }

        protected override void UnregisterDeviceLayout()
        {
            InputSystem.RemoveLayout(nameof(FocusVisionController));
        }

        protected override void RegisterActionMapsWithRuntime()
        {
            bool cosmos = OpenXRRuntime.IsExtensionEnabled(CosmosExtension);
            bool focus = OpenXRRuntime.IsExtensionEnabled(FocusExtension);
            // VIVE Business Streaming may expose a Focus Vision controller using the Cosmos profile.
            if (cosmos)
                RegisterController(CosmosProfile, "odor_vive_cosmos", CosmosLabel);
            if (focus)
                RegisterController(FocusProfile, "odor_vive_focus", FocusLabel);
            if (!cosmos && !focus)
                Debug.LogWarning("The OpenXR runtime did not enable a VIVE Cosmos or Focus controller extension.");
        }

        private void RegisterController(string profile, string name, string localizedName)
        {
            AddActionMap(new ActionMapConfig
            {
                name = name,
                localizedName = localizedName,
                desiredInteractionProfile = profile,
                manufacturer = "HTC",
                serialNumber = string.Empty,
                deviceInfos = new List<DeviceConfig>
                {
                    new DeviceConfig { userPath = UserPaths.leftHand, characteristics = HandController | InputDeviceCharacteristics.Left },
                    new DeviceConfig { userPath = UserPaths.rightHand, characteristics = HandController | InputDeviceCharacteristics.Right }
                },
                actions = new List<ActionConfig>
                {
                    BoundAction(profile, "thumbstick", "Thumbstick", ActionType.Axis2D, "Primary2DAxis", "/input/thumbstick"),
                    BoundAction(profile, "trigger", "Trigger", ActionType.Axis1D, "Trigger", "/input/trigger/value"),
                    BoundAction(profile, "triggerPressed", "Trigger Pressed", ActionType.Binary, "TriggerButton", "/input/trigger/click"),
                    BoundAction(profile, "devicePose", "Grip Pose", ActionType.Pose, "Device", "/input/grip/pose")
                }
            });
        }

        private static ActionConfig BoundAction(string profile, string name, string label, ActionType type, string usage, string path)
        {
            return new ActionConfig
            {
                name = name,
                localizedName = label,
                type = type,
                usages = new List<string> { usage },
                bindings = new List<ActionBinding>
                {
                    new ActionBinding { interactionPath = path, interactionProfileName = profile }
                }
            };
        }
    }
}
