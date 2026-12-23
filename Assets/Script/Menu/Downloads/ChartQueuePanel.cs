using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using YARG.Downloads;
using YARG.Localization;
using YARG.Menu.Navigation;
using YARG.Menu.QolKit;
using YARG.Settings;

namespace YARG.Menu.Downloads
{
    /// <summary>
    /// The download queue in the details column of the downloads menu: a header strip with the count and the "Run in
    /// Background" switch, and under it every download and supplement run as a list row (waiting and running ones
    /// first, in order, then the finished ones, newest first). The X of a row, or Green on it, takes it off the queue.
    /// The selection stays on its job when the rows move, so a job that finishes at the wrong moment never puts
    /// another one under the player's button press. Built in code like the rest of the menu;
    /// <see cref="ChartDownloadMenu"/> forwards its navigation here while the queue has the focus.
    /// </summary>
    public sealed class ChartQueuePanel : MonoBehaviour
    {
        private const string KEY = "Menu.Downloads.";
        private const float HEADER_HEIGHT = 46f;
        private const float ROW_HEIGHT = 48f;

        /// <summary>One download or supplement run, as its row shows it.</summary>
        private readonly struct Entry
        {
            public readonly object Job;
            public readonly RemoteChart Chart;
            public readonly string State;
            /// <summary>Second line; empty: the chart's charter and source.</summary>
            public readonly string Detail;
            public readonly float Progress;

            public Entry(ChartDownloadJob job)
            {
                Job = job;
                Chart = job.Chart;
                State = job.State switch
                {
                    ChartDownloadState.Queued => Localize.Key(KEY + (job.ConvertQueued ? "ConvertQueued" : "Queued")),
                    ChartDownloadState.Downloading => Localize.KeyFormat(KEY + "DownloadingPercent",
                        Localize.Percent(job.Progress)),
                    ChartDownloadState.Converting => Localize.Key(KEY + "Converting"),
                    ChartDownloadState.Failed => QolColors.Tint(Localize.Key(KEY + "Failed"), QolColors.Negative),
                    _ => ChartDownloadMenu.DoneStatus(job) ??
                        QolColors.Tint(Localize.Key(KEY + "Downloaded"), QolColors.Positive),
                };
                Detail = job.State == ChartDownloadState.Failed ? job.Error : null;
                Progress = job.State switch
                {
                    ChartDownloadState.Downloading => job.Progress,
                    ChartDownloadState.Converting  => 1f,
                    _                              => 0f,
                };
            }

            public Entry(SupplementJob job)
            {
                Job = job;
                Chart = job.Download.Chart;
                State = ChartSupplementFeedback.StateText(job);
                Detail = ChartSupplementFeedback.Detail(job);
                Progress = job.State == SupplementState.Running ? job.Progress : 0f;
            }
        }

        private sealed class RowView
        {
            public object Job;
            public TextMeshProUGUI Title;
            public TextMeshProUGUI Detail;
            public TextMeshProUGUI State;
            public RectTransform Progress;
        }

        private Action<Action> _guard;
        private TextMeshProUGUI _title;
        private TextMeshProUGUI _switchLabel;
        private TextMeshProUGUI _empty;
        /// <summary>Its navigation group holds the switch (index 0), then the rows.</summary>
        private QolList _list;
        private readonly List<RowView> _rows = new();
        private readonly List<Entry> _entries = new();

        /// <summary>The switch or a row was selected (by the mouse: the menu moves the focus here).</summary>
        public event Action<SelectionOrigin> Selected;

        /// <param name="guard">Runs an action unless something is open over the menu.</param>
        public static ChartQueuePanel Create(Transform parent, Action<Action> guard)
        {
            var root = QolLayout.Rect("Queue Panel", parent).Fill();
            var panel = root.gameObject.AddComponent<ChartQueuePanel>();
            panel._guard = guard;
            panel.Build(root);
            return panel;
        }

        #region Build

