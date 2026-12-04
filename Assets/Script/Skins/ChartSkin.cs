using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Newtonsoft.Json.Linq;
using UnityEngine;
using YARG.Core.Game;
using YARG.Core.IO;
using YARG.Core.Logging;
using YARG.Core.Song;
using YARG.Helpers.Extensions;
using YARG.Player;
using YARG.Settings;
using YARG.Settings.Customization;

namespace YARG.Skins
{
    /// <summary>
    /// A chart's own look, read from its song folder (or .sng): a Clone Hero style <c>highway.png/.jpg/.jpeg</c>
    /// and an optional <c>yarg_skin.json</c>. Active for one song: <see cref="Begin"/> when gameplay loads,
    /// <see cref="End"/> when it unloads. Players get it through <see cref="ApplyTo"/>, which overrides only
    /// that player's in-memory presets (the profile's saved preset ids are never changed).
    /// </summary>
    public sealed class ChartSkin : IDisposable
    {
        public const string SKIN_FILE = "yarg_skin.json";

        /// <summary>Clone Hero's per-song static highway names (wiki: Custom Content > Song-specific Content).</summary>
        public static readonly string[] HIGHWAY_FILES = { "highway.png", "highway.jpg", "highway.jpeg" };

        public static ChartSkin Current { get; private set; }

        /// <summary>The chart's highway image, replacing the highway preset's background layer.</summary>
        public Texture2D HighwayTexture { get; private set; }

        private HighwayPreset _highwayBase;
        private ColorProfile  _colorProfile;
        private CameraPreset  _cameraPreset;
        private readonly Dictionary<FieldInfo, System.Drawing.Color> _highwayColors = new();

        private bool IsEmpty => HighwayTexture == null && _highwayBase == null && _colorProfile == null &&
            _cameraPreset == null && _highwayColors.Count == 0;

        public static void Begin(SongEntry song)
        {
            End();
            if (song == null || !SettingsManager.Settings.UseChartSkins.Value)
            {
                return;
            }

            try
            {
                var skin = Load(song);
                if (skin != null && !skin.IsEmpty)
                {
                    Current = skin;
                }
                else
                {
                    skin?.Dispose();
                }
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, "Chart skin: failed to load");
            }
        }

        public static void End()
        {
            Current?.Dispose();
            Current = null;
        }

        /// <summary>
        /// Gives the player the chart's presets. Only parts the chart defines are replaced; the rest stay the
        /// player's own. Vocals players have no highway or camera, so only what they use changes anything.
        /// </summary>
        public void ApplyTo(YargPlayer player)
        {
            HighwayPreset highway = null;
            var baseHighway = _highwayBase ?? player.HighwayPreset;
            if (_highwayColors.Count > 0 && baseHighway != null)
            {
                highway = (HighwayPreset) baseHighway.CopyWithNewName(baseHighway.Name);
                foreach (var (field, color) in _highwayColors)
                {
                    field.SetValue(highway, color);
                }
            }
            else if (_highwayBase != null)
            {
                highway = _highwayBase;
            }

            if (highway == null && _colorProfile == null && _cameraPreset == null)
            {
                return;
            }

            player.OverridePresets(_colorProfile, _cameraPreset, highway);
        }

