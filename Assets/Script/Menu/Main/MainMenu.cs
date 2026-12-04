using TMPro;
using UnityEngine;
using UnityEngine.UI;
using YARG.Core.Input;
using YARG.Core.Logging;
using YARG.Integration.RemotePlay;
using YARG.Localization;
using YARG.Menu.MusicLibrary;
using YARG.Menu.Navigation;
using YARG.Menu.Persistent;
using YARG.Menu.Settings;
using YARG.Settings;

namespace YARG.Menu.Main
{
    public class MainMenu : MonoBehaviour
    {
        private static bool _antiPiracyDialogShown;

        [SerializeField]
        private TextMeshProUGUI _versionText;

        private void Start()
        {
            _versionText.text = GlobalVariables.Instance.CurrentVersion;

            // Show the anti-piracy dialog if it hasn't been shown already
            // Also only show it once per game launch
            if (!_antiPiracyDialogShown && SettingsManager.Settings.ShowAntiPiracyDialog)
            {
                DialogManager.Instance.ShowOneTimeMessage(
                    "Menu.Dialog.AntiPiracy",
                    () =>
                    {
                        SettingsManager.Settings.ShowAntiPiracyDialog = false;
                        SettingsManager.SaveSettings();
                    });

                _antiPiracyDialogShown = true;
            }

            if (SettingsMenu.ConsumeOpenOnNextMenuLoad())
            {
                SettingsMenu.Instance.gameObject.SetActive(true);
            }

            AddRemotePlayEntry();
        }

        /// <summary>
        /// Adds the "Remote Play" entry above Credits by cloning that entry, so it matches the
        /// menu's look without a prefab edit.
        /// </summary>
        private void AddRemotePlayEntry()
        {
            NavigatableButton credits = null;
            foreach (var button in GetComponentsInChildren<NavigatableButton>(true))
            {
                if (button.name == "Credits")
                {
                    credits = button;
                    break;
                }
            }

            if (credits == null)
            {
                YargLogger.LogWarning("Main menu: no Credits entry to place Remote Play next to");
                return;
            }

            var entry = Instantiate(credits.gameObject, credits.transform.parent);
            entry.name = "Remote Play";
            entry.transform.SetSiblingIndex(credits.transform.GetSiblingIndex());

            // The clone carries Credits' click handlers: replace them
            foreach (var unityButton in entry.GetComponentsInChildren<Button>(true))
            {
                unityButton.onClick = new Button.ButtonClickedEvent();
            }

            var nav = entry.GetComponent<NavigatableButton>();
            nav.SetOnClickEvent(RemotePlay);

            // LocalizeText already set "Credits" on Awake (and then disabled itself)
            var label = entry.GetComponentInChildren<LocalizeText>(true);
            if (label != null)
            {
                label.GetComponent<TextMeshProUGUI>().text = Localize.Key("Menu.Main.Options.RemotePlay");
            }

            if (credits.NavigationGroup != null)
            {
                credits.NavigationGroup.InsertNavigatableBefore(credits, nav);
            }
        }

        public void RemotePlay()
        {
            RemotePlayDialog.Open();
        }

        private void OnEnable()
        {
            // Set navigation scheme
            Navigator.Instance.PushScheme(new NavigationScheme(new()
            {
                NavigationScheme.Entry.NavigateSelect,
                NavigationScheme.Entry.NavigateUp,
                NavigationScheme.Entry.NavigateDown,
                new NavigationScheme.Entry(MenuAction.Select, "Menu.Main.GoToCurrentlyPlaying", CurrentlyPlaying)
            }, true));
        }

        private void OnDisable()
        {
            Navigator.Instance?.PopScheme();
        }

        public void CurrentlyPlaying()
        {
            MusicLibraryMenu.RequestGoToCurrentlyPlaying(MusicPlayer.NowPlaying);
            QuickPlay();
        }

        public void QuickPlay()
        {
            var menu = MenuManager.Instance.PushMenu(MenuManager.Menu.MusicLibrary, false);

            MusicLibraryMenu.LibraryMode = MusicLibraryMode.QuickPlay;

            menu.gameObject.SetActive(true);
        }

        public void Practice()
        {
            var menu = MenuManager.Instance.PushMenu(MenuManager.Menu.MusicLibrary, false);

            MusicLibraryMenu.LibraryMode = MusicLibraryMode.Practice;

            menu.gameObject.SetActive(true);
        }

        public void Profiles()
        {
            MenuManager.Instance.PushMenu(MenuManager.Menu.ProfileList);
        }

        public void Replays()
        {
            MenuManager.Instance.PushMenu(MenuManager.Menu.History);
        }

        public void Credits()
        {
            MenuManager.Instance.PushMenu(MenuManager.Menu.Credits);
        }

        public void Settings()
        {
            SettingsMenu.Instance.gameObject.SetActive(true);
        }

        public void Exit()
        {
#if UNITY_EDITOR

            UnityEditor.EditorApplication.isPlaying = false;

#else
			Application.Quit();

#endif
        }

        public void OpenDiscord()
        {
            Application.OpenURL("https://discord.gg/sqpu4R552r");
        }

        public void OpenTwitter()
        {
            Application.OpenURL("https://twitter.com/YARGGame");
        }

        public void OpenGithub()
        {
            Application.OpenURL("https://github.com/YARC-Official/YARG");
        }
    }
}