        private void Build(RectTransform root)
        {
            var header = QolPanel.Strip("Header", root).TopStrip(0, HEADER_HEIGHT);
            _title = QolText.Create("Title", header, QolTextStyle.PanelTitle, size: 24);
            _title.rectTransform.Fill(25, 0, 345, 0);

            var listRect = QolLayout.Rect("List", root).Fill(0, HEADER_HEIGHT, 0, 0);
            _list = QolList.Create("Scroll", listRect);
            // As in the stock dropdowns: no scrollbar while there is nothing to scroll
            _list.Scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            _list.SelectionChanged += (selected, origin) =>
            {
                if (selected != null) Selected?.Invoke(origin);
            };

            // The same chip as the search filters
            var background = QolButton.CreateChip("Run While You Play", header, out _switchLabel, 18);
            ((RectTransform) background.transform).TopRight(25, 4, 310, 38);
            background.ConfirmOnClick = true;
            background.Confirmed = () => _guard(ToggleBackground);
            background.Adjusted = _ => _guard(ToggleBackground);
            _list.Group.AddNavigatable(background);

            _empty = QolText.Create("Empty", listRect, QolTextStyle.Caption, size: 19);
            _empty.rectTransform.TopStrip(12, 32, 25, 25);
            _empty.text = Localize.Key(KEY + "QueueEmpty");
        }

        private RowView CreateRow()
        {
            // A search result's row, smaller, with its state on the title line: reports and errors need the width.
            // The boxes are higher than the lines look, see ChartDownloadMenu.CreateRow
            var shell = _list.AddCustomRow(ROW_HEIGHT, true);
            var rect = shell.Rect;
            var row = new RowView { Progress = ProgressFill(rect) };

            row.Title = QolText.Create("Title", rect, QolTextStyle.Row, size: 21);
            row.Title.rectTransform.TopStrip(-5, 40, 24, 262);

            row.Detail = QolText.Create("Detail", rect, QolTextStyle.Caption, size: 17);
            row.Detail.rectTransform.TopStrip(17, 36, 24, 64);

            row.State = QolText.Create("State", rect, QolTextStyle.Row, TextAlignmentOptions.MidlineRight, 18);
            row.State.rectTransform.TopRight(64, -5, 190, 40);

            var remove = QolButton.Create("Remove", rect, QolColors.ButtonCancel, () => _guard(() => Remove(row)),
                out var x, 17);
            ((RectTransform) remove.transform).TopRight(16, 7, 34, 34);
            x.text = "X";

            shell.Item.ConfirmOnClick = false;
            shell.Item.Confirmed = () => _guard(() => Remove(row));

            _list.Commit(shell);
            return row;
        }

        /// <summary>A fill behind a row's texts, from the left up to its x anchor (0..1).</summary>
        public static RectTransform ProgressFill(RectTransform row)
        {
            var rect = QolLayout.Rect("Progress", row).Anchor(0f, 0f, 0f, 1f);
            var image = rect.gameObject.AddComponent<Image>();
            image.color = QolColors.WithAlpha(QolColors.Positive, 0.3f);
            image.raycastTarget = false;
            return rect;
        }

        #endregion

        #region Content

        private void OnEnable()
        {
            ChartDownloadQueue.JobChanged += OnDownloadChanged;
            ChartSupplementQueue.JobChanged += OnSupplementChanged;
            UpdateSwitch();
            Refresh();
        }

        private void OnDisable()
        {
            ChartDownloadQueue.JobChanged -= OnDownloadChanged;
            ChartSupplementQueue.JobChanged -= OnSupplementChanged;
        }

        private void OnDownloadChanged(ChartDownloadJob job) => Refresh();
        private void OnSupplementChanged(SupplementJob job) => Refresh();

        private void UpdateSwitch()
        {
            bool on = SettingsManager.Settings.DownloadInBackground.Value;
            _switchLabel.text = Localize.KeyFormat(KEY + "RunInBackground",
                Localize.Key(on ? "Menu.Common.On" : "Menu.Common.Off"));
        }

