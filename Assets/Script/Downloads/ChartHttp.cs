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
    /// HTTP plumbing shared by the chart sources: a plain user agent, cancellable sends with progress, error
    /// mapping and a small retry policy (at most <see cref="MAX_RETRIES"/> retries with backoff, and only for
    /// transient failures).
    /// </summary>
    internal static class ChartHttp
    {
        /// <summary>Plain client name; no personal information, and we never claim to be another client.</summary>
        public const string USER_AGENT = "YARG-QoL-Fork";

        public const int TIMEOUT_SECONDS = 25;
        public const int MAX_ART_BYTES   = 4 * 1024 * 1024;

        private const int MAX_RETRIES = 2;

        public static async UniTask<string> PostAsync(string url, byte[] body, string contentType, string site,
            CancellationToken cancellationToken)
        {
            using var request = new UnityWebRequest(url, UnityWebRequest.kHttpVerbPOST);
            request.uploadHandler = new UploadHandlerRaw(body) { contentType = contentType };
            request.downloadHandler = new DownloadHandlerBuffer();
            request.SetRequestHeader("Content-Type", contentType);
            request.SetRequestHeader("User-Agent", USER_AGENT);
            request.timeout = TIMEOUT_SECONDS;

            await Send(request, null, cancellationToken);
            ThrowOnFailure(request, "Search", site);

            return request.downloadHandler.text;
        }

        public static UniTask<string> PostJsonAsync(string url, string json, string site,
            CancellationToken cancellationToken)
        {
            return PostAsync(url, Encoding.UTF8.GetBytes(json), "application/json", site, cancellationToken);
        }

        public static async UniTask<string> GetTextAsync(string url, string site, CancellationToken cancellationToken)
        {
            using var request = UnityWebRequest.Get(url);
            request.SetRequestHeader("User-Agent", USER_AGENT);
            request.timeout = TIMEOUT_SECONDS;

            await Send(request, null, cancellationToken);
            ThrowOnFailure(request, "Loading", site);

            return request.downloadHandler.text;
        }

        /// <summary>
        /// Album art (or any small image): a single attempt, null on any failure (art is decoration, so a
        /// failure just shows the placeholder). Throws only <see cref="OperationCanceledException"/>.
        /// </summary>
        public static async UniTask<byte[]> GetImageAsync(string url, CancellationToken cancellationToken)
        {
            using var request = UnityWebRequest.Get(url);
            request.SetRequestHeader("User-Agent", USER_AGENT);
            request.timeout = TIMEOUT_SECONDS;

            await Send(request, null, cancellationToken);
            if (request.result != UnityWebRequest.Result.Success || request.responseCode != 200)
            {
                return null;
            }

            var data = request.downloadHandler.data;
            return data is { Length: > 0 and <= MAX_ART_BYTES } ? data : null;
        }

        public static async UniTask Send(UnityWebRequest request, IProgress<float> progress,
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

        /// <param name="what">"Search", "Download"...</param>
        /// <param name="site">Shown in a 404 message, e.g. "Encore".</param>
        public static void ThrowOnFailure(UnityWebRequest request, string what, string site)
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
                throw new ChartSourceException($"{what} failed: not found on {site} (HTTP 404).");
            }

            if (code == 429 || code >= 500)
            {
                throw new RetryableException($"{what} failed: the server is busy (HTTP {code}).");
            }

            throw new ChartSourceException($"{what} failed (HTTP {code}).");
        }

        public static async UniTask<T> WithRetries<T>(Func<UniTask<T>> attempt, string site,
            CancellationToken cancellationToken)
        {
            for (int retry = 0; ; retry++)
            {
                try
                {
                    return await attempt();
                }
                catch (RetryableException ex) when (retry < MAX_RETRIES)
                {
                    YargLogger.LogFormatWarning<string, string>("{0} request failed ({1}), retrying.", site, ex.Message);
                    await UniTask.Delay(TimeSpan.FromSeconds(2 * (retry + 1)), ignoreTimeScale: true,
                        cancellationToken: cancellationToken);
                }
                catch (RetryableException ex)
                {
                    throw new ChartSourceException(ex.Message, ex);
                }
            }
        }

        public static async UniTask WithRetries(Func<UniTask> attempt, string site, CancellationToken cancellationToken)
        {
            await WithRetries<bool>(async () =>
            {
                await attempt();
                return true;
            }, site, cancellationToken);
        }

        /// <summary>The first <paramref name="count"/> bytes of a file (fewer if it is shorter).</summary>
        public static byte[] ReadHeader(string filePath, int count)
        {
            using var stream = File.OpenRead(filePath);
            var header = new byte[count];
            int read = 0;
            while (read < count)
            {
                int n = stream.Read(header, read, count - read);
                if (n <= 0) break;
                read += n;
            }

            if (read == count) return header;
            Array.Resize(ref header, read);
            return header;
        }

        public static void TryDelete(string path)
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
    }

    /// <summary>A failure worth retrying (connection drop, 5xx, 429, truncated body).</summary>
    internal sealed class RetryableException : Exception
    {
        public RetryableException(string message) : base(message)
        {
        }
    }
}
