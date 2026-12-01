using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using YARG.Core.Input;
using YARG.Localization;
using YARG.Menu.Data;
using YARG.Menu.Downloads;
using YARG.Menu.Navigation;
using YARG.Menu.Persistent;

namespace YARG.Menu.Profiles
{
    /// <summary>
    /// Shared frame for the QoL profile menus, built in code like the downloads menu (no prefab): a title and
    /// subtitle, a navigatable row list on the left, a free panel on the right. Up/Down move, Green confirms the
    /// row, Left/Right adjust it, Red goes back; pages add their own entries (Yellow/Blue/Orange).
    /// </summary>
    public abstract class ProfileMenuBase : MonoBehaviour
    {
        /// <summary>One row of the list. Null <see cref="Confirm"/> and <see cref="Adjust"/> make a plain label.</summary>
        protected sealed class Row
        {
            public RectTransform   Rect;
            public DownloadNavItem Item;
            public TextMeshProUGUI Text;
            public TextMeshProUGUI Detail;
            public object          Tag;
        }

        protected TextMeshProUGUI Title;
        protected TextMeshProUGUI Subtitle;
        protected RectTransform   Side;
        protected TextMeshProUGUI Hint;

        private ScrollRect      _scroll;
        private RectTransform   _content;
        private NavigationGroup _group;
        private readonly List<Row> _rows = new();

        private bool _schemePushed;
        private bool _schemeDirty;

        protected static T Create<T>(MenuManager.Menu menu, string name) where T : ProfileMenuBase
        {
            var manager = MenuManager.Instance;
            var host = new GameObject(name, typeof(RectTransform)) { layer = DownloadMenuUi.UI_LAYER };
            host.SetActive(false);
            host.transform.SetParent(manager.transform, false);

            var canvas = host.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 1;
            canvas.additionalShaderChannels = AdditionalCanvasShaderChannels.TexCoord1 |
                AdditionalCanvasShaderChannels.Normal | AdditionalCanvasShaderChannels.Tangent;

            var scaler = host.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;

            host.AddComponent<GraphicRaycaster>();
            host.AddComponent<MenuObject>().Initialize(menu, true);

            var result = host.AddComponent<T>();
            result.BuildFrame();
            manager.RegisterMenu(host.GetComponent<MenuObject>());
            return result;
        }

        private void BuildFrame()
        {
            DownloadMenuUi.LoadFonts();
            var colors = MenuData.Colors;

            // Leaves room for the help bar at the bottom
            var root = DownloadMenuUi.Rect("Root", transform).Fill(80, 36, 80, 110);

            Title = DownloadMenuUi.Text("Title", root, 46, colors.BrightText, TextAlignmentOptions.MidlineLeft,
                DownloadMenuUi.Bold);
            Title.rectTransform.TopStrip(0, 60);

            Subtitle = DownloadMenuUi.Text("Subtitle", root, 24, DownloadMenuUi.DimText);
            Subtitle.rectTransform.TopStrip(62, 34);

            var listPanel = DownloadMenuUi.Panel("List", root, DownloadMenuUi.PanelColor);
            var listRect = listPanel.rectTransform;
            listRect.anchorMin = new Vector2(0f, 0f);
            listRect.anchorMax = new Vector2(0.42f, 1f);
            listRect.offsetMin = new Vector2(0f, 44f);
            listRect.offsetMax = new Vector2(-10f, -110f);

            _scroll = DownloadMenuUi.ScrollView("Scroll", listPanel.transform, out _content);
            ((RectTransform) _scroll.transform).Fill(6, 6, 6, 6);
            _group = _scroll.gameObject.AddComponent<NavigationGroup>();
            _group.SelectionChanged += (selected, _) =>
            {
                if (selected != null) DownloadMenuUi.ScrollTo(_scroll, (RectTransform) selected.transform);
                OnSelectionChanged();
            };

            Hint = DownloadMenuUi.Text("Hint", root, 21, DownloadMenuUi.DimText);
            var hintRect = Hint.rectTransform;
            hintRect.anchorMin = new Vector2(0f, 0f);
            hintRect.anchorMax = new Vector2(1f, 0f);
            hintRect.pivot = new Vector2(0.5f, 0f);
            hintRect.offsetMin = new Vector2(0f, 0f);
            hintRect.offsetMax = new Vector2(0f, 38f);

            var side = DownloadMenuUi.Panel("Side", root, DownloadMenuUi.PanelColor);
            Side = side.rectTransform;
            Side.anchorMin = new Vector2(0.42f, 0f);
            Side.anchorMax = new Vector2(1f, 1f);
            Side.offsetMin = new Vector2(10f, 44f);
            Side.offsetMax = new Vector2(0f, -110f);

            Build();
        }

        /// <summary>Builds the page-independent parts of the right panel.</summary>
        protected abstract void Build();

        /// <summary>Back on the current page (Red).</summary>
        protected abstract void Back();

        /// <summary>Extra help-bar entries for the current page.</summary>
        protected virtual void AddEntries(List<NavigationScheme.Entry> entries)
        {
        }

        protected virtual void OnSelectionChanged()
        {
        }

        protected virtual void OnEnable()
        {
            Navigator.Instance.PushScheme(BuildScheme());
            _schemePushed = true;
            _schemeDirty = false;
        }

        protected virtual void OnDisable()
        {
            if (_schemePushed)
            {
                Navigator.Instance?.PopScheme();
                _schemePushed = false;
            }
        }

        protected virtual void Update()
        {
            if (_schemeDirty) RebuildScheme();
        }

