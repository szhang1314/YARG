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
        public string FinalPath
        {
            get => _finalPath;
            internal set
            {
                _finalPath = value;
                _canSupplement = null;
            }
        }

        private string _finalPath;
        private bool? _canSupplement;

        /// <summary>The installed chart is one the chart generator can add parts to (looked up once per path).</summary>
        public bool CanSupplement => IsPlayable && (_canSupplement ??= ChartSupplementer.FindChart(FinalPath) != null);

        /// <summary>
        /// The notes counted in the installed chart, per part (see <see cref="ChartPartsCheck"/>); null until it is
        /// installed, and when they can't be told.
        /// </summary>
        public IReadOnlyDictionary<string, int> Found { get; internal set; }

        /// <summary>The main parts that were listed and that the installed chart doesn't have.</summary>
        public IReadOnlyList<string> NotThere => ChartPartsCheck.NotThere(Chart.Parts, Found);

        /// <summary>The main parts that the installed chart has without being listed.</summary>
        public IReadOnlyList<string> NotListed => ChartPartsCheck.NotListed(Chart.Parts, Found);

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

        /// <summary>
        /// Download + Supplement: what to pass the chart generator once the chart is installed (null: not asked for).
        /// </summary>
        public (string Url, string Lyrics)? SupplementAfter { get; }
        /// <summary>The chart's latest supplement run, or null.</summary>
        public SupplementJob Supplement { get; internal set; }

        /// <summary>
        /// The player took it off the queue. A running one goes once it has stopped; an installed one stays known, so
        /// the chart's details keep their Supplement button.
        /// </summary>
        public bool Removed { get; internal set; }

        /// <summary>Waiting or running.</summary>
        public bool IsPending => !Removed && State is ChartDownloadState.Queued or ChartDownloadState.Downloading or
            ChartDownloadState.Converting;

        /// <summary>Set while it runs.</summary>
        internal CancellationTokenSource Cancellation;

        /// <summary>Queued again only to convert <see cref="EncryptedCons"/> (the file is already downloaded).</summary>
        internal bool ConvertOnly;

        /// <summary>Waiting for an Onyx conversion only (not a download).</summary>
        public bool ConvertQueued => ConvertOnly && State == ChartDownloadState.Queued;

        internal ChartDownloadJob(RemoteChart chart, string folder, string expectedPath,
            (string Url, string Lyrics)? supplementAfter)
        {
            Chart = chart;
            Folder = folder;
            ExpectedPath = expectedPath;
            FinalPath = expectedPath;
            SupplementAfter = supplementAfter;
        }
    }

    /// <summary>
    /// Downloads charts one at a time, in the order they were queued, whatever source they come from. One queue for
    /// the whole game (it outlives the downloads menu). Each file is written to "&lt;name&gt;.part" and installed
    /// (moved or extracted, see <see cref="ChartInstaller"/>) only once complete and verified, so a song scan never
    /// sees a half-written chart. Rock Band packages with encrypted audio are then converted with Onyx when
    /// <see cref="OnyxPath"/> is set (see <see cref="OnyxConverter"/>), still one job at a time.
    /// </summary>
    public static class ChartDownloadQueue
    {
        /// <summary>Finished jobs kept for display.</summary>
        private const int KEEP_FINISHED = 20;

        private static readonly List<ChartDownloadJob> _jobs = new();
        private static bool _paused;

        /// <summary>A job was added, changed state, made progress or was removed. Raised on the main thread.</summary>
        public static event Action<ChartDownloadJob> JobChanged;

        /// <summary>A job came to its end, Done or Failed (not when it was stopped). Raised on the main thread.</summary>
        public static event Action<ChartDownloadJob> Finished;

        public static IReadOnlyList<ChartDownloadJob> Jobs => _jobs;

        /// <summary>The player's onyx.exe, or null when there is none (encrypted packages are then left as they are).</summary>
        public static string OnyxPath { get; set; }

        /// <summary>A job is running, or being stopped.</summary>
        public static bool IsRunning { get; private set; }

        /// <summary>
        /// While set, nothing starts. Setting it stops the running job, which waits again in its old place and starts
        /// over once the queue goes on.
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

        /// <summary>True when both are the same chart of the same source.</summary>
        public static bool SameChart(RemoteChart a, RemoteChart b)
        {
            return a != null && b != null && ReferenceEquals(a.Source, b.Source) && a.Id == b.Id;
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
        public static ChartDownloadJob Find(RemoteChart chart)
        {
            for (int i = _jobs.Count - 1; i >= 0; i--)
            {
                var job = _jobs[i];
                // One that is being stopped because it was removed is as good as gone
                if (SameChart(job.Chart, chart) && (!job.Removed || job.State == ChartDownloadState.Done)) return job;
            }
            return null;
        }

        /// <summary>Queues a download; returns the existing job instead if this chart is already pending.</summary>
        /// <param name="supplementAfter">See <see cref="ChartDownloadJob.SupplementAfter"/>.</param>
        public static ChartDownloadJob Enqueue(RemoteChart chart, string folder,
            (string Url, string Lyrics)? supplementAfter = null)
        {
            var existing = Find(chart);
            if (existing is { IsPending: true })
            {
                return existing;
            }

            // Retry, Download Again: one row per chart, so the new download replaces the finished one in the list
            if (existing != null) Remove(existing);

            var job = new ChartDownloadJob(chart, folder,
                ChartInstaller.GetTargetPath(chart, folder, chart.ExpectedKind), supplementAfter);
            _jobs.Add(job);
            TrimFinished();
            JobChanged?.Invoke(job);
            Start();
            return job;
        }

        /// <summary>
        /// Queues an Onyx conversion of a finished job's encrypted packages (e.g. after the player located Onyx).
        /// </summary>
        public static void Convert(ChartDownloadJob job)
        {
            if (job.State != ChartDownloadState.Done || job.EncryptedCons.Count == 0) return;

            job.ConvertOnly = true;
            job.ConvertError = null;
            job.State = ChartDownloadState.Queued;
            job.Removed = false;
            // Keep queue order: run after whatever is already waiting
            _jobs.Remove(job);
            _jobs.Add(job);
            JobChanged?.Invoke(job);
            Start();
        }

        /// <summary>
        /// Takes a job off the queue, whatever its state: a waiting one is dropped, a running one stopped first, a
        /// finished one only leaves the list. Installed files always stay.
        /// </summary>
        public static void Remove(ChartDownloadJob job)
        {
            if (job.Removed) return;
            job.Removed = true;

            if (job.Cancellation != null)
            {
                // RunJob() ends it once it has stopped
                job.Cancellation.Cancel();
            }
            else if (job.ConvertQueued)
            {
                // Back to the downloaded (still encrypted) state
                job.ConvertOnly = false;
                job.State = ChartDownloadState.Done;
            }
            else if (job.State != ChartDownloadState.Done)
            {
                if (job.State == ChartDownloadState.Queued) job.State = ChartDownloadState.Cancelled;
                _jobs.Remove(job);
            }

            JobChanged?.Invoke(job);
        }

        /// <summary>Puts a job of the last session back (see <see cref="ChartQueueStore"/>); the queue is paused.</summary>
        internal static void Restore(ChartDownloadJob job)
        {
            if (job.IsPending)
            {
                // The game may have closed in the middle of it, too late to clean up. It starts over
                if (!job.ConvertOnly) ChartInstaller.DeleteLeftovers(TempPath(job));
                foreach (var con in job.EncryptedCons) OnyxConverter.DeleteLeftovers(con.Path);
            }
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
                while (!_paused && _jobs.Find(j => j.State == ChartDownloadState.Queued) is { } job)
                {
                    await RunJob(job);
                }
            }
            finally
            {
                IsRunning = false;
            }
        }

        private static async UniTask RunJob(ChartDownloadJob job)
        {
            using var cts = new CancellationTokenSource();
            job.Cancellation = cts;
            bool installed = job.ConvertOnly;
            bool stopped = false;

            try
            {
                if (installed && !File.Exists(job.FinalPath) && !Directory.Exists(job.FinalPath))
                {
                    installed = false;
                    throw new ChartSourceException($"The downloaded file is no longer there: {job.FinalPath}");
                }

                if (!installed)
                {
                    await Download(job, cts.Token);
                    installed = true;

                    // Rock Band packages YARG would skip for their encrypted audio
                    if (!job.NeedsManualExtraction)
                    {
                        job.EncryptedCons =
                            await UniTask.RunOnThreadPool(() => ChartConCheck.FindEncrypted(job.FinalPath));
                    }
                }

                await ConvertEncrypted(job, cts.Token);

                // What the chart really has; the listing may have said something else
                if (!job.NeedsManualExtraction && job.EncryptedCons.Count == 0)
                {
                    job.Found = await UniTask.RunOnThreadPool(() => ChartPartsCheck.Count(job.FinalPath));
                }
                job.State = ChartDownloadState.Done;
            }
            catch (OperationCanceledException)
            {
                stopped = true;
                if (job.Removed)
                {
                    // Stopping a conversion leaves the downloaded file in place, as it was
                    job.State = installed ? ChartDownloadState.Done : ChartDownloadState.Cancelled;
                }
                else
                {
                    // The queue was paused: wait again (once installed, only for the conversion)
                    job.State = ChartDownloadState.Queued;
                }
            }
            catch (Exception ex)
            {
                if (ex is not ChartSourceException)
                {
                    YargLogger.LogException(ex, installed
                        ? "Checking or converting a downloaded chart failed"
                        : "Chart download failed");
                }

                if (installed)
                {
                    // The download itself is fine
                    job.ConvertError = ex.Message;
                    job.State = ChartDownloadState.Done;
                }
                else
                {
                    job.Error = ex.Message;
                    job.State = ChartDownloadState.Failed;
                }
            }
            finally
            {
                job.Cancellation = null;
                job.ConvertOnly = installed && job.State == ChartDownloadState.Queued;
            }

            if (job.Removed && job.State != ChartDownloadState.Done) _jobs.Remove(job);
            JobChanged?.Invoke(job);
            if (!stopped) Finished?.Invoke(job);
        }

        /// <summary>Counts the parts of an installed chart again, after something changed it.</summary>
        public static async UniTaskVoid Recount(ChartDownloadJob job)
        {
            var found = await UniTask.RunOnThreadPool(() => ChartPartsCheck.Count(job.FinalPath));
            if (found == null) return;

            job.Found = found;
            JobChanged?.Invoke(job);
        }

        private static string TempPath(ChartDownloadJob job) => job.ExpectedPath + ".part";

        /// <summary>Downloads the chart's file and installs it.</summary>
        private static async UniTask Download(ChartDownloadJob job, CancellationToken token)
        {
            string tempPath = TempPath(job);
            job.State = ChartDownloadState.Downloading;
            job.Progress = 0f;
            JobChanged?.Invoke(job);

            if (!Directory.Exists(job.Folder))
            {
                throw new ChartSourceException($"The folder no longer exists: {job.Folder}");
            }

            if (job.Chart.Source == null || !job.Chart.CanDownload)
            {
                throw new ChartSourceException("This chart can only be downloaded in a browser.");
            }

            try
            {
                DeleteQuietly(tempPath);
                await job.Chart.Source.DownloadAsync(job.Chart, tempPath, new Progress(job), token);

                // Moving is instant; extracting an archive is not, so it runs off the main thread. Only Install itself
                // looks at the token: a file that got installed after all must count as installed.
                var result = await UniTask.RunOnThreadPool(
                    () => ChartInstaller.Install(tempPath, job.Folder, job.Chart, job.ExpectedPath, token));

                job.FinalPath = result.Path;
                job.Kind = result.Kind;
                job.NeedsManualExtraction = result.NeedsManualExtraction;
                job.Progress = 1f;
            }
            catch
            {
                DeleteQuietly(tempPath);
                throw;
            }
        }

        /// <summary>
        /// Converts each single-song package in <see cref="ChartDownloadJob.EncryptedCons"/> with Onyx (when there is
        /// one); whatever is left stays listed. Packs of several songs are left to Onyx's own Quick Convert.
        /// </summary>
        private static async UniTask ConvertEncrypted(ChartDownloadJob job, CancellationToken token)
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

                    token.ThrowIfCancellationRequested();
                    job.State = ChartDownloadState.Converting;
                    JobChanged?.Invoke(job);
                    try
                    {
                        string folder = await UniTask.RunOnThreadPool(
                            () => OnyxConverter.Convert(onyx, con.Path, token));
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

        private static void TrimFinished()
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
            private readonly ChartDownloadJob _job;

            public Progress(ChartDownloadJob job)
            {
                _job = job;
            }

            public void Report(float value)
            {
                value = Math.Clamp(value, 0f, 1f);
                // Only redraw for visible changes
                if (Math.Abs(value - _job.Progress) < 0.005f && value < 1f) return;

                _job.Progress = value;
                JobChanged?.Invoke(_job);
            }
        }
    }
}
