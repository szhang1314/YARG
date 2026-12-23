using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using Newtonsoft.Json.Linq;

namespace YARG.Downloads
{
    /// <summary>One part of a supplement run, as the generator reported it.</summary>
    public sealed class SupplementPart
    {
        public string Part;
        /// <summary>queued | running | added | regenerated | refused | failed | exists | kept | missing.</summary>
        public string Status;
        public string Reason;

        /// <summary>The part is in the chart now because of this run.</summary>
        public bool Written => Status is "added" or "regenerated";
    }

    /// <summary>What a finished supplement run reported.</summary>
    public sealed class SupplementOutcome
    {
        public bool Ok;
        /// <summary>The chart file was changed (at least one part added or regenerated).</summary>
        public bool Written;
        public string Error;
        public readonly List<SupplementPart> Parts = new();
        /// <summary>A YouTube URL was given: whether its audio lined up with the chart (null without a URL).</summary>
        public bool? YoutubeUsed;
        public double YoutubeOffset;
        public string YoutubeReason;
    }

    /// <summary>
    /// Runs the rhythm_game_generator's supplement script (scripts/supplement_chart.py, a separate Python program
    /// on the player's machine) on one installed chart: it adds the parts the chart lacks (vocals, drums, bass,
    /// keys) and never touches a hand-charted part. Nothing of the generator ships with the game;
    /// this is the same "run the player's program" pattern as <see cref="OnyxConverter"/>. Pure C# (no Unity).
    /// <para>
    /// The script prints one JSON object per line on stdout: <c>progress</c> (stage, fraction, message),
    /// <c>part</c> (part, status, reason), <c>log</c>, and finally <c>result</c> (ok, written, parts, youtube) or
    /// <c>error</c>. Its own logging goes to stderr.
    /// </para>
    /// </summary>
    public static class ChartSupplementer
    {
        public const string SCRIPT = "scripts/supplement_chart.py";
        public const string DEFAULT_PARTS = "vocals,drums,bass,keys";

        /// <summary>
        /// The longest the script may stay silent. It reports every step, and every 15 s while it waits for free memory,
        /// so a long wait is not a hang.
        /// </summary>
        private const int TIMEOUT_MS = 60 * 60 * 1000;
        private const int KEEP_STDERR_LINES = 30;

        /// <summary>The generator checkout (the folder holding scripts/supplement_chart.py), or null.</summary>
        public static string FindGenerator(string configured)
        {
            if (string.IsNullOrWhiteSpace(configured)) return null;

            string folder = configured.Trim();
            // Accept the script itself too
            if (File.Exists(folder) && string.Equals(Path.GetFileName(folder), "supplement_chart.py",
                StringComparison.OrdinalIgnoreCase))
            {
                folder = Path.GetDirectoryName(Path.GetDirectoryName(folder));
            }

            return folder != null && File.Exists(Path.Combine(folder, SCRIPT)) ? folder : null;
        }

        /// <summary><paramref name="configured"/> when it exists, else the generator's own virtualenv, else null.</summary>
        public static string FindPython(string configured, string generator)
        {
            if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured.Trim()))
            {
                return configured.Trim();
            }
            if (generator == null) return null;

