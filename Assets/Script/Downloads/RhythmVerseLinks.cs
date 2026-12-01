using System;
using System.Collections.Generic;
using System.Text;

namespace YARG.Downloads
{
    /// <summary>
    /// Turns a RhythmVerse file's download link into a URL the game can download, when there is one. Pure C#.
    /// Checked on real links from the YARG listing (Range requests, first bytes):
    /// <list type="bullet">
    /// <item>Files hosted by RhythmVerse ("/download_file/..."): a direct file (zip, CON, 7z...) - downloaded.</item>
    /// <item>Dropbox file links (/s/, /scl/fi/): "dl=1" serves the file - downloaded.</item>
    /// <item>Google Drive file links (/file/d/ID, open?id=ID, uc?id=ID):
    /// drive.usercontent.google.com/download?id=ID&amp;export=download&amp;confirm=t serves the file (also past the
    /// virus-scan page) - downloaded, with the link's "resourcekey" passed on (older files need it). A Drive
    /// error/quota/sign-in page comes back as HTML and is reported as such.</item>
    /// <item>Any other URL whose path ends in .sng/.zip/.rar/.7z - tried directly (a page instead of a file
    /// fails with a "use the browser" message).</item>
    /// <item>Everything else (MediaFire, MEGA, link shorteners, Xbox store pages for official DLC, Dropbox and
    /// Drive folders...) - browser only.</item>
    /// </list>
    /// </summary>
    public static class RhythmVerseLinks
    {
        public readonly struct Links
        {
            /// <summary>Direct file URL, or null when only a browser can get the file.</summary>
            public readonly string DownloadUrl;
            /// <summary>Page for "Open in Browser" (the external link itself, or the RhythmVerse page).</summary>
            public readonly string BrowserUrl;
            /// <summary>External host for display, empty when RhythmVerse hosts the file.</summary>
            public readonly string Host;

            public Links(string downloadUrl, string browserUrl, string host)
            {
                DownloadUrl = downloadUrl;
                BrowserUrl = browserUrl;
                Host = host;
            }
        }

        private static readonly string[] DirectExtensions = { ".sng", ".zip", ".rar", ".7z" };

        /// <param name="downloadUrl">The file's "download_url" (relative when RhythmVerse hosts it).</param>
        /// <param name="externalUrl">The file's "external_url".</param>
        /// <param name="pageUrl">The file's RhythmVerse page ("file_url_full").</param>
        public static Links Resolve(string downloadUrl, string externalUrl, string pageUrl)
        {
            string page = IsWebUrl(pageUrl) ? pageUrl : null;
            string raw = Usable(downloadUrl) ? downloadUrl.Trim() : Usable(externalUrl) ? externalUrl.Trim() : null;
            if (raw == null)
            {
                return new Links(null, page, string.Empty);
            }

            if (raw.StartsWith("/"))
            {
                // Hosted by RhythmVerse itself
                return new Links(Absolute(raw), page ?? Absolute(raw), string.Empty);
            }

            if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri) || (uri.Scheme != "http" && uri.Scheme != "https"))
            {
                return new Links(null, page, string.Empty);
            }

            string host = uri.Host.ToLowerInvariant();
            string displayHost = host.StartsWith("www.") ? host.Substring(4) : host;
            string path = uri.AbsolutePath;

