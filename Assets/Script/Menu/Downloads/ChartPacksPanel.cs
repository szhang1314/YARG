using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Cysharp.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using YARG.Core.Logging;
using YARG.Downloads;
using YARG.Localization;
using YARG.Menu.Data;
using YARG.Menu.Navigation;

namespace YARG.Menu.Downloads
{
    /// <summary>
    /// The "Packs" tab of the chart downloader: the community packs sheet (see <see cref="PackSheetSource"/>)
    /// as a list of sections and packs. Browse-only: every pack opens in the browser. The search box filters
    /// the list locally. Built in code like the rest of the menu; <see cref="ChartDownloadMenu"/> forwards its
    /// navigation here while the tab is shown.
    /// </summary>
    public sealed class ChartPacksPanel : MonoBehaviour
    {
        private const string KEY = "Menu.Downloads.Packs.";

        private sealed class PackRow
        {
            public PackLink Pack;
            public PackSection Section;
            public int SectionIndex;
            public RectTransform Rect;
            public DownloadNavItem Item;
            /// <summary>Lower-case name + detail + section, for the filter.</summary>
            public string SearchText;
        }

        private sealed class HeaderRow
        {
            public RectTransform Rect;
            public readonly List<PackRow> Packs = new();
        }

        private readonly PackSheetSource _source = new();
        private PackSheet _sheet;
        private bool _stale;
        private string _error;
        private bool _loading;
        private string _filter = string.Empty;

        private readonly List<HeaderRow> _headers = new();
        private readonly List<PackRow> _rows = new();
        private readonly List<PackRow> _visible = new();

        private TextMeshProUGUI _status;
        private ScrollRect _scroll;
        private RectTransform _content;
        private NavigationGroup _group;
        private TextMeshProUGUI _info;
        private Button _openButton;
        private TextMeshProUGUI _openLabel;

        /// <summary>Selection changed by the mouse (the menu takes focus back from its filters).</summary>
        public event Action Clicked;

        public static ChartPacksPanel Create(RectTransform parent)
        {
            var root = DownloadMenuUi.Rect("Packs", parent).Fill();
            var panel = root.gameObject.AddComponent<ChartPacksPanel>();
            panel.Build(root);
            return panel;
        }

        #region Build

        private void Build(RectTransform root)
        {
            var colors = MenuData.Colors;

            // List on the left, like the search results
            var left = DownloadMenuUi.Rect("List Side", root);
            left.anchorMin = new Vector2(0f, 0f);
            left.anchorMax = new Vector2(0.6f, 1f);
            left.offsetMin = Vector2.zero;
            left.offsetMax = new Vector2(-10f, 0f);

            _status = DownloadMenuUi.Text("Status", left, 21, DownloadMenuUi.DimText);
            _status.rectTransform.TopStrip(0, 34, 6, 6);

            var list = DownloadMenuUi.Panel("List", left, DownloadMenuUi.PanelColor);
            list.rectTransform.Fill(0, 40, 0, 0);

            _scroll = DownloadMenuUi.ScrollView("Scroll", list.transform, out _content);
            ((RectTransform) _scroll.transform).Fill(6, 6, 6, 6);

            _group = _scroll.gameObject.AddComponent<NavigationGroup>();
            _group.SelectionChanged += OnSelectionChanged;

            // Details on the right
            var right = DownloadMenuUi.Panel("Details", root, DownloadMenuUi.PanelColor).rectTransform;
            right.anchorMin = new Vector2(0.6f, 0f);
            right.anchorMax = new Vector2(1f, 1f);
            right.offsetMin = new Vector2(10f, 0f);
            right.offsetMax = Vector2.zero;

            _info = DownloadMenuUi.Text("Info", right, 21, colors.BrightText, TextAlignmentOptions.TopLeft);
            _info.rectTransform.Fill(20, 16, 20, 230);
            _info.textWrappingMode = TextWrappingModes.Normal;

            _openButton = DownloadMenuUi.Button("Open", right, colors.ConfirmButton, 24, OpenSelected,
                out _openLabel);
            var openRect = (RectTransform) _openButton.transform;
            openRect.anchorMin = openRect.anchorMax = new Vector2(0f, 0f);
            openRect.pivot = new Vector2(0f, 0f);
            openRect.anchoredPosition = new Vector2(20f, 150f);
            openRect.sizeDelta = new Vector2(300f, 56f);
            _openLabel.text = Localize.Key("Menu.Downloads.OpenInBrowser");

            var sheetButton = DownloadMenuUi.Button("Open Sheet", right, colors.BrightButton, 20, OpenSheet,
                out var sheetLabel);
            var sheetRect = (RectTransform) sheetButton.transform;
            sheetRect.anchorMin = sheetRect.anchorMax = new Vector2(0f, 0f);
            sheetRect.pivot = new Vector2(0f, 0f);
            sheetRect.anchoredPosition = new Vector2(20f, 86f);
            sheetRect.sizeDelta = new Vector2(300f, 48f);
            sheetLabel.text = Localize.Key(KEY + "OpenSheet");

            var note = DownloadMenuUi.Text("Note", right, 17, DownloadMenuUi.DimText, TextAlignmentOptions.BottomLeft);
            var noteRect = note.rectTransform;
            noteRect.anchorMin = new Vector2(0f, 0f);
            noteRect.anchorMax = new Vector2(1f, 0f);
            noteRect.pivot = new Vector2(0.5f, 0f);
            noteRect.offsetMin = new Vector2(20f, 14f);
            noteRect.offsetMax = new Vector2(-20f, 74f);
            note.textWrappingMode = TextWrappingModes.Normal;
            note.text = Localize.Key(KEY + "BrowseOnly");

            UpdateStatus();
            UpdateDetails();
        }

