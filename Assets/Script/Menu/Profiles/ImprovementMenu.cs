using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using YARG.Localization;
using YARG.Menu.Data;
using YARG.Menu.Downloads;
using YARG.Menu.Persistent;
using YARG.Profiles;

namespace YARG.Menu.Profiles
{
    /// <summary>
    /// QoL Practice Improvement (main menu → Practice Improvement, or a profile's page): choose a profile, then
    /// a practiced song, then see each practiced section's hit % over its attempts ("Solo 2: 41% → 78% over 12
    /// tries"), the weakest sections, and a speed filter. Reads the practice attempts in profiles.db.
    /// </summary>
    public sealed class ImprovementMenu : ProfileMenuBase
    {
        private enum Page
        {
            Profiles,
            Songs,
            Sections,
        }

        /// <summary>"From" and "now" are the means of this many first and last tries.</summary>
        public const int ENDS_WINDOW = 3;
        private const int ROLLING_WINDOW = 5;
        private const int WEAKEST_COUNT = 3;

        private static readonly Color AttemptColor = new(0.45f, 0.75f, 1f, 0.75f);
        private static readonly Color AverageColor = new(1f, 0.82f, 0.3f, 1f);

        private static ImprovementMenu _instance;

        private Page _page;
        private bool _profileGiven;
        private Guid _profileId;
        private string _songKey;
        private float? _speedFilter;

        private List<PracticeAttemptRecord> _attempts = new();
        private List<SectionStats> _sections = new();

        private LineChart _chart;
        private TextMeshProUGUI _sideTitle;
        private TextMeshProUGUI _sideText;

        /// <summary>One practiced section of a song (attempts in date order).</summary>
        public sealed class SectionStats
        {
            public string Label;
            public double StartTime;
            public readonly List<float> Percents = new();

            public float From => Percents.Take(ENDS_WINDOW).Average();
            public float Now  => Percents.Skip(Math.Max(0, Percents.Count - ENDS_WINDOW)).Average();
        }

        /// <param name="profileId">Skip choosing the profile (from a profile's page).</param>
        public static void Open(Guid? profileId)
        {
            if (DialogManager.Instance.IsDialogShowing) return;
            if (!ProfileStore.IsReady)
            {
                ToastManager.ToastError(Localize.Key("Menu.Profiles.NotReady"));
                return;
            }

            if (_instance == null) _instance = Create<ImprovementMenu>(MenuManager.Menu.Improvement, "ImprovementMenu");

            _instance._profileGiven = profileId.HasValue;
            _instance._profileId = profileId ?? Guid.Empty;
            _instance._page = profileId.HasValue ? Page.Songs : Page.Profiles;
            MenuManager.Instance.PushMenu(MenuManager.Menu.Improvement);
        }

        protected override void Build()
        {
            _sideTitle = DownloadMenuUi.Text("Side Title", Side, 30, MenuData.Colors.BrightText,
                TextAlignmentOptions.MidlineLeft, DownloadMenuUi.Bold);
            _sideTitle.rectTransform.TopStrip(12, 44, 20, 20);

            _chart = new LineChart(Side);
            _chart.Root.Fill(10, 64, 20, 230);

            _sideText = DownloadMenuUi.Text("Side Text", Side, 23, MenuData.Colors.BrightText,
                TextAlignmentOptions.TopLeft);
            _sideText.textWrappingMode = TextWrappingModes.Normal;
            _sideText.overflowMode = TextOverflowModes.Truncate;
            var rect = _sideText.rectTransform;
            rect.anchorMin = new Vector2(0f, 0f);
            rect.anchorMax = new Vector2(1f, 0f);
            rect.pivot = new Vector2(0.5f, 0f);
            rect.offsetMin = new Vector2(20f, 12f);
            rect.offsetMax = new Vector2(-20f, 220f);
        }

        protected override void OnEnable()
        {
            base.OnEnable();
            Render(0);
        }

        private void OnDestroy()
        {
            if (_instance == this) _instance = null;
        }

