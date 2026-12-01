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
        // song key -> set of charter keys
        private readonly Dictionary<string, HashSet<string>> _songs = new();

        public static ChartLibraryIndex FromSongs(IEnumerable<SongEntry> songs)
        {
            var index = new ChartLibraryIndex();
            foreach (var song in songs)
            {
                index.Add(song.Artist.Original, song.Name.Original, song.Charter.Original);
            }
            return index;
        }

        public void Add(string artist, string name, string charter)
        {
            string key = ChartNaming.SongKey(artist, name);
            if (!_songs.TryGetValue(key, out var charters))
            {
                charters = new HashSet<string>();
                _songs.Add(key, charters);
            }
            charters.Add(ChartNaming.MatchKey(charter));
        }

        public void Add(RemoteChart chart) => Add(chart.Artist, chart.Name, chart.Charter);

        public LibraryMatch Match(RemoteChart chart)
        {
            if (!_songs.TryGetValue(ChartNaming.SongKey(chart.Artist, chart.Name), out var charters))
            {
                return LibraryMatch.None;
            }

            return charters.Contains(ChartNaming.MatchKey(chart.Charter))
                ? LibraryMatch.SameChart
                : LibraryMatch.SameSong;
        }
    }
}
