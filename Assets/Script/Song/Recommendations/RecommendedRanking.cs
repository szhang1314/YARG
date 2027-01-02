using System;
using System.Collections.Generic;
using System.Linq;

// Plain C# (no Unity types) so the rules can be compiled and tested outside the editor: tools/recommended-tests.
namespace YARG.Song.Recommendations
{
    /// <summary>A song that was played, and when (see <see cref="PlayedHistory"/>).</summary>
    public readonly struct PlayedSong
    {
        public readonly string   Key;
        public readonly DateTime Date;

        public PlayedSong(string key, DateTime date)
        {
            Key = key;
            Date = date;
        }
    }

    /// <summary>
    /// What counts as played: every score record, and the songs picked before there were any. The picks are from
    /// the time of the profiles (qol/profiles) and only say that a song was started. So where the score records
    /// reach, they alone decide: a pick from then either has its record, which counts already, or was left.
    /// </summary>
    public static class PlayedHistory
    {
        /// <param name="scores">The score records, newest first.</param>
        /// <param name="picks">The old picks, newest first.</param>
        /// <returns>Newest first.</returns>
        public static List<PlayedSong> Join(IReadOnlyList<PlayedSong> scores, IReadOnlyList<PlayedSong> picks)
        {
            var history = new List<PlayedSong>(scores);
            foreach (var pick in picks)
            {
                if (scores.Count == 0 || pick.Date < scores[scores.Count - 1].Date) history.Add(pick);
            }

            return history;
        }
    }

    /// <summary>What the ranking knows about a library song (all charts of the song are one entry).</summary>
    public sealed class LibrarySong
    {
        /// <summary><see cref="SongKey.Of"/>, or the similarity data's key when the chart was matched by its path.</summary>
        public string Key;

        /// <summary><see cref="SongKey.KeyText"/> of the artist: "same artist" and "2 per artist" go by it.</summary>
        public string Artist;

        /// <summary><see cref="SongKey.KeyText"/> of the chart's own genre; empty when it has none.</summary>
        public string Genre;

        /// <summary>Title and genre as shown (for the reason under a recommended song).</summary>
        public string Name;
        public string GenreName;
    }

    public interface ISongLibrary
    {
        bool TryGet(string key, out LibrarySong song);

        IEnumerable<LibrarySong> ByArtist(string artist);

        IEnumerable<LibrarySong> ByGenre(string genre);
    }

    public enum RecommendReason
    {
        /// <summary>"Similar to {song}".</summary>
        SimilarTo,
        /// <summary>"Similar to {song} — shared: {genres}".</summary>
        SimilarShared,
        /// <summary>"Similar to {song} — similar artist".</summary>
        SimilarArtist,
        /// <summary>"Same artist as {song}".</summary>
        SameArtist,
        /// <summary>"Same genre as {song} ({genre})".</summary>
        SameGenre,
    }

    public sealed class RankedSong
    {
        public LibrarySong Song;
        public double      Score;

        /// <summary>
        /// Tied to the songs played last only by artist or genre, although the similarity data knows those
        /// songs. These come after everything the data itself calls similar.
        /// </summary>
        public bool Tail;

        /// <summary>The strongest single tie to a song played last.</summary>
        public RecommendReason Reason;
        public LibrarySong     Because;
        /// <summary>The shared genres ("pop, funk") or the genre's name, for the two reasons that show one.</summary>
        public string          Detail;
    }

    public enum RankingState
    {
        Ok,
        /// <summary>Nothing was ever played.</summary>
        NoHistory,
        /// <summary>Songs were played, but none of them is in the library now.</summary>
        NoSeeds,
        /// <summary>Nothing in the library (that may be listed) is tied to the songs played last.</summary>
        Nothing,
    }

    public sealed class Ranking
    {
        public RankingState State;

        /// <summary>The songs the ranking goes by, newest first.</summary>
        public readonly List<LibrarySong> Seeds = new();

        /// <summary>Best first, in the order they are listed (<see cref="RecommendedRanking.Deal{T}"/>).</summary>
        public readonly List<RankedSong> Songs = new();
    }

    /// <summary>The library's Recommended sort shows 30 songs, and 30 more for every "Show More".</summary>
    public static class RecommendedPaging
    {
        public const int PAGE_SIZE = 30;

        /// <summary>30, 60, 90... but never more than the ranking holds.</summary>
        public static int Shown(int pages, int total)
        {
            long wanted = (long) Math.Max(1, pages) * PAGE_SIZE;
            return (int) Math.Max(0, Math.Min(wanted, total));
        }

