using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using YARG.Core;
using YARG.Core.Input;
using YARG.Core.Song;
using YARG.Localization;
using YARG.Menu.Data;
using YARG.Menu.Navigation;
using YARG.Menu.Persistent;
using YARG.Menu.QolKit;
using YARG.Profiles;
using YARG.Song;

namespace YARG.Menu.Profiles
{
    /// <summary>
    /// The QoL Profiles menu (main menu → Profiles): the profile list (create, rename, delete), the create-profile
    /// onboarding (one of Genres / Artists / Songs, 1–10 answers, no repeats) and a profile's page (recent picks
    /// and plays, the performance graph with Instrument and Genre filters, a link to Practice Improvement).
    /// Finishing the create flow always lands on the main menu.
    /// </summary>
    public sealed class ProfilesMenu : ProfileMenuBase
    {
        private enum Page
        {
            List,
            Create,
            Picker,
            Profile,
        }

        /// <summary>Most choices the picker lists at once; search narrows the rest.</summary>
        private const int PICKER_LIMIT = 300;
        private const int RECENT_ROWS = 8;
        private const int ROLLING_WINDOW = 5;

        private static Color PercentColor => QolColors.WithAlpha(QolColors.Accent, 0.75f);
        private static Color AverageColor => QolColors.Highlight;

        private static ProfilesMenu _instance;

        private Page _page;
        private bool _openedForCreate;
        private Action<Guid> _onCreated;

        // Create
        private ProfileSeedForm _form;
        private SeedKind _tab;

        // Picker
        private List<SeedChoice> _choices;
        private string _search = string.Empty;

        // Profile page
        private Guid _profileId;
        private Instrument? _instrumentFilter;
        private string _genreFilter;
        private List<PerformanceRecord> _performances = new();

        private LineChart _chart;
        private TextMeshProUGUI _sideTitle;
        private TextMeshProUGUI _sideText;

        private sealed class SeedChoice
        {
            public string Display;
            public string Key;
            public byte[] Checksum;
        }

        #region Opening

        /// <summary>Main menu → Players (Profiles tab). False when profiles aren't available.</summary>
        public static bool Open(bool fromTab = false)
        {
            if (!Prepare()) return false;
            _instance._openedForCreate = false;
            _instance._onCreated = null;
            _instance._page = Page.List;
            if (fromTab) MenuManager.Instance.SwapTopMenu(MenuManager.Menu.Profiles);
            else MenuManager.Instance.PushMenu(MenuManager.Menu.Profiles);
            return true;
        }

        /// <summary>Straight into the create flow (Quickplay's Profile overlay). Ends on the main menu.</summary>
        public static void OpenCreate(Action<Guid> onCreated)
        {
            if (!Prepare()) return;
            _instance._openedForCreate = true;
            _instance._onCreated = onCreated;
            _instance.StartCreate(false);
            MenuManager.Instance.PushMenu(MenuManager.Menu.Profiles);
        }

        private static bool Prepare()
        {
            if (DialogManager.Instance.IsDialogShowing) return false;
            if (!ProfileStore.IsReady)
            {
                ToastManager.ToastError(Key("NotReady"));
                return false;
            }

            if (_instance == null) _instance = Create<ProfilesMenu>(MenuManager.Menu.Profiles, "ProfilesMenu");
            return true;
        }

        protected override void Build()
        {
            _sideTitle = SideTitle;

            _chart = new LineChart(Side);
            _chart.Root.Fill(10, 16, 25, 200);

            _sideText = QolText.Create("Side Text", Side, QolTextStyle.Body, TextAlignmentOptions.TopLeft);
            _sideText.textWrappingMode = TextWrappingModes.Normal;
            _sideText.overflowMode = TextOverflowModes.Truncate;
        }

        protected override void OnEnable()
        {
            // Render first: the scheme's Left/Right depend on the page's header tabs
            Render(0);
            base.OnEnable();
        }

        private void OnDestroy()
        {
            if (_instance == this) _instance = null;
        }

        #endregion

        #region Navigation

        protected override void Back()
        {
            switch (_page)
            {
                case Page.Picker:
                    SetPage(Page.Create, 0);
                    break;
                case Page.Create when !_openedForCreate:
                case Page.Profile:
                    SetPage(Page.List, 0);
                    break;
                default:
                    MenuManager.Instance.PopMenu();
                    break;
            }
        }

        private void SetPage(Page page, int select)
        {
            _page = page;
            Render(select);
            RebuildScheme();
        }

