using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace YARG.Downloads
{
    /// <summary>
    /// A place charts can be searched for and downloaded from: the Encore index (<see cref="EncoreChartSource"/>)
    /// and RhythmVerse (<see cref="RhythmVerseChartSource"/>).
    /// </summary>
    public interface IChartSource
    {
        /// <summary>Display name, e.g. "Encore".</summary>
        string Name { get; }

        /// <summary>The site, e.g. "enchor.us".</summary>
        string Website { get; }

        /// <summary>The text fields this source can restrict a search to (always contains Any).</summary>
        IReadOnlyList<ChartTextField> TextFields { get; }

        /// <summary>The orders this source supports (always contains Default).</summary>
        IReadOnlyList<ChartSort> Sorts { get; }

        /// <summary>
        /// Localization keys (under "Menu.Downloads.") for parts of <paramref name="query"/> this source can't
        /// apply, or applies only approximately. Empty when the query is applied exactly.
        /// </summary>
        IReadOnlyList<string> GetQueryNotes(ChartSearchQuery query);

        /// <exception cref="ChartSourceException">On any failure the user should see.</exception>
        /// <exception cref="OperationCanceledException">When <paramref name="cancellationToken"/> fires.</exception>
        UniTask<ChartSearchPage> SearchAsync(ChartSearchQuery query, CancellationToken cancellationToken);

        /// <summary>
        /// Downloads <paramref name="chart"/> to exactly <paramref name="filePath"/> (the caller handles temp
        /// files and installing it, see <see cref="ChartInstaller"/>). <paramref name="progress"/> receives 0..1.
        /// The file must be one of the <see cref="ChartFileKind"/>s other than Unknown.
        /// </summary>
        /// <exception cref="ChartSourceException">On any failure the user should see.</exception>
        /// <exception cref="OperationCanceledException">When <paramref name="cancellationToken"/> fires.</exception>
        UniTask DownloadAsync(RemoteChart chart, string filePath, IProgress<float> progress,
            CancellationToken cancellationToken);

        /// <summary>
        /// The chart's album art as encoded image bytes (PNG/JPEG), or null if it has none or it can't be
        /// fetched. Throws only <see cref="OperationCanceledException"/>.
        /// </summary>
        UniTask<byte[]> GetAlbumArtAsync(RemoteChart chart, CancellationToken cancellationToken);
    }
}
