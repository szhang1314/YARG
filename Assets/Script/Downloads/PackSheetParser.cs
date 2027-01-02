using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Newtonsoft.Json;

namespace YARG.Downloads
{
    /// <summary>One link of the packs sheet.</summary>
    public sealed class PackLink
    {
        public string Name = string.Empty;
        /// <summary>Context from the same row or its column heading, e.g. "June 2018" or "Extra Content".</summary>
        public string Detail = string.Empty;
        public string Url = string.Empty;

        /// <summary>
        /// What the sheet says about the parts, e.g. "Guitar &amp; Drums" of "Alt Quest [Guitar &amp; Drums]", or null. Taken
        /// from the name, so a list saved by an older version has it too.
        /// </summary>
        [JsonIgnore]
        public string PartsNote => PackSheetParser.PartsNote(Name);
    }

    /// <summary>A section (a big heading on the sheet) and its links.</summary>
    public sealed class PackSection
    {
        /// <summary>Empty for the loose links at the top of a tab (tips, other sites).</summary>
        public string Name = string.Empty;
        /// <summary>The sheet tab it is on.</summary>
        public string Tab = string.Empty;
        public List<PackLink> Packs = new();
    }

    public sealed class PackSheet
    {
        public DateTime FetchedUtc;
        public List<PackSection> Sections = new();

        public int PackCount
        {
            get
            {
                int count = 0;
                foreach (var section in Sections) count += section.Packs.Count;
                return count;
            }
        }
    }

    /// <summary>
    /// Reads the community "Clone Hero Songs, Setlists, and Backgrounds/Highways Master List" Google Sheet from
    /// its public HTML view (htmlview/sheet?gid=...), which, unlike the CSV export, keeps the cell hyperlinks.
    /// The sheet is a section-per-column layout, not a table:
    /// <list type="bullet">
    /// <item>Section headings are large (16pt+), unlinked cells, possibly spanning columns (e.g. "Guitar Hero"
    /// over four columns, "Community Setlists &amp; Packs"); a section owns its columns down to the next heading
    /// that overlaps them ("Rock Band" under "Guitar Hero").</item>
    /// <item>A row inside a section whose cells are all unlinked is a column-heading row ("Main Setlist | DLC |
    /// Extra Content", "Artist | Album | Charter", "Multi-Instrument").</item>
    /// <item>Every other linked cell is a pack. Unlinked cells on its row are its detail ("June 2018";
    /// "100 gecs · Raspberriel"); a link under a column heading, on a row that starts with a linked cell,
    /// is named after that cell ("Guitar Hero II: DLC").</item>
    /// </list>
    /// Pure C# (no Unity).
    /// </summary>
    public static class PackSheetParser
    {
        private const float SECTION_FONT_PT = 16f;