        protected override bool LeftRightSwitchesTabs => _page == Page.List && !_openedForCreate;

        protected override void OnTabChanged(string id)
        {
            if (id == PlayersTabs.CONTROLS) PlayersTabs.ShowControls(true);
        }

        protected override void AddEntries(List<NavigationScheme.Entry> entries)
        {
            switch (_page)
            {
                case Page.List:
                    entries.Add(new(MenuAction.Yellow, "Menu.Profiles.Rename", () => Guard(() => RenameSelected())));
                    entries.Add(new(MenuAction.Blue, "Menu.Profiles.Delete", () => Guard(() => DeleteSelected())));
                    break;
                case Page.Picker:
                    entries.Add(new(MenuAction.Yellow, "Menu.Profiles.Search", () => Guard(AskSearch)));
                    break;
            }
        }

        private void Render(int select)
        {
            ClearRows();
            // The Players tabs (Profiles | Controls) belong to the list; the create flow and a profile's page
            // are pages of their own
            if (_page == Page.List && !_openedForCreate)
            {
                Header.SetTabs(PlayersTabs.Tabs, PlayersTabs.PROFILES);
            }
            else
            {
                Header.SetTabs(null, null);
            }

            bool showChart = _page == Page.Profile;
            _chart.Root.gameObject.SetActive(showChart);
            _sideText.rectTransform.Fill(25, 20, 25, 12);
            if (showChart)
            {
                _sideText.rectTransform.anchorMin = new Vector2(0f, 0f);
                _sideText.rectTransform.anchorMax = new Vector2(1f, 0f);
                _sideText.rectTransform.pivot = new Vector2(0.5f, 0f);
                _sideText.rectTransform.offsetMin = new Vector2(25f, 12f);
                _sideText.rectTransform.offsetMax = new Vector2(-25f, 190f);
            }

            switch (_page)
            {
                case Page.List:    RenderList(); break;
                case Page.Create:  RenderCreate(); break;
                case Page.Picker:  RenderPicker(); break;
                case Page.Profile: RenderProfile(); break;
            }

            SelectRow(select);
        }

        #endregion

        #region List

        private void RenderList()
        {
            SetTitle(PlayersTabs.Title, Key("ListSubtitle"));
            Hint.text = Key("ListHint");

            AddRow(Key("CreateProfile"), () => StartCreate(true));

            foreach (var profile in ProfileStore.Profiles)
            {
                var id = profile.Id;
                var row = AddRow(profile.Name, () => OpenProfile(id),
                    detail: KeyFormat("ListDetail", ProfileStore.PickCount(id), ProfileStore.GetPerformances(id).Count));
                row.Tag = id;
            }

            _sideTitle.text = Key("AboutTitle");
            _sideText.text = Key("About");
        }

        private Guid? SelectedProfileId => SelectedRow?.Tag as Guid?;

        private void RenameSelected(Guid? id = null)
        {
            var profileId = id ?? SelectedProfileId;
            if (profileId == null) return;
            var profile = ProfileStore.Get(profileId.Value);
            if (profile == null) return;

            DialogManager.Instance.ShowRenameDialog(KeyFormat("RenameTitle", profile.Name), name =>
            {
                var error = ProfileStore.Rename(profile.Id, name);
                if (error != ProfileFormError.None) ToastManager.ToastWarning(ErrorText(error));
                Render(SelectedIndex ?? 0);
            });
        }

        private void DeleteSelected(Guid? id = null)
        {
            var profileId = id ?? SelectedProfileId;
            if (profileId == null) return;
            var profile = ProfileStore.Get(profileId.Value);
            if (profile == null) return;

            var dialog = DialogManager.Instance.ShowMessage(KeyFormat("DeleteTitle", profile.Name),
                KeyFormat("DeleteMessage", profile.Name));
            dialog.ClearButtons();
            dialog.AddDialogButton("Menu.Common.Cancel", MenuData.Colors.BrightButton,
                DialogManager.Instance.ClearDialog);
            dialog.AddDialogButton("Menu.Common.Delete", MenuData.Colors.CancelButton, () =>
            {
                ProfileStore.Delete(profile.Id);
                DialogManager.Instance.ClearDialog();
                ToastManager.ToastInformation(KeyFormat("Deleted", profile.Name));
                SetPage(Page.List, 0);
            });
        }

        #endregion

        #region Create

        private void StartCreate(bool render)
        {
            _form = new ProfileSeedForm();
            _tab = SeedKind.Genre;
            _page = Page.Create;
            if (render) SetPage(Page.Create, 0);
        }

