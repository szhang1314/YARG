// Checks of the fork's plain C# rules, outside Unity (there is no EditMode test assembly):
//   - the Recommended sort of the music library: the ranking from the last N songs played, the list of 30 that
//     grows by 30, what it says without history (Assets/Script/Song/Recommendations/RecommendedRanking.cs);
//   - the song key the score history and similarity.json are matched by (SongKey.cs);
//   - the practice log's rules (Assets/Script/Practice/PracticeRules.cs).
//
//   dotnet run --project tools/recommended-tests
//
// With real data it also prints what the game would recommend (give it COPIES, never the game's own files):
//
//   python tools/recommended-tests/export_plays.py <copy of scores.db> plays.json
//   dotnet run --project tools/recommended-tests -- --plays plays.json --similarity <copy of similarity.json>
//       [--picks <the same export of a copy of profiles.db>] [--songs <song folder>] [--seeds 5] [--pages 2]
//
// There the library is every song similarity.json knows. A chart's own genre (the tie "same genre") is read from
// song.ini where --songs is given and the chart is a folder; the game knows it for every chart.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using YARG.Practice;
using YARG.Song.Recommendations;

internal sealed class TestLibrary : ISongLibrary
{
    public readonly Dictionary<string, LibrarySong> Songs = new Dictionary<string, LibrarySong>(StringComparer.Ordinal);

    public LibrarySong Add(string artist, string name, string genre = "")
    {
        var song = new LibrarySong
        {
            Key = SongKey.Of(artist, name),
            Artist = SongKey.KeyText(artist),
            Genre = SongKey.KeyText(genre),
            Name = name,
            GenreName = genre,
        };
        Songs[song.Key] = song;
        return song;
    }

    public bool TryGet(string key, out LibrarySong song) => Songs.TryGetValue(key, out song);

    public IEnumerable<LibrarySong> ByArtist(string artist) => Songs.Values.Where(s => s.Artist == artist);

    public IEnumerable<LibrarySong> ByGenre(string genre) => Songs.Values.Where(s => s.Genre == genre);
}

/// <summary>A small similarity.json, written to a file and read back by the game's own loader.</summary>
internal sealed class TestData
{
    private readonly JObject _songs = new JObject();
    private readonly JObject _similar = new JObject();

    public TestData Song(LibrarySong song, params string[] tags)
    {
        var genres = new JObject();
        foreach (var tag in tags) genres[tag] = 1.0;
        _songs[song.Key] = new JObject { ["artist"] = song.Artist, ["name"] = song.Name, ["genres"] = genres };
        if (_similar[song.Key] == null) _similar[song.Key] = new JArray();
        return this;
    }

    public TestData Similar(LibrarySong from, LibrarySong to, double score, bool sameArtist = false,
        double artistSimilarity = 0, params string[] shared)
    {
        if (_songs[from.Key] == null) Song(from);
        var reasons = new JObject { ["same_artist"] = sameArtist, ["artist_similarity"] = artistSimilarity };
        if (shared.Length > 0) reasons["shared_genres"] = new JArray(shared);
        ((JArray) _similar[from.Key]).Add(new JObject { ["key"] = to.Key, ["score"] = score, ["reasons"] = reasons });
        return this;
    }

    /// <summary>A neighbour without the "reasons" object.</summary>
    public TestData SimilarBare(LibrarySong from, LibrarySong to, double score)
    {
        if (_songs[from.Key] == null) Song(from);
        ((JArray) _similar[from.Key]).Add(new JObject { ["key"] = to.Key, ["score"] = score });
        return this;
    }

    public SimilarityData Build()
    {
        var root = new JObject { ["version"] = 1, ["songs"] = _songs, ["song_similarity"] = _similar };
        string path = Path.Combine(Path.GetTempPath(), "yarg-recommended-tests-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(path, root.ToString());
        try
        {
            return SimilarityData.Load(path);
        }
        finally
        {
            File.Delete(path);
        }
    }
}

internal static class Program
{
    private static int _pass, _fail;

    private static readonly DateTime Now = new DateTime(2027, 1, 1, 12, 0, 0);

    private static void Check(bool ok, string what)
    {
        if (ok)
        {
            _pass++;
        }
        else
        {
            _fail++;
            Console.WriteLine("FAIL: " + what);
        }
    }

    private static bool Near(double a, double b) => Math.Abs(a - b) < 1e-6;

    /// <summary>Plays newest first: the first is a minute old, each next one five minutes older.</summary>
    private static List<PlayedSong> Plays(params LibrarySong[] songs) =>
        songs.Select((s, i) => new PlayedSong(s.Key, Now.AddMinutes(-1 - 5 * i))).ToList();

    private static string Keys(IEnumerable<RankedSong> songs) => string.Join(" ", songs.Select(s => s.Song.Name));

    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;

        SongKeyChecks();
        PagingChecks();
        DealChecks();
        HistoryChecks();
        RankingChecks();
        PracticeChecks();

        var options = Options(args);
        if (options.ContainsKey("plays") && options.ContainsKey("similarity"))
        {
            RealData(options);
        }

