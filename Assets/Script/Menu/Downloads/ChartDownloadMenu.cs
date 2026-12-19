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
using YARG.Menu.QolKit;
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

        private const float ROW_HEIGHT = 70f;
        private const float CHIP_FONT_SIZE = 18f;

        // Rich-text colours from the (skinned) menu palette
        private static string IN_LIBRARY_COLOR => QolColors.Hex(QolColors.Positive);
        private static string OTHER_CHART_COLOR => QolColors.Hex(QolColors.Highlight);
        private static string FAILED_COLOR => QolColors.Hex(QolColors.Negative);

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
            public QolNavItem Item;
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
            public SupplementJob Supplement;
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

        // Download + Supplement: what to pass the generator once a download is installed, and the run it started
        private readonly Dictionary<ChartDownloadJob, (string Url, string Lyrics)> _supplementAfter = new();
        private readonly Dictionary<ChartDownloadJob, SupplementJob> _supplementOf = new();
        private bool _warnedNoGenerator;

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
        private QolScreen _screen;
        private TMP_InputField _searchInput;
        private GameObject _filterRow;
        private GameObject _searchBody;
        private ChartPacksPanel _packs;
        private NavigationGroup _filterGroup;
        private readonly List<TextMeshProUGUI> _chipLabels = new();
        private TextMeshProUGUI _resultsStatus;
        private QolList _results;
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
        private DownloadDifficultyRings _rings;
        private GameObject _ringsArea;
        private TextMeshProUGUI _folderLabel;
        private Button _downloadButton;
        private TextMeshProUGUI _downloadLabel;
        private Button _browserButton;
        private TextMeshProUGUI _browserLabel;
        private Button _supplementButton;
        private TextMeshProUGUI _supplementLabel;
        private SupplementPopup _supplementPopup;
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
                _instance = Create();
                _instance._screen.Register();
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

        private static ChartDownloadMenu Create()
        {
            // Built inactive (kit screen: stock canvas, header and help-bar gap) so nothing wakes up early
            ChartSupplementFeedback.Install();

            var screen = QolScreen.Create("ChartDownloadMenu", MenuManager.Menu.Downloads);
            var menu = screen.gameObject.AddComponent<ChartDownloadMenu>();
            menu._screen = screen;
            menu.Build();
            return menu;
        }

        #endregion

        #region Lifecycle

        private void OnEnable()
        {
            _queue ??= CreateQueue();
            ChartSupplementQueue.JobChanged += OnSupplementChanged;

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
            ChartSupplementQueue.JobChanged -= OnSupplementChanged;
            // Pops its own schemes, which were pushed after ours
            _supplementPopup.Close();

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
            ChartSupplementQueue.JobChanged -= OnSupplementChanged;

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
            queue.OnyxPath = OnyxConverter.Find(SettingsManager.Settings.OnyxPath);
            queue.JobChanged += OnJobChanged;
            return queue;
        }

        private enum OnyxAction
        {
            /// <summary>Onyx found but the conversion failed (or was cancelled): try again.</summary>
            Convert,
            /// <summary>No Onyx: let the player point at onyx.exe.</summary>
            Locate,
            /// <summary>Only multi-song packs left: show the file for Onyx's Quick Convert.</summary>
            ShowFile,
        }

        private OnyxAction EncryptedAction(ChartDownloadJob job)
        {
            bool anySingle = false;
            foreach (var con in job.EncryptedCons)
            {
                if (con.Songs == 1) anySingle = true;
            }

            if (!anySingle) return OnyxAction.ShowFile;
            return OnyxConverter.Find(_queue.OnyxPath) == null ? OnyxAction.Locate : OnyxAction.Convert;
        }

        /// <summary>The status of a finished job that still needs the player, or null when it's playable.</summary>
        private static string DoneStatus(ChartDownloadJob job)
        {
            if (job.NeedsManualExtraction)
            {
                return $"<color={OTHER_CHART_COLOR}>" + Localize.Key(KEY + "ExtractNeeded") + "</color>";
            }
            if (job.EncryptedCons.Count > 0)
            {
                return $"<color={OTHER_CHART_COLOR}>" + Localize.Key(KEY + "EncryptedAudio") + "</color>";
            }
            return null;
        }

        private void LocateOnyx(ChartDownloadJob job)
        {
            string start = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            FileExplorerHelper.OpenChooseFile(start, "exe", path =>
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
                if (!string.Equals(Path.GetFileName(path), "onyx.exe", StringComparison.OrdinalIgnoreCase))
                {
                    ToastManager.ToastWarning(Localize.Key(KEY + "NotOnyx"));
                    return;
                }

                SettingsManager.Settings.OnyxPath = path;
                SettingsManager.SaveSettings();
                _queue.OnyxPath = path;
                _queue.Convert(job);
            });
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

            _screen.Header.ShowTab(TabId(_tab));

            UpdateChipLabels();
        }

        #endregion

        private void Guard(Action action)
        {
            // The folder browser draws over the menu without taking the navigation scheme
            if (FileBrowser.IsOpen || !isActiveAndEnabled || _supplementPopup.IsOpen) return;
            action();
        }

        /// <summary>Swaps our scheme for one matching the focus (the help bar labels change with it).</summary>
        private void RebuildScheme()
        {
            // Only while our scheme is on top: never pop a dialog's or the typing scheme
            if (!_schemePushed || _typingSchemePushed || FileBrowser.IsOpen || DialogManager.Instance.IsDialogShowing ||
                _supplementPopup.IsOpen)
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
                ChartSupplementFeedback.RescanStarted();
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
            var body = _screen.Body;

            // Stock header: title, back button, and the sources as stock header tabs (Encore | RhythmVerse | Packs)
            var header = _screen.Header;
            header.SetTitle(Localize.Key(KEY + "Title"));
            var tabs = new List<QolTab>();
            for (int i = 0; i < TabCount; i++)
            {
                tabs.Add(new QolTab(TabId(i), i < _sources.Length ? _sources[i].Name : Localize.Key(KEY + "Packs.Tab")));
            }
            header.SetTabs(tabs, TabId(_tab));
            header.Back = () => Guard(Back);
            header.TabChanged += id =>
            {
                int index = tabs.FindIndex(t => t.Id == id);
                if (index >= 0) Guard(() => SelectTab(index));
            };

            BuildSearchRow(body);
            BuildFilterRow(body);

            var columns = QolLayout.Rect("Columns", body).Fill(0, 146, 0, 0);
            _searchBody = columns.gameObject;
            QolScreen.Split(columns, out var listArea, out var details, QolScreen.SIDEBAR_WIDTH, false);
            BuildResults(listArea);
            BuildDetails(details.Body);

            // The Packs tab replaces the filters and the results/details below the search box
            var packsArea = QolLayout.Rect("Packs Area", body).Fill(0, 86, 0, 0);
            _packs = ChartPacksPanel.Create(packsArea);
            _packs.Clicked += () => SetFocus(Focus.Results);

            // Over everything else (header included)
            _supplementPopup = SupplementPopup.Create(_screen.transform);

            ApplyTab();
        }

        private static string TabId(int tab) => "tab" + tab;

        private void BuildSearchRow(RectTransform root)
        {
            var row = QolLayout.Rect("Search Row", root).TopStrip(10, 64, 24, 24);
            var layout = QolLayout.Row(row, 12);
            layout.childForceExpandHeight = false;
            layout.childAlignment = TextAnchor.MiddleLeft;

            _searchInput = QolInput.Create("Search Field", row, Localize.Key(KEY + "SearchPlaceholder"));
            QolLayout.Layout(_searchInput, preferredHeight: 64, flexibleWidth: 1);
            _searchInput.onSubmit.AddListener(_ => SubmitSearch());
            // The packs list filters as you type (locally, no requests)
            _searchInput.onValueChanged.AddListener(text =>
            {
                if (OnPacksTab) _packs.SetFilter(text);
            });

            var button = QolButton.Create("Search Button", row, QolColors.ButtonSecondary, SubmitSearch, out var label);
            label.text = Localize.Key(KEY + "Search");
            QolLayout.Layout(button, preferredHeight: 50, preferredWidth: 200);
        }

        private void BuildFilterRow(RectTransform root)
        {
            var row = QolLayout.Rect("Filter Row", root).TopStrip(86, 46, 24, 24);
            _filterRow = row.gameObject;
            QolLayout.Row(row, 10);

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
            var item = QolButton.CreateChip("Filter", row, out var label, CHIP_FONT_SIZE);
            QolLayout.Layout(item, preferredWidth: width);
            item.ConfirmOnClick = true;
            item.Confirmed = () => adjust(1);
            item.Adjusted = adjust;
            _filterGroup.AddNavigatable(item);

            _chipLabels.Add(label);
        }

        private void BuildResults(RectTransform left)
        {
            _resultsStatus = QolText.Create("Status", left, QolTextStyle.Caption);
            _resultsStatus.rectTransform.TopStrip(0, 40, 24, 24);

            var listRect = QolLayout.Rect("List", left).Fill(0, 40, 0, 0);
            _results = QolList.Create("Scroll", listRect);
            _resultsScroll = _results.Scroll;
            _resultsContent = _results.Content;
            _resultsGroup = _results.Group;
            _results.SelectionChanged += OnResultSelectionChanged;
        }

        private void BuildDetails(RectTransform right)
        {
            // Album art, or a placeholder
            var artFrame = QolLayout.Rect("Art Frame", right).TopLeft(25, 20, 180, 180);
            var frameImage = artFrame.gameObject.AddComponent<Image>();
            frameImage.color = QolColors.Faint(0.06f);
            frameImage.raycastTarget = false;

            _artPlaceholder = QolLayout.Rect("Placeholder", artFrame).Fill().gameObject;
            _artPlaceholderText = QolText.Create("Text", _artPlaceholder.transform, QolTextStyle.Caption,
                TextAlignmentOptions.Center, 18);
            _artPlaceholderText.rectTransform.Fill(10, 10, 10, 10);
            _artPlaceholderText.textWrappingMode = TextWrappingModes.Normal;

            var artRect = QolLayout.Rect("Art", artFrame).Fill();
            _art = artRect.gameObject.AddComponent<RawImage>();
            _art.raycastTarget = false;
            _art.enabled = false;

            // Song info, right of the art
            _info = QolText.Create("Info", right, QolTextStyle.Body, TextAlignmentOptions.TopLeft, 21);
            _info.rectTransform.TopStrip(16, 194, 225, 25);
            _info.textWrappingMode = TextWrappingModes.Normal;

            // Per-part difficulty
            _parts = QolText.Create("Parts", right, QolTextStyle.Body, TextAlignmentOptions.TopLeft, 19);
            _parts.rectTransform.TopStrip(210, 130, 25, 25);
            _parts.textWrappingMode = TextWrappingModes.Normal;

            // Quickplay's difficulty rings under the "Difficulty" line (text list if the stock ring is missing)
            var ringsArea = QolLayout.Rect("Difficulty Rings", right);
            ringsArea.TopStrip(236, 104, 25, 25);
            _ringsArea = ringsArea.gameObject;
            _rings = DownloadDifficultyRings.Create(ringsArea);
            _ringsArea.SetActive(false);

            // Destination folder, right above the download button so it's a deliberate choice
            _folderLabel = QolText.Create("Folder", right, QolTextStyle.Body, size: 19);
            _folderLabel.rectTransform.TopStrip(345, 48, 25, 235);
            _folderLabel.textWrappingMode = TextWrappingModes.Normal;

            var changeFolder = QolButton.Create("Change Folder", right, QolColors.ButtonSecondary,
                () => Guard(() => ShowFolderPicker()), out var changeLabel, 18);
            ((RectTransform) changeFolder.transform).TopRight(25, 349, 200, 40);
            changeLabel.text = Localize.Key(KEY + "ChangeFolder");

            _downloadButton = QolButton.Create("Download", right, QolColors.ButtonPrimary,
                () => Guard(OnDownloadButton), out _downloadLabel);
            ((RectTransform) _downloadButton.transform).TopLeft(25, 400, 250, 56);

            // Hosts the game can't download from (and any chart's page), in the system browser
            _browserButton = QolButton.Create("Open in Browser", right, QolColors.ButtonSecondary,
                () => Guard(OnBrowserButton), out _browserLabel, 18);
            ((RectTransform) _browserButton.transform).TopLeft(285, 400, 200, 56);

            // Download + Supplement (QoL): same slot as Open in Browser, which Encore charts never show
            _supplementButton = QolButton.Create("Download + Supplement", right, QolColors.ButtonSecondary,
                () => Guard(OnSupplementButton), out _supplementLabel, 18);
            ((RectTransform) _supplementButton.transform).TopLeft(285, 400, 200, 56);
            _supplementLabel.enableAutoSizing = true;
            _supplementLabel.fontSizeMin = 12f;
            _supplementLabel.fontSizeMax = 18f;
            _supplementButton.gameObject.SetActive(false);

            _downloadState = QolText.Create("Download State", right, QolTextStyle.Caption, size: 17);
            _downloadState.rectTransform.TopStrip(396, 64, 500, 16);
            _downloadState.textWrappingMode = TextWrappingModes.Normal;

            BuildQueue(right);
        }

        private void BuildQueue(RectTransform right)
        {
            // The stock sidebar's dark header strip, as the queue's box
            var queue = QolPanel.Strip("Queue", right);
            queue.anchorMin = new Vector2(0f, 0f);
            queue.anchorMax = new Vector2(1f, 0f);
            queue.pivot = new Vector2(0.5f, 0f);
            queue.offsetMin = new Vector2(20f, 20f);
            queue.offsetMax = new Vector2(-20f, 20f + 200f);

            _queueTitle = QolText.Create("Title", queue, QolTextStyle.PanelTitle, size: 21);
            _queueTitle.rectTransform.TopStrip(6, 30, 12, 12);

            for (int i = 0; i < QUEUE_SLOTS; i++)
            {
                var slotRect = QolLayout.Rect("Slot " + i, queue).TopStrip(40 + i * 31, 29, 12, 12);

                var text = QolText.Create("Text", slotRect, QolTextStyle.Body, size: 18);
                text.rectTransform.Fill(0, 0, 44, 0);

                var slot = new QueueSlot { Text = text };
                slot.Cancel = QolButton.Create("Cancel", slotRect, QolColors.ButtonCancel, () =>
                {
                    if (slot.Job != null) _queue.Cancel(slot.Job);
                    else if (slot.Supplement != null) ChartSupplementQueue.Cancel(slot.Supplement);
                }, out var x, 16);
                x.text = "X";
                ((RectTransform) slot.Cancel.transform).TopRight(0, 1, 36, 27);

                _queueSlots[i] = slot;
            }
        }

        private RowView CreateRow(RemoteChart chart)
        {
            // A stock row shell (border, selection highlight), built inactive until it is committed
            var shell = _results.AddCustomRow(ROW_HEIGHT, true);
            var rect = shell.Rect;

            var progressRect = QolLayout.Rect("Progress", rect);
            var progress = progressRect.gameObject.AddComponent<Image>();
            progress.color = QolColors.WithAlpha(QolColors.Positive, 0.3f);
            progress.raycastTarget = false;
            progressRect.anchorMin = Vector2.zero;
            progressRect.anchorMax = new Vector2(0f, 1f);
            progressRect.offsetMin = Vector2.zero;
            progressRect.offsetMax = Vector2.zero;

            var row = new RowView { Chart = chart, Rect = rect, Progress = progressRect };

            row.Title = QolText.Create("Title", rect, QolTextStyle.Row, size: 25);
            row.Title.rectTransform.Fill(24, 6, 330, 36);

            row.Sub = QolText.Create("Sub", rect, QolTextStyle.Caption, size: 19);
            row.Sub.rectTransform.Fill(24, 38, 330, 6);

            row.Status = QolText.Create("Status", rect, QolTextStyle.Row, TextAlignmentOptions.MidlineRight, 20);
            row.Status.rectTransform.TopRight(150, 0, 170, ROW_HEIGHT);

            row.Action = QolButton.Create("Action", rect, QolColors.ButtonPrimary,
                () => Guard(() => OnRowAction(row)), out row.ActionLabel, 17);
            ((RectTransform) row.Action.transform).TopRight(12, 14, 128, 42);

            row.Item = shell.Item;
            row.Item.ConfirmOnClick = false;
            row.Item.Confirmed = () => Guard(DownloadSelected);
            row.Item.SelectedChanged = _ => UpdateRow(row);

            _results.Commit(shell);

            UpdateRow(row);
            return row;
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
            if (_filterGroup.SelectedBehaviour is QolNavItem item)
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
            _results.Clear();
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
                case ChartDownloadState.Converting:
                    progress = 1f;
                    status = Localize.Key(KEY + "Converting");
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

            if (job is { State: ChartDownloadState.Done } && DoneStatus(job) is { } attention)
            {
                status = attention;
            }

            row.Status.text = status;
            row.Progress.anchorMax = new Vector2(progress, 1f);

            row.Action.gameObject.SetActive(action != null);
            if (action != null)
            {
                row.ActionLabel.text = action;
                QolButton.SetColor(row.Action, row.ActionLabel,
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
                _ringsArea.SetActive(false);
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

            if (_rings.Available && chart.Parts.Count > 0)
            {
                // Rings for what Quickplay shows; GHL parts (no ring there either) stay as text on the heading line
                _ringsArea.SetActive(true);
                var extra = _rings.Show(chart);
                var sb2 = new StringBuilder("<b>").Append(Localize.Key(KEY + "Difficulty")).Append("</b>");
                foreach (var part in extra)
                {
                    sb2.Append("<alpha=#AA>   ").Append(Localize.Key(KEY + "PartName." + part.Part)).Append(": ")
                        .Append(part.Difficulty).Append("<alpha=#FF>");
                }
                _parts.text = sb2.ToString();
            }
            else
            {
                _ringsArea.SetActive(false);
                _parts.text = FormatParts(chart);
            }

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
            _browserButton.gameObject.SetActive(hasPage && !(job is { State: ChartDownloadState.Done } &&
                DoneStatus(job) != null));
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
            else if (job is { State: ChartDownloadState.Done } && job.EncryptedCons.Count > 0)
            {
                // Rock Band audio YARG can't play: convert with Onyx, find Onyx, or show the file (packs)
                label = Localize.Key(KEY + "DownloadAgain");
                color = MenuData.Colors.ConfirmButton;
                _browserButton.gameObject.SetActive(true);
                var action = EncryptedAction(job);
                _browserLabel.text = Localize.Key(KEY + action switch
                {
                    OnyxAction.Convert => "ConvertWithOnyx",
                    OnyxAction.Locate  => "LocateOnyx",
                    _                  => "ShowFile",
                });

                string hint = action switch
                {
                    OnyxAction.Locate  => Localize.KeyFormat(KEY + "EncryptedHintNoOnyx", OnyxConverter.RELEASES_URL),
                    OnyxAction.Convert => Localize.KeyFormat(KEY + "EncryptedHintFailed",
                        Plain(job.ConvertError ?? string.Empty)),
                    _                  => Localize.Key(KEY + "EncryptedHintPack"),
                };
                state = $"<color={OTHER_CHART_COLOR}>" + hint + "</color>";
            }
            else if (job is { IsPending: true })
            {
                label = Localize.Key(KEY + "CancelDownload");
                color = MenuData.Colors.CancelButton;
                state = job.State switch
                {
                    ChartDownloadState.Queued     => Localize.Key(KEY + (job.ConvertQueued ? "ConvertQueued" : "Queued")),
                    ChartDownloadState.Converting => Localize.Key(KEY + "ConvertingHint"),
                    _ => Localize.KeyFormat(KEY + "DownloadingPercent", Localize.Percent(job.Progress)),
                };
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
            QolButton.SetColor(_downloadButton, _downloadLabel, color);

            UpdateSupplementButton(chart, job, ref state);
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

            if (_queue.Find(chart) is { State: ChartDownloadState.Done } encrypted && encrypted.EncryptedCons.Count > 0)
            {
                switch (EncryptedAction(encrypted))
                {
                    case OnyxAction.Convert:
                        _queue.Convert(encrypted);
                        break;
                    case OnyxAction.Locate:
                        LocateOnyx(encrypted);
                        break;
                    default:
                        FileExplorerHelper.OpenToFile(encrypted.EncryptedCons[0].Path);
                        break;
                }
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

        private void DownloadSelected() => DownloadSelected(null);

        /// <param name="queued">Gets the download job once it is queued (not called if the player backs out).</param>
        private void DownloadSelected(Action<ChartDownloadJob> queued)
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
                ShowFolderPicker(folder => Enqueue(chart, folder, queued));
                return;
            }

            Enqueue(chart, _folder, queued);
        }

        private void Enqueue(RemoteChart chart, string folder, Action<ChartDownloadJob> queued = null)
        {
            // A .sng file, a CON file, an archive or (for zips) a folder, depending on what the source serves
            string target = ChartInstaller.GetTargetPath(chart, folder, chart.ExpectedKind);
            string fileName = Path.GetFileName(target);
            if (!ChartInstaller.TargetExists(target))
            {
                queued?.Invoke(_queue.Enqueue(chart, folder));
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
                queued?.Invoke(_queue.Enqueue(chart, folder));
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

        #region Supplement

        /// <summary>
        /// Called by <see cref="ChartSupplementFeedback"/> when a run changed a chart: true if the menu is open
        /// (it then rescans on leave, as after a download), false if the caller has to rescan.
        /// </summary>
        public static bool MarkLibraryChanged()
        {
            if (_instance == null || !_instance.isActiveAndEnabled) return false;
            _instance._downloadedAny = true;
            return true;
        }

        /// <summary>Shows Download + Supplement (or Supplement, once downloaded) next to Download.</summary>
        private void UpdateSupplementButton(RemoteChart chart, ChartDownloadJob job, ref string state)
        {
            bool done = job is { IsPlayable: true };
            bool visible = chart != null && chart.CanDownload && !_browserButton.gameObject.activeSelf &&
                job is not { IsPending: true } && (job is not { State: ChartDownloadState.Done } || done);
            _supplementButton.gameObject.SetActive(visible);
            if (!visible) return;

            var run = job != null && _supplementOf.TryGetValue(job, out var r) ? r : null;
            _supplementLabel.text = Localize.Key(KEY + (done ? "Supplement.Again" : "Supplement.Button"));
            _supplementButton.interactable = run is not { IsPending: true };
            QolButton.SetColor(_supplementButton, _supplementLabel,
                _supplementButton.interactable ? QolColors.ButtonSecondary : QolColors.ButtonDisabled);

            if (run != null)
            {
                state = ChartSupplementFeedback.StateText(run, IN_LIBRARY_COLOR, OTHER_CHART_COLOR, FAILED_COLOR);
                string detail = ChartSupplementFeedback.Detail(run);
                if (detail.Length > 0) state += "\n<alpha=#99>" + Plain(detail);
            }
        }

        private void OnSupplementButton()
        {
            var chart = SelectedChart;
            if (chart == null || !chart.CanDownload) return;

            if (!ChartSupplementFeedback.IsSetUp)
            {
                LocateGenerator(OnSupplementButton);
                return;
            }

            string title = Localize.KeyFormat(KEY + "Supplement.Title",
                Plain(ChartNaming.Clean(chart.Artist) + " - " + ChartNaming.Clean(chart.Name)));
            _supplementPopup.Show(title, (url, lyrics) =>
            {
                // The selection may not have changed, but the job might have finished meanwhile
                if (SelectedChart != chart) return;
                if (_queue.Find(chart) is { IsPlayable: true } done)
                {
                    StartSupplement(done, url, lyrics, false);
                }
                else
                {
                    DownloadSelected(job => _supplementAfter[job] = (url, lyrics));
                }
            });
        }

        /// <summary>Asks for the generator checkout (the folder with scripts/supplement_chart.py), then continues.</summary>
        private void LocateGenerator(Action then)
        {
            var dialog = DialogManager.Instance.ShowMessage(Localize.Key(KEY + "Supplement.SetupTitle"),
                Localize.Key(KEY + "Supplement.SetupMessage"));
            dialog.ClearButtons();
            dialog.AddDialogButton("Menu.Common.Cancel", MenuData.Colors.CancelButton,
                () => DialogManager.Instance.ClearDialog());
            dialog.AddDialogButton(KEY + "Supplement.ChooseFolder", MenuData.Colors.ConfirmButton, () =>
            {
                DialogManager.Instance.ClearDialog();

                string start = SettingsManager.Settings.SupplementGeneratorPath;
                if (string.IsNullOrWhiteSpace(start) || !Directory.Exists(start))
                {
                    start = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                }

                FileExplorerHelper.OpenChooseFolder(start, path =>
                {
                    string generator = ChartSupplementer.FindGenerator(path);
                    if (generator == null)
                    {
                        ToastManager.ToastWarning(Localize.Key(KEY + "Supplement.NotGenerator"));
                        return;
                    }

                    SettingsManager.Settings.SupplementGeneratorPath = generator;
                    SettingsManager.SaveSettings();
                    if (!ChartSupplementFeedback.IsSetUp)
                    {
                        ToastManager.ToastWarning(Localize.Key(KEY + "Supplement.NoPython"));
                        return;
                    }
                    then();
                });
            });
        }

        /// <summary>A download installed: supplement it if the player asked to, or auto-supplement is on.</summary>
        private void SupplementAfterDownload(ChartDownloadJob job)
        {
            bool asked = _supplementAfter.Remove(job, out var request);
            if (!asked && !SettingsManager.Settings.AutoSupplementDownloads.Value) return;

            StartSupplement(job, request.Url, request.Lyrics, !asked);
        }

        private void StartSupplement(ChartDownloadJob job, string url, string lyrics, bool automatic)
        {
            string name = ChartNaming.Clean(job.Chart.Name);
            string chartPath = ChartSupplementer.FindChart(job.FinalPath);
            if (chartPath == null)
            {
                // CON packages, archives left to extract, packs of several songs
                if (!automatic)
                {
                    ToastManager.ToastWarning(Localize.KeyFormat(KEY + "Supplement.NotSupplementable", name));
                }
                return;
            }

            if (!ChartSupplementFeedback.IsSetUp)
            {
                if (!_warnedNoGenerator)
                {
                    _warnedNoGenerator = true;
                    ToastManager.ToastWarning(Localize.Key(KEY + "Supplement.AutoNoGenerator"));
                }
                return;
            }

            string title = ChartNaming.Clean(job.Chart.Artist) + " - " + name;
            _supplementOf[job] = ChartSupplementQueue.Enqueue(title, chartPath, url, lyrics, automatic);
            UpdateDownloadButton();
            RefreshQueuePanel();
        }

        private void OnSupplementChanged(SupplementJob run)
        {
            UpdateDownloadButton();
            RefreshQueuePanel();
        }

        #endregion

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
                case ChartDownloadState.Done when job.EncryptedCons.Count > 0:
                    // A Rock Band package YARG's scan would skip ("unsupported encryption")
                    RefreshAllRows();
                    UpdateDetails();
                    ToastManager.ToastWarning(Localize.KeyFormat(job.ConvertError != null
                        ? KEY + "ConvertFailedToast"
                        : KEY + "EncryptedToast", name, job.ConvertError ?? string.Empty));
                    break;
                case ChartDownloadState.Done:
                    _downloadedAny = true;
                    _library.Add(job.Chart);
                    // Library marks of other rows for the same song change too
                    RefreshAllRows();
                    UpdateDetails();

                    ToastManager.ToastSuccess(Localize.KeyFormat(job.Converted
                        ? KEY + "ConvertedToast"
                        : KEY + "DownloadedToast", name));
                    if (!IsScannedFolder(job.Folder))
                    {
                        ToastManager.ToastWarning(Localize.KeyFormat(KEY + "NotInSongFolders", job.Folder));
                    }
                    SupplementAfterDownload(job);
                    break;
                case ChartDownloadState.Failed:
                    ToastManager.ToastError(Localize.KeyFormat(KEY + "FailedToast", name, job.Error));
                    break;
            }

            // A supplement asked for a download that didn't end playable
            if (!job.IsPending && _supplementAfter.Remove(job) && job.State == ChartDownloadState.Done)
            {
                ToastManager.ToastWarning(Localize.KeyFormat(KEY + "Supplement.NotSupplementable", name));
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

            // Pending downloads, then supplement runs, in order; then the most recently finished of each
            var shown = new List<ChartDownloadJob>(QUEUE_SLOTS);
            var supplements = new List<SupplementJob>(QUEUE_SLOTS);
            foreach (var job in _queue.Jobs)
            {
                if (job.IsPending && shown.Count < QUEUE_SLOTS) shown.Add(job);
            }
            foreach (var run in ChartSupplementQueue.Jobs)
            {
                if (run.IsPending && shown.Count + supplements.Count < QUEUE_SLOTS) supplements.Add(run);
            }
            for (int i = ChartSupplementQueue.Jobs.Count - 1; i >= 0 && shown.Count + supplements.Count < QUEUE_SLOTS; i--)
            {
                var run = ChartSupplementQueue.Jobs[i];
                if (!run.IsPending && run.State != SupplementState.Cancelled) supplements.Add(run);
            }
            for (int i = _queue.Jobs.Count - 1; i >= 0 && shown.Count + supplements.Count < QUEUE_SLOTS; i--)
            {
                var job = _queue.Jobs[i];
                if (!job.IsPending && job.State != ChartDownloadState.Cancelled) shown.Add(job);
            }

            int pending = _queue.PendingCount + ChartSupplementQueue.PendingCount;
            _queueTitle.text = pending > 0
                ? Localize.KeyFormat(KEY + "QueueTitleCount", pending)
                : Localize.Key(KEY + "QueueTitle");

            // Downloads first (pending ones lead the list), then the supplement runs
            int pendingDownloads = 0;
            foreach (var job in shown)
            {
                if (job.IsPending) pendingDownloads++;
            }
            var finishedDownloads = shown.GetRange(pendingDownloads, shown.Count - pendingDownloads);
            shown.RemoveRange(pendingDownloads, shown.Count - pendingDownloads);

            for (int i = 0; i < QUEUE_SLOTS; i++)
            {
                var slot = _queueSlots[i];
                int s = i - shown.Count;
                int f = s - supplements.Count;
                var job = i < shown.Count ? shown[i] : f >= 0 && f < finishedDownloads.Count ? finishedDownloads[f] : null;
                var run = s >= 0 && s < supplements.Count ? supplements[s] : null;
                slot.Job = job;
                slot.Supplement = run;

                if (run != null)
                {
                    string runState = ChartSupplementFeedback.StateText(run, IN_LIBRARY_COLOR, OTHER_CHART_COLOR,
                        FAILED_COLOR);
                    string detail = ChartSupplementFeedback.Detail(run);
                    slot.Text.text = "<b>" + runState + "</b>   " + Plain(run.Title) +
                        (detail.Length > 0 ? "   <alpha=#99>" + Plain(detail) : string.Empty);
                    slot.Cancel.gameObject.SetActive(run.IsPending);
                    continue;
                }

                if (job == null)
                {
                    slot.Cancel.gameObject.SetActive(false);
                    slot.Text.text = i == 0 && shown.Count + supplements.Count + finishedDownloads.Count == 0
                        ? "<alpha=#99>" + Localize.Key(KEY + "QueueEmpty")
                        : string.Empty;
                    continue;
                }

                string state = job.State switch
                {
                    ChartDownloadState.Queued      => Localize.Key(KEY + "Queued"),
                    ChartDownloadState.Downloading => Localize.Percent(job.Progress),
                    ChartDownloadState.Converting  => Localize.Key(KEY + "Converting"),
                    ChartDownloadState.Done when DoneStatus(job) is { } attention => attention,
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
