using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using YARG.Menu.Data;

namespace YARG.Menu.Downloads
{
    /// <summary>
    /// Builds the downloads menu's UI elements in code (no prefab), styled like the other menus: YARG's Barlow
    /// fonts (taken from the already-loaded menu assets) and the menu colour palette.
    /// </summary>
    internal static class DownloadMenuUi
    {
        public const int UI_LAYER = 5;

        public static readonly Color PanelColor    = new(0f, 0f, 0f, 0.55f);
        public static readonly Color RowColor      = new(1f, 1f, 1f, 0.05f);
        public static readonly Color RowAltColor   = new(1f, 1f, 1f, 0.08f);
        public static readonly Color SelectedColor = new(1f, 1f, 1f, 0.20f);
        public static readonly Color ChipColor     = new(1f, 1f, 1f, 0.10f);
        public static readonly Color InputColor    = new(0f, 0f, 0f, 0.6f);
        public static readonly Color DimText       = new(1f, 1f, 1f, 0.6f);

        public static TMP_FontAsset Regular { get; private set; }
        public static TMP_FontAsset SemiBold { get; private set; }
        public static TMP_FontAsset Bold { get; private set; }

        /// <summary>
        /// Finds the Barlow fonts among the loaded font assets (every menu prefab uses them, so they are loaded
        /// with the menu scene). Falls back to TextMesh Pro's default font.
        /// </summary>
        public static void LoadFonts()
        {
            TMP_FontAsset medium = null, semiBold = null, bold = null;
            foreach (var font in Resources.FindObjectsOfTypeAll<TMP_FontAsset>())
            {
                switch (font.name)
                {
                    case "Barlow-Medium":   medium = font; break;
                    case "Barlow-SemiBold": semiBold = font; break;
                    case "Barlow-Bold":     bold = font; break;
                }
            }

            var fallback = TMP_Settings.defaultFontAsset;
            Regular = medium ? medium : semiBold ? semiBold : fallback;
            SemiBold = semiBold ? semiBold : Regular;
            Bold = bold ? bold : SemiBold;
        }

