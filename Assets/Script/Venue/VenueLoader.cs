using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using YARG.Helpers;
using YARG.Settings;
using YARG.Core.Song;
using YARG.Core.Venue;
using YARG.Core.IO;
using YARG.Core.Logging;
using Random = UnityEngine.Random;

namespace YARG.Venue
{
    public enum VenueSource
    {
        Global,
        Song,
    }

    /// <summary>How a background is picked from the global backgrounds folder when a song has none.</summary>
    public enum GlobalBackgroundMode
    {
        /// <summary>A random file each song, avoiding the last few picks.</summary>
        Shuffle,
        /// <summary>Always the file chosen in "Fixed Global Background".</summary>
        Fixed,
        /// <summary>The next file in name order each song, wrapping around.</summary>
        Sequential,
    }

    public static class VenueLoader
    {
        private static readonly string _venueFolder = Path.Combine(PathHelper.PersistentDataPath, "venue");
        private static readonly string _defaultVenue = Path.Combine(Application.streamingAssetsPath, "venue", "default.yarground");
        public static string VenueFolder
        {
            get
            {
                if (!Directory.Exists(_venueFolder))
                {
                    Directory.CreateDirectory(_venueFolder);
                }
                return _venueFolder;
            }
        }

        private static readonly string[] _validExtensions =
        {
            "*.yarground", "*.mp4", "*.mov", "*.webm", "*.png", "*.jpg", "*.jpeg"
        };

        /// <summary>Shuffle avoids repeating this many of the latest picks (fewer when the folder is small).</summary>
        private const int SHUFFLE_NO_REPEAT = 3;
        private static readonly List<string> _recentPicks = new();

#nullable enable
        public static BackgroundResult? GetVenue(SongEntry song, out VenueSource source)
        {
            BackgroundResult? result = null;
#nullable disable
            source = VenueSource.Song;
            if (!SettingsManager.Settings.DisablePerSongBackgrounds.Value)
            {
                result = song.LoadBackground();
            }

            if (!SettingsManager.Settings.DisableGlobalBackgrounds.Value && result == null)
            {
                source = VenueSource.Global;
                result = GetVenuePathFromGlobal();
            }

            if (!SettingsManager.Settings.DisableDefaultBackground.Value && result == null)
            {
                result = LoadDefaultVenue();
            }

            return result;
        }

