using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using YARG.Localization;
using YARG.Menu.Navigation;

namespace YARG.Menu.Main
{
    /// <summary>
    /// QoL fork: main menu layout fixes applied at runtime, so the menu prefab stays stock.
    /// <list type="bullet">
    /// <item>The "Credits" entry is removed.</item>
    /// <item>The option list ("Menu Options") is wrapped in a clipped, scrollable viewport that ends above the bottom
    /// of the screen, and controller/keyboard navigation scrolls the selected entry into view.</item>
    /// <item>Entry labels shrink (uniformly) until the widest one stops short of the social media icons.</item>
    /// </list>
    /// </summary>
    public class MainMenuLayout : MonoBehaviour
    {
        /// <summary>Space kept free below the list (help bar, version text), in canvas units.</summary>
        private const float BOTTOM_MARGIN = 110f;
        /// <summary>Extra room above the list so selection visuals aren't clipped, in canvas units.</summary>
        private const float TOP_MARGIN = 20f;
        /// <summary>Gap kept between the widest label and the social icons, in canvas units.</summary>
        private const float SOCIALS_GAP = 40f;
        private const float MIN_FONT_SCALE = 0.5f;

        private RectTransform _options;
        private RectTransform _viewport;
        private RectTransform _socials;
        private NavigationGroup _navigationGroup;
        private readonly List<(TextMeshProUGUI Text, float BaseSize)> _labels = new();
        private Vector2Int _lastScreen;
        private bool _fitPending;

        public static void Apply(MainMenu menu)
        {
            if (menu.GetComponent<MainMenuLayout>() == null)
            {
                menu.gameObject.AddComponent<MainMenuLayout>().Setup();
            }
        }

        private void Setup()
        {
            var rects = GetComponentsInChildren<RectTransform>(true);
            _options = rects.FirstOrDefault(r => r.name == "Menu Options");
            _socials = rects.FirstOrDefault(r => r.name == "Socials");
            if (_options == null)
            {
                return;
            }

            _navigationGroup = _options.GetComponent<NavigationGroup>();

            RemoveCredits();
            WrapInScrollView();

            foreach (var text in _options.GetComponentsInChildren<TextMeshProUGUI>(true))
            {
                // Only the entry labels (localized), not badges or icons
                if (text.GetComponent<LocalizeText>() != null)
                {
                    float baseSize = text.enableAutoSizing ? text.fontSizeMax : text.fontSize;
                    text.enableAutoSizing = false;
                    _labels.Add((text, baseSize));
                }
            }

            _fitPending = true;
        }

        private void RemoveCredits()
        {
            var credits = _options.GetComponentsInChildren<NavigatableButton>(true)
                .FirstOrDefault(b => b.name == "Credits");
            if (credits == null)
            {
                return;
            }

            _navigationGroup?.RemoveNavigatable(credits);
            credits.gameObject.SetActive(false);
        }

        private void WrapInScrollView()
        {
            var parent = (RectTransform) _options.parent;

            var viewportObject = new GameObject("QoL Menu Viewport", typeof(RectTransform), typeof(RectMask2D),
                typeof(Image), typeof(ScrollRect));
            _viewport = (RectTransform) viewportObject.transform;
            _viewport.SetParent(parent, false);
            _viewport.SetSiblingIndex(_options.GetSiblingIndex());

            // An invisible graphic so the mouse wheel reaches the ScrollRect anywhere in the list area
            var raycastTarget = viewportObject.GetComponent<Image>();
            raycastTarget.color = Color.clear;

            // The list is anchored to the left edge and stretches vertically, starting |y| below the top.
            // The viewport starts at the screen's left edge (so nothing left of the labels is clipped),
            // spans the same top, and stops BOTTOM_MARGIN above the bottom.
            float left = _options.anchoredPosition.x;
            float top = -_options.anchoredPosition.y;
            _viewport.anchorMin = new Vector2(0f, 0f);
            _viewport.anchorMax = new Vector2(0f, 1f);
            _viewport.pivot = new Vector2(0f, 1f);
            _viewport.anchoredPosition = new Vector2(0f, -(top - TOP_MARGIN));
            _viewport.sizeDelta = new Vector2(left + _options.rect.width, -(top - TOP_MARGIN) - BOTTOM_MARGIN);

            float width = _options.rect.width;
            _options.SetParent(_viewport, false);
            _options.anchorMin = new Vector2(0f, 1f);
            _options.anchorMax = new Vector2(0f, 1f);
            _options.pivot = new Vector2(0f, 1f);
            _options.sizeDelta = new Vector2(width, _options.sizeDelta.y);
            _options.anchoredPosition = new Vector2(left, 0f);

            // The viewport starts TOP_MARGIN higher than the list did; pad the list so the entries stay put
            var layout = _options.GetComponent<VerticalLayoutGroup>();
            if (layout != null)
            {
                layout.padding.top += (int) TOP_MARGIN;
            }

            var scroll = viewportObject.GetComponent<ScrollRect>();
            scroll.content = _options;
            scroll.viewport = _viewport;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.inertia = false;
            scroll.scrollSensitivity = 40f;

            if (_navigationGroup != null)
            {
                _navigationGroup.SelectionChanged += OnSelectionChanged;
            }
        }

