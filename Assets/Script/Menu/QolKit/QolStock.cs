using System;
using System.Collections.Generic;
using System.Reflection;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using YARG.Core.Logging;
using YARG.Menu.Dialogs;
using YARG.Menu.History;
using YARG.Menu.Persistent;
using YARG.Menu.ProfileList;
using YARG.Menu.Settings;
using Object = UnityEngine.Object;

namespace YARG.Menu.QolKit
{
    /// <summary>
    /// QoL kit: finds YARG's stock menu pieces (already loaded with the menu scene) and clones them for screens
    /// built in code, so they look exactly like the stock menus and follow every change to the stock prefabs.
    /// <para>
    /// The sources are the stock menus under <see cref="MenuManager"/> and the settings menu: the History
    /// menu's tabbed header, the Profiles (controls) list's list background, scroll view, row and list header
    /// prefabs, its sidebar and round button, and the settings search box. Private prefab references are read by
    /// reflection so the stock scripts stay untouched; a missing piece logs one warning and the caller falls back
    /// to a plain element.
    /// </para>
    /// Clones are made inside a hidden, inactive staging object, so none of their scripts wake up, and stripped of
    /// every script that isn't plain UI (Unity UI / TextMesh Pro), of localization, and of persistent click
    /// events (which still point at the stock menu they came from).
    /// </summary>
    public static class QolStock
    {
        private static Transform _staging;
        private static ProfileListMenu _profileList;
        private static HistoryMenu _history;
        private static SettingsMenu _settings;
        private static readonly HashSet<string> _warned = new();

        /// <summary>The Profiles (controls) list menu: list, rows, sidebar, buttons.</summary>
        public static ProfileListMenu ProfileList => FindMenu(ref _profileList);

        /// <summary>The History menu: the header with tabs.</summary>
        public static HistoryMenu History => FindMenu(ref _history);

        public static SettingsMenu Settings
        {
            get
            {
                if (_settings == null)
                {
                    _settings = SettingsMenu.Instance;
                    if (_settings == null)
                    {
                        var all = Resources.FindObjectsOfTypeAll<SettingsMenu>();
                        foreach (var menu in all)
                        {
                            if (menu.gameObject.scene.IsValid())
                            {
                                _settings = menu;
                                break;
                            }
                        }
                    }
                }

                return _settings;
            }
        }

        #region Pieces

        /// <summary>The History menu's header (title bar, back button, tab strip).</summary>
        public static GameObject Header =>
            Check(Field<HeaderTabs>(History, "_headerTabs")?.transform.parent?.gameObject, "History header");

        /// <summary>The Profiles list's row prefab (ProfileView).</summary>
        public static GameObject Row => Check(Field<GameObject>(ProfileList, "_profileViewPrefab"), "list row");

        /// <summary>The Profiles list's section header prefab (ListHeader).</summary>
        public static GameObject Section =>
            Check(Field<GameObject>(ProfileList, "_profileListHeaderPrefab"), "list header");

        /// <summary>The Profiles list's scroll view (ScrollView prefab instance).</summary>
        public static GameObject ScrollView =>
            Check(Field<Transform>(ProfileList, "_profileList")?.GetComponentInParent<ScrollRect>(true)?.gameObject,
                "scroll view");

        /// <summary>The Profiles list's background panel (behind the list).</summary>
        public static GameObject ListBackground =>
            Check(ProfileList != null ? ProfileList.transform.Find("Background")?.gameObject : null,
                "list background");

        private static Transform Sidebar => Field<ProfileSidebar>(ProfileList, "_profileSidebar")?.transform;

        /// <summary>The Profiles list's sidebar background.</summary>
        public static GameObject SidebarBackground =>
            Check(Sidebar != null ? Sidebar.Find("Background")?.gameObject : null, "sidebar background");

        /// <summary>The dark strip at the top of the Profiles list's sidebar (profile name).</summary>
        public static GameObject SidebarHeader =>
            Check(Sidebar != null ? Sidebar.Find("Contents/Header")?.gameObject : null, "sidebar header");

        /// <summary>A stock round button (the sidebar's "Edit Profile").</summary>
        public static ColoredButton RoundButton =>
            Check(Sidebar != null ? Sidebar.Find("Contents/Buttons/Edit Profile")?.GetComponent<ColoredButton>() : null,
                "round button");

        /// <summary>The settings search box (InputField prefab's field).</summary>
        public static TMP_InputField InputField => Check(Field<TMP_InputField>(Settings, "_searchBar"), "input field");

        /// <summary>The message dialog (its parts, below "Base": title, content, button row), or null.</summary>
        public static GameObject Dialog
        {
            get
            {
                var dialog = Field<MessageDialog>(DialogManager.Instance, "_messagePrefab");
                bool complete = dialog != null && dialog.transform.Find("Base/Title") != null &&
                    dialog.transform.Find("Base/Content") != null &&
                    dialog.transform.Find("Base/Dialog Button Container") != null;
                return Check(complete ? dialog.gameObject : null, "dialog");
            }
        }

        /// <summary>The settings sidebar's setting name and description texts.</summary>
        public static TextMeshProUGUI SettingName => Field<TextMeshProUGUI>(Settings, "_settingName");
        public static TextMeshProUGUI SettingDescription => Field<TextMeshProUGUI>(Settings, "_settingDescription");

