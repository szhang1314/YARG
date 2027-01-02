using System;
using System.Collections.Generic;
using System.IO;
using MoonscraperChartEditor.Song.IO;
using YARG.Core;
using YARG.Core.Chart;
using YARG.Core.IO;
using YARG.Core.Logging;

namespace YARG.Downloads
{
    /// <summary>
    /// Which parts does an installed chart really have? Counted in its notes, as a listing (and the song.ini of the
    /// chart itself) only says what somebody typed. Pure C# over YARG.Core.
    /// </summary>
    public static class ChartPartsCheck
    {
        /// <summary>
        /// Notes on its fullest difficulty from which a part is a part: a few stray ones are often left behind. The
        /// chart generator uses the same number (rhythm_gen/note_counts.py, where it was measured).
        /// </summary>
        public const int ENOUGH = 10;

        /// <summary>The parts that are compared and named in messages, in the order of the song titles (v/g/d/b/k).</summary>
        public static readonly string[] MainParts = { "vocals", "guitar", "drums", "bass", "keys" };

        /// <summary>
        /// The notes of each part on its fullest difficulty (a chord is one note; on vocals, the sung notes inside
        /// phrases), by the part ids of <see cref="ChartPartDifficulty"/>; parts without notes are left out. Null when
        /// it can't be told: a pack of several songs, or a file that can't be read (logged, never thrown).
        /// </summary>
        public static Dictionary<string, int> Count(string installedPath)
        {
            try
            {
                return Load(installedPath) is { } chart ? Count(chart) : null;
            }
            catch (Exception ex)
            {
                YargLogger.LogException(ex, $"Could not count the parts of {installedPath}");
                return null;
            }
        }

        public static bool Has(IReadOnlyDictionary<string, int> found, string part)
        {
            return found != null && found.TryGetValue(part, out int notes) && notes >= ENOUGH;
        }

        public static bool Lists(IReadOnlyList<ChartPartDifficulty> listed, string part)
        {
            foreach (var entry in listed)
            {
                if (entry.Part == part || (part == "drums" && entry.Part == "drums_real")) return true;
            }
            return false;
        }

        /// <summary>The main parts that are listed but not in the notes; empty when nothing was counted.</summary>
        public static List<string> NotThere(IReadOnlyList<ChartPartDifficulty> listed,
            IReadOnlyDictionary<string, int> found)
        {
            return Main(part => found != null && Lists(listed, part) && !Has(found, part));
        }

        /// <summary>The main parts that are in the notes but not listed.</summary>
        public static List<string> NotListed(IReadOnlyList<ChartPartDifficulty> listed,
            IReadOnlyDictionary<string, int> found)
        {
            return Main(part => Has(found, part) && !Lists(listed, part));
        }

        public static List<string> Main(Predicate<string> match) => new(Array.FindAll(MainParts, match));

        #region Reading

        private static SongChart Load(string path)
        {
            if (Directory.Exists(path))
            {
                string folder = ChartSupplementer.FindChart(path);
                if (folder == null) return null;

                // The game's own order
                foreach (string name in new[] { "notes.mid", "notes.midi", "notes.chart" })
                {
                    string file = Path.Combine(folder, name);
                    if (!File.Exists(file)) continue;

                    using var data = FixedArray.LoadFile(file);
                    return Parse(data, name);
                }
                return null;
            }

            if (!File.Exists(path)) return null;
            return path.EndsWith(".sng", StringComparison.OrdinalIgnoreCase) ? LoadSng(path) : LoadPackage(path);
        }

        private static SongChart LoadSng(string path)
        {
            using var sng = SngFile.TryLoadFromFile(path, false);
            if (!sng.IsLoaded) return null;

            foreach (string name in new[] { "notes.mid", "notes.midi", "notes.chart" })
            {
                if (!sng.TryGetListing(name, out var listing)) continue;

                using var data = sng.LoadAllBytes(in listing);
                return Parse(data, name);
            }
            return null;
        }

