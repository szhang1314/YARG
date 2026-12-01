using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Cysharp.Threading.Tasks;
using YARG.Core.Logging;

namespace YARG.Downloads
{
    public enum ChartDownloadState
    {
        Queued,
        Downloading,
        Done,
        Failed,
        Cancelled,
    }

    public sealed class ChartDownloadJob
    {
        public RemoteChart Chart { get; }
        public string Folder { get; }

        /// <summary>
        /// Where the chart is expected to go (from its expected kind); the player agreed to replace it if it
        /// existed. See <see cref="ChartInstaller"/>.
        /// </summary>
        public string ExpectedPath { get; }

        /// <summary>The installed file or folder once Done (it can differ from the expected one).</summary>
        public string FinalPath { get; internal set; }

        /// <summary>What the downloaded file turned out to be, once Done.</summary>
        public ChartFileKind Kind { get; internal set; }

        /// <summary>Done, but saved as a .rar/.7z the player has to extract.</summary>
        public bool NeedsManualExtraction { get; internal set; }

        public ChartDownloadState State { get; internal set; } = ChartDownloadState.Queued;
        /// <summary>0..1 while downloading.</summary>
        public float Progress { get; internal set; }
        /// <summary>Why it failed, when <see cref="State"/> is Failed.</summary>
        public string Error { get; internal set; }

        public bool IsPending => State is ChartDownloadState.Queued or ChartDownloadState.Downloading;

        internal CancellationTokenSource Cancellation;

        internal ChartDownloadJob(RemoteChart chart, string folder, string expectedPath)
        {
            Chart = chart;
            Folder = folder;
            ExpectedPath = expectedPath;
            FinalPath = expectedPath;
        }
    }

    /// <summary>
    /// Downloads charts one at a time, in the order they were queued, whatever source they come from. Each
    /// file is written to "&lt;name&gt;.part" and installed (moved or extracted, see <see cref="ChartInstaller"/>)
    /// only once complete and verified, so a song scan never sees a half-written chart.
    /// </summary>
    public sealed class ChartDownloadQueue
    {
        /// <summary>Finished jobs kept for display.</summary>
        private const int KEEP_FINISHED = 20;

        private readonly List<ChartDownloadJob> _jobs = new();
        private bool _running;

        /// <summary>A job was added, changed state, made progress or was removed.</summary>
        public event Action<ChartDownloadJob> JobChanged;

        public IReadOnlyList<ChartDownloadJob> Jobs => _jobs;

        /// <summary>True when both are the same chart of the same source.</summary>
        public static bool SameChart(RemoteChart a, RemoteChart b)
        {
            return a != null && b != null && ReferenceEquals(a.Source, b.Source) && a.Id == b.Id;
        }

        public int PendingCount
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
        public ChartDownloadJob Find(RemoteChart chart)
        {
            for (int i = _jobs.Count - 1; i >= 0; i--)
            {
                if (SameChart(_jobs[i].Chart, chart)) return _jobs[i];
            }
            return null;
        }

        /// <summary>Queues a download; returns the existing job instead if this chart is already pending.</summary>
        public ChartDownloadJob Enqueue(RemoteChart chart, string folder)
        {
            var existing = Find(chart);
            if (existing is { IsPending: true })
            {
                return existing;
            }

            var job = new ChartDownloadJob(chart, folder,
                ChartInstaller.GetTargetPath(chart, folder, chart.ExpectedKind));
            _jobs.Add(job);
            TrimFinished();
            JobChanged?.Invoke(job);

            if (!_running)
            {
                Run().Forget();
            }

            return job;
        }

        public void Cancel(ChartDownloadJob job)
        {
            switch (job.State)
            {
                case ChartDownloadState.Queued:
                    job.State = ChartDownloadState.Cancelled;
                    JobChanged?.Invoke(job);
                    break;
                case ChartDownloadState.Downloading:
                    // Run() reports the cancellation once the request has stopped
                    job.Cancellation?.Cancel();
                    break;
            }
        }

        public void CancelAll()
        {
            foreach (var job in _jobs.ToArray())
            {
                Cancel(job);
            }
        }

        private async UniTaskVoid Run()
        {
            _running = true;
            try
            {
                while (NextQueued() is { } job)
                {
                    await Download(job);
                }
            }
            finally
            {
                _running = false;
            }
        }

        private ChartDownloadJob NextQueued()
        {
            foreach (var job in _jobs)
            {
                if (job.State == ChartDownloadState.Queued) return job;
            }
            return null;
        }

        private async UniTask Download(ChartDownloadJob job)
        {
            string tempPath = job.ExpectedPath + ".part";
            using var cts = new CancellationTokenSource();
            job.Cancellation = cts;
            job.State = ChartDownloadState.Downloading;
            job.Progress = 0f;
            JobChanged?.Invoke(job);

            try
            {
                if (!Directory.Exists(job.Folder))
                {
                    throw new ChartSourceException($"The folder no longer exists: {job.Folder}");
                }

                if (job.Chart.Source == null || !job.Chart.CanDownload)
                {
                    throw new ChartSourceException("This chart can only be downloaded in a browser.");
                }

                DeleteQuietly(tempPath);

                var progress = new Progress(this, job);
                await job.Chart.Source.DownloadAsync(job.Chart, tempPath, progress, cts.Token);

                // Moving is instant; extracting a zip is not, so it runs off the main thread
                var token = cts.Token;
                var result = await UniTask.RunOnThreadPool(
                    () => ChartInstaller.Install(tempPath, job.Folder, job.Chart, job.ExpectedPath, token),
                    cancellationToken: token);

                job.FinalPath = result.Path;
                job.Kind = result.Kind;
                job.NeedsManualExtraction = result.NeedsManualExtraction;
                job.Progress = 1f;
                job.State = ChartDownloadState.Done;
            }
            catch (OperationCanceledException)
            {
                DeleteQuietly(tempPath);
                job.State = ChartDownloadState.Cancelled;
            }
            catch (Exception ex)
            {
                DeleteQuietly(tempPath);
                if (ex is not ChartSourceException)
                {
                    YargLogger.LogException(ex, "Chart download failed");
                }

                job.Error = ex.Message;
                job.State = ChartDownloadState.Failed;
            }
            finally
            {
                job.Cancellation = null;
            }

            JobChanged?.Invoke(job);
        }

        private void TrimFinished()
        {
            int finished = 0;
            for (int i = _jobs.Count - 1; i >= 0; i--)
            {
                if (_jobs[i].IsPending) continue;
                if (++finished > KEEP_FINISHED)
                {
                    _jobs.RemoveAt(i);
                }
            }
        }

        private void Notify(ChartDownloadJob job)
        {
            JobChanged?.Invoke(job);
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

        private sealed class Progress : IProgress<float>
        {
            private readonly ChartDownloadQueue _queue;
            private readonly ChartDownloadJob _job;

            public Progress(ChartDownloadQueue queue, ChartDownloadJob job)
            {
                _queue = queue;
                _job = job;
            }

            public void Report(float value)
            {
                value = Math.Clamp(value, 0f, 1f);
                // Only redraw for visible changes
                if (Math.Abs(value - _job.Progress) < 0.005f && value < 1f) return;

                _job.Progress = value;
                _queue.Notify(_job);
            }
        }
    }
}
