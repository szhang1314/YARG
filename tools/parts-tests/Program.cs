// Checks, outside Unity (there is no EditMode test assembly), which parts Add Songs says a chart has:
//   - an Encore and a RhythmVerse listing (EncoreProtocol, RhythmVerseProtocol), and the packs sheet's remark;
//   - the texts on the screen (ChartPartsText with the real en-US.json);
//   - ChartPartsCheck on small charts written here.
//
//   dotnet run --project tools/parts-tests        (in a worktree without YARG.Core see core/YargCore.csproj)
//
// With real charts it also compares ChartPartsCheck with notes counted by another program:
//
//   dotnet run --project tools/parts-tests -- --charts counts.jsonl --root <folder> [--show 40] [--locks]
//
// One line per chart: {"path": "<under the folder>", "counts": {"guitar": {"expert": 551, ...}, ...}}, the format of the
// generator's rhythm_gen/note_counts.py. Files are only read;
// --locks (for copies) also checks that no file is left open.
//   --encore <folder>, --rhythmverse <folder>, --sheet <folder>: saved responses; prints what the parsers make of them.
//   --counted counts.jsonl (with "id" in place of "path"): compares the RhythmVerse listings with what was in the files.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using Melanchall.DryWetMidi.Common;
using Melanchall.DryWetMidi.Core;
using Newtonsoft.Json.Linq;
using YARG.Downloads;
using YARG.Localization;
using YARG.Menu.Downloads;

internal static class Program
{
    private static int _passed, _failed;

    private static void Same(string what, object expected, object got)
    {
        if (Equals(expected?.ToString(), got?.ToString()))
        {
            _passed++;
            return;
        }
        _failed++;
        Console.WriteLine($"FAILED {what}\n  expected: {expected}\n  got:      {got}");
    }

    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        string Option(string name)
        {
            int at = Array.IndexOf(args, name);
            return at >= 0 && at + 1 < args.Length ? args[at + 1] : null;
        }

        Localize.Texts = JObject.Parse(File.ReadAllText(FindUp("Assets/StreamingAssets/lang/en-US.json")));

        EncoreListings();
        RhythmVerseListings();
        SheetRemarks();
        WrittenCharts();
        Texts();
        Console.WriteLine($"rules: {_passed} passed, {_failed} failed");

