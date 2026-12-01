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

    public sealed class ChartSearchQuery
    {
        /// <summary>Free text. Empty means "newest charts".</summary>
        public string Text = string.Empty;
        public ChartInstrumentFilter Instrument = ChartInstrumentFilter.Any;
        /// <summary>1-based page number.</summary>
        public int Page = 1;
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

        /// <summary>Song length in milliseconds, or null if unknown.</summary>
        public long? LengthMs;

        public int DiffGuitar = -1;
        public int DiffBass   = -1;
        public int DiffDrums  = -1;
        public int DiffKeys   = -1;
        public int DiffVocals = -1;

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
