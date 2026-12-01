using System;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace YARG.Downloads
{
    /// <summary>
    /// A place charts can be searched for and downloaded from. Today that's the Encore community index;
    /// a source for the player's own generated charts can implement this later.
    /// </summary>
    public interface IChartSource
    {
        /// <summary>Display name, e.g. "Encore".</summary>
        string Name { get; }

        /// <exception cref="ChartSourceException">On any failure the user should see.</exception>
        /// <exception cref="OperationCanceledException">When <paramref name="cancellationToken"/> fires.</exception>
        UniTask<ChartSearchPage> SearchAsync(ChartSearchQuery query, CancellationToken cancellationToken);

        /// <summary>
        /// Downloads <paramref name="chart"/> to exactly <paramref name="filePath"/> (the caller handles temp
        /// files and moving into place). <paramref name="progress"/> receives 0..1.
        /// </summary>
        /// <exception cref="ChartSourceException">On any failure the user should see.</exception>
        /// <exception cref="OperationCanceledException">When <paramref name="cancellationToken"/> fires.</exception>
        UniTask DownloadAsync(RemoteChart chart, string filePath, IProgress<float> progress,
            CancellationToken cancellationToken);
    }
}
