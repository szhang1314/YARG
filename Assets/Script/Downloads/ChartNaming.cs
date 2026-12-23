using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace YARG.Downloads
{
    /// <summary>
    /// File naming and library-matching helpers. Pure C# (no Unity).
    /// </summary>
    public static class ChartNaming
    {
        private const int MAX_BASE_NAME_LENGTH = 150;

        private static readonly Regex RichTextTag = new("<[^<>]*>", RegexOptions.Compiled);

        /// <summary>
        /// "Artist - Name (Charter).sng", with characters Windows can't store replaced.
        /// </summary>
        public static string MakeFileName(RemoteChart chart, string extension = ".sng")
        {
            string artist  = Clean(chart.Artist);
            string name    = Clean(chart.Name);
            string charter = Clean(chart.Charter);

            var sb = new StringBuilder();
            sb.Append(artist.Length > 0 ? artist : "Unknown Artist");
            sb.Append(" - ");
            sb.Append(name.Length > 0 ? name : "Unknown Song");
            if (charter.Length > 0)
            {
                sb.Append(" (").Append(charter).Append(')');
            }

            string baseName = SanitizeFileName(sb.ToString());
            if (baseName.Length > MAX_BASE_NAME_LENGTH)
            {
                baseName = baseName.Substring(0, MAX_BASE_NAME_LENGTH).TrimEnd(' ', '.');
            }
            if (baseName.Length == 0)
            {
                baseName = chart.Id;
            }

            return baseName + extension;
        }

        public static string SanitizeFileName(string name)
        {
            var invalid = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder(name.Length);
            foreach (char c in name)
            {
                // Also replace the characters Windows rejects even where the running OS allows them
                bool bad = c < 32 || Array.IndexOf(invalid, c) >= 0 || "<>:\"/\\|?*".IndexOf(c) >= 0;
                sb.Append(bad ? '_' : c);
            }

            // Windows strips trailing dots/spaces, which would make the name not round-trip
            string result = Regex.Replace(sb.ToString(), @"\s+", " ").Trim().TrimEnd('.', ' ');

            // Reserved device names (CON, NUL, COM1...) can't be file names on Windows
            string stem = result.Split('.')[0].ToUpperInvariant();
            if (stem is "CON" or "PRN" or "AUX" or "NUL" ||
                (stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && char.IsDigit(stem[3])))
            {
                result = "_" + result;
            }

            return result;
        }

        /// <summary>
        /// Strips rich text tags (charters often colour their names) and surrounding whitespace.
        /// </summary>
        public static string Clean(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            return RichTextTag.Replace(s, string.Empty).Trim();
        }

        /// <summary>
        /// Loose comparison key: no rich text, no accents, case-folded, letters and digits only.
        /// "Guns N' Roses" and "guns n roses" give the same key.
        /// </summary>
        public static string MatchKey(string s)
        {
            string decomposed = Clean(s).Normalize(NormalizationForm.FormD);
            var sb = new StringBuilder(decomposed.Length);
            foreach (char c in decomposed)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
                if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
            }
            return sb.ToString();
        }

        public static string SongKey(string artist, string name)
        {
            return MatchKey(artist) + "\n" + MatchKey(name);
        }

        public static string FormatLength(long? milliseconds)
        {
            if (milliseconds is not > 0) return "--:--";
            var t = TimeSpan.FromMilliseconds(milliseconds.Value);
            return t.TotalHours >= 1
                ? $"{(int) t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}"
                : $"{t.Minutes}:{t.Seconds:00}";
        }
    }
}