        private static string TabName(SeedKind kind) => Key("Tab." + kind);

        private void RenderCreate()
        {
            SetTitle(Key("CreateTitle"), Key("CreateSubtitle"));
            Hint.text = Key("CreateHint");

            AddRow(KeyFormat("NameRow", string.IsNullOrWhiteSpace(_form.Name) ? Key("NameEmpty") : _form.Name),
                AskName);

            AddHeading(Key("OneIsEnough"));
            foreach (var kind in ProfileRules.Kinds)
            {
                var k = kind;
                string mark = k == _tab ? Key("TabActive") : string.Empty;
                AddRow(mark + TabName(k), () => SwitchTab(k), d => CycleTab(d),
                    KeyFormat("TabCount", _form.Count(k), ProfileRules.MAX_PER_TAB));
            }

            AddHeading(TabName(_tab));
            var entries = _form.Entries(_tab);
            for (int i = 0; i < entries.Count; i++)
            {
                int index = i;
                AddRow(entries[i].Display, () => RemoveAnswer(index), detail: Key("Remove"));
            }

            if (_form.IsFull(_tab))
            {
                AddLabel(KeyFormat("TabFull", ProfileRules.MAX_PER_TAB));
            }
            else
            {
                AddRow(Key("Add." + _tab), OpenPicker);
            }

            AddHeading(string.Empty);
            AddRow(Key("FinishCreate"), FinishCreate);

            _sideTitle.text = Key("YourAnswers");
            var lines = new List<string> { Key("OneIsEnoughLong"), string.Empty };
            foreach (var kind in ProfileRules.Kinds)
            {
                var answers = _form.Entries(kind);
                lines.Add(KeyFormat("AnswersLine", TabName(kind), answers.Count == 0
                    ? Key("NoAnswersYet")
                    : string.Join(", ", answers.Select(a => a.Display))));
            }
            _sideText.text = string.Join("\n", lines);
        }

        private int TabRowIndex(SeedKind kind) => 1 + Array.IndexOf(ProfileRules.Kinds, kind);

        private void SwitchTab(SeedKind kind)
        {
            _tab = kind;
            Render(TabRowIndex(kind));
        }

        private void CycleTab(int direction)
        {
            int count = ProfileRules.Kinds.Length;
            int index = (Array.IndexOf(ProfileRules.Kinds, _tab) + direction + count) % count;
            SwitchTab(ProfileRules.Kinds[index]);
        }

        private void RemoveAnswer(int index)
        {
            _form.RemoveAt(_tab, index);
            Render(SelectedIndex ?? 0);
        }

        private void AskName()
        {
            DialogManager.Instance.ShowRenameDialog(Key("NameTitle"), name =>
            {
                var error = ProfileRules.ValidateName(name, ProfileStore.Profiles.Select(p => p.Name));
                if (error != ProfileFormError.None)
                {
                    ToastManager.ToastWarning(ErrorText(error));
                    return;
                }

                _form.Name = ProfileRules.CleanName(name);
                Render(0);
            });
        }

        private void FinishCreate()
        {
            var error = _form.Validate(ProfileStore.Profiles.Select(p => p.Name));
            if (error == ProfileFormError.None)
            {
                error = ProfileStore.Create(_form.Name, _form.AllEntries, out var profile);
                if (error == ProfileFormError.None)
                {
                    ToastManager.ToastSuccess(KeyFormat("Created", profile.Name));
                    var callback = _onCreated;
                    _onCreated = null;
                    callback?.Invoke(profile.Id);
                    _form = null;
                    MenuManager.Instance.PopToMainMenu();
                    return;
                }
            }

            ToastManager.ToastWarning(ErrorText(error));
        }

        private static string ErrorText(ProfileFormError error) => Key("Error." + error);

        #endregion

        #region Picker

        private void OpenPicker()
        {
            _search = string.Empty;
            _choices = BuildChoices(_tab);
            SetPage(Page.Picker, 0);
        }

        /// <summary>The library's genres (most songs first), artists and songs (A–Z), one per key.</summary>
        private static List<SeedChoice> BuildChoices(SeedKind kind)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var list = new List<SeedChoice>();

            void Add(string display, string key, byte[] checksum = null)
            {
                if (string.IsNullOrWhiteSpace(display) || string.IsNullOrEmpty(key) || !seen.Add(key)) return;
                list.Add(new SeedChoice { Display = display.Trim(), Key = key, Checksum = checksum });
            }