            foreach (string candidate in new[]
            {
                Path.Combine(generator, ".venv", "Scripts", "python.exe"),
                Path.Combine(generator, ".venv", "bin", "python"),
            })
            {
                if (File.Exists(candidate)) return candidate;
            }
            return null;
        }

        /// <summary>
        /// The chart the generator should supplement for an installed download: the .sng file, or the folder
        /// holding notes.mid/notes.chart (the download's folder or the only chart folder inside it). Null when
        /// there is nothing it can supplement (a CON package, an archive left for manual extraction, a pack of
        /// several songs).
        /// </summary>
        public static string FindChart(string installedPath)
        {
            if (string.IsNullOrEmpty(installedPath)) return null;

            if (File.Exists(installedPath))
            {
                return installedPath.EndsWith(".sng", StringComparison.OrdinalIgnoreCase) ? installedPath : null;
            }
            if (!Directory.Exists(installedPath)) return null;

            string found = null;
            var pending = new Queue<(string Path, int Depth)>();
            pending.Enqueue((installedPath, 0));
            while (pending.Count > 0)
            {
                var (folder, depth) = pending.Dequeue();
                if (IsChartFolder(folder))
                {
                    if (found != null) return null;
                    found = folder;
                    continue;
                }
                if (depth >= 3) continue;
                foreach (string child in Directory.GetDirectories(folder))
                {
                    pending.Enqueue((child, depth + 1));
                }
            }
            return found;
        }

        private static bool IsChartFolder(string folder)
        {
            return File.Exists(Path.Combine(folder, "notes.mid")) || File.Exists(Path.Combine(folder, "notes.chart"));
        }

        /// <summary>
        /// Runs the script (hidden, low priority) and returns its result. <paramref name="onEvent"/> gets every
        /// JSON line as it arrives, on a worker thread. Cancelling kills the script and everything it started.
        /// </summary>
        public static SupplementOutcome Run(string python, string generator, string chart, string audioUrl,
            string lyrics, Action<JObject> onEvent, CancellationToken cancellationToken)
        {
            string lyricsFile = null;
            try
            {
                var args = new StringBuilder("-u ");
                args.Append(ChartArchives.Quote(Path.Combine(generator, SCRIPT)));
                args.Append(' ').Append(ChartArchives.Quote(chart));
                args.Append(" --parts ").Append(DEFAULT_PARTS);
                args.Append(" --repo-root ").Append(ChartArchives.Quote(generator));
                if (!string.IsNullOrWhiteSpace(audioUrl))
                {
                    args.Append(" --audio-url ").Append(ChartArchives.Quote(audioUrl.Trim()));
                }
                if (!string.IsNullOrWhiteSpace(lyrics))
                {
                    lyricsFile = Path.Combine(Path.GetTempPath(), "yarg_supplement_" + Guid.NewGuid().ToString("N") +
                        ".txt");
                    File.WriteAllText(lyricsFile, lyrics.Replace("\r\n", "\n"), new UTF8Encoding(false));
                    args.Append(" --lyrics-file ").Append(ChartArchives.Quote(lyricsFile));
                }

                return RunProcess(python, generator, args.ToString(), onEvent, cancellationToken);
            }
            finally
            {
                if (lyricsFile != null) ChartArchives.DeletePathQuietly(lyricsFile);
            }
        }

        private static SupplementOutcome RunProcess(string python, string generator, string arguments,
            Action<JObject> onEvent, CancellationToken cancellationToken)
        {
            var outcome = new SupplementOutcome();
            bool finished = false;
            var stderr = new Queue<string>();

            var info = new ProcessStartInfo(python, arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                WorkingDirectory = generator,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            info.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";
            info.EnvironmentVariables["PYTHONSAFEPATH"] = "1";
            info.EnvironmentVariables["PYTHONPATH"] = generator;

            using var process = new Process { StartInfo = info };
            var silence = Stopwatch.StartNew();
            process.OutputDataReceived += (_, e) =>
            {
                lock (silence) silence.Restart();
                var ev = ParseLine(e.Data);
                if (ev == null) return;
                lock (outcome)
                {
                    if (Apply(outcome, ev)) finished = true;
                }
                try
                {
                    onEvent?.Invoke(ev);
                }
                catch (Exception)
                {
                    // A display problem must not stop the run
                }
            };
            process.ErrorDataReceived += (_, e) =>
            {
                if (string.IsNullOrWhiteSpace(e.Data)) return;
                lock (stderr)
                {
                    stderr.Enqueue(e.Data);
                    while (stderr.Count > KEEP_STDERR_LINES) stderr.Dequeue();
                }
            };

            try
            {
                process.Start();
            }
            catch (Exception ex)
            {
                throw new ChartSourceException($"Could not start Python ({python}): {ex.Message}");
            }

            try
            {
                // The game comes first: a heavy background job must not steal its frames
                process.PriorityClass = ProcessPriorityClass.BelowNormal;
            }
            catch (Exception)
            {
                // Not allowed on some systems; the run still works
            }

            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            while (!process.WaitForExit(250))
            {
                bool hangs;
                lock (silence) hangs = silence.ElapsedMilliseconds > TIMEOUT_MS;
                if (cancellationToken.IsCancellationRequested || hangs)
                {
                    KillTree(process);
                    cancellationToken.ThrowIfCancellationRequested();
                    throw new ChartSourceException("The generator said nothing for an hour and was stopped.");
                }
            }

            // Flushes the async readers
            process.WaitForExit();

            lock (outcome)
            {
                if (!finished)
                {
                    string tail;
                    lock (stderr) tail = LastLine(stderr);
                    outcome.Ok = false;
                    outcome.Error ??= $"The generator stopped (exit code {process.ExitCode})" +
                        (tail != null ? ": " + tail : ".");
                }
                return outcome;
            }
        }

        /// <summary>A JSON object from one stdout line, or null for anything else.</summary>
        internal static JObject ParseLine(string line)
        {
            if (string.IsNullOrWhiteSpace(line)) return null;
            line = line.Trim();
            if (!line.StartsWith("{")) return null;
            try
            {
                return JObject.Parse(line);
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>Folds one event into the outcome; true when it was the final one.</summary>
        internal static bool Apply(SupplementOutcome outcome, JObject ev)
        {
            string kind = (string) ev["event"];
            switch (kind)
            {
                case "part":
                    SetPart(outcome, ev);
                    return false;
                case "error":
                    outcome.Ok = false;
                    outcome.Error = (string) ev["error"] ?? "unknown error";
                    return true;
                case "result":
                    outcome.Ok = (bool?) ev["ok"] ?? false;
                    outcome.Written = (bool?) ev["written"] ?? false;
                    if (ev["parts"] is JArray parts)
                    {
                        outcome.Parts.Clear();
                        foreach (var p in parts)
                        {
                            if (p is JObject part) SetPart(outcome, part);
                        }
                    }
                    if (ev["youtube"] is JObject youtube)
                    {
                        outcome.YoutubeUsed = (bool?) youtube["used"] ?? false;
                        outcome.YoutubeOffset = (double?) youtube["offset_s"] ?? 0.0;
                        outcome.YoutubeReason = (string) youtube["reason"];
                    }
                    return true;
                default:
                    return false;
            }
        }

        private static void SetPart(SupplementOutcome outcome, JObject ev)
        {
            string name = (string) ev["part"];
            if (string.IsNullOrEmpty(name)) return;

            var part = outcome.Parts.Find(p => p.Part == name);
            if (part == null)
            {
                part = new SupplementPart { Part = name };
                outcome.Parts.Add(part);
            }
            part.Status = (string) ev["status"] ?? part.Status;
            part.Reason = (string) ev["reason"];
        }

        /// <summary>"added vocals, drums; refused bass (reason); keys: no keys charter".</summary>
        public static string Summary(SupplementOutcome outcome)
        {
            if (!outcome.Ok) return outcome.Error ?? "failed";

            var added = new List<string>();
            var refused = new List<string>();
            var present = new List<string>();
            foreach (var part in outcome.Parts)
            {
                if (part.Written) added.Add(part.Part);
                else if (part.Status is "exists") present.Add(part.Part);
                else if (part.Status is "refused" or "failed" or "kept")
                {
                    refused.Add(part.Part + (string.IsNullOrEmpty(part.Reason) ? string.Empty : $" ({Short(part.Reason)})"));
                }
            }

            var sb = new StringBuilder();
            sb.Append(added.Count > 0 ? "added " + string.Join(", ", added) : "nothing added");
            if (refused.Count > 0) sb.Append("; skipped ").Append(string.Join("; ", refused));
            if (present.Count > 0) sb.Append("; already charted: ").Append(string.Join(", ", present));
            if (outcome.YoutubeUsed == false)
            {
                sb.Append("; YouTube audio not used (").Append(Short(outcome.YoutubeReason ?? "did not line up"))
                    .Append(')');
            }
            return sb.ToString();
        }

        private static string Short(string text)
        {
            text = text.Replace('\n', ' ').Trim();
            return text.Length > 90 ? text.Substring(0, 90) + "..." : text;
        }

        private static string LastLine(Queue<string> lines)
        {
            string last = null;
            foreach (string line in lines) last = line.Trim();
            if (last == null) return null;
            return last.Length > 200 ? last.Substring(0, 200) : last;
        }

        /// <summary>Kills the script and its children (the separator runs in a second Python).</summary>
        private static void KillTree(Process process)
        {
            try
            {
                if (Environment.OSVersion.Platform == PlatformID.Win32NT)
                {
                    using var taskkill = Process.Start(new ProcessStartInfo("taskkill",
                        $"/PID {process.Id} /T /F")
                    {
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        WindowStyle = ProcessWindowStyle.Hidden,
                    });
                    taskkill?.WaitForExit(5000);
                }

                if (!process.HasExited) process.Kill();
                process.WaitForExit(5000);
            }
            catch (Exception)
            {
                // Already gone
            }
        }
    }
}
