using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace YARG.Song.Recommendations
{
    /// <summary>
    /// The song key used by <c>similarity.json</c>, ported exactly from <c>rhythm_gen/music_meta.py</c>
    /// (<c>key_text</c> / <c>song_key</c>) in the tool that builds the file.
    /// </summary>
    /// <remarks>
    /// <c>key_text</c>:
    /// 1. strip the trailing tag of a generated chart, "(v/g/d) (HH:MM MM/DD)" or the older "HH:MM MM/DD" (then trim);
    /// 2. Unicode NFKD, drop combining marks (accents), lowercase;
    /// 3. "&amp;" becomes " and ";
    /// 4. every run of characters other than [0-9a-z] becomes one space;
    /// 5. trim. Brackets are not removed: "Song (Live)" keys as "song live".
    /// </remarks>
    public static class SongKey
    {
        private static readonly Regex TimestampTag = new(@"(?:\s*\([vgdbk](?:/[vgdbk])*\))?\s+\(?\d{1,2}:\d{2}\s+\d{1,2}/\d{1,2}\)?\s*$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex NonAlphanumeric = new("[^0-9a-z]+",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        public static string StripTimestampTag(string name)
        {
            return TimestampTag.Replace(name ?? string.Empty, string.Empty).Trim();
        }

        public static string KeyText(string text)
        {
            string t = StripTimestampTag(text).Normalize(NormalizationForm.FormKD);

            var builder = new StringBuilder(t.Length);
            foreach (char c in t)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
                {
                    continue;
                }

                builder.Append(c);
            }

            t = builder.ToString().ToLowerInvariant().Replace("&", " and ");
            return NonAlphanumeric.Replace(t, " ").Trim();
        }

        public static string Of(string artist, string name)
        {
            return KeyText(artist) + "|" + KeyText(name);
        }
    }
}
