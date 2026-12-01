using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;
using SimpleFileBrowser;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using YARG.Core.Input;
using YARG.Core.Logging;
using YARG.Downloads;
using YARG.Helpers;
using YARG.Localization;
using YARG.Menu.Data;
using YARG.Menu.Navigation;
using YARG.Menu.Persistent;
using YARG.Settings;
using YARG.Song;

namespace YARG.Menu.Downloads
{
    /// <summary>
    /// Full-screen menu for searching and downloading community charts (no audio previews).
    /// Layout: search bar, filter row, results on the left, details + download queue on the right.
    /// The menu is built in code on a host object registered with <see cref="MenuManager"/> (no prefab), so it
    /// pushes/pops like the other menus and keeps its results while the menu scene is loaded.
    /// </summary>
    public sealed class ChartDownloadMenu : MonoBehaviour
    {
        private const string KEY = "Menu.Downloads.";

        /// <summary>Wait this long after the last filter change before searching (filters are cycled).</summary>
        private const float FILTER_SEARCH_DELAY = 0.6f;
        /// <summary>Fetch album art only once the selection has rested this long.</summary>
        private const float ART_DELAY = 0.35f;
        /// <summary>Load the next page when the selection is this close to the end of the list.</summary>
        private const int LOAD_MORE_THRESHOLD = 5;
        private const int MAX_ART_CACHE = 40;
        private const int QUEUE_SLOTS = 5;
        private const int MAX_DIFFICULTY = 6;

        private const string IN_LIBRARY_COLOR = "#5BD67A";
        private const string OTHER_CHART_COLOR = "#E8C547";
        private const string FAILED_COLOR = "#FF6B6B";

        private static readonly ChartInstrumentFilter[] InstrumentCycle =
        {
            ChartInstrumentFilter.Any,
            ChartInstrumentFilter.Guitar,
            ChartInstrumentFilter.Bass,
            ChartInstrumentFilter.Drums,
            ChartInstrumentFilter.Keys,
        };

        private static readonly ChartTextField[] TextFieldCycle =
        {
            ChartTextField.Any,
            ChartTextField.Name,
            ChartTextField.Artist,
            ChartTextField.Charter,
        };

        private static readonly (string Key, double? Min, double? Max)[] LengthPresets =
        {
            ("Any", null, null),
            ("Under3", null, 3),
            ("3To5", 3, 5),
            ("5To8", 5, 8),
            ("Over8", 8, null),
            ("Under10", null, 10),
        };

        private enum Focus
        {
            Results,
            Filters,
        }

        private sealed class RowView
        {
            public RemoteChart Chart;
            public RectTransform Rect;
            public DownloadNavItem Item;
            public TextMeshProUGUI Title;
            public TextMeshProUGUI Sub;
            public TextMeshProUGUI Status;
            public RectTransform Progress;
            public Button Action;
            public TextMeshProUGUI ActionLabel;
        }

        private sealed class QueueSlot
        {
            public TextMeshProUGUI Text;
            public Button Cancel;
            public ChartDownloadJob Job;
        }

        private static ChartDownloadMenu _instance;

        /// <summary>The searchable sources, one tab each; the Packs tab comes after them.</summary>
        private readonly IChartSource[] _sources = { new EncoreChartSource(), new RhythmVerseChartSource() };
        private int _tab;
        private ChartDownloadQueue _queue;
        private ChartLibraryIndex _library = new();
        private Func<UniTask> _refreshLibrary;
        private bool _downloadedAny;
        private readonly Dictionary<ChartDownloadJob, ChartDownloadState> _seenStates = new();

        // Search state
        private ChartSearchQuery _query = new();
        /// <summary>The source the shown results came from.</summary>
        private IChartSource _searchSource;
        private ChartSearchPage _lastPage;
        private CancellationTokenSource _searchCts;
        private bool _searching;
        private string _searchError;
        private float _pendingSearchAt = -1f;

        // Filters
        private ChartInstrumentFilter _instrument = ChartInstrumentFilter.Any;
        private ChartTextField _textField = ChartTextField.Any;
        private ChartSort _sort = ChartSort.Default;
        private int? _minDifficulty;
        private int? _maxDifficulty;
        private int _lengthIndex;

        // Destination
        private string _folder;

        // Navigation
        private Focus _focus = Focus.Results;
        private bool _schemePushed;
        private bool _schemeDirty;
        private bool _typingSchemePushed;
        private int _typingEndedFrame = -1;
        private int _lastFilterIndex;

        // UI
        private readonly List<(Button Button, TextMeshProUGUI Label)> _tabButtons = new();
        private TMP_InputField _searchInput;
        private GameObject _filterRow;
        private GameObject _searchBody;
        private ChartPacksPanel _packs;
        private NavigationGroup _filterGroup;
        private readonly List<TextMeshProUGUI> _chipLabels = new();
        private TextMeshProUGUI _resultsStatus;
        private ScrollRect _resultsScroll;
        private RectTransform _resultsContent;
        private NavigationGroup _resultsGroup;
        private readonly List<RowView> _rows = new();
        private readonly Dictionary<string, RowView> _rowsById = new();

        private RawImage _art;
        private GameObject _artPlaceholder;
        private TextMeshProUGUI _artPlaceholderText;
        private TextMeshProUGUI _info;
        private TextMeshProUGUI _parts;
        private TextMeshProUGUI _folderLabel;
        private Button _downloadButton;
        private TextMeshProUGUI _downloadLabel;
        private Button _browserButton;
        private TextMeshProUGUI _browserLabel;
        private TextMeshProUGUI _downloadState;
        private TextMeshProUGUI _queueTitle;
        private readonly QueueSlot[] _queueSlots = new QueueSlot[QUEUE_SLOTS];

        private readonly Dictionary<string, Texture2D> _artCache = new();
        private CancellationTokenSource _artCts;

        #region Entry

        /// <param name="refreshLibrary">
        /// Rescans the song cache. Called once when the menu is left, if anything was downloaded.
        /// </param>
        public static void Open(Func<UniTask> refreshLibrary)
        {
            if (DialogManager.Instance.IsDialogShowing || FileBrowser.IsOpen)
            {
                return;
            }

            var manager = MenuManager.Instance;
            if (_instance == null)
            {
                _instance = Create(manager.transform);
                manager.RegisterMenu(_instance.GetComponent<MenuObject>());
            }

            _instance._refreshLibrary = refreshLibrary;
            _instance._downloadedAny = false;
            manager.PushMenu(MenuManager.Menu.Downloads);
        }

        /// <summary>
        /// Full song scan behind the loading screen, like Settings' "Scan Songs" button. (YARG has no partial
        /// refresh, and the quick scan only re-reads the cache file, so it would not find new files.) The
        /// scan reuses cached entries for unchanged files, so only the new charts are actually parsed.
        /// </summary>
        public static async UniTask RefreshLibraryWithLoadingScreen()
        {
            using var context = new LoadingContext();
            await SongContainer.RunRefresh(false, context);
        }

        private static ChartDownloadMenu Create(Transform parent)
        {
            // Built inactive so no component wakes up before it is fully set up
            var host = new GameObject("ChartDownloadMenu", typeof(RectTransform)) { layer = DownloadMenuUi.UI_LAYER };
            host.SetActive(false);
            host.transform.SetParent(parent, false);

            // Same canvas setup as the prefab menus (e.g. CreditsMenu)
            var canvas = host.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 1;
            canvas.additionalShaderChannels = AdditionalCanvasShaderChannels.TexCoord1 |
                AdditionalCanvasShaderChannels.Normal | AdditionalCanvasShaderChannels.Tangent;

            var scaler = host.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;

            host.AddComponent<GraphicRaycaster>();
            host.AddComponent<MenuObject>().Initialize(MenuManager.Menu.Downloads, true);

            var menu = host.AddComponent<ChartDownloadMenu>();
            menu.Build();
            return menu;
        }

        #endregion

        #region Lifecycle

        private void OnEnable()
        {
            _queue ??= CreateQueue();

            try
            {
                _library = ChartLibraryIndex.FromSongs(SongContainer.UnfilteredSongs);
            }
            catch (Exception ex)
            {
                YargLogger.LogException(ex, "Could not index the song library for the chart downloader");
                _library = new ChartLibraryIndex();
            }

            _folder = ResolveDefaultFolder();
            UpdateFolderLabel();
            RefreshAllRows();
            UpdateDetails();
            RefreshQueuePanel();

            _focus = Focus.Results;
            _filterGroup.ClearSelection();
            Navigator.Instance.PushScheme(BuildScheme());
            _schemePushed = true;
            _schemeDirty = false;

            if (OnPacksTab)
            {
                _packs.EnsureLoaded();
            }
            else if (_lastPage == null && !_searching)
            {
                StartSearch();
            }
        }

