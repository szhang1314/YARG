using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using YARG.Helpers.UI;
using YARG.Menu.Navigation;

namespace YARG.Menu.QolKit
{
    /// <summary>One row of a <see cref="QolList"/>. <see cref="Item"/> is null for labels and sections.</summary>
    public sealed class QolRow
    {
        public RectTransform   Rect;
        public QolNavItem      Item;
        public TextMeshProUGUI Text;
        public TextMeshProUGUI Detail;
        /// <summary>The stock selection highlight (shown while selected).</summary>
        public GameObject      Selected;
        public object          Tag;
    }

    /// <summary>
    /// QoL kit: a stock list. The scroll view is a clone of the Profiles list's (stock scrollbar, drag handling,
    /// wheel speed); rows are clones of the stock profile row (its 2 px border and its SelectionGradient selection
    /// highlight), sections are clones of the stock list header (HeaderGradient strip). The list has its own
    /// <see cref="NavigationGroup"/>; selection, Up/Down and confirm work like every stock list.
    /// </summary>
    public sealed class QolList
    {
        /// <summary>Row height for dense code-built lists (the stock profile row is 98).</summary>
        public const float ROW_HEIGHT = 64f;
        public const float SECTION_HEIGHT = 56f;

        public RectTransform   Rect { get; private set; }
        public ScrollRect      Scroll { get; private set; }
        public RectTransform   Content { get; private set; }
        public NavigationGroup Group { get; private set; }
        public IReadOnlyList<QolRow> Rows => _rows;

        /// <summary>Selection changed (null when cleared). Navigation scrolls the row into view first.</summary>
        public event Action<NavigatableBehaviour, SelectionOrigin> SelectionChanged;

        private readonly List<QolRow> _rows = new();

        public static QolList Create(string name, Transform parent)
        {
            var list = new QolList();
            var clone = QolStock.CloneInactive(QolStock.ScrollView, name,
                c => QolStock.KeepUi(c) || c is ScrollRectDragInterceptor);

            ScrollRect scroll;
            if (clone != null)
            {
                scroll = clone.GetComponent<ScrollRect>();
                QolStock.DestroyChildren(scroll.content);
            }
            else
            {
                scroll = BuildFallbackScroll(name);
                clone = scroll.gameObject;
            }

            list.Scroll = scroll;
            list.Content = scroll.content;
            list.Rect = (RectTransform) clone.transform;
            PrepareContent(list.Content);

            list.Group = clone.AddComponent<NavigationGroup>();
            list.Group.SelectionChanged += list.OnSelectionChanged;

            QolStock.Place(clone, parent);
            list.Rect.Fill();
            return list;
        }

        private static void PrepareContent(RectTransform content)
        {
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.offsetMin = Vector2.zero;
            content.offsetMax = Vector2.zero;

            var layout = content.GetComponent<VerticalLayoutGroup>();
            if (layout == null) layout = content.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;

            var fitter = content.GetComponent<ContentSizeFitter>();
            if (fitter == null) fitter = content.gameObject.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
        }

        private static ScrollRect BuildFallbackScroll(string name)
        {
            var root = QolLayout.Rect(name, QolStock.Staging);
            var scroll = root.gameObject.AddComponent<ScrollRect>();
            var viewport = QolLayout.Rect("Viewport", root).Fill();
            viewport.gameObject.AddComponent<RectMask2D>();
            var content = QolLayout.Rect("Content", viewport);
            scroll.viewport = viewport;
            scroll.content = content;
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            return scroll;
        }

        private void OnSelectionChanged(NavigatableBehaviour selected, SelectionOrigin origin)
        {
            if (selected != null && origin != SelectionOrigin.Mouse)
            {
                QolLayout.ScrollTo(Scroll, (RectTransform) selected.transform);
            }

            SelectionChanged?.Invoke(selected, origin);
        }

        #region Rows

        /// <summary>A selectable row: Green/click confirm, Left/Right (and right-click) adjust.</summary>
        public QolRow AddRow(string text, string detail = null, float height = ROW_HEIGHT, bool confirmOnClick = true)
        {
            var row = MakeRow(text, detail, height, true);
            row.Item.ConfirmOnClick = confirmOnClick;
            return row;
        }

        /// <summary>A plain (not selectable) line in the row style, dim.</summary>
        public QolRow AddLabel(string text, string detail = null, float height = ROW_HEIGHT)
        {
            var row = MakeRow(text, detail, height, false);
            row.Text.color = QolColors.Dim;
            return row;
        }

        /// <summary>
        /// An empty row shell (stock background, border and selection highlight, no texts) for rows with a
        /// custom layout. Selectable when <paramref name="navigatable"/>; the caller sets it up and calls
        /// <see cref="Commit"/>.
        /// </summary>
        public QolRow AddCustomRow(float height, bool navigatable)
        {
            var go = CloneRowShell(height);
            var row = new QolRow { Rect = (RectTransform) go.transform };
            row.Selected = go.transform.Find("Selected Background")?.gameObject;

            if (navigatable)
            {
                row.Item = go.AddComponent<QolNavItem>();
                row.Item.SetSelectedVisual(row.Selected != null ? row.Selected : new GameObject("Selected"));
            }

            return row;
        }

