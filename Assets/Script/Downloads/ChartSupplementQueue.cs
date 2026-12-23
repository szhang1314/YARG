using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json.Linq;
using YARG.Core.Logging;

namespace YARG.Downloads
{
    public enum SupplementState
    {
        Queued,
        Running,
        Done,
        Failed,
        Cancelled,
    }

    public sealed class SupplementJob
    {
        /// <summary>The download whose chart it is.</summary>
        public ChartDownloadJob Download { get; }
        /// <summary>"Artist - Song", for toasts.</summary>
        public string Title => ChartNaming.Clean(Download.Chart.Artist) + " - " + ChartNaming.Clean(Download.Chart.Name);
        /// <summary>The .sng file or chart folder being supplemented.</summary>
        public string ChartPath { get; }
        public string AudioUrl { get; }
        public string Lyrics { get; }
        /// <summary>Started by the auto-supplement setting (not the Download + Supplement button).</summary>
        public bool Automatic { get; }

        public SupplementState State { get; internal set; } = SupplementState.Queued;
        /// <summary>0..1 while running (coarse: per stage and per part).</summary>
        public float Progress { get; internal set; }
        /// <summary>The generator's current step ("generating drums"), while running.</summary>
        public string Status { get; internal set; }
        /// <summary>The final report once Done or Failed (null if the run never got that far).</summary>
        public SupplementOutcome Outcome { get; internal set; }
        /// <summary>Why it failed, when <see cref="State"/> is Failed.</summary>
        public string Error { get; internal set; }

        /// <summary>The player took it off the queue. A running one goes once the script has been stopped.</summary>
        public bool Removed { get; internal set; }

        /// <summary>Waiting or running.</summary>
        public bool IsPending => !Removed && State is SupplementState.Queued or SupplementState.Running;

        /// <summary>Set while it runs.</summary>
        internal CancellationTokenSource Cancellation;

        internal SupplementJob(ChartDownloadJob download, string chartPath, string audioUrl, string lyrics,
            bool automatic)
        {
            Download = download;
            ChartPath = chartPath;
            AudioUrl = audioUrl;
            Lyrics = lyrics;
            Automatic = automatic;
        }
    }

    /// <summary>
    /// Supplement runs (see <see cref="ChartSupplementer"/>), one at a time in the order they were queued. One
    /// queue for the whole game (it outlives the downloads menu): the generator loads several GPU models and the
    /// separator, so two runs at once could run a 16 GB machine out of memory. The generator itself also holds a
    /// machine-wide lock, so a run started from a terminal waits too. The script runs at below-normal priority on
    /// a worker thread; the game never waits for it.
    /// </summary>
    public static class ChartSupplementQueue
    {
        private const int KEEP_FINISHED = 20;

        private static readonly List<SupplementJob> _jobs = new();
        private static bool _paused;

        /// <summary>A job was added, changed state, made progress or was removed. Raised on the main thread.</summary>
        public static event Action<SupplementJob> JobChanged;

        /// <summary>A run came to its end, Done or Failed (not when it was stopped). Raised on the main thread.</summary>
        public static event Action<SupplementJob> Finished;

        /// <summary>Resolves the player's generator checkout and Python when a job starts (null: not set up).</summary>
        public static Func<(string Python, string Generator)> Locate;

        public static IReadOnlyList<SupplementJob> Jobs => _jobs;

        /// <summary>A job is running, or being stopped.</summary>
        public static bool IsRunning { get; private set; }

        /// <summary>
        /// While set, nothing starts. Setting it stops the running script; its job waits again in its old place and
        /// starts over once the queue goes on (the script writes the chart only at its very end).
        /// </summary>
        public static bool Paused
        {
            get => _paused;
            set
            {
                if (_paused == value) return;
                _paused = value;

                if (value)
                {
                    _jobs.Find(j => j.Cancellation != null)?.Cancellation.Cancel();
                }
                else
                {
                    Start();
                }
            }
        }

        /// <summary>Jobs waiting or running.</summary>
        public static int PendingCount
        {
            get
            {
                int count = 0;
                foreach (var job in _jobs)
                {
                    if (job.IsPending) count++;
                }
                return count;
            }
        }

        /// <summary>The newest job for this chart, or null.</summary>
        public static SupplementJob Find(string chartPath)
        {
            for (int i = _jobs.Count - 1; i >= 0; i--)
            {
                if (string.Equals(_jobs[i].ChartPath, chartPath, StringComparison.OrdinalIgnoreCase)) return _jobs[i];
            }
            return null;
        }

        /// <summary>
        /// Queues a run on the chart of <paramref name="download"/>, installed at <paramref name="chartPath"/>, unless
        /// that chart is already queued or running.
        /// </summary>
        public static void Enqueue(ChartDownloadJob download, string chartPath, string audioUrl, string lyrics,
            bool automatic)
        {
            var existing = Find(chartPath);
            if (existing is { IsPending: true })
            {
                download.Supplement = existing;
                return;
            }

            // One row per chart: a new run replaces the finished one in the list
            if (existing != null) Remove(existing);

            var job = new SupplementJob(download, chartPath, audioUrl, lyrics, automatic);
            download.Supplement = job;
            _jobs.Add(job);
            TrimFinished();
            JobChanged?.Invoke(job);
            Start();
        }

