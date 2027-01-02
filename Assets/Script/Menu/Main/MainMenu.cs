using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using YARG.Core.Input;
using YARG.Core.Logging;
using YARG.Integration.RemotePlay;
using YARG.Localization;
using YARG.Menu.MusicLibrary;
using YARG.Menu.Navigation;
using YARG.Menu.Persistent;
using YARG.Menu.QolKit;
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

            // Stock menu layout and sizes. The stock Practice and Profiles buttons call Practice()/Profiles()
            // below, which open the Practice hub and the Controls screen; Add Songs is in Quickplay's More Options.
            ReplaceCreditsWithRemotePlay();
            ApplyEntryOrder();
        }

        /// <summary>QoL: the user's fixed main menu order (entry GameObject names). Entries not listed keep their
        /// stock place after these.</summary>
        private static readonly string[] EntryOrder =
        {
            "Quickplay", "Profiles", "Remote Play", "Replays", "Practice", "Settings", "Exit"
        };

        private void ApplyEntryOrder()
        {
            var entries = GetComponentsInChildren<NavigatableButton>(true)
                .Where(b => b.transform.parent != null && b.transform.parent.name == "Menu Options")
                .OrderBy(b => b.transform.GetSiblingIndex())
                .ToList();
            if (entries.Count < 2) return;

            var slots = entries.Select(e => e.transform.GetSiblingIndex()).ToList();
            var ordered = entries
                .Select((entry, stockIndex) => (entry, stockIndex))
                .OrderBy(x => Array.IndexOf(EntryOrder, x.entry.name) is var i and >= 0 ? i : EntryOrder.Length)
                .ThenBy(x => x.stockIndex)
                .Select(x => x.entry)
                .ToList();

            foreach (var name in EntryOrder)
            {
                if (entries.All(e => e.name != name)) YargLogger.LogFormatWarning("Main menu: no {0} entry to order", name);
            }

            // Reuse the entries' own sibling slots (ascending), so the layout group shows the new order
            for (int i = 0; i < ordered.Count; i++)
            {
                ordered[i].transform.SetSiblingIndex(slots[i]);
            }

            // The navigation group read its entries in Awake (stock order). Re-sort its list in place: re-adding
            // would subscribe each entry's selection event twice (removing doesn't unsubscribe).
            var group = entries[0].transform.parent.GetComponentInParent<NavigationGroup>(true);
            var list = group != null ? QolStock.Field<List<NavigatableBehaviour>>(group, "_navigatables") : null;
            if (list == null) return;

            var hierarchyOrder = group.GetComponentsInChildren<NavigatableBehaviour>(true).ToList();
            group.ClearSelection();
            list.Sort((a, b) => hierarchyOrder.IndexOf(a).CompareTo(hierarchyOrder.IndexOf(b)));
            if (list.Count > 0) group.SelectFirst();
        }

        /// <summary>
        /// The fork has no Credits entry: that slot becomes "Remote Play" (same look and menu
        /// position, no prefab edit).
        /// </summary>
        private void ReplaceCreditsWithRemotePlay()
        {
            var entry = GetComponentsInChildren<NavigatableButton>(true)
                .FirstOrDefault(b => b.gameObject.name == "Credits");
            if (entry == null)
            {
                YargLogger.LogWarning("Main menu: no Credits entry to turn into Remote Play");
                return;
            }

            entry.name = "Remote Play";

            // The prefab wires Credits on both components: replace, not add to, those handlers
            foreach (var unityButton in entry.GetComponentsInChildren<UnityEngine.UI.Button>(true))
            {
                unityButton.onClick = new UnityEngine.UI.Button.ButtonClickedEvent();
            }

            entry.ReplaceOnClickEvent(RemotePlay);

            // LocalizeText already set "Credits" on Awake (and then disabled itself)
            var label = entry.GetComponentInChildren<LocalizeText>(true);
            if (label != null)
            {
                label.GetComponent<TextMeshProUGUI>().text = Localize.Key("Menu.Main.Options.RemotePlay");
            }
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

        /// <summary>QoL: Players, which is the Controls screen (the stock profile list under the kit header).</summary>
        public void Profiles()
        {
            YARG.Menu.ProfileList.ControlsScreen.Open();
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
