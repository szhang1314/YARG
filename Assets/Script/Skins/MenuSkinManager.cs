using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEngine;
using YARG.Core.Logging;
using YARG.Menu.Data;
using YARG.Settings.Customization;
using Object = UnityEngine.Object;

namespace YARG.Skins
{
    /// <summary>One folder in &lt;persistent&gt;/custom/menuSkins.</summary>
    public sealed class MenuSkin
    {
        public string Name;
        public string Directory;

        /// <summary>background.mp4/.webm/.png/.jpg/.jpeg (video first), or null.</summary>
        public string BackgroundPath;
        public bool BackgroundIsVideo;

        /// <summary>Black overlay over the background, 0 (none) to 1.</summary>
        public float BackgroundDim;

        /// <summary>Overrides for <see cref="MenuColors"/> fields, by field.</summary>
        public readonly Dictionary<FieldInfo, Color> Colors = new();
    }

    /// <summary>
    /// Menu skins: a background behind the menus (main menu, music library, settings) and colour overrides
    /// applied through YARG's central menu palette (<see cref="MenuData.Colors"/>).
    /// </summary>
    public static class MenuSkinManager
    {
        public const string FOLDER_NAME = "menuSkins";
        public const string SKIN_FILE   = "skin.json";
        public const string EXAMPLE_NAME = "Example";

        private static readonly string[] BACKGROUND_VIDEOS = { "background.mp4", "background.webm" };
        private static readonly string[] BACKGROUND_IMAGES = { "background.png", "background.jpg", "background.jpeg" };

        /// <summary>
        /// "accent", "text" and "secondaryText" in skin.json set these palette entries;
        /// a "colors" object can then set any <see cref="MenuColors"/> field by name.
        /// </summary>
        private static readonly Dictionary<string, string[]> ALIASES = new()
        {
            ["accent"] = new[]
            {
                nameof(MenuColors.BrightButton), nameof(MenuColors.HeaderPrimary),
                nameof(MenuColors.HeaderSelectedPrimary), nameof(MenuColors.HeaderSecondary),
                nameof(MenuColors.SubheaderPrimary), nameof(MenuColors.ActionPrimary),
                nameof(MenuColors.SetlistPrimary),
            },
            ["text"] = new[]
            {
                nameof(MenuColors.BrightText), nameof(MenuColors.PrimaryText),
                nameof(MenuColors.TrackDefaultPrimary), nameof(MenuColors.TrackSelectedPrimary),
            },
            ["secondaryText"] = new[]
            {
                nameof(MenuColors.TrackDefaultSecondary), nameof(MenuColors.TrackSelectedSecondary),
                nameof(MenuColors.HeaderTertiary),
            },
        };

        public static string Folder => Path.Combine(CustomContentManager.CustomizationDirectory, FOLDER_NAME);

        /// <summary>The selected skin, or null for Default.</summary>
        public static MenuSkin Current { get; private set; }

        /// <summary>Raised on the main thread when the selected skin changes.</summary>
        public static event Action SkinChanged;

        private static int _version;
        private static MenuColors _skinnedColors;
        private static MenuColors _skinnedFrom;
        private static int _skinnedVersion = -1;

        public static List<string> GetSkinNames()
        {
            var folder = Folder;
            if (!System.IO.Directory.Exists(folder))
            {
                return new List<string>();
            }

            return System.IO.Directory.EnumerateDirectories(folder)
                .Select(Path.GetFileName)
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        /// <summary>Setting callback: selects a skin by folder name ("" = Default).</summary>
        public static void Select(string name)
        {
            MenuSkin skin = null;
            if (!string.IsNullOrEmpty(name))
            {
                try
                {
                    skin = Load(name);
                }
                catch (Exception e)
                {
                    YargLogger.LogException(e, $"Menu skin \"{name}\" failed to load");
                }
            }

            Current = skin;
            _version++;

            try
            {
                SkinChanged?.Invoke();
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, "Menu skin: change handler failed");
            }
        }

        private static MenuSkin Load(string name)
        {
            var dir = Path.Combine(Folder, name);
            if (!System.IO.Directory.Exists(dir))
            {
                YargLogger.LogFormatWarning("Menu skin folder {0} not found; using the default look", dir);
                return null;
            }

            var skin = new MenuSkin { Name = name, Directory = dir };

            var files = new Dictionary<string, string>();
            foreach (var file in System.IO.Directory.EnumerateFiles(dir))
            {
                files.TryAdd(Path.GetFileName(file).ToLowerInvariant(), file);
            }

            foreach (var video in BACKGROUND_VIDEOS)
            {
                if (files.TryGetValue(video, out var path))
                {
                    skin.BackgroundPath = path;
                    skin.BackgroundIsVideo = true;
                    break;
                }
            }

            if (skin.BackgroundPath == null)
            {
                foreach (var image in BACKGROUND_IMAGES)
                {
                    if (files.TryGetValue(image, out var path))
                    {
                        skin.BackgroundPath = path;
                        break;
                    }
                }
            }

            if (files.TryGetValue(SKIN_FILE, out var jsonPath))
            {
                ParseJson(skin, File.ReadAllText(jsonPath));
            }

            YargLogger.LogInfo($"Menu skin \"{name}\": background {skin.BackgroundPath ?? "none"}, {skin.Colors.Count} colour overrides");
            return skin;
        }

