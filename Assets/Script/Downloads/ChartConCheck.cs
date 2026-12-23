using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using YARG.Core.IO;
using YARG.Core.Logging;

namespace YARG.Downloads
{
    /// <summary>
    /// Finds Rock Band CON/LIVE packages whose audio YARG can't play. YARG.Core loads a CON only when its .mogg is
    /// unencrypted (version 0x0A) or YARG's own format (0xF0); anything else is skipped by the song scan with
    /// "Mogg file uses unsupported encryption" in badsongs.txt. Most Rock Band 3 customs on RhythmVerse are built
    /// with Magma/C3 tools, which encrypt the mogg (0x0B-0x0D) so an Xbox can play them. Pure C# over YARG.Core.
    /// </summary>
    public static class ChartConCheck
    {
        private const int UNENCRYPTED_MOGG = 0x0A;
        private const int YARG_MOGG        = 0xF0;

        public readonly struct EncryptedCon
        {
            public readonly string Path;
            /// <summary>Number of songs (.mogg files) in the package; more than one is a pack.</summary>
            public readonly int Songs;

            [JsonConstructor]
            public EncryptedCon(string path, int songs)
            {
                Path = path;
                Songs = songs;
            }
        }

        /// <summary>The CON packages at <paramref name="path"/> (a file, or a folder searched recursively) that
        /// hold at least one encrypted mogg.</summary>
        public static List<EncryptedCon> FindEncrypted(string path)
        {
            var result = new List<EncryptedCon>();
            IEnumerable<string> files;
            if (File.Exists(path))
            {
                files = new[] { path };
            }
            else if (Directory.Exists(path))
            {
                files = Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories);
            }
            else
            {
                return result;
            }

            foreach (string file in files)
            {
                if (IsConPackage(file, out int moggs, out int encrypted) && encrypted > 0)
                {
                    result.Add(new EncryptedCon(file, moggs));
                }
            }
            return result;
        }

        /// <summary>True for a readable CON/LIVE/PIRS package, with its mogg counts.</summary>
        public static bool IsConPackage(string file, out int moggs, out int encrypted)
        {
            moggs = 0;
            encrypted = 0;
            try
            {
                string extension = Path.GetExtension(file).ToLowerInvariant();
                // Chart folders hold plenty of files that are never packages
                if (extension is ".ogg" or ".opus" or ".mp3" or ".wav" or ".png" or ".jpg" or ".jpeg" or ".mid" or
                    ".chart" or ".ini" or ".txt" or ".sng" or ".mp4" or ".webm")
                {
                    return false;
                }

                List<CONFileListing> listings;
                using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    listings = CONFile.TryParseListings(file, stream);
                }
                if (listings == null) return false;

                foreach (var listing in listings)
                {
                    if (listing.IsDirectory() || !listing.Name.EndsWith(".mogg", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    moggs++;
                    using var mogg = CONFileStream.CreateStream(file, listing);
                    var header = new byte[4];
                    int version = mogg.Read(header, 0, 4) == 4 ? BitConverter.ToInt32(header, 0) : -1;
                    if (version is not (UNENCRYPTED_MOGG or YARG_MOGG))
                    {
                        encrypted++;
                    }
                }
                return true;
            }
            catch (Exception ex)
            {
                YargLogger.LogException(ex, $"Could not check {file} for encrypted audio");
                return false;
            }
        }
    }
}
