using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine.Networking;

namespace YARG.Downloads
{
    /// <summary>
    /// Encore (enchor.us) community chart index. Requests are polite: one at a time, nothing prefetched,
    /// at most two retries with backoff and only for transient failures (see <see cref="ChartHttp"/>).
    /// </summary>
    public sealed class EncoreChartSource : IChartSource
    {
        /// <summary>Plain client name; no personal information.</summary>
        public const string USER_AGENT = ChartHttp.USER_AGENT;

        private static readonly byte[] SngMagic = Encoding.ASCII.GetBytes("SNGPKG");

        private static readonly ChartTextField[] SupportedTextFields =
        {
            ChartTextField.Any, ChartTextField.Name, ChartTextField.Artist, ChartTextField.Charter,
        };

        private static readonly ChartSort[] SupportedSorts = { ChartSort.Default };

        public string Name => "Encore";
        public string Website => "enchor.us";
        public IReadOnlyList<ChartTextField> TextFields => SupportedTextFields;
        public IReadOnlyList<ChartSort> Sorts => SupportedSorts;

        public IReadOnlyList<string> GetQueryNotes(ChartSearchQuery query)
        {
            return EncoreProtocol.RangesIgnored(query) ? new[] { "RangesIgnored" } : Array.Empty<string>();
        }

        public async UniTask<ChartSearchPage> SearchAsync(ChartSearchQuery query, CancellationToken cancellationToken)
        {
            string body = EncoreProtocol.BuildSearchBody(query);
            string url = EncoreProtocol.GetSearchUrl(query);
            string json = await ChartHttp.WithRetries(() => ChartHttp.PostJsonAsync(url, body, Name, cancellationToken),
                Name, cancellationToken);

            var page = await UniTask.RunOnThreadPool(() => EncoreProtocol.ParseSearchResponse(json, query.Page),
                cancellationToken: cancellationToken);
            foreach (var chart in page.Charts)
            {
                chart.Source = this;
            }
            return page;
        }

        public async UniTask DownloadAsync(RemoteChart chart, string filePath, IProgress<float> progress,
            CancellationToken cancellationToken)
        {
            string url = EncoreProtocol.GetDownloadUrl(chart);
            await ChartHttp.WithRetries(() => DownloadOnce(url, filePath, progress, cancellationToken), Name,
                cancellationToken);
        }

        public UniTask<byte[]> GetAlbumArtAsync(RemoteChart chart, CancellationToken cancellationToken)
        {
            string url = EncoreProtocol.GetAlbumArtUrl(chart);
            return url == null ? UniTask.FromResult<byte[]>(null) : ChartHttp.GetImageAsync(url, cancellationToken);
        }

        private async UniTask DownloadOnce(string url, string filePath, IProgress<float> progress,
            CancellationToken cancellationToken)
        {
            try
            {
                long expected;
                using (var request = new UnityWebRequest(url, UnityWebRequest.kHttpVerbGET))
                {
                    request.downloadHandler = new DownloadHandlerFile(filePath)
                    {
                        removeFileOnAbort = true
                    };
                    request.SetRequestHeader("User-Agent", USER_AGENT);

                    await ChartHttp.Send(request, progress, cancellationToken);
                    ChartHttp.ThrowOnFailure(request, "Download", Name);

                    // Like Bridge: insist on a 200 with a Content-Length, and check we got all of it
                    if (request.responseCode != 200)
                    {
                        throw new ChartSourceException($"Download failed (HTTP {request.responseCode}).");
                    }

                    string lengthHeader = request.GetResponseHeader("Content-Length");
                    if (!long.TryParse(lengthHeader, out expected) || expected <= 0)
                    {
                        throw new ChartSourceException("The download server did not report a file size.");
                    }
                }

                // The request (and its file handler) is disposed here, so the file is closed
                long actual = new FileInfo(filePath).Length;
                if (actual != expected)
                {
                    throw new RetryableException($"Download incomplete ({actual} of {expected} bytes).");
                }

                if (!HasSngHeader(filePath))
                {
                    throw new ChartSourceException("The downloaded file is not a .sng chart.");
                }

                progress?.Report(1f);
            }
            catch
            {
                ChartHttp.TryDelete(filePath);
                throw;
            }
        }

        private static bool HasSngHeader(string filePath)
        {
            var header = ChartHttp.ReadHeader(filePath, SngMagic.Length);
            if (header.Length != SngMagic.Length) return false;

            for (int i = 0; i < header.Length; i++)
            {
                if (header[i] != SngMagic[i]) return false;
            }
            return true;
        }
    }
}
