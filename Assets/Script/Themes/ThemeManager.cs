using System.Collections.Generic;
using UnityEngine;
using YARG.Core.Logging;
using YARG.Gameplay.Visuals;
using YARG.Themes.NoteSkins;

namespace YARG.Themes
{
    public class ThemeManager : MonoSingleton<ThemeManager>
    {
        public const string NOTE_PREFAB_NAME = "note";

        public const string FRET_PREFAB_NAME = "fret";
        public const string KICK_FRET_PREFAB_NAME = "kickFret";

        public const string WHITE_KEY_PREFAB_NAME = "whiteKey";
        public const string BLACK_KEY_PREFAB_NAME = "blackKey";

        private readonly Dictionary<ThemePreset, ThemeContainer> _themeContainers = new();
        private ThemeContainer _defaultTheme;

        private void Start()
        {
            // Populate all of the default themes
            foreach (var defaultPreset in ThemePreset.Defaults)
            {
                _themeContainers.Add(defaultPreset, defaultPreset.CreateThemeContainer());
            }

            _defaultTheme = _themeContainers[ThemePreset.Default];
        }

        public GameObject CreateNotePrefabFromTheme(ThemePreset preset, VisualStyle style, GameObject noModelPrefab,
            NoteSkin noteSkin = null)
        {
            // A note skin with no images for this style changes nothing, so share the theme's prefab
            if (noteSkin != null && !noteSkin.HasAnyGem(style))
            {
                noteSkin = null;
            }

            // Get the theme container
            var container = GetThemeContainer(preset, style);
            if (container is null)
            {
                return null;
            }

            var prefabKey = (style, GetNotePrefabName(noteSkin));

            // Try to get and return a cached version, otherwise we'll have to create it
            var cached = container.PrefabCache.GetValueOrDefault(prefabKey);
            if (cached != null)
            {
                return cached;
            }

            // Duplicate the prefab
            var gameObject = Instantiate(noModelPrefab, transform);
            var prefabCreator = gameObject.GetComponent<IThemeNoteCreator>();

            // Get theme models
            var themeComp = container.GetThemeComponent();
            var regular = themeComp.GetNoteModelsForVisualStyle(style, false);
            var starPower = themeComp.GetNoteModelsForVisualStyle(style, true);

            // Fill in defaults for missing models
            var defaultComp = _defaultTheme.GetThemeComponent();
            foreach (var (type, prefab) in defaultComp.GetNoteModelsForVisualStyle(style, false))
            {
                if (!regular.ContainsKey(type))
                {
                    YargLogger.LogFormatDebug(
                        "Theme `{0}` does not have model for note type `{1}`. Falling back to the default theme.",
                        preset.Name, type
                    );
                    regular.Add(type, prefab);
                }
            }

            foreach (var (type, prefab) in defaultComp.GetNoteModelsForVisualStyle(style, true))
            {
                if (!starPower.ContainsKey(type))
                {
                    YargLogger.LogFormatDebug(
                        "Theme `{0}` does not have SP model for note type `{1}`. Falling back to the default theme.",
                        preset.Name, type
                    );
                    starPower.Add(type, prefab);
                }
            }

            // Set the models. The note skin goes first: its images are added next to the models per gem type.
            (prefabCreator as INoteSkinTarget)?.SetNoteSkin(noteSkin, style);
            prefabCreator.SetThemeModels(regular, starPower);

            // Disable and return
            gameObject.SetActive(false);
            container.PrefabCache[prefabKey] = gameObject;
            return gameObject;
        }

        private static string GetNotePrefabName(NoteSkin noteSkin)
        {
            return noteSkin == null ? NOTE_PREFAB_NAME : NOTE_PREFAB_NAME + "|skin:" + noteSkin.CacheKey;
        }

        /// <summary>
        /// Destroys the cached note prefabs built with a note skin (before the skin is reloaded).
        /// </summary>
        public void RemoveCachedNotePrefabs(NoteSkin noteSkin)
        {
            var name = GetNotePrefabName(noteSkin);
            var keys = new List<(VisualStyle, string)>();

            foreach (var container in _themeContainers.Values)
            {
                keys.Clear();
                foreach (var key in container.PrefabCache.Keys)
                {
                    if (key.Name == name) keys.Add(key);
                }

                foreach (var key in keys)
                {
                    if (container.PrefabCache.Remove(key, out var prefab) && prefab != null)
                    {
                        Destroy(prefab);
                    }
                }
            }
        }

        public GameObject CreateFretPrefabFromTheme(ThemePreset preset, VisualStyle style,
            string name = FRET_PREFAB_NAME)
        {
            return CreatePrefabFromTheme<ThemeFret, Fret>(preset, style, name);
        }

        public GameObject CreateKickFretPrefabFromTheme(ThemePreset preset, VisualStyle style)
        {
            return CreatePrefabFromTheme<ThemeKickFret, KickFret>(preset, style, KICK_FRET_PREFAB_NAME);
        }

        public GameObject CreatePrefabFromTheme<TTheme, TBind>(ThemePreset preset, VisualStyle style, string name)
            where TBind : MonoBehaviour, IThemeBindable<TTheme>
        {
            // Get the theme container
            var container = GetThemeContainer(preset, style);
            if (container is null)
            {
                return null;
            }

            var prefabKey = (style, name);

            // Try to get and return a cached version, otherwise we'll have to create it
            var cached = container.PrefabCache.GetValueOrDefault(prefabKey);
            if (cached != null)
            {
                return cached;
            }

            // Duplicate the prefab
            var prefab = container.GetThemeComponent().GetModelForVisualStyle(style, name);
            if (prefab == null)
            {
                YargLogger.LogFormatDebug(
                    "Theme `{0}` does not have model for prefab `{1}`. Falling back to the default theme.",
                    preset.Name, item2: name
                );
                prefab = _defaultTheme.GetThemeComponent().GetModelForVisualStyle(style, name);
            }
            var gameObject = Instantiate(prefab, transform);

            // Set info
            var bindComp = gameObject.AddComponent<TBind>();
            bindComp.ThemeBind = gameObject.GetComponent<TTheme>();

            // Disable and return
            gameObject.SetActive(false);
            container.PrefabCache[prefabKey] = gameObject;
            return gameObject;
        }

        public ThemeContainer GetThemeContainer(ThemePreset preset, VisualStyle style)
        {
            // Check if the theme supports the game mode
            if (!preset.SupportedStyles.Contains(style))
            {
                YargLogger.LogFormatInfo("Theme `{0}` does not support `{1}`. Falling back to the default theme.",
                    preset.Name, style);
                preset = ThemePreset.Default;
            }

            // Get the theme container
            var container = _themeContainers.GetValueOrDefault(preset);
            if (container is null)
            {
                YargLogger.LogFormatWarning("Could not find theme with ID `{0}`!", preset.Id);
                return null;
            }

            return container;
        }
    }

    public enum VisualStyle
    {
        FiveFretGuitar,
        SixFretGuitar,

        FourLaneDrums,
        FiveLaneDrums,

        FiveLaneKeys,
        ProKeys
    }
}