        /// <summary>
        /// Every file the global backgrounds can use: the venue folder (all supported types, subfolders
        /// included) plus the launcher's venue folder (.yarground only), sorted by path.
        /// </summary>
        public static List<string> GetGlobalBackgroundFiles()
        {
            string venueFolder = VenueFolder;
            string launcherVenueFolder = PathHelper.VenuePath;
            var filePaths = new List<string>();
            foreach (var ext in _validExtensions)
            {
                filePaths.AddRange(Directory.EnumerateFiles(venueFolder, ext, PathHelper.SafeSearchOptions));
            }

            if (launcherVenueFolder != null && Directory.Exists(launcherVenueFolder))
            {
                // We limit ourselves to yarground here because that's all that will be downloaded by the launcher
                filePaths.AddRange(Directory.EnumerateFiles(launcherVenueFolder, "*.yarground", PathHelper.SafeSearchOptions));
            }

            return filePaths
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        /// <summary>A global background's path relative to the folder it is in.</summary>
        public static string GetGlobalBackgroundDisplayName(string path)
        {
            foreach (var root in new[] { _venueFolder, PathHelper.VenuePath })
            {
                if (!string.IsNullOrEmpty(root) && path.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                {
                    return path[root.Length..].TrimStart('\\', '/');
                }
            }
            return Path.GetFileName(path);
        }

#nullable enable
        private static BackgroundResult? GetVenuePathFromGlobal()
#nullable disable
        {
            var settings = SettingsManager.Settings;
            var files = GetGlobalBackgroundFiles();
            if (files.Count == 0)
            {
                return null;
            }

            // Candidates in the order they should be tried; a file that fails to load is skipped
            List<string> order;
            switch (settings.GlobalBackgroundMode.Value)
            {
                case GlobalBackgroundMode.Fixed:
                {
                    string chosen = settings.GlobalBackgroundFixedFile.Value;
                    if (!string.IsNullOrEmpty(chosen) && File.Exists(chosen))
                    {
                        order = new List<string> { chosen };
                        // Fall back to shuffling if the fixed file can't be loaded
                        order.AddRange(ShuffleOrder(files.Where(f => f != chosen).ToList()));
                    }
                    else
                    {
                        YargLogger.LogFormatWarning("Fixed global background \"{0}\" not found; shuffling instead", chosen);
                        order = ShuffleOrder(files);
                    }
                    break;
                }
                case GlobalBackgroundMode.Sequential:
                {
                    // Start after the last file shown (by name), wrapping around
                    string last = settings.LastGlobalBackground;
                    int start = 0;
                    if (!string.IsNullOrEmpty(last))
                    {
                        start = files.FindIndex(f => string.Compare(f, last, StringComparison.OrdinalIgnoreCase) > 0);
                        if (start < 0)
                        {
                            start = 0;
                        }
                    }
                    order = files.Skip(start).Concat(files.Take(start)).ToList();
                    break;
                }
                default:
                    order = ShuffleOrder(files);
                    break;
            }

            foreach (var file in order)
            {
                var result = TryLoadGlobalBackground(file);
                if (result != null)
                {
                    RememberPick(file, files.Count);
                    return result;
                }
            }
            return null;
        }

        /// <summary>A random order with the most recent picks moved to the back.</summary>
        private static List<string> ShuffleOrder(List<string> files)
        {
            var shuffled = new List<string>(files);
            for (int i = shuffled.Count - 1; i > 0; i--)
            {
                int j = Random.Range(0, i + 1);
                (shuffled[i], shuffled[j]) = (shuffled[j], shuffled[i]);
            }

            // Recent picks go last, oldest first, so they are only used when nothing else loads
            var fresh = shuffled.Where(f => !_recentPicks.Contains(f));
            var recent = _recentPicks.Where(shuffled.Contains);
            return fresh.Concat(recent).ToList();
        }

        private static void RememberPick(string file, int fileCount)
        {
            _recentPicks.Remove(file);
            _recentPicks.Add(file);

            // With N files, at most N - 1 can be avoided
            int keep = Math.Min(SHUFFLE_NO_REPEAT, Math.Max(0, fileCount - 1));
            while (_recentPicks.Count > keep)
            {
                _recentPicks.RemoveAt(0);
            }

            SettingsManager.Settings.LastGlobalBackground = file;
        }

#nullable enable
        private static BackgroundResult? TryLoadGlobalBackground(string file)
#nullable disable
        {
            try
            {
                switch (Path.GetExtension(file).ToLowerInvariant())
                {
                    case ".png":
                    case ".jpg":
                    case ".jpeg":
                        var image = YARGImage.Load(file);
                        if (image != null)
                        {
                            return new BackgroundResult(image);
                        }
                        YargLogger.LogFormatWarning("Global background image {0} failed to load", file);
                        return null;
                    case ".mp4":
                    case ".mov":
                    case ".webm":
                        return new BackgroundResult(BackgroundType.Video, File.OpenRead(file));
                    case ".yarground":
                        return new BackgroundResult(BackgroundType.Yarground, File.OpenRead(file));
                    default:
                        return null;
                }
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, $"Failed to open global background {file}");
                return null;
            }
        }

#nullable enable
        private static BackgroundResult? LoadDefaultVenue()
#nullable disable
        {
            if (!File.Exists(_defaultVenue))
            {
                YargLogger.LogWarning("Default venue not found. Build error?");
                return null;
            }

            return new BackgroundResult(BackgroundType.Yarground, File.OpenRead(_defaultVenue));
        }
    }
}
