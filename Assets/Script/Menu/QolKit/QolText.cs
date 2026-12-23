using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace YARG.Menu.QolKit
{
    /// <summary>The text roles of code-built screens, each matched to a stock text.</summary>
    public enum QolTextStyle
    {
        /// <summary>Screen title: the stock header's title (Barlow Medium, upper case).</summary>
        Title,
        /// <summary>Above the title: the stock header's sub header (accent colour, upper case).</summary>
        Subtitle,
        /// <summary>A heading inside a list: the stock list header (SemiBold, upper case).</summary>
        Section,
        /// <summary>A list row's label: the stock profile row's name (SemiBold).</summary>
        Row,
        /// <summary>A row's right-hand detail: the row font, smaller and dim.</summary>
        RowDetail,
        /// <summary>A side panel's title: the stock sidebar header's name (SemiBold).</summary>
        PanelTitle,
        /// <summary>Running text: the stock settings description.</summary>
        Body,
        /// <summary>Captions, hints, status lines: the description font, smaller and dim.</summary>
        Caption,
        /// <summary>A button label: the stock round button's text (Bold, upper case).</summary>
        Button,
    }

    /// <summary>
    /// QoL kit: text in YARG's own style. Font asset, size and font style are copied from the stock text each
    /// <see cref="QolTextStyle"/> names (read from the loaded menu prefabs); colours come from
    /// <see cref="QolColors"/> (MenuData.Colors, skin-aware). Only a size may be overridden, for dense layouts.
    /// </summary>
    public static class QolText
    {
        private struct Spec
        {
            public Func<TMP_Text> Source;
            public string Path;
            public float Scale;
            public Func<Color> Color;
            public string FallbackFont;
            public float FallbackSize;
            public FontStyles FallbackStyle;
        }

        private static readonly Dictionary<QolTextStyle, Spec> Specs = new()
        {
            [QolTextStyle.Title] = new Spec
            {
                Source = () => Child(QolStock.Header, "Single Header Text"), Scale = 1f,
                Color = () => QolColors.Text, FallbackFont = "Barlow-Medium", FallbackSize = 50,
                FallbackStyle = FontStyles.UpperCase,
            },
            [QolTextStyle.Subtitle] = new Spec
            {
                Source = () => Child(QolStock.Header, "Double Header Text/Sub Header"), Scale = 1f,
                Color = () => QolColors.Accent, FallbackFont = "Barlow", FallbackSize = 20,
                FallbackStyle = FontStyles.UpperCase,
            },
            [QolTextStyle.Section] = new Spec
            {
                Source = () => Child(QolStock.Section, "Name"), Scale = 0.8f,
                Color = () => QolColors.Section, FallbackFont = "Barlow-SemiBold", FallbackSize = 30,
                FallbackStyle = FontStyles.UpperCase,
            },
            [QolTextStyle.Row] = new Spec
            {
                Source = () => Child(QolStock.Row, "Profile Name"), Scale = 0.85f,
                Color = () => QolColors.Text, FallbackFont = "Barlow-SemiBold", FallbackSize = 30,
            },
            [QolTextStyle.RowDetail] = new Spec
            {
                Source = () => QolStock.SettingDescription, Scale = 1f,
                Color = () => QolColors.Dim, FallbackFont = "Barlow", FallbackSize = 22,
            },
            [QolTextStyle.PanelTitle] = new Spec
            {
                Source = () => Child(QolStock.SidebarHeader, "Profile Name Container/Profile Name"), Scale = 1f,
                Color = () => QolColors.Text, FallbackFont = "Barlow-SemiBold", FallbackSize = 30,
            },
            [QolTextStyle.Body] = new Spec
            {
                Source = () => QolStock.SettingDescription, Scale = 1f,
                Color = () => QolColors.Text, FallbackFont = "Barlow", FallbackSize = 22,
            },
            [QolTextStyle.Caption] = new Spec
            {
                Source = () => QolStock.SettingDescription, Scale = 0.9f,
                Color = () => QolColors.Dim, FallbackFont = "Barlow", FallbackSize = 22,
            },
            [QolTextStyle.Button] = new Spec
            {
                Source = () => QolStock.RoundButton != null ? QolStock.RoundButton.Text : null, Scale = 1f,
                Color = () => QolColors.TextOn(QolColors.ButtonPrimary), FallbackFont = "Barlow-Bold",
                FallbackSize = 24, FallbackStyle = FontStyles.UpperCase,
            },
        };

        private static readonly Dictionary<QolTextStyle, (TMP_FontAsset Font, float Size, FontStyles Style)> _cache = new();

        /// <summary>Forgets the cached stock styles (the menu scene was reloaded).</summary>
        public static void ClearCache() => _cache.Clear();

        public static TMP_FontAsset Font(QolTextStyle style) => Resolve(style).Font;

        /// <summary>The stock size of <paramref name="style"/> (after the kit's scale for dense lists).</summary>
        public static float Size(QolTextStyle style) => Resolve(style).Size;

        public static Color ColorOf(QolTextStyle style) => Specs[style].Color();

        /// <summary>A new text in <paramref name="style"/>. Not a raycast target; single line with an ellipsis.</summary>
        public static TextMeshProUGUI Create(string name, Transform parent, QolTextStyle style,
            TextAlignmentOptions alignment = TextAlignmentOptions.MidlineLeft, float? size = null)
        {
            var rect = QolLayout.Rect(name, parent);
            var text = rect.gameObject.AddComponent<TextMeshProUGUI>();
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.overflowMode = TextOverflowModes.Ellipsis;
            text.raycastTarget = false;
            text.richText = true;
            // Shown as it is: "C:\new" is a folder, not a line break
            text.parseCtrlCharacters = false;
            text.alignment = alignment;
            Apply(text, style, size);
            return text;
        }

        /// <summary>Restyles an existing text (font, size, font style, colour).</summary>
        public static void Apply(TMP_Text text, QolTextStyle style, float? size = null)
        {
            var (font, stockSize, fontStyle) = Resolve(style);
            if (font != null) text.font = font;
            text.fontSize = size ?? stockSize;
            text.fontStyle = fontStyle;
            text.enableAutoSizing = false;
            text.color = ColorOf(style);
        }

        private static (TMP_FontAsset Font, float Size, FontStyles Style) Resolve(QolTextStyle style)
        {
            if (_cache.TryGetValue(style, out var cached) && cached.Font != null) return cached;

            var spec = Specs[style];
            var source = spec.Source();
            (TMP_FontAsset, float, FontStyles) result;
            if (source != null && source.font != null)
            {
                float size = source.enableAutoSizing ? source.fontSizeMax : source.fontSize;
                result = (source.font, Mathf.Round(size * spec.Scale), source.fontStyle);
            }
            else
            {
                result = (FindFont(spec.FallbackFont), Mathf.Round(spec.FallbackSize * spec.Scale), spec.FallbackStyle);
            }

            _cache[style] = result;
            return result;
        }

        private static TMP_Text Child(GameObject root, string path)
        {
            if (root == null) return null;
            var child = root.transform.Find(path);
            return child != null ? child.GetComponent<TMP_Text>() : null;
        }

        private static TMP_FontAsset FindFont(string name)
        {
            foreach (var font in Resources.FindObjectsOfTypeAll<TMP_FontAsset>())
            {
                if (font.name == name) return font;
            }

            return TMP_Settings.defaultFontAsset;
        }
    }
}
