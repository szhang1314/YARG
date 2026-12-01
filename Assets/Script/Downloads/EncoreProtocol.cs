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
        public const string SEARCH_URL = "https://api.enchor.us/search";
        public const string FILES_URL  = "https://files.enchor.us/";
        public const int    PER_PAGE   = 25;

        /// <summary>
        /// Encore's own "source" tag for API clients. Verified accepted by the server; we never claim to be
        /// Bridge or the website.
        /// </summary>
        public const string SOURCE_TAG = "api";

        public static string BuildSearchBody(ChartSearchQuery query)
        {
            string text = string.IsNullOrWhiteSpace(query.Text) ? "*" : query.Text.Trim();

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

                    charts.Add(new RemoteChart
                    {
                        Id                 = md5.ToLowerInvariant(),
                        Name               = Str(item, "name"),
                        Artist             = Str(item, "artist"),
                        Album              = Str(item, "album"),
                        Charter            = Str(item, "charter"),
                        LengthMs           = Long(item, "song_length"),
                        DiffGuitar         = Diff(item, "diff_guitar"),
                        DiffBass           = Diff(item, "diff_bass"),
                        DiffDrums          = Diff(item, "diff_drums"),
                        DiffKeys           = Diff(item, "diff_keys"),
                        DiffVocals         = Diff(item, "diff_vocals"),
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