        Console.WriteLine($"{_pass} passed, {_fail} failed");
        return _fail == 0 ? 0 : 1;
    }

    private static Dictionary<string, string> Options(string[] args)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i + 1 < args.Length; i += 2)
        {
            if (args[i].StartsWith("--")) options[args[i].Substring(2)] = args[i + 1];
        }

        return options;
    }

    #region Song key

    private static void SongKeyChecks()
    {
        Check(SongKey.Of("Joywave", "Tongues (v/g/d/b/k) (15:31 12/30)") == "joywave|tongues",
            "the title tag of a generated chart is not part of the key");
        Check(SongKey.Of("Minami", "Monologue (v/g/d/b) (08:47 12/25)") == SongKey.Of("Minami", "Monologue (v/g/d/b) (15:33 12/30)"),
            "a chart made again keeps its key");
        Check(SongKey.Of("Eve", "As You Like It 08:19 12/22") == "eve|as you like it", "the older tag (time only)");
        Check(SongKey.Of("Beyoncé", "Halo") == "beyonce|halo", "accents fold");
        Check(SongKey.Of("Simon & Garfunkel", "Mrs. Robinson") == "simon and garfunkel|mrs robinson", "& and punctuation");
        Check(SongKey.Of("Taylor Swift", "I Knew You Were Trouble.") == "taylor swift|i knew you were trouble", "trailing dot");
        Check(SongKey.StripTimestampTag("Tongues (v/g/d/b/k) (15:31 12/30)") == "Tongues", "the tag is stripped for display");
        Check(SongKey.StripTimestampTag("Song (Live)") == "Song (Live)", "other brackets stay");
    }

    #endregion

    #region The list of 30 that grows by 30

    private static void PagingChecks()
    {
        Check(RecommendedPaging.PAGE_SIZE == 30, "a page is 30 songs");
        Check(RecommendedPaging.Shown(1, 100) == 30, "the list begins with 30");
        Check(RecommendedPaging.Shown(2, 100) == 60 && RecommendedPaging.Shown(3, 100) == 90, "30 more each time");
        Check(RecommendedPaging.Shown(4, 100) == 100 && RecommendedPaging.Shown(9, 100) == 100,
            "never more than the ranking holds");
        Check(RecommendedPaging.Shown(1, 12) == 12 && RecommendedPaging.Shown(1, 0) == 0, "a short ranking");
        Check(RecommendedPaging.Shown(0, 100) == 30 && RecommendedPaging.Shown(-5, 100) == 30, "at least one page");
        Check(RecommendedPaging.Shown(int.MaxValue, 100) == 100, "no overflow");

        Check(RecommendedPaging.HasMore(1, 31), "31 songs: more to show after the first 30");
        Check(!RecommendedPaging.HasMore(1, 30), "exactly 30 songs: the button is not there");
        Check(!RecommendedPaging.HasMore(2, 31) && !RecommendedPaging.HasMore(1, 0), "nothing more");

        Check(RecommendedPaging.NextStep(1, 100) == 30, "the next step is 30");
        Check(RecommendedPaging.NextStep(3, 100) == 10 && RecommendedPaging.NextStep(1, 31) == 1, "or what is left");
        Check(RecommendedPaging.NextStep(4, 100) == 0, "and nothing at the end");

        // 95 songs: 30, 60, 90, 95, then the button is gone: three presses
        int pages = 1, presses = 0;
        var shown = new List<int> { RecommendedPaging.Shown(pages, 95) };
        while (RecommendedPaging.HasMore(pages, 95))
        {
            pages++;
            presses++;
            shown.Add(RecommendedPaging.Shown(pages, 95));
        }

        Check(presses == 3 && shown.SequenceEqual(new[] { 30, 60, 90, 95 }), "30, 60, 90, 95, then the ranking is out");
    }

    #endregion

    #region A few per artist in every page

    private static void DealChecks()
    {
        // Ranked: ten songs of artist A, then forty songs of forty other artists
        var ranked = new List<(string Name, string Artist)>();
        for (int i = 1; i <= 10; i++) ranked.Add(("A" + i, "a"));
        for (int i = 1; i <= 40; i++) ranked.Add(("o" + i, "other " + i));

        var dealt = RecommendedRanking.Deal(ranked, s => s.Artist);
        var names = dealt.Select(s => s.Name).ToList();

        Check(dealt.Count == 50 && dealt.Distinct().Count() == 50, "nothing is dropped, nothing comes twice");
        Check(names.Take(2).SequenceEqual(new[] { "A1", "A2" }) && names[2] == "o1" && names[29] == "o28",
            "the first 30: two of artist A, then the others");
        Check(names.Take(30).Count(n => n.StartsWith("A")) == 2, "at most 2 songs per artist in the first 30");
        Check(names.Skip(30).Take(2).SequenceEqual(new[] { "A3", "A4" }), "songs held back lead the next 30");
        Check(names.Skip(32).Take(12).SequenceEqual(Enumerable.Range(29, 12).Select(i => "o" + i)),
            "then the others in their order");
        Check(names.Skip(44).SequenceEqual(new[] { "A5", "A6", "A7", "A8", "A9", "A10" }),
            "a page that cannot be filled under the limit takes the held back songs, best first");

        // Showing more pages never changes a page that was shown: the first 30 of a longer ranking are the same
        var longer = new List<(string Name, string Artist)>(ranked);
        for (int i = 41; i <= 90; i++) longer.Add(("o" + i, "other " + i));
        var dealtLonger = RecommendedRanking.Deal(longer, s => s.Artist);
        Check(dealtLonger.Take(30).SequenceEqual(dealt.Take(30)), "the first page does not depend on what follows");

        // One artist only (a search or filters that leave one artist): the ranking's own order
        var one = Enumerable.Range(1, 70).Select(i => (Name: "s" + i, Artist: "solo")).ToList();
        Check(RecommendedRanking.Deal(one, s => s.Artist).SequenceEqual(one), "one artist: the order of the ranking");

        Check(RecommendedRanking.Deal(new List<(string, string)>(), s => s.Item2).Count == 0, "an empty ranking");
        Check(RecommendedRanking.Deal(new[] { "x", "y", "z" }, s => (string) null).SequenceEqual(new[] { "x", "y", "z" }),
            "no artist at all");

        // Any ranking: the same songs come out, and a full page holds at most 2 per artist while enough artists are left
        var random = new Random(12345);
        bool same = true, capped = true;
        for (int round = 0; round < 200; round++)
        {
            int count = random.Next(0, 200), artists = random.Next(1, 60);
            var list = Enumerable.Range(0, count).Select(i => (Name: "n" + i, Artist: "artist " + random.Next(artists))).ToList();
            var result = RecommendedRanking.Deal(list, s => s.Artist);
            same &= result.Count == list.Count && result.OrderBy(s => s.Name).SequenceEqual(list.OrderBy(s => s.Name));

            for (int page = 0; page * 30 < result.Count; page++)
            {
                var rest = result.Skip(page * 30).ToList();
                var thisPage = rest.Take(30).ToList();
                // Could the songs left have filled this page with 2 per artist?
                int possible = rest.GroupBy(s => s.Artist).Sum(g => Math.Min(2, g.Count()));
                if (possible >= thisPage.Count)
                {
                    capped &= thisPage.GroupBy(s => s.Artist).All(g => g.Count() <= 2);
                }
            }
        }

        Check(same, "200 random rankings: the same songs come out");
        Check(capped, "200 random rankings: 2 per artist in every page that can be filled that way");
    }

    #endregion

    #region What counts as played

    private static void HistoryChecks()
    {
        PlayedSong At(string key, double hours) => new PlayedSong(key, Now.AddHours(-hours));
        string Keys(IReadOnlyList<PlayedSong> scores, IReadOnlyList<PlayedSong> picks) =>
            string.Join(" ", PlayedHistory.Join(scores, picks).Select(p => p.Key));
        var none = new PlayedSong[0];

        var scores = new[] { At("played", 1), At("first", 10) };
        Check(Keys(scores, new[] { At("old", 20), At("older", 30) }) == "played first old older",
            "picks from before the first score record count, newest first after the records");
        Check(Keys(scores, new[] { At("left", 0.5), At("left too", 5) }) == "played first",
            "a pick since then without a record was started and left");

        var again = PlayedHistory.Join(scores, new[] { At("played", 0.5), At("played", 1.1) });
        Check(again.Count == 2 && again[0].Date == Now.AddHours(-1),
            "a pick of a song with a record adds nothing: the song counts once, by the date it was played to the end");
        Check(Keys(scores, new[] { At("played", 40) }) == "played first played", "an old pick of a song played since");
        Check(Keys(scores, new[] { At("same moment", 10) }) == "played first", "the time of the first record is covered");
        Check(Keys(none, new[] { At("a", 1), At("b", 2) }) == "a b", "no score record at all: every pick counts");
        Check(Keys(scores, none) == "played first" && Keys(none, none) == "", "no picks");
    }

    #endregion

    #region The ranking

    private static void RankingChecks()
    {
        NoHistoryChecks();
        SeedChecks();
        ScoreChecks();
        FreshnessChecks();
        TailChecks();
        NoDataChecks();
        FilterChecks();
        ReasonChecks();
        ArtistLimitChecks();
    }

    private static void NoHistoryChecks()
    {
        var library = new TestLibrary();
        var a = library.Add("a", "A");
        var b = library.Add("b", "B");
        var data = new TestData().Similar(a, b, 0.9).Build();

        var none = RecommendedRanking.Rank(new List<PlayedSong>(), 5, data, library, null, Now);
        Check(none.State == RankingState.NoHistory && none.Songs.Count == 0, "nothing played yet: no list, and it says so");
        Check(RecommendedRanking.Rank(null, 5, data, library, null, Now).State == RankingState.NoHistory, "no history at all");

        var gone = new List<PlayedSong> { new PlayedSong("x|not in the library", Now), new PlayedSong("", Now) };
        var noSeeds = RecommendedRanking.Rank(gone, 5, data, library, null, Now);
        Check(noSeeds.State == RankingState.NoSeeds && noSeeds.Songs.Count == 0,
            "songs were played, but none is in the library: it says that");

        var lonely = new TestLibrary();
        var only = lonely.Add("only", "Only");
        var nothing = RecommendedRanking.Rank(Plays(only), 5, null, lonely, null, Now);
        Check(nothing.State == RankingState.Nothing && nothing.Seeds.Count == 1, "a song nothing is tied to: nothing to recommend");
    }

    private static void SeedChecks()
    {
        var library = new TestLibrary();
        var songs = Enumerable.Range(1, 30).Select(i => library.Add("artist " + i, "S" + i)).ToList();
        var target = library.Add("target", "T");
        var data = new TestData();
        foreach (var song in songs) data.Similar(song, target, 0.5);
        var built = data.Build();

        var ranking = RecommendedRanking.Rank(Plays(songs.ToArray()), 5, built, library, null, Now);
        Check(ranking.Seeds.Select(s => s.Name).SequenceEqual(new[] { "S1", "S2", "S3", "S4", "S5" }),
            "the seeds are the last 5 songs played, newest first");

        Check(Enumerable.Range(0, 5).All(i => Near(RecommendedRanking.SeedWeight(i, 5), 1 - 0.1 * i)),
            "N = 5: the weights are 1, 0.9, 0.8, 0.7, 0.6");
        Check(Near(RecommendedRanking.SeedWeight(0, 20), 1) && Near(RecommendedRanking.SeedWeight(19, 20), 0.525) &&
            Near(RecommendedRanking.SeedWeight(0, 1), 1), "N = 20: the twentieth song still weighs over a half");

        // T is tied to every seed with 0.5: the sum of the weights, times "never played"
        double expected = (1 + 0.9 + 0.8 + 0.7 + 0.6) * 0.5 * 1.15;
        Check(ranking.Songs.Count == 1 && Near(ranking.Songs[0].Score, expected), "a song tied to all 5 seeds adds them up");

        Check(RecommendedRanking.Rank(Plays(songs.ToArray()), 1, built, library, null, Now).Seeds.Count == 1, "N = 1: the last song only");
        Check(RecommendedRanking.Rank(Plays(songs.ToArray()), 3, built, library, null, Now).Seeds.Count == 3, "N = 3");
        Check(RecommendedRanking.Rank(Plays(songs.ToArray()), 0, built, library, null, Now).Seeds.Count == 1, "N below 1 counts as 1");
        Check(RecommendedRanking.Rank(Plays(songs.ToArray()), 99, built, library, null, Now).Seeds.Count == 20, "N above 20 counts as 20");
        Check(RecommendedRanking.ClampSeeds(5) == 5 && RecommendedRanking.DEFAULT_SEEDS == 5, "N is 5 to begin with");

        // A song played twice is one seed; a played song that left the library is passed over
        var twice = Plays(songs[0], songs[0], songs[1], songs[0], songs[2]);
        Check(RecommendedRanking.Rank(twice, 3, built, library, null, Now).Seeds.Select(s => s.Name).SequenceEqual(new[] { "S1", "S2", "S3" }),
            "a song played twice is one seed");

        var withGone = new List<PlayedSong> { new PlayedSong("gone|song", Now) };
        withGone.AddRange(Plays(songs[0], songs[1]));
        var passed = RecommendedRanking.Rank(withGone, 2, built, library, null, Now);
        Check(passed.Seeds.Select(s => s.Name).SequenceEqual(new[] { "S1", "S2" }), "a played song that is not in the library is passed over");
    }

    private static void ScoreChecks()
    {
        var library = new TestLibrary();
        var s1 = library.Add("s1", "S1");
        var s2 = library.Add("s2", "S2");
        var s3 = library.Add("s3", "S3");
        var x1 = library.Add("x1", "X1");
        var x2 = library.Add("x2", "X2");
        var x3 = library.Add("x3", "X3");
        var x4 = library.Add("x4", "X4");
        var data = new TestData()
            .Similar(s1, x1, 0.9).Similar(s1, x2, 0.5).Similar(s1, s2, 0.8)
            .Similar(s2, x1, 0.4).Similar(s2, x3, 0.7)
            .Similar(s3, x4, 1.0)
            .Build();
        var plays = Plays(s1, s2, s3);

        // N = 2: S1 (1) and S2 (0.75). X1 = 0.9 + 0.75 × 0.4 = 1.2; X3 = 0.75 × 0.7 (N = 2: weights 1, 0.75); X2 = 0.5; all × 1.15
        var two = RecommendedRanking.Rank(plays, 2, data, library, null, Now);
        Check(two.State == RankingState.Ok && Keys(two.Songs) == "X1 X3 X2", "best first: " + Keys(two.Songs));
        Check(Near(two.Songs[0].Score, 1.2 * 1.15) && Near(two.Songs[1].Score, 0.525 * 1.15) && Near(two.Songs[2].Score, 0.5 * 1.15),
            "score = Σ weight × similarity × never played (1.15)");
        Check(two.Songs.All(s => s.Song != s1 && s.Song != s2), "the seeds are not recommended");
        Check(two.Songs.All(s => s.Song != s3 && s.Song != x4), "S3 is not a seed with N = 2, and was played just now: it is left out");

        // N = 3: weights 1, 5/6, 2/3; X4 = 2/3 × 1.0
        var three = RecommendedRanking.Rank(plays, 3, data, library, null, Now);
        Check(Keys(three.Songs) == "X1 X4 X3 X2" && Near(three.Songs[1].Score, 2 / 3.0 * 1.15), "N = 3 brings the third song's ties: " + Keys(three.Songs));

        // The same inputs give the same list, and equal scores go by key
        var tieLibrary = new TestLibrary();
        var seed = tieLibrary.Add("seed", "Seed");
        var tb = tieLibrary.Add("b", "B");
        var ta = tieLibrary.Add("a", "A");
        var tieData = new TestData().Similar(seed, tb, 0.5).Similar(seed, ta, 0.5).Build();
        var tied = RecommendedRanking.Rank(Plays(seed), 5, tieData, tieLibrary, null, Now);
        Check(Keys(tied.Songs) == "A B", "equal scores: by key, so the list is the same every time");
    }

    private static void FreshnessChecks()
    {
        Check(Near(RecommendedRanking.Freshness(null, Now), 1.15), "never played 1.15");
        Check(Near(RecommendedRanking.Freshness(Now.AddDays(-31), Now), 1.05), "over 30 days ago 1.05");
        Check(Near(RecommendedRanking.Freshness(Now.AddDays(-8), Now), 0.95), "over 7 days ago 0.95");
        Check(Near(RecommendedRanking.Freshness(Now.AddDays(-2), Now), 0.85), "this week 0.85");

        var library = new TestLibrary();
        var s1 = library.Add("s1", "S1");
        var old = library.Add("old", "Old");
        var week = library.Add("week", "Week");
        var recent = library.Add("recent", "Recent");
        var justNow = library.Add("justnow", "JustNow");
        var tagged = library.Add("tagged", "Tagged");
        var plain = library.Add("plain", "Plain");
        var data = new TestData()
            .Song(s1, "pop", "rock").Song(tagged, "Pop").Song(plain, "jazz")
            .Similar(s1, old, 0.5).Similar(s1, week, 0.5).Similar(s1, recent, 0.5).Similar(s1, justNow, 0.5)
            .Similar(s1, tagged, 0.5).Similar(s1, plain, 0.5)
            .Build();

        // S1 now, "JustNow" second, 14 plays of songs that are gone, then the older plays
        var plays = new List<PlayedSong> { new PlayedSong(s1.Key, Now.AddMinutes(-1)), new PlayedSong(justNow.Key, Now.AddMinutes(-5)) };
        for (int i = 0; i < 14; i++) plays.Add(new PlayedSong("gone|" + i, Now.AddHours(-1 - i)));
        plays.Add(new PlayedSong(recent.Key, Now.AddDays(-2)));
        plays.Add(new PlayedSong(week.Key, Now.AddDays(-10)));
        plays.Add(new PlayedSong(old.Key, Now.AddDays(-40)));
        plays.Add(new PlayedSong(old.Key, Now.AddDays(-400)));

        var ranking = RecommendedRanking.Rank(plays, 1, data, library, null, Now);
        double Score(LibrarySong song) => ranking.Songs.Single(s => s.Song == song).Score;

        Check(ranking.Songs.All(s => s.Song != justNow), "one of the last 15 plays is not recommended again right away");
        Check(Near(Score(recent), 0.5 * 0.85) && Near(Score(week), 0.5 * 0.95) && Near(Score(old), 0.5 * 1.05),
            "a song played before counts by when it was played last");
        Check(Near(Score(tagged), 0.5 * 1.15 * 1.10), "never played and sharing a genre with a seed: 1.15 × 1.10");
        Check(Near(Score(plain), 0.5 * 1.15), "never played, no shared genre: 1.15");
        Check(Keys(ranking.Songs) == "Tagged Plain Old Week Recent", "fresh songs first: " + Keys(ranking.Songs));
    }

    private static void TailChecks()
    {
        var library = new TestLibrary();
        var s1 = library.Add("band", "S1", "Rock");
        var weak = library.Add("weak", "Weak");
        var sameBoth = library.Add("band", "Both", "Rock");
        var sameArtist = library.Add("band", "Artist", "Pop");
        var sameGenre = library.Add("others", "Genre", "Rock");
        library.Add("nobody", "Unrelated", "Jazz");
        var data = new TestData().Similar(s1, weak, 0.05).Build();

        var ranking = RecommendedRanking.Rank(Plays(s1), 5, data, library, null, Now);
        Check(Keys(ranking.Songs) == "Weak Both Artist Genre", "what the data calls similar first, then same artist and same genre: " + Keys(ranking.Songs));
        Check(!ranking.Songs[0].Tail && ranking.Songs.Skip(1).All(s => s.Tail), "the rest is the tail");
        Check(Near(ranking.Songs[1].Score, (0.275 + 0.175) * 1.15 * 1.10) && Near(ranking.Songs[2].Score, 0.275 * 1.15) &&
            Near(ranking.Songs[3].Score, 0.175 * 1.15 * 1.10), "tail: same artist 0.275, same genre 0.175, added up (a shared genre also gets its bonus)");
        Check(ranking.Songs[1].Score > ranking.Songs[0].Score, "a tail song never passes a similar one, whatever its score");
        Check(ranking.Songs[2].Reason == RecommendReason.SameArtist && ranking.Songs[2].Because == s1, "reason: same artist");
        Check(ranking.Songs[3].Reason == RecommendReason.SameGenre && ranking.Songs[3].Detail == "Rock", "reason: same genre, with its name");

        // A seed the data does not know gives all it has, at full weight, with the similar songs of the others
        var unknown = library.Add("solo", "Unknown", "Jazz");
        var jazz = library.Songs[SongKey.Of("nobody", "Unrelated")];
        var soloOther = library.Add("solo", "Other", "Folk");
        var mixed = RecommendedRanking.Rank(Plays(unknown, s1), 5, data, library, null, Now);
        var other = mixed.Songs.Single(s => s.Song == soloOther);
        var unrelated = mixed.Songs.Single(s => s.Song == jazz);
        Check(!other.Tail && Near(other.Score, 0.55 * 1.15), "unknown seed: same artist 0.55, not in the tail");
        Check(!unrelated.Tail && Near(unrelated.Score, 0.35 * 1.15 * 1.10), "unknown seed: same genre 0.35, not in the tail");
        Check(mixed.Songs.TakeWhile(s => !s.Tail).Count() == 3 && mixed.Songs.SkipWhile(s => !s.Tail).All(s => s.Tail),
            "the tail follows everything else");
    }

    private static void NoDataChecks()
    {
        var library = new TestLibrary();
        var s1 = library.Add("band", "S1", "Rock");
        var sameArtist = library.Add("band", "Artist", "Pop");
        var sameGenre = library.Add("others", "Genre", "Rock");
        library.Add("nobody", "Unrelated", "Jazz");
        var noGenre = library.Add("x", "NoGenre");
        var noGenre2 = library.Add("y", "NoGenre2");

        var ranking = RecommendedRanking.Rank(Plays(s1), 5, null, library, null, Now);
        Check(ranking.State == RankingState.Ok && Keys(ranking.Songs) == "Artist Genre",
            "no similarity data: same artist and same genre still make a list: " + Keys(ranking.Songs));
        Check(ranking.Songs.All(s => !s.Tail) && Near(ranking.Songs[0].Score, 0.55 * 1.15) && Near(ranking.Songs[1].Score, 0.35 * 1.15 * 1.10),
            "at full weight (same genre also gets the genre bonus)");

        var none = RecommendedRanking.Rank(Plays(noGenre), 5, null, library, null, Now);
        Check(none.State == RankingState.Nothing, "a chart without a genre ties nothing by genre (not to other charts without one)");
        Check(none.Songs.All(s => s.Song != noGenre2), "no genre is not a genre");
    }

    private static void FilterChecks()
    {
        var library = new TestLibrary();
        var s1 = library.Add("s1", "S1");
        var x1 = library.Add("x1", "X1");
        var x2 = library.Add("x2", "X2");
        var data = new TestData().Similar(s1, x1, 0.9).Similar(s1, x2, 0.5).Build();

        var filtered = RecommendedRanking.Rank(Plays(s1), 5, data, library, song => song != x1, Now);
        Check(Keys(filtered.Songs) == "X2", "only songs that pass the filters are ranked");

        var nothing = RecommendedRanking.Rank(Plays(s1), 5, data, library, song => false, Now);
        Check(nothing.State == RankingState.Nothing && nothing.Seeds.Count == 1, "filters that leave nothing: it says so");

        // A neighbour the library does not have is passed over
        var ghost = new LibrarySong { Key = "ghost|song", Artist = "ghost", Genre = "", Name = "Ghost" };
        var withGhost = new TestData().Similar(s1, ghost, 0.99).Similar(s1, x2, 0.5).Build();
        Check(Keys(RecommendedRanking.Rank(Plays(s1), 5, withGhost, library, null, Now).Songs) == "X2", "a similar song that is not in the library");
    }

    private static void ReasonChecks()
    {
        var library = new TestLibrary();
        var s1 = library.Add("s1", "S1");
        var s2 = library.Add("s2", "S2");
        var shared = library.Add("a", "Shared");
        var artist = library.Add("b", "Artist");
        var same = library.Add("c", "Same");
        var plain = library.Add("d", "Plain");
        var bare = library.Add("e", "Bare");
        var data = new TestData()
            .Similar(s1, shared, 0.9, false, 0.4, "pop", "funk", "soul", "disco")
            .Similar(s1, artist, 0.8, false, 0.7)
            .Similar(s1, same, 0.7, true, 0, "rock")
            .Similar(s1, plain, 0.6)
            .SimilarBare(s1, bare, 0.5)
            .Similar(s2, shared, 0.3, false, 0, "metal")
            .Build();

        var ranking = RecommendedRanking.Rank(Plays(s1, s2), 5, data, library, null, Now);
        RankedSong Of(LibrarySong song) => ranking.Songs.Single(s => s.Song == song);

        Check(Of(shared).Reason == RecommendReason.SimilarShared && Of(shared).Detail == "pop, funk, soul",
            "shared genres: the first three");
        Check(Of(shared).Because == s1, "the reason names the song with the strongest single tie");
        Check(Of(artist).Reason == RecommendReason.SimilarArtist, "a similar artist");
        Check(Of(same).Reason == RecommendReason.SameArtist, "the same artist goes before shared genres");
        Check(Of(plain).Reason == RecommendReason.SimilarTo && Of(bare).Reason == RecommendReason.SimilarTo, "plainly similar");
    }

    private static void ArtistLimitChecks()
    {
        var library = new TestLibrary();
        var seed = library.Add("seed", "Seed");
        var data = new TestData();
        for (int i = 1; i <= 5; i++) data.Similar(seed, library.Add("queen", "Q" + i), 0.99 - i * 0.01);
        for (int i = 1; i <= 40; i++) data.Similar(seed, library.Add("artist " + i, "o" + i), 0.8 - i * 0.01);

        var ranking = RecommendedRanking.Rank(Plays(seed), 5, data.Build(), library, null, Now);
        var names = ranking.Songs.Select(s => s.Song.Name).ToList();
        Check(ranking.Songs.Count == 45, "all 45 similar songs are in the ranking");
        Check(names.Take(3).SequenceEqual(new[] { "Q1", "Q2", "o1" }), "the first 30 hold two songs of the artist");
        Check(names.Take(30).Count(n => n.StartsWith("Q")) == 2 && names[30] == "Q3" && names[31] == "Q4",
            "the third and fourth lead the next 30");
        Check(names.Last() == "Q5", "and the fifth ends the list: it is not lost");
        Check(RecommendedPaging.Shown(1, ranking.Songs.Count) == 30 && RecommendedPaging.Shown(2, ranking.Songs.Count) == 45 &&
            !RecommendedPaging.HasMore(2, ranking.Songs.Count), "30 shown, then all 45, then the button is gone");
    }

    #endregion

    #region The practice log

    private static void PracticeChecks()
    {
        Check(PracticeRules.ShouldLogAttempt(false, false, false, 10, 2, true), "a completed loop is logged");
        Check(PracticeRules.ShouldLogAttempt(false, false, false, 1, 5, false), "cut short with a note hit: logged");
        Check(!PracticeRules.ShouldLogAttempt(false, false, false, 0, 5, false), "cut short without a hit: not logged");
        Check(PracticeRules.ShouldLogAttempt(false, false, false, 0, 5, true), "completed with no hit: logged");
        Check(!PracticeRules.ShouldLogAttempt(false, false, false, 0, 0, true), "no notes: nothing logged (no second row after a reset)");
        Check(!PracticeRules.ShouldLogAttempt(true, false, false, 10, 2, true), "a bot is not logged");
        Check(!PracticeRules.ShouldLogAttempt(false, true, false, 10, 2, true), "a replay is not logged");
        Check(!PracticeRules.ShouldLogAttempt(false, false, true, 10, 2, true), "a player sitting out is not logged");

        Check(Math.Abs(PracticeRules.Percent(3, 1) - 0.75f) < 1e-6 && PracticeRules.Percent(0, 0) == 0, "hit %");
        Check(PracticeRules.PercentText(0.784f) == "78%" && PracticeRules.PercentText(1f) == "100%" && PracticeRules.PercentText(0f) == "0%",
            "hit % as text");

        var average = PracticeRules.RollingAverage(new[] { 0.2f, 0.4f, 0.6f, 0.8f, 1.0f, 0.0f }, 5);
        Check(average.Count == 6 && Math.Abs(average[0] - 0.2f) < 1e-6 && Math.Abs(average[1] - 0.3f) < 1e-6 &&
            Math.Abs(average[4] - 0.6f) < 1e-6 && Math.Abs(average[5] - 0.56f) < 1e-6, "the rolling average of the last 5");
        Check(PracticeRules.RollingAverage(new float[0], 5).Count == 0, "no tries, no average");
    }

    #endregion

    #region Real data

    /// <summary>What the game would list for a real score history and similarity file (copies of them).</summary>
    private static void RealData(Dictionary<string, string> options)
    {
        var data = SimilarityData.Load(options["similarity"]);
        options.TryGetValue("songs", out var songFolder);

        // The library: every song of similarity.json; the chart's own genre from song.ini where it is a folder
        var library = new TestLibrary();
        int withGenre = 0;
        foreach (var pair in data.Songs)
        {
            var meta = pair.Value;
            string genre = OwnGenre(songFolder, meta.Paths);
            if (genre.Length > 0) withGenre++;
            library.Songs[pair.Key] = new LibrarySong
            {
                Key = pair.Key,
                Artist = SongKey.KeyText(meta.Artist ?? string.Empty),
                Genre = SongKey.KeyText(genre),
                Name = SongKey.StripTimestampTag(meta.Name ?? string.Empty),
                GenreName = genre,
            };
        }

        List<PlayedSong> Read(string file) => JArray.Parse(File.ReadAllText(file)).Select(play =>
            new PlayedSong(SongKey.Of((string) play["artist"], (string) play["name"]), (DateTime) play["date"])).ToList();

        var scores = Read(options["plays"]);
        var picks = options.TryGetValue("picks", out var picksFile) ? Read(picksFile) : new List<PlayedSong>();
        var plays = PlayedHistory.Join(scores, picks);

        int seeds = options.TryGetValue("seeds", out var seedText) ? int.Parse(seedText) : RecommendedRanking.DEFAULT_SEEDS;
        int pages = options.TryGetValue("pages", out var pageText) ? int.Parse(pageText) : 1;
        var now = plays.Count > 0 ? plays[0].Date.AddHours(1) : DateTime.Now;

        var ranking = RecommendedRanking.Rank(plays, seeds, data, library, null, now);

        Console.WriteLine();
        Console.WriteLine($"Real data: {plays.Count} plays, {library.Songs.Count} library songs ({withGenre} with a genre of their own), N = {seeds}");
        Console.WriteLine($"{scores.Count} score records, and {plays.Count - scores.Count} of {picks.Count} old picks count: " +
            $"{plays.Select(p => p.Key).Distinct().Count()} different songs played " +
            $"(score records alone: {scores.Select(p => p.Key).Distinct().Count()})");
        var counted = new HashSet<string>(plays.Select(p => p.Key));
        Console.WriteLine("Picked songs that do not count: " +
            string.Join(", ", picks.Select(p => p.Key).Distinct().Where(k => !counted.Contains(k))));
        Console.WriteLine($"Plays whose song is in the library: {plays.Count(p => library.Songs.ContainsKey(p.Key))} of {plays.Count}");
        Console.WriteLine("The last songs played (the seeds), newest first:");
        for (int i = 0; i < ranking.Seeds.Count; i++)
        {
            Console.WriteLine($"  {RecommendedRanking.SeedWeight(i, seeds):0.00}  {ranking.Seeds[i].Name} ({ranking.Seeds[i].Artist})");
        }

        int total = ranking.Songs.Count;
        int shown = RecommendedPaging.Shown(pages, total);
        Console.WriteLine("The first 30 by the song they are like: " + string.Join(", ", ranking.Songs.Take(30)
            .GroupBy(s => s.Because.Name).Select(g => $"{g.Key} {g.Count()}")));
        Console.WriteLine($"State {ranking.State}: {total} songs in the ranking ({ranking.Songs.Count(s => !s.Tail)} similar, " +
            $"{ranking.Songs.Count(s => s.Tail)} same artist or genre only), {(total + 29) / 30} pages of 30");
        for (int i = 0; i < shown; i++)
        {
            var song = ranking.Songs[i];
            string reason = song.Reason switch
            {
                RecommendReason.SimilarShared => $"Similar to {song.Because.Name} — shared: {song.Detail}",
                RecommendReason.SimilarArtist => $"Similar to {song.Because.Name} — similar artist",
                RecommendReason.SameArtist    => $"Same artist as {song.Because.Name}",
                RecommendReason.SameGenre     => $"Same genre as {song.Because.Name} ({song.Detail})",
                _                             => $"Similar to {song.Because.Name}",
            };
            if (i > 0 && i % 30 == 0) Console.WriteLine("  ---- Show More ----");
            Console.WriteLine($"  {i + 1,3}. {song.Score:0.000}  {song.Song.Name} — {data.Songs[song.Song.Key].Artist}   [{reason}]");
        }

        var recent = new HashSet<string>(plays.Take(RecommendedRanking.RECENT_PLAYS).Select(p => p.Key));
        Check(ranking.State == RankingState.Ok, "real data: there is a list");
        Check(total >= 30 || seeds < 5, "real data: at least one full page");
        Check(ranking.Songs.All(s => !recent.Contains(s.Song.Key)), "real data: none of the last 15 plays is recommended");
        Check(ranking.Songs.All(s => ranking.Seeds.All(seed => seed.Key != s.Song.Key)), "real data: no seed is recommended");
        Check(total < 60 || ranking.Songs.Take(30).GroupBy(s => s.Song.Artist).All(g => g.Count() <= 2), "real data: at most 2 per artist in the first 30");
        Check(ranking.Songs.Select(s => s.Song.Key).Distinct().Count() == total, "real data: no song twice");
    }

    private static string OwnGenre(string songFolder, List<string> paths)
    {
        if (string.IsNullOrEmpty(songFolder) || paths == null) return string.Empty;

        foreach (var path in paths)
        {
            try
            {
                string ini = Path.Combine(songFolder, path.Replace('/', Path.DirectorySeparatorChar), "song.ini");
                if (path.Contains("#") || !File.Exists(ini)) continue;

                foreach (var line in File.ReadLines(ini))
                {
                    int equals = line.IndexOf('=');
                    if (equals > 0 && line.Substring(0, equals).Trim().Equals("genre", StringComparison.OrdinalIgnoreCase))
                    {
                        return line.Substring(equals + 1).Trim();
                    }
                }
            }
            catch (Exception)
            {
                // a path the file system does not take: no genre
            }
        }

        return string.Empty;
    }

    #endregion
}