        private static ChartSkin Load(SongEntry song)
        {
            byte[] highwayBytes = null;
            string highwayName = null;
            string json = null;

            switch (song.SubType)
            {
                case EntryType.Ini:
                {
                    if (!Directory.Exists(song.ActualLocation))
                    {
                        return null;
                    }

                    var files = new Dictionary<string, string>();
                    foreach (var file in Directory.EnumerateFiles(song.ActualLocation))
                    {
                        files.TryAdd(Path.GetFileName(file).ToLowerInvariant(), file);
                    }

                    foreach (var name in HIGHWAY_FILES)
                    {
                        if (files.TryGetValue(name, out var path))
                        {
                            highwayBytes = File.ReadAllBytes(path);
                            highwayName = path;
                            break;
                        }
                    }

                    if (files.TryGetValue(SKIN_FILE, out var jsonPath))
                    {
                        json = File.ReadAllText(jsonPath);
                    }
                    break;
                }
                case EntryType.Sng:
                {
                    using var sng = SngFile.TryLoadFromFile(song.ActualLocation, false);
                    if (!sng.IsLoaded)
                    {
                        return null;
                    }

                    // Listing names are stored lowercase
                    foreach (var name in HIGHWAY_FILES)
                    {
                        if (sng.TryGetListing(name, out var listing))
                        {
                            using var data = sng.LoadAllBytes(in listing);
                            highwayBytes = data.ReadOnlySpan.ToArray();
                            highwayName = song.ActualLocation + "/" + name;
                            break;
                        }
                    }

                    if (sng.TryGetListing(SKIN_FILE, out var jsonListing))
                    {
                        using var data = sng.LoadAllBytes(in jsonListing);
                        json = Encoding.UTF8.GetString(data.ReadOnlySpan);
                    }
                    break;
                }
                default:
                    // CON packages have no loose files to carry a skin
                    return null;
            }

            var skin = new ChartSkin();

            if (highwayBytes != null)
            {
                var texture = new Texture2D(2, 2);
                if (texture.LoadImage(highwayBytes))
                {
                    texture.wrapMode = TextureWrapMode.Repeat;
                    skin.HighwayTexture = texture;
                    YargLogger.LogFormatInfo("Chart skin: highway image {0}", highwayName);
                }
                else
                {
                    UnityEngine.Object.Destroy(texture);
                    YargLogger.LogFormatWarning("Chart skin: could not decode {0}", highwayName);
                }
            }

            if (json != null)
            {
                skin.ParseJson(json);
            }

            return skin;
        }

        private void ParseJson(string json)
        {
            JObject root;
            try
            {
                root = JObject.Parse(json.TrimStart('﻿'));
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, "Chart skin: yarg_skin.json is not valid JSON");
                return;
            }

            _highwayBase = FindPreset(CustomContentManager.HighwayPresets, (string) root["highwayPreset"], "highwayPreset");
            _colorProfile = FindPreset(CustomContentManager.ColorProfiles, (string) root["colorProfile"], "colorProfile");
            _cameraPreset = FindPreset(CustomContentManager.CameraSettings, (string) root["cameraPreset"], "cameraPreset");

            if (root["highway"] is JObject colors)
            {
                foreach (var property in colors.Properties())
                {
                    var field = typeof(HighwayPreset).GetField(property.Name,
                        BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
                    if (field == null || field.FieldType != typeof(System.Drawing.Color))
                    {
                        YargLogger.LogFormatWarning("Chart skin: unknown highway colour \"{0}\"", property.Name);
                        continue;
                    }

                    if (!TryParseColor((string) property.Value, out var color))
                    {
                        YargLogger.LogFormatWarning("Chart skin: bad colour for \"{0}\"", property.Name);
                        continue;
                    }

                    _highwayColors[field] = color.ToSystemColor();
                }
            }

            YargLogger.LogInfo($"Chart skin: yarg_skin.json (highway preset {_highwayBase?.Name ?? "-"}, colour profile {_colorProfile?.Name ?? "-"}, camera {_cameraPreset?.Name ?? "-"}, {_highwayColors.Count} highway colours)");
        }

        /// <summary>Finds a preset by GUID or by name (case-insensitive), default presets first.</summary>
        private static T FindPreset<T>(CustomContent<T> container, string key, string what) where T : BasePreset
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                return null;
            }

            key = key.Trim();
            if (Guid.TryParse(key, out var guid) && container.TryGetPresetById(guid, out var byId))
            {
                return byId;
            }

            var found = container.DefaultPresets.Concat(container.CustomPresets)
                .FirstOrDefault(p => string.Equals(p.Name, key, StringComparison.OrdinalIgnoreCase));
            if (found == null)
            {
                YargLogger.LogWarning($"Chart skin: no {what} named \"{key}\", keeping the player's own");
            }

            return found;
        }

        /// <summary>Accepts #RGB, #RRGGBB, #RRGGBBAA and Unity colour names.</summary>
        public static bool TryParseColor(string text, out Color color)
        {
            color = default;
            if (string.IsNullOrWhiteSpace(text))
            {
                return false;
            }

            text = text.Trim();
            if (!text.StartsWith("#") && ColorUtility.TryParseHtmlString("#" + text, out color))
            {
                return true;
            }

            return ColorUtility.TryParseHtmlString(text, out color);
        }

        public void Dispose()
        {
            if (HighwayTexture != null)
            {
                UnityEngine.Object.Destroy(HighwayTexture);
                HighwayTexture = null;
            }
        }
    }
}
