using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;
using YARG.Core.Logging;
using YARG.Gameplay.Player;
using Object = UnityEngine.Object;

namespace YARG.Themes.NoteSkins
{
    /// <summary>
    /// One lane/colour of one gem type: the image to draw, its size on the highway and whether the colour
    /// profile tints it. Serializable so it survives <see cref="Object.Instantiate(Object)"/> of pooled notes
    /// (the materials are shared references, never copied).
    /// </summary>
    [Serializable]
    public struct NoteSkinSlot
    {
        public Material Normal;
        public Vector2  NormalSize;
        public bool     TintNormal;

        /// <summary>Null when the skin has no <c>_sp</c> image: the normal image is tinted with the SP colour.</summary>
        public Material StarPower;
        public Vector2  StarPowerSize;
        public bool     TintStarPower;
    }

    /// <summary>
    /// The images for one <see cref="ThemeNoteType"/> in one <see cref="VisualStyle"/>, indexed by the colour
    /// profile's fret index (<c>FiveFretGuitarFret</c>, <c>FourLaneDrumsFret</c>, <c>FiveLaneDrumsFret</c>).
    /// A slot whose <see cref="NoteSkinSlot.Normal"/> is null falls back to the theme model.
    /// </summary>
    public sealed class NoteSkinGem
    {
        public NoteSkinSlot[] Slots;
        public bool Flat;
    }

    /// <summary>
    /// A folder of gem images (see QOL_FORK.md, "qol/note-skins", for the file names).
    /// Textures are loaded lazily, once per file, and each gets one shared material.
    /// </summary>
    public sealed class NoteSkin : IDisposable
    {
        private const string SHADER_NAME = "YARG/NoteSkinUnlit";
        private const string STAR_POWER_SUFFIX = "_sp";

        private static readonly string[] _imageExtensions = { ".png", ".jpg", ".jpeg" };

        private static Shader _shader;

        public string Name { get; }
        public string Directory { get; }
        public bool BuiltIn { get; }

        /// <summary>Unique per load, used to key cached note prefabs so a reloaded skin builds new ones.</summary>
        public string CacheKey { get; }

        // skin.ini options
        public bool  Tint  { get; private set; }
        public float Scale { get; private set; } = 1f;
        public bool  Flat  { get; private set; }

        private readonly Dictionary<string, Color> _sustainColors = new(StringComparer.OrdinalIgnoreCase);

        // lower-case file stem -> path
        private readonly Dictionary<string, string> _files = new(StringComparer.OrdinalIgnoreCase);
        // lower-case file stem -> loaded image (null entry = failed to load)
        private readonly Dictionary<string, LoadedImage> _loaded = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<(VisualStyle, ThemeNoteType), NoteSkinGem> _gems = new();

        private sealed class LoadedImage
        {
            public Texture2D Texture;
            public Material  Material;
        }

        private NoteSkin(string name, string directory, bool builtIn, int version)
        {
            Name = name;
            Directory = directory;
            BuiltIn = builtIn;
            CacheKey = $"{name}#{version}";
        }

        public static NoteSkin Load(string name, string directory, bool builtIn, int version)
        {
            var skin = new NoteSkin(name, directory, builtIn, version);

            foreach (var file in System.IO.Directory.EnumerateFiles(directory))
            {
                var ext = Path.GetExtension(file);
                if (Array.FindIndex(_imageExtensions, e => e.Equals(ext, StringComparison.OrdinalIgnoreCase)) < 0)
                {
                    continue;
                }

                // A .png wins over a .jpg of the same name
                var stem = Path.GetFileNameWithoutExtension(file).Trim();
                if (!skin._files.ContainsKey(stem) || ext.Equals(".png", StringComparison.OrdinalIgnoreCase))
                {
                    skin._files[stem] = file;
                }
            }

            skin.ReadIni(Path.Combine(directory, "skin.ini"));

            YargLogger.LogFormatInfo("Note skin `{0}`: {1} image(s) found.", name, skin._files.Count);
            return skin;
        }