        private void BuildRows()
        {
            _group.ClearNavigatables();
            foreach (var header in _headers) Destroy(header.Rect.gameObject);
            foreach (var row in _rows) Destroy(row.Rect.gameObject);
            _headers.Clear();
            _rows.Clear();
            _visible.Clear();

            if (_sheet == null) return;

            for (int s = 0; s < _sheet.Sections.Count; s++)
            {
                var section = _sheet.Sections[s];
                var header = new HeaderRow { Rect = CreateHeader(section) };
                _headers.Add(header);

                foreach (var pack in section.Packs)
                {
                    var row = CreatePackRow(pack, section, s);
                    header.Packs.Add(row);
                    _rows.Add(row);
                }
            }

            ApplyFilter(false);
        }

        private RectTransform CreateHeader(PackSection section)
        {
            var rect = DownloadMenuUi.Rect("Section", _content);
            DownloadMenuUi.Layout(rect, preferredHeight: 52);

            string name = section.Name.Length > 0 ? section.Name : Localize.Key(KEY + "General");
            var text = DownloadMenuUi.Text("Text", rect, 25, MenuData.Colors.BrightText,
                TextAlignmentOptions.BottomLeft, DownloadMenuUi.Bold);
            text.rectTransform.Fill(10, 0, 10, 6);
            text.text = Plain(name) + "  <size=70%><alpha=#88>" + Plain(section.Tab);
            return rect;
        }

        private PackRow CreatePackRow(PackLink pack, PackSection section, int sectionIndex)
        {
            var rect = DownloadMenuUi.Rect("Pack", _content);
            rect.gameObject.SetActive(false);

            var background = rect.gameObject.AddComponent<Image>();
            background.color = _rows.Count % 2 == 0 ? DownloadMenuUi.RowColor : DownloadMenuUi.RowAltColor;
            DownloadMenuUi.Layout(background, preferredHeight: 44);

            var selected = DownloadMenuUi.Panel("Selected", rect, DownloadMenuUi.SelectedColor);
            selected.rectTransform.Fill();
            selected.gameObject.SetActive(false);

            var title = DownloadMenuUi.Text("Title", rect, 21, MenuData.Colors.BrightText);
            title.rectTransform.Fill(24, 0, 12, 0);
            title.text = Plain(pack.Name) +
                (pack.Detail.Length > 0 ? "   <alpha=#99><size=85%>" + Plain(pack.Detail) : string.Empty);

            var row = new PackRow
            {
                Pack = pack,
                Section = section,
                SectionIndex = sectionIndex,
                Rect = rect,
                SearchText = (pack.Name + " " + pack.Detail + " " + section.Name).ToLowerInvariant(),
            };

            row.Item = rect.gameObject.AddComponent<DownloadNavItem>();
            row.Item.SetSelectedVisual(selected.gameObject);
            row.Item.ConfirmOnClick = false;
            row.Item.Confirmed = OpenSelected;

            rect.gameObject.SetActive(true);
            return row;
        }

