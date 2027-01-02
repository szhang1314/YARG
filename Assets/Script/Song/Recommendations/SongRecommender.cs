using System;
using System.Collections.Generic;
using System.Linq;
using YARG.Core.Song;
using YARG.Localization;
using YARG.Scores;
using YARG.Settings;

namespace YARG.Song.Recommendations
{
    public sealed class Recommendation
    {
        public SongEntry Song;
        public double    Score;
        /// <summary>Short, already localized: "Similar to Billie Jean — shared: pop, funk".</summary>
        public string    Reason;
    }

    public sealed class RecommendedList
    {
        public RankingState State;

        /// <summary>The whole ranking, best first, in the order it is listed.</summary>
        public readonly List<Recommendation> Songs = new();

        /// <summary>No similarity.json (missing or unreadable): only "same artist" and "same genre" tie songs.</summary>
        public bool NoSimilarityData;

        /// <summary>Changes when a song was played since the last ranking.</summary>
        public string HistoryStamp;
    }

    /// <summary>
    /// The library's Recommended sort: songs like the last ones played on this machine, whoever played them.
    /// "Played" is the score history (<c>scores.db</c>, what the History menu lists): every song somebody played
    /// to the end. For the time before the first score record the old picks count too (<see cref="OldPicks"/>,
    /// <see cref="PlayedHistory"/>). The rules
    /// are <see cref="RecommendedRanking"/> (plain C#, tested outside the editor); this class gives them the
    /// history, the similarity data and the scanned library.
    /// </summary>
    public static class SongRecommender
    {
        /// <summary>History rows read: more than enough to know when a song was played last.</summary>
        public const int HISTORY_LIMIT = 2000;

        private const string KEY = "Menu.MusicLibrary.Recommend.";

        /// <summary>How many of the last songs count (the setting, within its limits).</summary>
        public static int SeedCount =>
            RecommendedRanking.ClampSeeds(SettingsManager.Settings.RecommendedFromLastSongs.Value);

        /// <param name="allowed">Only songs passing this are listed (the library's active filters); null = all.</param>
        public static RecommendedList Recommend(Func<SongEntry, bool> allowed = null)
        {
            var result = new RecommendedList();

            var data = SimilarityStore.Current;
            result.NoSimilarityData = data == null;
            LibrarySongKeys.EnsureBuilt(data);

            var records = ScoreContainer.GetRecentPlays(HISTORY_LIMIT);
            result.HistoryStamp = records.Count == 0 ? "-" : records.Count + ":" + records[0].Id;

            var scores = new List<PlayedSong>(records.Count);
            foreach (var record in records)
            {
                scores.Add(new PlayedSong(KeyOf(record.SongChecksum, record.SongArtist, record.SongName), record.Date));
            }

            var picks = new List<PlayedSong>(OldPicks.All.Count);
            foreach (var pick in OldPicks.All)
            {
                picks.Add(new PlayedSong(KeyOf(pick.SongChecksum, pick.SongArtist, pick.SongName), pick.Date));
            }

            var plays = PlayedHistory.Join(scores, picks);

            var ranking = RecommendedRanking.Rank(plays, SeedCount, data, LibrarySongKeys.Library,
                song => PickVersion(LibrarySongKeys.SongsFor(song.Key), allowed) != null, DateTime.Now);

            result.State = ranking.State;
            foreach (var ranked in ranking.Songs)
            {
                var song = PickVersion(LibrarySongKeys.SongsFor(ranked.Song.Key), allowed);
                if (song == null) continue;

                result.Songs.Add(new Recommendation
                {
                    Song = song,
                    Score = ranked.Score,
                    Reason = ReasonText(ranked),
                });
            }

            return result;
        }

        /// <summary>
        /// The key of a played song: that of its chart if the library still has it (the chart itself, else any
        /// chart of the song), else what its recorded artist and title make.
        /// </summary>
        private static string KeyOf(byte[] checksum, string artist, string name)
        {
            if (checksum != null &&
                SongContainer.SongsByHash.TryGetValue(HashWrapper.Create(checksum), out var entries) &&
                entries.Count > 0)
            {
                return LibrarySongKeys.KeyOf(entries[0]);
            }

            return SongKey.Of(artist ?? string.Empty, name ?? string.Empty);
        }

        /// <summary>
        /// One chart per song, among those allowed: not a duplicate if possible, and never one while the library
        /// hides duplicates (the list would leave it out, and the count of 30 would be wrong).
        /// </summary>
        private static SongEntry PickVersion(IReadOnlyList<SongEntry> versions, Func<SongEntry, bool> allowed)
        {
            bool allowDuplicates = SettingsManager.Settings.AllowDuplicateSongs.Value;
            SongEntry best = null;
            foreach (var song in versions)
            {
                if (song.IsDuplicate && !allowDuplicates) continue;
                if (allowed != null && !allowed(song)) continue;

                if (!song.IsDuplicate) return song;
                best ??= song;
            }

            return best;
        }

        private static string ReasonText(RankedSong ranked)
        {
            string because = ranked.Because?.Name ?? string.Empty;
            return ranked.Reason switch
            {
                RecommendReason.SimilarShared => Localize.KeyFormat(KEY + "SimilarShared", because, ranked.Detail),
                RecommendReason.SimilarArtist => Localize.KeyFormat(KEY + "SimilarArtist", because),
                RecommendReason.SameArtist    => Localize.KeyFormat(KEY + "SameArtist", because),
                RecommendReason.SameGenre     => Localize.KeyFormat(KEY + "SameGenre", because, ranked.Detail),
                _                             => Localize.KeyFormat(KEY + "SimilarTo", because),
            };
        }
    }
}
