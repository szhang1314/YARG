using System;
using System.Collections.Generic;
using System.Linq;
using YARG.Core;
using YARG.Core.Song;
using YARG.Downloads;
using YARG.Localization;

namespace YARG.Menu.Downloads
{
    /// <summary>
    /// The parts of a chart as Download Songs shows them: which ones, and who says so. Plus what there is to say when
    /// a downloaded chart has other parts than the listing named.
    /// </summary>
    public sealed class ChartPartsText
    {
        private const string KEY = "Menu.Downloads.Parts.";

        /// <summary>Our part ids, and the game's instruments that count as that part (the first one there gives the level).</summary>
        private static readonly (string Part, Instrument[] Instruments)[] LibraryParts =
        {
            ("guitar", new[] { Instrument.FiveFretGuitar }),
            ("guitar_coop", new[] { Instrument.FiveFretCoopGuitar }),
            ("rhythm", new[] { Instrument.FiveFretRhythm }),
            ("bass", new[] { Instrument.FiveFretBass }),
            ("drums", new[] { Instrument.FourLaneDrums, Instrument.FiveLaneDrums }),
            ("drums_real", new[] { Instrument.ProDrums }),
            ("keys", new[] { Instrument.Keys }),
            ("proguitar", new[] { Instrument.ProGuitar_17Fret, Instrument.ProGuitar_22Fret }),
            ("probass", new[] { Instrument.ProBass_17Fret, Instrument.ProBass_22Fret }),
            ("prokeys", new[] { Instrument.ProKeys }),
            ("guitarghl", new[] { Instrument.SixFretGuitar }),
            ("guitar_coop_ghl", new[] { Instrument.SixFretCoopGuitar }),
            ("rhythm_ghl", new[] { Instrument.SixFretRhythm }),
            ("bassghl", new[] { Instrument.SixFretBass }),
            ("vocals", new[] { Instrument.Vocals, Instrument.Harmony }),
            ("band", new[] { Instrument.Band }),
        };

        public IReadOnlyList<ChartPartDifficulty> Parts { get; private set; }

        /// <summary>Where the parts come from, e.g. "counted from the notes".</summary>
        public string Origin { get; private set; }

        /// <summary>What to say when there are no <see cref="Parts"/>.</summary>
        public string Empty { get; private set; }

        private bool _vocalsLikely;

        /// <summary>The main parts in short, as in song titles: "v/g/d/b/k"; "v?" for vocals that are only likely.</summary>
        public string Letters => string.Join("/", ChartPartsCheck.Main(part => ChartPartsCheck.Lists(Parts, part))
            .Select(part => part.Substring(0, 1) + (_vocalsLikely && part == "vocals" ? "?" : string.Empty)));

        /// <summary>What the source says.</summary>
        public static ChartPartsText Listing(RemoteChart chart)
        {
            string source = chart.Source?.Name ?? string.Empty;
            bool counted = chart.PartsOrigin == ChartPartsOrigin.Counted;
            string origin = counted
                ? Localize.Key(KEY + "Counted")
                : Localize.KeyFormat(KEY + (chart.CanDownload ? "Listed" : "ListedOnly"), source);
            if (chart.VocalsLikely) origin += "   " + Localize.Key(KEY + "VocalsLikely");

            return new ChartPartsText
            {
                Parts = chart.Parts,
                Origin = origin,
                Empty = counted
                    ? Localize.Key("Menu.Downloads.NoParts")
                    : Localize.KeyFormat(KEY + "NoneListed", source),
                _vocalsLikely = chart.VocalsLikely,
            };
        }