        private void ReadIni(string path)
        {
            if (!File.Exists(path)) return;

            try
            {
                foreach (var rawLine in File.ReadAllLines(path))
                {
                    var line = rawLine.Trim();
                    if (line.Length == 0 || line[0] is ';' or '#' or '[') continue;

                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;

                    var key = line[..eq].Trim().ToLowerInvariant();
                    var value = line[(eq + 1)..].Trim();

                    switch (key)
                    {
                        case "tint":
                            Tint = ParseBool(value);
                            break;
                        case "scale":
                            if (float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var scale))
                            {
                                Scale = Mathf.Clamp(scale, 0.1f, 3f);
                            }
                            break;
                        case "orientation":
                            Flat = value.Equals("flat", StringComparison.OrdinalIgnoreCase);
                            break;
                        default:
                            if (key.StartsWith("sustain_") && ColorUtility.TryParseHtmlString(
                                value.StartsWith("#") ? value : "#" + value, out var color))
                            {
                                _sustainColors[key["sustain_".Length..]] = color;
                            }
                            break;
                    }
                }
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, $"Failed to read {path}");
            }
        }

        private static bool ParseBool(string value)
        {
            return value.Equals("true", StringComparison.OrdinalIgnoreCase) ||
                value.Equals("yes", StringComparison.OrdinalIgnoreCase) ||
                value == "1";
        }

        #region Gem lookup

        /// <summary>
        /// Colour name per colour-profile fret index, or null when no image can map to that index.
        /// </summary>
        private static string[] GetSlotColors(VisualStyle style)
        {
            return style switch
            {
                // FiveFretGuitarFret: Green = 1 ... Orange = 5, Open = 7, Wildcard = 8
                VisualStyle.FiveFretGuitar or VisualStyle.FiveLaneKeys =>
                    new[] { null, "green", "red", "yellow", "blue", "orange", null, "open", null },
                // FourLaneDrumsFret: Kick, Red/Yellow/Blue/Green drum, Red/Yellow/Blue/Green cymbal, Wildcard, DoubleKick
                VisualStyle.FourLaneDrums =>
                    new[] { "kick", "red", "yellow", "blue", "green", "red", "yellow", "blue", "green", null, "kick" },
                // FiveLaneDrumsFret: Kick, Red, Yellow, Blue, Orange, Green, (6-8 unused), Wildcard = 9, DoubleKick
                VisualStyle.FiveLaneDrums =>
                    new[] { "kick", "red", "yellow", "blue", "orange", "green", null, null, null, null, "kick" },
                _ => null
            };
        }

        private static float GetLaneWidth(VisualStyle style)
        {
            // Drum notes are scaled by DrumsPlayer.NoteScaleFactor relative to these baseline lane counts
            return style switch
            {
                VisualStyle.FourLaneDrums => TrackPlayer.TRACK_WIDTH / 4f,
                _                         => TrackPlayer.TRACK_WIDTH / 5f,
            };
        }

        /// <summary>
        /// The file stems tried for a gem type, in order. <c>{c}</c> is the lane colour; a stem without it is a
        /// generic, colourless image that is always tinted by the colour profile.
        /// </summary>
        private static bool TryGetChain(VisualStyle style, ThemeNoteType type,
            out string[] chain, out bool laneIndependent, out bool fullWidth)
        {
            laneIndependent = false;
            fullWidth = false;
            chain = null;

            bool drums = style is VisualStyle.FourLaneDrums or VisualStyle.FiveLaneDrums;
            bool guitar = style is VisualStyle.FiveFretGuitar or VisualStyle.FiveLaneKeys;

            if (guitar)
            {
                switch (type)
                {
                    case ThemeNoteType.Normal:   chain = new[] { "{c}", "note" }; break;
                    case ThemeNoteType.HOPO:     chain = new[] { "{c}_hopo", "hopo" }; break;
                    case ThemeNoteType.Tap:      chain = new[] { "{c}_tap", "tap" }; break;
                    case ThemeNoteType.Open:     chain = new[] { "open" }; laneIndependent = fullWidth = true; break;
                    case ThemeNoteType.OpenHOPO: chain = new[] { "open_hopo" }; laneIndependent = fullWidth = true; break;
                }
            }
            else if (drums)
            {
                switch (type)
                {
                    case ThemeNoteType.Normal: chain = new[] { "{c}", "note" }; break;
                    case ThemeNoteType.Cymbal: chain = new[] { "{c}_cymbal", "cymbal" }; break;
                    case ThemeNoteType.Accent: chain = new[] { "{c}_accent", "accent", "{c}", "note" }; break;
                    case ThemeNoteType.Ghost:  chain = new[] { "{c}_ghost", "ghost", "{c}", "note" }; break;
                    case ThemeNoteType.CymbalAccent:
                        chain = new[] { "{c}_cymbal_accent", "cymbal_accent", "{c}_cymbal", "cymbal" };
                        break;
                    case ThemeNoteType.CymbalGhost:
                        chain = new[] { "{c}_cymbal_ghost", "cymbal_ghost", "{c}_cymbal", "cymbal" };
                        break;
                    case ThemeNoteType.Kick:
                        chain = new[] { "kick" }; laneIndependent = fullWidth = true;
                        break;
                    case ThemeNoteType.DedicatedLaneKick:
                        chain = new[] { "kick_lane" }; laneIndependent = true;
                        break;
                }
            }

            return chain != null;
        }

        /// <summary>
        /// The gem images for a note type, or null when the skin has none (the theme model is used).
        /// Built once per (style, type) and cached.
        /// </summary>
        public NoteSkinGem GetGem(VisualStyle style, ThemeNoteType type)
        {
            if (_gems.TryGetValue((style, type), out var cached))
            {
                return cached;
            }

            var gem = BuildGem(style, type);
            _gems[(style, type)] = gem;
            return gem;
        }

        public bool HasAnyGem(VisualStyle style)
        {
            foreach (ThemeNoteType type in Enum.GetValues(typeof(ThemeNoteType)))
            {
                if (GetGem(style, type) != null) return true;
            }

            return false;
        }

        private NoteSkinGem BuildGem(VisualStyle style, ThemeNoteType type)
        {
            var colors = GetSlotColors(style);
            if (colors == null || !TryGetChain(style, type, out var chain, out bool laneIndependent, out bool fullWidth))
            {
                return null;
            }

            float width = (fullWidth ? TrackPlayer.TRACK_WIDTH * 0.95f : GetLaneWidth(style) * 0.9f) * Scale;

            var slots = new NoteSkinSlot[colors.Length];
            bool any = false;

            for (int i = 0; i < colors.Length; i++)
            {
                var color = colors[i];
                if (color == null) continue;

                // Lane gems never take the kick/open slots, and vice versa
                bool specialSlot = color is "kick" or "open";
                if (!laneIndependent && specialSlot) continue;

                foreach (var template in chain)
                {
                    bool generic = !template.Contains("{c}");
                    var stem = template.Replace("{c}", color);

                    var normal = GetImage(stem);
                    if (normal == null) continue;

                    // Generic images are colourless by design, so they're always tinted
                    bool tint = generic && !laneIndependent || Tint;

                    var starPower = GetImage(stem + STAR_POWER_SUFFIX);

                    slots[i] = new NoteSkinSlot
                    {
                        Normal = normal.Material,
                        NormalSize = SizeFor(normal.Texture, width),
                        TintNormal = tint,
                        StarPower = starPower?.Material,
                        StarPowerSize = starPower != null ? SizeFor(starPower.Texture, width) : default,
                        TintStarPower = tint
                    };
                    any = true;
                    break;
                }
            }

            return any ? new NoteSkinGem { Slots = slots, Flat = Flat } : null;
        }

        private static Vector2 SizeFor(Texture2D texture, float width)
        {
            float aspect = texture.width > 0 ? (float) texture.height / texture.width : 1f;
            return new Vector2(width, width * aspect);
        }

        /// <summary>
        /// Sustain colours per colour-profile fret index for this style (alpha 0 = not overridden), or null if the
        /// skin sets none. From <c>sustain_&lt;colour&gt; = #RRGGBB</c> in skin.ini.
        /// </summary>
        public Color[] GetSustainColors(VisualStyle style)
        {
            if (_sustainColors.Count == 0) return null;

            var colors = GetSlotColors(style);
            if (colors == null) return null;

            var result = new Color[colors.Length];
            bool any = false;
            for (int i = 0; i < colors.Length; i++)
            {
                if (colors[i] != null && _sustainColors.TryGetValue(colors[i], out var c))
                {
                    c.a = 1f;
                    result[i] = c;
                    any = true;
                }
            }

            return any ? result : null;
        }

        #endregion

        #region Loading

        private LoadedImage GetImage(string stem)
        {
            if (_loaded.TryGetValue(stem, out var image))
            {
                return image;
            }

            image = null;
            if (_files.TryGetValue(stem, out var path))
            {
                image = LoadImage(path);
            }

            _loaded[stem] = image;
            return image;
        }

        private LoadedImage LoadImage(string path)
        {
            try
            {
                if (_shader == null)
                {
                    _shader = Shader.Find(SHADER_NAME);
                    if (_shader == null)
                    {
                        YargLogger.LogFormatError("Note skins: shader `{0}` is missing from the build.", SHADER_NAME);
                        return null;
                    }
                }

                var bytes = File.ReadAllBytes(path);
                var texture = new Texture2D(2, 2, TextureFormat.RGBA32, true)
                {
                    name = $"NoteSkin {Name}/{Path.GetFileName(path)}",
                };

                if (!texture.LoadImage(bytes, false))
                {
                    Object.Destroy(texture);
                    YargLogger.LogFormatWarning("Note skin `{0}`: could not decode `{1}`.", Name, item2: path);
                    return null;
                }

                texture.wrapMode = TextureWrapMode.Clamp;
                texture.filterMode = FilterMode.Trilinear;
                texture.anisoLevel = 4;
                // Rebuild mips and free the CPU copy
                texture.Apply(true, true);

                var material = new Material(_shader)
                {
                    name = texture.name,
                    mainTexture = texture
                };

                return new LoadedImage { Texture = texture, Material = material };
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, $"Note skin `{Name}`: failed to load `{path}`.");
                return null;
            }
        }

        public void Dispose()
        {
            foreach (var image in _loaded.Values)
            {
                if (image == null) continue;

                Object.Destroy(image.Material);
                Object.Destroy(image.Texture);
            }

            _loaded.Clear();
            _gems.Clear();
        }

        #endregion
    }
}