            switch (kind)
            {
                case SeedKind.Genre:
                    foreach (var pair in SongContainer.Genres.OrderByDescending(p => p.Value.Count))
                    {
                        Add(pair.Key.Original, ProfileRules.GenreKey(pair.Key.Original));
                    }
                    break;

                case SeedKind.Artist:
                    foreach (var pair in SongContainer.Artists.OrderBy(p => p.Key.SortStr, StringComparer.Ordinal))
                    {
                        Add(pair.Key.Original, ProfileRules.ArtistKey(pair.Key.Original));
                    }
                    break;

                case SeedKind.Song:
                    foreach (var song in SongContainer.Songs.OrderBy(s => s.Name.SortStr, StringComparer.Ordinal))
                    {
                        Add(SongDisplay(song), ProfileRules.SongKeyOf(song.Artist.Original, song.Name.Original),
                            song.Hash.HashBytes);
                    }
                    break;
            }

            return list;
        }

        public static string SongDisplay(SongEntry song) =>
            string.Format(Localize.Key("Menu.Profiles.SongDisplay"), song.Name.Original, song.Artist.Original);

        private void RenderPicker()
        {
            SetTitle(Key("PickTitle." + _tab), string.IsNullOrEmpty(_search)
                ? Key("PickSubtitle")
                : KeyFormat("PickSearching", _search));
            Hint.text = Key("PickHint");

            var matches = _choices
                .Where(c => !_form.Contains(_tab, c.Key))
                .Where(c => _search.Length == 0 || c.Display.IndexOf(_search, StringComparison.OrdinalIgnoreCase) >= 0)
                .ToList();

            foreach (var choice in matches.Take(PICKER_LIMIT))
            {
                var c = choice;
                AddRow(c.Display, () => AddAnswer(c));
            }

            if (matches.Count == 0) AddLabel(Key("PickNothing"));
            else if (matches.Count > PICKER_LIMIT) AddLabel(KeyFormat("PickMore", matches.Count - PICKER_LIMIT));

            _sideTitle.text = TabName(_tab);
            _sideText.text = KeyFormat("PickSide", _form.Count(_tab), ProfileRules.MAX_PER_TAB);
        }

        private void AddAnswer(SeedChoice choice)
        {
            var result = _form.TryAdd(_tab, choice.Display, choice.Key, choice.Checksum);
            switch (result)
            {
                case SeedAddResult.Added:
                    // Back to the form, on the tab that got the answer
                    SetPage(Page.Create, TabRowIndex(_tab));
                    break;
                case SeedAddResult.Duplicate:
                    ToastManager.ToastWarning(Key("Error.DuplicateAnswer"));
                    break;
                case SeedAddResult.Full:
                    ToastManager.ToastWarning(Key("Error.TooManyAnswers"));
                    SetPage(Page.Create, TabRowIndex(_tab));
                    break;
            }
        }

        private void AskSearch()
        {
            DialogManager.Instance.ShowRenameDialog(Key("SearchTitle"), text =>
            {
                _search = (text ?? string.Empty).Trim();
                Render(0);
            });
        }

        #endregion

        #region Profile page

        private void OpenProfile(Guid id)
        {
            _profileId = id;
            _instrumentFilter = null;
            _genreFilter = null;
            SetPage(Page.Profile, 0);
        }