        #endregion

        #region Loading

        /// <summary>Loads the sheet (from the cache when fresh) unless it is loaded or loading.</summary>
        public void EnsureLoaded()
        {
            if (_sheet == null && !_loading)
            {
                Load(false).Forget();
            }
        }

        private async UniTaskVoid Load(bool refresh)
        {
            _loading = true;
            _error = null;
            UpdateStatus();

            try
            {
                var result = await _source.LoadAsync(refresh, destroyCancellationToken);
                if (this == null) return;

                _sheet = result.Sheet;
                _stale = result.Stale;
                _error = result.Error;
                BuildRows();
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                if (ex is not ChartSourceException)
                {
                    YargLogger.LogException(ex, "Could not load the packs sheet");
                }

                if (this == null) return;
                _error = ex.Message;
            }

            _loading = false;
            UpdateStatus();
            UpdateDetails();
        }

        #endregion

        #region Filter and navigation

        /// <summary>Shows only packs whose name, detail or section contains every word of <paramref name="text"/>.</summary>
        public void SetFilter(string text)
        {
            text = (text ?? string.Empty).Trim().ToLowerInvariant();
            if (text == _filter) return;

            _filter = text;
            ApplyFilter(true);
        }

        private void ApplyFilter(bool keepSelection)
        {
            var previous = SelectedRow;
            string[] words = _filter.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);

            _group.ClearNavigatables();
            _visible.Clear();

            foreach (var header in _headers)
            {
                bool any = false;
                foreach (var row in header.Packs)
                {
                    bool show = Array.TrueForAll(words, w => row.SearchText.Contains(w));
                    row.Rect.gameObject.SetActive(show);
                    if (!show) continue;

                    any = true;
                    _visible.Add(row);
                    _group.AddNavigatable(row.Item);
                }
                header.Rect.gameObject.SetActive(any);
            }

            int index = keepSelection && previous != null ? _visible.IndexOf(previous) : -1;
            if (index >= 0)
            {
                _group.SelectAt(index);
            }
            else if (_visible.Count > 0)
            {
                _group.SelectFirst();
                _scroll.verticalNormalizedPosition = 1f;
            }

            UpdateStatus();
            UpdateDetails();
        }

        private PackRow SelectedRow =>
            _group != null && _group.SelectedIndex is { } index && index >= 0 && index < _visible.Count
                ? _visible[index]
                : null;

        public void Move(int direction, bool isRepeat)
        {
            if (direction < 0)
            {
                _group.SelectPrevious(isRepeat);
            }
            else
            {
                _group.SelectNext(isRepeat);
            }
        }

        /// <summary>Jumps to the first pack of the next (or previous) section, wrapping around.</summary>
        public void JumpSection(int direction)
        {
            if (_visible.Count == 0) return;

            int current = SelectedRow?.SectionIndex ?? -1;
            int target = -1;
            if (direction > 0)
            {
                target = _visible.FindIndex(r => r.SectionIndex > current);
                if (target < 0) target = 0;
            }
            else
            {
                int previousSection = -1;
                foreach (var row in _visible)
                {
                    if (row.SectionIndex < current) previousSection = row.SectionIndex;
                }
                if (previousSection < 0) previousSection = _visible[_visible.Count - 1].SectionIndex;
                target = _visible.FindIndex(r => r.SectionIndex == previousSection);
            }

            _group.SelectAt(target, SelectionOrigin.Navigation);
        }

        private void OnSelectionChanged(NavigatableBehaviour selected, SelectionOrigin origin)
        {
            if (selected != null)
            {
                if (origin == SelectionOrigin.Navigation)
                {
                    DownloadMenuUi.ScrollTo(_scroll, (RectTransform) selected.transform);
                }
                else if (origin == SelectionOrigin.Mouse)
                {
                    Clicked?.Invoke();
                }
            }

            UpdateDetails();
        }

        #endregion

