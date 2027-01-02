using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace YARG.Downloads
{
    /// <summary>
    /// Request/response format of RhythmVerse's song list (https://rhythmverse.co), the endpoint the site's
    /// own song browser calls (it has no documented API). Pure C# (no Unity), so it can be checked outside
    /// the editor. Every form field below was checked against the live server, which rejects unknown fields
    /// ("Parameter 'x' is not accepted at this path"):
    /// <list type="bullet">
    /// <item>POST /api/yarg/songfiles/list (no text) or /api/yarg/songfiles/search/live (with "text"; list
    /// refuses text). The "yarg" path segment limits results to YARG-compatible files.</item>
    /// <item>data_type=full, page (1-based), records (per page).</item>
    /// <item>sort[0][sort_by] = update_date | downloads | title | artist | length | author | release_date,
    /// sort[0][sort_order] = ASC | DESC.</item>
    /// <item>instrument[] = guitar | bass | drums | keys | vocals | ... (several are ANDed).</item>
    /// <item>tierinstrument[] + tier[] = 1..7: difficulty tier of an instrument (several tiers are ORed,
    /// several instruments ANDed).</item>
    /// <item>song_length[] = short_range (&lt;3 min) | medium_range (3-5) | long_range (5-7) |
    /// extralong_range (7-10) | epic_range (10+), ORed.</item>
    /// </list>
    /// </summary>
    public static class RhythmVerseProtocol
    {
        public const string SITE        = "https://rhythmverse.co";
        public const string LIST_URL    = SITE + "/api/yarg/songfiles/list";
        public const string SEARCH_URL  = SITE + "/api/yarg/songfiles/search/live";
        public const int    PER_PAGE    = 25;

        /// <summary>RhythmVerse length buckets, in minutes ([Min, Max), Max null = open).</summary>
        private static readonly (string Value, double Min, double? Max)[] LengthRanges =
        {
            ("short_range", 0, 3),
            ("medium_range", 3, 5),
            ("long_range", 5, 7),
            ("extralong_range", 7, 10),
            ("epic_range", 10, null),
        };

        /// <summary>The file's diff_* fields we show, in display order, with our part ids.</summary>
        private static readonly (string Field, string Part)[] PartFields =
        {
            ("diff_guitar", "guitar"),
            ("diff_guitar_coop", "guitar_coop"),
            ("diff_rhythm", "rhythm"),
            ("diff_bass", "bass"),
            ("diff_drums", "drums"),
            ("diff_keys", "keys"),
            ("diff_proguitar", "proguitar"),
            ("diff_probass", "probass"),
            ("diff_prokeys", "prokeys"),
            ("diff_guitarghl", "guitarghl"),
            ("diff_bassghl", "bassghl"),
            ("diff_vocals", "vocals"),
            ("diff_band", "band"),
        };

        public static string GetSearchUrl(ChartSearchQuery query) => query.HasText ? SEARCH_URL : LIST_URL;

        /// <summary>The form fields for <paramref name="query"/>, in order (keys may repeat).</summary>
        public static List<KeyValuePair<string, string>> BuildForm(ChartSearchQuery query)
        {
            var form = new List<KeyValuePair<string, string>>();
            void Add(string key, string value) => form.Add(new KeyValuePair<string, string>(key, value));

            Add("data_type", "full");
            Add("page", Math.Max(1, query.Page).ToString(CultureInfo.InvariantCulture));
            Add("records", PER_PAGE.ToString(CultureInfo.InvariantCulture));

            if (query.HasText)
            {
                Add("text", query.Text.Trim());
            }

            var sort = SortValue(query);
            if (sort != null)
            {
                Add("sort[0][sort_by]", sort.Value.By);
                Add("sort[0][sort_order]", sort.Value.Order);
            }

            string instrument = InstrumentValue(query.Instrument);
            if (instrument != null)
            {
                Add("instrument[]", instrument);

                if (query.MinDifficulty.HasValue || query.MaxDifficulty.HasValue)
                {
                    // Tiers are 1..7 for intensity 0..6
                    int min = Math.Clamp(query.MinDifficulty ?? 0, 0, 6);
                    int max = Math.Clamp(query.MaxDifficulty ?? 6, 0, 6);
                    Add("tierinstrument[]", instrument);
                    for (int intensity = min; intensity <= max; intensity++)
                    {
                        Add("tier[]", (intensity + 1).ToString(CultureInfo.InvariantCulture));
                    }
                }
            }

            foreach (string range in LengthValues(query, out _))
            {
                Add("song_length[]", range);
            }

            return form;
        }

        public static byte[] EncodeForm(IEnumerable<KeyValuePair<string, string>> form)
        {
            var sb = new StringBuilder();
            foreach (var pair in form)
            {
                if (sb.Length > 0) sb.Append('&');
                sb.Append(Uri.EscapeDataString(pair.Key)).Append('=').Append(Uri.EscapeDataString(pair.Value));
            }
            return Encoding.UTF8.GetBytes(sb.ToString());
        }

        /// <summary>Localization keys (under Menu.Downloads.) for filters applied only approximately or not at all.</summary>
        public static List<string> GetQueryNotes(ChartSearchQuery query)
        {
            var notes = new List<string>();
            if ((query.MinDifficulty.HasValue || query.MaxDifficulty.HasValue) &&
                InstrumentValue(query.Instrument) == null)
            {
                notes.Add("DifficultyNeedsInstrument");
            }

            LengthValues(query, out bool exact);
            if (!exact)
            {
                notes.Add("LengthApproximate");
            }

            if (query.TextField != ChartTextField.Any)
            {
                notes.Add("TextFieldIgnored");
            }

            return notes;
        }

        private static (string By, string Order)? SortValue(ChartSearchQuery query)
        {
            return query.Sort switch
            {
                ChartSort.Newest    => ("update_date", "DESC"),
                ChartSort.Downloads => ("downloads", "DESC"),
                ChartSort.Title     => ("title", "ASC"),
                ChartSort.Artist    => ("artist", "ASC"),
                // Like the site: newest first, unless searching (then the server's relevance order)
                _                   => query.HasText ? null : ("update_date", "DESC"),
            };
        }

        public static string InstrumentValue(ChartInstrumentFilter filter)
        {
            return filter switch
            {
                ChartInstrumentFilter.Guitar => "guitar",
                ChartInstrumentFilter.Bass   => "bass",
                ChartInstrumentFilter.Drums  => "drums",
                ChartInstrumentFilter.Keys   => "keys",
                _                            => null,
            };
        }

        /// <summary>
        /// The length buckets overlapping the query's range; <paramref name="exact"/> is false when their union
        /// is wider than asked (e.g. "5-8 min" becomes 5-10).
        /// </summary>
        private static List<string> LengthValues(ChartSearchQuery query, out bool exact)
        {
            var result = new List<string>();
            exact = true;
            if (!query.MinLengthMinutes.HasValue && !query.MaxLengthMinutes.HasValue)
            {
                return result;
            }

            double min = query.MinLengthMinutes ?? 0;
            double max = query.MaxLengthMinutes ?? double.PositiveInfinity;
            double coveredMin = double.PositiveInfinity, coveredMax = 0;

            foreach (var range in LengthRanges)
            {
                double rangeMax = range.Max ?? double.PositiveInfinity;
                if (range.Min < max && rangeMax > min)
                {
                    result.Add(range.Value);
                    coveredMin = Math.Min(coveredMin, range.Min);
                    coveredMax = Math.Max(coveredMax, rangeMax);
                }
            }

            exact = result.Count > 0 && coveredMin >= min && coveredMax <= max;
            return result;
        }

        public static ChartSearchPage ParseSearchResponse(string json, int requestedPage)
        {
            JObject root;
            try
            {
                root = JObject.Parse(json);
            }
            catch (JsonException ex)
            {
                throw new ChartSourceException("RhythmVerse sent a response that could not be read.", ex);
            }

            if (Str(root, "status") != "success")
            {
                string message = root["error"] is JObject error ? Str(error, "message") : string.Empty;
                throw new ChartSourceException(message.Length > 0
                    ? $"RhythmVerse refused the search: {message}"
                    : "RhythmVerse refused the search.");
            }

            var data = root["data"] as JObject;
            var charts = new List<RemoteChart>();

            // "songs" is false (not an empty array) when nothing matches
            if (data?["songs"] is JArray songs)
            {
                foreach (var token in songs)
                {
                    if (token is JObject song && ParseSong(song) is { } chart)
                    {
                        charts.Add(chart);
                    }
                }
            }

            var records = data?["records"] as JObject;
            var pagination = data?["pagination"] as JObject;
            return new ChartSearchPage
            {
                Charts  = charts,
                Found   = (int) (records != null ? Long(records, "total_filtered") ?? charts.Count : charts.Count),
                Page    = (int) (pagination != null ? Long(pagination, "page") ?? requestedPage : requestedPage),
                PerPage = PER_PAGE,
            };
        }

        private static RemoteChart ParseSong(JObject song)
        {
            if (song["data"] is not JObject data || song["file"] is not JObject file)
            {
                return null;
            }

            string id = Str(file, "file_id");
            if (id.Length == 0)
            {
                return null;
            }

            // Only the file's own record: song["data"] is shared by every file of the song, whatever parts they have
            int vocals = Vocals(file, data, out bool vocalsLikely);
            var parts = new List<ChartPartDifficulty>();
            foreach (var (field, part) in PartFields)
            {
                int intensity = part == "vocals" ? vocals : Intensity(file, field);
                if (intensity >= 0)
                {
                    parts.Add(new ChartPartDifficulty(part, intensity));
                }
            }

            string charter = file["author"] is JObject author ? Html(Str(author, "name")) : string.Empty;
            if (charter.Length == 0)
            {
                charter = Html(Str(file, "charter"));
            }

            string fileName = Html(Str(file, "file_name"));
            string gameFormat = Str(file, "gameformat");
            var links = RhythmVerseLinks.Resolve(Str(file, "download_url"), Str(file, "external_url"),
                Str(file, "file_url_full"));

            long? seconds = Long(data, "song_length");
            if (seconds is not > 0) seconds = Long(file, "song_length");
            long? size = Long(file, "size");
            long? year = Long(data, "year");
            string art = Str(file, "album_art");
            if (art.Length == 0) art = Str(data, "album_art");

            return new RemoteChart
            {
                Id            = id,
                Name          = Html(Str(data, "title")),
                Artist        = Html(Str(data, "artist")),
                Album         = Html(Str(data, "album")),
                Genre         = Html(Str(data, "genre")),
                Year          = year is > 0 ? year.Value.ToString(CultureInfo.InvariantCulture) : string.Empty,
                Charter       = charter,
                AlbumArtId    = RhythmVerseLinks.Absolute(art) ?? string.Empty,
                LengthMs      = seconds is > 0 ? seconds * 1000 : null,
                Parts         = parts,
                PartsOrigin   = ChartPartsOrigin.Listed,
                VocalsLikely  = vocalsLikely,
                DiffGuitar    = Intensity(file, "diff_guitar"),
                DiffBass      = Intensity(file, "diff_bass"),
                DiffDrums     = Intensity(file, "diff_drums"),
                DiffKeys      = Intensity(file, "diff_keys"),
                DiffVocals    = vocals,
                DownloadUrl   = links.DownloadUrl,
                BrowserUrl    = links.BrowserUrl,
                CanDownload   = links.DownloadUrl != null,
                Host          = links.Host,
                ExpectedKind  = ExpectedKind(fileName, links.DownloadUrl, gameFormat),
                FormatLabel   = FormatLabel(gameFormat),
                SizeBytes     = size is > 0 ? size : null,
            };
        }

        /// <summary>From the file name or URL extension; extension-less Rock Band files are CON packages.</summary>
        private static ChartFileKind ExpectedKind(string fileName, string url, string gameFormat)
        {
            foreach (string name in new[] { fileName, url })
            {
                if (string.IsNullOrEmpty(name)) continue;
                string lower = name.ToLowerInvariant();
                int query = lower.IndexOf('?');
                if (query >= 0) lower = lower.Substring(0, query);

                if (lower.EndsWith(".zip")) return ChartFileKind.Zip;
                if (lower.EndsWith(".sng")) return ChartFileKind.Sng;
                if (lower.EndsWith(".rar")) return ChartFileKind.Rar;
                if (lower.EndsWith(".7z")) return ChartFileKind.SevenZip;
            }

            return gameFormat.StartsWith("rb", StringComparison.OrdinalIgnoreCase) || gameFormat == "tbrbxbox"
                ? ChartFileKind.Con
                : ChartFileKind.Zip;
        }

        private static string FormatLabel(string gameFormat)
        {
            return gameFormat switch
            {
                "rb3xbox"  => "Rock Band 3 (CON)",
                "rb3"      => "Rock Band 3",
                "rb2xbox"  => "Rock Band 2 (CON)",
                "tbrbxbox" => "The Beatles: Rock Band (CON)",
                "ch"       => "Clone Hero",
                "chm"      => "Clone Hero",
                "yarg"     => "YARG",
                "ps"       => "Phase Shift",
                "rv"       => "RhythmVerse",
                ""         => string.Empty,
                _          => gameFormat,
            };
        }

        /// <summary>
        /// RhythmVerse tiers: null/-1 = missing, 0 = no part, 1..7 = intensity 0..6 (7 shows as the devil tier).
        /// Returns the intensity, or -1 when the chart lacks the part.
        /// </summary>
        private static int Intensity(JObject obj, string key)
        {
            long? tier = Long(obj, key);
            return tier is >= 1 and <= 7 ? (int) tier.Value - 1 : -1;
        }

        /// <summary>
        /// The intensity of the vocals, or -1. The site marks nearly every Clone Hero file "vocals_lyrics_only", sung or
        /// not. Among those, files counted on 2027-01-01 had sung notes when a level was given (by the file, else by
        /// the song) and guitar, bass and drums were there too (8 of 9), and seldom otherwise (3 of 23).
        /// </summary>
        private static int Vocals(JObject file, JObject song, out bool likely)
        {
            likely = false;
            if (Long(file, "vocals_lyrics_only") is not 1) return Intensity(file, "diff_vocals");

            int intensity = Intensity(Long(file, "diff_vocals") is null ? song : file, "diff_vocals");
            likely = intensity >= 0 && Intensity(file, "diff_guitar") >= 0 && Intensity(file, "diff_bass") >= 0 &&
                Intensity(file, "diff_drums") >= 0;
            return likely ? intensity : -1;
        }

        private static string Html(string s) => string.IsNullOrEmpty(s) ? string.Empty : WebUtility.HtmlDecode(s).Trim();

        private static string Str(JObject obj, string key)
        {
            var token = obj[key];
            return token == null || token.Type is JTokenType.Null or JTokenType.Boolean ? string.Empty : token.ToString();
        }

        /// <summary>Numbers arrive as numbers or as strings ("4").</summary>
        private static long? Long(JObject obj, string key)
        {
            var token = obj[key];
            if (token == null) return null;
            switch (token.Type)
            {
                case JTokenType.Integer:
                    return token.Value<long>();
                case JTokenType.Float:
                    return (long) token.Value<double>();
                case JTokenType.String:
                    return long.TryParse(token.Value<string>(), NumberStyles.Integer, CultureInfo.InvariantCulture,
                        out long value) ? value : null;
                default:
                    return null;
            }
        }
    }
}
