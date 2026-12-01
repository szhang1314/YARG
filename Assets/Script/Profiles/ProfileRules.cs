using System;
using System.Collections.Generic;
using System.Linq;
using YARG.Song.Recommendations;

// Plain C# (no Unity types) so the rules can be compiled and tested outside the editor.
namespace YARG.Profiles
{
    /// <summary>The three onboarding tabs of the create-profile form.</summary>
    public enum SeedKind
    {
        Genre  = 0,
        Artist = 1,
        Song   = 2,
    }

    /// <summary>What Quickplay's Profile overlay shows for the picking profile.</summary>
    public enum ProfileView
    {
        /// <summary>Off: the stock library list; the profile only collects the picks.</summary>
        AllSongs = 0,
        /// <summary>The recommender's list for the profile, best first.</summary>
        Recommended = 1,
        /// <summary>Songs the profile picked or has a performance for, newest pick/play first.</summary>
        Played = 2,
        /// <summary>The library minus Played, in the current sort.</summary>
        NotPlayed = 3,
    }

    /// <summary>One onboarding answer: "Rock", "Queen", or a library song.</summary>
    public sealed class SeedEntry
    {
        public SeedKind Kind;

        /// <summary>As shown ("Queen", "Bohemian Rhapsody — Queen").</summary>
        public string Display;

        /// <summary>
        /// Normalised key: <see cref="SongKey.KeyText"/> of the genre or artist, <see cref="SongKey.Of"/> for a song.
        /// Duplicates are matched on this.
        /// </summary>
        public string Key;

        /// <summary>The chart's checksum for a song answer (null for genres and artists).</summary>
        public byte[] SongChecksum;
    }

    public enum SeedAddResult
    {
        Added,
        Empty,
        Duplicate,
        Full,
    }

    public enum ProfileFormError
    {
        None,
        NameMissing,
        NameTooLong,
        NameTaken,
        NoAnswers,
        TooManyAnswers,
        DuplicateAnswer,
    }

    /// <summary>
    /// Keys and validation for profiles and their onboarding answers. Used by the create form (UI) and again by
    /// <see cref="ProfileStore"/> before anything is written, so the limits hold in both places.
    /// </summary>
    public static class ProfileRules
    {
        /// <summary>Each tab that is filled holds 1 to 10 answers.</summary>
        public const int MIN_PER_TAB = 1;
        public const int MAX_PER_TAB = 10;
        public const int MAX_NAME_LENGTH = 32;

        public static readonly SeedKind[] Kinds = { SeedKind.Genre, SeedKind.Artist, SeedKind.Song };

        public static string GenreKey(string genre) => SongKey.KeyText(genre ?? string.Empty);
        public static string ArtistKey(string artist) => SongKey.KeyText(artist ?? string.Empty);
        public static string SongKeyOf(string artist, string name) => SongKey.Of(artist ?? string.Empty, name ?? string.Empty);

        public static string CleanName(string name) => (name ?? string.Empty).Trim();

        /// <summary>Profile names are unique ignoring case (and surrounding spaces).</summary>
        public static bool NamesEqual(string a, string b) =>
            string.Equals(CleanName(a), CleanName(b), StringComparison.OrdinalIgnoreCase);

        public static ProfileFormError ValidateName(string name, IEnumerable<string> otherNames)
        {
            string clean = CleanName(name);
            if (clean.Length == 0) return ProfileFormError.NameMissing;
            if (clean.Length > MAX_NAME_LENGTH) return ProfileFormError.NameTooLong;
            if (otherNames != null && otherNames.Any(n => NamesEqual(n, clean))) return ProfileFormError.NameTaken;
            return ProfileFormError.None;
        }

        /// <summary>
        /// At least one tab with an answer; no tab over <see cref="MAX_PER_TAB"/>; no repeated key within a tab.
        /// </summary>
        public static ProfileFormError ValidateSeeds(IEnumerable<SeedEntry> seeds)
        {
            var list = seeds?.ToList() ?? new List<SeedEntry>();
            if (list.Count < MIN_PER_TAB) return ProfileFormError.NoAnswers;

            foreach (var kind in Kinds)
            {
                var tab = list.Where(s => s.Kind == kind).ToList();
                if (tab.Count > MAX_PER_TAB) return ProfileFormError.TooManyAnswers;
                if (tab.Any(s => string.IsNullOrEmpty(s.Key))) return ProfileFormError.NoAnswers;
                if (tab.Select(s => s.Key).Distinct(StringComparer.Ordinal).Count() != tab.Count)
                {
                    return ProfileFormError.DuplicateAnswer;
                }
            }

            return ProfileFormError.None;
        }

        /// <summary>Name first, then answers: the first problem found.</summary>
        public static ProfileFormError Validate(string name, IEnumerable<string> otherNames, IEnumerable<SeedEntry> seeds)
        {
            var nameError = ValidateName(name, otherNames);
            return nameError != ProfileFormError.None ? nameError : ValidateSeeds(seeds);
        }
    }

    /// <summary>
    /// The create-profile form's answers: three tabs, each capped at <see cref="ProfileRules.MAX_PER_TAB"/>
    /// with no repeats (by normalised key). Only one tab needs an answer.
    /// </summary>
    public sealed class ProfileSeedForm
    {
        private readonly Dictionary<SeedKind, List<SeedEntry>> _tabs = new()
        {
            { SeedKind.Genre, new List<SeedEntry>() },
            { SeedKind.Artist, new List<SeedEntry>() },
            { SeedKind.Song, new List<SeedEntry>() },
        };