        private void OnDisable()
        {
            // The typing scheme was pushed after ours, so it goes first
            if (_typingSchemePushed)
            {
                Navigator.Instance?.PopScheme();
                _typingSchemePushed = false;
                _typingEndedFrame = -1;
            }

            if (_schemePushed)
            {
                Navigator.Instance?.PopScheme();
                _schemePushed = false;
            }

            CancelArt();
        }

        private void OnDestroy()
        {
            if (_queue != null)
            {
                // The UI is going away: stop listening before cancelling
                _queue.JobChanged -= OnJobChanged;
                _queue.CancelAll();
            }

            _searchCts?.Cancel();
            CancelArt();
            ClearArtCache();

            if (_instance == this)
            {
                _instance = null;
            }
        }

        private void Update()
        {
            UpdateTyping();

            if (_schemeDirty)
            {
                RebuildScheme();
            }

            if (_pendingSearchAt >= 0f && Time.unscaledTime >= _pendingSearchAt)
            {
                if (OnPacksTab)
                {
                    _pendingSearchAt = -1f;
                    _packs.EnsureLoaded();
                }
                else
                {
                    StartSearch();
                }
            }

            // Infinite scroll for the mouse wheel
            if (!OnPacksTab && !_searching && _searchError == null && _lastPage is { HasNext: true } &&
                _resultsContent.rect.height > _resultsScroll.viewport.rect.height &&
                _resultsScroll.verticalNormalizedPosition <= 0.01f)
            {
                LoadMore();
            }
        }

        /// <summary>
        /// While the search box has focus, menu inputs are disabled (like TextFieldNavigationDisabler), so typing
        /// "1"-"5", Enter or Backspace doesn't also press menu buttons.
        /// </summary>
        private void UpdateTyping()
        {
            if (_searchInput.isFocused)
            {
                _typingEndedFrame = -1;
                if (!_typingSchemePushed)
                {
                    Navigator.Instance.PushScheme(NavigationScheme.Empty);
                    _typingSchemePushed = true;
                }
                return;
            }

            if (!_typingSchemePushed)
            {
                return;
            }

            // Wait a frame so the Enter that submitted the search isn't also seen as a menu "confirm"
            if (_typingEndedFrame < 0)
            {
                _typingEndedFrame = Time.frameCount;
                return;
            }

            if (Time.frameCount > _typingEndedFrame + 1)
            {
                // Without this the field can't be reselected without clicking (as in TextFieldNavigationDisabler)
                if (EventSystem.current != null)
                {
                    EventSystem.current.SetSelectedGameObject(null);
                }

                Navigator.Instance.PopScheme();
                _typingSchemePushed = false;
                _typingEndedFrame = -1;
            }
        }

        private ChartDownloadQueue CreateQueue()
        {
            var queue = new ChartDownloadQueue();
            queue.JobChanged += OnJobChanged;
            return queue;
        }

        #endregion

        #region Navigation

        private NavigationScheme BuildScheme()
        {
            if (OnPacksTab)
            {
                return BuildPacksScheme();
            }

            bool results = _focus == Focus.Results;
            var entries = new List<NavigationScheme.Entry>
            {
                results
                    ? new NavigationScheme.Entry(MenuAction.Green, KEY + "Download", () => Guard(DownloadSelected))
                    : new NavigationScheme.Entry(MenuAction.Green, KEY + "ChangeFilter", () => Guard(() => AdjustFilter(1))),
                new NavigationScheme.Entry(MenuAction.Red, "Menu.Common.Back", () => Guard(Back)),
                new NavigationScheme.Entry(MenuAction.Yellow, KEY + "SearchAction", () => Guard(FocusSearchField)),
                new NavigationScheme.Entry(MenuAction.Blue, results ? KEY + "Filters" : KEY + "Results",
                    () => Guard(ToggleFocus)),
                new NavigationScheme.Entry(MenuAction.Orange, KEY + "ChangeFolder", () => Guard(() => ShowFolderPicker())),
            };

            if (results)
            {
                entries.Add(new NavigationScheme.Entry(MenuAction.Select, KEY + "CancelDownload", () => Guard(CancelSelected)));
            }

            entries.Add(new NavigationScheme.Entry(MenuAction.Start, KEY + "SwitchSource", () => Guard(() => SwitchTab(1))));

            entries.Add(new NavigationScheme.Entry(MenuAction.Up, "Menu.Common.Up",
                ctx => Guard(() => Move(-1, ctx.IsRepeat))));
            entries.Add(new NavigationScheme.Entry(MenuAction.Down, "Menu.Common.Down",
                ctx => Guard(() => Move(1, ctx.IsRepeat))));

            if (results)
            {
                // Left/right switch between sources while browsing results (they adjust filters otherwise)
                entries.Add(new NavigationScheme.Entry(MenuAction.Left, KEY + "SwitchSource", () => Guard(() => SwitchTab(-1))));
                entries.Add(new NavigationScheme.Entry(MenuAction.Right, KEY + "SwitchSource", () => Guard(() => SwitchTab(1))));
            }
            else
            {
                entries.Add(new NavigationScheme.Entry(MenuAction.Left, KEY + "ChangeFilter", () => Guard(() => AdjustFilter(-1))));
                entries.Add(new NavigationScheme.Entry(MenuAction.Right, KEY + "ChangeFilter", () => Guard(() => AdjustFilter(1))));
            }

            return new NavigationScheme(entries, null);
        }

        private NavigationScheme BuildPacksScheme()
        {
            var entries = new List<NavigationScheme.Entry>
            {
                new(MenuAction.Green, KEY + "OpenInBrowser", () => Guard(_packs.OpenSelected)),
                new(MenuAction.Red, "Menu.Common.Back", () => Guard(Back)),
                new(MenuAction.Yellow, KEY + "SearchAction", () => Guard(FocusSearchField)),
                new(MenuAction.Blue, KEY + "Packs.NextSection", () => Guard(() => _packs.JumpSection(1))),
                new(MenuAction.Orange, KEY + "Packs.OpenSheet", () => Guard(_packs.OpenSheet)),
                new(MenuAction.Select, KEY + "Packs.Reload", () => Guard(_packs.Reload)),
                new(MenuAction.Start, KEY + "SwitchSource", () => Guard(() => SwitchTab(1))),
                new(MenuAction.Up, "Menu.Common.Up", ctx => Guard(() => _packs.Move(-1, ctx.IsRepeat))),
                new(MenuAction.Down, "Menu.Common.Down", ctx => Guard(() => _packs.Move(1, ctx.IsRepeat))),
                new(MenuAction.Left, KEY + "SwitchSource", () => Guard(() => SwitchTab(-1))),
                new(MenuAction.Right, KEY + "SwitchSource", () => Guard(() => SwitchTab(1))),
            };

            return new NavigationScheme(entries, null);
        }

        #region Tabs

        private int TabCount => _sources.Length + 1;
        private bool OnPacksTab => _tab == _sources.Length;

        /// <summary>The searchable source of the current tab (null on the Packs tab).</summary>
        private IChartSource CurrentSource => OnPacksTab ? null : _sources[_tab];

        private void SwitchTab(int direction)
        {
            SelectTab(Wrap(_tab + direction, TabCount));
        }

        private void SelectTab(int tab)
        {
            if (tab == _tab) return;

            _tab = tab;
            SetFocus(Focus.Results);
            ApplyTab();

            if (!OnPacksTab)
            {
                // Results of the other source would be misleading; show the new ones once tabs stop changing
                _searchCts?.Cancel();
                _query = BuildQuery();
                _searchSource = CurrentSource;
                _lastPage = null;
                _searchError = null;
                ClearResults();
                _resultsStatus.text = Localize.KeyFormat(KEY + "Searching", _searchSource.Name);
            }

            _pendingSearchAt = Time.unscaledTime + FILTER_SEARCH_DELAY;
            _schemeDirty = true;
        }

        /// <summary>Shows the panels, chips and tab highlight of the current tab.</summary>
        private void ApplyTab()
        {
            bool packs = OnPacksTab;
            _filterRow.SetActive(!packs);
            _searchBody.SetActive(!packs);
            _packs.gameObject.SetActive(packs);

            if (packs)
            {
                _filterGroup.ClearSelection();
                _packs.SetFilter(_searchInput.text);
            }

            if (_searchInput.placeholder is TMP_Text placeholder)
            {
                placeholder.text = Localize.Key(KEY + (packs ? "Packs.FilterPlaceholder" : "SearchPlaceholder"));
            }

            for (int i = 0; i < _tabButtons.Count; i++)
            {
                var (button, label) = _tabButtons[i];
                DownloadMenuUi.SetButtonColor(button, label,
                    i == _tab ? MenuData.Colors.BrightButton : DownloadMenuUi.ChipColor);
            }

            UpdateChipLabels();
        }

        #endregion

        private void Guard(Action action)
        {
            // The folder browser draws over the menu without taking the navigation scheme
            if (FileBrowser.IsOpen || !isActiveAndEnabled) return;
            action();
        }

