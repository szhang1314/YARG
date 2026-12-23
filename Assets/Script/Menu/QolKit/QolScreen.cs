using UnityEngine;
using UnityEngine.UI;

namespace YARG.Menu.QolKit
{
    /// <summary>
    /// QoL kit: a full-screen menu built in code, laid out like the stock menus. The canvas copies the stock
    /// Profiles menu's canvas and scaler; the stock header (<see cref="QolHeader"/>) sits at the top; the
    /// <see cref="Body"/> spans the stock content area (below the 160 px header, above the 75 px help bar, which
    /// the persistent help bar fills from the navigation scheme).
    /// <para>
    /// Created inactive (so nothing wakes up before the caller has built it) under the menu manager. With a
    /// <see cref="MenuManager.Menu"/> it is a <see cref="MenuObject"/> the caller registers and pushes; without
    /// one (an overlay like Pitch Practice) the caller shows and hides it.
    /// </para>
    /// </summary>
    public sealed class QolScreen : MonoBehaviour
    {
        public const float HELP_BAR_HEIGHT = 75f;
        public const float SIDEBAR_WIDTH = 725f;

        public QolHeader Header { get; private set; }

        /// <summary>The content area between the header and the help bar.</summary>
        public RectTransform Body { get; private set; }

        public MenuObject MenuObject { get; private set; }

        public static QolScreen Create(string name, MenuManager.Menu? menu, int? sortingOrder = null)
        {
            var manager = MenuManager.Instance;
            var host = new GameObject(name, typeof(RectTransform)) { layer = QolLayout.UI_LAYER };
            host.SetActive(false);
            host.transform.SetParent(manager.transform, false);

            var stock = QolStock.ProfileList;
            var stockCanvas = stock != null ? stock.GetComponent<Canvas>() : null;
            var stockScaler = stock != null ? stock.GetComponent<CanvasScaler>() : null;

            var canvas = host.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = sortingOrder ?? (stockCanvas != null ? stockCanvas.sortingOrder : 1);
            canvas.additionalShaderChannels = stockCanvas != null
                ? stockCanvas.additionalShaderChannels
                : AdditionalCanvasShaderChannels.TexCoord1 | AdditionalCanvasShaderChannels.Normal |
                AdditionalCanvasShaderChannels.Tangent;

            var scaler = host.AddComponent<CanvasScaler>();
            if (stockScaler != null)
            {
                scaler.uiScaleMode = stockScaler.uiScaleMode;
                scaler.referenceResolution = stockScaler.referenceResolution;
                scaler.screenMatchMode = stockScaler.screenMatchMode;
                scaler.matchWidthOrHeight = stockScaler.matchWidthOrHeight;
                scaler.referencePixelsPerUnit = stockScaler.referencePixelsPerUnit;
            }
            else
            {
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1920, 1080);
                scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            }

            host.AddComponent<GraphicRaycaster>();

            var screen = host.AddComponent<QolScreen>();
            if (menu.HasValue)
            {
                screen.MenuObject = host.AddComponent<MenuObject>();
                screen.MenuObject.Initialize(menu.Value, true);
            }

            screen.Body = QolLayout.Rect("Body", host.transform).Fill(0, QolHeader.HEIGHT, 0, HELP_BAR_HEIGHT);
            screen.Header = QolHeader.Create(host.transform);
            return screen;
        }

        /// <summary>Registers the screen's menu with the menu manager (after it is built).</summary>
        public void Register()
        {
            if (MenuObject != null) MenuManager.Instance.RegisterMenu(MenuObject);
        }

        /// <summary>
        /// The stock list + sidebar split of the body: the list background on the left, a sidebar panel
        /// <paramref name="sidebarWidth"/> wide on the right.
        /// </summary>
        public void Split(out RectTransform listArea, out QolPanel sidebar, float sidebarWidth = SIDEBAR_WIDTH,
            bool sidebarHeader = true)
        {
            Split(Body, out listArea, out sidebar, sidebarWidth, sidebarHeader);
        }

        /// <summary><see cref="Split(out RectTransform, out QolPanel, float, bool)"/> of any area.</summary>
        public static void Split(RectTransform area, out RectTransform listArea, out QolPanel sidebar,
            float sidebarWidth = SIDEBAR_WIDTH, bool sidebarHeader = true)
        {
            listArea = QolPanel.ListBackground("List Area", area);
            listArea.offsetMax = new Vector2(-sidebarWidth, 0f);

            var sideRect = QolLayout.Rect("Sidebar", area);
            sideRect.anchorMin = new Vector2(1f, 0f);
            sideRect.anchorMax = new Vector2(1f, 1f);
            sideRect.pivot = new Vector2(1f, 0.5f);
            sideRect.sizeDelta = new Vector2(sidebarWidth, 0f);
            sideRect.anchoredPosition = Vector2.zero;
            sidebar = QolPanel.Create("Panel", sideRect, sidebarHeader);
        }
    }
}
