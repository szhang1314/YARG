using System;
using System.Collections.Generic;
using System.IO;
using Cysharp.Threading.Tasks;
using SimpleFileBrowser;
using UnityEngine;
using YARG.Core.Logging;
using YARG.Downloads;
using YARG.Helpers;
using YARG.Localization;
using YARG.Menu.MusicLibrary;
using YARG.Menu.Persistent;
using YARG.Settings;
using YARG.Song;

namespace YARG.Menu.Downloads
{
    /// <summary>
    /// The game side of the download queue (<see cref="ChartDownloadQueue"/> and the <see cref="ChartSupplementQueue"/>
    /// runs that follow the downloads), alive for the whole session:
    /// <list type="bullet">
    /// <item>it says when the queue may work: while the downloads menu is open, and anywhere else when "Run in
    /// Background" is on. Otherwise leaving the menu pauses it, and opening the menu lets it go on;</item>
    /// <item>it toasts every finished download, and starts the supplement that was to follow;</item>
    /// <item>it keeps what is waiting over a restart (<see cref="ChartQueueStore"/>). Those jobs wait, whatever the
    /// switch says, until the downloads menu is opened;</item>
    /// <item>it rescans the song library once charts were added or changed (see <see cref="RescanWhenIdle"/>).</item>
    /// </list>
    /// </summary>
    public static class ChartQueueSession
    {
        private const string KEY = "Menu.Downloads.";

        private static bool _installed;
        private static bool _menuOpen;
        private static bool _restored;
        private static bool _saving;
        private static bool _warnedNoGenerator;

        private static bool _libraryChanged;
        private static bool _newSongs;
        private static bool _rescanWaiting;

        /// <summary>Hooks the queues up (once, when the game has loaded) and puts back what was waiting.</summary>
        public static void Install()
        {
            if (_installed) return;
            _installed = true;

            ChartDownloadQueue.OnyxPath = OnyxConverter.Find(SettingsManager.Settings.OnyxPath);
            ChartDownloadQueue.Finished += OnDownloadFinished;
            ChartSupplementQueue.Locate = ChartSupplementFeedback.Locate;
            ChartSupplementQueue.Finished += OnSupplementFinished;

            // Whatever the queue is running must not go on without the game
            Application.quitting += ChartQueueStore.SaveAndClose;
            Application.quitting += ChartProcesses.KillAll;

            RestoreQueue();
        }

        #region Over a restart

        private static void RestoreQueue()
        {
            _restored = true;
            ApplyBackgroundSetting();
            int count = 0;
            try
            {
                count = ChartQueueStore.Load(Path.Combine(PathHelper.PersistentDataPath, "chart_downloads", "queue.json"),
                    name => Array.Find(ChartDownloadMenu.Sources, source => source.Name == name));
            }
            catch (Exception ex)
            {
                YargLogger.LogException(ex, "Could not put the saved download queue back");
            }

            ChartDownloadQueue.JobChanged += OnDownloadChanged;
            ChartSupplementQueue.JobChanged += OnSupplementChanged;

            if (count > 0)
            {
                ToastManager.ToastInformation(Localize.KeyFormat(KEY + "RestoredToast", count));
            }
        }

        private static void OnDownloadChanged(ChartDownloadJob job) => SaveQueue().Forget();
        private static void OnSupplementChanged(SupplementJob job) => SaveQueue().Forget();

        /// <summary>Once at the end of the frame, when a finished download has queued the run that follows it.</summary>
        private static async UniTaskVoid SaveQueue()
        {
            if (_saving) return;
            _saving = true;
            await UniTask.Yield(PlayerLoopTiming.LastPostLateUpdate);
            _saving = false;
            ChartQueueStore.Save();
        }

        #endregion

        /// <summary>Downloads and supplement runs that wait or run.</summary>
        public static int PendingCount => ChartDownloadQueue.PendingCount + ChartSupplementQueue.PendingCount;

        #region Run While You Play

        /// <summary>The downloads menu was opened or left.</summary>
        public static void SetMenuOpen(bool open)
        {
            if (_menuOpen == open) return;
            _menuOpen = open;
            if (open) _restored = false;

            ApplyBackgroundSetting();
            if (!open) RescanWhenIdle().Forget();
        }

        /// <summary>
        /// The one rule: the queue works while the downloads menu is open, or anywhere when "Run While You Play" is on,
        /// except after a restart: then it waits for the menu to be opened once. Call it whenever either changes.
        /// </summary>
        public static void ApplyBackgroundSetting()
        {
            // No settings yet: they are being loaded (and there is nothing queued)
            bool paused = !_menuOpen && (_restored || SettingsManager.Settings is { } settings &&
                !settings.DownloadInBackground.Value);
            if (paused == ChartDownloadQueue.Paused) return;

            int left = PendingCount;
            ChartDownloadQueue.Paused = paused;
            ChartSupplementQueue.Paused = paused;

            if (paused && left > 0)
            {
                ToastManager.ToastInformation(Localize.KeyFormat(KEY + "PausedToast", left));
            }
        }

        #endregion

        #region Finished jobs

