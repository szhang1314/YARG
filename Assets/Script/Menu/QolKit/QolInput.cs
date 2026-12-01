using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace YARG.Menu.QolKit
{
    /// <summary>
    /// QoL kit: the stock text box (a clone of the settings search box: InputField.png art, Barlow label,
    /// Barlow Light Italic placeholder). The stock TextFieldNavigationDisabler is not kept: screens that use this
    /// disable menu inputs while typing themselves (they also need to know when typing ends).
    /// </summary>
    public static class QolInput
    {
        public static TMP_InputField Create(string name, Transform parent, string placeholder, float? fontSize = null)
        {
            var clone = QolStock.CloneInactive(QolStock.InputField != null ? QolStock.InputField.gameObject : null,
                name);
            TMP_InputField input = clone != null ? clone.GetComponent<TMP_InputField>() : null;

            if (input == null)
            {
                if (clone != null) Object.DestroyImmediate(clone);
                input = BuildFallback(name);
            }

            if (input.placeholder is TMP_Text placeholderText) placeholderText.text = placeholder;
            if (fontSize.HasValue)
            {
                input.pointSize = fontSize.Value;
                if (input.textComponent != null) input.textComponent.fontSize = fontSize.Value;
                if (input.placeholder is TMP_Text p) p.fontSize = fontSize.Value;
            }

            input.text = string.Empty;
            input.lineType = TMP_InputField.LineType.SingleLine;
            input.richText = false;
            input.restoreOriginalTextOnEscape = false;

            QolStock.Place(input.gameObject, parent);
            return input;
        }

        private static TMP_InputField BuildFallback(string name)
        {
            var rect = QolLayout.Rect(name, QolStock.Staging);
            var background = rect.gameObject.AddComponent<Image>();
            background.color = QolColors.Faint(0.1f);

            var area = QolLayout.Rect("Viewport", rect).Fill(16, 4, 16, 4);
            area.gameObject.AddComponent<RectMask2D>();

            var placeholder = QolText.Create("Placeholder", area, QolTextStyle.Caption);
            placeholder.rectTransform.Fill();
            placeholder.fontStyle = FontStyles.Italic;

            var text = QolText.Create("Label", area, QolTextStyle.Body);
            text.rectTransform.Fill();
            text.overflowMode = TextOverflowModes.Overflow;

            var input = rect.gameObject.AddComponent<TMP_InputField>();
            input.targetGraphic = background;
            input.textViewport = area;
            input.textComponent = text;
            input.placeholder = placeholder;
            input.characterLimit = 200;
            return input;
        }
    }
}
