using System;
using TMPro;
using YARG.Localization;
using YARG.Menu.MusicLibrary;
using YARG.Menu.PitchPractice;
using YARG.Menu.Profiles;
using YARG.Menu.QolKit;

namespace YARG.Menu.Main
{
    /// <summary>
    /// Main menu → Practice: a kit list screen with the three practice modes. Song Practice is the stock
    /// practice mode (the music library in practice mode), Pitch Practice the QoL singing drill, Improvement
    /// the QoL practice history. The sidebar describes the selected mode. Back returns to the main menu.
    /// </summary>
    public sealed class PracticeHubMenu : QolListScreen
    {
        private const string KEY = "Menu.PracticeHub.";

        private static PracticeHubMenu _instance;

        private TextMeshProUGUI _about;

        public static void Open()
        {
            if (_instance == null) _instance = Create<PracticeHubMenu>(MenuManager.Menu.PracticeHub, "PracticeHubMenu");
            MenuManager.Instance.PushMenu(MenuManager.Menu.PracticeHub);
        }

        /// <summary>The stock Practice entry: the music library in practice mode.</summary>
        public static void OpenSongPractice()
        {
            var menu = MenuManager.Instance.PushMenu(MenuManager.Menu.MusicLibrary, false);
            MusicLibraryMenu.LibraryMode = MusicLibraryMode.Practice;
            menu.gameObject.SetActive(true);
        }

        protected override void Build()
        {
            _about = QolText.Create("About", Side, QolTextStyle.Body, TextAlignmentOptions.TopLeft);
            _about.rectTransform.Fill(25, 20, 25, 20);
            _about.textWrappingMode = TextWrappingModes.Normal;
            _about.overflowMode = TextOverflowModes.Truncate;
        }

        protected override void OnEnable()
        {
            int select = SelectedIndex ?? 0;
            Render(select);
            base.OnEnable();
        }

        private void OnDestroy()
        {
            if (_instance == this) _instance = null;
        }

        private void Render(int select)
        {
            ClearRows();
            SetTitle(Localize.Key(KEY + "Title"), Localize.Key(KEY + "Subtitle"));
            Hint.text = Localize.Key(KEY + "Hint");

            Add("SongPractice", OpenSongPractice);
            Add("PitchPractice", PitchPracticeMenu.Open);
            Add("Improvement", () => ImprovementMenu.Open(null));

            SelectRow(select);
            OnSelectionChanged();
        }

        private void Add(string id, Action open)
        {
            var row = AddRow(Localize.Key(KEY + id), open);
            row.Tag = id;
        }

        protected override void OnSelectionChanged()
        {
            if (_about == null) return;

            if (SelectedRow?.Tag is string id)
            {
                SideTitle.text = Localize.Key(KEY + id);
                _about.text = Localize.Key(KEY + id + "About");
            }
            else
            {
                SideTitle.text = Localize.Key(KEY + "Title");
                _about.text = string.Empty;
            }
        }

        protected override void Back()
        {
            MenuManager.Instance.PopMenu();
        }
    }
}
