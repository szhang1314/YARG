using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Newtonsoft.Json;
using YARG.Core.Logging;
using YARG.Helpers;
using YARG.Settings;

namespace YARG.Song.Recommendations
{
    /// <summary>
    /// The song-similarity file built outside the game (<c>similarity.json</c>, schema version 1):
    /// per-song genres and chart paths, and each song's most similar library songs with reasons.
    /// </summary>
    public sealed class SimilarityData
    {
        public sealed class SongMeta
        {
            [JsonProperty("artist")]
            public string Artist;
            [JsonProperty("name")]
            public string Name;
            [JsonProperty("paths")]
            public List<string> Paths;
            [JsonProperty("genres")]
            public Dictionary<string, float> Genres;
        }

        public sealed class Reasons
        {
            [JsonProperty("genre_cosine")]
            public float GenreCosine;
            [JsonProperty("shared_genres")]
            public List<string> SharedGenres;
            [JsonProperty("artist_similarity")]
            public float ArtistSimilarity;
            [JsonProperty("recording_similarity")]
            public float RecordingSimilarity;
            [JsonProperty("same_artist")]
            public bool SameArtist;
        }

        public sealed class Neighbour
        {
            [JsonProperty("key")]
            public string Key;
            [JsonProperty("score")]
            public float Score;
            [JsonProperty("reasons")]
            public Reasons Reasons;
        }

        private sealed class FileModel
        {
            [JsonProperty("version")]
            public int Version;
            [JsonProperty("library_root")]
            public string LibraryRoot;
            [JsonProperty("songs")]
            public Dictionary<string, SongMeta> Songs;
            [JsonProperty("song_similarity")]
            public Dictionary<string, List<Neighbour>> SongSimilarity;
        }

        public const int SUPPORTED_VERSION = 1;

        public string   SourcePath { get; private set; }
        public DateTime LastWrite  { get; private set; }
        public int      Version    { get; private set; }
        public string   LibraryRoot { get; private set; }

        public IReadOnlyDictionary<string, SongMeta>        Songs   { get; private set; }
        public IReadOnlyDictionary<string, List<Neighbour>> Similar { get; private set; }

        /// <summary>
        /// Lowercase, '/'-separated chart path relative to the library root -> song keys.
        /// CON paths are indexed without their "#shortname" suffix (one CON file can hold many songs).
        /// </summary>
        public IReadOnlyDictionary<string, List<string>> KeysByPath { get; private set; }

        public static SimilarityData Load(string path)
        {
            var lastWrite = File.GetLastWriteTimeUtc(path);
            FileModel model;
            using (var reader = new StreamReader(path))
            using (var json = new JsonTextReader(reader))
            {
                model = new JsonSerializer().Deserialize<FileModel>(json);
            }

            if (model?.Songs == null || model.SongSimilarity == null)
            {
                throw new InvalidDataException("Missing 'songs' or 'song_similarity'.");
            }

            if (model.Version > SUPPORTED_VERSION)
            {
                YargLogger.LogFormatWarning("Recommendations: similarity.json version {0} is newer than {1}; reading it anyway.",
                    model.Version, SUPPORTED_VERSION);
            }

            var byPath = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (var (key, meta) in model.Songs)
            {
                if (meta?.Paths == null) continue;
                foreach (var chartPath in meta.Paths)
                {
                    if (string.IsNullOrEmpty(chartPath)) continue;
                    int hash = chartPath.IndexOf('#');
                    string normalized = NormalizeRelativePath(hash >= 0 ? chartPath[..hash] : chartPath);
                    if (!byPath.TryGetValue(normalized, out var keys))
                    {
                        byPath.Add(normalized, keys = new List<string>());
                    }
                    if (!keys.Contains(key)) keys.Add(key);
                }
            }

            return new SimilarityData
            {
                SourcePath = path,
                LastWrite = lastWrite,
                Version = model.Version,
                LibraryRoot = model.LibraryRoot,
                Songs = model.Songs,
                Similar = model.SongSimilarity,
                KeysByPath = byPath,
            };
        }

        public static string NormalizeRelativePath(string path)
        {
            return path.Replace('\\', '/').Trim('/').ToLowerInvariant();
        }
    }

    /// <summary>
    /// Loads <see cref="SimilarityData"/> in the background and reloads it when the file changes.
    /// Default location: <c>&lt;persistent data&gt;/recommendations/similarity.json</c>; the hidden setting
    /// <c>RecommendationsDataPath</c> in settings.json overrides it. A missing or broken file just means
    /// <see cref="Current"/> stays null, and recommendations use their offline fallback.
    /// </summary>
    public static class SimilarityStore
    {
        public const string FOLDER_NAME = "recommendations";
        public const string FILE_NAME   = "similarity.json";

        private static volatile SimilarityData _current;
        private static volatile bool _loading;
        private static volatile int _loadCount;

        private static string   _lastAttemptPath;
        private static DateTime _lastAttemptWrite;

        public static SimilarityData Current => _current;
        public static bool IsLoading => _loading;

        /// <summary>Incremented each time a load finishes (successfully or not).</summary>
        public static int LoadCount => _loadCount;

        public static string DefaultPath => Path.Combine(PathHelper.PersistentDataPath, FOLDER_NAME, FILE_NAME);

        public static string ResolvePath()
        {
            string custom = SettingsManager.Settings?.RecommendationsDataPath;
            if (!string.IsNullOrWhiteSpace(custom))
            {
                custom = custom.Trim().Trim('"');
                // A folder works too
                return Directory.Exists(custom) ? Path.Combine(custom, FILE_NAME) : custom;
            }

            return DefaultPath;
        }

        /// <summary>
        /// Starts a background (re)load if the file appeared, changed or moved since the last attempt.
        /// Cheap enough to call every time the library opens.
        /// </summary>
        public static void EnsureLoaded()
        {
            if (_loading) return;

            string path;
            DateTime lastWrite;
            try
            {
                path = ResolvePath();
                if (!File.Exists(path))
                {
                    if (_current != null || _lastAttemptPath != path)
                    {
                        YargLogger.LogFormatInfo("Recommendations: no similarity data at {0}; using the offline fallback.", path);
                    }
                    _current = null;
                    _lastAttemptPath = path;
                    _lastAttemptWrite = default;
                    return;
                }
                lastWrite = File.GetLastWriteTimeUtc(path);
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, "Recommendations: could not check the similarity data path.");
                return;
            }

            if (path == _lastAttemptPath && lastWrite == _lastAttemptWrite)
            {
                return;
            }

            _lastAttemptPath = path;
            _lastAttemptWrite = lastWrite;
            _loading = true;

            Task.Run(() =>
            {
                try
                {
                    var data = SimilarityData.Load(path);
                    _current = data;
                    YargLogger.LogFormatInfo<int, string>("Recommendations: loaded {0} songs from {1}.",
                        data.Songs.Count, path);
                }
                catch (Exception e)
                {
                    _current = null;
                    YargLogger.LogException(e, $"Recommendations: failed to read {path}; using the offline fallback.");
                }
                finally
                {
                    _loadCount++;
                    _loading = false;
                }
            });
        }
    }
}
