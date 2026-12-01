using System;
using System.Collections.Generic;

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

    public sealed class ChartSearchQuery
    {
        /// <summary>Free text. Empty means "newest charts".</summary>
        public string Text = string.Empty;
        public ChartTextField TextField = ChartTextField.Any;
        public ChartInstrumentFilter Instrument = ChartInstrumentFilter.Any;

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
        /// <summary>Source-specific id used to download (Encore: the chart md5).</summary>
        public string Id = string.Empty;

        public string Name    = string.Empty;
        public string Artist  = string.Empty;
        public string Album   = string.Empty;
        public string Charter = string.Empty;
        public string Genre   = string.Empty;
        public string Year    = string.Empty;

        /// <summary>Source-specific album art id, or empty if the chart has none.</summary>
        public string AlbumArtId = string.Empty;

        /// <summary>Song length in milliseconds, or null if unknown.</summary>
        public long? LengthMs;

        public int DiffGuitar = -1;
        public int DiffBass   = -1;
        public int DiffDrums  = -1;
        public int DiffKeys   = -1;
        public int DiffVocals = -1;

        /// <summary>Every part the chart has (difficulty 0 or more), in display order.</summary>
        public IReadOnlyList<ChartPartDifficulty> Parts = Array.Empty<ChartPartDifficulty>();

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
