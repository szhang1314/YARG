using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine.Networking;

namespace YARG.Downloads
{
    /// <summary>
    /// RhythmVerse (rhythmverse.co), through the endpoint its own song browser uses (see
    /// <see cref="RhythmVerseProtocol"/>). Files live on RhythmVerse or on external hosts; only links that
    /// serve the file directly are downloaded in game (see <see cref="RhythmVerseLinks"/>), the rest open in a
    /// browser. Same politeness as Encore: one search at a time, one download at a time, a plain user agent and
    /// at most two retries for transient failures.
    /// </summary>
    public sealed class RhythmVerseChartSource : IChartSource
    {
        private const string FORM_CONTENT_TYPE = "application/x-www-form-urlencoded; charset=UTF-8";

        private static readonly ChartTextField[] SupportedTextFields = { ChartTextField.Any };

        private static readonly ChartSort[] SupportedSorts =
        {
            ChartSort.Default, ChartSort.Newest, ChartSort.Downloads, ChartSort.Title, ChartSort.Artist,
        };

        public string Name => "RhythmVerse";
        public string Website => "rhythmverse.co";
        public IReadOnlyList<ChartTextField> TextFields => SupportedTextFields;
        public IReadOnlyList<ChartSort> Sorts => SupportedSorts;

        public IReadOnlyList<string> GetQueryNotes(ChartSearchQuery query) => RhythmVerseProtocol.GetQueryNotes(query);

        public async UniTask<ChartSearchPage> SearchAsync(ChartSearchQuery query, CancellationToken cancellationToken)
        {
            byte[] body = RhythmVerseProtocol.EncodeForm(RhythmVerseProtocol.BuildForm(query));
            string url = RhythmVerseProtocol.GetSearchUrl(query);
            string json = await ChartHttp.WithRetries(
                () => ChartHttp.PostAsync(url, body, FORM_CONTENT_TYPE, Name, cancellationToken), Name,
                cancellationToken);

            var page = await UniTask.RunOnThreadPool(() => RhythmVerseProtocol.ParseSearchResponse(json, query.Page),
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
            if (!chart.CanDownload || string.IsNullOrEmpty(chart.DownloadUrl))
            {
                throw new ChartSourceException("This chart can only be downloaded in a browser.");
            }

            await ChartHttp.WithRetries(() => DownloadOnce(chart, filePath, progress, cancellationToken), Name,
                cancellationToken);
        }

        public UniTask<byte[]> GetAlbumArtAsync(RemoteChart chart, CancellationToken cancellationToken)
        {
            return RhythmVerseLinks.IsWebUrl(chart.AlbumArtId)
                ? ChartHttp.GetImageAsync(chart.AlbumArtId, cancellationToken)
                : UniTask.FromResult<byte[]>(null);
        }

        private async UniTask DownloadOnce(RemoteChart chart, string filePath, IProgress<float> progress,
            CancellationToken cancellationToken)
        {
            // "RhythmVerse" or the external host, for messages
            string host = chart.Host.Length > 0 ? chart.Host : Name;
            bool external = chart.Host.Length > 0;
            string useBrowser = external ? " Try Open in Browser." : string.Empty;

            try
            {
                long expected = -1;
                using (var request = new UnityWebRequest(chart.DownloadUrl, UnityWebRequest.kHttpVerbGET))
                {
                    request.downloadHandler = new DownloadHandlerFile(filePath)
                    {
                        removeFileOnAbort = true
                    };
                    request.SetRequestHeader("User-Agent", ChartHttp.USER_AGENT);

                    await ChartHttp.Send(request, progress, cancellationToken);

                    long code = request.responseCode;
                    switch (request.result)
                    {
                        case UnityWebRequest.Result.ConnectionError:
                            throw new RetryableException(
                                $"Download failed: {request.error}. Check your internet connection.");
                        case UnityWebRequest.Result.DataProcessingError:
                            throw new RetryableException($"Download failed while receiving data: {request.error}.");
                    }

                    if (code == 429 || code >= 500)
                    {
                        throw new RetryableException($"Download failed: {host} is busy (HTTP {code}).");
                    }

                    if (code is < 200 or >= 300)
                    {
                        throw new ChartSourceException(code == 404
                            ? $"The file is no longer on {host} (HTTP 404).{useBrowser}"
                            : $"{host} refused the download (HTTP {code}).{useBrowser}");
                    }

                    string type = request.GetResponseHeader("Content-Type") ?? string.Empty;
                    if (type.StartsWith("text/html", StringComparison.OrdinalIgnoreCase))
                    {
                        throw new ChartSourceException(
                            $"{host} sent a web page instead of the file (it may need a sign-in, a confirmation " +
                            "or have hit its download limit). Use Open in Browser.");
                    }

                    string lengthHeader = request.GetResponseHeader("Content-Length");
                    if (long.TryParse(lengthHeader, out long length) && length > 0)
                    {
                        expected = length;
                    }
                }

                // The request (and its file handler) is disposed here, so the file is closed
                long actual = new FileInfo(filePath).Length;
                if (expected > 0 && actual != expected)
                {
                    throw new RetryableException($"Download incomplete ({actual} of {expected} bytes).");
                }

                var header = ChartHttp.ReadHeader(filePath, 16);
                if (ChartInstaller.LooksLikeHtml(header))
                {
                    throw new ChartSourceException(
                        $"{host} sent a web page instead of the file. Use Open in Browser.");
                }

                if (ChartInstaller.Sniff(header) == ChartFileKind.Unknown)
                {
                    throw new ChartSourceException(
                        "The downloaded file is not a chart file YARG knows (.sng, .zip, .rar, .7z or CON).");
                }

                progress?.Report(1f);
            }
            catch
            {
                ChartHttp.TryDelete(filePath);
                throw;
            }
        }
    }
}