        /// <summary>Swaps our scheme for one matching the focus (the help bar labels change with it).</summary>
        private void RebuildScheme()
        {
            // Only while our scheme is on top: never pop a dialog's or the typing scheme
            if (!_schemePushed || _typingSchemePushed || FileBrowser.IsOpen || DialogManager.Instance.IsDialogShowing)
            {
                _schemeDirty = _schemePushed;
                return;
            }

            _schemeDirty = false;
            Navigator.Instance.PopScheme();
            Navigator.Instance.PushScheme(BuildScheme());
        }

        private void SetFocus(Focus focus)
        {
            if (_focus == focus) return;
            _focus = focus;

            if (focus == Focus.Filters)
            {
                if (_filterGroup.SelectedIndex == null)
                {
                    _filterGroup.SelectAt(Mathf.Clamp(_lastFilterIndex, 0, _chipLabels.Count - 1));
                }
            }
            else
            {
                _lastFilterIndex = _filterGroup.SelectedIndex ?? _lastFilterIndex;
                _filterGroup.ClearSelection();

                if (_resultsGroup.SelectedIndex == null && _rows.Count > 0)
                {
                    _resultsGroup.SelectFirst();
                }
            }

            RebuildScheme();
        }

        private void ToggleFocus()
        {
            SetFocus(_focus == Focus.Results ? Focus.Filters : Focus.Results);
        }

        private void Move(int direction, bool isRepeat)
        {
            if (_focus == Focus.Results && direction > 0 && _rows.Count > 0 &&
                _resultsGroup.SelectedIndex == _rows.Count - 1 && _lastPage is { HasNext: true })
            {
                // At the end with more to come: load instead of wrapping to the top
                LoadMore();
                return;
            }

            var group = _focus == Focus.Results ? _resultsGroup : _filterGroup;
            if (direction < 0)
            {
                group.SelectPrevious(isRepeat);
            }
            else
            {
                group.SelectNext(isRepeat);
            }
        }

        private void Back()
        {
            if (_focus == Focus.Filters)
            {
                SetFocus(Focus.Results);
                return;
            }

            int pending = _queue.PendingCount;
            if (pending == 0)
            {
                Leave();
                return;
            }

            var dialog = DialogManager.Instance.ShowMessage(Localize.Key(KEY + "LeaveTitle"),
                Localize.KeyFormat(KEY + "LeaveMessage", pending));
            dialog.ClearButtons();
            dialog.AddDialogButton(KEY + "Stay", MenuData.Colors.CancelButton,
                () => DialogManager.Instance.ClearDialog());
            dialog.AddDialogButton(KEY + "CancelAndLeave", MenuData.Colors.ConfirmButton, () =>
            {
                DialogManager.Instance.ClearDialog();
                Leave();
            });
        }

        private void Leave()
        {
            _queue.CancelAll();
            _pendingSearchAt = -1f;

            var refresh = _refreshLibrary;
            bool downloaded = _downloadedAny;
            _downloadedAny = false;

            MenuManager.Instance.PopMenu();

            if (downloaded && refresh != null)
            {
                RunRefresh(refresh).Forget();
            }
        }

        private static async UniTaskVoid RunRefresh(Func<UniTask> refresh)
        {
            try
            {
                await refresh();
            }
            catch (Exception ex)
            {
                YargLogger.LogException(ex, "Song rescan after chart download failed");
                ToastManager.ToastError(Localize.KeyFormat(KEY + "RescanFailed", ex.Message));
            }
        }

        private void FocusSearchField()
        {
            FocusSearchFieldNextFrame().Forget();
        }

        private async UniTaskVoid FocusSearchFieldNextFrame()
        {
            // Let the key press that asked for this pass first, so it isn't typed into the box
            await UniTask.NextFrame();
            if (this == null || !isActiveAndEnabled) return;

            _searchInput.Select();
            _searchInput.ActivateInputField();
        }

        private void OnResultSelectionChanged(NavigatableBehaviour selected, SelectionOrigin origin)
        {
            if (selected == null)
            {
                UpdateDetails();
                return;
            }

            if (origin == SelectionOrigin.Mouse)
            {
                SetFocus(Focus.Results);
            }
            else if (origin == SelectionOrigin.Navigation)
            {
                DownloadMenuUi.ScrollTo(_resultsScroll, (RectTransform) selected.transform);
            }

            UpdateDetails();

            if (_resultsGroup.SelectedIndex is { } index && index >= _rows.Count - LOAD_MORE_THRESHOLD)
            {
                LoadMore();
            }
        }

        private void OnFilterSelectionChanged(NavigatableBehaviour selected, SelectionOrigin origin)
        {
            if (selected != null && origin == SelectionOrigin.Mouse)
            {
                SetFocus(Focus.Filters);
            }
        }

        #endregion

        #region Build

        private void Build()
        {
            DownloadMenuUi.LoadFonts();
            var colors = MenuData.Colors;

            // Leaves room for the help bar at the bottom
            var root = DownloadMenuUi.Rect("Root", transform).Fill(80, 36, 80, 110);

            var title = DownloadMenuUi.Text("Title", root, 46, colors.BrightText, TextAlignmentOptions.MidlineLeft,
                DownloadMenuUi.Bold);
            title.rectTransform.TopStrip(0, 60);
            title.text = Localize.Key(KEY + "Title");

            BuildTabs(root);
            BuildSearchRow(root);
            BuildFilterRow(root);

            var body = DownloadMenuUi.Rect("Body", root).Fill(0, 200, 0, 0);
            _searchBody = body.gameObject;
            BuildResults(body);
            BuildDetails(body);

            // The Packs tab replaces the filters and the results/details below the search box
            var packsArea = DownloadMenuUi.Rect("Packs Area", root).Fill(0, 140, 0, 0);
            _packs = ChartPacksPanel.Create(packsArea);
            _packs.Clicked += () => SetFocus(Focus.Results);

            ApplyTab();
        }

        /// <summary>Source tabs, right-aligned on the title row: Encore | RhythmVerse | Packs.</summary>
        private void BuildTabs(RectTransform root)
        {
            var row = DownloadMenuUi.Rect("Tabs", root);
            row.anchorMin = new Vector2(1f, 1f);
            row.anchorMax = new Vector2(1f, 1f);
            row.pivot = new Vector2(1f, 1f);
            row.anchoredPosition = new Vector2(0f, -6f);
            row.sizeDelta = new Vector2(720f, 48f);

            var layout = row.gameObject.AddComponent<HorizontalLayoutGroup>();
            layout.spacing = 8;
            layout.childAlignment = TextAnchor.MiddleRight;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = true;

            for (int i = 0; i < TabCount; i++)
            {
                int tab = i;
                var button = DownloadMenuUi.Button("Tab " + i, row, DownloadMenuUi.ChipColor, 22,
                    () => Guard(() => SelectTab(tab)), out var label);
                DownloadMenuUi.Layout(button, preferredWidth: 220);
                label.text = i < _sources.Length ? _sources[i].Name : Localize.Key(KEY + "Packs.Tab");
                _tabButtons.Add((button, label));
            }
        }

        private void BuildSearchRow(RectTransform root)
        {
            var row = DownloadMenuUi.Rect("Search Row", root).TopStrip(72, 56);
            var layout = row.gameObject.AddComponent<HorizontalLayoutGroup>();
            layout.spacing = 12;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = true;

            _searchInput = DownloadMenuUi.InputField("Search Field", row, 26, Localize.Key(KEY + "SearchPlaceholder"));
            DownloadMenuUi.Layout(_searchInput, flexibleWidth: 1);
            _searchInput.onSubmit.AddListener(_ => SubmitSearch());
            // The packs list filters as you type (locally, no requests)
            _searchInput.onValueChanged.AddListener(text =>
            {
                if (OnPacksTab) _packs.SetFilter(text);
            });

            var button = DownloadMenuUi.Button("Search Button", row, MenuData.Colors.BrightButton, 24, SubmitSearch,
                out var label);
            label.text = Localize.Key(KEY + "Search");
            DownloadMenuUi.Layout(button, preferredWidth: 200);
        }

        private void BuildFilterRow(RectTransform root)
        {
            var row = DownloadMenuUi.Rect("Filter Row", root).TopStrip(140, 46);
            _filterRow = row.gameObject;
            var layout = row.gameObject.AddComponent<HorizontalLayoutGroup>();
            layout.spacing = 10;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = true;

            _filterGroup = row.gameObject.AddComponent<NavigationGroup>();
            _filterGroup.SelectionChanged += OnFilterSelectionChanged;

            AddChip(row, 260, AdjustInstrument);
            AddChip(row, 290, AdjustMinDifficulty);
            AddChip(row, 290, AdjustMaxDifficulty);
            AddChip(row, 260, AdjustLength);
            // "Search in" for Encore, "Sort" for RhythmVerse (it searches every field at once)
            AddChip(row, 280, AdjustLastChip);
        }