        public string Name = string.Empty;

        public IReadOnlyList<SeedEntry> Entries(SeedKind kind) => _tabs[kind];

        public int Count(SeedKind kind) => _tabs[kind].Count;

        public bool IsFull(SeedKind kind) => _tabs[kind].Count >= ProfileRules.MAX_PER_TAB;

        public bool Contains(SeedKind kind, string key) =>
            !string.IsNullOrEmpty(key) && _tabs[kind].Any(e => e.Key == key);

        public IEnumerable<SeedEntry> AllEntries => ProfileRules.Kinds.SelectMany(k => _tabs[k]);

        public bool HasAnyAnswer => _tabs.Values.Any(t => t.Count >= ProfileRules.MIN_PER_TAB);

        public SeedAddResult TryAdd(SeedKind kind, string display, string key, byte[] songChecksum = null)
        {
            if (string.IsNullOrWhiteSpace(display) || string.IsNullOrEmpty(key)) return SeedAddResult.Empty;
            if (Contains(kind, key)) return SeedAddResult.Duplicate;
            if (IsFull(kind)) return SeedAddResult.Full;

            _tabs[kind].Add(new SeedEntry
            {
                Kind = kind,
                Display = display.Trim(),
                Key = key,
                SongChecksum = songChecksum,
            });
            return SeedAddResult.Added;
        }

        public bool RemoveAt(SeedKind kind, int index)
        {
            var tab = _tabs[kind];
            if (index < 0 || index >= tab.Count) return false;
            tab.RemoveAt(index);
            return true;
        }

        public ProfileFormError Validate(IEnumerable<string> existingNames) =>
            ProfileRules.Validate(Name, existingNames, AllEntries);
    }

    /// <summary>
    /// How onboarding answers weigh against real picks in the recommender (see QOL_FORK.md).
    /// </summary>
    public static class TasteWeights
    {
        /// <summary>The newest distinct picked songs, newest first.</summary>
        public static readonly double[] PickWeights = { 1.0, 0.75, 0.56, 0.42, 0.32 };

        /// <summary>Answers fade linearly to nothing by this many real picks.</summary>
        public const int SEED_FADE_PICKS = 10;

        /// <summary>Weight one filled tab shares between its answers, before fading.</summary>
        public const double TAB_BUDGET = 1.5;

        public static double SeedFade(int pickCount) =>
            Math.Max(0.0, 1.0 - Math.Max(0, pickCount) / (double) SEED_FADE_PICKS);

        /// <summary>
        /// Weight of one answer: the tab's budget split evenly between its answers, times the fade.
        /// One genre alone weighs 1.5 (like 1.5 newest picks); ten genres weigh 0.15 each.
        /// </summary>
        public static double SeedEntryWeight(int pickCount, int answersInTab) =>
            answersInTab <= 0 ? 0.0 : SeedFade(pickCount) * TAB_BUDGET / answersInTab;
    }

    /// <summary>One player's result at the end of a song, as attribution sees it.</summary>
    public sealed class PlayerOutcome
    {
        /// <summary>The player's instrument connection (stock YARG profile id).</summary>
        public Guid ConnectionId;

        /// <summary>The profile assigned to this player slot ("Who's playing?"), if any.</summary>
        public Guid? ProfileId;

        public bool IsBot;
        public bool IsReplay;
        public bool SittingOut;
        public int  NotesHit;
        public int  NotesMissed;
    }

    /// <summary>Who gets credit for what: a pick goes to the picking profile, performance to each player.</summary>
    public static class AttributionRules
    {
        /// <summary>
        /// A pick is recorded when a song was started from Quickplay (armed by the library) while a picking
        /// profile was active. Practice and replays never count as picks.
        /// </summary>
        public static bool ShouldRecordPick(bool armedFromQuickplay, Guid? pickingProfile, bool isPractice,
            bool hasReplay) =>
            armedFromQuickplay && pickingProfile.HasValue && !isPractice && !hasReplay;

        /// <summary>One performance row per real player that has a profile, for a finished non-practice song.</summary>
        public static bool ShouldRecordPerformance(bool isPractice, bool watchingReplay, PlayerOutcome player) =>
            !isPractice && !watchingReplay && player != null && player.ProfileId.HasValue &&
            !player.IsBot && !player.IsReplay && !player.SittingOut;

        public static List<PlayerOutcome> PerformanceCredits(bool isPractice, bool watchingReplay,
            IEnumerable<PlayerOutcome> players) =>
            players.Where(p => ShouldRecordPerformance(isPractice, watchingReplay, p)).ToList();

        /// <summary>NotesHit / (NotesHit + NotesMissed), 0 when there were no notes.</summary>
        public static float Percent(int notesHit, int notesMissed)
        {
            int total = notesHit + notesMissed;
            return total <= 0 ? 0f : (float) notesHit / total;
        }

        /// <summary>
        /// A practice attempt is logged for a player with a profile when the loop completed, or when it was cut
        /// short (restart, new section, quit) after at least one note was hit.
        /// </summary>
        public static bool ShouldLogPracticeAttempt(PlayerOutcome player, bool completed) =>
            player != null && player.ProfileId.HasValue && !player.IsBot && !player.IsReplay && !player.SittingOut &&
            player.NotesHit + player.NotesMissed > 0 && (completed || player.NotesHit > 0);
    }
}
