using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace YARG.Downloads
{
    /// <summary>
    /// Instrument filter for a chart search. Sources map these to their own values.
    /// </summary>
    public enum ChartInstrumentFilter
    {
        Any,
        Guitar,
        Bass,
        Drums,
        Keys,
    }

    /// <summary>Which chart field the search text is matched against.</summary>
    public enum ChartTextField
    {
        /// <summary>Song, artist, album, charter... (Encore's quick search).</summary>
        Any,
        Name,
        Artist,
        Charter,
    }

    /// <summary>Result order. Sources list the ones they support in <see cref="IChartSource.Sorts"/>.</summary>
    public enum ChartSort
    {
        /// <summary>The source's own order: relevance with text, else its default (newest first).</summary>
        Default,
        Newest,
        Downloads,
        Title,
        Artist,
    }

    /// <summary>What a downloaded chart file turned out to be (from its first bytes).</summary>
    public enum ChartFileKind
    {
        Unknown,
        /// <summary>A .sng package (YARG loads it as is).</summary>
        Sng,
        /// <summary>A .zip archive (extracted into a folder).</summary>
        Zip,
        /// <summary>A Rock Band CON/LIVE/PIRS package (YARG loads it as is).</summary>
        Con,
        /// <summary>A .rar archive (YARG has no extractor: saved for manual extraction).</summary>
        Rar,
        /// <summary>A .7z archive (YARG has no extractor: saved for manual extraction).</summary>
        SevenZip,
    }

    /// <summary>Where a listing's <see cref="RemoteChart.Parts"/> come from.</summary>
    public enum ChartPartsOrigin
    {
        /// <summary>The source counted the notes.</summary>
        Counted,
        /// <summary>Somebody typed them in.</summary>
        Listed,
    }

    public sealed class ChartSearchQuery
    {
        /// <summary>Free text. Empty means "newest charts".</summary>
        public string Text = string.Empty;
        public ChartTextField TextField = ChartTextField.Any;
        public ChartInstrumentFilter Instrument = ChartInstrumentFilter.Any;
        public ChartSort Sort = ChartSort.Default;

        /// <summary>
        /// Difficulty (intensity, 0-6) range for <see cref="Instrument"/>, or for any part when that is Any.
        /// </summary>
        public int? MinDifficulty;
        public int? MaxDifficulty;

        /// <summary>Song length range in minutes.</summary>
        public double? MinLengthMinutes;
        public double? MaxLengthMinutes;

        /// <summary>1-based page number.</summary>
        public int Page = 1;

        public bool HasText => !string.IsNullOrWhiteSpace(Text);

        public bool HasRangeFilters => MinDifficulty.HasValue || MaxDifficulty.HasValue ||
            MinLengthMinutes.HasValue || MaxLengthMinutes.HasValue;

        public ChartSearchQuery WithPage(int page)
        {
            var copy = (ChartSearchQuery) MemberwiseClone();
            copy.Page = page;
            return copy;
        }
    }

    /// <summary>Difficulty (intensity) of one part of a chart, e.g. ("drums_real", 4).</summary>
    public readonly struct ChartPartDifficulty
    {
        /// <summary>Source part id, e.g. "guitar", "drums_real", "guitarghl".</summary>
        public readonly string Part;
        public readonly int Difficulty;

        [JsonConstructor]
        public ChartPartDifficulty(string part, int difficulty)
        {
            Part = part;
            Difficulty = difficulty;
        }
    }

    /// <summary>
    /// One downloadable chart as reported by a source. Difficulties are -1 when the part is absent.
    /// </summary>
    public sealed class RemoteChart
    {
        /// <summary>The source that listed this chart (and downloads it).</summary>
        [JsonIgnore]
        public IChartSource Source;

        /// <summary>Source-specific id used to download (Encore: the chart md5; RhythmVerse: the file id).</summary>
        public string Id = string.Empty;

        public string Name    = string.Empty;
        public string Artist  = string.Empty;
        public string Album   = string.Empty;
        public string Charter = string.Empty;
        public string Genre   = string.Empty;
        public string Year    = string.Empty;

        /// <summary>Source-specific album art id (Encore: an md5; RhythmVerse: the image URL), or empty.</summary>
        public string AlbumArtId = string.Empty;

        /// <summary>
        /// A file URL the game can download, or null when the chart is only available in a browser (file hosts
        /// that need a page visit, store pages, folders...). Encore leaves it null and builds its own URL.
        /// </summary>
        public string DownloadUrl;

        /// <summary>A web page for the chart or its host, opened by "Open in Browser"; null if there is none.</summary>
        public string BrowserUrl;

        /// <summary>Whether the game can download this chart itself.</summary>
        public bool CanDownload = true;

        /// <summary>What the source says the file is; the real kind is checked after downloading.</summary>
        public ChartFileKind ExpectedKind = ChartFileKind.Sng;

        /// <summary>Short format label, e.g. "Rock Band (CON)"; empty when the source has a single format.</summary>
        public string FormatLabel = string.Empty;

        /// <summary>Where the file is hosted, e.g. "drive.google.com"; empty when it is the source itself.</summary>
        public string Host = string.Empty;

        /// <summary>File size in bytes, or null if unknown.</summary>
        public long? SizeBytes;

        /// <summary>Song length in milliseconds, or null if unknown.</summary>
        public long? LengthMs;

        public int DiffGuitar = -1;
        public int DiffBass   = -1;
        public int DiffDrums  = -1;
        public int DiffKeys   = -1;
        public int DiffVocals = -1;

        /// <summary>Every part the chart has (difficulty 0 or more), in display order.</summary>
        public IReadOnlyList<ChartPartDifficulty> Parts = Array.Empty<ChartPartDifficulty>();

        public ChartPartsOrigin PartsOrigin = ChartPartsOrigin.Listed;

        /// <summary>The vocals in <see cref="Parts"/> are likely, not stated (see RhythmVerseProtocol).</summary>
        public bool VocalsLikely;

        public bool HasVideoBackground;
    }

    public sealed class ChartSearchPage
    {
        public IReadOnlyList<RemoteChart> Charts = Array.Empty<RemoteChart>();
        public int Found;
        public int Page = 1;
        public int PerPage = 25;

        public int TotalPages => Math.Max(1, (Found + PerPage - 1) / PerPage);
        public bool HasPrevious => Page > 1;
        public bool HasNext => Page < TotalPages;
    }

    /// <summary>
    /// A failure the user should see (network error, bad response, missing file...).
    /// </summary>
    public sealed class ChartSourceException : Exception
    {
        public ChartSourceException(string message, Exception inner = null) : base(message, inner)
        {
        }
    }
}
