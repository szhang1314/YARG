using YARG.Core;
using YARG.Core.Input;
using YARG.Input.Devices;

namespace YARG.Input
{
    public partial class BindingCollection
    {
        public bool SetDefaultBindings(RemoteController remote)
        {
            return IsMenu ? SetDefaultMenuBindings(remote) : SetDefaultGameplayBindings(remote);
        }

        private bool SetDefaultGameplayBindings(RemoteController remote)
        {
            switch (Mode)
            {
                // Five-lane keys: a ProKeys-mode profile whose instrument is not Pro Keys
                // plays on the strumless FiveLaneKeys engine.
                case GameMode.ProKeys:
                    AddBinding(ProKeysAction.GreenKey, remote.buttons[0]);
                    AddBinding(ProKeysAction.RedKey, remote.buttons[1]);
                    AddBinding(ProKeysAction.YellowKey, remote.buttons[2]);
                    AddBinding(ProKeysAction.BlueKey, remote.buttons[3]);
                    AddBinding(ProKeysAction.OrangeKey, remote.buttons[4]);
                    AddBinding(ProKeysAction.StarPower, remote.buttons[5]);
                    return true;

                case GameMode.FourLaneDrums:
                    AddBinding(DrumsAction.Kick, remote.buttons[0]);
                    AddBinding(DrumsAction.RedDrum, remote.buttons[1]);
                    AddBinding(DrumsAction.YellowDrum, remote.buttons[2]);
                    AddBinding(DrumsAction.BlueDrum, remote.buttons[3]);
                    AddBinding(DrumsAction.GreenDrum, remote.buttons[4]);
                    return true;

                default:
                    return false;
            }
        }

        private bool SetDefaultMenuBindings(RemoteController remote)
        {
            if (!IsMenu)
                return false;

            AddBinding(MenuAction.Up, remote.up);
            AddBinding(MenuAction.Down, remote.down);
            AddBinding(MenuAction.Left, remote.left);
            AddBinding(MenuAction.Right, remote.right);
            AddBinding(MenuAction.Green, remote.confirm);
            AddBinding(MenuAction.Red, remote.back);
            AddBinding(MenuAction.Start, remote.start);

            return true;
        }
    }
}