        private void RenderProfile()
        {
            var profile = ProfileStore.Get(_profileId);
            if (profile == null)
            {
                _page = Page.List;
                RenderList();
                return;
            }

            _performances = ProfileStore.GetPerformances(_profileId);
            var instruments = _performances.Select(p => p.Instrument).Distinct().OrderBy(i => i).ToList();
            var genres = _performances.Select(p => p.Genre).Where(g => !string.IsNullOrWhiteSpace(g))
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(g => g, StringComparer.OrdinalIgnoreCase).ToList();
            if (_instrumentFilter.HasValue && !instruments.Contains(_instrumentFilter.Value)) _instrumentFilter = null;
            if (_genreFilter != null && !genres.Contains(_genreFilter, StringComparer.OrdinalIgnoreCase)) _genreFilter = null;

            SetTitle(profile.Name, KeyFormat("ProfileSubtitle", ProfileStore.PickCount(_profileId),
                _performances.Count, profile.CreatedAt.ToString("d")));
            Hint.text = Key("ProfileHint");

            AddRow(Cycler(Key("FilterInstrument"),
                    _instrumentFilter?.ToLocalizedName() ?? Key("All")),
                () => CycleInstrument(instruments, 1), d => CycleInstrument(instruments, d));
            AddRow(Cycler(Key("FilterGenre"), _genreFilter ?? Key("All")),
                () => CycleGenre(genres, 1), d => CycleGenre(genres, d));
            AddRow(Key("OpenImprovement"), () => ImprovementMenu.Open(_profileId));
            AddRow(Key("Rename"), () => RenameSelected(_profileId));
            AddRow(Key("Delete"), () => DeleteSelected(_profileId));

            AddHeading(Key("RecentPicks"));
            var picks = ProfileStore.GetPicks(_profileId, RECENT_ROWS);
            if (picks.Count == 0) AddLabel(Key("NoPicks"));
            foreach (var pick in picks)
            {
                AddLabel(string.Format(Localize.Key("Menu.Profiles.SongDisplay"), pick.SongName, pick.SongArtist),
                    pick.Date.ToString("MMM d"));
            }

            AddHeading(Key("RecentPlays"));
            if (_performances.Count == 0) AddLabel(Key("NoPlays"));
            foreach (var play in Enumerable.Reverse(_performances).Take(RECENT_ROWS))
            {
                AddLabel(string.Format(Localize.Key("Menu.Profiles.SongDisplay"), play.SongName, play.SongArtist),
                    KeyFormat("PlayDetail", play.Instrument.ToLocalizedName(), Percent(play.Percent)));
            }

            UpdateGraph();
        }

        private void CycleInstrument(List<Instrument> instruments, int direction)
        {
            _instrumentFilter = Cycle(instruments.Cast<Instrument?>().ToList(), _instrumentFilter, direction);
            Render(0);
        }

        private void CycleGenre(List<string> genres, int direction)
        {
            _genreFilter = Cycle(genres, _genreFilter, direction);
            Render(1);
        }

        /// <summary>All (null), then each value, then All again.</summary>
        private static T Cycle<T>(List<T> values, T current, int direction)
        {
            var options = new List<T> { default };
            options.AddRange(values);
            int index = Math.Max(0, options.FindIndex(o => EqualityComparer<T>.Default.Equals(o, current)));
            index = (index + direction + options.Count) % options.Count;
            return options[index];
        }

        private void UpdateGraph()
        {
            var shown = _performances
                .Where(p => !_instrumentFilter.HasValue || p.Instrument == _instrumentFilter.Value)
                .Where(p => _genreFilter == null || string.Equals(p.Genre, _genreFilter, StringComparison.OrdinalIgnoreCase))
                .ToList();

            var points = new LineSeries { Color = PercentColor, Width = 2.5f };
            points.Values.AddRange(shown.Select(p => p.Percent));
            var average = new LineSeries { Color = AverageColor, Width = 4f, ShowPoints = false };
            average.Values.AddRange(RollingAverage(points.Values, ROLLING_WINDOW));

            _sideTitle.text = Key("GraphTitle");
            _chart.SetData(new[] { points, average }, shown.Count,
                shown.Count > 0 ? shown[0].Date.ToString("MMM d") : string.Empty,
                shown.Count > 0 ? shown[^1].Date.ToString("MMM d") : string.Empty,
                Key("GraphEmpty"));

            if (shown.Count == 0)
            {
                _sideText.text = GraphLegend;
                return;
            }

            float mean = shown.Average(p => p.Percent);
            float recent = shown.Skip(Math.Max(0, shown.Count - ROLLING_WINDOW)).Average(p => p.Percent);
            int fcs = shown.Count(p => p.IsFc);
            _sideText.text = KeyFormat("GraphStats", shown.Count, Percent(mean), Percent(recent), fcs) + "\n" +
                GraphLegend;
        }

        private static string GraphLegend =>
            KeyFormat("GraphLegend", QolColors.Hex(PercentColor), QolColors.Hex(AverageColor));

        /// <summary>Mean of each point and up to <paramref name="window"/> − 1 before it.</summary>
        public static List<float> RollingAverage(IReadOnlyList<float> values, int window)
        {
            var result = new List<float>(values.Count);
            float sum = 0f;
            for (int i = 0; i < values.Count; i++)
            {
                sum += values[i];
                if (i >= window) sum -= values[i - window];
                result.Add(sum / Math.Min(i + 1, window));
            }

            return result;
        }

        public static string Percent(float fraction) => Mathf.RoundToInt(fraction * 100f) + "%";

        #endregion
    }
}