        private static void OnDownloadFinished(ChartDownloadJob job)
        {
            string name = ChartNaming.Clean(job.Chart.Name);
            if (job.State == ChartDownloadState.Failed)
            {
                ToastManager.ToastError(Localize.KeyFormat(KEY + "FailedToast", name, job.Error));
                return;
            }

            if (job.NeedsManualExtraction)
            {
                // YARG can't read .rar/.7z, and there's no extractor for them in the game
                ToastManager.ToastWarning(Localize.KeyFormat(KEY + "ExtractToast", name,
                    Path.GetFileName(job.FinalPath)));
            }
            else if (job.EncryptedCons.Count > 0)
            {
                // A Rock Band package YARG's scan would skip ("unsupported encryption")
                ToastManager.ToastWarning(Localize.KeyFormat(job.ConvertError != null
                    ? KEY + "ConvertFailedToast"
                    : KEY + "EncryptedToast", name, job.ConvertError ?? string.Empty));
            }
            else
            {
                _newSongs = true;
                OnLibraryChanged();

                if (job.NotThere.Count > 0)
                {
                    ToastManager.ToastWarning(ChartPartsText.LessToast(job, name));
                }
                else
                {
                    ToastManager.ToastSuccess(Localize.KeyFormat(job.Converted
                        ? KEY + "ConvertedToast"
                        : KEY + "DownloadedToast", name));
                }
                if (!IsScannedFolder(job.Folder))
                {
                    ToastManager.ToastWarning(Localize.KeyFormat(KEY + "NotInSongFolders", job.Folder));
                }
            }

            // Taken off the queue while it finished: so is what was to follow
            if (job.Removed) return;

            bool asked = job.SupplementAfter.HasValue;
            if (asked || (job.IsPlayable && SettingsManager.Settings.AutoSupplementDownloads.Value))
            {
                var (url, lyrics) = job.SupplementAfter.GetValueOrDefault();
                Supplement(job, url, lyrics, !asked);
            }
        }

        /// <summary>Queues a supplement run for an installed download.</summary>
        /// <param name="automatic">Started by the auto-supplement setting: then a chart that can't is passed over.</param>
        public static void Supplement(ChartDownloadJob job, string url, string lyrics, bool automatic)
        {
            string chartPath = job.IsPlayable ? ChartSupplementer.FindChart(job.FinalPath) : null;
            if (chartPath == null)
            {
                // CON packages, archives left to extract, packs of several songs
                if (!automatic)
                {
                    ToastManager.ToastWarning(Localize.KeyFormat(KEY + "Supplement.NotSupplementable",
                        ChartNaming.Clean(job.Chart.Name)));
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

            ChartSupplementQueue.Enqueue(job, chartPath, url, lyrics, automatic);
        }

        private static void OnSupplementFinished(SupplementJob job)
        {
            ChartSupplementFeedback.Toast(job);
            if (job.Outcome is not { Written: true }) return;

            OnLibraryChanged();
            ChartDownloadQueue.Recount(job.Download).Forget();
        }

        #endregion

        #region Library rescan

        private static void OnLibraryChanged()
        {
            _libraryChanged = true;
            RescanWhenIdle().Forget();
        }

        /// <summary>
        /// Rescans the library once, as soon as the downloads menu is closed and the game is idle in the main menu or
        /// the music library (never in a song, a dialog or the loading screen).
        /// </summary>
        private static async UniTaskVoid RescanWhenIdle()
        {
            if (_rescanWaiting) return;
            _rescanWaiting = true;
            try
            {
                // When the downloads menu is left, the menu below shows up first
                await UniTask.NextFrame();
                while (_libraryChanged && !_menuOpen)
                {
                    if (!CanRescanNow(out var menu))
                    {
                        await UniTask.Delay(500, DelayType.Realtime);
                        continue;
                    }

                    _libraryChanged = false;
                    _newSongs = false;
                    if (menu == MenuManager.Menu.MusicLibrary &&
                        UnityEngine.Object.FindAnyObjectByType<MusicLibraryMenu>() is { isActiveAndEnabled: true } library)
                    {
                        // The library's own refresh (it also redraws the list)
                        library.RefreshSongs();
                    }
                    else
                    {
                        using var context = new LoadingContext();
                        await SongContainer.RunRefresh(false, context);
                        MusicLibraryMenu.SetReload(MusicLibraryReloadState.Full);
                    }
                }
            }
            catch (Exception ex)
            {
                YargLogger.LogException(ex, "Song rescan after chart downloads failed");
                ToastManager.ToastError(Localize.KeyFormat(KEY + "RescanFailed", ex.Message));
            }
            finally
            {
                _rescanWaiting = false;
            }
        }

        private static bool CanRescanNow(out MenuManager.Menu menu)
        {
            menu = MenuManager.Menu.None;

            // One rescan for everything on its way, and never while a song is half installed. Songs the library doesn't
            // have yet wait for the downloads only: they are playable, and supplement runs take minutes each.
            if (ChartDownloadQueue.IsRunning || (!_newSongs && ChartSupplementQueue.IsRunning)) return false;

            if (GlobalVariables.Instance == null || GlobalVariables.Instance.CurrentScene != SceneIndex.Menu) return false;
            if (MenuManager.Instance == null || LoadingScreen.IsActive || FileBrowser.IsOpen) return false;
            if (DialogManager.Instance != null && DialogManager.Instance.IsDialogShowing) return false;

            menu = MenuManager.Instance.CurrentMenu;
            return menu is MenuManager.Menu.MainMenu or MenuManager.Menu.MusicLibrary;
        }

        #endregion

        /// <summary>Whether the song scan covers <paramref name="folder"/>.</summary>
        public static bool IsScannedFolder(string folder)
        {
            var roots = new List<string>(SettingsManager.Settings.SongFolders);
            if (!string.IsNullOrEmpty(PathHelper.SetlistPath))
            {
                roots.Add(PathHelper.SetlistPath);
            }

            string target = NormalizeFolder(folder);
            foreach (string root in roots)
            {
                if (string.IsNullOrWhiteSpace(root)) continue;
                string normalizedRoot = NormalizeFolder(root);
                if (normalizedRoot != null && target != null &&
                    target.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>The full path with a trailing separator, or null when it isn't a valid path.</summary>
        public static string NormalizeFolder(string path)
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
    }
}
