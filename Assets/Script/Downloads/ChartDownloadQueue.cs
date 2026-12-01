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
        /// <summary>Downloaded; Onyx is converting a Rock Band file whose audio YARG can't play.</summary>
        Converting,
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

        /// <summary>
        /// Done, but these Rock Band packages still have encrypted audio, so YARG skips them (Onyx is missing, the
        /// conversion failed, or the package holds several songs). Empty when everything is playable.
        /// </summary>
        public IReadOnlyList<ChartConCheck.EncryptedCon> EncryptedCons { get; internal set; } =
            Array.Empty<ChartConCheck.EncryptedCon>();

        /// <summary>Why the last Onyx conversion failed, or null.</summary>
        public string ConvertError { get; internal set; }

        /// <summary>At least one package was converted with Onyx.</summary>
        public bool Converted { get; internal set; }

        /// <summary>Done and playable (nothing to extract, nothing encrypted left).</summary>
        public bool IsPlayable => State == ChartDownloadState.Done && !NeedsManualExtraction && EncryptedCons.Count == 0;

        public ChartDownloadState State { get; internal set; } = ChartDownloadState.Queued;
        /// <summary>0..1 while downloading.</summary>
        public float Progress { get; internal set; }
        /// <summary>Why it failed, when <see cref="State"/> is Failed.</summary>
        public string Error { get; internal set; }

        public bool IsPending => State is ChartDownloadState.Queued or ChartDownloadState.Downloading or
            ChartDownloadState.Converting;

        internal CancellationTokenSource Cancellation;

        /// <summary>Queued again only to convert <see cref="EncryptedCons"/> (the file is already downloaded).</summary>
        internal bool ConvertOnly;

        /// <summary>Waiting for an Onyx conversion only (not a download).</summary>
        public bool ConvertQueued => ConvertOnly && State == ChartDownloadState.Queued;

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
    /// only once complete and verified, so a song scan never sees a half-written chart. Rock Band packages with
    /// encrypted audio are then converted with Onyx when <see cref="OnyxPath"/> is set (see
    /// <see cref="OnyxConverter"/>), still one job at a time.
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

        /// <summary>The player's onyx.exe, or null when there is none (encrypted packages are then left as they are).</summary>
        public string OnyxPath { get; set; }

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

        /// <summary>
        /// Queues an Onyx conversion of a finished job's encrypted packages (e.g. after the player located Onyx).
        /// </summary>
        public void Convert(ChartDownloadJob job)
        {
            if (job.State != ChartDownloadState.Done || job.EncryptedCons.Count == 0) return;

            job.ConvertOnly = true;
            job.ConvertError = null;
            job.State = ChartDownloadState.Queued;
            // Keep queue order: run after whatever is already waiting
            _jobs.Remove(job);
            _jobs.Add(job);
            JobChanged?.Invoke(job);

            if (!_running)
            {
                Run().Forget();
            }
        }

        public void Cancel(ChartDownloadJob job)
        {
            switch (job.State)
            {
                case ChartDownloadState.Queued when job.ConvertOnly:
                    // Back to the downloaded (still encrypted) state
                    job.ConvertOnly = false;
                    job.State = ChartDownloadState.Done;
                    JobChanged?.Invoke(job);
                    break;
                case ChartDownloadState.Queued:
                    job.State = ChartDownloadState.Cancelled;
                    JobChanged?.Invoke(job);
                    break;
                case ChartDownloadState.Converting:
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
                    if (job.ConvertOnly)
                    {
                        await ConvertOnly(job);
                    }
                    else
                    {
                        await Download(job);
                    }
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
            bool installed = false;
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

                // Moving is instant; extracting an archive is not, so it runs off the main thread
                var token = cts.Token;
                var result = await UniTask.RunOnThreadPool(
                    () => ChartInstaller.Install(tempPath, job.Folder, job.Chart, job.ExpectedPath, token),
                    cancellationToken: token);

                job.FinalPath = result.Path;
                job.Kind = result.Kind;
                job.NeedsManualExtraction = result.NeedsManualExtraction;
                job.Converted = false;
                job.ConvertError = null;
                job.EncryptedCons = Array.Empty<ChartConCheck.EncryptedCon>();
                job.Progress = 1f;
                installed = true;

                // Rock Band packages YARG would skip for their encrypted audio
                string path = result.Path;
                if (!result.NeedsManualExtraction)
                {
                    job.EncryptedCons = await UniTask.RunOnThreadPool(() => ChartConCheck.FindEncrypted(path),
                        cancellationToken: token);
                    await ConvertEncrypted(job, token);
                }

                job.State = ChartDownloadState.Done;
            }
            catch (OperationCanceledException)
            {
                DeleteQuietly(tempPath);
                // A conversion cancelled after the install leaves the downloaded file in place, as it was
                job.State = installed ? ChartDownloadState.Done : ChartDownloadState.Cancelled;
            }
            catch (Exception ex)
            {
                DeleteQuietly(tempPath);
                if (installed)
                {
                    // Only the post-install check failed: the download itself is fine
                    YargLogger.LogException(ex, "Checking a downloaded chart failed");
                    job.State = ChartDownloadState.Done;
                }
                else
                {
                    if (ex is not ChartSourceException)
                    {
                        YargLogger.LogException(ex, "Chart download failed");
                    }

                    job.Error = ex.Message;
                    job.State = ChartDownloadState.Failed;
                }
            }
            finally
            {
                job.Cancellation = null;
            }

            JobChanged?.Invoke(job);
        }

        private async UniTask ConvertOnly(ChartDownloadJob job)
        {
            using var cts = new CancellationTokenSource();
            job.Cancellation = cts;
            try
            {
                await ConvertEncrypted(job, cts.Token);
            }
            catch (OperationCanceledException)
            {
                // Left as it was
            }
            catch (Exception ex)
            {
                YargLogger.LogException(ex, "Onyx conversion failed");
                job.ConvertError = ex.Message;
            }
            finally
            {
                job.Cancellation = null;
                job.ConvertOnly = false;
                job.State = ChartDownloadState.Done;
            }

            JobChanged?.Invoke(job);
        }

        /// <summary>
        /// Converts each single-song package in <see cref="ChartDownloadJob.EncryptedCons"/> with Onyx (when there is
        /// one); whatever is left stays listed. Packs of several songs are left to Onyx's own Quick Convert.
        /// </summary>
        private async UniTask ConvertEncrypted(ChartDownloadJob job, CancellationToken token)
        {
            string onyx = OnyxConverter.Find(OnyxPath);
            if (job.EncryptedCons.Count == 0 || onyx == null) return;

            var left = new List<ChartConCheck.EncryptedCon>();
            try
            {
                foreach (var con in job.EncryptedCons)
                {
                    if (con.Songs != 1 || !File.Exists(con.Path))
                    {
                        left.Add(con);
                        continue;
                    }

                    job.State = ChartDownloadState.Converting;
                    JobChanged?.Invoke(job);
                    try
                    {
                        string folder = await UniTask.RunOnThreadPool(
                            () => OnyxConverter.Convert(onyx, con.Path, token), cancellationToken: token);
                        job.Converted = true;
                        if (string.Equals(job.FinalPath, con.Path, StringComparison.OrdinalIgnoreCase))
                        {
                            job.FinalPath = folder;
                        }
                    }
                    catch (ChartSourceException ex)
                    {
                        job.ConvertError = ex.Message;
                        left.Add(con);
                    }
                    catch (OperationCanceledException)
                    {
                        left.Add(con);
                        throw;
                    }
                }
            }
            finally
            {
                // Packages not reached (cancelled) stay listed too
                foreach (var con in job.EncryptedCons)
                {
                    if (File.Exists(con.Path) && !left.Contains(con)) left.Add(con);
                }
                job.EncryptedCons = left;
            }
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