        /// <summary>
        /// Moves a row from <see cref="AddCustomRow"/> into the list and (unless <paramref name="navigate"/> is
        /// false, for lists that manage their group themselves, e.g. while filtering) adds it to the group.
        /// </summary>
        public void Commit(QolRow row, bool navigate = true)
        {
            QolStock.Place(row.Rect.gameObject, Content);
            if (navigate && row.Item != null) Group.AddNavigatable(row.Item);
            _rows.Add(row);
        }

        /// <summary>A section header (stock list header). An empty text makes a plain gap.</summary>
        public QolRow AddSection(string text, float height = SECTION_HEIGHT)
        {
            GameObject go = string.IsNullOrEmpty(text) ? null : QolStock.CloneInactive(QolStock.Section, "Section");
            TextMeshProUGUI label;
            if (go != null)
            {
                label = go.GetComponentInChildren<TextMeshProUGUI>(true);
                QolText.Apply(label, QolTextStyle.Section);
                label.text = text;
            }
            else
            {
                var rect = QolLayout.Rect("Section", QolStock.Staging);
                go = rect.gameObject;
                label = QolText.Create("Name", rect, QolTextStyle.Section, TextAlignmentOptions.BottomLeft);
                label.rectTransform.Fill(12, 0, 12, 4);
                label.text = text ?? string.Empty;
                if (string.IsNullOrEmpty(text)) height = height / 2f;
            }

            QolLayout.Layout(go.transform, preferredHeight: height);
            var row = new QolRow { Rect = (RectTransform) go.transform, Text = label };
            QolStock.Place(go, Content);
            _rows.Add(row);
            return row;
        }

        private QolRow MakeRow(string text, string detail, float height, bool navigatable)
        {
            var row = AddCustomRow(height, navigatable);

            row.Text = QolText.Create("Text", row.Rect, QolTextStyle.Row);
            row.Text.rectTransform.Fill(24, 0, detail == null ? 24 : 220, 0);
            row.Text.text = text;

            row.Detail = QolText.Create("Detail", row.Rect, QolTextStyle.RowDetail, TextAlignmentOptions.MidlineRight);
            row.Detail.rectTransform.Fill(24, 0, 24, 0);
            row.Detail.text = detail ?? string.Empty;

            if (!navigatable)
            {
                foreach (var graphic in row.Rect.GetComponentsInChildren<Graphic>(true)) graphic.raycastTarget = false;
            }

            Commit(row);
            return row;
        }

        private static GameObject CloneRowShell(float height)
        {
            var go = QolStock.CloneInactive(QolStock.Row, "Row");
            if (go != null)
            {
                // The profile row's own content goes; its background, selection highlight and border stay
                foreach (var name in new[] { "Profile Name", "Profile Picture", "Connect Group", "Disconnect Group" })
                {
                    var child = go.transform.Find(name);
                    if (child != null) UnityEngine.Object.DestroyImmediate(child.gameObject);
                }

                var selected = go.transform.Find("Selected Background");
                if (selected != null) selected.gameObject.SetActive(false);
            }
            else
            {
                var rect = QolLayout.Rect("Row", QolStock.Staging);
                go = rect.gameObject;
                var image = go.AddComponent<Image>();
                image.color = Color.clear;
                var selected = QolLayout.Rect("Selected Background", rect).Fill();
                selected.gameObject.AddComponent<Image>().color = QolColors.Faint(0.2f);
                selected.gameObject.SetActive(false);
            }

            QolLayout.Layout(go.transform, preferredHeight: height);
            return go;
        }

        /// <summary>Removes the last row (for a list that keeps its rows and changes what they show).</summary>
        public void RemoveLast()
        {
            var row = _rows[^1];
            _rows.RemoveAt(_rows.Count - 1);
            if (row.Item != null) Group.RemoveNavigatable(row.Item);
            // Gone from the layout at once; destroyed at the end of the frame
            row.Rect.gameObject.SetActive(false);
            UnityEngine.Object.Destroy(row.Rect.gameObject);
        }

        /// <summary>Removes every row.</summary>
        public void Clear()
        {
            Group.ClearNavigatables();
            foreach (var row in _rows)
            {
                if (row.Rect != null) UnityEngine.Object.Destroy(row.Rect.gameObject);
            }

            _rows.Clear();
        }

        public QolRow SelectedRow
        {
            get
            {
                var selected = Group.SelectedBehaviour;
                return selected == null ? null : _rows.Find(r => r.Item == selected);
            }
        }

        public int? SelectedIndex => Group.SelectedIndex;

        public void Select(int index)
        {
            if (Group.Count == 0) return;
            Group.SelectAt(Mathf.Clamp(index, 0, Group.Count - 1));
        }

        public void ScrollTo(RectTransform target) => QolLayout.ScrollTo(Scroll, target);

        #endregion
    }
}
