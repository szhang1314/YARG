using UnityEngine;
using YARG.Core.Input;
using YARG.Localization;
using YARG.Menu.Navigation;
using YARG.Menu.Persistent;
using YARG.Menu.QolKit;

namespace YARG.Menu.ProfileList
{
    /// <summary>
    /// Main menu → Players: the Controls screen, which is the stock Profiles list (controllers, microphones,
    /// their settings). It gets the kit header at runtime in place of its own (the prefab stays stock), reading
    /// "Players" above "Controls" as the hints elsewhere name it ("Players → Controls").
    /// </summary>
    public static class ControlsScreen
    {
        public static void Open()
        {
            var stock = QolStock.ProfileList;
            if (stock != null && stock.GetComponent<ControlsHeader>() == null)
            {
                stock.gameObject.AddComponent<ControlsHeader>().Setup();
            }

            MenuManager.Instance.PushMenu(MenuManager.Menu.ProfileList);
        }

        /// <summary>
        /// Added to the stock Profiles list at runtime: hides its header, adds the kit header, and adds
        /// Yellow/Blue (Add Control / Add Bot, whose buttons were in the hidden header) on top of the stock
        /// scheme (which only has a hidden Back).
        /// </summary>
        private sealed class ControlsHeader : MonoBehaviour
        {
            private bool _pushed;

            public void Setup()
            {
                var stockHeader = transform.Find("GenericHeader");
                if (stockHeader != null) stockHeader.gameObject.SetActive(false);

                var header = QolHeader.Create(transform);
                header.SetTitle(Localize.Key("Menu.ProfileList.Name"), Localize.Key("Menu.Main.Options.Profiles"));
                header.Back = Back;
            }

            // Runs after ProfileListMenu.OnEnable (added later, so later in the component order): this scheme
            // sits on top of the stock one
            private void OnEnable()
            {
                Navigator.Instance.PushScheme(new NavigationScheme(new()
                {
                    new NavigationScheme.Entry(MenuAction.Red, "Menu.Common.Back", Back, hide: true),
                    // The stock header held the Add Control / Add Bot buttons; it is hidden above, so they live here
                    new NavigationScheme.Entry(MenuAction.Yellow, "Menu.ProfileList.AddProfile", AddControl),
                    new NavigationScheme.Entry(MenuAction.Blue, "Menu.ProfileList.AddBot", AddBot),
                }, true));
                _pushed = true;
            }

            private void OnDisable()
            {
                if (_pushed)
                {
                    Navigator.Instance?.PopScheme();
                    _pushed = false;
                }
            }

            private void AddControl()
            {
                if (DialogManager.Instance.IsDialogShowing || !isActiveAndEnabled) return;
                GetComponent<ProfileListMenu>().AddProfile();
            }

            private void AddBot()
            {
                if (DialogManager.Instance.IsDialogShowing || !isActiveAndEnabled) return;
                GetComponent<ProfileListMenu>().AddBotProfile();
            }

            private static void Back()
            {
                if (DialogManager.Instance.IsDialogShowing) return;
                MenuManager.Instance.PopMenu();
            }
        }
    }
}
