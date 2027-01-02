using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace YARG.Downloads
{
    /// <summary>
    /// Request/response format of the Encore chart index (https://www.enchor.us), as used by the
    /// open-source downloader Bridge. Pure C# (no Unity), so it can be checked outside the editor.
    /// </summary>
    public static class EncoreProtocol
    {
        public const string SEARCH_URL          = "https://api.enchor.us/search";
        public const string ADVANCED_SEARCH_URL = "https://api.enchor.us/search/advanced";
        public const string FILES_URL           = "https://files.enchor.us/";
        public const int    PER_PAGE            = 25;

        /// <summary>
        /// Every diff_* field Encore reports, in display order. They are what the charter typed into song.ini, which
        /// can name parts the chart doesn't have: see <see cref="PartDifficulty"/>.
        /// </summary>
        public static readonly string[] PartFields =
        {
            "guitar", "guitar_coop", "rhythm", "bass", "drums", "drums_real", "keys",
            "guitarghl", "guitar_coop_ghl", "rhythm_ghl", "bassghl", "vocals", "band",
        };

        /// <summary>
        /// Encore's own "source" tag for API clients. Verified accepted by the server; we never claim to be
        /// Bridge or the website.
        /// </summary>
        public const string SOURCE_TAG = "api";

        /// <summary>
        /// The quick search matches text across every field but takes no ranges; the advanced search takes
        /// difficulty (intensity) and length ranges but matches text per field (name, artist, charter...).
        /// So: advanced when the text targets one field, or when ranges are set and there is no text.
        /// </summary>
        public static bool UsesAdvancedSearch(ChartSearchQuery query)
        {
            return query.TextField != ChartTextField.Any || (query.HasRangeFilters && !query.HasText);
        }

        /// <summary>True when the query's difficulty/length ranges can't be applied (quick search with text).</summary>
        public static bool RangesIgnored(ChartSearchQuery query)
        {
            return query.HasRangeFilters && !UsesAdvancedSearch(query);
        }

        public static string GetSearchUrl(ChartSearchQuery query)
        {
            return UsesAdvancedSearch(query) ? ADVANCED_SEARCH_URL : SEARCH_URL;
        }

        public static string BuildSearchBody(ChartSearchQuery query)
        {
            return UsesAdvancedSearch(query) ? BuildAdvancedBody(query) : BuildQuickBody(query);
        }

        /// <summary>
        /// Body for <see cref="ADVANCED_SEARCH_URL"/>, shaped like the enchor.us advanced search form.
        /// Lengths are in MINUTES (the server rejects values above ~35791, i.e. int.MaxValue ms in minutes);
        /// intensity applies to the chosen instrument, or to any part when the instrument is null.
        /// </summary>
        private static string BuildAdvancedBody(ChartSearchQuery query)
        {
            string text = query.HasText ? query.Text.Trim() : string.Empty;

            JObject Field(ChartTextField field) => new()
            {
                ["value"]   = query.TextField == field ? text : string.Empty,
                ["exact"]   = false,
                ["exclude"] = false,
            };

            JObject Empty() => new() { ["value"] = string.Empty, ["exact"] = false, ["exclude"] = false };

            JToken Num(double? value) => value.HasValue ? new JValue(value.Value) : JValue.CreateNull();
            JToken Int(int? value) => value.HasValue ? new JValue(value.Value) : JValue.CreateNull();

            var body = new JObject
            {
                ["instrument"]         = InstrumentValue(query.Instrument) is { } inst ? new JValue(inst) : JValue.CreateNull(),
                ["difficulty"]         = JValue.CreateNull(),
                ["drumType"]           = JValue.CreateNull(),
                ["drumsReviewed"]      = false,
                ["sort"]               = JValue.CreateNull(),
                ["source"]             = SOURCE_TAG,
                ["per_page"]           = PER_PAGE,
                ["page"]               = Math.Max(1, query.Page),
                ["name"]               = Field(ChartTextField.Name),
                ["artist"]             = Field(ChartTextField.Artist),
                ["album"]              = Empty(),
                ["genre"]              = Empty(),
                ["year"]               = Empty(),
                ["charter"]            = Field(ChartTextField.Charter),
                ["minLength"]          = Num(query.MinLengthMinutes),
                ["maxLength"]          = Num(query.MaxLengthMinutes),
                ["minIntensity"]       = Int(query.MinDifficulty),
                ["maxIntensity"]       = Int(query.MaxDifficulty),
                ["minAverageNPS"]      = JValue.CreateNull(),
                ["maxAverageNPS"]      = JValue.CreateNull(),
                ["minMaxNPS"]          = JValue.CreateNull(),
                ["maxMaxNPS"]          = JValue.CreateNull(),
                ["minYear"]            = JValue.CreateNull(),
                ["maxYear"]            = JValue.CreateNull(),
                ["modifiedAfter"]      = JValue.CreateNull(),
                ["hash"]               = string.Empty,
                ["trackHash"]          = string.Empty,
                ["hasSoloSections"]    = JValue.CreateNull(),
                ["hasForcedNotes"]     = JValue.CreateNull(),
                ["hasOpenNotes"]       = JValue.CreateNull(),
                ["hasTapNotes"]        = JValue.CreateNull(),
                ["hasLyrics"]          = JValue.CreateNull(),
                ["hasVocals"]          = JValue.CreateNull(),
                ["hasRollLanes"]       = JValue.CreateNull(),
                ["has2xKick"]          = JValue.CreateNull(),
                ["hasIssues"]          = JValue.CreateNull(),
                ["hasVideoBackground"] = JValue.CreateNull(),
                ["modchart"]           = JValue.CreateNull(),
            };

            return body.ToString(Formatting.None);
        }

        private static string BuildQuickBody(ChartSearchQuery query)
        {
            string text = query.HasText ? query.Text.Trim() : "*";

            var body = new JObject
            {
                ["search"]        = text,
                ["per_page"]      = PER_PAGE,
                ["page"]          = Math.Max(1, query.Page),
                ["instrument"]    = InstrumentValue(query.Instrument) is { } inst ? new JValue(inst) : JValue.CreateNull(),
                ["difficulty"]    = JValue.CreateNull(),
                ["drumType"]      = JValue.CreateNull(),
                ["drumsReviewed"] = false,
                ["sort"]          = JValue.CreateNull(),
                ["source"]        = SOURCE_TAG,
            };

            return body.ToString(Formatting.None);
        }

        /// <summary>
        /// Instrument names the server accepts (anything else is a 400). Vocals is not filterable server-side.
        /// </summary>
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

        public static ChartSearchPage ParseSearchResponse(string json, int requestedPage)
        {
            JObject root;
            try
            {
                root = JObject.Parse(json);
            }
            catch (JsonException ex)
            {
                throw new ChartSourceException("The chart server sent a response that could not be read.", ex);
            }

            var charts = new List<RemoteChart>();
            if (root["data"] is JArray data)
            {
                foreach (var token in data)
                {
                    if (token is not JObject item) continue;

                    string md5 = Str(item, "md5");
                    if (!IsMd5(md5)) continue;

                    var notes = item["notesData"] as JObject;
                    var parts = new List<ChartPartDifficulty>();
                    foreach (string part in PartFields)
                    {
                        int difficulty = PartDifficulty(item, notes, part);
                        if (difficulty >= 0)
                        {
                            parts.Add(new ChartPartDifficulty(part, difficulty));
                        }
                    }

                    string art = Str(item, "albumArtMd5");

                    charts.Add(new RemoteChart
                    {
                        Id                 = md5.ToLowerInvariant(),
                        Name               = Str(item, "name"),
                        Artist             = Str(item, "artist"),
                        Album              = Str(item, "album"),
                        Charter            = Str(item, "charter"),
                        Genre              = Str(item, "genre"),
                        Year               = Str(item, "year"),
                        AlbumArtId         = IsMd5(art) ? art.ToLowerInvariant() : string.Empty,
                        Parts              = parts,
                        PartsOrigin        = notes?["instruments"] is JArray
                            ? ChartPartsOrigin.Counted
                            : ChartPartsOrigin.Listed,
                        LengthMs           = Long(item, "song_length"),
                        DiffGuitar         = PartDifficulty(item, notes, "guitar"),
                        DiffBass           = PartDifficulty(item, notes, "bass"),
                        DiffDrums          = PartDifficulty(item, notes, "drums"),
                        DiffKeys           = PartDifficulty(item, notes, "keys"),
                        DiffVocals         = PartDifficulty(item, notes, "vocals"),
                        HasVideoBackground = item["hasVideoBackground"]?.Type == JTokenType.Boolean
                            && item["hasVideoBackground"].Value<bool>(),
                    });
                }
            }

            return new ChartSearchPage
            {
                Charts  = charts,
                Found   = (int) (Long(root, "found") ?? charts.Count),
                Page    = (int) (Long(root, "page") ?? requestedPage),
                PerPage = PER_PAGE,
            };
        }

        /// <summary>
        /// The .sng download URL. "_novideo" variants exist only for charts that have a video background
        /// (the server 404s otherwise), so only request it then. Skipping the video saves a lot of space.
        /// </summary>
        public static string GetDownloadUrl(RemoteChart chart)
        {
            if (!IsMd5(chart.Id))
                throw new ChartSourceException("This chart has no valid download id.");

            return FILES_URL + chart.Id + (chart.HasVideoBackground ? "_novideo.sng" : ".sng");
        }

        /// <summary>
        /// Album art, a ~512x512 image (often a PNG despite the .jpg name; Texture2D.LoadImage takes either),
        /// or null when the chart has none.
        /// </summary>
        public static string GetAlbumArtUrl(RemoteChart chart)
        {
            return IsMd5(chart.AlbumArtId) ? FILES_URL + chart.AlbumArtId + ".jpg" : null;
        }

        public static bool IsMd5(string s)
        {
            if (s == null || s.Length != 32) return false;
            foreach (char c in s)
            {
                bool hex = c is >= '0' and <= '9' or >= 'a' and <= 'f' or >= 'A' and <= 'F';
                if (!hex) return false;
            }
            return true;
        }

        /// <summary>
        /// The part's difficulty, or -1 when the chart lacks it. Encore also scans the notes themselves
        /// (notesData), and that decides which parts there are: one needs <see cref="ChartPartsCheck.ENOUGH"/> notes,
        /// as a few stray ones are often left behind. A part without a stated difficulty gets 0.
        /// </summary>
        private static int PartDifficulty(JObject item, JObject notes, string part)
        {
            int stated = Diff(item, "diff_" + part);
            if (part == "band" || notes?["instruments"] is not JArray instruments) return stated;

            bool Has(string instrument)
            {
                foreach (var token in instruments)
                {
                    if (token.ToString() == instrument) return Enough(notes, instrument);
                }
                return false;
            }

            bool charted = part switch
            {
                "vocals"     => notes["hasVocals"]?.Type == JTokenType.Boolean && notes["hasVocals"].Value<bool>(),
                "drums_real" => stated >= 0 && Has("drums"),
                _            => Has(part.Replace("_", string.Empty)),
            };
            return charted ? Math.Max(stated, 0) : -1;
        }

        /// <summary>Whether the instrument's fullest difficulty has enough notes; true when Encore gives no count.</summary>
        private static bool Enough(JObject notes, string instrument)
        {
            long? most = null;
            if (notes["noteCounts"] is JArray counts)
            {
                foreach (var token in counts)
                {
                    if (token is JObject entry && Str(entry, "instrument") == instrument &&
                        Long(entry, "count") is { } count)
                    {
                        most = Math.Max(most ?? 0, count);
                    }
                }
            }
            return most is null or >= ChartPartsCheck.ENOUGH;
        }

        private static string Str(JObject obj, string key)
        {
            var token = obj[key];
            return token == null || token.Type == JTokenType.Null ? string.Empty : token.ToString();
        }

        private static long? Long(JObject obj, string key)
        {
            var token = obj[key];
            if (token == null) return null;
            if (token.Type is JTokenType.Integer) return token.Value<long>();
            if (token.Type is JTokenType.Float) return (long) token.Value<double>();
            return null;
        }

        private static int Diff(JObject obj, string key)
        {
            long? value = Long(obj, key);
            return value is >= 0 and <= 100 ? (int) value.Value : -1;
        }
    }
}