        #region Actions

        public void OpenSelected()
        {
            var row = SelectedRow;
            if (row == null)
            {
                if (_sheet == null) OpenSheet();
                return;
            }

            ChartDownloadMenu.OpenInBrowser(row.Pack.Url);
        }

        public void OpenSheet()
        {
            ChartDownloadMenu.OpenInBrowser(PackSheetSource.SHEET_URL);
        }

        /// <summary>Fetches the sheet again, ignoring the day-old cache.</summary>
        public void Reload()
        {
            if (!_loading)
            {
                Load(true).Forget();
            }
        }

        #endregion

        #region Text

        private void UpdateStatus()
        {
            if (_status == null) return;

            if (_loading && _sheet == null)
            {
                _status.text = Localize.Key(KEY + "Loading");
                return;
            }

            if (_sheet == null)
            {
                _status.text = _error != null
                    ? "<color=#FF6B6B>" + Localize.KeyFormat(KEY + "LoadFailed", Plain(_error)) + "</color>"
                    : string.Empty;
                return;
            }

            var sb = new StringBuilder();
            int total = _rows.Count;
            sb.Append(_filter.Length > 0
                ? Localize.KeyFormat(KEY + "CountFiltered", _visible.Count.ToString("N0"), total.ToString("N0"))
                : Localize.KeyFormat(KEY + "Count", total.ToString("N0"), _sheet.Sections.Count));

            string date = _sheet.FetchedUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
            sb.Append("  -  ").Append(_stale
                ? "<color=#E8C547>" + Localize.KeyFormat(KEY + "StaleCopy", date) + "</color>"
                : Localize.KeyFormat(KEY + "UpdatedAt", date));

            _status.text = sb.ToString();
        }

        private void UpdateDetails()
        {
            if (_info == null) return;

            var row = SelectedRow;
            if (row == null)
            {
                bool failed = _sheet == null && !_loading && _error != null;
                _info.text = "<alpha=#99>" + Localize.Key(failed ? KEY + "Unavailable" : KEY + "SelectPrompt");

                // Without a list, the one useful action is opening the sheet itself
                _openLabel.text = Localize.Key(failed ? KEY + "OpenSheet" : "Menu.Downloads.OpenInBrowser");
                _openButton.interactable = failed;
                DownloadMenuUi.SetButtonColor(_openButton, _openLabel,
                    failed ? MenuData.Colors.ConfirmButton : MenuData.Colors.DeactivatedButton);
                return;
            }

            var pack = row.Pack;
            var sb = new StringBuilder();
            sb.Append("<size=30><b>").Append(Plain(pack.Name)).Append("</b></size>\n");
            if (pack.Detail.Length > 0)
            {
                sb.Append("<size=24>").Append(Plain(pack.Detail)).Append("</size>\n");
            }
            sb.Append('\n');

            string section = row.Section.Name.Length > 0 ? row.Section.Name : Localize.Key(KEY + "General");
            sb.Append(Localize.KeyFormat(KEY + "Section", Plain(section))).Append('\n');
            sb.Append(Localize.KeyFormat(KEY + "SheetTab", Plain(row.Section.Tab))).Append('\n');
            sb.Append(Localize.KeyFormat(KEY + "Link", Plain(DescribeLink(pack.Url)))).Append('\n');
            sb.Append("<size=85%><alpha=#99>").Append(Plain(pack.Url));
            _info.text = sb.ToString();

            _openLabel.text = Localize.Key("Menu.Downloads.OpenInBrowser");
            _openButton.interactable = true;
            DownloadMenuUi.SetButtonColor(_openButton, _openLabel, MenuData.Colors.ConfirmButton);
        }

        private static string DescribeLink(string url)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return url;

            string host = uri.Host.StartsWith("www.") ? uri.Host.Substring(4) : uri.Host;
            if (host == "drive.google.com")
            {
                return Localize.Key(uri.AbsolutePath.Contains("/folders/") ? KEY + "DriveFolder" : KEY + "DriveFile");
            }
            return host;
        }

        private static string Plain(string s)
        {
            return "<noparse>" + (s ?? string.Empty).Replace("</noparse>", string.Empty) + "</noparse>";
        }

        #endregion
    }
}
