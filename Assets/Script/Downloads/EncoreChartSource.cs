using System;
using System.IO;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine.Networking;
using YARG.Core.Logging;

namespace YARG.Downloads
{
    /// <summary>
    /// Encore (enchor.us) community chart index. Requests are polite: one at a time, nothing prefetched,
    /// at most <see cref="MAX_RETRIES"/> retries with backoff and only for transient failures.
    /// </summary>
    public sealed class EncoreChartSource : IChartSource
    {
        /// <summary>Plain client name; no personal information.</summary>
        public const string USER_AGENT = "YARG-QoL-Fork";

        private const int MAX_RETRIES            = 2;
        private const int SEARCH_TIMEOUT_SECONDS = 20;
        private const int MAX_ART_BYTES          = 4 * 1024 * 1024;

        private static readonly byte[] SngMagic = Encoding.ASCII.GetBytes("SNGPKG");

        public string Name => "Encore";

        public async UniTask<ChartSearchPage> SearchAsync(ChartSearchQuery query, CancellationToken cancellationToken)
        {
            string body = EncoreProtocol.BuildSearchBody(query);
            string url = EncoreProtocol.GetSearchUrl(query);
            string json = await WithRetries(() => PostJson(url, body, cancellationToken), cancellationToken);

            return await UniTask.RunOnThreadPool(() => EncoreProtocol.ParseSearchResponse(json, query.Page),
                cancellationToken: cancellationToken);
        }

        public async UniTask DownloadAsync(RemoteChart chart, string filePath, IProgress<float> progress,
            CancellationToken cancellationToken)
        {
            string url = EncoreProtocol.GetDownloadUrl(chart);
            await WithRetries<bool>(async () =>
            {
                await DownloadOnce(url, filePath, progress, cancellationToken);
                return true;
            }, cancellationToken);
        }

        public async UniTask<byte[]> GetAlbumArtAsync(RemoteChart chart, CancellationToken cancellationToken)
        {
            string url = EncoreProtocol.GetAlbumArtUrl(chart);
            if (url == null)
            {
                return null;
            }

            // A single attempt: art is decoration, so a failure just shows the placeholder
            using var request = UnityWebRequest.Get(url);
            request.SetRequestHeader("User-Agent", USER_AGENT);
            request.timeout = SEARCH_TIMEOUT_SECONDS;

            await Send(request, null, cancellationToken);
            if (request.result != UnityWebRequest.Result.Success || request.responseCode != 200)
            {
                return null;
            }

            var data = request.downloadHandler.data;
            return data is { Length: > 0 and <= MAX_ART_BYTES } ? data : null;
        }

        private static async UniTask<string> PostJson(string url, string body, CancellationToken cancellationToken)
        {
            using var request = new UnityWebRequest(url, UnityWebRequest.kHttpVerbPOST);
            request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body))
            {
                contentType = "application/json"
            };
            request.downloadHandler = new DownloadHandlerBuffer();
            request.SetRequestHeader("Content-Type", "application/json");
            request.SetRequestHeader("User-Agent", USER_AGENT);
            request.timeout = SEARCH_TIMEOUT_SECONDS;

            await Send(request, null, cancellationToken);
            ThrowOnFailure(request, "Search");

            return request.downloadHandler.text;
        }

        private static async UniTask DownloadOnce(string url, string filePath, IProgress<float> progress,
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

                    await Send(request, progress, cancellationToken);
                    ThrowOnFailure(request, "Download");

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
                TryDelete(filePath);
                throw;
            }
        }

        private static async UniTask Send(UnityWebRequest request, IProgress<float> progress,
            CancellationToken cancellationToken)
        {
            var operation = request.SendWebRequest();
            while (!operation.isDone)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    request.Abort();
                    cancellationToken.ThrowIfCancellationRequested();
                }

                progress?.Report(request.downloadProgress);
                await UniTask.Yield();
            }

            cancellationToken.ThrowIfCancellationRequested();
        }

        private static void ThrowOnFailure(UnityWebRequest request, string what)
        {
            long code = request.responseCode;
            switch (request.result)
            {
                case UnityWebRequest.Result.Success:
                    if (code is >= 200 and < 300) return;
                    break;
                case UnityWebRequest.Result.ConnectionError:
                    throw new RetryableException($"{what} failed: {request.error}. Check your internet connection.");
                case UnityWebRequest.Result.DataProcessingError:
                    throw new RetryableException($"{what} failed while receiving data: {request.error}.");
            }

            if (code == 404)
            {
                throw new ChartSourceException($"{what} failed: not found on Encore (HTTP 404).");
            }

            if (code == 429 || code >= 500)
            {
                throw new RetryableException($"{what} failed: the server is busy (HTTP {code}).");
            }

            throw new ChartSourceException($"{what} failed (HTTP {code}).");
        }

        private static async UniTask<T> WithRetries<T>(Func<UniTask<T>> attempt, CancellationToken cancellationToken)
        {
            for (int retry = 0; ; retry++)
            {
                try
                {
                    return await attempt();
                }
                catch (RetryableException ex) when (retry < MAX_RETRIES)
                {
                    YargLogger.LogFormatWarning("Encore request failed ({0}), retrying.", ex.Message);
                    await UniTask.Delay(TimeSpan.FromSeconds(2 * (retry + 1)), ignoreTimeScale: true,
                        cancellationToken: cancellationToken);
                }
                catch (RetryableException ex)
                {
                    throw new ChartSourceException(ex.Message, ex);
                }
            }
        }

        private static bool HasSngHeader(string filePath)
        {
            using var stream = File.OpenRead(filePath);
            var header = new byte[SngMagic.Length];
            int read = 0;
            while (read < header.Length)
            {
                int n = stream.Read(header, read, header.Length - read);
                if (n <= 0) return false;
                read += n;
            }

            for (int i = 0; i < header.Length; i++)
            {
                if (header[i] != SngMagic[i]) return false;
            }
            return true;
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch (Exception ex)
            {
                YargLogger.LogException(ex, $"Could not delete partial download {path}");
            }
        }

        /// <summary>A failure worth retrying (connection drop, 5xx, 429, truncated body).</summary>
        private sealed class RetryableException : Exception
        {
            public RetryableException(string message) : base(message)
            {
            }
        }
    }
}