        private void Refresh()
        {
            CollectEntries();

            int left = ChartQueueSession.PendingCount;
            _title.text = left > 0
                ? Localize.KeyFormat(KEY + "QueueTitleCount", left)
                : Localize.Key(KEY + "QueueTitle");
            _empty.gameObject.SetActive(_entries.Count == 0);

            // The selection follows its job. When that one is gone, the next one is selected, then the one before,
            // and the switch when no row is left.
            int selected = SelectedRow;
            int target = selected;
            if (selected >= 0)
            {
                target = _entries.FindIndex(e => ReferenceEquals(e.Job, _rows[selected].Job));
                if (target < 0) target = Math.Min(selected, _entries.Count - 1);
            }

            while (_rows.Count < _entries.Count) _rows.Add(CreateRow());
            for (int i = 0; i < _entries.Count; i++) Show(_rows[i], _entries[i]);
            if (target != selected) _list.Select(target + 1);
            while (_rows.Count > _entries.Count)
            {
                _rows.RemoveAt(_rows.Count - 1);
                _list.RemoveLast();
            }
        }

        private void CollectEntries()
        {
            _entries.Clear();
            var downloads = ChartDownloadQueue.Jobs;
            var supplements = ChartSupplementQueue.Jobs;

            foreach (var job in downloads)
            {
                if (job.IsPending) _entries.Add(new Entry(job));
            }
            foreach (var job in supplements)
            {
                if (job.IsPending) _entries.Add(new Entry(job));
            }
            for (int i = supplements.Count - 1; i >= 0; i--)
            {
                if (!supplements[i].IsPending && !supplements[i].Removed) _entries.Add(new Entry(supplements[i]));
            }
            for (int i = downloads.Count - 1; i >= 0; i--)
            {
                if (!downloads[i].IsPending && !downloads[i].Removed) _entries.Add(new Entry(downloads[i]));
            }
        }

        private static void Show(RowView row, Entry entry)
        {
            row.Job = entry.Job;
            row.Title.text = ChartDownloadMenu.SongTitle(entry.Chart);
            row.Detail.text = string.IsNullOrEmpty(entry.Detail) ? Origin(entry) : ChartDownloadMenu.Plain(entry.Detail);
            row.State.text = entry.State;
            row.Progress.anchorMax = new Vector2(entry.Progress, 1f);
        }

        /// <summary>"Charter   |   Encore", and whether a supplement run follows the download.</summary>
        private static string Origin(Entry entry)
        {
            string text = ChartNaming.Clean(entry.Chart.Charter).Length > 0
                ? ChartDownloadMenu.Plain(entry.Chart.Charter) + "   |   " + entry.Chart.Source.Name
                : entry.Chart.Source.Name;
            if (entry.Job is ChartDownloadJob { IsPending: true } job &&
                (job.SupplementAfter.HasValue || SettingsManager.Settings.AutoSupplementDownloads.Value))
            {
                text += "   |   " + Localize.Key(KEY + "Supplement.Follows");
            }
            return text;
        }

        #endregion

        #region Navigation

        /// <summary>The selected row, or -1 (the switch, or nothing).</summary>
        private int SelectedRow => (_list.SelectedIndex ?? 0) - 1;

        /// <summary>The "Run While You Play" switch is selected, not a row.</summary>
        public bool SwitchSelected => SelectedRow < 0;

        /// <summary>The queue got the focus: its first row is selected (the switch when there is none).</summary>
        public void Enter()
        {
            if (_list.SelectedIndex == null) _list.Select(Math.Min(1, _rows.Count));
        }

        /// <summary>The queue lost the focus.</summary>
        public void Leave() => _list.Group.ClearSelection();

        public void Move(int direction, bool isRepeat)
        {
            if (direction < 0)
            {
                _list.Group.SelectPrevious(isRepeat);
            }
            else
            {
                _list.Group.SelectNext(isRepeat);
            }
        }

        /// <summary>Takes the selected row off the queue, or flips the switch.</summary>
        public void Confirm() => _list.Group.ConfirmSelection();

        #endregion

        private static void Remove(RowView row)
        {
            switch (row.Job)
            {
                case ChartDownloadJob job:
                    ChartDownloadQueue.Remove(job);
                    break;
                case SupplementJob job:
                    ChartSupplementQueue.Remove(job);
                    break;
            }
        }

        private void ToggleBackground()
        {
            var setting = SettingsManager.Settings.DownloadInBackground;
            setting.Value = !setting.Value;
            SettingsManager.SaveSettings();
            UpdateSwitch();
        }
    }
}
