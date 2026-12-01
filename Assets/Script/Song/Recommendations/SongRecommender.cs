using System;
using System.Collections.Generic;
using System.Linq;
using YARG.Core.Song;
using YARG.Localization;
using YARG.Profiles;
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

    /// <summary>
    /// "Play next" recommendations for one profile (a person), from their taste only: the songs they picked in
    /// Quickplay and their onboarding answers. What they played, and on which instrument, never feeds in —
    /// in a group rotating instruments, the person who picked the song is the one whose taste it shows.
    /// </summary>
    /// <remarks>
    /// <code>
    /// pick seeds   = the profile's last SEED_COUNT distinct picked songs (newest first), weights 1, .75, .56, .42, .32
    /// answer seeds = onboarding answers, each weighted w = fade × 1.5 / (answers in its tab),
    ///                fade = max(0, 1 − picks / 10)          (TasteWeights; gone after 10 picks)
    ///   song answer  : a seed like a pick (weight w), plus the song itself at 0.8 w
    ///   artist answer: the artist's library songs at 0.8 w; neighbours of up to 5 of them at 0.5 w × similarity
    ///   genre answer : library songs whose song.ini genre or similarity genre tags match, at 0.6 w
    /// base(c)   = Σ_seeds weight(s) × similarity(s, c)            (similarity.json, top-N per seed)
    ///           + offline fallback for seeds the data doesn't know (or too few candidates):
    ///             same artist 0.55, same song.ini genre 0.35 (× weight; × 0.5 when only topping up)
    ///           + the answer terms above
    /// score(c)  = base(c) × freshness × genre_bonus
    ///   freshness  : never picked 1.15; last picked > 30 days ago 1.05; > 7 days 0.95; else 0.85
    ///   genre_bonus: 1.10 for a never-picked song sharing a genre with a seed or genre answer
    /// The last RECENT_PICKS picks (and the pick seeds) are dropped; at most MAX_PER_ARTIST per artist.
    /// The reason is the single strongest contribution.
    /// </code>
    /// </remarks>
    public static class SongRecommender
    {
        public const int SEED_COUNT     = 5;
        public const int RECENT_PICKS   = 15;
        public const int HISTORY_LIMIT  = 2000;
        public const int MAX_PER_ARTIST = 2;

        private const double SAME_ARTIST_SIMILARITY = 0.55;
        private const double SAME_GENRE_SIMILARITY  = 0.35;
        private const double TOP_UP_FACTOR          = 0.5;

        private const double SONG_ANSWER_SELF   = 0.8;
        private const double ARTIST_ANSWER_SELF = 0.8;
        private const double ARTIST_ANSWER_NEIGHBOURS = 0.5;
        private const int    ARTIST_ANSWER_EXPAND = 5;
        private const double GENRE_ANSWER       = 0.6;

        private const string KEY = "Menu.MusicLibrary.Recommend.";

        private sealed class Seed
        {
            public SongEntry Song;
            public string    Key;
            public double    Weight;
            public bool      UsedSimilarity;
        }

        private sealed class Candidate
        {
            public SongEntry Song;
            public string    Key;
            public double    Base;
            public double    BestContribution;
            public string    Reason;
        }

        private sealed class Context
        {
            public SimilarityData Data;
            public Func<SongEntry, bool> Allowed;
            public readonly Dictionary<string, Candidate> Candidates = new(StringComparer.Ordinal);
            public readonly HashSet<string> Excluded = new(StringComparer.Ordinal);
        }

        /// <summary>
        /// Recommendations for <paramref name="profileId"/>, best first. Empty when the profile has no picks or
        /// answers matching the library.
        /// </summary>
        /// <param name="allowed">Only songs passing this are recommended (the library's active filters); null = all.</param>
        /// <param name="shuffle">Jitter scores by ±20% so a manual refresh shows something different.</param>
        public static List<Recommendation> Recommend(Guid profileId, int count, bool shuffle,
            Func<SongEntry, bool> allowed = null)
        {
            var result = new List<Recommendation>();
            if (SongContainer.Count == 0 || ProfileStore.Get(profileId) == null)
            {
                return result;
            }

            var ctx = new Context { Data = SimilarityStore.Current, Allowed = allowed };
            LibrarySongKeys.EnsureBuilt(ctx.Data);

            // ---- picks: seeds, recently picked, last-picked date per song key
            var picks = ProfileStore.GetPicks(profileId, HISTORY_LIMIT);
            var seeds = new List<Seed>();
            var lastPicked = new Dictionary<string, DateTime>(StringComparer.Ordinal);
            for (int i = 0; i < picks.Count; i++)
            {
                var pick = picks[i];
                var song = Resolve(pick.SongChecksum, pick.SongKey);
                string key = song != null ? LibrarySongKeys.KeyOf(song) : pick.SongKey;
                if (string.IsNullOrEmpty(key)) continue;

                if (!lastPicked.ContainsKey(key)) lastPicked[key] = pick.Date;
                if (i < RECENT_PICKS) ctx.Excluded.Add(key);

                if (song != null && seeds.Count < SEED_COUNT && seeds.All(s => s.Key != key))
                {
                    seeds.Add(new Seed { Song = song, Key = key, Weight = TasteWeights.PickWeights[seeds.Count] });
                }
            }

            foreach (var seed in seeds) ctx.Excluded.Add(seed.Key);

            // ---- onboarding answers, fading out as real picks accumulate
            var answers = ProfileStore.GetSeeds(profileId);
            var seedGenres = new HashSet<string>(StringComparer.Ordinal);
            var answerSeeds = new List<Seed>();
            var artistAnswers = new List<(SeedEntry Entry, double Weight)>();
            var genreAnswers = new List<(SeedEntry Entry, double Weight)>();
            foreach (var kind in ProfileRules.Kinds)
            {
                var tab = answers.Where(a => a.Kind == kind).ToList();
                double weight = TasteWeights.SeedEntryWeight(picks.Count, tab.Count);
                if (weight <= 0) continue;

                foreach (var answer in tab)
                {
                    switch (kind)
                    {
                        case SeedKind.Song:
                            var song = Resolve(answer.SongChecksum, answer.Key);
                            if (song != null)
                            {
                                answerSeeds.Add(new Seed { Song = song, Key = LibrarySongKeys.KeyOf(song), Weight = weight });
                            }
                            break;
                        case SeedKind.Artist:
                            artistAnswers.Add((answer, weight));
                            break;
                        case SeedKind.Genre:
                            genreAnswers.Add((answer, weight));
                            seedGenres.Add(answer.Key);
                            break;
                    }
                }
            }

            var allSeeds = seeds.Concat(answerSeeds).ToList();
            foreach (var seed in allSeeds) AddGenres(seedGenres, ctx.Data, seed.Key, seed.Song);

            // ---- candidates: similarity neighbours of every seed
            foreach (var seed in allSeeds) AddNeighbours(ctx, seed, seed.Weight);

            // ---- answer terms
            foreach (var seed in answerSeeds)
            {
                if (ctx.Excluded.Contains(seed.Key)) continue;
                string reason = Localize.KeyFormat(KEY + "YouChose", seed.Song.Name.Original);
                Add(ctx, seed.Key, seed.Weight * SONG_ANSWER_SELF, () => reason);
            }

            if (artistAnswers.Count > 0 || genreAnswers.Count > 0)
            {
                AddArtistAndGenreAnswers(ctx, artistAnswers, genreAnswers);
            }

            // ---- offline fallback (and top-up when there are few candidates)
            bool topUp = ctx.Candidates.Count < count * 2;
            foreach (var seed in allSeeds)
            {
                if (seed.UsedSimilarity && !topUp) continue;
                AddFallback(ctx, seed, seed.UsedSimilarity ? TOP_UP_FACTOR : 1.0);
            }

            // ---- freshness and genre bonus
            var random = shuffle ? new Random() : null;
            var now = DateTime.Now;
            var scored = new List<Recommendation>(ctx.Candidates.Count);
            foreach (var c in ctx.Candidates.Values)
            {
                double factor;
                if (!lastPicked.TryGetValue(c.Key, out var when))
                {
                    factor = 1.15;
                    if (SharesGenre(seedGenres, ctx.Data, c.Key, c.Song)) factor *= 1.10;
                }
                else
                {
                    double days = (now - when).TotalDays;
                    factor = days > 30 ? 1.05 : days > 7 ? 0.95 : 0.85;
                }

                if (random != null) factor *= 0.8 + 0.4 * random.NextDouble();

                scored.Add(new Recommendation { Song = c.Song, Score = c.Base * factor, Reason = c.Reason });
            }

            // ---- best first, a few per artist
            var perArtist = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var rec in scored.OrderByDescending(r => r.Score))
            {
                string artist = SongKey.KeyText(rec.Song.Artist.Original);
                perArtist.TryGetValue(artist, out int n);
                if (n >= MAX_PER_ARTIST) continue;
                perArtist[artist] = n + 1;

                result.Add(rec);
                if (result.Count >= count) break;
            }

            return result;
        }

        /// <summary>A library chart for a recorded song: the exact chart if still there, else any version of it.</summary>
        public static SongEntry Resolve(byte[] checksum, string songKey)
        {
            if (checksum != null &&
                SongContainer.SongsByHash.TryGetValue(HashWrapper.Create(checksum), out var entries) &&
                entries.Count > 0)
            {
                return entries[0];
            }

            if (!string.IsNullOrEmpty(songKey))
            {
                var versions = LibrarySongKeys.SongsFor(songKey);
                if (versions.Count > 0) return versions[0];
            }

            return null;
        }

        private static void AddNeighbours(Context ctx, Seed seed, double weight)
        {
            if (ctx.Data == null || !ctx.Data.Similar.TryGetValue(seed.Key, out var neighbours) || neighbours.Count == 0)
            {
                return;
            }

            seed.UsedSimilarity = true;
            foreach (var n in neighbours)
            {
                if (n?.Key == null || ctx.Excluded.Contains(n.Key)) continue;
                Add(ctx, n.Key, weight * n.Score, () => SimilarityReason(seed, n));
            }
        }

        private static void AddArtistAndGenreAnswers(Context ctx, List<(SeedEntry Entry, double Weight)> artists,
            List<(SeedEntry Entry, double Weight)> genres)
        {
            var expanded = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var song in SongContainer.Songs)
            {
                string key = LibrarySongKeys.KeyOf(song);
                if (ctx.Excluded.Contains(key)) continue;

                string artistKey = ProfileRules.ArtistKey(song.Artist.Original);
                foreach (var (entry, weight) in artists)
                {
                    if (entry.Key != artistKey) continue;

                    string reason = Localize.KeyFormat(KEY + "YouLikeArtist", entry.Display);
                    Add(ctx, key, weight * ARTIST_ANSWER_SELF, () => reason);

                    expanded.TryGetValue(entry.Key, out int done);
                    if (done < ARTIST_ANSWER_EXPAND)
                    {
                        expanded[entry.Key] = done + 1;
                        AddNeighbours(ctx, new Seed { Song = song, Key = key }, weight * ARTIST_ANSWER_NEIGHBOURS);
                    }
                }

                if (genres.Count == 0) continue;
                var songGenres = new HashSet<string>(StringComparer.Ordinal);
                AddGenres(songGenres, ctx.Data, key, song);
                if (song.Genre.Length > 0) songGenres.Add(ProfileRules.GenreKey(song.Genre.Original));

                foreach (var (entry, weight) in genres)
                {
                    if (!songGenres.Contains(entry.Key)) continue;

                    string reason = Localize.KeyFormat(KEY + "YouLikeGenre", entry.Display);
                    Add(ctx, key, weight * GENRE_ANSWER, () => reason);
                }
            }
        }

        private static void Add(Context ctx, string key, double contribution, Func<string> reason)
        {
            if (contribution <= 0) return;

            if (!ctx.Candidates.TryGetValue(key, out var c))
            {
                var song = PickVersion(LibrarySongKeys.SongsFor(key), ctx.Allowed);
                if (song == null) return;

                c = new Candidate { Key = key, Song = song };
                ctx.Candidates.Add(key, c);
            }

            c.Base += contribution;
            if (contribution > c.BestContribution)
            {
                c.BestContribution = contribution;
                c.Reason = reason();
            }
        }

        private static void AddFallback(Context ctx, Seed seed, double factor)
        {
            string seedName = seed.Song.Name.Original;

            if (SongContainer.Artists.TryGetValue(seed.Song.Artist, out var byArtist))
            {
                string reason = Localize.KeyFormat(KEY + "SameArtist", seedName);
                AddSongs(ctx, byArtist, seed.Weight * factor * SAME_ARTIST_SIMILARITY, reason);
            }

            if (seed.Song.Genre.Length > 0 && SongContainer.Genres.TryGetValue(seed.Song.Genre, out var byGenre))
            {
                string reason = Localize.KeyFormat(KEY + "SameGenre", seedName, seed.Song.Genre.Original);
                AddSongs(ctx, byGenre, seed.Weight * factor * SAME_GENRE_SIMILARITY, reason);
            }
        }

        private static void AddSongs(Context ctx, List<SongEntry> songs, double contribution, string reason)
        {
            foreach (var song in songs)
            {
                string key = LibrarySongKeys.KeyOf(song);
                if (ctx.Excluded.Contains(key)) continue;
                Add(ctx, key, contribution, () => reason);
            }
        }

        /// <summary>One chart per song, among those allowed: not a duplicate if possible.</summary>
        private static SongEntry PickVersion(IReadOnlyList<SongEntry> versions, Func<SongEntry, bool> allowed)
        {
            bool allowDuplicates = SettingsManager.Settings.AllowDuplicateSongs.Value;
            SongEntry best = null;
            int bestRank = int.MinValue;
            foreach (var song in versions)
            {
                if (allowed != null && !allowed(song)) continue;

                int rank = !song.IsDuplicate ? 1 : 0;
                if (!allowDuplicates && song.IsDuplicate && versions.Count > 1) rank -= 4;
                if (rank > bestRank)
                {
                    best = song;
                    bestRank = rank;
                }
            }

            return best;
        }

        /// <summary>Genre keys (<see cref="ProfileRules.GenreKey"/>) of a song: similarity tags, else song.ini.</summary>
        private static void AddGenres(HashSet<string> genres, SimilarityData data, string key, SongEntry song)
        {
            if (data != null && data.Songs.TryGetValue(key, out var meta) && meta.Genres != null && meta.Genres.Count > 0)
            {
                foreach (var genre in meta.Genres.Keys) genres.Add(ProfileRules.GenreKey(genre));
            }
            else if (song.Genre.Length > 0)
            {
                genres.Add(ProfileRules.GenreKey(song.Genre.Original));
            }
        }

        private static bool SharesGenre(HashSet<string> seedGenres, SimilarityData data, string key, SongEntry song)
        {
            if (seedGenres.Count == 0) return false;

            var genres = new HashSet<string>(StringComparer.Ordinal);
            AddGenres(genres, data, key, song);
            return genres.Overlaps(seedGenres);
        }

        private static string SimilarityReason(Seed seed, SimilarityData.Neighbour n)
        {
            string seedName = seed.Song.Name.Original;
            var reasons = n.Reasons;
            if (reasons == null)
            {
                return Localize.KeyFormat(KEY + "SimilarTo", seedName);
            }

            if (reasons.SameArtist)
            {
                return Localize.KeyFormat(KEY + "SameArtist", seedName);
            }

            if (reasons.SharedGenres != null && reasons.SharedGenres.Count > 0)
            {
                string shared = string.Join(", ", reasons.SharedGenres.Take(3));
                return Localize.KeyFormat(KEY + "SimilarShared", seedName, shared);
            }

            if (reasons.ArtistSimilarity > 0)
            {
                return Localize.KeyFormat(KEY + "SimilarArtist", seedName);
            }

            return Localize.KeyFormat(KEY + "SimilarTo", seedName);
        }
    }
}