        private void AddChip(RectTransform row, float width, Action<int> adjust)
        {
            var background = DownloadMenuUi.Panel("Filter", row, DownloadMenuUi.ChipColor, true);
            DownloadMenuUi.Layout(background, preferredWidth: width);

            var selected = DownloadMenuUi.Panel("Selected", background.transform, DownloadMenuUi.SelectedColor);
            selected.rectTransform.Fill();
            selected.gameObject.SetActive(false);

            var label = DownloadMenuUi.Text("Label", background.transform, 21, MenuData.Colors.BrightText,
                TextAlignmentOptions.Center, DownloadMenuUi.SemiBold);
            label.rectTransform.Fill(10, 0, 10, 0);

            var item = background.gameObject.AddComponent<DownloadNavItem>();
            item.SetSelectedVisual(selected.gameObject);
            item.ConfirmOnClick = true;
            item.Confirmed = () => adjust(1);
            item.Adjusted = adjust;
            _filterGroup.AddNavigatable(item);

            _chipLabels.Add(label);
        }

        private void BuildResults(RectTransform body)
        {
            var left = DownloadMenuUi.Rect("Results", body);
            left.anchorMin = new Vector2(0f, 0f);
            left.anchorMax = new Vector2(0.6f, 1f);
            left.offsetMin = Vector2.zero;
            left.offsetMax = new Vector2(-10f, 0f);

            _resultsStatus = DownloadMenuUi.Text("Status", left, 21, DownloadMenuUi.DimText);
            _resultsStatus.rectTransform.TopStrip(0, 34, 6, 6);

            var panel = DownloadMenuUi.Panel("List", left, DownloadMenuUi.PanelColor);
            panel.rectTransform.Fill(0, 40, 0, 0);

            _resultsScroll = DownloadMenuUi.ScrollView("Scroll", panel.transform, out _resultsContent);
            ((RectTransform) _resultsScroll.transform).Fill(6, 6, 6, 6);

            _resultsGroup = _resultsScroll.gameObject.AddComponent<NavigationGroup>();
            _resultsGroup.SelectionChanged += OnResultSelectionChanged;
        }

        private void BuildDetails(RectTransform body)
        {
            var colors = MenuData.Colors;

            var right = DownloadMenuUi.Panel("Details", body, DownloadMenuUi.PanelColor).rectTransform;
            right.anchorMin = new Vector2(0.6f, 0f);
            right.anchorMax = new Vector2(1f, 1f);
            right.offsetMin = new Vector2(10f, 0f);
            right.offsetMax = Vector2.zero;

            // Album art, or a placeholder
            var artFrame = DownloadMenuUi.Panel("Art Frame", right, new Color(1f, 1f, 1f, 0.06f));
            artFrame.rectTransform.TopLeft(20, 20, 200, 200);

            _artPlaceholder = DownloadMenuUi.Rect("Placeholder", artFrame.transform).Fill().gameObject;
            _artPlaceholderText = DownloadMenuUi.Text("Text", _artPlaceholder.transform, 18, DownloadMenuUi.DimText,
                TextAlignmentOptions.Center);
            _artPlaceholderText.rectTransform.Fill(10, 10, 10, 10);
            _artPlaceholderText.textWrappingMode = TextWrappingModes.Normal;

            var artRect = DownloadMenuUi.Rect("Art", artFrame.transform).Fill();
            _art = artRect.gameObject.AddComponent<RawImage>();
            _art.raycastTarget = false;
            _art.enabled = false;

            // Song info, right of the art
            _info = DownloadMenuUi.Text("Info", right, 21, colors.BrightText, TextAlignmentOptions.TopLeft);
            _info.rectTransform.TopStrip(16, 214, 240, 20);
            _info.textWrappingMode = TextWrappingModes.Normal;

            // Per-part difficulty
            _parts = DownloadMenuUi.Text("Parts", right, 19, colors.BrightText, TextAlignmentOptions.TopLeft);
            _parts.rectTransform.TopStrip(240, 132, 20, 20);
            _parts.textWrappingMode = TextWrappingModes.Normal;

            // Destination folder, right above the download button so it's a deliberate choice
            _folderLabel = DownloadMenuUi.Text("Folder", right, 19, colors.BrightText);
            _folderLabel.rectTransform.TopStrip(380, 48, 20, 230);
            _folderLabel.textWrappingMode = TextWrappingModes.Normal;

            var changeFolder = DownloadMenuUi.Button("Change Folder", right, colors.BrightButton, 20,
                () => Guard(() => ShowFolderPicker()), out var changeLabel);
            ((RectTransform) changeFolder.transform).TopRight(20, 384, 200, 40);
            changeLabel.text = Localize.Key(KEY + "ChangeFolder");

            _downloadButton = DownloadMenuUi.Button("Download", right, colors.ConfirmButton, 26,
                () => Guard(OnDownloadButton), out _downloadLabel);
            ((RectTransform) _downloadButton.transform).TopLeft(20, 438, 250, 56);

            // Hosts the game can't download from (and any chart's page), in the system browser
            _browserButton = DownloadMenuUi.Button("Open in Browser", right, colors.BrightButton, 20,
                () => Guard(OnBrowserButton), out _browserLabel);
            ((RectTransform) _browserButton.transform).TopLeft(280, 438, 200, 56);

            _downloadState = DownloadMenuUi.Text("Download State", right, 17, DownloadMenuUi.DimText);
            _downloadState.rectTransform.TopStrip(434, 64, 494, 16);
            _downloadState.textWrappingMode = TextWrappingModes.Normal;

            BuildQueue(right);
        }

        private void BuildQueue(RectTransform right)
        {
            var queue = DownloadMenuUi.Panel("Queue", right, new Color(1f, 1f, 1f, 0.05f)).rectTransform;
            queue.anchorMin = new Vector2(0f, 0f);
            queue.anchorMax = new Vector2(1f, 0f);
            queue.pivot = new Vector2(0.5f, 0f);
            queue.offsetMin = new Vector2(20f, 20f);
            queue.offsetMax = new Vector2(-20f, 20f + 200f);

            _queueTitle = DownloadMenuUi.Text("Title", queue, 21, MenuData.Colors.BrightText,
                TextAlignmentOptions.MidlineLeft, DownloadMenuUi.SemiBold);
            _queueTitle.rectTransform.TopStrip(6, 30, 12, 12);

            for (int i = 0; i < QUEUE_SLOTS; i++)
            {
                var slotRect = DownloadMenuUi.Rect("Slot " + i, queue).TopStrip(40 + i * 31, 29, 12, 12);

                var text = DownloadMenuUi.Text("Text", slotRect, 18, MenuData.Colors.BrightText);
                text.rectTransform.Fill(0, 0, 44, 0);

                var slot = new QueueSlot { Text = text };
                slot.Cancel = DownloadMenuUi.Button("Cancel", slotRect, MenuData.Colors.CancelButton, 16, () =>
                {
                    if (slot.Job != null) _queue.Cancel(slot.Job);
                }, out var x);
                x.text = "X";
                ((RectTransform) slot.Cancel.transform).TopRight(0, 1, 36, 27);

                _queueSlots[i] = slot;
            }
        }

        private RowView CreateRow(RemoteChart chart)
        {
            // Inactive while the navigatable is set up (its Awake needs the selected visual)
            var rect = DownloadMenuUi.Rect("Row", _resultsContent);
            rect.gameObject.SetActive(false);

            var background = rect.gameObject.AddComponent<Image>();
            background.color = _rows.Count % 2 == 0 ? DownloadMenuUi.RowColor : DownloadMenuUi.RowAltColor;
            DownloadMenuUi.Layout(background, preferredHeight: 70);

            var progress = DownloadMenuUi.Panel("Progress", rect, WithAlpha(MenuData.Colors.ConfirmButton, 0.3f));
            var progressRect = progress.rectTransform;
            progressRect.anchorMin = Vector2.zero;
            progressRect.anchorMax = new Vector2(0f, 1f);
            progressRect.offsetMin = Vector2.zero;
            progressRect.offsetMax = Vector2.zero;

            var selected = DownloadMenuUi.Panel("Selected", rect, DownloadMenuUi.SelectedColor);
            selected.rectTransform.Fill();
            selected.gameObject.SetActive(false);

            var row = new RowView { Chart = chart, Rect = rect, Progress = progressRect };

            row.Title = DownloadMenuUi.Text("Title", rect, 25, MenuData.Colors.BrightText);
            row.Title.rectTransform.Fill(16, 6, 330, 36);

            row.Sub = DownloadMenuUi.Text("Sub", rect, 19, DownloadMenuUi.DimText);
            row.Sub.rectTransform.Fill(16, 38, 330, 6);

            row.Status = DownloadMenuUi.Text("Status", rect, 20, MenuData.Colors.BrightText,
                TextAlignmentOptions.MidlineRight, DownloadMenuUi.SemiBold);
            row.Status.rectTransform.TopRight(150, 0, 170, 70);

            row.Action = DownloadMenuUi.Button("Action", rect, MenuData.Colors.ConfirmButton, 19,
                () => Guard(() => OnRowAction(row)), out row.ActionLabel);
            ((RectTransform) row.Action.transform).TopRight(12, 14, 128, 42);

            row.Item = rect.gameObject.AddComponent<DownloadNavItem>();
            row.Item.SetSelectedVisual(selected.gameObject);
            row.Item.ConfirmOnClick = false;
            row.Item.Confirmed = () => Guard(DownloadSelected);
            row.Item.SelectedChanged = _ => UpdateRow(row);

            rect.gameObject.SetActive(true);
            _resultsGroup.AddNavigatable(row.Item);

            UpdateRow(row);
            return row;
        }

