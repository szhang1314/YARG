using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace YARG.Downloads
{
    /// <summary>
    /// Extracts .rar and .7z downloads with the system's bsdtar (libarchive), so no extraction library ships with
    /// the game. Pure C# (no Unity).
    /// <list type="bullet">
    /// <item>Windows 10 1803+ and Windows 11 ship bsdtar as <c>%SystemRoot%\System32\tar.exe</c>; macOS ships it as
    /// <c>/usr/bin/tar</c>. libarchive 3.4+ reads RAR (v4 and v5) and 7z. GNU tar (most Linux systems) can't, so
    /// there the archive is saved for manual extraction, as before.</item>
    /// <item>Safety: the listing is checked first (no absolute or ".." paths, total size under a cap); bsdtar itself
    /// also refuses ".." and absolute paths unless asked (-P), which we never pass.</item>
    /// </list>
    /// </summary>
    public static class ChartArchives
    {
        private const int LIST_TIMEOUT_MS    = 2 * 60 * 1000;
        private const int EXTRACT_TIMEOUT_MS = 30 * 60 * 1000;

        private static readonly object FindLock = new();
        private static bool _searched;
        private static string _tar;

        // "-rw-r--r--  0 0      0      318590 Nov 15  2017 Folder/file.ogg"
        private static readonly Regex ListLine = new(@"^\S+\s+\d+\s+\S+\s+\S+\s+(\d+)\s+\S+\s+\d+\s+\S+\s(.*)$",
            RegexOptions.Compiled);

        /// <summary>A bsdtar that can read .rar/.7z, or null (searched once).</summary>
        public static string FindTar()
        {
            lock (FindLock)
            {
                if (_searched) return _tar;
                _searched = true;

                var candidates = new List<string>();
                string system = Environment.GetFolderPath(Environment.SpecialFolder.System);
                if (!string.IsNullOrEmpty(system)) candidates.Add(Path.Combine(system, "tar.exe"));
                candidates.Add("/usr/bin/bsdtar");
                candidates.Add("/usr/bin/tar");
                candidates.Add("/opt/homebrew/bin/bsdtar");
                candidates.Add("/usr/local/bin/bsdtar");

                foreach (string candidate in candidates)
                {
                    try
                    {
                        if (!File.Exists(candidate)) continue;
                        var (code, output) = Run(candidate, "--version", LIST_TIMEOUT_MS, CancellationToken.None);
                        // GNU tar says "tar (GNU tar) 1.34"
                        if (code == 0 && output.IndexOf("libarchive", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            _tar = candidate;
                            break;
                        }
                    }
                    catch (Exception)
                    {
                        // Not runnable: try the next one
                    }
                }

                return _tar;
            }
        }

        /// <summary>Where an archive is unpacked as it is, before it becomes <paramref name="destination"/>.</summary>
        internal static string Raw(string destination) => destination + ".raw";

        /// <summary>
        /// Extracts <paramref name="archive"/> into the new folder <paramref name="destination"/> (which must not
        /// exist). A single top-level folder inside the archive is flattened, and macOS "__MACOSX" folders dropped,
        /// as for zips.
        /// </summary>
        /// <exception cref="ChartSourceException">Damaged, unsafe or oversized archive.</exception>
        public static void Extract(string tar, string archive, string destination, long maxBytes,
            CancellationToken cancellationToken)
        {
            CheckListing(tar, archive, maxBytes, cancellationToken);

            string raw = Raw(destination);
            DeletePath(raw);
            Directory.CreateDirectory(raw);
            try
            {
                var (code, output) = Run(tar, "-xf " + Quote(archive) + " -C " + Quote(raw), EXTRACT_TIMEOUT_MS,
                    cancellationToken);
                if (code != 0)
                {
                    throw new ChartSourceException("The archive could not be extracted: " + FirstLine(output));
                }

                DeletePath(Path.Combine(raw, "__MACOSX"));
                DeletePath(Path.Combine(raw, ".DS_Store"));

                // Belt and braces: everything must be inside the folder and under the cap
                string root = Path.GetFullPath(raw).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                long total = 0;
                foreach (string file in Directory.EnumerateFiles(raw, "*", SearchOption.AllDirectories))
                {
                    if (!Path.GetFullPath(file).StartsWith(root, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new ChartSourceException("The archive contains an unsafe file path, so it was not extracted.");
                    }
                    total += new FileInfo(file).Length;
                }
                if (total > maxBytes)
                {
                    throw new ChartSourceException("The archive is too large to extract.");
                }
                if (total == 0)
                {
                    throw new ChartSourceException("The archive is empty.");
                }

                // A single top folder becomes the destination itself
                var dirs = Directory.GetDirectories(raw);
                var files = Directory.GetFiles(raw);
                if (dirs.Length == 1 && files.Length == 0)
                {
                    Directory.Move(dirs[0], destination);
                    Directory.Delete(raw, true);
                }
                else
                {
                    Directory.Move(raw, destination);
                }
            }
            catch
            {
                DeletePathQuietly(raw);
                throw;
            }
        }

        private static void CheckListing(string tar, string archive, long maxBytes, CancellationToken cancellationToken)
        {
            var (code, output) = Run(tar, "-tvf " + Quote(archive), LIST_TIMEOUT_MS, cancellationToken);
            if (code != 0)
            {
                throw new ChartSourceException("The archive is damaged or uses a format that can't be read: " +
                    FirstLine(output));
            }

            long total = 0;
            foreach (string line in output.Split('\n'))
            {
                var match = ListLine.Match(line.TrimEnd('\r'));
                if (!match.Success) continue;

                if (long.TryParse(match.Groups[1].Value, out long size)) total += size;
                string name = match.Groups[2].Value.Replace('\\', '/');
                if (name.StartsWith("/") || (name.Length > 1 && name[1] == ':') || name == ".." ||
                    name.StartsWith("../") || name.Contains("/../") || name.EndsWith("/.."))
                {
                    throw new ChartSourceException("The archive contains an unsafe file path, so it was not extracted.");
                }
            }

            if (total > maxBytes)
            {
                throw new ChartSourceException("The archive is too large to extract.");
            }
        }

        /// <summary>Runs a program hidden, returning its exit code and combined output; kills it on cancel/timeout.</summary>
        internal static (int Code, string Output) Run(string exe, string arguments, int timeoutMs,
            CancellationToken cancellationToken)
        {
            var output = new StringBuilder();
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo(exe, arguments)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    WindowStyle = ProcessWindowStyle.Hidden,
                }
            };
            process.OutputDataReceived += (_, e) => { if (e.Data != null) lock (output) output.Append(e.Data).Append('\n'); };
            process.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (output) output.Append(e.Data).Append('\n'); };

            ChartProcesses.Start(process);
            try
            {
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();

                var watch = Stopwatch.StartNew();
                while (!process.WaitForExit(200))
                {
                    if (cancellationToken.IsCancellationRequested || watch.ElapsedMilliseconds > timeoutMs)
                    {
                        ChartProcesses.KillTree(process);
                        cancellationToken.ThrowIfCancellationRequested();
                        throw new ChartSourceException($"{Path.GetFileName(exe)} took too long and was stopped.");
                    }
                }

                // Flushes the async readers
                process.WaitForExit();
                lock (output) return (process.ExitCode, output.ToString());
            }
            finally
            {
                ChartProcesses.Ended(process);
            }
        }

        /// <summary>Quotes one command-line argument for the Windows C runtime rules (also fine for Mono on Unix).</summary>
        internal static string Quote(string arg)
        {
            var sb = new StringBuilder("\"");
            int slashes = 0;
            foreach (char c in arg)
            {
                if (c == '\\')
                {
                    slashes++;
                    continue;
                }

                if (c == '"')
                {
                    sb.Append('\\', slashes * 2 + 1);
                }
                else
                {
                    sb.Append('\\', slashes);
                }
                slashes = 0;
                sb.Append(c);
            }
            sb.Append('\\', slashes * 2).Append('"');
            return sb.ToString();
        }

        private static string FirstLine(string output)
        {
            foreach (string line in output.Split('\n'))
            {
                string trimmed = line.Trim();
                if (trimmed.Length > 0) return trimmed.Length > 200 ? trimmed.Substring(0, 200) : trimmed;
            }
            return "no details";
        }

        internal static void DeletePath(string path)
        {
            if (Directory.Exists(path)) Directory.Delete(path, true);
            else if (File.Exists(path)) File.Delete(path);
        }

        internal static void DeletePathQuietly(string path)
        {
            try
            {
                DeletePath(path);
            }
            catch (Exception)
            {
                // Best effort
            }
        }
    }
}
