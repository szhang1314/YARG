using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using YARG.Core.Input;
using YARG.Menu.Navigation;
using YARG.Menu.Persistent;

namespace YARG.Menu.QolKit
{
    /// <summary>
    /// QoL kit: a list screen in the stock layout (like the Profiles/controls list): stock header (title, sub
    /// header, optional tabs), stock list on the left with a caption line under it, stock sidebar on the right.
    /// Up/Down move, Green confirms the row, Left/Right adjust it (or switch header tabs when
    /// <see cref="LeftRightSwitchesTabs"/>), Red goes back; screens add their own entries (Yellow/Blue/Orange).
    /// </summary>
    public abstract class QolListScreen : MonoBehaviour
    {
        private const float HINT_HEIGHT = 44f;

        protected QolScreen Screen { get; private set; }
        protected QolHeader Header => Screen.Header;
        protected QolList List { get; private set; }
        protected QolPanel SidePanel { get; private set; }

        /// <summary>The sidebar's content area (below its title strip).</summary>
        protected RectTransform Side => SidePanel.Body;

        /// <summary>The sidebar's title.</summary>
        protected TextMeshProUGUI SideTitle => SidePanel.Title;

        /// <summary>The caption line under the list.</summary>
        protected TextMeshProUGUI Hint { get; private set; }

        private bool _schemePushed;
        private bool _schemeDirty;

        /// <summary>Builds the screen (inactive) and registers it with the menu manager.</summary>
        protected static T Create<T>(MenuManager.Menu menu, string name, float sidebarWidth = QolScreen.SIDEBAR_WIDTH)
            where T : QolListScreen
        {
            var screen = QolScreen.Create(name, menu);
            var result = screen.gameObject.AddComponent<T>();
            result.Screen = screen;
            result.BuildFrame(sidebarWidth);
            screen.Register();
            return result;
        }

        private void BuildFrame(float sidebarWidth)
        {
            Screen.Split(out var listArea, out var sidebar, sidebarWidth);
            SidePanel = sidebar;

            var listRect = QolLayout.Rect("List", listArea).Fill(0, 0, 0, HINT_HEIGHT);
            List = QolList.Create("Scroll", listRect);
            List.SelectionChanged += (_, _) => OnSelectionChanged();

            Hint = QolText.Create("Hint", listArea, QolTextStyle.Caption);
            Hint.rectTransform.BottomStrip(0, HINT_HEIGHT, 24, 24);

            Header.Back = () => Guard(Back);
            Header.TabChanged += id => Guard(() => OnTabChanged(id));

            Build();
        }

        /// <summary>Builds the screen's own parts (sidebar content).</summary>
        protected abstract void Build();

        /// <summary>Back on the current page (Red, and the header's back button).</summary>
        protected abstract void Back();

        /// <summary>Extra help-bar entries for the current page.</summary>
        protected virtual void AddEntries(List<NavigationScheme.Entry> entries)
        {
        }

        protected virtual void OnSelectionChanged()
        {
        }

        /// <summary>A header tab was chosen (mouse, or Left/Right when <see cref="LeftRightSwitchesTabs"/>).</summary>
        protected virtual void OnTabChanged(string id)
        {
        }

        /// <summary>When true (and the header shows tabs), Left/Right switch tabs instead of adjusting rows.</summary>
        protected virtual bool LeftRightSwitchesTabs => false;

        protected void SetTitle(string title, string subtitle = null) => Header.SetTitle(title, subtitle);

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
                new(MenuAction.Green, "Menu.Common.Confirm", () => Guard(() => List.Group.ConfirmSelection())),
                new(MenuAction.Red, "Menu.Common.Back", () => Guard(Back)),
                new(MenuAction.Up, "Menu.Common.Up", ctx => Guard(() => List.Group.SelectPrevious(ctx.IsRepeat))),
                new(MenuAction.Down, "Menu.Common.Down", ctx => Guard(() => List.Group.SelectNext(ctx.IsRepeat))),
            };

            if (LeftRightSwitchesTabs && Header.HasTabs)
            {
                entries.Add(new(MenuAction.Left, "Menu.Common.PreviousTab", () => Guard(() => Header.StepTab(-1))));
                entries.Add(new(MenuAction.Right, "Menu.Common.NextTab", () => Guard(() => Header.StepTab(1))));
            }
            else
            {
                entries.Add(new(MenuAction.Left, "Menu.Profiles.Change", () => Guard(() => AdjustSelected(-1))));
                entries.Add(new(MenuAction.Right, "Menu.Profiles.Change", () => Guard(() => AdjustSelected(1))));
            }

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
            if (List.Group.SelectedBehaviour is QolNavItem item) item.Adjust(direction);
        }

        #region Rows

        protected void ClearRows() => List.Clear();

        protected QolRow SelectedRow => List.SelectedRow;

        protected int? SelectedIndex => List.SelectedIndex;

        protected void SelectRow(int index) => List.Select(index);

        /// <summary>A section heading inside the list (not selectable).</summary>
        protected QolRow AddHeading(string text) => List.AddSection(text);

        /// <summary>A plain line inside the list (not selectable).</summary>
        protected QolRow AddLabel(string text, string detail = null) => List.AddLabel(text, detail);

        /// <summary>A selectable row. Left/Right call <paramref name="adjust"/> when given.</summary>
        protected QolRow AddRow(string text, Action confirm, Action<int> adjust = null, string detail = null)
        {
            var row = List.AddRow(text, detail);
            row.Item.Confirmed = () => Guard(() => confirm?.Invoke());
            if (adjust != null) row.Item.Adjusted = d => Guard(() => adjust(d));
            return row;
        }

        #endregion
    }
}