        private static Color WithAlpha(Color color, float alpha)
        {
            color.a = alpha;
            return color;
        }

        #endregion

        #region Filters

        private void UpdateChipLabels()
        {
            string any = Localize.Key(KEY + "Any");

            _chipLabels[0].text = Localize.KeyFormat(KEY + "FilterInstrument",
                Localize.Key(KEY + "Instrument." + _instrument));
            _chipLabels[1].text = Localize.KeyFormat(KEY + "FilterMinDifficulty",
                _minDifficulty?.ToString() ?? any);
            _chipLabels[2].text = Localize.KeyFormat(KEY + "FilterMaxDifficulty",
                _maxDifficulty?.ToString() ?? any);
            _chipLabels[3].text = Localize.KeyFormat(KEY + "FilterLength",
                Localize.Key(KEY + "LengthRange." + LengthPresets[_lengthIndex].Key));
            _chipLabels[4].text = LastChipIsSort
                ? Localize.KeyFormat(KEY + "FilterSort", Localize.Key(KEY + "Sort." + EffectiveSort))
                : Localize.KeyFormat(KEY + "FilterTextField", Localize.Key(KEY + "TextField." + _textField));
        }

        /// <summary>Sources with sort options (RhythmVerse) search every field, so the chip sorts instead.</summary>
        private bool LastChipIsSort => CurrentSource is { Sorts: { Count: > 1 } };

        private ChartSort EffectiveSort =>
            CurrentSource != null && Contains(CurrentSource.Sorts, _sort) ? _sort : ChartSort.Default;

        private void AdjustLastChip(int direction)
        {
            if (LastChipIsSort)
            {
                var sorts = CurrentSource.Sorts;
                int index = Math.Max(0, IndexOf(sorts, EffectiveSort));
                _sort = sorts[Wrap(index + direction, sorts.Count)];
                OnFilterChanged();
            }
            else
            {
                AdjustTextField(direction);
            }
        }

        private static bool Contains<T>(IReadOnlyList<T> list, T value) => IndexOf(list, value) >= 0;

