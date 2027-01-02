using System.Collections.Generic;
using YARG.Core.Song;

namespace YARG.Downloads
{
    public enum LibraryMatch
    {
        None,
        /// <summary>Same artist and song name, different charter (probably another chart of the song).</summary>
        SameSong,
        /// <summary>Same artist, song name and charter (almost certainly this chart).</summary>
        SameChart,
    }

    /// <summary>
    /// Marks search results that are already in the player's library.
    /// </summary>
    /// <remarks>
    /// YARG keys songs by a SHA-1 of the notes file (20 bytes); Encore's "md5" is a 16-byte MD5 of its own
    /// (it is not even the MD5 of the .sng file), so the two can never be compared. Matching is therefore by
    /// artist + song name, using loose keys (case, accents, punctuation and rich text ignored), plus the
    /// charter to tell "this exact chart" apart from "another chart of this song".
    /// </remarks>
    public sealed class ChartLibraryIndex
    {
        // song key -> charter key -> the song (null for a chart the library hasn't scanned yet)
        private readonly Dictionary<string, Dictionary<string, SongEntry>> _songs = new();

        public static ChartLibraryIndex FromSongs(IEnumerable<SongEntry> songs)
        {
            var index = new ChartLibraryIndex();
            foreach (var song in songs)
            {
                index.Add(song.Artist.Original, song.Name.Original, song.Charter.Original, song);
            }
            return index;
        }

        public void Add(string artist, string name, string charter, SongEntry song = null)
        {
            string key = ChartNaming.SongKey(artist, name);
            if (!_songs.TryGetValue(key, out var charters))
            {
                charters = new Dictionary<string, SongEntry>();
                _songs.Add(key, charters);
            }

            string charterKey = ChartNaming.MatchKey(charter);
            if (!charters.TryGetValue(charterKey, out var known) || known == null)
            {
                charters[charterKey] = song;
            }
        }

        public void Add(RemoteChart chart) => Add(chart.Artist, chart.Name, chart.Charter);

        public LibraryMatch Match(RemoteChart chart)
        {
            if (!_songs.TryGetValue(ChartNaming.SongKey(chart.Artist, chart.Name), out var charters))
            {
                return LibraryMatch.None;
            }

            return charters.ContainsKey(ChartNaming.MatchKey(chart.Charter))
                ? LibraryMatch.SameChart
                : LibraryMatch.SameSong;
        }

        /// <summary>The library's song for <see cref="LibraryMatch.SameChart"/>, or null (also while it isn't scanned).</summary>
        public SongEntry FindSong(RemoteChart chart)
        {
            return _songs.TryGetValue(ChartNaming.SongKey(chart.Artist, chart.Name), out var charters) &&
                charters.TryGetValue(ChartNaming.MatchKey(chart.Charter), out var song)
                    ? song
                    : null;
        }
    }
}
