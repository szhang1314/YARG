using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Threading;

namespace YARG.Downloads
{
    /// <summary>
    /// Puts a downloaded file into the song folder according to what it really is (checked from its first
    /// bytes, not its name). Pure C# (no Unity). Layout, with "Base" = "Artist - Name (Charter)":
    /// <list type="bullet">
    /// <item>.sng: "Base.sng" (YARG loads it as is);</item>
    /// <item>.zip: extracted into the folder "Base" (a single top-level folder inside the zip is flattened);</item>
    /// <item>Rock Band CON/LIVE/PIRS: "Base_rb3con" (YARG scans any non-.sng file for CON packages);</item>
    /// <item>.rar / .7z: extracted into the folder "Base" like a zip, with the system's bsdtar (see
    /// <see cref="ChartArchives"/>); where there is none, saved as "Base.rar" / "Base.7z" for manual extraction.</item>
    /// </list>
    /// Rock Band CON files whose audio is encrypted are found afterwards by <see cref="ChartConCheck"/>.
    /// </summary>
    public static class ChartInstaller
    {
        /// <summary>Refuse archives that would unpack to more than this (zip bombs, or a whole pack by mistake).</summary>
        private const long MAX_EXTRACTED_BYTES = 8L * 1024 * 1024 * 1024;

        private const int HEADER_BYTES = 16;

        public readonly struct InstallResult
        {
            /// <summary>The installed file or folder.</summary>
            public readonly string Path;
            public readonly ChartFileKind Kind;

            public InstallResult(string path, ChartFileKind kind)
            {
                Path = path;
                Kind = kind;
            }

            /// <summary>The archive was saved but YARG can't open it until the player extracts it.</summary>
            public bool NeedsManualExtraction => Kind is ChartFileKind.Rar or ChartFileKind.SevenZip &&
                !Directory.Exists(Path);
        }

        public static ChartFileKind Sniff(byte[] header)
        {
            bool Starts(params byte[] magic)
            {
                if (header.Length < magic.Length) return false;
                for (int i = 0; i < magic.Length; i++)
                {
                    if (header[i] != magic[i]) return false;
                }
                return true;
            }

            if (Starts((byte) 'S', (byte) 'N', (byte) 'G', (byte) 'P', (byte) 'K', (byte) 'G')) return ChartFileKind.Sng;
            // Local file header, or an empty archive's end-of-central-directory record
            if (Starts(0x50, 0x4B, 0x03, 0x04) || Starts(0x50, 0x4B, 0x05, 0x06)) return ChartFileKind.Zip;
            if (Starts((byte) 'C', (byte) 'O', (byte) 'N', (byte) ' ') ||
                Starts((byte) 'L', (byte) 'I', (byte) 'V', (byte) 'E') ||
                Starts((byte) 'P', (byte) 'I', (byte) 'R', (byte) 'S')) return ChartFileKind.Con;
            if (Starts((byte) 'R', (byte) 'a', (byte) 'r', (byte) '!', 0x1A, 0x07)) return ChartFileKind.Rar;
            if (Starts((byte) '7', (byte) 'z', 0xBC, 0xAF, 0x27, 0x1C)) return ChartFileKind.SevenZip;
            return ChartFileKind.Unknown;
        }

        public static ChartFileKind Sniff(string filePath)
        {
            return Sniff(ChartHttp.ReadHeader(filePath, HEADER_BYTES));
        }

        /// <summary>True when the bytes look like a web page (a host that wants a browser visit).</summary>
        public static bool LooksLikeHtml(byte[] header)
        {
            int i = 0;
            // Skip a UTF-8 BOM and leading whitespace
            if (header.Length >= 3 && header[0] == 0xEF && header[1] == 0xBB && header[2] == 0xBF) i = 3;
            while (i < header.Length && header[i] is (byte) ' ' or (byte) '\t' or (byte) '\r' or (byte) '\n') i++;
            return i < header.Length && header[i] == (byte) '<';
        }

        /// <summary>Where a chart of <paramref name="kind"/> is installed in <paramref name="folder"/>.</summary>
        public static string GetTargetPath(RemoteChart chart, string folder, ChartFileKind kind)
        {
            return Path.Combine(folder, ChartNaming.MakeFileName(chart, Suffix(kind)));
        }

        public static bool TargetExists(string path) => File.Exists(path) || Directory.Exists(path);

        /// <summary>Where the archive <paramref name="tempPath"/> is extracted before it is moved to its place.</summary>
        private static string Staging(string tempPath) => tempPath + ".extracting";

        /// <summary>Deletes what an interrupted download to <paramref name="tempPath"/> left behind.</summary>
        internal static void DeleteLeftovers(string tempPath)
        {
            DeletePathQuietly(tempPath);
            DeletePathQuietly(Staging(tempPath));
            DeletePathQuietly(ChartArchives.Raw(Staging(tempPath)));
        }

