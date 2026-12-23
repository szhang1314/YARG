using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace YARG.Downloads
{
    /// <summary>
    /// Converts a Rock Band CON whose audio YARG can't play (see <see cref="ChartConCheck"/>) into a Clone Hero
    /// folder (song.ini, notes.mid, .ogg audio) with Onyx (https://github.com/mtolly/onyx, GPL-3.0), a separate
    /// program the player installs. Nothing of Onyx ships with the game: we only run the player's onyx.exe, the
    /// same two commands its command line documents. Pure C# (no Unity).
    /// <list type="number">
    /// <item><c>onyx import song_rb3con --to project</c> (an Onyx project: song.yml, notes.mid, audio.mogg);</item>
    /// <item>add a Phase Shift / Clone Hero target ("ps") to song.yml;</item>
    /// <item><c>onyx build project/song.yml --target ps --to folder</c>.</item>
    /// </list>
    /// Checked with the Onyx desktop build (20251011, whose onyx.exe also runs these commands, silently) and the
    /// command-line build (20261111): about a minute per song, mostly audio encoding.
    /// </summary>
    public static class OnyxConverter
    {
        public const string RELEASES_URL = "https://github.com/mtolly/onyx/releases";

        private const int TIMEOUT_MS = 15 * 60 * 1000;

        /// <summary><paramref name="configured"/> when it exists, else Onyx's usual install locations, else null.</summary>
        public static string Find(string configured)
        {
            if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured))
            {
                return configured;
            }

            var candidates = new List<string>();
            foreach (var folder in new[]
            {
                Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86,
                Environment.SpecialFolder.LocalApplicationData,
            })
            {
                string root = Environment.GetFolderPath(folder);
                if (string.IsNullOrEmpty(root)) continue;
                candidates.Add(Path.Combine(root, "OnyxToolkit", "onyx.exe"));
                candidates.Add(Path.Combine(root, "Programs", "OnyxToolkit", "onyx.exe"));
            }

            foreach (string candidate in candidates)
            {
                if (File.Exists(candidate)) return candidate;
            }
            return null;
        }

        /// <summary>
        /// Onyx's project (in the temp folder) and the converted song before it is moved to its place. Always the same for
        /// one package, so what a crash left can be found again.
        /// </summary>
        private static (string Work, string Staging) WorkFolders(string conPath)
        {
            using var sha = SHA1.Create();
            string id = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(conPath))).Replace("-", "");
            return (Path.Combine(Path.GetTempPath(), "yarg_onyx_" + id), conPath + ".converting");
        }

        /// <summary>Deletes what an interrupted conversion of <paramref name="conPath"/> left behind.</summary>
        internal static void DeleteLeftovers(string conPath)
        {
            var (work, staging) = WorkFolders(conPath);
            ChartArchives.DeletePathQuietly(work);
            ChartArchives.DeletePathQuietly(staging);
        }

        /// <summary>
        /// Converts the CON at <paramref name="conPath"/> into a new folder next to it (named after the file, minus
        /// a "_rb3con" suffix) and deletes the CON. Returns the folder.
        /// </summary>
        /// <exception cref="ChartSourceException">Onyx failed; the CON is left in place.</exception>
        public static string Convert(string onyx, string conPath, CancellationToken cancellationToken)
        {
            var (work, staging) = WorkFolders(conPath);
            string project = Path.Combine(work, "project");
            string target = TargetFolder(conPath);

            try
            {
                ChartArchives.DeletePath(work);
                Directory.CreateDirectory(work);

                var (code, output) = ChartArchives.Run(onyx,
                    "import " + ChartArchives.Quote(conPath) + " --to " + ChartArchives.Quote(project), TIMEOUT_MS,
                    cancellationToken);
                string songYml = Path.Combine(project, "song.yml");
                if (code != 0 || !File.Exists(songYml))
                {
                    throw new ChartSourceException("Onyx could not read the file" + Details(output));
                }

                AddCloneHeroTarget(songYml);

                ChartArchives.DeletePath(staging);
                (code, output) = ChartArchives.Run(onyx,
                    "build " + ChartArchives.Quote(songYml) + " --target ps --to " + ChartArchives.Quote(staging),
                    TIMEOUT_MS, cancellationToken);
                if (code != 0 || !File.Exists(Path.Combine(staging, "song.ini")))
                {
                    throw new ChartSourceException("Onyx could not convert the song" + Details(output));
                }

                Directory.Move(staging, target);
                File.Delete(conPath);
                return target;
            }
            catch
            {
                ChartArchives.DeletePathQuietly(staging);
                throw;
            }
            finally
            {
                ChartArchives.DeletePathQuietly(work);
            }
        }

        /// <summary>
        /// Adds "ps: game: ps" under the project's top-level "targets:" (Onyx's import writes an rb3 target only).
        /// </summary>
        internal static void AddCloneHeroTarget(string songYml)
        {
            var lines = new List<string>(File.ReadAllLines(songYml));
            int targets = lines.FindIndex(l => l.TrimEnd() == "targets:");
            if (targets < 0)
            {
                lines.Add("targets:");
                targets = lines.Count - 1;
            }
            else if (lines.Exists(l => l.TrimEnd() == "  ps:"))
            {
                return;
            }

            lines.InsertRange(targets + 1, new[] { "  ps:", "    game: ps" });
            File.WriteAllLines(songYml, lines);
        }

        /// <summary>"X_rb3con" -> "X"; anything else gets " (converted)"; then " (2)"... if taken.</summary>
        private static string TargetFolder(string conPath)
        {
            string folder = Path.GetDirectoryName(conPath) ?? ".";
            string name = Path.GetFileName(conPath);
            const string SUFFIX = "_rb3con";
            name = name.EndsWith(SUFFIX, StringComparison.OrdinalIgnoreCase) && name.Length > SUFFIX.Length
                ? name.Substring(0, name.Length - SUFFIX.Length)
                : name + " (converted)";

            string target = Path.Combine(folder, name);
            for (int n = 2; Directory.Exists(target) || File.Exists(target); n++)
            {
                target = Path.Combine(folder, $"{name} ({n})");
            }
            return target;
        }

        private static string Details(string output)
        {
            // Onyx prints the reason last
            var lines = output.Split('\n');
            for (int i = lines.Length - 1; i >= 0; i--)
            {
                string line = lines[i].Trim();
                if (line.Length == 0) continue;
                return ": " + (line.Length > 200 ? line.Substring(0, 200) : line);
            }
            return ".";
        }
    }
}