        public static bool HasMore(int pages, int total) => Shown(pages, total) < total;

        /// <summary>How many songs the next "Show More" adds (30, or what is left).</summary>
        public static int NextStep(int pages, int total) => Math.Min(PAGE_SIZE, total - Shown(pages, total));
    }

    /// <summary>
    /// The Recommended sort of the music library: songs like the last ones played on this machine, whoever
    /// played them.
    /// </summary>
    /// <remarks>
    /// <code>
    /// seeds     = the last N different songs played that are in the library (N: a setting, 5),
    ///             newest first, weight 1 down to just over 0.5: 1 − 0.5 × i / N
    ///             (N = 5: 1, 0.9, 0.8, 0.7, 0.6), so that every one of the N has a say
    /// base(c)   = Σ_seeds weight(s) × similarity(s, c)                 (similarity.json, top 20 per seed)
    ///           + for a seed the data doesn't know (or with no data at all):
    ///             same artist 0.55 × weight, same genre of the chart 0.35 × weight
    /// tail(c)   = for a seed the data does know: same artist 0.275 × weight, same genre 0.175 × weight
    /// score(c)  = base(c) × freshness × genre bonus, or tail(c) × the same when base(c) is 0
    ///   freshness  : never played 1.15; last played over 30 days ago 1.05; over 7 days 0.95; else 0.85
    ///   genre bonus: 1.10 for a never played song sharing a genre with a seed
    /// order     = songs with a base first, best first; then the tail, best first
    /// left out  = the seeds and the last 15 plays
    /// listed    = at most 2 songs per artist in every 30 (<see cref="Deal{T}"/>)
    /// </code>
    /// The reason shown for a song is its strongest single tie.
    /// </remarks>
    public static class RecommendedRanking
    {
        public const int DEFAULT_SEEDS = 5;
        public const int MIN_SEEDS     = 1;
        public const int MAX_SEEDS     = 20;

        /// <summary>The newest plays that are not recommended again right away.</summary>
        public const int RECENT_PLAYS = 15;

        public const int PER_ARTIST_PER_PAGE = 2;

        private const double SEED_FADE = 0.5;

        private const double SAME_ARTIST_SIMILARITY = 0.55;
        private const double SAME_GENRE_SIMILARITY  = 0.35;
        private const double TAIL_FACTOR            = 0.5;

        private const double NEVER_PLAYED = 1.15;
        private const double GENRE_BONUS  = 1.10;

        private sealed class Seed
        {
            public LibrarySong Song;
            public double      Weight;
            public bool        InData;
        }

        private struct Tie
        {
            public double          Amount;
            public RecommendReason Reason;
            public LibrarySong     Because;
            public string          Detail;
        }

        private sealed class Candidate
        {
            public LibrarySong Song;
            public double      Base;
            public double      Tail;
            public Tie         BestBase;
            public Tie         BestTail;
        }

        private static readonly Dictionary<string, string> GenreKeys = new(StringComparer.Ordinal);

        public static int ClampSeeds(int count) => Math.Max(MIN_SEEDS, Math.Min(MAX_SEEDS, count));

        /// <summary>
        /// The newest seed weighs 1, each older one a little less, the last of the N still over a half. (Weights
        /// that fall faster, as three quarters of the one before, leave the first page to the newest two songs
        /// and make N a setting that changes nothing.)
        /// </summary>
        public static double SeedWeight(int index, int seedCount) =>
            1 - SEED_FADE * Math.Max(0, index) / ClampSeeds(seedCount);

        public static double Freshness(DateTime? lastPlayed, DateTime now)
        {
            if (!lastPlayed.HasValue) return NEVER_PLAYED;

            double days = (now - lastPlayed.Value).TotalDays;
            return days > 30 ? 1.05 : days > 7 ? 0.95 : 0.85;
        }