        /// <summary>
        /// Takes a job off the queue, whatever its state: a waiting one is dropped, a running one stopped first (the
        /// chart stays as it was), a finished one only leaves the list.
        /// </summary>
        public static void Remove(SupplementJob job)
        {
            if (job.Removed) return;
            job.Removed = true;

            if (job.Cancellation != null)
            {
                // RunJob() ends it once the script has been stopped
                job.Cancellation.Cancel();
            }
            else
            {
                if (job.State == SupplementState.Queued) job.State = SupplementState.Cancelled;
                _jobs.Remove(job);
            }

            JobChanged?.Invoke(job);
        }

        /// <summary>Puts a job of the last session back (see <see cref="ChartQueueStore"/>); the queue is paused.</summary>
        internal static void Restore(SupplementJob job)
        {
            job.Download.Supplement = job;
            _jobs.Add(job);
            JobChanged?.Invoke(job);
        }

        private static void Start()
        {
            if (!IsRunning && !_paused)
            {
                Run().Forget();
            }
        }

        private static async UniTaskVoid Run()
        {
            IsRunning = true;
            try
            {
                while (!_paused && _jobs.Find(j => j.State == SupplementState.Queued) is { } job)
                {
                    await RunJob(job);
                }
            }
            finally
            {
                IsRunning = false;
            }
        }

        private static async UniTask RunJob(SupplementJob job)
        {
            using var cts = new CancellationTokenSource();
            bool stopped = false;
            job.Cancellation = cts;
            job.State = SupplementState.Running;
            job.Progress = 0f;
            job.Status = null;
            JobChanged?.Invoke(job);

            try
            {
                // It may have waited for days
                if (!File.Exists(job.ChartPath) && !Directory.Exists(job.ChartPath))
                {
                    throw new ChartSourceException($"The chart is no longer there: {job.ChartPath}");
                }

                var (python, generator) = Locate?.Invoke() ?? (null, null);
                if (generator == null)
                {
                    throw new ChartSourceException("The chart generator folder is not set (Download + Supplement asks for it).");
                }
                if (python == null)
                {
                    throw new ChartSourceException("No Python found for the chart generator (expected .venv in its folder).");
                }

                // Events arrive on the worker thread; the main thread picks them up below
                int dirty = 0;
                void OnEvent(JObject ev)
                {
                    if ((string) ev["event"] != "progress") return;
                    job.Progress = Math.Clamp((float?) ev["fraction"] ?? job.Progress, 0f, 1f);
                    job.Status = (string) ev["message"] ?? job.Status;
                    Interlocked.Exchange(ref dirty, 1);
                }

                // Only Run itself looks at the token: a run that finished after all must count as finished
                var token = cts.Token;
                var task = UniTask.RunOnThreadPool(
                    () => ChartSupplementer.Run(python, generator, job.ChartPath, job.AudioUrl, job.Lyrics, OnEvent,
                        token));

                // Poll on the main thread so listeners never see a worker thread
                var awaiter = task.GetAwaiter();
                while (!awaiter.IsCompleted)
                {
                    await UniTask.Delay(250, DelayType.Realtime);
                    if (Interlocked.Exchange(ref dirty, 0) == 1) JobChanged?.Invoke(job);
                }

                // GetResult, not a second await: a UniTask can be consumed only once
                var outcome = awaiter.GetResult();
                job.Outcome = outcome;
                job.Progress = 1f;
                if (outcome.Ok)
                {
                    job.State = SupplementState.Done;
                }
                else
                {
                    job.Error = outcome.Error;
                    job.State = SupplementState.Failed;
                }
            }
            catch (OperationCanceledException)
            {
                // Taken off the queue, or the queue was paused: then it waits again
                stopped = true;
                job.State = job.Removed ? SupplementState.Cancelled : SupplementState.Queued;
            }
            catch (Exception ex)
            {
                if (ex is not ChartSourceException)
                {
                    YargLogger.LogException(ex, "Chart supplement failed");
                }
                job.Error = ex.Message;
                job.State = SupplementState.Failed;
            }
            finally
            {
                job.Cancellation = null;
            }

            if (job.Removed) _jobs.Remove(job);
            JobChanged?.Invoke(job);
            if (!stopped) Finished?.Invoke(job);
        }

        private static void TrimFinished()
        {
            int finished = 0;
            for (int i = _jobs.Count - 1; i >= 0; i--)
            {
                if (_jobs[i].IsPending) continue;
                if (++finished > KEEP_FINISHED) _jobs.RemoveAt(i);
            }
        }
    }
}