        public static RectTransform Rect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform)) { layer = UI_LAYER };
            var rect = (RectTransform) go.transform;
            rect.SetParent(parent, false);
            return rect;
        }

        /// <summary>Anchors to the parent's edges with the given insets (left, top, right, bottom).</summary>
        public static RectTransform Fill(this RectTransform rect, float left = 0, float top = 0, float right = 0,
            float bottom = 0)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.offsetMin = new Vector2(left, bottom);
            rect.offsetMax = new Vector2(-right, -top);
            return rect;
        }

        /// <summary>A strip along the parent's top edge: inset left/right, <paramref name="top"/> down, fixed height.</summary>
        public static RectTransform TopStrip(this RectTransform rect, float top, float height, float left = 0,
            float right = 0)
        {
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.offsetMin = new Vector2(left, -top - height);
            rect.offsetMax = new Vector2(-right, -top);
            return rect;
        }

        /// <summary>Fixed size, positioned from the parent's top-left corner.</summary>
        public static RectTransform TopLeft(this RectTransform rect, float x, float y, float width, float height)
        {
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(width, height);
            return rect;
        }

        /// <summary>Fixed size, positioned from the parent's top-right corner.</summary>
        public static RectTransform TopRight(this RectTransform rect, float x, float y, float width, float height)
        {
            rect.anchorMin = new Vector2(1f, 1f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(1f, 1f);
            rect.anchoredPosition = new Vector2(-x, -y);
            rect.sizeDelta = new Vector2(width, height);
            return rect;
        }

        public static Image Panel(string name, Transform parent, Color color, bool raycast = false)
        {
            var rect = Rect(name, parent);
            var image = rect.gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = raycast;
            return image;
        }

        public static TextMeshProUGUI Text(string name, Transform parent, float size, Color color,
            TextAlignmentOptions alignment = TextAlignmentOptions.MidlineLeft, TMP_FontAsset font = null)
        {
            var rect = Rect(name, parent);
            var text = rect.gameObject.AddComponent<TextMeshProUGUI>();
            text.font = font ? font : Regular;
            text.fontSize = size;
            text.color = color;
            text.alignment = alignment;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.overflowMode = TextOverflowModes.Ellipsis;
            text.raycastTarget = false;
            text.richText = true;
            return text;
        }

        public static Button Button(string name, Transform parent, Color background, float fontSize,
            UnityAction onClick, out TextMeshProUGUI label)
        {
            var image = Panel(name, parent, background, true);
            var button = image.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            var colors = button.colors;
            colors.highlightedColor = new Color(1.15f, 1.15f, 1.15f, 1f);
            colors.pressedColor = new Color(0.8f, 0.8f, 0.8f, 1f);
            colors.colorMultiplier = 1f;
            button.colors = colors;
            button.navigation = new UnityEngine.UI.Navigation { mode = UnityEngine.UI.Navigation.Mode.None };
            button.onClick.AddListener(() =>
            {
                // A clicked button stays "selected" and the UI submit action (Enter) would click it again;
                // menu navigation handles Enter instead
                if (EventSystem.current != null)
                {
                    EventSystem.current.SetSelectedGameObject(null);
                }
            });
            button.onClick.AddListener(onClick);

            label = Text("Label", image.transform, fontSize, MenuData.Colors.GetBestTextColor(background),
                TextAlignmentOptions.Center, SemiBold);
            label.rectTransform.Fill(8, 0, 8, 0);

            return button;
        }

        public static void SetButtonColor(Button button, TextMeshProUGUI label, Color background)
        {
            ((Image) button.targetGraphic).color = background;
            label.color = MenuData.Colors.GetBestTextColor(background);
        }

        public static TMP_InputField InputField(string name, Transform parent, float fontSize, string placeholder)
        {
            var background = Panel(name, parent, InputColor, true);
            var go = background.gameObject;

            var area = Rect("Text Area", go.transform).Fill(16, 4, 16, 4);
            area.gameObject.AddComponent<RectMask2D>();

            var placeholderText = Text("Placeholder", area, fontSize, DimText);
            placeholderText.rectTransform.Fill();
            placeholderText.text = placeholder;
            placeholderText.fontStyle = FontStyles.Italic;

            var text = Text("Text", area, fontSize, MenuData.Colors.BrightText);
            text.rectTransform.Fill();
            text.richText = false;
            text.overflowMode = TextOverflowModes.Overflow;

            var input = go.AddComponent<TMP_InputField>();
            input.targetGraphic = background;
            input.textViewport = area;
            input.textComponent = text;
            input.placeholder = placeholderText;
            input.fontAsset = text.font;
            input.pointSize = fontSize;
            input.lineType = TMP_InputField.LineType.SingleLine;
            input.richText = false;
            input.characterLimit = 200;
            input.customCaretColor = true;
            input.caretColor = MenuData.Colors.BrightText;
            input.caretWidth = 2;
            input.selectionColor = new Color(0.5f, 0.7f, 1f, 0.5f);
            input.restoreOriginalTextOnEscape = false;

            return input;
        }

        public static ScrollRect ScrollView(string name, Transform parent, out RectTransform content)
        {
            var root = Rect(name, parent);
            var scroll = root.gameObject.AddComponent<ScrollRect>();

            var viewport = Rect("Viewport", root).Fill();
            viewport.gameObject.AddComponent<RectMask2D>();
            // An (invisible) graphic so the mouse wheel works over empty space
            var hit = viewport.gameObject.AddComponent<Image>();
            hit.color = Color.clear;

            content = Rect("Content", viewport);
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.offsetMin = Vector2.zero;
            content.offsetMax = Vector2.zero;

            var layout = content.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.spacing = 4;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;

            var fitter = content.gameObject.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            scroll.viewport = viewport;
            scroll.content = content;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 10f;
            scroll.inertia = true;

            return scroll;
        }

        public static LayoutElement Layout(Component component, float preferredHeight = -1, float preferredWidth = -1,
            float flexibleWidth = -1)
        {
            var element = component.gameObject.AddComponent<LayoutElement>();
            element.preferredHeight = preferredHeight;
            element.preferredWidth = preferredWidth;
            element.flexibleWidth = flexibleWidth;
            if (preferredHeight >= 0) element.minHeight = preferredHeight;
            return element;
        }

        /// <summary>Scrolls <paramref name="scroll"/> so <paramref name="target"/> is centred, when it can.</summary>
        public static void ScrollTo(ScrollRect scroll, RectTransform target)
        {
            Canvas.ForceUpdateCanvases();

            var content = scroll.content;
            var viewport = scroll.viewport;
            float contentHeight = content.rect.height;
            float viewHeight = viewport.rect.height;
            if (contentHeight <= viewHeight)
            {
                return;
            }

            float centerY = content.InverseTransformPoint(target.TransformPoint(target.rect.center)).y;
            float fromTop = content.rect.yMax - centerY;

            float normalized = (fromTop - viewHeight / 2f) / (contentHeight - viewHeight);
            scroll.verticalNormalizedPosition = 1f - Mathf.Clamp01(normalized);
        }
    }
}
