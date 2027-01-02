using System;
using System.Collections.Generic;
using System.IO;
using YARG.Core.Logging;
using YARG.Core.Song;
using YARG.Localization;
using YARG.Settings;

namespace YARG.Song.Recommendations
{
    /// <summary>
    /// Maps the scanned library's songs to <c>similarity.json</c> song keys (and back).
    /// Main thread only; rebuilt when the song list or the similarity data changes.
    /// </summary>
    /// <remarks>
    /// Each song is keyed with <see cref="SongKey.Of"/> on its artist and name. If the data doesn't know that key,
    /// the chart's path (relative to a song folder or the data's library root) is tried instead; for a CON file
    /// holding several songs, the one whose title key matches is used.
    /// <para>
    /// <see cref="Library"/> is the same library as the ranking sees it (<see cref="RecommendedRanking"/>): one
    /// entry per key, with the artist and genre the "same artist" and "same genre" ties go by.
    /// </para>
    /// </remarks>
    public static class LibrarySongKeys
    {
        private static SongEntry[]     _songsRef;
        private static SimilarityData  _dataRef;
        private static bool            _built;

        private static readonly Dictionary<SongEntry, string>       _keyOf       = new();
        private static readonly Dictionary<string, List<SongEntry>> _songsByKey  = new(StringComparer.Ordinal);

        private static readonly Dictionary<string, LibrarySong>       _infoByKey = new(StringComparer.Ordinal);
        private static readonly Dictionary<string, List<LibrarySong>> _byArtist  = new(StringComparer.Ordinal);
        private static readonly Dictionary<string, List<LibrarySong>> _byGenre   = new(StringComparer.Ordinal);

        private sealed class SongLibrary : ISongLibrary
        {
            public bool TryGet(string key, out LibrarySong song) => _infoByKey.TryGetValue(key, out song);

            public IEnumerable<LibrarySong> ByArtist(string artist) =>
                _byArtist.TryGetValue(artist, out var songs) ? songs : Array.Empty<LibrarySong>();

            public IEnumerable<LibrarySong> ByGenre(string genre) =>
                _byGenre.TryGetValue(genre, out var songs) ? songs : Array.Empty<LibrarySong>();
        }

        /// <summary>The library for the ranking. Valid after <see cref="EnsureBuilt"/>.</summary>
        public static readonly ISongLibrary Library = new SongLibrary();

        public static int MatchedCount { get; private set; }
        public static int SongCount    { get; private set; }

        public static void EnsureBuilt(SimilarityData data)
        {
            var songs = SongContainer.Songs;
            if (_built && ReferenceEquals(songs, _songsRef) && ReferenceEquals(data, _dataRef))
            {
                return;
            }

            _songsRef = songs;
            _dataRef = data;
            _built = true;
            _keyOf.Clear();
            _songsByKey.Clear();
            _infoByKey.Clear();
            _byArtist.Clear();
            _byGenre.Clear();
            MatchedCount = 0;
            SongCount = songs?.Length ?? 0;
            if (songs == null) return;

            // The genre normaliser's two names for "no genre known" tie nothing together
            string unknownGenre = Localize.Key("Menu.MusicLibrary.Genre.UnknownGenre");
            string otherGenre = Localize.Key("Menu.MusicLibrary.Genre.Other");

            var roots = GetRoots(data);
            foreach (var song in songs)
            {
                string key = SongKey.Of(song.Artist.Original, song.Name.Original);
                if (data != null)
                {
                    if (data.Songs.ContainsKey(key) || TryMatchByPath(data, roots, song, ref key))
                    {
                        MatchedCount++;
                    }
                }

                _keyOf[song] = key;
                if (!_songsByKey.TryGetValue(key, out var list))
                {
                    _songsByKey.Add(key, list = new List<SongEntry>(1));

                    string genre = song.Genre.Original;
                    bool hasGenre = genre.Length > 0 && genre != unknownGenre && genre != otherGenre;
                    var info = new LibrarySong
                    {
                        Key = key,
                        Artist = SongKey.KeyText(song.Artist.Original),
                        Genre = hasGenre ? SongKey.KeyText(genre) : string.Empty,
                        Name = SongKey.StripTimestampTag(song.Name.Original),
                        GenreName = genre,
                    };
                    _infoByKey.Add(key, info);
                    AddTo(_byArtist, info.Artist, info);
                    AddTo(_byGenre, info.Genre, info);
                }
                list.Add(song);
            }

            if (data != null)
            {
                YargLogger.LogFormatInfo("Recommendations: {0} of {1} library songs matched the similarity data.",
                    MatchedCount, SongCount);
            }
        }

        public static string KeyOf(SongEntry song)
        {
            if (_keyOf.TryGetValue(song, out var key)) return key;
            return SongKey.Of(song.Artist.Original, song.Name.Original);
        }

        public static IReadOnlyList<SongEntry> SongsFor(string key)
        {
            return _songsByKey.TryGetValue(key, out var list) ? list : Array.Empty<SongEntry>();
        }

        private static void AddTo(Dictionary<string, List<LibrarySong>> index, string key, LibrarySong song)
        {
            if (string.IsNullOrEmpty(key)) return;

            if (!index.TryGetValue(key, out var songs))
            {
                index.Add(key, songs = new List<LibrarySong>());
            }
            songs.Add(song);
        }

        private static List<string> GetRoots(SimilarityData data)
        {
            var roots = new List<string>();
            if (data != null && !string.IsNullOrEmpty(data.LibraryRoot))
            {
                roots.Add(data.LibraryRoot);
            }

            var folders = SettingsManager.Settings?.SongFolders;
            if (folders != null)
            {
                foreach (var folder in folders)
                {
                    if (!string.IsNullOrEmpty(folder) && !roots.Contains(folder)) roots.Add(folder);
                }
            }

            return roots;
        }

        private static bool TryMatchByPath(SimilarityData data, List<string> roots, SongEntry song, ref string key)
        {
            string location = song.ActualLocation;
            if (string.IsNullOrEmpty(location)) return false;

            foreach (var root in roots)
            {
                string relative;
                try
                {
                    relative = Path.GetRelativePath(root, location);
                }
                catch (Exception)
                {
                    continue;
                }

                if (relative.StartsWith("..") || Path.IsPathRooted(relative)) continue;

                if (!data.KeysByPath.TryGetValue(SimilarityData.NormalizeRelativePath(relative), out var keys))
                {
                    continue;
                }

                if (keys.Count == 1)
                {
                    key = keys[0];
                    return true;
                }

                // Several songs in one CON file: pick by title
                string title = SongKey.KeyText(song.Name.Original);
                foreach (var candidate in keys)
                {
                    int bar = candidate.IndexOf('|');
                    if (bar >= 0 && candidate[(bar + 1)..] == title)
                    {
                        key = candidate;
                        return true;
                    }
                }
            }

            return false;
        }
    }
}
