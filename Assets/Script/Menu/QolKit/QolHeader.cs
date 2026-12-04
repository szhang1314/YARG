using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using YARG.Menu.Navigation;

namespace YARG.Menu.QolKit
{
    /// <summary>One header tab: an id the screen switches on and its (localized) label.</summary>
    public readonly struct QolTab
    {
        public readonly string Id;
        public readonly string Name;

        public QolTab(string id, string name)
        {
            Id = id;
            Name = name;
        }
    }

    /// <summary>
    /// QoL kit: the stock title bar, cloned from the History menu's header: the header art, the title (or sub
    /// header + title), the red back button and the stock tab strip (<see cref="HeaderTabs"/>, kept working).
    /// Tabs are plain text (the stock icon slot is hidden when a tab has no icon).
    /// </summary>
    public sealed class QolHeader
    {
        public const float HEIGHT = 160f;

        public RectTransform Rect { get; private set; }

        /// <summary>The red back button (mouse); wire it to the screen's Back.</summary>
        public Action Back;

        /// <summary>A tab was chosen with the mouse or <see cref="StepTab"/>.</summary>
        public event Action<string> TabChanged;

        public string SelectedTab { get; private set; }
        public bool HasTabs => _tabs.Count > 0;

        private HeaderTabs _headerTabs;
        private GameObject _single;
        private GameObject _double;
        private TextMeshProUGUI _singleText;
        private TextMeshProUGUI _doubleText;
        private TextMeshProUGUI _subText;

        private readonly List<QolTab> _tabs = new();
        private bool _suppress;
        private bool _awaitingStart;

        public static QolHeader Create(Transform parent)
        {
            var header = new QolHeader();
            var clone = QolStock.CloneInactive(QolStock.Header, "QoL Header",
                c => QolStock.KeepUi(c) || c is HeaderTabs || c is NavigationGroup);

            if (clone != null)
            {
                header.Wire(clone);
            }
            else
            {
                header.BuildFallback();
                clone = header.Rect.gameObject;
            }

            QolStock.Place(clone, parent);
            header.Rect = (RectTransform) clone.transform;
            header.Rect.TopStrip(0, HEIGHT);
            header.Rect.SetAsLastSibling();
            return header;
        }

        private void Wire(GameObject clone)
        {
            var root = clone.transform;
            _single = root.Find("Single Header Text")?.gameObject;
            _double = root.Find("Double Header Text")?.gameObject;
            _singleText = _single != null ? _single.GetComponent<TextMeshProUGUI>() : null;
            _doubleText = root.Find("Double Header Text/Header")?.GetComponent<TextMeshProUGUI>();
            _subText = root.Find("Double Header Text/Sub Header")?.GetComponent<TextMeshProUGUI>();

            var back = root.Find("Button")?.GetComponent<Button>();
            if (back != null)
            {
                back.onClick.AddListener(() =>
                {
                    if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
                    Back?.Invoke();
                });
            }

            _headerTabs = clone.GetComponentInChildren<HeaderTabs>(true);
            if (_headerTabs != null)
            {
                // The History menu's own tabs (if it was opened) came along; the strip is rebuilt from ours
                QolStock.DestroyChildren(_headerTabs.transform);
                _headerTabs.Tabs = new List<HeaderTabs.TabInfo>();
                _headerTabs.gameObject.AddComponent<QolTabIcons>();
                _headerTabs.TabChanged += OnTabChanged;
                _headerTabs.gameObject.SetActive(false);
            }
        }

        private void BuildFallback()
        {
            var rect = QolLayout.Rect("QoL Header", QolStock.Staging);
            Rect = rect;
            _singleText = QolText.Create("Single Header Text", rect, QolTextStyle.Title);
            _singleText.rectTransform.Fill(50, 30, 50, 30);
            _single = _singleText.gameObject;
        }

