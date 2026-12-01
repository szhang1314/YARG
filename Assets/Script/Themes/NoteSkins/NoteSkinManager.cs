using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using YARG.Core.Logging;
using YARG.Helpers;
using YARG.Settings.Customization;

namespace YARG.Themes.NoteSkins
{
    /// <summary>
    /// Finds note skin folders, keeps the per-profile choice and hands out loaded skins.
    /// <list type="bullet">
    /// <item>User skins: <c>&lt;persistent data&gt;/custom/noteSkins/&lt;SkinName&gt;/</c></item>
    /// <item>Built-in examples: <c>StreamingAssets/noteSkins/&lt;SkinName&gt;/</c> (a user folder of the same name wins)</item>
    /// <item>Choice per profile: <c>&lt;persistent data&gt;/noteSkinSelections.json</c> (profile id -> skin name),
    /// kept outside the profile because the profile class lives in the YARG.Core submodule.</item>
    /// </list>
    /// </summary>
    public static class NoteSkinManager
    {
        public const string FOLDER_NAME = "noteSkins";
        private const string SELECTIONS_FILE = "noteSkinSelections.json";

        public static string UserDirectory => Path.Combine(CustomContentManager.CustomizationDirectory, FOLDER_NAME);
        public static string BuiltInDirectory => Path.Combine(PathHelper.StreamingAssetsPath, FOLDER_NAME);
        private static string SelectionsPath => Path.Combine(PathHelper.PersistentDataPath, SELECTIONS_FILE);

        private struct SkinFolder
        {
            public string Directory;
            public bool BuiltIn;
        }

        private static readonly Dictionary<string, SkinFolder> _folders = new(StringComparer.OrdinalIgnoreCase);
        private static readonly List<string> _names = new();
        private static bool _scanned;

        private static readonly Dictionary<string, NoteSkin> _loaded = new(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, string> _fingerprints = new(StringComparer.OrdinalIgnoreCase);
        private static int _loadVersion;

        private static Dictionary<Guid, string> _selections;

        /// <summary>Skin names, sorted, user skins and built-ins together.</summary>
        public static IReadOnlyList<string> SkinNames
        {
            get
            {
                if (!_scanned) Rescan();
                return _names;
            }
        }

        public static bool IsBuiltIn(string name)
        {
            return _folders.TryGetValue(name, out var folder) && folder.BuiltIn;
        }

        /// <summary>Re-reads the skin folders. Called whenever the profile sidebar opens.</summary>
        public static void Rescan()
        {
            _scanned = true;
            _folders.Clear();
            _names.Clear();

            try
            {
                Directory.CreateDirectory(UserDirectory);
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, "Note skins: could not create the custom folder.");
            }

            AddFolders(BuiltInDirectory, true);
            AddFolders(UserDirectory, false);

            _names.AddRange(_folders.Keys.OrderBy(i => i, StringComparer.OrdinalIgnoreCase));
        }

        private static void AddFolders(string root, bool builtIn)
        {
            try
            {
                if (!Directory.Exists(root)) return;

                foreach (var dir in Directory.EnumerateDirectories(root))
                {
                    _folders[Path.GetFileName(dir)] = new SkinFolder { Directory = dir, BuiltIn = builtIn };
                }
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, $"Note skins: could not list `{root}`.");
            }
        }

        #region Per-profile choice

        /// <returns>The skin name chosen for the profile, or null for the theme's own notes.</returns>
        public static string GetSelection(Guid profileId)
        {
            LoadSelections();
            return _selections.TryGetValue(profileId, out var name) ? name : null;
        }

        public static void SetSelection(Guid profileId, string skinName)
        {
            LoadSelections();

            if (string.IsNullOrEmpty(skinName))
            {
                if (!_selections.Remove(profileId)) return;
            }
            else
            {
                if (_selections.TryGetValue(profileId, out var old) && old == skinName) return;
                _selections[profileId] = skinName;
            }

            try
            {
                File.WriteAllText(SelectionsPath, JsonConvert.SerializeObject(_selections, Formatting.Indented));
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, "Note skins: could not save the profile choices.");
            }
        }

        private static void LoadSelections()
        {
            if (_selections != null) return;

            _selections = new Dictionary<Guid, string>();
            try
            {
                if (File.Exists(SelectionsPath))
                {
                    _selections = JsonConvert.DeserializeObject<Dictionary<Guid, string>>(
                        File.ReadAllText(SelectionsPath)) ?? new Dictionary<Guid, string>();
                }
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, "Note skins: could not read the profile choices.");
            }
        }

        #endregion

        #region Loading

        /// <summary>
        /// The loaded skin a profile plays with, or null to use the theme's notes. A skin whose files changed
        /// since it was loaded is reloaded (call this outside of gameplay: it may destroy old cached prefabs).
        /// </summary>
        public static NoteSkin GetSkinForProfile(Guid profileId)
        {
            var name = GetSelection(profileId);
            if (string.IsNullOrEmpty(name)) return null;

            if (!_scanned || !_folders.ContainsKey(name)) Rescan();

            if (!_folders.TryGetValue(name, out var folder))
            {
                YargLogger.LogFormatWarning("Note skin `{0}` was not found. Using the theme's notes.", name);
                return null;
            }

            var fingerprint = Fingerprint(folder.Directory);
            if (_loaded.TryGetValue(name, out var skin))
            {
                if (skin.Directory == folder.Directory && _fingerprints.GetValueOrDefault(name) == fingerprint)
                {
                    return skin;
                }

                Unload(name);
            }

            try
            {
                skin = NoteSkin.Load(name, folder.Directory, folder.BuiltIn, ++_loadVersion);
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, $"Note skin `{name}` failed to load. Using the theme's notes.");
                return null;
            }

            _loaded[name] = skin;
            _fingerprints[name] = fingerprint;
            return skin;
        }

        private static void Unload(string name)
        {
            if (!_loaded.Remove(name, out var skin)) return;

            if (ThemeManager.Instance != null)
            {
                ThemeManager.Instance.RemoveCachedNotePrefabs(skin);
            }

            skin.Dispose();
            _fingerprints.Remove(name);
        }

        private static string Fingerprint(string directory)
        {
            try
            {
                long latest = Directory.GetLastWriteTimeUtc(directory).Ticks;
                int count = 0;
                foreach (var file in Directory.EnumerateFiles(directory))
                {
                    count++;
                    latest = Math.Max(latest, File.GetLastWriteTimeUtc(file).Ticks);
                }

                return $"{count}:{latest}";
            }
            catch
            {
                return string.Empty;
            }
        }

        #endregion
    }
}