        private static void ParseJson(MenuSkin skin, string json)
        {
            JObject root;
            try
            {
                root = JObject.Parse(json);
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, $"Menu skin \"{skin.Name}\": skin.json is not valid JSON");
                return;
            }

            if (root["backgroundDim"] is JValue dim && dim.Type is JTokenType.Float or JTokenType.Integer)
            {
                skin.BackgroundDim = Mathf.Clamp01((float) dim);
            }

            foreach (var (alias, fields) in ALIASES)
            {
                if (root[alias] is JValue value && ChartSkin.TryParseColor((string) value, out var color))
                {
                    foreach (var fieldName in fields)
                    {
                        skin.Colors[typeof(MenuColors).GetField(fieldName)] = color;
                    }
                }
            }

            if (root["colors"] is JObject colors)
            {
                foreach (var property in colors.Properties())
                {
                    var field = typeof(MenuColors).GetField(property.Name,
                        BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
                    if (field == null || field.FieldType != typeof(Color))
                    {
                        YargLogger.LogFormatWarning("Menu skin: unknown colour \"{0}\"", property.Name);
                        continue;
                    }

                    if (ChartSkin.TryParseColor((string) property.Value, out var color))
                    {
                        skin.Colors[field] = color;
                    }
                }
            }
        }

        /// <summary>
        /// The palette menus should use: the original, or a copy with the skin's colours.
        /// The copy is rebuilt only when the skin changes. The original asset is never modified.
        /// </summary>
        public static MenuColors ApplyColors(MenuColors original)
        {
            var skin = Current;
            if (original == null || skin == null || skin.Colors.Count == 0)
            {
                return original;
            }

            if (_skinnedColors != null && _skinnedFrom == original && _skinnedVersion == _version)
            {
                return _skinnedColors;
            }

            if (_skinnedColors != null)
            {
                Object.Destroy(_skinnedColors);
            }

            _skinnedColors = Object.Instantiate(original);
            _skinnedColors.name = original.name + " (" + skin.Name + ")";
            foreach (var (field, color) in skin.Colors)
            {
                field.SetValue(_skinnedColors, color);
            }

            _skinnedFrom = original;
            _skinnedVersion = _version;
            return _skinnedColors;
        }

        /// <summary>Creates the menuSkins folder (with the example skin the first time) and returns it.</summary>
        public static string EnsureFolder()
        {
            EnsureExampleSkin();
            System.IO.Directory.CreateDirectory(Folder);
            return Folder;
        }

        /// <summary>
        /// The first time the menuSkins folder is needed, creates it with an "Example" skin: a generated
        /// gradient background.png and a commented skin.json. Deleting the example later doesn't bring it back.
        /// Must run on the main thread (it uses a Texture2D).
        /// </summary>
        public static void EnsureExampleSkin()
        {
            try
            {
                if (System.IO.Directory.Exists(Folder))
                {
                    return;
                }

                var dir = Path.Combine(Folder, EXAMPLE_NAME);
                System.IO.Directory.CreateDirectory(dir);
                File.WriteAllBytes(Path.Combine(dir, "background.png"), CreateExampleBackground());
                File.WriteAllText(Path.Combine(dir, SKIN_FILE), EXAMPLE_JSON);
                YargLogger.LogFormatInfo("Created example menu skin in {0}", dir);
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, "Failed to create the example menu skin");
            }
        }

        private const string EXAMPLE_JSON = @"{
    ""_about"": ""Example YARG menu skin. Files: background.png/.jpg/.jpeg or background.mp4/.webm (video wins), and this skin.json (optional). Colours are #RRGGBB or #RRGGBBAA."",
    ""backgroundDim"": 0.2,
    ""accent"": ""#FF6FB5"",
    ""text"": ""#FFFFFF"",
    ""secondaryText"": ""#BFD0FF"",
    ""colors"": {
        ""ConfirmButton"": ""#3FD69A"",
        ""CancelButton"": ""#FF5C6C""
    }
}
";

        private static byte[] CreateExampleBackground()
        {
            const int width = 960;
            const int height = 540;

            var top = new Color32(48, 18, 84, 255);
            var bottom = new Color32(10, 72, 96, 255);
            var stripe = new Color32(255, 111, 181, 255);

            var pixels = new Color32[width * height];
            for (int y = 0; y < height; y++)
            {
                var row = Color32.Lerp(bottom, top, y / (float) (height - 1));
                for (int x = 0; x < width; x++)
                {
                    // Soft diagonal stripes so the image is clearly not YARG's own background
                    float band = Mathf.Repeat((x + y) / 90f, 1f);
                    float stripeAmount = band < 0.08f ? 0.18f : 0f;
                    pixels[y * width + x] = Color32.Lerp(row, stripe, stripeAmount);
                }
            }

            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
            try
            {
                texture.SetPixels32(pixels);
                texture.Apply();
                return texture.EncodeToPNG();
            }
            finally
            {
                Object.Destroy(texture);
            }
        }
    }
}
