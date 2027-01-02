using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;

// Plain C# and Newtonsoft only (no Unity or YARG types), so tools/recommended-tests can read the real file.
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
}
