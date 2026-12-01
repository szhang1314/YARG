using System;
using System.Collections.Generic;
using System.Linq;
using YARG.Core;
using YARG.Core.Game;
using YARG.Core.Song;
using YARG.Localization;
using YARG.Player;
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

    /// <summary>
    /// "Play next" recommendations for one person, seeded by the most recent plays made through any of
    /// their instrument connections (YARG profiles).
    /// </summary>
    /// <remarks>
    /// <code>
    /// seeds     = the person's last SEED_COUNT distinct songs (newest first), weights 1, .75, .56, .42, .32
    /// base(c)   = Σ_seeds weight(s) × similarity(s, c)            (similarity.json, top-N per seed)
    ///           + offline fallback for seeds the data doesn't know (or too few candidates):
    ///             same artist 0.55, same song.ini genre 0.35 (× weight; × 0.5 when only topping up)
    /// score(c)  = base(c) × instrument × difficulty × freshness × genre_bonus
    ///   instrument : 1 if the chart has the person's instrument, else 0.2
    ///                × 0.75 if it lacks the person's difficulty on that instrument
    ///                (instrument/difficulty of their signed-in connection, else of the connection they
    ///                played through last, else the seeds' most common instrument)
    ///   difficulty : max(0.55, 1 − 0.12 × |tier(c) − usual tier|), usual tier = mean tier of the seeds
    ///   freshness  : never played 1.15; last played > 30 days ago 1.05; > 7 days 0.95; else 0.85
    ///   genre_bonus: 1.10 for a never-played song sharing a genre with a seed
    /// Songs from the last RECENT_PLAYS plays (and the seeds) are dropped; at most MAX_PER_ARTIST per artist.
    /// The reason is the single strongest seed contribution.
    /// </code>
    /// </remarks>
    public static class SongRecommender
    {
        public const int SEED_COUNT     = 5;
        public const int RECENT_PLAYS   = 15;
        public const int HISTORY_LIMIT  = 2000;
        public const int MAX_PER_ARTIST = 2;

        private static readonly double[] SEED_WEIGHTS = { 1.0, 0.75, 0.56, 0.42, 0.32 };

        private const double SAME_ARTIST_SIMILARITY = 0.55;
        private const double SAME_GENRE_SIMILARITY  = 0.35;
        private const double TOP_UP_FACTOR          = 0.5;

        private const string KEY = "Menu.MusicLibrary.Recommend.";

        private sealed class Seed
        {
            public SongEntry  Song;
            public string     Key;
            public double     Weight;
            public Instrument Instrument;
            public Difficulty Difficulty;
            public bool       UsedSimilarity;
        }

        private sealed class Candidate
        {
            public SongEntry Song;
            public string    Key;
            public double    Base;
            public double    BestContribution;
            public string    Reason;
        }

        /// <summary>
        /// Recommendations for the person playing through <paramref name="connectionIds"/>, best first.
        /// Empty when there are no plays of songs still in the library (the caller then shows its generic list).
        /// </summary>
        /// <param name="activeConnection">The person's signed-in connection, if any: its instrument and
        /// difficulty are preferred.</param>
        /// <param name="shuffle">Jitter scores by ±20% so a manual refresh shows something different.</param>
        public static List<Recommendation> Recommend(IReadOnlyCollection<Guid> connectionIds,
            YargProfile activeConnection, int count, bool shuffle)
        {
            var result = new List<Recommendation>();
            if (connectionIds == null || connectionIds.Count == 0 || SongContainer.Count == 0)
            {
                return result;
            }

            var plays = ScoreContainer.GetRecentPlays(connectionIds, HISTORY_LIMIT);
            if (plays.Count == 0)
            {
                return result;
            }

            var data = SimilarityStore.Current;
            LibrarySongKeys.EnsureBuilt(data);

            // ---- history: seeds, recently played, last-played date per song key
            var seeds = new List<Seed>();
            var recentKeys = new HashSet<string>(StringComparer.Ordinal);
            var lastPlayed = new Dictionary<string, DateTime>(StringComparer.Ordinal);
            var instrumentVotes = new Dictionary<Instrument, int>();
            for (int i = 0; i < plays.Count; i++)
            {
                var play = plays[i];
                if (play.SongChecksum == null ||
                    !SongContainer.SongsByHash.TryGetValue(HashWrapper.Create(play.SongChecksum), out var entries) ||
                    entries.Count == 0)
                {
                    continue;
                }

                var song = entries[0];
                string key = LibrarySongKeys.KeyOf(song);
                if (!lastPlayed.ContainsKey(key))
                {
                    lastPlayed[key] = play.Date;
                }

                if (i < RECENT_PLAYS)
                {
                    recentKeys.Add(key);
                }

                if (seeds.Count < SEED_COUNT && seeds.All(s => s.Key != key))
                {
                    seeds.Add(new Seed
                    {
                        Song = song,
                        Key = key,
                        Weight = SEED_WEIGHTS[seeds.Count],
                        Instrument = play.Instrument,
                        Difficulty = play.Difficulty,
                    });
                    instrumentVotes.TryGetValue(play.Instrument, out int votes);
                    instrumentVotes[play.Instrument] = votes + 1;
                }
            }

            if (seeds.Count == 0)
            {
                return result;
            }

            // ---- what the person plays: their signed-in connection, else the one they played through last
            var connection = activeConnection;
            if (connection == null)
            {
                var lastId = plays[0].PlayerId;
                connection = PlayerContainer.Profiles.FirstOrDefault(p => p.Id == lastId && !p.IsBot);
            }

            Instrument instrument;
            Difficulty difficulty;
            if (connection != null && connection.HasValidInstrument)
            {
                instrument = connection.CurrentInstrument;
                difficulty = connection.CurrentDifficulty;
            }
            else
            {
                instrument = instrumentVotes.OrderByDescending(v => v.Value).First().Key;
                difficulty = seeds.First(s => s.Instrument == instrument).Difficulty;
            }
            double usualTier = UsualTier(seeds, instrument);

            var seedGenres = new HashSet<string>(StringComparer.Ordinal);
            foreach (var seed in seeds)
            {
                AddGenres(seedGenres, data, seed.Key, seed.Song);
            }

            // ---- candidates
            var candidates = new Dictionary<string, Candidate>(StringComparer.Ordinal);
            var excluded = new HashSet<string>(recentKeys, StringComparer.Ordinal);
            foreach (var seed in seeds) excluded.Add(seed.Key);

            foreach (var seed in seeds)
            {
                if (data == null || !data.Similar.TryGetValue(seed.Key, out var neighbours) || neighbours.Count == 0)
                {
                    continue;
                }

                seed.UsedSimilarity = true;
                foreach (var n in neighbours)
                {
                    if (n?.Key == null || excluded.Contains(n.Key)) continue;
                    var versions = LibrarySongKeys.SongsFor(n.Key);
                    if (versions.Count == 0) continue;

                    Add(candidates, n.Key, versions, instrument, seed.Weight * n.Score,
                        () => SimilarityReason(seed, n));
                }
            }

            bool topUp = candidates.Count < count * 2;
            foreach (var seed in seeds)
            {
                if (seed.UsedSimilarity && !topUp) continue;
                double factor = seed.UsedSimilarity ? TOP_UP_FACTOR : 1.0;
                AddFallback(candidates, excluded, seed, factor, instrument);
            }

            // ---- adjust with what YARG knows about the charts and the person
            var random = shuffle ? new Random() : null;
            var now = DateTime.Now;
            var scored = new List<Recommendation>(candidates.Count);
            foreach (var c in candidates.Values)
            {
                double factor = InstrumentFactor(c.Song, instrument, difficulty, usualTier);

                if (!lastPlayed.TryGetValue(c.Key, out var when))
                {
                    factor *= 1.15;
                    if (SharesGenre(seedGenres, data, c.Key, c.Song))
                    {
                        factor *= 1.10;
                    }
                }
                else
                {
                    double days = (now - when).TotalDays;
                    factor *= days > 30 ? 1.05 : days > 7 ? 0.95 : 0.85;
                }

                if (random != null)
                {
                    factor *= 0.8 + 0.4 * random.NextDouble();
                }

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

        private static void Add(Dictionary<string, Candidate> candidates, string key, IReadOnlyList<SongEntry> versions,
            Instrument instrument, double contribution, Func<string> reason)
        {
            if (contribution <= 0) return;

            if (!candidates.TryGetValue(key, out var c))
            {
                c = new Candidate { Key = key, Song = PickVersion(versions, instrument) };
                if (c.Song == null) return;
                candidates.Add(key, c);
            }

            c.Base += contribution;
            if (contribution > c.BestContribution)
            {
                c.BestContribution = contribution;
                c.Reason = reason();
            }
        }

        private static void AddFallback(Dictionary<string, Candidate> candidates, HashSet<string> excluded, Seed seed,
            double factor, Instrument instrument)
        {
            string seedName = seed.Song.Name.Original;

            if (SongContainer.Artists.TryGetValue(seed.Song.Artist, out var byArtist))
            {
                string reason = Localize.KeyFormat(KEY + "SameArtist", seedName);
                AddSongs(candidates, excluded, byArtist, instrument, seed.Weight * factor * SAME_ARTIST_SIMILARITY, reason);
            }

            if (seed.Song.Genre.Length > 0 && SongContainer.Genres.TryGetValue(seed.Song.Genre, out var byGenre))
            {
                string reason = Localize.KeyFormat(KEY + "SameGenre", seedName, seed.Song.Genre.Original);
                AddSongs(candidates, excluded, byGenre, instrument, seed.Weight * factor * SAME_GENRE_SIMILARITY, reason);
            }
        }

        private static void AddSongs(Dictionary<string, Candidate> candidates, HashSet<string> excluded,
            List<SongEntry> songs, Instrument instrument, double contribution, string reason)
        {
            foreach (var song in songs)
            {
                string key = LibrarySongKeys.KeyOf(song);
                if (excluded.Contains(key)) continue;
                Add(candidates, key, LibrarySongKeys.SongsFor(key), instrument, contribution, () => reason);
            }
        }

        /// <summary>One chart per song: not a duplicate if possible, and one with the person's instrument.</summary>
        private static SongEntry PickVersion(IReadOnlyList<SongEntry> versions, Instrument instrument)
        {
            bool allowDuplicates = SettingsManager.Settings.AllowDuplicateSongs.Value;
            SongEntry best = null;
            int bestRank = -1;
            foreach (var song in versions)
            {
                int rank = (HasPart(song, instrument) ? 2 : 0) + (!song.IsDuplicate ? 1 : 0);
                if (!allowDuplicates && song.IsDuplicate && versions.Count > 1) rank -= 4;
                if (rank > bestRank)
                {
                    best = song;
                    bestRank = rank;
                }
            }

            return best;
        }

        private static double InstrumentFactor(SongEntry song, Instrument instrument, Difficulty difficulty, double usualTier)
        {
            if (!TryGetPart(song, instrument, out var part))
            {
                return 0.2;
            }

            double factor = 1.0;
            bool isVocals = instrument is Instrument.Vocals or Instrument.Harmony;
            if (!isVocals && difficulty >= Difficulty.Beginner && difficulty <= Difficulty.ExpertPlus && !part[difficulty])
            {
                factor *= 0.75;
            }

            if (usualTier >= 0 && part.Intensity >= 0)
            {
                factor *= Math.Max(0.55, 1 - 0.12 * Math.Abs(part.Intensity - usualTier));
            }

            return factor;
        }

        private static double UsualTier(List<Seed> seeds, Instrument instrument)
        {
            double sum = 0;
            int n = 0;
            foreach (var seed in seeds)
            {
                if (TryGetPart(seed.Song, seed.Instrument, out var part) && part.Intensity >= 0 ||
                    TryGetPart(seed.Song, instrument, out part) && part.Intensity >= 0)
                {
                    sum += part.Intensity;
                    n++;
                }
            }

            return n > 0 ? sum / n : -1;
        }

        private static bool HasPart(SongEntry song, Instrument instrument)
        {
            return TryGetPart(song, instrument, out _);
        }

        private static bool TryGetPart(SongEntry song, Instrument instrument, out PartValues part)
        {
            try
            {
                part = song[instrument];
                return part.IsActive();
            }
            catch (NotImplementedException)
            {
                part = PartValues.Default;
                return false;
            }
        }

        private static void AddGenres(HashSet<string> genres, SimilarityData data, string key, SongEntry song)
        {
            if (data != null && data.Songs.TryGetValue(key, out var meta) && meta.Genres != null && meta.Genres.Count > 0)
            {
                foreach (var genre in meta.Genres.Keys) genres.Add(genre);
            }
            else if (song.Genre.Length > 0)
            {
                genres.Add(song.Genre.SortStr);
            }
        }

        private static bool SharesGenre(HashSet<string> seedGenres, SimilarityData data, string key, SongEntry song)
        {
            if (data != null && data.Songs.TryGetValue(key, out var meta) && meta.Genres != null && meta.Genres.Count > 0)
            {
                return meta.Genres.Keys.Any(seedGenres.Contains);
            }

            return song.Genre.Length > 0 && seedGenres.Contains(song.Genre.SortStr);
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
