using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using SimpleFileBrowser;
using UnityEngine;
using YARG.Core.Logging;
using YARG.Downloads;
using YARG.Localization;
using YARG.Menu.MusicLibrary;
using YARG.Menu.Persistent;
using YARG.Settings;

namespace YARG.Menu.Downloads
{
    /// <summary>
    /// The game side of <see cref="ChartSupplementQueue"/>, alive for the whole session (supplements outlive the
    /// downloads menu): finds the generator from the settings, toasts each finished run, and rescans the song
    /// library once a run changed a chart. The rescan waits until the game is idle in the main menu or the music
    /// library (never in a song, a dialog or the loading screen) and until no other supplement is queued, so one
    /// rescan covers a batch. While the downloads menu is open it only marks the menu, which rescans on leave as
    /// it does after downloads.
    /// </summary>
    public static class ChartSupplementFeedback
    {
        private const string KEY = "Menu.Downloads.Supplement.";

        private static bool _installed;
        private static bool _rescanPending;
        private static bool _rescanWaiting;
        private static readonly HashSet<SupplementJob> _reported = new();

        /// <summary>Hooks the queue up (once).</summary>
        public static void Install()
        {
            if (_installed) return;
            _installed = true;

            ChartSupplementQueue.Locate = Locate;
            ChartSupplementQueue.JobChanged += OnJobChanged;
            ChartSupplementQueue.ChartWritten += OnChartWritten;
        }

        /// <summary>The configured generator folder and its Python (either null when missing).</summary>
        public static (string Python, string Generator) Locate()
        {
            var settings = SettingsManager.Settings;
            string generator = ChartSupplementer.FindGenerator(settings.SupplementGeneratorPath);
            return (ChartSupplementer.FindPython(settings.SupplementPythonPath, generator), generator);
        }

        public static bool IsSetUp
        {
            get
            {
                var (python, generator) = Locate();
                return python != null && generator != null;
            }
        }

        /// <summary>"Supplemented", "Supplementing 40%"... for the queue panel and the details panel.</summary>
        public static string StateText(SupplementJob job, string positive, string warning, string failed)
        {
            return job.State switch
            {
                SupplementState.Queued  => Localize.Key(KEY + "Queued"),
                SupplementState.Running => Localize.KeyFormat(KEY + "Running", Localize.Percent(job.Progress)),
                SupplementState.Done when job.Outcome is { Written: true } =>
                    $"<color={positive}>" + Localize.Key(KEY + "Done") + "</color>",
                SupplementState.Done    => $"<color={warning}>" + Localize.Key(KEY + "Nothing") + "</color>",
                SupplementState.Failed  => $"<color={failed}>" + Localize.Key(KEY + "Failed") + "</color>",
                _                       => Localize.Key("Menu.Downloads.Cancelled"),
            };
        }

        /// <summary>The run's one-line report (parts added and skipped), or its error.</summary>
        public static string Detail(SupplementJob job)
        {
            if (job.State == SupplementState.Running) return job.Status ?? string.Empty;
            if (job.Outcome != null) return ChartSupplementer.Summary(job.Outcome);
            return job.Error ?? string.Empty;
        }

        private static void OnJobChanged(SupplementJob job)
        {
            if (job.IsPending || job.State == SupplementState.Cancelled || !_reported.Add(job)) return;

            // Forget jobs the queue no longer keeps
            _reported.RemoveWhere(j => !Contains(ChartSupplementQueue.Jobs, j));

            string title = "<noparse>" + job.Title + "</noparse>";
            string detail = "<noparse>" + Detail(job) + "</noparse>";
            switch (job.State)
            {
                case SupplementState.Done when job.Outcome is { Written: true }:
                    ToastManager.ToastSuccess(Localize.KeyFormat(KEY + "Toast", title, detail));
                    break;
                case SupplementState.Done:
                    ToastManager.ToastInformation(Localize.KeyFormat(KEY + "NothingToast", title, detail));
                    break;
                case SupplementState.Failed:
                    ToastManager.ToastError(Localize.KeyFormat(KEY + "FailedToast", title, detail));
                    break;
            }
        }

        private static bool Contains(IReadOnlyList<SupplementJob> jobs, SupplementJob job)
        {
            foreach (var j in jobs)
            {
                if (ReferenceEquals(j, job)) return true;
            }
            return false;
        }

        /// <summary>A rescan is starting anyway (the downloads menu was left): no need for ours.</summary>
        public static void RescanStarted()
        {
            _rescanPending = false;
        }

        private static void OnChartWritten(SupplementJob job)
        {
            // The downloads menu rescans when it is left
            if (ChartDownloadMenu.MarkLibraryChanged()) return;

            _rescanPending = true;
            RescanWhenIdle().Forget();
        }

        private static async UniTaskVoid RescanWhenIdle()
        {
            if (_rescanWaiting) return;
            _rescanWaiting = true;
            try
            {
                while (_rescanPending)
                {
                    await UniTask.Delay(1000, DelayType.Realtime);
                    if (!CanRescanNow(out var menu)) continue;

                    _rescanPending = false;
                    if (menu == MenuManager.Menu.MusicLibrary &&
                        UnityEngine.Object.FindAnyObjectByType<MusicLibraryMenu>() is { isActiveAndEnabled: true } library)
                    {
                        // The library's own refresh (it also redraws the list)
                        library.RefreshSongs();
                    }
                    else
                    {
                        await ChartDownloadMenu.RefreshLibraryWithLoadingScreen();
                        MusicLibraryMenu.SetReload(MusicLibraryReloadState.Full);
                    }
                }
            }
            catch (Exception ex)
            {
                YargLogger.LogException(ex, "Song rescan after a chart supplement failed");
                ToastManager.ToastError(Localize.KeyFormat("Menu.Downloads.RescanFailed", ex.Message));
            }
            finally
            {
                _rescanWaiting = false;
            }
        }

        private static bool CanRescanNow(out MenuManager.Menu menu)
        {
            menu = MenuManager.Menu.None;
            if (ChartSupplementQueue.PendingCount > 0) return false;
            if (GlobalVariables.Instance == null || GlobalVariables.Instance.CurrentScene != SceneIndex.Menu) return false;
            if (MenuManager.Instance == null || LoadingScreen.IsActive || FileBrowser.IsOpen) return false;
            if (DialogManager.Instance != null && DialogManager.Instance.IsDialogShowing) return false;

            menu = MenuManager.Instance.CurrentMenu;
            return menu is MenuManager.Menu.MainMenu or MenuManager.Menu.MusicLibrary;
        }
    }
}
