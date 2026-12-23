using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace YARG.Menu.QolKit
{
    /// <summary>
    /// QoL kit: panels. A side/detail panel is a clone of the Profiles list's sidebar (its MenuBackground1 art
    /// and, optionally, its dark header strip with a SemiBold title); <see cref="ListBackground"/> is the clone of
    /// the panel behind the stock list.
    /// </summary>
    public sealed class QolPanel
    {
        /// <summary>Stock sidebar header strip height.</summary>
        public const float HEADER_HEIGHT = 125f;

        public RectTransform Rect { get; private set; }

        /// <summary>The area below the header strip (or the whole panel without one), for the panel's content.</summary>
        public RectTransform Body { get; private set; }

        /// <summary>The header strip's title (null without a header).</summary>
        public TextMeshProUGUI Title { get; private set; }

        /// <summary>A side panel (stock sidebar art) filling <paramref name="parent"/>.</summary>
        public static QolPanel Create(string name, Transform parent, bool header = true, float headerHeight = 90f)
        {
            var panel = new QolPanel();
            panel.Rect = QolLayout.Rect(name, parent).Fill();

            Background(QolStock.SidebarBackground, "Background", panel.Rect);

            float top = 0f;
            if (header)
            {
                var strip = QolStock.Clone(QolStock.SidebarHeader, panel.Rect, "Header");
                RectTransform stripRect;
                if (strip != null)
                {
                    QolStock.DestroyChildren(strip.transform);
                    stripRect = (RectTransform) strip.transform;
                }
                else
                {
                    stripRect = QolLayout.Rect("Header", panel.Rect);
                }

                stripRect.TopStrip(0, headerHeight);
                panel.Title = QolText.Create("Title", stripRect, QolTextStyle.PanelTitle);
                panel.Title.rectTransform.Fill(25, 0, 25, 0);
                top = headerHeight;
            }

            panel.Body = QolLayout.Rect("Body", panel.Rect).Fill(0, top, 0, 0);
            return panel;
        }

        /// <summary>
        /// A box in the stock sidebar header's dark strip colour (a clone of the strip, emptied), for grouped
        /// content inside a panel. The caller positions it.
        /// </summary>
        public static RectTransform Strip(string name, Transform parent)
        {
            var clone = QolStock.Clone(QolStock.SidebarHeader, parent, name);
            if (clone == null)
            {
                var rect = QolLayout.Rect(name, parent);
                rect.gameObject.AddComponent<Image>().color = QolColors.Faint(0.05f);
                return rect;
            }

            QolStock.DestroyChildren(clone.transform);
            var image = clone.GetComponent<Image>();
            if (image != null) image.raycastTarget = false;
            return (RectTransform) clone.transform;
        }

        /// <summary>The stock list background (behind the Profiles list), filling <paramref name="parent"/>.</summary>
        public static RectTransform ListBackground(string name, Transform parent)
        {
            var rect = QolLayout.Rect(name, parent).Fill();
            Background(QolStock.ListBackground, "Background", rect);
            return rect;
        }

        private static void Background(GameObject template, string name, RectTransform parent)
        {
            var clone = QolStock.Clone(template, parent, name);
            if (clone == null) return;

            QolStock.DestroyChildren(clone.transform);
            var rect = (RectTransform) clone.transform;
            rect.Fill();
            rect.SetAsFirstSibling();
            var image = clone.GetComponent<Image>();
            if (image != null) image.raycastTarget = false;
        }
    }
}