            return new Links(DirectUrl(uri, host, path), raw, displayHost);
        }

        private static string DirectUrl(Uri uri, string host, string path)
        {
            switch (host)
            {
                case "dropbox.com":
                case "www.dropbox.com":
                    // Files only: a folder link with dl=1 is a zip of the whole folder
                    return path.StartsWith("/s/") || path.StartsWith("/scl/fi/") ? WithQuery(uri, "dl", "1") : null;
                case "dl.dropboxusercontent.com":
                case "drive.usercontent.google.com":
                    return uri.AbsoluteUri;
                case "drive.google.com":
                case "docs.google.com":
                {
                    string id = DriveFileId(uri, path);
                    if (id == null) return null;

                    // Files shared before Drive's 2021 security update ("0B..." ids) need their link's
                    // resourcekey; without it Drive answers with a sign-in page
                    string key = QueryValue(uri, "resourcekey");
                    return "https://drive.usercontent.google.com/download?id=" + Uri.EscapeDataString(id) +
                        "&export=download&confirm=t" +
                        (string.IsNullOrEmpty(key) ? string.Empty : "&resourcekey=" + Uri.EscapeDataString(key));
                }
                case "mediafire.com":
                case "www.mediafire.com":
                case "mega.nz":
                case "mega.co.nz":
                    // Always a page first (download button, captcha or in-browser decryption)
                    return null;
            }

            string lower = Uri.UnescapeDataString(path).ToLowerInvariant();
            foreach (string extension in DirectExtensions)
            {
                if (lower.EndsWith(extension)) return uri.AbsoluteUri;
            }

            return null;
        }

        /// <summary>The file id of a Drive file link, or null (folders, documents, unknown shapes).</summary>
        private static string DriveFileId(Uri uri, string path)
        {
            const string FILE_PREFIX = "/file/d/";
            if (path.StartsWith(FILE_PREFIX))
            {
                string rest = path.Substring(FILE_PREFIX.Length);
                int slash = rest.IndexOf('/');
                string id = slash >= 0 ? rest.Substring(0, slash) : rest;
                return IsDriveId(id) ? id : null;
            }

            if (path == "/open" || path == "/uc")
            {
                string id = QueryValue(uri, "id");
                return IsDriveId(id) ? id : null;
            }

            return null;
        }

        private static bool IsDriveId(string id)
        {
            if (string.IsNullOrEmpty(id) || id.Length < 10 || id.Length > 100) return false;
            foreach (char c in id)
            {
                if (!(char.IsLetterOrDigit(c) || c == '-' || c == '_')) return false;
            }
            return true;
        }

        /// <summary>An absolute RhythmVerse URL for a site-relative path, with each segment escaped once.</summary>
        public static string Absolute(string relative)
        {
            if (string.IsNullOrWhiteSpace(relative)) return null;
            if (IsWebUrl(relative)) return relative;
            if (!relative.StartsWith("/")) return null;

            var sb = new StringBuilder(RhythmVerseProtocol.SITE);
            foreach (string segment in relative.Substring(1).Split('/'))
            {
                sb.Append('/').Append(Uri.EscapeDataString(Uri.UnescapeDataString(segment)));
            }
            return sb.ToString();
        }

        public static bool IsWebUrl(string url)
        {
            return !string.IsNullOrWhiteSpace(url) && Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) &&
                (uri.Scheme == "http" || uri.Scheme == "https");
        }

        private static bool Usable(string url)
        {
            return !string.IsNullOrWhiteSpace(url) && !url.Trim().Equals("none", StringComparison.OrdinalIgnoreCase);
        }

        private static string QueryValue(Uri uri, string key)
        {
            foreach (var pair in ParseQuery(uri.Query))
            {
                if (pair.Key == key) return pair.Value;
            }
            return null;
        }

        /// <summary><paramref name="uri"/> with <paramref name="key"/> set (replacing any existing values).</summary>
        private static string WithQuery(Uri uri, string key, string value)
        {
            var sb = new StringBuilder();
            foreach (var pair in ParseQuery(uri.Query))
            {
                if (pair.Key == key) continue;
                sb.Append(sb.Length == 0 ? '?' : '&').Append(Uri.EscapeDataString(pair.Key));
                if (pair.Value != null) sb.Append('=').Append(Uri.EscapeDataString(pair.Value));
            }
            sb.Append(sb.Length == 0 ? '?' : '&').Append(key).Append('=').Append(value);

            return uri.GetLeftPart(UriPartial.Path) + sb;
        }

        private static List<KeyValuePair<string, string>> ParseQuery(string query)
        {
            var result = new List<KeyValuePair<string, string>>();
            if (string.IsNullOrEmpty(query)) return result;

            foreach (string part in query.TrimStart('?').Split('&'))
            {
                if (part.Length == 0) continue;
                int eq = part.IndexOf('=');
                string key = Uri.UnescapeDataString((eq >= 0 ? part.Substring(0, eq) : part).Replace('+', ' '));
                string value = eq >= 0 ? Uri.UnescapeDataString(part.Substring(eq + 1).Replace('+', ' ')) : null;
                result.Add(new KeyValuePair<string, string>(key, value));
            }
            return result;
        }
    }
}
