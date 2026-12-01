using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using YARG.Helpers.Extensions;
using YARG.Menu.Navigation;
using YARG.Menu.Persistent;

namespace YARG.Menu.Dialogs
{
    public class ListDialog : Dialog
    {
        [Space]
        [SerializeField]
        private Transform _listContainer;
        [SerializeField]
        private ColoredButton _listButtonPrefab;

        private bool _scrollFollowsSelection;

        public ColoredButton AddListButton(string text, UnityAction handler, bool closeOnClick = true)
        {
            var button = AddListEntry(_listButtonPrefab);

            button.Text.text = text;
            if (closeOnClick)
            {
                button.OnClick.AddListener(() =>
                {
                    handler();
                    DialogManager.Instance.ClearDialog();
                });
            }
            else
            {
                button.OnClick.AddListener(handler);
            }

            return button;
        }

        /// <summary>
        /// Adds a list button that menu navigation (keyboard/controller up, down and confirm) can reach, not
        /// only the mouse. The list scrolls to follow the selection. The handler does not close the dialog.
        /// </summary>
        public ColoredButton AddNavigatableListButton(string text, UnityAction handler)
        {
            var button = AddListButton(text, handler, false);

            var unityButton = button.GetComponentInChildren<Button>(true);
            if (unityButton == null)
            {
                return button;
            }

            var host = unityButton.gameObject;
            var nav = host.GetComponent<NavigatableUnityButton>();
            if (nav == null)
            {
                // Deactivate so the new component's Awake waits until its selected visual is assigned
                bool wasActive = host.activeSelf;
                host.SetActive(false);

                nav = host.AddComponent<NavigatableUnityButton>();
                nav.SetSelectedVisual(CreateSelectedVisual(host.transform));

                host.SetActive(wasActive);
            }

            NavigationGroup.AddNavigatable(nav);

            if (!_scrollFollowsSelection)
            {
                _scrollFollowsSelection = true;
                NavigationGroup.SelectionChanged += ScrollToSelection;
            }

            return button;
        }

        /// <summary>
        /// Selects the first navigatable entry (list buttons come first if they were added before the dialog
        /// buttons).
        /// </summary>
        public void SelectFirstEntry()
        {
            NavigationGroup.SelectFirst();
        }

        private static GameObject CreateSelectedVisual(Transform parent)
        {
            var visual = new GameObject("Selected Highlight", typeof(RectTransform), typeof(Image),
                typeof(LayoutElement));
            visual.transform.SetParent(parent, false);
            visual.transform.SetAsLastSibling();

            var rect = (RectTransform) visual.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;

            visual.GetComponent<LayoutElement>().ignoreLayout = true;

            var image = visual.GetComponent<Image>();
            image.color = new Color(1f, 1f, 1f, 0.18f);
            image.raycastTarget = false;

            visual.SetActive(false);
            return visual;
        }

        private void ScrollToSelection(NavigatableBehaviour selected, SelectionOrigin origin)
        {
            if (origin != SelectionOrigin.Navigation || selected == null ||
                !selected.transform.IsChildOf(_listContainer))
            {
                return;
            }

            var scrollRect = _listContainer.GetComponentInParent<ScrollRect>();
            if (scrollRect == null || scrollRect.content == null)
            {
                return;
            }

            Canvas.ForceUpdateCanvases();

            var content = scrollRect.content;
            var viewport = scrollRect.viewport != null ? scrollRect.viewport : (RectTransform) scrollRect.transform;
            float contentHeight = content.rect.height;
            float viewHeight = viewport.rect.height;
            if (contentHeight <= viewHeight)
            {
                return;
            }

            var target = (RectTransform) selected.transform;
            float centerY = content.InverseTransformPoint(target.TransformPoint(target.rect.center)).y;
            float fromTop = content.rect.yMax - centerY;

            float normalized = (fromTop - viewHeight / 2f) / (contentHeight - viewHeight);
            scrollRect.verticalNormalizedPosition = 1f - Mathf.Clamp01(normalized);
        }

        public T AddListEntry<T>(T prefab)
            where T : Object
        {
            return Instantiate(prefab, _listContainer);
        }

        public void ClearList()
        {
            _listContainer.DestroyChildren();
        }

        public override void ClearDialog()
        {
            base.ClearDialog();

            ClearList();
        }

        private void OnDestroy()
        {
            if (_scrollFollowsSelection && NavigationGroup != null)
            {
                NavigationGroup.SelectionChanged -= ScrollToSelection;
            }
        }
    }
}