        #endregion

        #region Cloning

        /// <summary>A hidden, inactive object (under the menu manager) where clones are made and set up.</summary>
        public static Transform Staging
        {
            get
            {
                if (_staging == null)
                {
                    var go = new GameObject("QoL Kit Staging", typeof(RectTransform)) { layer = QolLayout.UI_LAYER };
                    go.SetActive(false);
                    var parent = MenuManager.Instance != null ? MenuManager.Instance.transform : null;
                    go.transform.SetParent(parent, false);
                    _staging = go.transform;
                }

                return _staging;
            }
        }

        /// <summary>Keeps Unity UI and TextMesh Pro components; strips everything else.</summary>
        public static bool KeepUi(Component component)
        {
            var ns = component.GetType().Namespace ?? string.Empty;
            return ns.StartsWith("UnityEngine", StringComparison.Ordinal) || ns.StartsWith("TMPro", StringComparison.Ordinal);
        }

        /// <summary>
        /// Clones <paramref name="template"/> into the inactive staging object and strips it. Set it up (e.g. add
        /// navigatables, which need their selected visual before Awake), then move it with <see cref="Place"/>.
        /// Returns null when there is no template.
        /// </summary>
        public static GameObject CloneInactive(GameObject template, string name, Func<Component, bool> keep = null)
        {
            if (template == null) return null;

            var clone = Object.Instantiate(template, Staging, false);
            clone.name = name;
            clone.SetActive(true); // active itself; the staging parent keeps it asleep
            Strip(clone, keep ?? KeepUi);
            return clone;
        }

        /// <summary><see cref="CloneInactive"/>, then <see cref="Place"/> under <paramref name="parent"/>.</summary>
        public static GameObject Clone(GameObject template, Transform parent, string name,
            Func<Component, bool> keep = null)
        {
            var clone = CloneInactive(template, name, keep);
            if (clone != null) Place(clone, parent);
            return clone;
        }

        public static void Place(GameObject clone, Transform parent)
        {
            clone.transform.SetParent(parent, false);
            clone.layer = QolLayout.UI_LAYER;
        }

        /// <summary>Removes the children of <paramref name="root"/> (in staging, so nothing ran on them).</summary>
        public static void DestroyChildren(Transform root)
        {
            for (int i = root.childCount - 1; i >= 0; i--)
            {
                Object.DestroyImmediate(root.GetChild(i).gameObject);
            }
        }

        private static void Strip(GameObject root, Func<Component, bool> keep)
        {
            // Components another component requires go last
            var behaviours = root.GetComponentsInChildren<MonoBehaviour>(true);
            var later = new List<MonoBehaviour>();
            foreach (var behaviour in behaviours)
            {
                if (behaviour == null || keep(behaviour)) continue;
                if (IsRequiredBySibling(behaviour))
                {
                    later.Add(behaviour);
                    continue;
                }

                Object.DestroyImmediate(behaviour);
            }

            foreach (var behaviour in later)
            {
                if (behaviour != null) Object.DestroyImmediate(behaviour);
            }

            // Persistent events still point at the stock menu the piece came from
            foreach (var button in root.GetComponentsInChildren<Button>(true))
            {
                button.onClick = new Button.ButtonClickedEvent();
            }

            foreach (var input in root.GetComponentsInChildren<TMP_InputField>(true))
            {
                input.onValueChanged = new TMP_InputField.OnChangeEvent();
                input.onSubmit = new TMP_InputField.SubmitEvent();
                input.onEndEdit = new TMP_InputField.SubmitEvent();
                input.onSelect = new TMP_InputField.SelectionEvent();
                input.onDeselect = new TMP_InputField.SelectionEvent();
            }
        }

        private static bool IsRequiredBySibling(Component component)
        {
            var type = component.GetType();
            foreach (var other in component.GetComponents<Component>())
            {
                if (other == component || other == null) continue;
                foreach (RequireComponent require in other.GetType()
                    .GetCustomAttributes(typeof(RequireComponent), true))
                {
                    if (IsType(type, require.m_Type0) || IsType(type, require.m_Type1) ||
                        IsType(type, require.m_Type2))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static bool IsType(Type type, Type required) => required != null && required.IsAssignableFrom(type);

        #endregion

        #region Helpers

        /// <summary>Reads a private (serialized) field of a stock component.</summary>
        public static T Field<T>(object owner, string name) where T : class
        {
            if (owner == null || (owner is Object unityObject && unityObject == null)) return null;

            var type = owner.GetType();
            while (type != null)
            {
                var field = type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                if (field != null)
                {
                    var value = field.GetValue(owner) as T;
                    return value is Object o && o == null ? null : value;
                }

                type = type.BaseType;
            }

            return null;
        }

        private static T FindMenu<T>(ref T cache) where T : Component
        {
            if (cache == null && MenuManager.Instance != null)
            {
                cache = MenuManager.Instance.GetComponentInChildren<T>(true);
            }

            return cache;
        }

        private static T Check<T>(T piece, string what) where T : class
        {
            if ((piece == null || (piece is Object o && o == null)) && _warned.Add(what))
            {
                YargLogger.LogWarning($"QoL kit: stock {what} not found; using a plain fallback.");
            }

            return piece is Object obj && obj == null ? null : piece;
        }

        #endregion
    }
}