        private void OnSelectionChanged(NavigatableBehaviour selected, SelectionOrigin origin)
        {
            if (selected == null || _viewport == null || origin == SelectionOrigin.Mouse)
            {
                return;
            }

            Canvas.ForceUpdateCanvases();

            // Selected entry's edges in viewport space; move the content only as far as needed
            var item = (RectTransform) selected.transform;
            var corners = new Vector3[4];
            item.GetWorldCorners(corners);
            float itemTop = _viewport.InverseTransformPoint(corners[1]).y + TOP_MARGIN; // keep the padding visible
            float itemBottom = _viewport.InverseTransformPoint(corners[0]).y;

            float viewTop = 0f;
            float viewBottom = -_viewport.rect.height;

            float shift = 0f;
            if (itemTop > viewTop)
            {
                shift = viewTop - itemTop;
            }
            else if (itemBottom < viewBottom)
            {
                shift = viewBottom - itemBottom;
            }

            if (shift != 0f)
            {
                float maxY = Mathf.Max(0f, _options.rect.height - _viewport.rect.height);
                float y = Mathf.Clamp(_options.anchoredPosition.y + shift, 0f, maxY);
                _options.anchoredPosition = new Vector2(_options.anchoredPosition.x, y);
            }
        }

        private void LateUpdate()
        {
            var screen = new Vector2Int(Screen.width, Screen.height);
            if (screen != _lastScreen)
            {
                _lastScreen = screen;
                _fitPending = true;
            }

            if (_fitPending)
            {
                _fitPending = false;
                FitLabels();
            }
        }

        /// <summary>
        /// Uniformly scales every entry label so the widest stops <see cref="SOCIALS_GAP"/> short of the social icons.
        /// </summary>
        private void FitLabels()
        {
            if (_socials == null || _labels.Count == 0)
            {
                return;
            }

            foreach (var (text, baseSize) in _labels)
            {
                text.fontSize = baseSize;
                text.ForceMeshUpdate();
            }

            var socialCorners = new Vector3[4];
            _socials.GetWorldCorners(socialCorners);
            float scale = _viewport != null ? _viewport.lossyScale.x : 1f;
            float limit = socialCorners[0].x - SOCIALS_GAP * scale;

            float leftMost = float.MaxValue;
            float rightMost = float.MinValue;
            foreach (var (text, _) in _labels)
            {
                if (!text.gameObject.activeInHierarchy || string.IsNullOrEmpty(text.text))
                {
                    continue;
                }

                var bounds = text.textBounds;
                leftMost = Mathf.Min(leftMost, text.transform.TransformPoint(new Vector3(bounds.min.x, 0f)).x);
                rightMost = Mathf.Max(rightMost, text.transform.TransformPoint(new Vector3(bounds.max.x, 0f)).x);
            }

            if (rightMost <= limit || rightMost <= leftMost)
            {
                return;
            }

            float factor = Mathf.Clamp((limit - leftMost) / (rightMost - leftMost), MIN_FONT_SCALE, 1f);
            foreach (var (text, baseSize) in _labels)
            {
                text.fontSize = baseSize * factor;
            }
        }

        private void OnEnable()
        {
            // Labels may have changed (language, cloned entries) while the menu was hidden
            _fitPending = true;
        }

        private void OnDestroy()
        {
            if (_navigationGroup != null)
            {
                _navigationGroup.SelectionChanged -= OnSelectionChanged;
            }
        }
    }
}
