using UnityEngine;
using UnityEngine.UI;

namespace YARG.Menu.QolKit
{
    /// <summary>
    /// QoL kit: RectTransform and layout helpers for screens built in code. Geometry only: every visual (fonts,
    /// colours, backgrounds, rows) comes from the other kit classes, which clone YARG's stock pieces.
    /// </summary>
    public static class QolLayout
    {
        public const int UI_LAYER = 5;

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

        /// <summary>A strip along the parent's bottom edge: inset left/right, <paramref name="bottom"/> up, fixed height.</summary>
        public static RectTransform BottomStrip(this RectTransform rect, float bottom, float height, float left = 0,
            float right = 0)
        {
            rect.anchorMin = new Vector2(0f, 0f);
            rect.anchorMax = new Vector2(1f, 0f);
            rect.pivot = new Vector2(0.5f, 0f);
            rect.offsetMin = new Vector2(left, bottom);
            rect.offsetMax = new Vector2(-right, bottom + height);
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

        /// <summary>Fixed size, positioned from the parent's bottom-left corner.</summary>
        public static RectTransform BottomLeft(this RectTransform rect, float x, float y, float width, float height)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.zero;
            rect.pivot = Vector2.zero;
            rect.anchoredPosition = new Vector2(x, y);
            rect.sizeDelta = new Vector2(width, height);
            return rect;
        }

        /// <summary>Anchors to fractions of the parent (no offsets).</summary>
        public static RectTransform Anchor(this RectTransform rect, float minX, float minY, float maxX, float maxY)
        {
            rect.anchorMin = new Vector2(minX, minY);
            rect.anchorMax = new Vector2(maxX, maxY);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            return rect;
        }

        public static LayoutElement Layout(Component component, float preferredHeight = -1, float preferredWidth = -1,
            float flexibleWidth = -1)
        {
            var element = component.gameObject.GetComponent<LayoutElement>();
            if (element == null) element = component.gameObject.AddComponent<LayoutElement>();
            element.preferredHeight = preferredHeight;
            element.preferredWidth = preferredWidth;
            element.flexibleWidth = flexibleWidth;
            if (preferredHeight >= 0) element.minHeight = preferredHeight;
            return element;
        }

        public static HorizontalLayoutGroup Row(RectTransform rect, float spacing, bool expandWidth = false)
        {
            var layout = rect.gameObject.AddComponent<HorizontalLayoutGroup>();
            layout.spacing = spacing;
            layout.childAlignment = TextAnchor.MiddleLeft;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = expandWidth;
            layout.childForceExpandHeight = true;
            return layout;
        }

        /// <summary>Scrolls <paramref name="scroll"/> so <paramref name="target"/> is centred, when it can.</summary>
        public static void ScrollTo(ScrollRect scroll, RectTransform target)
        {
            Canvas.ForceUpdateCanvases();

            var content = scroll.content;
            var viewport = scroll.viewport != null ? scroll.viewport : (RectTransform) scroll.transform;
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