        protected override void Back()
        {
            switch (_page)
            {
                case Page.Sections:
                    SetPage(Page.Songs, 0);
                    break;
                case Page.Songs when !_profileGiven:
                    SetPage(Page.Profiles, 0);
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

        private void Render(int select)
        {
            ClearRows();
            _chart.Root.gameObject.SetActive(_page == Page.Sections);

            switch (_page)
            {
                case Page.Profiles: RenderProfiles(); break;
                case Page.Songs:    RenderSongs(); break;
                case Page.Sections: RenderSections(); break;
            }

            SelectRow(select);
            if (_page == Page.Sections) UpdateChart();
        }

        protected override void OnSelectionChanged()
        {
            if (_page == Page.Sections) UpdateChart();
        }

        #region Profiles

        private void RenderProfiles()
        {
            Title.text = Key("Improvement.Title");
            Subtitle.text = Key("Improvement.ChooseProfile");
            Hint.text = Key("Improvement.Hint");
            _sideTitle.text = Key("Improvement.AboutTitle");
            _sideText.text = Key("Improvement.About");

            if (ProfileStore.Profiles.Count == 0) AddLabel(Key("Improvement.NoProfiles"));
            foreach (var profile in ProfileStore.Profiles)
            {
                var id = profile.Id;
                AddRow(profile.Name, () =>
                {
                    _profileId = id;
                    SetPage(Page.Songs, 0);
                }, detail: KeyFormat("Improvement.TriesDetail", ProfileStore.GetPracticeAttempts(id).Count));
            }
        }

        #endregion

        #region Songs

        private static string SongKeyOf(PracticeAttemptRecord attempt) =>
            string.IsNullOrEmpty(attempt.SongKey)
                ? Convert.ToBase64String(attempt.SongChecksum ?? Array.Empty<byte>())
                : attempt.SongKey;

        private void RenderSongs()
        {
            var profile = ProfileStore.Get(_profileId);
            if (profile == null)
            {
                _page = Page.Profiles;
                RenderProfiles();
                return;
            }

            Title.text = Key("Improvement.Title");
            Subtitle.text = KeyFormat("Improvement.ChooseSong", profile.Name);
            Hint.text = Key("Improvement.Hint");
            _sideTitle.text = Key("Improvement.AboutTitle");
            _sideText.text = Key("Improvement.About");

            var songs = ProfileStore.GetPracticeAttempts(_profileId)
                .GroupBy(SongKeyOf)
                .Select(g => (Key: g.Key, Last: g.Max(a => a.Date), First: g.First(), Count: g.Count()))
                .OrderByDescending(s => s.Last)
                .ToList();

            if (songs.Count == 0) AddLabel(Key("Improvement.NoAttempts"));
            foreach (var song in songs)
            {
                var key = song.Key;
                AddRow(string.Format(Localize.Key("Menu.Profiles.SongDisplay"), song.First.SongName,
                        song.First.SongArtist), () =>
                    {
                        _songKey = key;
                        _speedFilter = null;
                        SetPage(Page.Sections, 1);
                    },
                    detail: KeyFormat("Improvement.SongDetail", song.Count, song.Last.ToString("MMM d")));
            }
        }

        #endregion

        #region Sections

        /// <summary>Sections in song order, each with its attempts' hit % in date order.</summary>
        public static List<SectionStats> GroupSections(IEnumerable<PracticeAttemptRecord> attempts,
            string wholeLabel)
        {
            var map = new Dictionary<string, SectionStats>(StringComparer.Ordinal);
            foreach (var attempt in attempts.OrderBy(a => a.Date))
            {
                string label = string.IsNullOrEmpty(attempt.SectionLabel) ? wholeLabel : attempt.SectionLabel;
                if (!map.TryGetValue(label, out var stats))
                {
                    stats = new SectionStats { Label = label, StartTime = attempt.StartTime };
                    map[label] = stats;
                }

                stats.Percents.Add(AttributionRules.Percent(attempt.NotesHit, attempt.NotesMissed));
            }

            return map.Values.OrderBy(s => s.StartTime).ToList();
        }

        private void RenderSections()
        {
            var all = ProfileStore.GetPracticeAttempts(_profileId).Where(a => SongKeyOf(a) == _songKey).ToList();
            if (all.Count == 0)
            {
                _page = Page.Songs;
                RenderSongs();
                return;
            }

            var speeds = all.Select(a => (float) Math.Round(a.Speed, 2)).Distinct().OrderBy(s => s).ToList();
            if (_speedFilter.HasValue && !speeds.Contains(_speedFilter.Value)) _speedFilter = null;

            _attempts = all.Where(a => !_speedFilter.HasValue || Math.Abs(a.Speed - _speedFilter.Value) < 0.005f)
                .ToList();
            _sections = GroupSections(_attempts, Key("Improvement.WholeRange"));

            var first = all[0];
            Title.text = string.Format(Localize.Key("Menu.Profiles.SongDisplay"), first.SongName, first.SongArtist);
            Subtitle.text = KeyFormat("Improvement.SectionsSubtitle", ProfileStore.Get(_profileId)?.Name ?? "",
                _attempts.Count);
            Hint.text = Key("Improvement.SectionsHint");

            AddRow(Cycler(Key("Improvement.Speed"),
                    _speedFilter.HasValue ? SpeedText(_speedFilter.Value) : Key("All")),
                () => CycleSpeed(speeds, 1), d => CycleSpeed(speeds, d));

            AddHeading(Key("Improvement.Sections"));
            if (_sections.Count == 0) AddLabel(Key("Improvement.NoAttemptsAtSpeed"));
            foreach (var section in _sections)
            {
                var row = AddRow(SectionLine(section), null);
                row.Tag = section;
            }
        }

        public static string SectionLine(SectionStats section) =>
            string.Format(Localize.Key("Menu.Profiles.Improvement.SectionLine"), section.Label,
                ProfilesMenu.Percent(section.From), ProfilesMenu.Percent(section.Now), section.Percents.Count);

        private static string SpeedText(float speed) => Mathf.RoundToInt(speed * 100f) + "%";

        private void CycleSpeed(List<float> speeds, int direction)
        {
            var options = new List<float?> { null };
            options.AddRange(speeds.Select(s => (float?) s));
            int index = Math.Max(0, options.IndexOf(_speedFilter));
            _speedFilter = options[(index + direction + options.Count) % options.Count];
            Render(0);
        }

        private void UpdateChart()
        {
            var section = SelectedRow?.Tag as SectionStats ?? _sections.FirstOrDefault();

            var weakest = _sections.OrderBy(s => s.Now).Take(WEAKEST_COUNT).ToList();
            var lines = new List<string> { Key("Improvement.Weakest") };
            lines.AddRange(weakest.Select((s, i) => string.Format(Localize.Key("Menu.Profiles.Improvement.WeakLine"),
                i + 1, s.Label, ProfilesMenu.Percent(s.Now))));
            if (weakest.Count == 0) lines.Add(Key("Improvement.NoAttemptsAtSpeed"));
            lines.Add(string.Empty);
            lines.Add(Key("Improvement.Legend"));
            _sideText.text = string.Join("\n", lines);

            if (section == null)
            {
                _sideTitle.text = Key("Improvement.Title");
                _chart.SetData(Array.Empty<LineSeries>(), 0, string.Empty, string.Empty,
                    Key("Improvement.NoAttemptsAtSpeed"));
                return;
            }

            _sideTitle.text = SectionLine(section);
            var tries = new LineSeries { Color = AttemptColor, Width = 2.5f };
            tries.Values.AddRange(section.Percents);
            var average = new LineSeries { Color = AverageColor, Width = 4f, ShowPoints = false };
            average.Values.AddRange(ProfilesMenu.RollingAverage(section.Percents, ROLLING_WINDOW));
            _chart.SetData(new[] { tries, average }, section.Percents.Count,
                Key("Improvement.FirstTry"), KeyFormat("Improvement.TryN", section.Percents.Count),
                Key("Improvement.NoAttemptsAtSpeed"));
        }

        #endregion
    }
}
