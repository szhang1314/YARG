using UnityEngine;
using YARG.Menu.Data;

namespace YARG.Menu.QolKit
{
    /// <summary>
    /// QoL kit: the colours of code-built screens, by meaning. Every value is read through
    /// <see cref="MenuData.Colors"/>, which applies the active menu skin (MenuSkinManager), so a skin that recolours
    /// the stock menus recolours these screens too. Nothing here is a literal colour.
    /// </summary>
    public static class QolColors
    {
        /// <summary>Main text (stock: BrightText).</summary>
        public static Color Text => MenuData.Colors.BrightText;

        /// <summary>Secondary text: details, hints, captions (stock: the song list's secondary text).</summary>
        public static Color Dim => MenuData.Colors.TrackDefaultPrimary;

        /// <summary>Unavailable text (stock: DeactivatedText).</summary>
        public static Color Disabled => MenuData.Colors.DeactivatedText;

        /// <summary>Section headings inside a list or panel (stock: HeaderSecondary).</summary>
        public static Color Section => MenuData.Colors.HeaderSecondary;

        /// <summary>Accent: sub headers, the first chart series (stock: PrimaryText).</summary>
        public static Color Accent => MenuData.Colors.PrimaryText;

        /// <summary>Highlight: averages, "current" marks (stock: NavigationYellow).</summary>
        public static Color Highlight => MenuData.Colors.NavigationYellow;

        public static Color Positive => MenuData.Colors.ConfirmButton;
        public static Color Negative => MenuData.Colors.CancelButton;
        public static Color Warning => MenuData.Colors.NavigationOrange;

        public static Color ButtonPrimary => MenuData.Colors.ConfirmButton;
        public static Color ButtonSecondary => MenuData.Colors.BrightButton;
        public static Color ButtonCancel => MenuData.Colors.CancelButton;
        public static Color ButtonDark => MenuData.Colors.DarkButton;
        public static Color ButtonDisabled => MenuData.Colors.DeactivatedButton;

        /// <summary>Faint fills (chart grid, empty art frame): the dim text colour at low alpha.</summary>
        public static Color Faint(float alpha = 0.12f) => WithAlpha(Text, alpha);

        public static Color WithAlpha(Color color, float alpha)
        {
            color.a = alpha;
            return color;
        }

        /// <summary>"#RRGGBB" for TMP rich text.</summary>
        public static string Hex(Color color) => "#" + ColorUtility.ToHtmlStringRGB(color);

        /// <summary>Wraps <paramref name="text"/> in a rich-text colour tag.</summary>
        public static string Tint(string text, Color color) => $"<color={Hex(color)}>{text}</color>";

        /// <summary>Text colour that reads on <paramref name="background"/> (stock rule).</summary>
        public static Color TextOn(Color background) => MenuData.Colors.GetBestTextColor(background);
    }
}
