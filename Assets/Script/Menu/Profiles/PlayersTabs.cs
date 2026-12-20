using System.Collections.Generic;
using UnityEngine;
using YARG.Core.Input;
using YARG.Localization;
using YARG.Menu.Navigation;
using YARG.Menu.Persistent;
using YARG.Menu.ProfileList;
using YARG.Menu.QolKit;
using YARG.Profiles;

namespace YARG.Menu.Profiles
{
    /// <summary>
    /// The Players screen (main menu → Players): one header, "Players", with two tabs. Profiles is the QoL
    /// <see cref="ProfilesMenu"/> (the people); Controls is the stock Profiles list (controllers, microphones,
    /// their settings), which gets the same kit header at runtime in place of its own (the prefab stays stock).
    /// The tabs are two menus: switching swaps the top of the menu stack, so Back from either tab returns to the
    /// main menu.
    /// </summary>
    public static class PlayersTabs
    {
        public const string PROFILES = "profiles";
        public const string CONTROLS = "controls";

        public static string Title => Localize.Key("Menu.Players.Title");

        public static IReadOnlyList<QolTab> Tabs => new[]
        {
            new QolTab(PROFILES, Localize.Key("Menu.Players.Profiles")),
            new QolTab(CONTROLS, Localize.Key("Menu.Players.Controls")),
        };

        /// <summary>Main menu → Players: the Profiles tab, or Controls when profiles aren't available.</summary>
        public static void Open()
        {
            if (!ProfileStore.IsReady)
            {
                ShowControls(false);
                return;
            }

            if (!ProfilesMenu.Open()) ShowControls(false);
        }

        /// <param name="fromTab">Replace the current tab instead of opening on top.</param>
        public static void ShowControls(bool fromTab)
        {
            var stock = QolStock.ProfileList;
            if (stock == null) return;

            if (stock.GetComponent<ControlsHeader>() == null)
            {
                stock.gameObject.AddComponent<ControlsHeader>().Setup();
            }

            if (fromTab) MenuManager.Instance.SwapTopMenu(MenuManager.Menu.ProfileList);
            else MenuManager.Instance.PushMenu(MenuManager.Menu.ProfileList);
        }

        public static void ShowProfiles()
        {
            ProfilesMenu.Open(true);
        }

        /// <summary>
        /// Added to the stock Profiles list at runtime: hides its header, adds the kit header with the Players
        /// tabs, and adds Left/Right (switch tab) plus Yellow/Blue (Add Control / Add Bot, whose buttons were in the
        /// hidden header) on top of the stock scheme (which only has a hidden Back).
        /// </summary>
        private sealed class ControlsHeader : MonoBehaviour
        {
            private QolHeader _header;
            private bool _pushed;

            public void Setup()
            {
                var stockHeader = transform.Find("GenericHeader");
                if (stockHeader != null) stockHeader.gameObject.SetActive(false);

                _header = QolHeader.Create(transform);
                _header.SetTitle(Title, Localize.Key("Menu.Players.ControlsSubtitle"));
                _header.SetTabs(Tabs, CONTROLS);
                _header.Back = Back;
                _header.TabChanged += id =>
                {
                    if (id == PROFILES && isActiveAndEnabled) Switch();
                };
            }

            // Runs after ProfileListMenu.OnEnable (added later, so later in the component order): this scheme
            // sits on top of the stock one
            private void OnEnable()
            {
                _header?.ShowTab(CONTROLS);

                Navigator.Instance.PushScheme(new NavigationScheme(new()
                {
                    new NavigationScheme.Entry(MenuAction.Red, "Menu.Common.Back", Back, hide: true),
                    new NavigationScheme.Entry(MenuAction.Left, "Menu.Common.PreviousTab", Switch),
                    new NavigationScheme.Entry(MenuAction.Right, "Menu.Common.NextTab", Switch),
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

            private void Switch()
            {
                if (DialogManager.Instance.IsDialogShowing || !isActiveAndEnabled) return;

                if (ProfileStore.IsReady)
                {
                    ShowProfiles();
                }
                else
                {
                    _header.ShowTab(CONTROLS);
                    ToastManager.ToastError(Localize.Key("Menu.Profiles.NotReady"));
                }
            }
        }
    }
}