        /// <summary>The title; with a <paramref name="subtitle"/>, the stock two-line header (sub header above).</summary>
        public void SetTitle(string title, string subtitle = null)
        {
            bool twoLines = !string.IsNullOrEmpty(subtitle) && _double != null && _doubleText != null;
            if (_single != null) _single.SetActive(!twoLines);
            if (_double != null) _double.SetActive(twoLines);

            if (twoLines)
            {
                _doubleText.text = title;
                if (_subText != null) _subText.text = subtitle;
            }
            else if (_singleText != null)
            {
                _singleText.text = title;
            }
        }

        /// <summary>Shows the tab strip with <paramref name="tabs"/> (none hides it), <paramref name="selected"/> on.</summary>
        public void SetTabs(IReadOnlyList<QolTab> tabs, string selected)
        {
            _tabs.Clear();
            if (tabs != null) _tabs.AddRange(tabs);
            SelectedTab = selected;

            if (_headerTabs == null) return;

            var infos = new List<HeaderTabs.TabInfo>();
            foreach (var tab in _tabs)
            {
                infos.Add(new HeaderTabs.TabInfo { Id = tab.Id, DisplayName = tab.Name, Icon = null });
            }

            _headerTabs.gameObject.SetActive(_tabs.Count > 0);

            _suppress = true;
            try
            {
                // Before the strip's Awake/Start the setter only stores the list; Start then selects the first tab
                bool awake = QolStock.Field<NavigationGroup>(_headerTabs, "_navigationGroup") != null;
                _awaitingStart = !awake && _tabs.Count > 0;
                _headerTabs.Tabs = infos;
                if (awake && selected != null) _headerTabs.SelectTabById(selected);
            }
            finally
            {
                _suppress = false;
            }
        }

        /// <summary>Marks <paramref name="id"/> as the current tab without raising <see cref="TabChanged"/>.</summary>
        public void ShowTab(string id)
        {
            SelectedTab = id;
            if (_headerTabs == null || _tabs.Count == 0) return;

            if (QolStock.Field<NavigationGroup>(_headerTabs, "_navigationGroup") == null)
            {
                // Not awake yet: its Start selects the first tab, then OnTabChanged restores this one
                _awaitingStart = true;
                return;
            }

            _suppress = true;
            try
            {
                _headerTabs.SelectTabById(id);
            }
            finally
            {
                _suppress = false;
            }
        }

        /// <summary>The next (+1) or previous (−1) tab, wrapping; raises <see cref="TabChanged"/>.</summary>
        public void StepTab(int direction)
        {
            if (_tabs.Count < 2) return;

            int index = Math.Max(0, _tabs.FindIndex(t => t.Id == SelectedTab));
            index = (index + direction + _tabs.Count) % _tabs.Count;
            string id = _tabs[index].Id;
            ShowTab(id);
            TabChanged?.Invoke(id);
        }

        private void OnTabChanged(string id)
        {
            if (_suppress || id == null) return;

            if (_awaitingStart)
            {
                // The strip's Start picked its first tab; put ours back
                _awaitingStart = false;
                if (id != SelectedTab && SelectedTab != null) ShowTab(SelectedTab);
                return;
            }

            if (id == SelectedTab) return;

            SelectedTab = id;
            TabChanged?.Invoke(id);
        }

        /// <summary>Hides the stock tab icon slot when a tab has no icon (it would draw a white square).</summary>
        /// Checked every frame (a handful of tabs): the strip rebuilds its tabs whenever it is shown again, often
        /// with the same count, so a "count changed" shortcut left the rebuilt tabs' white squares showing.
        private sealed class QolTabIcons : MonoBehaviour
        {
            private void LateUpdate()
            {
                foreach (Transform tab in transform)
                {
                    var container = tab.Find("Icon Container");
                    if (container == null || !container.gameObject.activeSelf) continue;

                    var icon = container.GetComponentInChildren<Image>(true);
                    if (icon != null && icon.sprite == null) container.gameObject.SetActive(false);
                }
            }
        }
    }
}
