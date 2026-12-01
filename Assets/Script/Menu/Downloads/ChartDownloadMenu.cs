using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;
using SimpleFileBrowser;
using TMPro;
using YARG.Core.Logging;
using YARG.Downloads;
using YARG.Helpers;
using YARG.Localization;
using YARG.Menu.Data;
using YARG.Menu.Persistent;
using YARG.Settings;
using YARG.Song;

namespace YARG.Menu.Downloads
{
    /// <summary>
    /// Search and download community charts, built from the stock dialogs so it looks and navigates like
    /// the rest of the menus (keyboard, controller and mouse).
    /// Flow: search prompt -> paged results -> destination folder -> progress -> back to results.
    /// The song cache is rescanned once, when the downloader is closed after at least one download.
    /// </summary>
    public static class ChartDownloadMenu
    {
        private const string KEY = "Menu.Downloads.";

        private static readonly IChartSource Source = new EncoreChartSource();

        private static readonly ChartInstrumentFilter[] InstrumentCycle =
        {
            ChartInstrumentFilter.Any,
            ChartInstrumentFilter.Guitar,
            ChartInstrumentFilter.Bass,
            ChartInstrumentFilter.Drums,
            ChartInstrumentFilter.Keys,
        };

        private static ChartSearchQuery _query = new();
        private static string _typedText = string.Empty;
        private static ChartSearchPage _results;
        private static ChartLibraryIndex _library = new();
        private static Func<UniTask> _refreshLibrary;
        private static bool _downloadedAny;
        private static bool _open;

        private static DialogManager Dialogs => DialogManager.Instance;