        private static readonly Regex StyleRule = new(@"\.(s\d+)\s*\{([^}]*)\}", RegexOptions.Compiled);
        private static readonly Regex FontSize = new(@"font-size:\s*(\d+(?:\.\d+)?)pt", RegexOptions.Compiled);
        private static readonly Regex Row = new(@"<tr[^>]*>(.*?)</tr>", RegexOptions.Compiled | RegexOptions.Singleline);
        private static readonly Regex Cell = new(@"<(td|th)([^>]*)>(.*?)</\1>",
            RegexOptions.Compiled | RegexOptions.Singleline);
        private static readonly Regex Href = new(@"<a\b[^>]*\bhref=""([^""]*)""", RegexOptions.Compiled);
        private static readonly Regex Tag = new(@"<[^>]+>", RegexOptions.Compiled);
        private static readonly Regex LineBreak = new(@"<br\s*/?>", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex Spaces = new(@"\s+", RegexOptions.Compiled);
        private static readonly Regex EndNote = new(@"\[([^\]]+)\]\s*$", RegexOptions.Compiled);
        private static readonly Regex TabItem = new(@"items\.push\(\{name:\s*""((?:[^""\\]|\\.)*)"",[^}]*?gid:\s*""(\d+)""",
            RegexOptions.Compiled);

        private sealed class GridCell
        {
            public int Row, Col, ColSpan, RowSpan;
            public string Text;
            public string Url;
            public float FontPt;
        }

        /// <summary>The (name, gid) of each tab, from the sheet's htmlview page.</summary>
        public static List<(string Name, string Gid)> ParseTabs(string htmlView)
        {
            var tabs = new List<(string, string)>();
            foreach (Match match in TabItem.Matches(htmlView))
            {
                string name = Regex.Unescape(match.Groups[1].Value);
                string gid = match.Groups[2].Value;
                if (!tabs.Exists(t => t.Item2 == gid))
                {
                    tabs.Add((name, gid));
                }
            }
            return tabs;
        }

        /// <summary>Sections of one tab (from htmlview/sheet?headers=false&amp;gid=...).</summary>
        public static List<PackSection> ParseTab(string html, string tabName)
        {
            var fonts = ParseFonts(html);
            var cells = ParseGrid(html, fonts, out var origin);

            // Section headings, ordered down each column then across, the way the sheet reads
            var headings = cells.FindAll(c => c.Url == null && c.Text.Length > 0 && c.FontPt >= SECTION_FONT_PT);
            headings.Sort((a, b) => a.Col != b.Col ? a.Col.CompareTo(b.Col) : a.Row.CompareTo(b.Row));

            var sections = new List<PackSection>();
            var claimed = new HashSet<GridCell>();
            int maxRow = 0;
            foreach (var cell in cells) maxRow = Math.Max(maxRow, cell.Row + cell.RowSpan);

            foreach (var heading in headings)
            {
                int firstCol = heading.Col, lastCol = heading.Col + heading.ColSpan - 1;

                // Down to the next heading overlapping these columns
                int endRow = maxRow;
                foreach (var other in headings)
                {
                    if (other.Row > heading.Row && other.Row < endRow &&
                        other.Col <= lastCol && other.Col + other.ColSpan - 1 >= firstCol)
                    {
                        endRow = other.Row;
                    }
                }

                var section = new PackSection { Name = heading.Text, Tab = tabName };
                var columnHeadings = new Dictionary<int, string>();

                for (int row = heading.Row + heading.RowSpan; row < endRow; row++)
                {
                    var rowCells = new List<GridCell>();
                    for (int col = firstCol; col <= lastCol; col++)
                    {
                        if (origin.TryGetValue((row, col), out var cell) && cell.Text.Length > 0)
                        {
                            rowCells.Add(cell);
                        }
                    }

                    if (rowCells.Count == 0) continue;

                    if (rowCells.TrueForAll(c => c.Url == null))
                    {
                        foreach (var cell in rowCells)
                        {
                            for (int col = cell.Col; col < cell.Col + cell.ColSpan; col++)
                            {
                                columnHeadings[col] = cell.Text;
                            }
                        }
                        continue;
                    }

                    var unlinked = rowCells.FindAll(c => c.Url == null).ConvertAll(c => c.Text);
                    origin.TryGetValue((row, firstCol), out var rowStart);

                    foreach (var cell in rowCells)
                    {
                        if (cell.Url == null) continue;
                        claimed.Add(cell);

                        string name = cell.Text;
                        columnHeadings.TryGetValue(cell.Col, out string columnHeading);
                        if (rowStart != null && rowStart != cell && rowStart.Url != null && columnHeading != null)
                        {
                            name = rowStart.Text + ": " + name;
                        }

                        string detail = unlinked.Count > 0 ? string.Join(" · ", unlinked) : columnHeading ?? string.Empty;
                        if (string.Equals(detail, cell.Text, StringComparison.OrdinalIgnoreCase))
                        {
                            detail = string.Empty;
                        }

                        section.Packs.Add(new PackLink { Name = name, Detail = detail, Url = cell.Url });
                    }
                }

                if (section.Packs.Count > 0)
                {
                    sections.Add(section);
                }
            }

            // Links outside every section (tips, other sites) go first, in reading order
            var loose = new PackSection { Name = string.Empty, Tab = tabName };
            foreach (var cell in cells)
            {
                if (cell.Url != null && cell.Text.Length > 0 && !claimed.Contains(cell))
                {
                    loose.Packs.Add(new PackLink { Name = cell.Text, Url = cell.Url });
                }
            }
            if (loose.Packs.Count > 0)
            {
                sections.Insert(0, loose);
            }

            return sections;
        }

        /// <summary>The note in square brackets that ends a pack's name, or null. On the sheet it always is about the parts.</summary>
        public static string PartsNote(string name)
        {
            var match = EndNote.Match(name ?? string.Empty);
            return match.Success ? match.Groups[1].Value.Trim() : null;
        }

        /// <summary>Drops links already listed in an earlier loose section (every tab repeats the same tips).</summary>
        public static void DedupeLoose(List<PackSection> sections)
        {
            var seen = new HashSet<string>();
            foreach (var section in sections)
            {
                if (section.Name.Length > 0) continue;
                section.Packs.RemoveAll(p => !seen.Add(p.Url));
            }
            sections.RemoveAll(s => s.Packs.Count == 0);
        }

        private static Dictionary<string, float> ParseFonts(string html)
        {
            var fonts = new Dictionary<string, float>();
            foreach (Match rule in StyleRule.Matches(html))
            {
                var size = FontSize.Match(rule.Groups[2].Value);
                if (size.Success && float.TryParse(size.Groups[1].Value, NumberStyles.Float,
                    CultureInfo.InvariantCulture, out float pt))
                {
                    fonts[rule.Groups[1].Value] = pt;
                }
            }
            return fonts;
        }

        /// <summary>Every non-empty cell, with spans resolved to grid positions (row headers skipped).</summary>
        private static List<GridCell> ParseGrid(string html, Dictionary<string, float> fonts,
            out Dictionary<(int, int), GridCell> origin)
        {
            origin = new Dictionary<(int, int), GridCell>();
            var occupied = new HashSet<(int, int)>();
            var cells = new List<GridCell>();

            int start = html.IndexOf("<tbody", StringComparison.Ordinal);
            int end = html.IndexOf("</tbody>", StringComparison.Ordinal);
            if (start < 0 || end < start) return cells;
            string body = html.Substring(start, end - start);

            int rowIndex = 0;
            foreach (Match row in Row.Matches(body))
            {
                int col = 0;
                foreach (Match match in Cell.Matches(row.Groups[1].Value))
                {
                    if (match.Groups[1].Value == "th") continue; // row number header

                    while (occupied.Contains((rowIndex, col))) col++;

                    string attributes = match.Groups[2].Value;
                    int colSpan = Attribute(attributes, "colspan");
                    int rowSpan = Attribute(attributes, "rowspan");

                    for (int r = 0; r < rowSpan; r++)
                    {
                        for (int c = 0; c < colSpan; c++)
                        {
                            occupied.Add((rowIndex + r, col + c));
                        }
                    }

                    string inner = match.Groups[3].Value;
                    var cell = new GridCell
                    {
                        Row = rowIndex,
                        Col = col,
                        ColSpan = colSpan,
                        RowSpan = rowSpan,
                        Text = CellText(inner),
                        Url = CellUrl(inner),
                        FontPt = CellFont(attributes, fonts),
                    };

                    if (cell.Text.Length > 0)
                    {
                        origin[(rowIndex, col)] = cell;
                        cells.Add(cell);
                    }

                    col += colSpan;
                }

                rowIndex++;
            }

            return cells;
        }

        private static int Attribute(string attributes, string name)
        {
            var match = Regex.Match(attributes, name + @"=""(\d+)""");
            return match.Success && int.TryParse(match.Groups[1].Value, out int value) && value > 0 ? value : 1;
        }

        private static float CellFont(string attributes, Dictionary<string, float> fonts)
        {
            var match = Regex.Match(attributes, @"class=""([^""]*)""");
            if (!match.Success) return 0f;

            float pt = 0f;
            foreach (string cls in match.Groups[1].Value.Split(' '))
            {
                if (fonts.TryGetValue(cls, out float size)) pt = Math.Max(pt, size);
            }
            return pt;
        }

        private static string CellText(string inner)
        {
            string text = LineBreak.Replace(inner, " ");
            text = WebUtility.HtmlDecode(Tag.Replace(text, string.Empty));
            return Spaces.Replace(text, " ").Trim();
        }

        /// <summary>The cell's first link, unwrapped from Google's redirect (google.com/url?q=...); http(s) only.</summary>
        private static string CellUrl(string inner)
        {
            var match = Href.Match(inner);
            if (!match.Success) return null;

            string url = WebUtility.HtmlDecode(match.Groups[1].Value);
            // Some links were pasted already wrapped, so they are wrapped twice
            for (int depth = 0; depth < 3 && url.StartsWith("https://www.google.com/url?", StringComparison.Ordinal); depth++)
            {
                foreach (string part in url.Substring(url.IndexOf('?') + 1).Split('&'))
                {
                    if (part.StartsWith("q=", StringComparison.Ordinal))
                    {
                        url = Uri.UnescapeDataString(part.Substring(2).Replace('+', ' '));
                        break;
                    }
                }
            }

            return RhythmVerseLinks.IsWebUrl(url) ? url.Trim() : null;
        }
    }
}