        /// <param name="plays">What was played (<see cref="PlayedHistory.Join"/>), newest first.</param>
        /// <param name="seedCount">How many of the last songs count (N).</param>
        /// <param name="data">The similarity data, or null when there is none (same artist and genre only).</param>
        /// <param name="allowed">Only songs passing this are listed (the library's filters); null = all.</param>
        public static Ranking Rank(IReadOnlyList<PlayedSong> plays, int seedCount, SimilarityData data,
            ISongLibrary library, Func<LibrarySong, bool> allowed, DateTime now)
        {
            var ranking = new Ranking();
            if (plays == null || plays.Count == 0)
            {
                ranking.State = RankingState.NoHistory;
                return ranking;
            }

            // ---- the history: seeds, what was played just now, when each song was played last
            seedCount = ClampSeeds(seedCount);
            var seeds = new List<Seed>();
            var leftOut = new HashSet<string>(StringComparer.Ordinal);
            var lastPlayed = new Dictionary<string, DateTime>(StringComparer.Ordinal);
            for (int i = 0; i < plays.Count; i++)
            {
                string key = plays[i].Key;
                if (string.IsNullOrEmpty(key)) continue;

                if (!lastPlayed.ContainsKey(key)) lastPlayed[key] = plays[i].Date;
                if (i < RECENT_PLAYS) leftOut.Add(key);

                if (seeds.Count < seedCount && seeds.All(s => s.Song.Key != key) &&
                    library.TryGet(key, out var song))
                {
                    seeds.Add(new Seed { Song = song, Weight = SeedWeight(seeds.Count, seedCount) });
                }
            }

            if (seeds.Count == 0)
            {
                ranking.State = RankingState.NoSeeds;
                return ranking;
            }

            var seedGenres = new HashSet<string>(StringComparer.Ordinal);
            foreach (var seed in seeds)
            {
                leftOut.Add(seed.Song.Key);
                ranking.Seeds.Add(seed.Song);
                AddGenres(seedGenres, data, seed.Song);
            }

            // ---- candidates
            var candidates = new Dictionary<string, Candidate>(StringComparer.Ordinal);
            var refused = new HashSet<string>(StringComparer.Ordinal);

            void Add(string key, LibrarySong song, bool tail, Tie tie)
            {
                if (tie.Amount <= 0 || string.IsNullOrEmpty(key) || leftOut.Contains(key) || refused.Contains(key))
                {
                    return;
                }

                if (!candidates.TryGetValue(key, out var candidate))
                {
                    if ((song == null && !library.TryGet(key, out song)) || (allowed != null && !allowed(song)))
                    {
                        refused.Add(key);
                        return;
                    }

                    candidate = new Candidate { Song = song };
                    candidates.Add(key, candidate);
                }

                if (tail)
                {
                    candidate.Tail += tie.Amount;
                    if (tie.Amount > candidate.BestTail.Amount) candidate.BestTail = tie;
                }
                else
                {
                    candidate.Base += tie.Amount;
                    if (tie.Amount > candidate.BestBase.Amount) candidate.BestBase = tie;
                }
            }

            // What the similarity data calls similar to each seed
            foreach (var seed in seeds)
            {
                if (data == null || !data.Similar.TryGetValue(seed.Song.Key, out var neighbours) ||
                    neighbours == null || neighbours.Count == 0)
                {
                    continue;
                }

                seed.InData = true;
                foreach (var neighbour in neighbours)
                {
                    if (neighbour?.Key == null) continue;
                    Add(neighbour.Key, null, false, SimilarTie(seed, neighbour));
                }
            }

            // Same artist and same genre: all a seed has when the data doesn't know it, else the tail
            foreach (var seed in seeds)
            {
                bool tail = seed.InData;
                double weight = seed.Weight * (tail ? TAIL_FACTOR : 1.0);

                if (!string.IsNullOrEmpty(seed.Song.Artist))
                {
                    var tie = new Tie
                    {
                        Amount = weight * SAME_ARTIST_SIMILARITY,
                        Reason = RecommendReason.SameArtist,
                        Because = seed.Song,
                    };
                    foreach (var song in library.ByArtist(seed.Song.Artist)) Add(song.Key, song, tail, tie);
                }

                if (!string.IsNullOrEmpty(seed.Song.Genre))
                {
                    var tie = new Tie
                    {
                        Amount = weight * SAME_GENRE_SIMILARITY,
                        Reason = RecommendReason.SameGenre,
                        Because = seed.Song,
                        Detail = seed.Song.GenreName,
                    };
                    foreach (var song in library.ByGenre(seed.Song.Genre)) Add(song.Key, song, tail, tie);
                }
            }

            // ---- freshness and genre bonus
            var scored = new List<RankedSong>(candidates.Count);
            var genres = new HashSet<string>(StringComparer.Ordinal);
            foreach (var candidate in candidates.Values)
            {
                bool played = lastPlayed.TryGetValue(candidate.Song.Key, out var when);
                double factor = Freshness(played ? when : (DateTime?) null, now);
                if (!played && seedGenres.Count > 0)
                {
                    genres.Clear();
                    AddGenres(genres, data, candidate.Song);
                    if (genres.Overlaps(seedGenres)) factor *= GENRE_BONUS;
                }

                bool tail = candidate.Base <= 0;
                var best = tail ? candidate.BestTail : candidate.BestBase;
                scored.Add(new RankedSong
                {
                    Song = candidate.Song,
                    Score = (tail ? candidate.Tail : candidate.Base) * factor,
                    Tail = tail,
                    Reason = best.Reason,
                    Because = best.Because,
                    Detail = best.Detail,
                });
            }

            // ---- best first (the tail after the rest), a few per artist in every page
            var ordered = scored
                .OrderBy(s => s.Tail)
                .ThenByDescending(s => s.Score)
                .ThenBy(s => s.Song.Key, StringComparer.Ordinal)
                .ToList();
            ranking.Songs.AddRange(Deal(ordered, s => s.Song.Artist));
            ranking.State = ranking.Songs.Count == 0 ? RankingState.Nothing : RankingState.Ok;
            return ranking;
        }