        /// <param name="refreshLibrary">
        /// Rescans the song cache. Called once on close if anything was downloaded.
        /// </param>
        public static void Open(Func<UniTask> refreshLibrary)
        {
            if (Dialogs.IsDialogShowing || FileBrowser.IsOpen)
            {
                return;
            }

            if (_open)
            {
                // A previous session was left without closing (e.g. the folder browser was dismissed oddly).
                // Keep its downloads so they still get scanned.
                YargLogger.LogWarning("Chart downloader reopened without closing; resetting.");
            }
            else
            {
                _downloadedAny = false;
            }

            _open = true;
            _refreshLibrary = refreshLibrary;
            _results = null;
            _query = new ChartSearchQuery { Instrument = _query.Instrument };

            try
            {
                _library = ChartLibraryIndex.FromSongs(SongContainer.UnfilteredSongs);
            }
            catch (Exception ex)
            {
                YargLogger.LogException(ex, "Could not index the song library for the chart downloader");
                _library = new ChartLibraryIndex();
            }

            ShowSearchPrompt();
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

        #region Search

        private static void ShowSearchPrompt()
        {
            var dialog = Dialogs.ShowRenameDialog(Localize.KeyFormat(KEY + "SearchTitle", Source.Name), _ => { });
            dialog.InputField.text = _typedText;
            dialog.InputField.MoveTextEnd(false);
            dialog.ClearButtons();

            bool handled = false;
            void Search(string text)
            {
                // Enter fires both the input field's submit and (if a button is selected) the button
                if (handled) return;
                handled = true;

                _typedText = text?.Trim() ?? string.Empty;
                Dialogs.ClearDialog();
                RunSearch(new ChartSearchQuery
                {
                    Text = _typedText,
                    Instrument = _query.Instrument,
                    Page = 1,
                }).Forget();
            }

            dialog.InputField.onSubmit.AddListener(text => Search(text));

            dialog.AddDialogButton("Menu.Common.Cancel", MenuData.Colors.CancelButton, () =>
            {
                if (handled) return;
                handled = true;

                if (_results != null)
                {
                    // Back to the previous results rather than out of the downloader
                    Dialogs.ClearDialog();
                    ShowResults();
                }
                else
                {
                    Close().Forget();
                }
            });
            dialog.AddDialogButton(KEY + "Newest", MenuData.Colors.BrightButton, () => Search(string.Empty));
            dialog.AddDialogButton(KEY + "Search", MenuData.Colors.ConfirmButton, () => Search(dialog.InputField.text));
        }

        private static async UniTaskVoid RunSearch(ChartSearchQuery query)
        {
            using var cts = new CancellationTokenSource();

            var dialog = Dialogs.ShowMessage(Localize.KeyFormat(KEY + "Searching", Source.Name),
                DescribeQuery(query));
            dialog.ClearButtons();
            dialog.AddDialogButton("Menu.Common.Cancel", MenuData.Colors.CancelButton, () => cts.Cancel());

            try
            {
                var page = await Source.SearchAsync(query, cts.Token);

                _query = query;
                _results = page;

                Dialogs.ClearDialog();
                ShowResults();
            }
            catch (OperationCanceledException)
            {
                Dialogs.ClearDialog();
                ReturnToResultsOrPrompt();
            }
            catch (Exception ex)
            {
                Dialogs.ClearDialog();
                ShowError(ex, ReturnToResultsOrPrompt);
            }
        }

        private static void ReturnToResultsOrPrompt()
        {
            if (_results != null)
            {
                ShowResults();
            }
            else
            {
                ShowSearchPrompt();
            }
        }

        #endregion

        #region Results

        private static void ShowResults()
        {
            var page = _results;

            string title = Localize.KeyFormat(KEY + "ResultsTitle", DescribeQuery(_query), page.Page,
                page.TotalPages, page.Found);
            var dialog = Dialogs.ShowList(title);
            dialog.ClearButtons();

            if (page.Charts.Count == 0)
            {
                dialog.AddListButton(Localize.Key(KEY + "NoResults"), () => { }, false);
            }

            foreach (var chart in page.Charts)
            {
                var selected = chart;
                dialog.AddNavigatableListButton(FormatChart(selected), () =>
                {
                    Dialogs.ClearDialog();
                    ShowFolderPicker(selected);
                });
            }

            if (page.HasPrevious)
            {
                dialog.AddNavigatableListButton(Localize.Key(KEY + "PreviousPage"), () => GoToPage(page.Page - 1));
            }

            if (page.HasNext)
            {
                dialog.AddNavigatableListButton(Localize.Key(KEY + "NextPage"), () => GoToPage(page.Page + 1));
            }

            dialog.AddNavigatableListButton(Localize.Key(KEY + "NewSearch"), () =>
            {
                Dialogs.ClearDialog();
                ShowSearchPrompt();
            });

            dialog.AddNavigatableListButton(
                Localize.KeyFormat(KEY + "InstrumentFilter", InstrumentName(_query.Instrument)),
                CycleInstrument);

            dialog.AddDialogButton("Menu.Common.Close", MenuData.Colors.CancelButton, () => Close().Forget());

            dialog.SelectFirstEntry();
        }

        private static void GoToPage(int page)
        {
            Dialogs.ClearDialog();
            RunSearch(new ChartSearchQuery
            {
                Text = _query.Text,
                Instrument = _query.Instrument,
                Page = page,
            }).Forget();
        }

        private static void CycleInstrument()
        {
            int index = Array.IndexOf(InstrumentCycle, _query.Instrument);
            var next = InstrumentCycle[(index + 1) % InstrumentCycle.Length];

            Dialogs.ClearDialog();
            RunSearch(new ChartSearchQuery
            {
                Text = _query.Text,
                Instrument = next,
                Page = 1,
            }).Forget();
        }

        private static string FormatChart(RemoteChart chart)
        {
            var sb = new StringBuilder();
            sb.Append("<b>").Append(Plain(chart.Name)).Append("</b> - ").Append(Plain(chart.Artist));

            sb.Append("   <size=75%>");
            if (ChartNaming.Clean(chart.Charter).Length > 0)
            {
                sb.Append(Localize.KeyFormat(KEY + "ByCharter", Plain(chart.Charter))).Append(" | ");
            }
            sb.Append(ChartNaming.FormatLength(chart.LengthMs));

            string parts = FormatParts(chart);
            if (parts.Length > 0)
            {
                sb.Append(" | ").Append(parts);
            }

            switch (_library.Match(chart))
            {
                case LibraryMatch.SameChart:
                    sb.Append(" | <color=#5BD67A>").Append(Localize.Key(KEY + "InLibrary")).Append("</color>");
                    break;
                case LibraryMatch.SameSong:
                    sb.Append(" | <color=#E8C547>").Append(Localize.Key(KEY + "OtherChartInLibrary")).Append("</color>");
                    break;
            }
            sb.Append("</size>");

            return sb.ToString();
        }

        private static string FormatParts(RemoteChart chart)
        {
            var parts = new List<string>(5);
            void Add(string part, int difficulty)
            {
                if (difficulty >= 0)
                {
                    parts.Add(Localize.Key(KEY + "Part." + part) + difficulty);
                }
            }

            Add("Guitar", chart.DiffGuitar);
            Add("Bass", chart.DiffBass);
            Add("Drums", chart.DiffDrums);
            Add("Keys", chart.DiffKeys);
            Add("Vocals", chart.DiffVocals);

            return string.Join(" ", parts);
        }

        private static string DescribeQuery(ChartSearchQuery query)
        {
            string text = string.IsNullOrWhiteSpace(query.Text)
                ? Localize.Key(KEY + "NewestQuery")
                : "\"" + Plain(query.Text) + "\"";

            return query.Instrument == ChartInstrumentFilter.Any
                ? text
                : text + " | " + InstrumentName(query.Instrument);
        }

        private static string InstrumentName(ChartInstrumentFilter instrument)
        {
            return Localize.Key(KEY + "Instrument." + instrument);
        }

        /// <summary>Remote text, with its rich text tags removed and the rest shown literally.</summary>
        private static string Plain(string s)
        {
            return "<noparse>" + ChartNaming.Clean(s).Replace("</noparse>", string.Empty) + "</noparse>";
        }

        #endregion

        #region Destination

        private static void ShowFolderPicker(RemoteChart chart)
        {
            string last = SettingsManager.Settings.LastChartDownloadFolder;
            var folders = GetFolderChoices(last);

            var dialog = Dialogs.ShowList(Localize.KeyFormat(KEY + "ChooseFolderTitle", Plain(chart.Name)));
            dialog.ClearButtons();

            foreach (string folder in folders)
            {
                string target = folder;
                string label = "<noparse>" + folder + "</noparse>";
                if (PathsEqual(folder, last))
                {
                    label += " " + Localize.Key(KEY + "LastUsed");
                }

                dialog.AddNavigatableListButton(label, () =>
                {
                    Dialogs.ClearDialog();
                    BeginDownload(chart, target);
                });
            }

            dialog.AddNavigatableListButton(Localize.Key(KEY + "Browse"), () =>
            {
                Dialogs.ClearDialog();
                string start = folders.Count > 0 ? folders[0] : null;
                FileExplorerHelper.OpenChooseFolder(start,
                    folder => BeginDownload(chart, folder),
                    () => ShowFolderPicker(chart));
            });

            dialog.AddDialogButton("Menu.Common.Back", MenuData.Colors.CancelButton, () =>
            {
                Dialogs.ClearDialog();
                ShowResults();
            });

            dialog.SelectFirstEntry();
        }

        /// <summary>Last used folder first, then the configured song folders; only folders that exist.</summary>
        private static List<string> GetFolderChoices(string last)
        {
            var result = new List<string>();
            void Add(string folder)
            {
                if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return;
                if (result.Exists(f => PathsEqual(f, folder))) return;
                result.Add(folder);
            }

            Add(last);
            foreach (string folder in SettingsManager.Settings.SongFolders)
            {
                Add(folder);
            }

            return result;
        }

        private static void BeginDownload(RemoteChart chart, string folder)
        {
            if (!Directory.Exists(folder))
            {
                ShowError(Localize.KeyFormat(KEY + "FolderMissing", folder), () => ShowFolderPicker(chart));
                return;
            }

            SettingsManager.Settings.LastChartDownloadFolder = folder;
            SettingsManager.SaveSettings();

            string fileName = ChartNaming.MakeFileName(chart);
            string finalPath = Path.Combine(folder, fileName);

            if (File.Exists(finalPath))
            {
                var dialog = Dialogs.ShowMessage(Localize.Key(KEY + "ExistsTitle"),
                    Localize.KeyFormat(KEY + "ExistsMessage", "<noparse>" + fileName + "</noparse>"));
                dialog.ClearButtons();
                dialog.AddDialogButton("Menu.Common.Back", MenuData.Colors.CancelButton, () =>
                {
                    Dialogs.ClearDialog();
                    ShowFolderPicker(chart);
                });
                dialog.AddDialogButton(KEY + "Replace", MenuData.Colors.ConfirmButton, () =>
                {
                    Dialogs.ClearDialog();
                    Download(chart, folder, finalPath).Forget();
                });
                return;
            }

            Download(chart, folder, finalPath).Forget();
        }

        #endregion

        #region Download

        private static async UniTaskVoid Download(RemoteChart chart, string folder, string finalPath)
        {
            using var cts = new CancellationTokenSource();

            string tempPath = finalPath + ".part";
            string display = Plain(chart.Artist) + " - " + Plain(chart.Name);

            var dialog = Dialogs.ShowMessage(Localize.Key(KEY + "DownloadingTitle"), display);
            dialog.ClearButtons();
            dialog.AddDialogButton("Menu.Common.Cancel", MenuData.Colors.CancelButton, () => cts.Cancel());
            var progress = new ProgressLabel(dialog.Message, display);

            try
            {
                DeleteQuietly(tempPath);

                await Source.DownloadAsync(chart, tempPath, progress, cts.Token);

                // Move into place only once complete, so a scan never sees a half-written chart
                if (File.Exists(finalPath))
                {
                    File.Replace(tempPath, finalPath, null);
                }
                else
                {
                    File.Move(tempPath, finalPath);
                }

                _downloadedAny = true;
                _library.Add(chart);

                Dialogs.ClearDialog();
                ToastManager.ToastSuccess(Localize.KeyFormat(KEY + "Downloaded", ChartNaming.Clean(chart.Name)));
                if (!IsScannedFolder(folder))
                {
                    ToastManager.ToastWarning(Localize.KeyFormat(KEY + "NotInSongFolders", folder));
                }
            }
            catch (OperationCanceledException)
            {
                DeleteQuietly(tempPath);
                Dialogs.ClearDialog();
                ToastManager.ToastInformation(Localize.Key(KEY + "Cancelled"));
            }
            catch (Exception ex)
            {
                DeleteQuietly(tempPath);
                Dialogs.ClearDialog();
                ShowError(ex, ShowResults);
                return;
            }

            ShowResults();
        }

        private sealed class ProgressLabel : IProgress<float>
        {
            private readonly TextMeshProUGUI _label;
            private readonly string _header;

            public ProgressLabel(TextMeshProUGUI label, string header)
            {
                _label = label;
                _header = header;
            }

            public void Report(float value)
            {
                // Unity's null check: the dialog may already be gone
                if (_label != null)
                {
                    _label.text = _header + "\n" + Localize.Percent(UnityEngine.Mathf.Clamp01(value));
                }
            }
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

        #endregion

        #region Helpers

        private static async UniTaskVoid Close()
        {
            Dialogs.ClearDialog();
            _open = false;
            _results = null;

            if (!_downloadedAny || _refreshLibrary == null)
            {
                return;
            }

            _downloadedAny = false;
            try
            {
                await _refreshLibrary();
            }
            catch (Exception ex)
            {
                YargLogger.LogException(ex, "Song rescan after chart download failed");
                ToastManager.ToastError(Localize.KeyFormat(KEY + "RescanFailed", ex.Message));
            }
        }

        private static void ShowError(Exception ex, Action back)
        {
            string message;
            if (ex is ChartSourceException)
            {
                message = ex.Message;
            }
            else
            {
                YargLogger.LogException(ex, "Chart downloader error");
                message = Localize.KeyFormat(KEY + "UnexpectedError", ex.Message);
            }

            ShowError(message, back);
        }

        private static void ShowError(string message, Action back)
        {
            var dialog = Dialogs.ShowMessage(Localize.Key(KEY + "ErrorTitle"), "<noparse>" + message + "</noparse>");
            dialog.ClearButtons();
            dialog.AddDialogButton("Menu.Common.Back", MenuData.Colors.CancelButton, () =>
            {
                Dialogs.ClearDialog();
                back();
            });
        }

        private static void DeleteQuietly(string path)
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch (Exception ex)
            {
                YargLogger.LogException(ex, $"Could not delete {path}");
            }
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
    }
}
