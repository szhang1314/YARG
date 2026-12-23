using System.Runtime.InteropServices;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.Layouts;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.Utilities;

namespace YARG.Input.Devices
{
    /// <summary>
    /// State of a <see cref="RemoteController"/>: one bit per button. The bit numbers are the
    /// button ids of the Remote Play protocol (tools/remote-play/remote_play/protocol.py):
    /// 0-5 instrument buttons, 16-22 menu buttons.
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 4)]
    public struct RemoteControllerState : IInputStateTypeInfo
    {
        public FourCC format => new('R', 'M', 'P', 'C');

        [InputControl(name = "button1", layout = "Button", bit = 0, displayName = "Button 1 (green key / kick)")]
        [InputControl(name = "button2", layout = "Button", bit = 1, displayName = "Button 2 (red)")]
        [InputControl(name = "button3", layout = "Button", bit = 2, displayName = "Button 3 (yellow)")]
        [InputControl(name = "button4", layout = "Button", bit = 3, displayName = "Button 4 (blue)")]
        [InputControl(name = "button5", layout = "Button", bit = 4, displayName = "Button 5 (orange key / green pad)")]
        [InputControl(name = "button6", layout = "Button", bit = 5, displayName = "Button 6 (star power)")]
        [InputControl(name = "up", layout = "Button", bit = 16, displayName = "Up")]
        [InputControl(name = "down", layout = "Button", bit = 17, displayName = "Down")]
        [InputControl(name = "left", layout = "Button", bit = 18, displayName = "Left")]
        [InputControl(name = "right", layout = "Button", bit = 19, displayName = "Right")]
        [InputControl(name = "confirm", layout = "Button", bit = 20, displayName = "Confirm")]
        [InputControl(name = "back", layout = "Button", bit = 21, displayName = "Back")]
        [InputControl(name = "start", layout = "Button", bit = 22, displayName = "Start")]
        [FieldOffset(0)]
        public uint buttons;
    }

    /// <summary>
    /// A phone or browser playing through Remote Play. Created by
    /// <see cref="YARG.Integration.RemotePlay.RemotePlayController"/> with a stable serial
    /// ("remote-1", ...) per player slot, so saved bindings find it again.
    /// </summary>
#if UNITY_EDITOR
    [UnityEditor.InitializeOnLoad]
#endif
    [InputControlLayout(stateType = typeof(RemoteControllerState), displayName = "Remote Play Controller")]
    public class RemoteController : InputDevice
    {
        public const string INTERFACE_NAME = "YARGRemotePlay";

        /// <summary>Instrument buttons, index = protocol button id 0-5.</summary>
        public ButtonControl[] buttons { get; private set; }

        public ButtonControl up { get; private set; }
        public ButtonControl down { get; private set; }
        public ButtonControl left { get; private set; }
        public ButtonControl right { get; private set; }
        public ButtonControl confirm { get; private set; }
        public ButtonControl back { get; private set; }
        public ButtonControl start { get; private set; }

#if UNITY_EDITOR
        static RemoteController()
        {
            Initialize();
        }
#endif

        [UnityEngine.RuntimeInitializeOnLoadMethod(UnityEngine.RuntimeInitializeLoadType.BeforeSceneLoad)]
        internal static void Initialize()
        {
            InputSystem.RegisterLayout<RemoteController>(
                matches: new InputDeviceMatcher().WithInterface(INTERFACE_NAME));
        }

        protected override void FinishSetup()
        {
            base.FinishSetup();

            buttons = new ButtonControl[6];
            for (int i = 0; i < buttons.Length; i++)
            {
                buttons[i] = GetChildControl<ButtonControl>("button" + (i + 1));
            }

            up = GetChildControl<ButtonControl>("up");
            down = GetChildControl<ButtonControl>("down");
            left = GetChildControl<ButtonControl>("left");
            right = GetChildControl<ButtonControl>("right");
            confirm = GetChildControl<ButtonControl>("confirm");
            back = GetChildControl<ButtonControl>("back");
            start = GetChildControl<ButtonControl>("start");
        }
    }
}