        /// <summary>
        /// Deals a ranking into pages so that no artist fills the list: every page of
        /// <paramref name="pageSize"/> takes the best songs left, at most <paramref name="perArtist"/> of one
        /// artist. Songs held back lead the next page. A page that cannot be filled that way (few artists left,
        /// or filters that leave one artist) takes the best of the held back songs. Nothing is dropped, and a
        /// page never changes when more pages are shown.
        /// </summary>
        public static List<T> Deal<T>(IReadOnlyList<T> ranked, Func<T, string> artistOf,
            int pageSize = RecommendedPaging.PAGE_SIZE, int perArtist = PER_ARTIST_PER_PAGE)
        {
            var result = new List<T>(ranked.Count);
            var waiting = new LinkedList<T>(ranked);
            var perPage = new Dictionary<string, int>(StringComparer.Ordinal);
            pageSize = Math.Max(1, pageSize);

            while (waiting.Count > 0)
            {
                perPage.Clear();
                int taken = 0;

                for (var node = waiting.First; node != null && taken < pageSize;)
                {
                    var next = node.Next;
                    string artist = artistOf(node.Value) ?? string.Empty;
                    perPage.TryGetValue(artist, out int count);
                    if (count < perArtist)
                    {
                        perPage[artist] = count + 1;
                        result.Add(node.Value);
                        waiting.Remove(node);
                        taken++;
                    }

                    node = next;
                }

                while (taken < pageSize && waiting.Count > 0)
                {
                    result.Add(waiting.First.Value);
                    waiting.RemoveFirst();
                    taken++;
                }
            }

            return result;
        }

        private static Tie SimilarTie(Seed seed, SimilarityData.Neighbour neighbour)
        {
            var tie = new Tie
            {
                Amount = seed.Weight * neighbour.Score,
                Reason = RecommendReason.SimilarTo,
                Because = seed.Song,
            };

            var reasons = neighbour.Reasons;
            if (reasons == null) return tie;

            if (reasons.SameArtist)
            {
                tie.Reason = RecommendReason.SameArtist;
            }
            else if (reasons.SharedGenres != null && reasons.SharedGenres.Count > 0)
            {
                tie.Reason = RecommendReason.SimilarShared;
                tie.Detail = string.Join(", ", reasons.SharedGenres.Take(3));
            }
            else if (reasons.ArtistSimilarity > 0)
            {
                tie.Reason = RecommendReason.SimilarArtist;
            }

            return tie;
        }

        /// <summary>Genre keys of a song: the similarity data's tags, else the chart's own genre.</summary>
        private static void AddGenres(HashSet<string> genres, SimilarityData data, LibrarySong song)
        {
            if (data != null && data.Songs.TryGetValue(song.Key, out var meta) && meta?.Genres != null &&
                meta.Genres.Count > 0)
            {
                foreach (var genre in meta.Genres.Keys) genres.Add(GenreKey(genre));
            }
            else if (!string.IsNullOrEmpty(song.Genre))
            {
                genres.Add(song.Genre);
            }
        }

        /// <summary><see cref="SongKey.KeyText"/> of a genre tag (there are few of them: kept).</summary>
        private static string GenreKey(string genre)
        {
            if (!GenreKeys.TryGetValue(genre, out var key))
            {
                key = SongKey.KeyText(genre);
                GenreKeys[genre] = key;
            }

            return key;
        }
    }
}