        if (Option("--encore") is { } encore) Encore(encore);
        if (Option("--rhythmverse") is { } rhythmVerse) RhythmVerse(rhythmVerse, Option("--counted"));
        if (Option("--sheet") is { } sheet) Sheet(sheet);
        if (Option("--charts") is { } charts) Charts(charts, Option("--root"), int.Parse(Option("--show") ?? "40"),
            args.Contains("--locks"));
        return _failed == 0 ? 0 : 1;
    }

    private static string FindUp(string path)
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder != null; folder = folder.Parent)
        {
            string file = Path.Combine(folder.FullName, path);
            if (File.Exists(file)) return file;
        }
        throw new FileNotFoundException(path);
    }

    private static string Show(RemoteChart chart) =>
        string.Join(" ", chart.Parts.Select(p => p.Part + ":" + p.Difficulty)) + (chart.VocalsLikely ? " likely" : "");

    #region Rules

    private static RemoteChart EncoreChart(string item)
    {
        string json = "{\"found\":1,\"page\":1,\"data\":[" + item + "]}";
        return EncoreProtocol.ParseSearchResponse(json, 1).Charts.Single();
    }

    private static void EncoreListings()
    {
        const string HEAD = "{\"md5\":\"5637bc478686deef61c2022ce309f295\",\"name\":\"N\",\"artist\":\"A\",\"charter\":\"C\"," +
            "\"diff_guitar\":4,\"diff_bass\":4,\"diff_drums\":4,\"diff_drums_real\":3,\"diff_keys\":4,\"diff_vocals\":4,";

        var chart = EncoreChart(HEAD + "\"notesData\":{\"instruments\":[\"guitar\",\"bass\",\"drums\",\"guitarcoop\"]," +
            "\"hasVocals\":false,\"noteCounts\":[{\"instrument\":\"guitar\",\"difficulty\":\"easy\",\"count\":4}," +
            "{\"instrument\":\"guitar\",\"difficulty\":\"expert\",\"count\":10},{\"instrument\":\"bass\",\"difficulty\":\"expert\"," +
            "\"count\":9},{\"instrument\":\"drums\",\"difficulty\":\"expert\",\"count\":2}]}}");
        Same("Encore: ten notes are a part, nine are not, no count is enough", "guitar:4 guitar_coop:0", Show(chart));
        Same("Encore: Diff fields follow", "4 -1 -1 -1 -1",
            $"{chart.DiffGuitar} {chart.DiffBass} {chart.DiffDrums} {chart.DiffKeys} {chart.DiffVocals}");
        Same("Encore: counted", ChartPartsOrigin.Counted, chart.PartsOrigin);

        chart = EncoreChart(HEAD + "\"notesData\":{\"instruments\":[\"drums\"],\"hasVocals\":true}}");
        Same("Encore: no counts at all", "drums:4 drums_real:3 vocals:4", Show(chart));

        chart = EncoreChart(HEAD + "\"notesData\":null}");
        Same("Encore: not scanned", "guitar:4 bass:4 drums:4 drums_real:3 keys:4 vocals:4", Show(chart));
        Same("Encore: not scanned is listed", ChartPartsOrigin.Listed, chart.PartsOrigin);
    }

    private static RemoteChart RhythmVerseChart(string file, string song)
    {
        string json = "{\"status\":\"success\",\"data\":{\"songs\":[{\"data\":{\"title\":\"T\"," + song +
            "},\"file\":{\"file_id\":\"1\"," + file + "}}]}}";
        return RhythmVerseProtocol.ParseSearchResponse(json, 1).Charts.Single();
    }

    private static void RhythmVerseListings()
    {
        const string BAND = "\"diff_guitar\":1,\"diff_bass\":2,\"diff_drums\":3,";
        const string SONG = "\"diff_guitar\":\"5\",\"diff_bass\":\"5\",\"diff_drums\":\"5\",\"diff_keys\":\"5\",\"diff_vocals\":\"4\"";
        void Case(string what, string file, string song, string expected)
        {
            var chart = RhythmVerseChart(file, song);
            Same("RhythmVerse: " + what, expected, Show(chart));
            Same("RhythmVerse: " + what + " (DiffVocals)",
                chart.Parts.Where(p => p.Part == "vocals").Select(p => p.Difficulty).DefaultIfEmpty(-1).First(), chart.DiffVocals);
            Same("RhythmVerse: " + what + " (listed)", ChartPartsOrigin.Listed, chart.PartsOrigin);
        }

        Case("the song's parts are not the file's", "\"diff_guitar\":2,\"vocals_lyrics_only\":1", SONG, "guitar:1");
        Case("band and the song's vocals", BAND + "\"vocals_lyrics_only\":1", SONG, "guitar:0 bass:1 drums:2 vocals:3 likely");
        Case("band and the file's own vocals", BAND + "\"diff_vocals\":2,\"vocals_lyrics_only\":1", SONG,
            "guitar:0 bass:1 drums:2 vocals:1 likely");
        Case("the file says no vocals", BAND + "\"diff_vocals\":0,\"vocals_lyrics_only\":1", SONG, "guitar:0 bass:1 drums:2");
        Case("the file's vocals are null", BAND + "\"diff_vocals\":null,\"vocals_lyrics_only\":\"1\"", SONG,
            "guitar:0 bass:1 drums:2 vocals:3 likely");
        Case("no vocals anywhere", BAND + "\"vocals_lyrics_only\":1", "\"diff_vocals\":\"0\"", "guitar:0 bass:1 drums:2");
        Case("own level but guitar only", "\"diff_guitar\":1,\"diff_vocals\":3,\"vocals_lyrics_only\":1", SONG, "guitar:0");
        Case("not lyrics only: the file decides", "\"diff_guitar\":1,\"diff_vocals\":3,\"vocals_lyrics_only\":0", SONG,
            "guitar:0 vocals:2");
        Case("not lyrics only, without a level", BAND + "\"vocals_lyrics_only\":0", SONG, "guitar:0 bass:1 drums:2");
        Case("nothing listed", "\"vocals_lyrics_only\":1", SONG, "");
    }

    private static void SheetRemarks()
    {
        Same("sheet: remark", "Guitar & Partial Drums", PackSheetParser.PartsNote("JARTS [Guitar & Partial Drums]"));
        Same("sheet: remark and a space", "X only", PackSheetParser.PartsNote("Extreme Metal #1 [X only] "));
        Same("sheet: none", null, PackSheetParser.PartsNote("Guitar Hero II: DLC"));
        Same("sheet: not at the end", null, PackSheetParser.PartsNote("[Beta] Pack"));
        Same("sheet: a list saved by an older version", "Full Band",
            Newtonsoft.Json.JsonConvert.DeserializeObject<PackLink>("{\"Name\":\"OMNI [Full Band]\"}").PartsNote);
        Same("sheet: not saved", false, Newtonsoft.Json.JsonConvert.SerializeObject(new PackLink()).Contains("PartsNote"));
    }

    private static string Show(IReadOnlyDictionary<string, int> found) =>
        found == null ? "null" : string.Join(" ", found.Select(p => p.Key + ":" + p.Value));

    private static void WrittenCharts()
    {
        string root = Path.Combine(Path.GetTempPath(), "yarg_parts_tests_" + Guid.NewGuid().ToString("N"));
        try
        {
            string Folder(string name) => Directory.CreateDirectory(Path.Combine(root, name)).FullName;

            var text = new StringBuilder("[Song]\n{\n  Resolution = 192\n}\n[SyncTrack]\n{\n  0 = B 120000\n  0 = TS 4\n}\n");
            text.Append("[Events]\n{\n  0 = E \"phrase_start\"\n  0 = E \"lyric la\"\n}\n[ExpertSingle]\n{\n");
            // 12 chords, with a Star Power phrase and a forced flag that are no notes
            text.Append("  0 = S 2 768\n");
            for (int i = 0; i < 12; i++) text.Append($"  {i * 192} = N 0 0\n  {i * 192} = N 1 0\n  {i * 192} = N 5 0\n");
            text.Append("}\n[EasyKeyboard]\n{\n  0 = N 0 0\n  192 = N 1 0\n}\n[ExpertDrums]\n{\n}\n");
            string one = Folder("one");
            File.WriteAllText(Path.Combine(one, "notes.chart"), text.ToString());
            File.WriteAllText(Path.Combine(one, "song.ini"), "[song]\ndiff_drums = 6\ndiff_vocals = 6\n");
            Same("a notes.chart", "guitar:12 keys:2", Show(ChartPartsCheck.Count(one)));
            Same("the folder around it", "guitar:12 keys:2", Show(ChartPartsCheck.Count(root)));

            // Fails when YARG.Core stops mixing them up: then ChartPartsCheck must stop putting them right
            string ghl = Folder("ghl/song");
            File.WriteAllText(Path.Combine(ghl, "notes.chart"), "[Song]\n{\n  Resolution = 192\n}\n[SyncTrack]\n{\n  0 = B 120000\n}\n" +
                "[ExpertGHLBass]\n{\n  0 = N 0 0\n}\n[ExpertGHLCoop]\n{\n  0 = N 0 0\n  192 = N 0 0\n}\n" +
                "[ExpertGHLRhythm]\n{\n  0 = N 0 0\n  192 = N 0 0\n  384 = N 0 0\n}\n");
            Same("six-fret parts", "guitar_coop_ghl:2 rhythm_ghl:3 bassghl:1", Show(ChartPartsCheck.Count(ghl)));
            Directory.Delete(ghl, true);

            string two = Folder("two");
            Vocals().Write(Path.Combine(two, "notes.mid"));
            // Two sung notes and a slide in a phrase, one outside, two of the tambourine, an empty phrase
            Same("a notes.mid", "vocals:3", Show(ChartPartsCheck.Count(two)));
            File.Copy(Path.Combine(one, "notes.chart"), Path.Combine(two, "notes.chart"));
            Same("notes.mid goes first", "vocals:3", Show(ChartPartsCheck.Count(two)));
            Same("two songs", "null", Show(ChartPartsCheck.Count(root)));

            string broken = Folder("broken");
            File.WriteAllText(Path.Combine(broken, "notes.mid"), "not a midi");
            File.WriteAllText(Path.Combine(root, "broken.sng"), "not a package");
            File.WriteAllText(Path.Combine(root, "broken_rb3con"), "CON ");
            Same("a broken notes.mid", "null", Show(ChartPartsCheck.Count(broken)));
            Same("a broken .sng", "null", Show(ChartPartsCheck.Count(Path.Combine(root, "broken.sng"))));
            Same("a broken package", "null", Show(ChartPartsCheck.Count(Path.Combine(root, "broken_rb3con"))));
            Same("a file that is gone", "null", Show(ChartPartsCheck.Count(Path.Combine(root, "gone"))));
        }
        finally
        {
            // YARG.Core closes a .sng that is none only when it is collected
            GC.Collect();
            GC.WaitForPendingFinalizers();
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    private static MidiFile Vocals()
    {
        var events = new List<(long Tick, MidiEvent Event)> { (0, new SequenceTrackNameEvent("PART VOCALS")) };
        void Note(long tick, int length, int pitch)
        {
            events.Add((tick, new NoteOnEvent((SevenBitNumber) pitch, (SevenBitNumber) 100)));
            events.Add((tick + length, new NoteOffEvent((SevenBitNumber) pitch, (SevenBitNumber) 0)));
        }
        void Sing(long tick, string lyric)
        {
            events.Add((tick, new LyricEvent(lyric)));
            Note(tick, 100, 60);
        }

        Note(0, 1900, 105);
        Sing(100, "la");
        Sing(480, "+");
        Sing(960, "la");
        Sing(2200, "out");
        Note(3840, 960, 105);
        Note(3900, 50, 96);
        Note(4100, 50, 96);
        Note(5760, 960, 105);

        var vocals = new TrackChunk();
        long at = 0;
        foreach (var (tick, midi) in events.OrderBy(e => e.Tick))
        {
            midi.DeltaTime = tick - at;
            at = tick;
            vocals.Events.Add(midi);
        }
        return new MidiFile(new TrackChunk(new SetTempoEvent(500000)), vocals)
        {
            TimeDivision = new TicksPerQuarterNoteTimeDivision(480),
        };
    }

    #endregion

    #region Texts

    private static RemoteChart Listing(string source, ChartPartsOrigin origin, params string[] parts) => new()
    {
        Name = "Song",
        Source = new TestSource { Name = source },
        PartsOrigin = origin,
        Parts = parts.Select(p => new ChartPartDifficulty(p, 3)).ToList(),
    };

    private static ChartDownloadJob Installed(RemoteChart chart, bool canSupplement, params (string Part, int Notes)[] found) => new()
    {
        Chart = chart,
        CanSupplement = canSupplement,
        Found = found.ToDictionary(f => f.Part, f => f.Notes),
    };

    private static void Texts()
    {
        const ChartPartsOrigin COUNTED = ChartPartsOrigin.Counted, LISTED = ChartPartsOrigin.Listed;

        // The specification's cases, with the notes the audit counted
        var floral = Listing("Encore", COUNTED, "guitar");
        Same("Floral and Fading: letters", "g", ChartPartsText.Listing(floral).Letters);
        Same("Floral and Fading: origin", "counted from the notes", ChartPartsText.Listing(floral).Origin);
        Same("Floral and Fading: note", "No vocals or drums. Supplement can add them.",
            ChartPartsText.Note(Installed(floral, true, ("guitar", 551))));
        Same("Floral and Fading: after the download", "counted in the downloaded file",
            ChartPartsText.Downloaded(Installed(floral, true, ("guitar", 551))).Origin);

        var answer = Listing("RhythmVerse", LISTED, "guitar", "rhythm", "bass", "drums", "vocals");
        answer.VocalsLikely = true;
        Same("Answer Is Near: letters", "v?/g/d/b", ChartPartsText.Listing(answer).Letters);
        Same("Answer Is Near: origin", "as listed by RhythmVerse, checked after the download   vocals: probably",
            ChartPartsText.Listing(answer).Origin);
        var answered = Installed(answer, true, ("guitar", 910), ("rhythm", 889), ("bass", 780), ("drums", 1140), ("vocals", 492));
        Same("Answer Is Near: nothing to say", "", ChartPartsText.Note(answered));
        Same("Answer Is Near: letters after the download", "v/g/d/b", ChartPartsText.Downloaded(answered).Letters);

        var twist = Listing("RhythmVerse", LISTED, "guitar", "bass", "drums", "keys", "vocals");
        var twisted = Installed(twist, true, ("drums", 694), ("bass", 617), ("guitar", 620), ("vocals", 323), ("keys", 4), ("prokeys", 4));
        Same("Twist of Cain: note", "Has vocals, guitar, drums, and bass. Not in it, though listed: keys.", ChartPartsText.Note(twisted));
        Same("Twist of Cain: toast",
            "Downloaded Twist of Cain. It only has vocals, guitar, drums, and bass; the listing also named keys.",
            ChartPartsText.LessToast(twisted, "Twist of Cain"));

        // The rest
        answer.CanDownload = false;
        Same("browser only: nothing is checked", "as listed by RhythmVerse   vocals: probably", ChartPartsText.Listing(answer).Origin);
        Same("none listed", "RhythmVerse does not say which parts this file has.",
            ChartPartsText.Listing(Listing("RhythmVerse", LISTED)).Empty);

        var real = Listing("Encore", COUNTED, "drums", "drums_real", "band");
        var drums = Installed(real, true, ("drums", 500), ("keys", 30));
        Same("more than listed", "Also has keys, which was not listed.\nNo vocals. Supplement can add them.", ChartPartsText.Note(drums));
        Same("pro drums and the band stay", "drums:3 drums_real:3 keys:0 band:3",
            string.Join(" ", ChartPartsText.Downloaded(drums).Parts.Select(p => p.Part + ":" + p.Difficulty)));
        drums.Supplement = new SupplementJob { State = SupplementState.Done, Outcome = new SupplementOutcome { Written = true } };
        Same("what a supplement added is no surprise", "", ChartPartsText.Note(drums));

        var package = Installed(Listing("RhythmVerse", LISTED, "guitar"), false, ("guitar", 300));
        Same("a package can't be supplemented", "", ChartPartsText.Note(package));
        package.Found = null;
        Same("not counted: nothing to say", "", ChartPartsText.Note(package));

        // The download queue is saved with its charts; one saved by an older version says nothing of this
        var saved = Newtonsoft.Json.JsonConvert.DeserializeObject<RemoteChart>(Newtonsoft.Json.JsonConvert.SerializeObject(real));
        Same("saved and read back", "Counted d", saved.PartsOrigin + " " + ChartPartsText.Listing(saved).Letters);
        saved = Newtonsoft.Json.JsonConvert.DeserializeObject<RemoteChart>("{\"Id\":\"1\"}");
        Same("saved by an older version", "Listed False", saved.PartsOrigin + " " + saved.VocalsLikely);

        var none = Installed(Listing("RhythmVerse", LISTED, "guitar"), false, ("guitar", 2));
        Same("nothing in it", "Has no notes to play, though listed: guitar.", ChartPartsText.Note(none));
        Same("nothing in it: toast", "Downloaded X, but it has no notes to play. The listing named guitar.",
            ChartPartsText.LessToast(none, "X"));
        var rhythm = Installed(Listing("RhythmVerse", LISTED, "guitar"), false, ("rhythm", 200));
        Same("only a side part", "Has rhythm. Not in it, though listed: guitar.", ChartPartsText.Note(rhythm));
    }

    #endregion

    #region Real data

    private static void Encore(string folder)
    {
        int charts = 0, listed = 0, fewer = 0;
        var seen = new HashSet<string>();
        foreach (string file in Directory.EnumerateFiles(folder, "*.json"))
        {
            string json = File.ReadAllText(file);
            var page = EncoreProtocol.ParseSearchResponse(json, 1).Charts.GroupBy(c => c.Id).ToDictionary(g => g.Key, g => g.First());
            foreach (var item in JObject.Parse(json)["data"])
            {
                string id = ((string) item["md5"]).ToLowerInvariant();
                if (!seen.Add(id)) continue;
                charts++;
                var chart = page[id];
                if (chart.PartsOrigin == ChartPartsOrigin.Listed) listed++;
                var there = (item["notesData"]?["instruments"] as JArray)?.Select(t => (string) t).ToList() ?? new List<string>();
                if (chart.PartsOrigin == ChartPartsOrigin.Counted && there.Any(instrument => instrument is "guitar" or "bass" or
                    "drums" or "keys" && !ChartPartsCheck.Lists(chart.Parts, instrument)))
                {
                    fewer++;
                }
            }
        }
        Console.WriteLine($"Encore: {charts} charts, {listed} without a scan, {fewer} lose a main part of under " +
            $"{ChartPartsCheck.ENOUGH} notes");
    }

    private static void RhythmVerse(string folder, string counted)
    {
        var all = new Dictionary<string, RemoteChart>();
        foreach (string file in Directory.EnumerateFiles(folder, "*.json"))
        {
            foreach (var chart in RhythmVerseProtocol.ParseSearchResponse(File.ReadAllText(file), 1).Charts) all[chart.Id] = chart;
        }
        Console.WriteLine($"RhythmVerse: {all.Count} files, {all.Values.Count(c => c.Parts.Count == 0)} without parts, " +
            $"{all.Values.Count(c => c.DiffVocals >= 0)} with vocals, {all.Values.Count(c => c.VocalsLikely)} of them likely");
        foreach (string id in new[] { "0e8088b021014241818a3b7c8db8c96d", "d31e90d9988e4f80b1d799a5baa25192",
            "190a813018ae470897a41555eb58d03b" })
        {
            if (all.TryGetValue(id, out var chart)) Console.WriteLine($"  {chart.Name}: {Show(chart)}");
        }
        if (counted == null) return;

        int files = 0, right = 0;
        foreach (string line in File.ReadLines(counted))
        {
            var entry = JObject.Parse(line);
            if (entry["counts"] is not JObject counts || !all.TryGetValue((string) entry["id"], out var chart)) continue;
            files++;
            var found = Expected(counts);
            var less = ChartPartsCheck.NotThere(chart.Parts, found);
            var more = ChartPartsCheck.NotListed(chart.Parts, found);
            if (less.Count + more.Count == 0) right++;
            else Console.WriteLine($"  {chart.Name}: listed, not there: {string.Join(" ", less)}; there, not listed: {string.Join(" ", more)}");
        }
        Console.WriteLine($"RhythmVerse: {right} of {files} downloaded files have exactly the main parts shown before the download");
    }

    private static void Sheet(string folder)
    {
        int packs = 0;
        foreach (string file in Directory.EnumerateFiles(folder))
        {
            foreach (var section in PackSheetParser.ParseTab(File.ReadAllText(file), Path.GetFileName(file)))
            {
                packs += section.Packs.Count;
                foreach (var pack in section.Packs.Where(p => p.PartsNote != null)) Console.WriteLine($"  {pack.Name} -> {pack.PartsNote}");
            }
        }
        Console.WriteLine($"sheet: {packs} packs");
    }

    /// <summary>The other program's counts under our part ids, each on its fullest difficulty.</summary>
    private static SortedDictionary<string, int> Expected(JObject counted)
    {
        var expected = new SortedDictionary<string, int>();
        foreach (var (name, by) in counted)
        {
            string part = name switch
            {
                "harm1" or "harm2" or "harm3"  => "vocals",
                "drums_2x" or "drums_real_ps"  => "drums",
                "proguitar_22"                 => "proguitar",
                "probass_22"                   => "probass",
                _                              => name,
            };
            int notes = by.Values<JProperty>().Select(d => (int) d.Value).DefaultIfEmpty(0).Max();
            if (notes > 0) expected[part] = Math.Max(notes, expected.TryGetValue(part, out int had) ? had : 0);
        }
        return expected;
    }

    private static void Charts(string list, string root, int show, bool locks)
    {
        // Why a chart can't be read
        YARG.Core.Logging.YargLogger.AddLogListener(new YARG.Core.Logging.ConsoleYargLogListener());
        int charts = 0, sameParts = 0, sameCounts = 0, gone = 0, unread = 0;
        long slowest = 0, total = 0, most = 0;
        foreach (string line in File.ReadLines(list))
        {
            var entry = JObject.Parse(line);
            string path = Path.Combine(root, (string) entry["path"]);
            if (!File.Exists(path) && !Directory.Exists(path))
            {
                gone++;
                continue;
            }

            charts++;
            long before = GC.GetAllocatedBytesForCurrentThread();
            var clock = Stopwatch.StartNew();
            var found = ChartPartsCheck.Count(path);
            slowest = Math.Max(slowest, clock.ElapsedMilliseconds);
            total += clock.ElapsedMilliseconds;
            most = Math.Max(most, GC.GetAllocatedBytesForCurrentThread() - before);

            var expected = Expected((JObject) entry["counts"]);

            // The file must be free again: a supplement run replaces it
            if (locks && File.Exists(path)) new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None).Dispose();

            if (found == null)
            {
                unread++;
                if (show-- > 0) Console.WriteLine($"  NOT READ {entry["path"]}: {Show(expected)}");
                continue;
            }

            var names = expected.Keys.Union(found.Keys).ToList();
            bool parts = names.All(p => ChartPartsCheck.Has(expected, p) == ChartPartsCheck.Has(found, p));
            bool counts = names.All(p => expected.GetValueOrDefault(p) == found.GetValueOrDefault(p));
            if (parts) sameParts++;
            if (counts) sameCounts++;
            string difference = string.Join(" ", names.Where(p => expected.GetValueOrDefault(p) != found.GetValueOrDefault(p))
                .Select(p => $"{p}:{expected.GetValueOrDefault(p)}->{found.GetValueOrDefault(p)}"));
            if (!counts) Differences.Add((parts, (string) entry["path"], difference));
        }

        YARG.Core.Logging.YargLogger.KillLogger();
        foreach (var (parts, path, difference) in Differences.OrderBy(d => d.Parts).Take(show))
        {
            Console.WriteLine($"  {(parts ? "count" : "PARTS")} {path}: {difference}");
        }
        var byPart = Differences.SelectMany(d => d.Text.Split(' ')).GroupBy(t => t.Split(':')[0]);
        Console.WriteLine("  differences by part: " + string.Join(", ", byPart.Select(g => $"{g.Key} {g.Count()}")));
        Console.WriteLine($"charts: {charts} read ({gone} gone, {unread} not readable), same parts {sameParts}, same counts " +
            $"{sameCounts}; {total / Math.Max(1, charts)} ms on average, {slowest} ms at most, {most / 1048576} MB at most");
    }

    private static readonly List<(bool Parts, string Path, string Text)> Differences = new();

    #endregion
}