        /// <summary>
        /// A Rock Band package with one song: one .mid, or one that has the name of its folder, as the game plays it
        /// ("songs/x/x.mid"; some packages keep a spare "x2x.mid" beside it).
        /// </summary>
        private static SongChart LoadPackage(string path)
        {
            List<CONFileListing> listings;
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                listings = CONFile.TryParseListings(path, file);
            }

            var midis = listings?.FindAll(listing => !listing.IsDirectory() &&
                listing.Name.EndsWith(".mid", StringComparison.OrdinalIgnoreCase));
            if (midis is { Count: > 1 })
            {
                midis = midis.FindAll(midi => Path.GetFileNameWithoutExtension(midi.Name) ==
                    Path.GetFileName(Path.GetDirectoryName(midi.Name)));
            }
            if (midis is not { Count: 1 }) return null;

            using var data = CONFileStream.LoadFile(path, midis[0]);
            return Parse(data, midis[0].Name);
        }

        /// <summary>As the game loads a chart. The song.ini settings are left out: none changes how many notes there are.</summary>
        private static SongChart Parse(FixedArray<byte> data, string name)
        {
            using var stream = data.ToReferenceStream();
            var settings = ParseSettings.Default;
            if (name.EndsWith(".chart", StringComparison.OrdinalIgnoreCase))
            {
                using var reader = new StreamReader(stream);
                return SongChart.FromDotChart(in settings, reader.ReadToEnd().AsSpan());
            }
            return SongChart.FromMidi(in settings, MidFileLoader.LoadMidiFile(stream));
        }

        #endregion

        #region Counting

        private static Dictionary<string, int> Count(SongChart chart)
        {
            var found = new Dictionary<string, int>();
            void Set(string part, params int[] counts)
            {
                int most = 0;
                foreach (int count in counts) most = Math.Max(most, count);
                if (most > 0) found[part] = most;
            }

            Set("guitar", Notes(chart.FiveFretGuitar));
            Set("guitar_coop", Notes(chart.FiveFretCoop));
            Set("rhythm", Notes(chart.FiveFretRhythm));
            Set("bass", Notes(chart.FiveFretBass));
            Set("drums", Notes(chart.FourLaneDrums), Notes(chart.ProDrums), Notes(chart.FiveLaneDrums));
            Set("keys", Notes(chart.Keys));
            Set("proguitar", Notes(chart.ProGuitar_17Fret), Notes(chart.ProGuitar_22Fret));
            Set("probass", Notes(chart.ProBass_17Fret), Notes(chart.ProBass_22Fret));
            Set("prokeys", Notes(chart.ProKeys));
            Set("guitarghl", Notes(chart.SixFretGuitar));
            // YARG.Core loads these three into each other's place (MoonSongLoader.YargInstrumentToMoonInstrument)
            Set("guitar_coop_ghl", Notes(chart.SixFretRhythm));
            Set("rhythm_ghl", Notes(chart.SixFretBass));
            Set("bassghl", Notes(chart.SixFretCoop));
            Set("vocals", Sung(chart.Vocals), Sung(chart.Harmony));
            return found;
        }

        private static int Notes<TNote>(InstrumentTrack<TNote> track) where TNote : Note<TNote>
        {
            int most = 0;
            foreach (Difficulty difficulty in Enum.GetValues(typeof(Difficulty)))
            {
                if (track.TryGetDifficulty(difficulty, out var notes)) most = Math.Max(most, notes.Notes.Count);
            }
            return most;
        }

        /// <summary>Sung notes of the fullest voice. Percussion, and lyrics or phrases without a note, are not singing.</summary>
        private static int Sung(VocalsTrack track)
        {
            int most = 0;
            foreach (var part in track.Parts)
            {
                int sung = 0;
                foreach (var phrase in part.NotePhrases)
                {
                    foreach (var note in phrase.PhraseParentNote.ChildNotes)
                    {
                        // A slide is a note too, kept under the one it starts from
                        if (!note.IsPercussion) sung += 1 + note.ChildNotes.Count;
                    }
                }
                most = Math.Max(most, sung);
            }
            return most;
        }

        #endregion
    }
}
