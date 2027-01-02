using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using YARG.Localization;
using YARG.Menu.Persistent;
using YARG.Menu.QolKit;
using YARG.Practice;

namespace YARG.Menu.PracticeImprovement
{
    /// <summary>
    /// QoL Practice Improvement (main menu → Practice → Improvement, or More Options in the Practice library):
    /// choose a practiced song, then see each practiced section's hit % over its attempts ("Solo 2: 41% → 78%
    /// over 12 tries"), the weakest sections, and a speed filter. Reads the practice log
    /// (<see cref="PracticeLog"/>): the attempts of everybody who practiced on this machine, together.
    /// </summary>
    public sealed class ImprovementMenu : QolListScreen
    {
        private enum Page
        {
            Songs,
            Sections,
        }

        /// <summary>"From" and "now" are the means of this many first and last tries.</summary>
        public const int ENDS_WINDOW = 3;
        private const int ROLLING_WINDOW = 5;
        private const int WEAKEST_COUNT = 3;

        private const string KEY = "Menu.PracticeImprovement.";

        private static Color AttemptColor => QolColors.WithAlpha(QolColors.Accent, 0.75f);
        private static Color AverageColor => QolColors.Highlight;

        private static ImprovementMenu _instance;

        private Page _page;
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

        private static string Key(string key) => Localize.Key(KEY + key);

        private static string KeyFormat(string key, params object[] args) => string.Format(Key(key), args);

        public static void Open()
        {
            if (DialogManager.Instance.IsDialogShowing) return;
            if (!PracticeLog.IsReady)
            {
                ToastManager.ToastError(Key("NotReady"));
                return;
            }

            if (_instance == null) _instance = Create<ImprovementMenu>(MenuManager.Menu.Improvement, "ImprovementMenu");

            _instance._page = Page.Songs;
            MenuManager.Instance.PushMenu(MenuManager.Menu.Improvement);
        }

        protected override void Build()
        {
            _sideTitle = SideTitle;

            _chart = new LineChart(Side);
            _chart.Root.Fill(10, 16, 25, 230);

            _sideText = QolText.Create("Side Text", Side, QolTextStyle.Body, TextAlignmentOptions.TopLeft);
            _sideText.textWrappingMode = TextWrappingModes.Normal;
            _sideText.overflowMode = TextOverflowModes.Truncate;
            var rect = _sideText.rectTransform;
            rect.anchorMin = new Vector2(0f, 0f);
            rect.anchorMax = new Vector2(1f, 0f);
            rect.pivot = new Vector2(0.5f, 0f);
            rect.offsetMin = new Vector2(25f, 12f);
            rect.offsetMax = new Vector2(-25f, 220f);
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
            if (_page == Page.Sections)
            {
                SetPage(Page.Songs, 0);
            }
            else
            {
                MenuManager.Instance.PopMenu();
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

        #region Songs

        private static string SongKeyOf(PracticeAttemptRecord attempt) =>
            string.IsNullOrEmpty(attempt.SongKey)
                ? Convert.ToBase64String(attempt.SongChecksum ?? Array.Empty<byte>())
                : attempt.SongKey;

        private static string SongDisplay(PracticeAttemptRecord attempt) =>
            KeyFormat("SongDisplay", attempt.SongName, attempt.SongArtist);

        private void RenderSongs()
        {
            SetTitle(Key("Title"), Key("ChooseSong"));
            Hint.text = Key("Hint");
            _sideTitle.text = Key("AboutTitle");
            _sideText.text = Key("About");

            var songs = PracticeLog.GetAttempts()
                .GroupBy(SongKeyOf)
                .Select(g => (Key: g.Key, Last: g.Max(a => a.Date), First: g.First(), Count: g.Count()))
                .OrderByDescending(s => s.Last)
                .ToList();

            if (songs.Count == 0) AddLabel(Key("NoAttempts"));
            foreach (var song in songs)
            {
                var key = song.Key;
                AddRow(SongDisplay(song.First), () =>
                    {
                        _songKey = key;
                        _speedFilter = null;
                        SetPage(Page.Sections, 1);
                    },
                    detail: KeyFormat("SongDetail", song.Count, song.Last.ToString("MMM d")));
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

                stats.Percents.Add(PracticeRules.Percent(attempt.NotesHit, attempt.NotesMissed));
            }

            return map.Values.OrderBy(s => s.StartTime).ToList();
        }

        private void RenderSections()
        {
            var all = PracticeLog.GetAttempts().Where(a => SongKeyOf(a) == _songKey).ToList();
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
            _sections = GroupSections(_attempts, Key("WholeRange"));

            SetTitle(SongDisplay(all[0]), KeyFormat("SectionsSubtitle", _attempts.Count));
            Hint.text = Key("SectionsHint");

            AddRow(KeyFormat("Cycler", Key("Speed"), _speedFilter.HasValue ? SpeedText(_speedFilter.Value) : Key("All")),
                () => CycleSpeed(speeds, 1), d => CycleSpeed(speeds, d));

            AddHeading(Key("Sections"));
            if (_sections.Count == 0) AddLabel(Key("NoAttemptsAtSpeed"));
            foreach (var section in _sections)
            {
                var row = AddRow(SectionLine(section), null);
                row.Tag = section;
            }
        }

        public static string SectionLine(SectionStats section) =>
            KeyFormat("SectionLine", section.Label, PracticeRules.PercentText(section.From),
                PracticeRules.PercentText(section.Now), section.Percents.Count);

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
            var lines = new List<string> { Key("Weakest") };
            lines.AddRange(weakest.Select((s, i) => KeyFormat("WeakLine", i + 1, s.Label,
                PracticeRules.PercentText(s.Now))));
            if (weakest.Count == 0) lines.Add(Key("NoAttemptsAtSpeed"));
            lines.Add(string.Empty);
            lines.Add(KeyFormat("Legend", QolColors.Hex(AttemptColor), QolColors.Hex(AverageColor)));
            _sideText.text = string.Join("\n", lines);

            if (section == null)
            {
                _sideTitle.text = Key("Title");
                _chart.SetData(Array.Empty<LineSeries>(), 0, string.Empty, string.Empty,
                    Key("NoAttemptsAtSpeed"));
                return;
            }

            _sideTitle.text = SectionLine(section);
            var tries = new LineSeries { Color = AttemptColor, Width = 2.5f };
            tries.Values.AddRange(section.Percents);
            var average = new LineSeries { Color = AverageColor, Width = 4f, ShowPoints = false };
            average.Values.AddRange(PracticeRules.RollingAverage(section.Percents, ROLLING_WINDOW));
            _chart.SetData(new[] { tries, average }, section.Percents.Count,
                Key("FirstTry"), KeyFormat("TryN", section.Percents.Count),
                Key("NoAttemptsAtSpeed"));
        }

        #endregion
    }
}