        /// <summary>The help bar changes with the page: swap our scheme while it is on top.</summary>
        protected void RebuildScheme()
        {
            if (!_schemePushed || DialogManager.Instance.IsDialogShowing)
            {
                _schemeDirty = _schemePushed;
                return;
            }

            _schemeDirty = false;
            Navigator.Instance.PopScheme();
            Navigator.Instance.PushScheme(BuildScheme());
        }

        private NavigationScheme BuildScheme()
        {
            var entries = new List<NavigationScheme.Entry>
            {
                new(MenuAction.Green, "Menu.Common.Confirm", () => Guard(() => _group.ConfirmSelection())),
                new(MenuAction.Red, "Menu.Common.Back", () => Guard(Back)),
                new(MenuAction.Up, "Menu.Common.Up", ctx => Guard(() => _group.SelectPrevious(ctx.IsRepeat))),
                new(MenuAction.Down, "Menu.Common.Down", ctx => Guard(() => _group.SelectNext(ctx.IsRepeat))),
                new(MenuAction.Left, "Menu.Profiles.Change", () => Guard(() => AdjustSelected(-1))),
                new(MenuAction.Right, "Menu.Profiles.Change", () => Guard(() => AdjustSelected(1))),
            };
            AddEntries(entries);
            return new NavigationScheme(entries, null);
        }

        protected void Guard(Action action)
        {
            if (!isActiveAndEnabled || DialogManager.Instance.IsDialogShowing) return;
            action();
        }

        private void AdjustSelected(int direction)
        {
            if (_group.SelectedBehaviour is DownloadNavItem item) item.Adjust(direction);
        }

        #region Rows

        protected void ClearRows()
        {
            _group.ClearNavigatables();
            foreach (var row in _rows) Destroy(row.Rect.gameObject);
            _rows.Clear();
        }

        protected Row SelectedRow
        {
            get
            {
                var selected = _group.SelectedBehaviour;
                return selected == null ? null : _rows.Find(r => r.Item == selected);
            }
        }

        protected int? SelectedIndex => _group.SelectedIndex;

        protected void SelectRow(int index)
        {
            if (_group.Count == 0) return;
            _group.SelectAt(Mathf.Clamp(index, 0, _group.Count - 1));
        }

        /// <summary>A section heading inside the list (not selectable).</summary>
        protected Row AddHeading(string text)
        {
            var rect = DownloadMenuUi.Rect("Heading", _content);
            var label = DownloadMenuUi.Text("Text", rect, 22, MenuData.Colors.HeaderSecondary,
                TextAlignmentOptions.BottomLeft, DownloadMenuUi.Bold);
            label.rectTransform.Fill(12, 0, 12, 4);
            label.text = text;
            DownloadMenuUi.Layout(rect, preferredHeight: 42);
            var row = new Row { Rect = rect, Text = label };
            _rows.Add(row);
            return row;
        }

        /// <summary>A plain line inside the list (not selectable).</summary>
        protected Row AddLabel(string text, string detail = null)
        {
            var row = MakeRow(text, detail, false);
            row.Text.color = DownloadMenuUi.DimText;
            return row;
        }

        /// <summary>A selectable row. Left/Right call <paramref name="adjust"/> when given.</summary>
        protected Row AddRow(string text, Action confirm, Action<int> adjust = null, string detail = null)
        {
            var row = MakeRow(text, detail, true);
            row.Item.Confirmed = () => Guard(() => confirm?.Invoke());
            if (adjust != null) row.Item.Adjusted = d => Guard(() => adjust(d));
            return row;
        }

        private Row MakeRow(string text, string detail, bool navigatable)
        {
            var rect = DownloadMenuUi.Rect("Row", _content);
            rect.gameObject.SetActive(false);

            var background = rect.gameObject.AddComponent<Image>();
            background.color = _rows.Count % 2 == 0 ? DownloadMenuUi.RowColor : DownloadMenuUi.RowAltColor;
            background.raycastTarget = navigatable;
            DownloadMenuUi.Layout(background, preferredHeight: 52);

            var row = new Row { Rect = rect };

            row.Text = DownloadMenuUi.Text("Text", rect, 24, MenuData.Colors.BrightText);
            row.Text.rectTransform.Fill(16, 0, detail == null ? 16 : 200, 0);
            row.Text.text = text;

            row.Detail = DownloadMenuUi.Text("Detail", rect, 20, DownloadMenuUi.DimText,
                TextAlignmentOptions.MidlineRight);
            row.Detail.rectTransform.Fill(16, 0, 16, 0);
            row.Detail.text = detail ?? string.Empty;

            if (navigatable)
            {
                var selected = DownloadMenuUi.Panel("Selected", rect, DownloadMenuUi.SelectedColor);
                selected.rectTransform.Fill();
                selected.gameObject.SetActive(false);

                row.Item = rect.gameObject.AddComponent<DownloadNavItem>();
                row.Item.SetSelectedVisual(selected.gameObject);
                // A click selects and confirms; a right click adjusts back
                row.Item.ConfirmOnClick = true;
            }

            rect.gameObject.SetActive(true);
            if (navigatable) _group.AddNavigatable(row.Item);
            _rows.Add(row);
            return row;
        }

        #endregion

        protected static string Key(string key) => Localize.Key("Menu.Profiles." + key);

        protected static string KeyFormat(string key, params object[] args) =>
            string.Format(Localize.Key("Menu.Profiles." + key), args);

        /// <summary>"◀ Value ▶" for rows that Left/Right change.</summary>
        protected static string Cycler(string label, string value) =>
            KeyFormat("Cycler", label, value);
    }
}
