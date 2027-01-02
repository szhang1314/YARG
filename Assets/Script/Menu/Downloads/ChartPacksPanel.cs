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
using YARG.Menu.QolKit;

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
        private const float ROW_HEIGHT = 48f;

        private sealed class PackRow
        {
            public PackLink Pack;
            public PackSection Section;
            public int SectionIndex;
            public RectTransform Rect;
            public QolNavItem Item;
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
        private QolList _list;
        private ScrollRect _scroll;
        private NavigationGroup _group;
        private TextMeshProUGUI _info;
        private Button _openButton;
        private TextMeshProUGUI _openLabel;

        /// <summary>Selection changed by the mouse (the menu takes focus back from its filters).</summary>
        public event Action Clicked;

        public static ChartPacksPanel Create(RectTransform parent)
        {
            var root = QolLayout.Rect("Packs", parent).Fill();
            var panel = root.gameObject.AddComponent<ChartPacksPanel>();
            panel.Build(root);
            return panel;
        }

        #region Build

        private void Build(RectTransform root)
        {
            // List on the left, details on the right: the same stock split as the search results
            QolScreen.Split(root, out var left, out var details, QolScreen.SIDEBAR_WIDTH, false);
            var right = details.Body;

            _status = QolText.Create("Status", left, QolTextStyle.Caption);
            _status.rectTransform.TopStrip(0, 40, 24, 24);

            var listRect = QolLayout.Rect("List", left).Fill(0, 40, 0, 0);
            _list = QolList.Create("Scroll", listRect);
            _scroll = _list.Scroll;
            _group = _list.Group;
            _list.SelectionChanged += OnSelectionChanged;

            _info = QolText.Create("Info", right, QolTextStyle.Body, TextAlignmentOptions.TopLeft, 21);
            _info.rectTransform.Fill(25, 20, 25, 230);
            _info.textWrappingMode = TextWrappingModes.Normal;

            _openButton = QolButton.Create("Open", right, QolColors.ButtonPrimary, OpenSelected, out _openLabel);
            ((RectTransform) _openButton.transform).BottomLeft(25, 150, 300, 56);
            _openLabel.text = Localize.Key("Menu.Downloads.OpenInBrowser");

            var sheetButton = QolButton.Create("Open Sheet", right, QolColors.ButtonSecondary, OpenSheet,
                out var sheetLabel, 18);
            ((RectTransform) sheetButton.transform).BottomLeft(25, 86, 300, 48);
            sheetLabel.text = Localize.Key(KEY + "OpenSheet");

            var note = QolText.Create("Note", right, QolTextStyle.Caption, TextAlignmentOptions.BottomLeft, 17);
            note.rectTransform.BottomStrip(14, 60, 25, 25);
            note.textWrappingMode = TextWrappingModes.Normal;
            note.text = Localize.Key(KEY + "BrowseOnly");

            UpdateStatus();
            UpdateDetails();
        }

        private void BuildRows()
        {
            _list.Clear();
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
            string name = section.Name.Length > 0 ? section.Name : Localize.Key(KEY + "General");
            var header = _list.AddSection(Plain(name) + "  <size=70%><alpha=#88>" + Plain(section.Tab));
            return header.Rect;
        }

        private PackRow CreatePackRow(PackLink pack, PackSection section, int sectionIndex)
        {
            // A stock row shell; the filter adds visible rows to the navigation group
            var shell = _list.AddCustomRow(ROW_HEIGHT, true);
            var rect = shell.Rect;

            var title = QolText.Create("Title", rect, QolTextStyle.Row, size: 21);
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
                Item = shell.Item,
            };

            row.Item.ConfirmOnClick = false;
            row.Item.Confirmed = OpenSelected;

            _list.Commit(shell, false);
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
                // Navigation scrolls the row into view in QolList
                if (origin == SelectionOrigin.Mouse)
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
                    ? $"<color={QolColors.Hex(QolColors.Negative)}>" + Localize.KeyFormat(KEY + "LoadFailed", Plain(_error)) + "</color>"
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
                ? $"<color={QolColors.Hex(QolColors.Highlight)}>" + Localize.KeyFormat(KEY + "StaleCopy", date) + "</color>"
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
                QolButton.SetColor(_openButton, _openLabel,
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
            // Nothing can be counted before the download, and the sheet names no instruments: its words, no icons
            sb.Append(pack.PartsNote is { } note
                ? Localize.KeyFormat(KEY + "PartsNote", Plain(note))
                : Localize.Key(KEY + "PartsUnknown")).Append('\n');
            sb.Append("<alpha=#99>").Append(Localize.Key(KEY + "PartsHint")).Append("<alpha=#FF>\n");
            sb.Append(Localize.KeyFormat(KEY + "SheetTab", Plain(row.Section.Tab))).Append('\n');
            sb.Append(Localize.KeyFormat(KEY + "Link", Plain(DescribeLink(pack.Url)))).Append('\n');
            sb.Append("<size=85%><alpha=#99>").Append(Plain(pack.Url));
            _info.text = sb.ToString();

            _openLabel.text = Localize.Key("Menu.Downloads.OpenInBrowser");
            _openButton.interactable = true;
            QolButton.SetColor(_openButton, _openLabel, MenuData.Colors.ConfirmButton);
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
