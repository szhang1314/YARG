using System.Linq;
using TMPro;
using UnityEngine;
using YARG.Core.Input;
using YARG.Core.Logging;
using YARG.Integration.RemotePlay;
using YARG.Localization;
using YARG.Menu.Downloads;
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

            // QoL main menu: Quickplay, Practice (hub), Players (Profiles | Controls), Add Songs, History,
            // Settings, Exit. The stock Practice and Profiles buttons call Practice()/Profiles() below, which now
            // open the Practice hub and the Players screen; Add Songs is a clone placed after Players.
            AddClonedEntry("Practice", "Profiles", "Add Songs", "Menu.Main.DownloadSongs", DownloadSongs);
            // Remote Play (phones as Keys/Drums controllers) right after Add Songs
            AddClonedEntry("Practice", "Add Songs", "Remote Play", "Menu.Main.Options.RemotePlay", RemotePlay);

            // After the cloned entry exists: drop Credits, make the list scroll, fit labels left of the socials
            MainMenuLayout.Apply(this);
        }

        /// <summary>
        /// Adds an entry by cloning the <paramref name="template"/> button at runtime and placing it after the
        /// <paramref name="after"/> button, so the menu prefab doesn't have to change.
        /// </summary>
        private NavigatableButton AddClonedEntry(string template, string after, string name, string localizationKey,
            UnityEngine.Events.UnityAction action)
        {
            var buttons = GetComponentsInChildren<NavigatableButton>(true);
            var source = buttons.FirstOrDefault(b => b.gameObject.name == template);
            var anchor = buttons.FirstOrDefault(b => b.gameObject.name == after);
            if (source == null || anchor == null)
            {
                YargLogger.LogWarning($"Main menu has no {template}/{after} entry; the {name} entry was not added.");
                return null;
            }

            var entry = Instantiate(source.gameObject, anchor.transform.parent);
            entry.name = name;
            entry.transform.SetSiblingIndex(anchor.transform.GetSiblingIndex() + 1);

            // A "new" badge copied from the template would be wrong here
            foreach (var badge in entry.GetComponentsInChildren<Badge>(true))
            {
                if (badge.gameObject != entry)
                {
                    Destroy(badge.gameObject);
                }
            }

            // LocalizeText already ran its Awake on the clone (setting the template's text), so set it directly
            foreach (var text in entry.GetComponentsInChildren<TextMeshProUGUI>(true))
            {
                if (text.GetComponent<LocalizeText>() != null)
                {
                    text.text = Localize.Key(localizationKey);
                }
            }

            var button = entry.GetComponent<NavigatableButton>();
            button.ReplaceOnClickEvent(action);

            if (anchor.NavigationGroup != null)
            {
                anchor.NavigationGroup.InsertNavigatableAfter(anchor, button);
            }

            return button;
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

        /// <summary>QoL: the Practice hub (Song Practice, Pitch Practice, Improvement).</summary>
        public void Practice()
        {
            PracticeHubMenu.Open();
        }

        public void RemotePlay()
        {
            RemotePlayDialog.Open();
        }

        public void DownloadSongs()
        {
            ChartDownloadMenu.Open(ChartDownloadMenu.RefreshLibraryWithLoadingScreen);
        }

        /// <summary>QoL: the Players screen (Profiles | Controls tabs; Controls is the stock profile list).</summary>
        public void Profiles()
        {
            YARG.Menu.Profiles.PlayersTabs.Open();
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