        /// <summary>What was counted in the downloaded file; the levels are the listing's (0 where it gave none).</summary>
        public static ChartPartsText Downloaded(ChartDownloadJob job)
        {
            var levels = new Dictionary<string, int>();
            foreach (var listed in job.Chart.Parts) levels[listed.Part] = listed.Difficulty;

            var parts = new List<ChartPartDifficulty>();
            foreach (var (part, _) in LibraryParts)
            {
                // Pro drums and the band's level are no tracks of their own: they stay as listed
                bool there = part switch
                {
                    "drums_real" => levels.ContainsKey(part) && ChartPartsCheck.Has(job.Found, "drums"),
                    "band"       => levels.ContainsKey(part) && parts.Count > 0,
                    _            => ChartPartsCheck.Has(job.Found, part),
                };
                if (there) parts.Add(new ChartPartDifficulty(part, levels.TryGetValue(part, out int level) ? level : 0));
            }

            return new ChartPartsText
            {
                Parts = parts,
                Origin = Localize.Key(KEY + "Found"),
                Empty = Localize.Key(KEY + "NoneFound"),
            };
        }

        /// <summary>What the game's own scan found in a song of the library.</summary>
        public static ChartPartsText InLibrary(SongEntry song)
        {
            var parts = new List<ChartPartDifficulty>();
            foreach (var (part, instruments) in LibraryParts)
            {
                int index = Array.FindIndex(instruments, song.HasInstrument);
                if (index >= 0)
                {
                    parts.Add(new ChartPartDifficulty(part, Math.Max(0, (int) song[instruments[index]].Intensity)));
                }
            }

            return new ChartPartsText
            {
                Parts = parts,
                Origin = Localize.Key(KEY + "InLibrary"),
                Empty = Localize.Key("Menu.Downloads.NoParts"),
            };
        }

        /// <summary>The toast of a download that lacks parts the listing named.</summary>
        public static string LessToast(ChartDownloadJob job, string name)
        {
            string found = FoundNames(job);
            return found.Length > 0
                ? Localize.KeyFormat(KEY + "LessToast", name, found, Names(job.NotThere))
                : Localize.KeyFormat(KEY + "EmptyToast", name, Names(job.NotThere));
        }

        /// <summary>
        /// Under the buttons of a downloaded chart: how it differs from the listing, and that Supplement can add vocals
        /// or drums. Empty when there is nothing to say.
        /// </summary>
        public static string Note(ChartDownloadJob job)
        {
            if (job is not { IsPlayable: true, Found: not null }) return string.Empty;

            var lines = new List<string>();
            if (job.NotThere.Count > 0)
            {
                string found = FoundNames(job);
                lines.Add(found.Length > 0
                    ? Localize.KeyFormat(KEY + "Less", found, Names(job.NotThere))
                    : Localize.KeyFormat(KEY + "Empty", Names(job.NotThere)));
            }
            // After a supplement run the parts it added are no surprise
            else if (job.NotListed.Count > 0 && job.Supplement?.Outcome is not { Written: true })
            {
                lines.Add(Localize.KeyFormat(KEY + "More", Names(job.NotListed)));
            }

            // While a run waits or works, and once it has reported, its own text says more
            bool open = job.Supplement is null or { State: SupplementState.Cancelled or SupplementState.Failed };
            if (open && job.CanSupplement)
            {
                var missing = ChartPartsCheck.Main(part => part is "vocals" or "drums" &&
                    !ChartPartsCheck.Has(job.Found, part));
                if (missing.Count > 0)
                {
                    string names = missing.Count == 2
                        ? Localize.KeyFormat(KEY + "Or", Name(missing[0]), Name(missing[1]))
                        : Name(missing[0]);
                    lines.Add(Localize.KeyFormat(KEY + "Supplement", names));
                }
            }
            return string.Join("\n", lines);
        }

        /// <summary>The main parts in the file; when it has none of them, whatever else it has.</summary>
        private static string FoundNames(ChartDownloadJob job)
        {
            var main = ChartPartsCheck.Main(part => ChartPartsCheck.Has(job.Found, part));
            return Names(main.Count > 0 ? main : job.Found.Keys.Where(part => ChartPartsCheck.Has(job.Found, part)));
        }

        private static string Names(IEnumerable<string> parts) => Localize.List(parts.Select(Name));

        private static string Name(string part) => Localize.Key("Menu.Downloads.PartName." + part).ToLowerInvariant();
    }
}