        private static int IndexOf<T>(IReadOnlyList<T> list, T value)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (EqualityComparer<T>.Default.Equals(list[i], value)) return i;
            }
            return -1;
        }

        private void AdjustFilter(int direction)
        {
            if (_filterGroup.SelectedBehaviour is DownloadNavItem item)
            {
                item.Adjust(direction);
            }
        }

        private void AdjustInstrument(int direction)
        {
            _instrument = Cycle(InstrumentCycle, _instrument, direction);
            OnFilterChanged();
        }

        private void AdjustTextField(int direction)
        {
            var fields = CurrentSource?.TextFields;
            do
            {
                _textField = Cycle(TextFieldCycle, _textField, direction);
            } while (fields is { Count: > 0 } && !Contains(fields, _textField) && _textField != ChartTextField.Any);
            OnFilterChanged();
        }

        private void AdjustLength(int direction)
        {
            _lengthIndex = Wrap(_lengthIndex + direction, LengthPresets.Length);
            OnFilterChanged();
        }

        private void AdjustMinDifficulty(int direction)
        {
            _minDifficulty = CycleDifficulty(_minDifficulty, direction);
            if (_minDifficulty.HasValue && _maxDifficulty < _minDifficulty)
            {
                _maxDifficulty = _minDifficulty;
            }
            OnFilterChanged();
        }

        private void AdjustMaxDifficulty(int direction)
        {
            _maxDifficulty = CycleDifficulty(_maxDifficulty, direction);
            if (_maxDifficulty.HasValue && _minDifficulty > _maxDifficulty)
            {
                _minDifficulty = _maxDifficulty;
            }
            OnFilterChanged();
        }

        /// <summary>Any -> 0 -> 1 ... -> 6 -> Any.</summary>
        private static int? CycleDifficulty(int? value, int direction)
        {
            int index = Wrap((value ?? -1) + 1 + direction, MAX_DIFFICULTY + 2);
            return index == 0 ? null : index - 1;
        }

        private static T Cycle<T>(T[] values, T current, int direction)
        {
            int index = Array.IndexOf(values, current);
            return values[Wrap(index + direction, values.Length)];
        }

        private static int Wrap(int value, int count)
        {
            return ((value % count) + count) % count;
        }

        private void OnFilterChanged()
        {
            UpdateChipLabels();
            // Filters are cycled one step at a time, so search once the player stops changing them
            _pendingSearchAt = Time.unscaledTime + FILTER_SEARCH_DELAY;
        }

        #endregion

        #region Search

        private ChartSearchQuery BuildQuery()
        {
            var length = LengthPresets[_lengthIndex];
            var source = CurrentSource;
            return new ChartSearchQuery
            {
                Text = _searchInput.text?.Trim() ?? string.Empty,
                // Options the source doesn't offer fall back to their defaults
                TextField = source != null && Contains(source.TextFields, _textField) ? _textField : ChartTextField.Any,
                Sort = source != null && Contains(source.Sorts, _sort) ? _sort : ChartSort.Default,
                Instrument = _instrument,
                MinDifficulty = _minDifficulty,
                MaxDifficulty = _maxDifficulty,
                MinLengthMinutes = length.Min,
                MaxLengthMinutes = length.Max,
                Page = 1,
            };
        }

        private void SubmitSearch()
        {
            if (FileBrowser.IsOpen || DialogManager.Instance.IsDialogShowing) return;

            _searchInput.DeactivateInputField();
            if (OnPacksTab)
            {
                _packs.SetFilter(_searchInput.text);
                return;
            }

            StartSearch();
            SetFocus(Focus.Results);
        }

        private void StartSearch()
        {
            _pendingSearchAt = -1f;
            if (OnPacksTab) return;

            _searchCts?.Cancel();
            _searchCts?.Dispose();
            _searchCts = new CancellationTokenSource();

            _searchSource = CurrentSource;
            _query = BuildQuery();
            _lastPage = null;
            _searchError = null;
            ClearResults();

            RunSearch(_query, false, _searchCts.Token).Forget();
        }

        private void LoadMore()
        {
            if (_searching || _searchError != null || _lastPage is not { HasNext: true } || _searchCts == null)
            {
                return;
            }

            RunSearch(_query.WithPage(_lastPage.Page + 1), true, _searchCts.Token).Forget();
        }

        private async UniTaskVoid RunSearch(ChartSearchQuery query, bool append, CancellationToken token)
        {
            _searching = true;
            UpdateResultsStatus();

            try
            {
                var page = await _searchSource.SearchAsync(query, token);
                if (token.IsCancellationRequested || this == null) return;

                _lastPage = page;
                foreach (var chart in page.Charts)
                {
                    // Sources sometimes list the same chart twice (results come from one source at a time)
                    if (_rowsById.ContainsKey(chart.Id)) continue;

                    var row = CreateRow(chart);
                    _rows.Add(row);
                    _rowsById[chart.Id] = row;
                }

                if (!append && _rows.Count > 0 && _focus == Focus.Results)
                {
                    _resultsGroup.SelectFirst();
                }
            }
            catch (OperationCanceledException)
            {
                // A newer search replaced this one
            }
            catch (Exception ex)
            {
                if (!token.IsCancellationRequested)
                {
                    if (ex is not ChartSourceException)
                    {
                        YargLogger.LogException(ex, "Chart search failed");
                    }

                    _searchError = ex.Message;
                }
            }
            finally
            {
                if (!token.IsCancellationRequested && this != null)
                {
                    _searching = false;
                    UpdateResultsStatus();
                }
            }
        }

        private void ClearResults()
        {
            _searching = false;
            _resultsGroup.ClearNavigatables();
            foreach (var row in _rows)
            {
                Destroy(row.Rect.gameObject);
            }

            _rows.Clear();
            _rowsById.Clear();
            _resultsScroll.verticalNormalizedPosition = 1f;
            UpdateDetails();
        }

        private void UpdateResultsStatus()
        {
            if (_searchError != null)
            {
                _resultsStatus.text = $"<color={FAILED_COLOR}>" +
                    Localize.KeyFormat(KEY + "SearchFailed", Plain(_searchError)) + "</color>";
                return;
            }

            string sourceName = _searchSource?.Name ?? string.Empty;
            if (_lastPage == null)
            {
                _resultsStatus.text = _searching ? Localize.KeyFormat(KEY + "Searching", sourceName) : string.Empty;
                return;
            }

            var sb = new StringBuilder();
            sb.Append(_lastPage.Found == 0
                ? Localize.Key(KEY + "NoResults")
                : Localize.KeyFormat(KEY + "ResultsCountFrom", _lastPage.Found.ToString("N0"),
                    _searchSource?.Website ?? sourceName));

            if (_query.Sort != ChartSort.Default)
            {
                sb.Append("  -  ").Append(Localize.Key(KEY + "SortedBy." + _query.Sort));
            }
            else if (!_query.HasText && !_query.HasRangeFilters && _query.Instrument == ChartInstrumentFilter.Any)
            {
                sb.Append("  -  ").Append(Localize.Key(KEY + "NewestFirst"));
            }

            if (_searching)
            {
                sb.Append("  -  ").Append(Localize.Key(KEY + "LoadingMore"));
            }

            // Filters the source applied only approximately, or not at all
            if (_searchSource != null)
            {
                foreach (string note in _searchSource.GetQueryNotes(_query))
                {
                    sb.Append($"\n<color={OTHER_CHART_COLOR}>").Append(Localize.Key(KEY + note)).Append("</color>");
                }
            }

            _resultsStatus.text = sb.ToString();
        }

        #endregion

        #region Rows and details

        private RowView SelectedRow =>
            _resultsGroup != null && _resultsGroup.SelectedIndex is { } index && index >= 0 && index < _rows.Count
                ? _rows[index]
                : null;

        private RemoteChart SelectedChart => SelectedRow?.Chart;

        private void RefreshAllRows()
        {
            foreach (var row in _rows)
            {
                UpdateRow(row);
            }
        }

        private void UpdateRow(RowView row)
        {
            var chart = row.Chart;

            row.Title.text = "<b>" + Plain(chart.Name) + "</b>   <alpha=#AA>" + Plain(chart.Artist);

            var sb = new StringBuilder();
            if (ChartNaming.Clean(chart.Charter).Length > 0)
            {
                sb.Append(Plain(chart.Charter)).Append("   |   ");
            }
            sb.Append(ChartNaming.FormatLength(chart.LengthMs));
            if (!chart.CanDownload)
            {
                sb.Append("   |   <alpha=#AA>").Append(Localize.Key(KEY + "BrowserOnly")).Append("<alpha=#FF>");
            }
            if (_library.Match(chart) != LibraryMatch.None)
            {
                AppendLibraryMark(sb.Append("   |   "), chart);
            }
            row.Sub.text = sb.ToString();

            var job = _queue?.Find(chart);
            float progress = 0f;
            string status = string.Empty;
            string action = null;
            bool cancelAction = false;

            switch (job?.State)
            {
                case ChartDownloadState.Queued:
                    status = Localize.Key(KEY + "Queued");
                    action = Localize.Key(KEY + "Cancel");
                    cancelAction = true;
                    break;
                case ChartDownloadState.Downloading:
                    progress = job.Progress;
                    status = Localize.Percent(job.Progress);
                    action = Localize.Key(KEY + "Cancel");
                    cancelAction = true;
                    break;
                case ChartDownloadState.Done:
                    status = $"<color={IN_LIBRARY_COLOR}>" + Localize.Key(KEY + "Downloaded") + "</color>";
                    break;
                case ChartDownloadState.Failed:
                    status = $"<color={FAILED_COLOR}>" + Localize.Key(KEY + "Failed") + "</color>";
                    if (row.Item != null && row.Item.Selected) action = Localize.Key(KEY + "Retry");
                    break;
                default:
                    if (row.Item != null && row.Item.Selected)
                    {
                        action = Localize.Key(KEY + (chart.CanDownload ? "Download" : "Browser"));
                    }
                    break;
            }

            if (job is { State: ChartDownloadState.Done, NeedsManualExtraction: true })
            {
                status = $"<color={OTHER_CHART_COLOR}>" + Localize.Key(KEY + "ExtractNeeded") + "</color>";
            }

            row.Status.text = status;
            row.Progress.anchorMax = new Vector2(progress, 1f);

            row.Action.gameObject.SetActive(action != null);
            if (action != null)
            {
                row.ActionLabel.text = action;
                DownloadMenuUi.SetButtonColor(row.Action, row.ActionLabel,
                    cancelAction ? MenuData.Colors.CancelButton : MenuData.Colors.ConfirmButton);
            }
        }

        private void AppendLibraryMark(StringBuilder sb, RemoteChart chart)
        {
            switch (_library.Match(chart))
            {
                case LibraryMatch.SameChart:
                    sb.Append($"<color={IN_LIBRARY_COLOR}>").Append(Localize.Key(KEY + "InLibrary")).Append("</color>");
                    break;
                case LibraryMatch.SameSong:
                    sb.Append($"<color={OTHER_CHART_COLOR}>").Append(Localize.Key(KEY + "OtherChartInLibrary"))
                        .Append("</color>");
                    break;
                default:
                    sb.Append("<alpha=#99>").Append(Localize.Key(KEY + "NotInLibrary"));
                    break;
            }
        }

        private void OnRowAction(RowView row)
        {
            int index = _rows.IndexOf(row);
            if (index < 0) return;

            _resultsGroup.SelectAt(index, SelectionOrigin.Mouse);
            SetFocus(Focus.Results);

            var job = _queue.Find(row.Chart);
            if (job is { IsPending: true })
            {
                _queue.Cancel(job);
            }
            else
            {
                DownloadSelected();
            }
        }

        private void UpdateDetails()
        {
            if (_info == null) return;

            var chart = SelectedChart;
            if (chart == null)
            {
                _info.text = "<alpha=#99>" + Localize.Key(KEY + "SelectPrompt");
                _parts.text = string.Empty;
                ScheduleArt(null);
                UpdateDownloadButton();
                return;
            }

            string unknown = Localize.Key(KEY + "Unknown");
            string Or(string s) => ChartNaming.Clean(s).Length > 0 ? Plain(s) : unknown;

            var sb = new StringBuilder();
            sb.Append("<size=30><b>").Append(Plain(chart.Name)).Append("</b></size>\n");
            sb.Append("<size=24>").Append(Plain(chart.Artist)).Append("</size>\n");

            string album = Or(chart.Album);
            if (ChartNaming.Clean(chart.Year).Length > 0)
            {
                album += " (" + Plain(chart.Year) + ")";
            }
            sb.Append(Localize.KeyFormat(KEY + "Album", album)).Append('\n');
            sb.Append(Localize.KeyFormat(KEY + "Genre", Or(chart.Genre))).Append('\n');
            sb.Append(Localize.KeyFormat(KEY + "Charter", Or(chart.Charter))).Append('\n');
            sb.Append(Localize.KeyFormat(KEY + "Length", ChartNaming.FormatLength(chart.LengthMs))).Append('\n');
            if (chart.Source is EncoreChartSource)
            {
                // Only Encore reports video backgrounds
                sb.Append(Localize.KeyFormat(KEY + "Video",
                    Localize.Key(KEY + (chart.HasVideoBackground ? "VideoYes" : "VideoNo")))).Append('\n');
            }
            else
            {
                sb.Append(Localize.KeyFormat(KEY + "File", FormatFile(chart))).Append('\n');
            }
            AppendLibraryMark(sb, chart);
            _info.text = sb.ToString();

            _parts.text = FormatParts(chart);

            ScheduleArt(chart);
            UpdateDownloadButton();
        }

        private static string FormatParts(RemoteChart chart)
        {
            var sb = new StringBuilder();
            sb.Append("<b>").Append(Localize.Key(KEY + "Difficulty")).Append("</b>");

            if (chart.Parts.Count == 0)
            {
                sb.Append("\n<alpha=#99>").Append(Localize.Key(KEY + "NoParts"));
                return sb.ToString();
            }

            // Three columns
            for (int i = 0; i < chart.Parts.Count; i++)
            {
                var part = chart.Parts[i];
                int column = i % 3;
                if (column == 0) sb.Append('\n');
                sb.Append("<pos=").Append(column * 33).Append("%>");
                sb.Append(Localize.Key(KEY + "PartName." + part.Part)).Append(": <b>").Append(part.Difficulty)
                    .Append("</b>");
            }

            return sb.ToString();
        }

        /// <summary>"Rock Band 3 (CON) - 14.5 MB - dropbox.com", whatever of it is known.</summary>
        private static string FormatFile(RemoteChart chart)
        {
            var parts = new List<string>();
            if (chart.FormatLabel.Length > 0) parts.Add(Plain(chart.FormatLabel));
            if (chart.SizeBytes is > 0)
            {
                parts.Add((chart.SizeBytes.Value / (1024.0 * 1024.0)).ToString("0.0") + " MB");
            }
            parts.Add(chart.Host.Length > 0 ? Plain(chart.Host) : Plain(chart.Source?.Website ?? string.Empty));
            if (!chart.CanDownload)
            {
                parts.Add(Localize.Key(KEY + "BrowserOnly"));
            }
            return string.Join("  -  ", parts);
        }

        private void UpdateDownloadButton()
        {
            if (_downloadButton == null) return;

            var chart = SelectedChart;
            var job = chart != null ? _queue?.Find(chart) : null;

            _downloadButton.interactable = chart != null;

            bool hasPage = chart != null && RhythmVerseLinks.IsWebUrl(chart.BrowserUrl);
            _browserButton.gameObject.SetActive(hasPage && !(job is { State: ChartDownloadState.Done, NeedsManualExtraction: true }));
            _browserLabel.text = Localize.Key(KEY + "OpenInBrowser");

            string label;
            Color color;
            string state = string.Empty;

            if (chart == null)
            {
                label = Localize.Key(KEY + "Download");
                color = MenuData.Colors.DeactivatedButton;
            }
            else if (!chart.CanDownload && job is not { IsPending: true })
            {
                // Hosts that need a browser visit (MediaFire, MEGA, folders, store pages): the main action opens it
                _browserButton.gameObject.SetActive(false);
                label = Localize.Key(KEY + "OpenInBrowser");
                color = hasPage ? MenuData.Colors.ConfirmButton : MenuData.Colors.DeactivatedButton;
                _downloadButton.interactable = hasPage;
                state = Localize.KeyFormat(KEY + "BrowserOnlyHint",
                    Plain(chart.Host.Length > 0 ? chart.Host : chart.Source?.Website ?? string.Empty));
            }
            else if (job is { State: ChartDownloadState.Done, NeedsManualExtraction: true })
            {
                // Saved as .rar/.7z: point at the file so it can be extracted
                label = Localize.Key(KEY + "DownloadAgain");
                color = MenuData.Colors.ConfirmButton;
                _browserButton.gameObject.SetActive(true);
                _browserLabel.text = Localize.Key(KEY + "ShowFile");
                state = $"<color={OTHER_CHART_COLOR}>" +
                    Localize.KeyFormat(KEY + "ExtractHint", Plain(Path.GetFileName(job.FinalPath))) + "</color>";
            }
            else if (job is { IsPending: true })
            {
                label = Localize.Key(KEY + "CancelDownload");
                color = MenuData.Colors.CancelButton;
                state = job.State == ChartDownloadState.Queued
                    ? Localize.Key(KEY + "Queued")
                    : Localize.KeyFormat(KEY + "DownloadingPercent", Localize.Percent(job.Progress));
            }
            else
            {
                color = MenuData.Colors.ConfirmButton;
                switch (job?.State)
                {
                    case ChartDownloadState.Done:
                        label = Localize.Key(KEY + "DownloadAgain");
                        state = $"<color={IN_LIBRARY_COLOR}>" + Localize.Key(KEY + "Downloaded") + "</color>";
                        break;
                    case ChartDownloadState.Failed:
                        label = Localize.Key(KEY + "Retry");
                        state = $"<color={FAILED_COLOR}>" + Plain(job.Error ?? string.Empty) + "</color>";
                        break;
                    default:
                        label = Localize.Key(KEY + "Download");
                        break;
                }
            }

            _downloadLabel.text = label;
            DownloadMenuUi.SetButtonColor(_downloadButton, _downloadLabel, color);
            _downloadState.text = state;
        }

        #endregion

        #region Album art

        private void ScheduleArt(RemoteChart chart)
        {
            CancelArt();

            if (chart == null)
            {
                ShowArt(null, string.Empty);
                return;
            }

            string none = Localize.Key(KEY + "NoAlbumArt");
            if (string.IsNullOrEmpty(chart.AlbumArtId))
            {
                ShowArt(null, none);
                return;
            }

            if (_artCache.TryGetValue(chart.AlbumArtId, out var cached))
            {
                ShowArt(cached, none);
                return;
            }

            ShowArt(null, string.Empty);
            _artCts = new CancellationTokenSource();
            LoadArt(chart, _artCts.Token).Forget();
        }

        private async UniTaskVoid LoadArt(RemoteChart chart, CancellationToken token)
        {
            try
            {
                // Only for a selection that has settled, so scrolling through the list fetches nothing
                await UniTask.Delay(TimeSpan.FromSeconds(ART_DELAY), ignoreTimeScale: true,
                    cancellationToken: token);

                if (chart.Source == null) return;
                var bytes = await chart.Source.GetAlbumArtAsync(chart, token);
                if (token.IsCancellationRequested || this == null) return;

                Texture2D texture = null;
                if (bytes != null)
                {
                    texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                    if (!texture.LoadImage(bytes, true))
                    {
                        Destroy(texture);
                        texture = null;
                    }
                }

                if (_artCache.Count >= MAX_ART_CACHE)
                {
                    ClearArtCache();
                }

                // Cache misses too, so a chart without art isn't asked for again
                _artCache[chart.AlbumArtId] = texture;

                if (SelectedChart == chart)
                {
                    ShowArt(texture, Localize.Key(KEY + "NoAlbumArt"));
                }
            }
            catch (OperationCanceledException)
            {
                // The selection moved on
            }
            catch (Exception ex)
            {
                YargLogger.LogException(ex, "Could not load chart album art");
            }
        }

        private void ShowArt(Texture2D texture, string placeholder)
        {
            _art.texture = texture;
            _art.enabled = texture != null;
            _artPlaceholder.SetActive(texture == null);
            _artPlaceholderText.text = placeholder;
        }

        private void CancelArt()
        {
            if (_artCts == null) return;
            _artCts.Cancel();
            _artCts.Dispose();
            _artCts = null;
        }

        private void ClearArtCache()
        {
            if (_art != null)
            {
                _art.texture = null;
                _art.enabled = false;
            }

            foreach (var texture in _artCache.Values)
            {
                if (texture != null) Destroy(texture);
            }
            _artCache.Clear();
        }

        #endregion

        #region Downloads

        /// <summary>
        /// Opens <paramref name="url"/> in the system browser; only http(s) links (they come from remote data).
        /// </summary>
        public static void OpenInBrowser(string url)
        {
            if (!RhythmVerseLinks.IsWebUrl(url))
            {
                ToastManager.ToastWarning(Localize.Key(KEY + "NoLink"));
                return;
            }

            Application.OpenURL(url.Trim());
            ToastManager.ToastSuccess(Localize.Key(KEY + "OpenedInBrowser"));
        }

        private void OnBrowserButton()
        {
            var chart = SelectedChart;
            if (chart == null) return;

            if (_queue.Find(chart) is { State: ChartDownloadState.Done, NeedsManualExtraction: true } job &&
                File.Exists(job.FinalPath))
            {
                FileExplorerHelper.OpenToFile(job.FinalPath);
                return;
            }

            OpenInBrowser(chart.BrowserUrl);
        }

        private void OnDownloadButton()
        {
            var chart = SelectedChart;
            if (chart == null) return;

            var job = _queue.Find(chart);
            if (job is { IsPending: true })
            {
                _queue.Cancel(job);
            }
            else
            {
                DownloadSelected();
            }
        }

        private void DownloadSelected()
        {
            var chart = SelectedChart;
            if (chart == null || _queue.Find(chart) is { IsPending: true })
            {
                return;
            }

            if (!chart.CanDownload)
            {
                OpenInBrowser(chart.BrowserUrl);
                return;
            }

            if (string.IsNullOrEmpty(_folder) || !Directory.Exists(_folder))
            {
                // No usable folder yet: pick one, then download
                ShowFolderPicker(folder => Enqueue(chart, folder));
                return;
            }

            Enqueue(chart, _folder);
        }

        private void Enqueue(RemoteChart chart, string folder)
        {
            // A .sng file, a CON file, an archive or (for zips) a folder, depending on what the source serves
            string target = ChartInstaller.GetTargetPath(chart, folder, chart.ExpectedKind);
            string fileName = Path.GetFileName(target);
            if (!ChartInstaller.TargetExists(target))
            {
                _queue.Enqueue(chart, folder);
                return;
            }

            var dialog = DialogManager.Instance.ShowMessage(Localize.Key(KEY + "ExistsTitle"),
                Localize.KeyFormat(KEY + "ExistsMessage", "<noparse>" + fileName + "</noparse>"));
            dialog.ClearButtons();
            dialog.AddDialogButton("Menu.Common.Cancel", MenuData.Colors.CancelButton,
                () => DialogManager.Instance.ClearDialog());
            dialog.AddDialogButton(KEY + "Replace", MenuData.Colors.ConfirmButton, () =>
            {
                DialogManager.Instance.ClearDialog();
                _queue.Enqueue(chart, folder);
            });
        }

        private void CancelSelected()
        {
            var chart = SelectedChart;
            if (chart != null && _queue.Find(chart) is { IsPending: true } job)
            {
                _queue.Cancel(job);
            }
        }

        private void OnJobChanged(ChartDownloadJob job)
        {
            bool stateChanged = !_seenStates.TryGetValue(job, out var previous) || previous != job.State;
            _seenStates[job] = job.State;

            if (stateChanged)
            {
                OnJobStateChanged(job);
            }

            if (_rowsById.TryGetValue(job.Chart.Id, out var row) && ChartDownloadQueue.SameChart(row.Chart, job.Chart))
            {
                UpdateRow(row);
            }

            if (ChartDownloadQueue.SameChart(SelectedChart, job.Chart))
            {
                UpdateDownloadButton();
            }

            RefreshQueuePanel();
        }

        private void OnJobStateChanged(ChartDownloadJob job)
        {
            string name = ChartNaming.Clean(job.Chart.Name);
            switch (job.State)
            {
                case ChartDownloadState.Done when job.NeedsManualExtraction:
                    // YARG can't read .rar/.7z, and there's no extractor for them in the game
                    RefreshAllRows();
                    UpdateDetails();
                    ToastManager.ToastWarning(Localize.KeyFormat(KEY + "ExtractToast", name,
                        Path.GetFileName(job.FinalPath)));
                    break;
                case ChartDownloadState.Done:
                    _downloadedAny = true;
                    _library.Add(job.Chart);
                    // Library marks of other rows for the same song change too
                    RefreshAllRows();
                    UpdateDetails();

                    ToastManager.ToastSuccess(Localize.KeyFormat(KEY + "DownloadedToast", name));
                    if (!IsScannedFolder(job.Folder))
                    {
                        ToastManager.ToastWarning(Localize.KeyFormat(KEY + "NotInSongFolders", job.Folder));
                    }
                    break;
                case ChartDownloadState.Failed:
                    ToastManager.ToastError(Localize.KeyFormat(KEY + "FailedToast", name, job.Error));
                    break;
            }

            // Forget jobs the queue no longer keeps
            if (!job.IsPending)
            {
                var kept = new HashSet<ChartDownloadJob>(_queue.Jobs);
                var stale = new List<ChartDownloadJob>();
                foreach (var seen in _seenStates.Keys)
                {
                    if (!kept.Contains(seen)) stale.Add(seen);
                }
                foreach (var seen in stale)
                {
                    _seenStates.Remove(seen);
                }
            }
        }

        private void RefreshQueuePanel()
        {
            if (_queueTitle == null || _queue == null) return;

            // Pending jobs in order, then the most recently finished
            var shown = new List<ChartDownloadJob>(QUEUE_SLOTS);
            foreach (var job in _queue.Jobs)
            {
                if (job.IsPending && shown.Count < QUEUE_SLOTS) shown.Add(job);
            }
            for (int i = _queue.Jobs.Count - 1; i >= 0 && shown.Count < QUEUE_SLOTS; i--)
            {
                var job = _queue.Jobs[i];
                if (!job.IsPending && job.State != ChartDownloadState.Cancelled) shown.Add(job);
            }

            int pending = _queue.PendingCount;
            _queueTitle.text = pending > 0
                ? Localize.KeyFormat(KEY + "QueueTitleCount", pending)
                : Localize.Key(KEY + "QueueTitle");

            for (int i = 0; i < QUEUE_SLOTS; i++)
            {
                var slot = _queueSlots[i];
                var job = i < shown.Count ? shown[i] : null;
                slot.Job = job;

                if (job == null)
                {
                    slot.Cancel.gameObject.SetActive(false);
                    slot.Text.text = i == 0 && shown.Count == 0
                        ? "<alpha=#99>" + Localize.Key(KEY + "QueueEmpty")
                        : string.Empty;
                    continue;
                }

                string state = job.State switch
                {
                    ChartDownloadState.Queued      => Localize.Key(KEY + "Queued"),
                    ChartDownloadState.Downloading => Localize.Percent(job.Progress),
                    ChartDownloadState.Done when job.NeedsManualExtraction =>
                        $"<color={OTHER_CHART_COLOR}>" + Localize.Key(KEY + "ExtractNeeded") + "</color>",
                    ChartDownloadState.Done        => $"<color={IN_LIBRARY_COLOR}>" + Localize.Key(KEY + "Downloaded") + "</color>",
                    ChartDownloadState.Failed      => $"<color={FAILED_COLOR}>" + Localize.Key(KEY + "Failed") + "</color>",
                    _                              => Localize.Key(KEY + "Cancelled"),
                };

                slot.Text.text = "<b>" + state + "</b>   " + Plain(job.Chart.Artist) + " - " + Plain(job.Chart.Name);
                slot.Cancel.gameObject.SetActive(job.IsPending);
            }
        }

        #endregion

        #region Folder

        private static string ResolveDefaultFolder()
        {
            string last = SettingsManager.Settings.LastChartDownloadFolder;
            if (!string.IsNullOrWhiteSpace(last) && Directory.Exists(last))
            {
                return last;
            }

            foreach (string folder in SettingsManager.Settings.SongFolders)
            {
                if (!string.IsNullOrWhiteSpace(folder) && Directory.Exists(folder))
                {
                    return folder;
                }
            }

            return null;
        }

        private void SetFolder(string folder)
        {
            if (!Directory.Exists(folder))
            {
                ToastManager.ToastError(Localize.KeyFormat(KEY + "FolderMissing", folder));
                return;
            }

            _folder = folder;
            SettingsManager.Settings.LastChartDownloadFolder = folder;
            SettingsManager.SaveSettings();
            UpdateFolderLabel();
        }

        private void UpdateFolderLabel()
        {
            if (string.IsNullOrEmpty(_folder))
            {
                _folderLabel.text = Localize.KeyFormat(KEY + "SaveTo",
                    $"<color={OTHER_CHART_COLOR}>" + Localize.Key(KEY + "NoFolder") + "</color>");
                return;
            }

            string text = Localize.KeyFormat(KEY + "SaveTo", "<b><noparse>" + _folder + "</noparse></b>");
            if (!IsScannedFolder(_folder))
            {
                text += $"\n<size=85%><color={OTHER_CHART_COLOR}>" + Localize.Key(KEY + "NotScanned") +
                    "</color></size>";
            }
            _folderLabel.text = text;
        }

        private void ShowFolderPicker(Action<string> then = null)
        {
            if (DialogManager.Instance.IsDialogShowing || FileBrowser.IsOpen) return;

            var folders = GetFolderChoices();

            var dialog = DialogManager.Instance.ShowList(Localize.Key(KEY + "ChooseFolderTitle"));
            dialog.ClearButtons();

            foreach (string folder in folders)
            {
                string target = folder;
                string label = "<noparse>" + folder + "</noparse>";
                if (PathsEqual(folder, _folder))
                {
                    label += " " + Localize.Key(KEY + "Current");
                }

                dialog.AddNavigatableListButton(label, () =>
                {
                    DialogManager.Instance.ClearDialog();
                    Pick(target);
                });
            }

            dialog.AddNavigatableListButton(Localize.Key(KEY + "Browse"), () =>
            {
                DialogManager.Instance.ClearDialog();
                string start = folders.Count > 0 ? folders[0] : null;
                FileExplorerHelper.OpenChooseFolder(start, Pick);
            });

            dialog.AddDialogButton("Menu.Common.Cancel", MenuData.Colors.CancelButton,
                () => DialogManager.Instance.ClearDialog());

            dialog.SelectFirstEntry();

            void Pick(string folder)
            {
                SetFolder(folder);
                if (then != null && PathsEqual(_folder, folder))
                {
                    then(folder);
                }
            }
        }

        /// <summary>The current folder first, then the configured song folders; only folders that exist.</summary>
        private List<string> GetFolderChoices()
        {
            var result = new List<string>();
            void Add(string folder)
            {
                if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return;
                if (result.Exists(f => PathsEqual(f, folder))) return;
                result.Add(folder);
            }

            Add(_folder);
            foreach (string folder in SettingsManager.Settings.SongFolders)
            {
                Add(folder);
            }

            return result;
        }

        private static bool IsScannedFolder(string folder)
        {
            var roots = new List<string>(SettingsManager.Settings.SongFolders);
            if (!string.IsNullOrEmpty(PathHelper.SetlistPath))
            {
                roots.Add(PathHelper.SetlistPath);
            }

            string target = NormalizeDir(folder);
            foreach (string root in roots)
            {
                if (string.IsNullOrWhiteSpace(root)) continue;
                string normalizedRoot = NormalizeDir(root);
                if (normalizedRoot != null && target != null &&
                    target.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private static string NormalizeDir(string path)
        {
            try
            {
                return Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                    + Path.DirectorySeparatorChar;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static bool PathsEqual(string a, string b)
        {
            if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return false;
            return string.Equals(NormalizeDir(a), NormalizeDir(b), StringComparison.OrdinalIgnoreCase);
        }

        #endregion

        /// <summary>Remote text, with its rich text tags removed and the rest shown literally.</summary>
        private static string Plain(string s)
        {
            return "<noparse>" + ChartNaming.Clean(s).Replace("</noparse>", string.Empty) + "</noparse>";
        }
    }
}
