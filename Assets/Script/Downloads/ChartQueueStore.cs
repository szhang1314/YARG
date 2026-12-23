using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using YARG.Core.Logging;

namespace YARG.Downloads
{
    /// <summary>
    /// Keeps the waiting and running jobs of <see cref="ChartDownloadQueue"/> and <see cref="ChartSupplementQueue"/> in
    /// one file, so they are still there after the game was closed, or crashed. A job that was running starts over.
    /// The file is replaced in one step, so it is always whole; one that can't be read counts as an empty queue.
    /// </summary>
    public static class ChartQueueStore
    {
        private const int VERSION = 1;

        private sealed class SavedQueue
        {
            public int Version;
            public List<SavedDownload> Downloads = new();
            public List<SavedSupplement> Supplements = new();
        }

        private sealed class SavedDownload
        {
            public string Source;
            public RemoteChart Chart;
            public string Folder;
            public string ExpectedPath;

            /// <summary>Download + Supplement: a run follows, with this URL and these lyrics.</summary>
            public bool SupplementAfter;
            public string AudioUrl;
            public string Lyrics;

            /// <summary>Installed already, and waiting only for the conversion of <see cref="Encrypted"/>.</summary>
            public bool ConvertOnly;
            public string FinalPath;
            public ChartFileKind Kind;
            public List<ChartConCheck.EncryptedCon> Encrypted;
        }

        private sealed class SavedSupplement
        {
            public string Source;
            public RemoteChart Chart;
            public string Folder;
            public string FinalPath;
            public ChartFileKind Kind;
            public string ChartPath;
            public string AudioUrl;
            public string Lyrics;
            public bool Automatic;
        }

        private static readonly JsonSerializerSettings Settings = new()
        {
            Formatting = Formatting.Indented,
            NullValueHandling = NullValueHandling.Ignore,
            Converters = { new StringEnumConverter() },
        };

        private static string _path;
        private static string _saved;
        private static bool _closed;
        private static Task _writing = Task.CompletedTask;

        /// <summary>
        /// Puts the jobs of the last session back (both queues must be paused) and returns how many there are.
        /// </summary>
        /// <param name="findSource">The chart source of that name, or null.</param>
        public static int Load(string path, Func<string, IChartSource> findSource)
        {
            _path = path;

            SavedQueue queue;
            try
            {
                if (!File.Exists(path)) return 0;

                queue = JsonConvert.DeserializeObject<SavedQueue>(File.ReadAllText(path), Settings);
                if (queue is not { Version: VERSION, Downloads: not null, Supplements: not null })
                {
                    YargLogger.LogWarning("The saved download queue is from another version or damaged: starting empty");
                    return 0;
                }
            }
            catch (Exception ex)
            {
                YargLogger.LogException(ex, "Could not read the saved download queue: starting empty");
                return 0;
            }

            int count = 0;
            foreach (var saved in queue.Downloads)
            {
                if (!Restore(saved?.Chart, saved?.Source, saved?.ExpectedPath, findSource)) continue;

                var job = new ChartDownloadJob(saved.Chart, saved.Folder, saved.ExpectedPath,
                    saved.SupplementAfter ? (saved.AudioUrl, saved.Lyrics) : null)
                {
                    FinalPath = saved.FinalPath ?? saved.ExpectedPath,
                    Kind = saved.Kind,
                    ConvertOnly = saved.ConvertOnly,
                };
                if (saved.Encrypted != null)
                {
                    // A crash can have come after some of them were converted
                    job.EncryptedCons = saved.Encrypted.Where(con => File.Exists(con.Path)).ToList();
                }
                ChartDownloadQueue.Restore(job);
                count++;
            }

            foreach (var saved in queue.Supplements)
            {
                if (!Restore(saved?.Chart, saved?.Source, saved?.ChartPath, findSource)) continue;

                // Its download is over and stays off the list; the chart's details still need it
                var download = new ChartDownloadJob(saved.Chart, saved.Folder, saved.FinalPath, null)
                {
                    Kind = saved.Kind,
                    State = ChartDownloadState.Done,
                    Removed = true,
                };
                ChartDownloadQueue.Restore(download);
                ChartSupplementQueue.Restore(new SupplementJob(download, saved.ChartPath, saved.AudioUrl, saved.Lyrics,
                    saved.Automatic));
                count++;
            }

            return count;
        }

        private static bool Restore(RemoteChart chart, string source, string path, Func<string, IChartSource> findSource)
        {
            if (chart != null) chart.Source = findSource(source);
            if (chart?.Source != null && !string.IsNullOrEmpty(path)) return true;

            YargLogger.LogFormatWarning("Left out an entry of the saved download queue that can't be used ({0})", source);
            return false;
        }

        /// <summary>Saves the queue if it changed. The file is written on a worker thread, in order.</summary>
        public static void Save()
        {
            if (_path == null || _closed) return;

            string json = Snapshot();
            if (json == _saved) return;

            _saved = json;
            _writing = _writing.ContinueWith(_ => Write(json), TaskScheduler.Default);
        }

        /// <summary>
        /// The game is closing: saves the queue as it is, and waits until it is on disk. Nothing is saved after that, as
        /// the runs that are stopped now end like failed ones.
        /// </summary>
        public static void SaveAndClose()
        {
            Save();
            _closed = true;
            _writing.Wait(5000);
        }

        private static string Snapshot()
        {
            var queue = new SavedQueue
            {
                Version = VERSION,
                Downloads = ChartDownloadQueue.Jobs.Where(job => job.IsPending).Select(job => new SavedDownload
                {
                    Source = job.Chart.Source?.Name,
                    Chart = job.Chart,
                    Folder = job.Folder,
                    ExpectedPath = job.ExpectedPath,
                    SupplementAfter = job.SupplementAfter.HasValue,
                    AudioUrl = job.SupplementAfter?.Url,
                    Lyrics = job.SupplementAfter?.Lyrics,
                    ConvertOnly = job.ConvertOnly || job.State == ChartDownloadState.Converting,
                    FinalPath = job.FinalPath,
                    Kind = job.Kind,
                    Encrypted = job.EncryptedCons.Count > 0 ? job.EncryptedCons.ToList() : null,
                }).ToList(),
                Supplements = ChartSupplementQueue.Jobs.Where(job => job.IsPending).Select(job => new SavedSupplement
                {
                    Source = job.Download.Chart.Source?.Name,
                    Chart = job.Download.Chart,
                    Folder = job.Download.Folder,
                    FinalPath = job.Download.FinalPath,
                    Kind = job.Download.Kind,
                    ChartPath = job.ChartPath,
                    AudioUrl = job.AudioUrl,
                    Lyrics = job.Lyrics,
                    Automatic = job.Automatic,
                }).ToList(),
            };
            return JsonConvert.SerializeObject(queue, Settings);
        }

        private static void Write(string json)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path));
                string temp = _path + ".tmp";
                using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write))
                using (var writer = new StreamWriter(stream))
                {
                    writer.Write(json);
                    writer.Flush();
                    stream.Flush(true);
                }

                if (File.Exists(_path))
                {
                    File.Replace(temp, _path, null);
                }
                else
                {
                    File.Move(temp, _path);
                }
            }
            catch (Exception ex)
            {
                YargLogger.LogException(ex, "Could not save the download queue");
            }
        }
    }
}
