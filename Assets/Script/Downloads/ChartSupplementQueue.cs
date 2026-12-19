using System;
using System.Collections.Generic;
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
        /// <summary>"Artist - Song", for the queue panel and toasts.</summary>
        public string Title { get; }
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

        public bool IsPending => State is SupplementState.Queued or SupplementState.Running;

        internal CancellationTokenSource Cancellation;

        internal SupplementJob(string title, string chartPath, string audioUrl, string lyrics, bool automatic)
        {
            Title = title;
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
        private static bool _running;

        /// <summary>A job was added, changed state or made progress. Always raised on the main thread.</summary>
        public static event Action<SupplementJob> JobChanged;

        /// <summary>A run changed a chart file (the song library needs a rescan). Raised on the main thread.</summary>
        public static event Action<SupplementJob> ChartWritten;

        /// <summary>Resolves the player's generator checkout and Python when a job starts (null: not set up).</summary>
        public static Func<(string Python, string Generator)> Locate;

        public static IReadOnlyList<SupplementJob> Jobs => _jobs;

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

        /// <summary>Queues a run; returns the pending one instead if this chart is already queued or running.</summary>
        public static SupplementJob Enqueue(string title, string chartPath, string audioUrl, string lyrics,
            bool automatic)
        {
            if (Find(chartPath) is { IsPending: true } existing)
            {
                return existing;
            }

            var job = new SupplementJob(title, chartPath, audioUrl, lyrics, automatic);
            _jobs.Add(job);
            TrimFinished();
            JobChanged?.Invoke(job);

            if (!_running)
            {
                Run().Forget();
            }
            return job;
        }

        public static void Cancel(SupplementJob job)
        {
            switch (job.State)
            {
                case SupplementState.Queued:
                    job.State = SupplementState.Cancelled;
                    JobChanged?.Invoke(job);
                    break;
                case SupplementState.Running:
                    // Run() reports it once the script has been stopped
                    job.Cancellation?.Cancel();
                    break;
            }
        }

        private static async UniTaskVoid Run()
        {
            _running = true;
            try
            {
                while (true)
                {
                    var job = _jobs.Find(j => j.State == SupplementState.Queued);
                    if (job == null) break;
                    await RunJob(job);
                }
            }
            finally
            {
                _running = false;
            }
        }

        private static async UniTask RunJob(SupplementJob job)
        {
            using var cts = new CancellationTokenSource();
            job.Cancellation = cts;
            job.State = SupplementState.Running;
            job.Progress = 0f;
            job.Status = null;
            JobChanged?.Invoke(job);

            try
            {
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

                var token = cts.Token;
                var task = UniTask.RunOnThreadPool(
                    () => ChartSupplementer.Run(python, generator, job.ChartPath, job.AudioUrl, job.Lyrics, OnEvent,
                        token),
                    cancellationToken: token);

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
                job.State = SupplementState.Cancelled;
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

            JobChanged?.Invoke(job);
            if (job.State == SupplementState.Done && job.Outcome is { Written: true })
            {
                ChartWritten?.Invoke(job);
            }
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
