using System.Linq;
using TMPro;
using UnityEngine;
using YARG.Core.Input;
using YARG.Core.Logging;
using YARG.Localization;
using YARG.Menu.PitchPractice;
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

            AddPitchPracticeEntry();
        }

        /// <summary>
        /// Adds a "Pitch Practice" entry under "Practice" by cloning that button at runtime,
        /// so the menu prefab doesn't have to change.
        /// </summary>
        private void AddPitchPracticeEntry()
        {
            var practice = GetComponentsInChildren<NavigatableButton>(true)
                .FirstOrDefault(b => b.gameObject.name == "Practice");
            if (practice == null)
            {
                YargLogger.LogWarning("Main menu has no Practice entry; the Pitch Practice entry was not added.");
                return;
            }

            var entry = Instantiate(practice.gameObject, practice.transform.parent);
            entry.name = "Pitch Practice";
            entry.transform.SetSiblingIndex(practice.transform.GetSiblingIndex() + 1);

            // A "new" badge copied from Practice would be wrong here
            foreach (var badge in entry.GetComponentsInChildren<Badge>(true))
            {
                if (badge.gameObject != entry)
                {
                    Destroy(badge.gameObject);
                }
            }

            // LocalizeText already ran its Awake on the clone (setting "Practice"), so set the text directly
            foreach (var text in entry.GetComponentsInChildren<TextMeshProUGUI>(true))
            {
                if (text.GetComponent<LocalizeText>() != null)
                {
                    text.text = Localize.Key("Menu.Main.Options.PitchPractice");
                }
            }

            var button = entry.GetComponent<NavigatableButton>();
            button.ReplaceOnClickEvent(PitchPractice);

            if (practice.NavigationGroup != null)
            {
                practice.NavigationGroup.InsertNavigatableAfter(practice, button);
            }
        }

        public void PitchPractice()
        {
            PitchPracticeMenu.Open();
        }

        private void OnEnable()
        {
            // Set navigation scheme
            Navigator.Instance.PushScheme(new NavigationScheme(new()
            {
                NavigationScheme.Entry.NavigateSelect,
                NavigationScheme.Entry.NavigateUp,
                NavigationScheme.Entry.NavigateDown,
                new NavigationScheme.Entry(MenuAction.Select, "Menu.Main.GoToCurrentlyPlaying", CurrentlyPlaying),
                new NavigationScheme.Entry(MenuAction.Blue, "Menu.Main.DownloadSongs", DownloadSongs)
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

        public void DownloadSongs()
        {
            ChartDownloadMenu.Open(ChartDownloadMenu.RefreshLibraryWithLoadingScreen);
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