        /// <summary>
        /// Installs the downloaded <paramref name="tempPath"/> (which is consumed). An existing file or folder is
        /// replaced only when it is <paramref name="replaceablePath"/> (the one the player agreed to replace);
        /// otherwise " (2)", " (3)"... is added to the name.
        /// </summary>
        /// <exception cref="ChartSourceException">Unknown file type, unsafe or oversized archive.</exception>
        public static InstallResult Install(string tempPath, string folder, RemoteChart chart, string replaceablePath,
            CancellationToken cancellationToken)
        {
            var kind = Sniff(tempPath);
            if (kind == ChartFileKind.Unknown)
            {
                throw new ChartSourceException("The downloaded file is not a chart file YARG knows (.sng, .zip or CON).");
            }

            string target = GetTargetPath(chart, folder, kind);
            for (int n = 2; TargetExists(target) && !SamePath(target, replaceablePath); n++)
            {
                target = Path.Combine(folder, ChartNaming.MakeFileName(chart, $" ({n})" + Suffix(kind)));
            }

            if (Extractable(kind))
            {
                string staging = Staging(tempPath);
                try
                {
                    DeletePath(staging);
                    if (kind == ChartFileKind.Zip)
                    {
                        Extract(tempPath, staging, cancellationToken);
                    }
                    else
                    {
                        ChartArchives.Extract(ChartArchives.FindTar(), tempPath, staging, MAX_EXTRACTED_BYTES,
                            cancellationToken);
                    }
                    DeletePath(target);
                    Directory.Move(staging, target);
                }
                catch
                {
                    DeletePathQuietly(staging);
                    throw;
                }

                File.Delete(tempPath);
                return new InstallResult(target, kind);
            }

            if (File.Exists(target))
            {
                File.Replace(tempPath, target, null);
            }
            else
            {
                DeletePath(target);
                File.Move(tempPath, target);
            }

            return new InstallResult(target, kind);
        }

        /// <summary>Whether a download of <paramref name="kind"/> is unpacked into a folder.</summary>
        public static bool Extractable(ChartFileKind kind)
        {
            return kind switch
            {
                ChartFileKind.Zip                            => true,
                ChartFileKind.Rar or ChartFileKind.SevenZip => ChartArchives.FindTar() != null,
                _                                            => false,
            };
        }

        private static string Suffix(ChartFileKind kind)
        {
            if (Extractable(kind)) return string.Empty;

            return kind switch
            {
                ChartFileKind.Sng      => ".sng",
                ChartFileKind.Con      => "_rb3con",
                ChartFileKind.Rar      => ".rar",
                ChartFileKind.SevenZip => ".7z",
                // Zip (and an unknown kind, which a source may expect to be a zip): a folder
                _                      => string.Empty,
            };
        }

        /// <summary>Extracts a zip into <paramref name="destination"/>, refusing entries that escape it.</summary>
        private static void Extract(string zipPath, string destination, CancellationToken cancellationToken)
        {
            Directory.CreateDirectory(destination);
            string root = Path.GetFullPath(destination).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;

            try
            {
                using var archive = ZipFile.OpenRead(zipPath);
                string strip = CommonTopFolder(archive.Entries);

                long total = 0;
                foreach (var entry in archive.Entries)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    string name = entry.FullName.Replace('\\', '/');
                    if (IsJunk(name)) continue;
                    if (strip != null) name = name.Substring(strip.Length);
                    if (name.Length == 0) continue;

                    string path = Path.GetFullPath(Path.Combine(destination, name));
                    if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new ChartSourceException("The zip contains an unsafe file path, so it was not extracted.");
                    }

                    if (name.EndsWith("/"))
                    {
                        Directory.CreateDirectory(path);
                        continue;
                    }

                    total += entry.Length;
                    if (total > MAX_EXTRACTED_BYTES)
                    {
                        throw new ChartSourceException("The zip is too large to extract (over 8 GB).");
                    }

                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    entry.ExtractToFile(path, true);
                }
            }
            catch (InvalidDataException ex)
            {
                throw new ChartSourceException("The downloaded zip is damaged and could not be extracted.", ex);
            }
        }

        /// <summary>"Folder/" when every entry is inside that one folder, else null.</summary>
        private static string CommonTopFolder(IReadOnlyCollection<ZipArchiveEntry> entries)
        {
            string top = null;
            foreach (var entry in entries)
            {
                string name = entry.FullName.Replace('\\', '/');
                if (IsJunk(name)) continue;

                int slash = name.IndexOf('/');
                if (slash <= 0) return null; // a file at the root
                string first = name.Substring(0, slash + 1);
                if (top == null) top = first;
                else if (!string.Equals(top, first, StringComparison.Ordinal)) return null;
            }
            return top;
        }

        /// <summary>macOS resource forks that some zips carry.</summary>
        private static bool IsJunk(string name)
        {
            return name.StartsWith("__MACOSX/", StringComparison.Ordinal) || name.EndsWith("/.DS_Store") ||
                name == ".DS_Store";
        }

        private static bool SamePath(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
            return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
        }

        private static void DeletePath(string path)
        {
            if (Directory.Exists(path)) Directory.Delete(path, true);
            else if (File.Exists(path)) File.Delete(path);
        }

        private static void DeletePathQuietly(string path)
        {
            try
            {
                DeletePath(path);
            }
            catch (Exception)
            {
                // Best effort: a leftover ".extracting" folder is harmless
            }
        }
    }
}
