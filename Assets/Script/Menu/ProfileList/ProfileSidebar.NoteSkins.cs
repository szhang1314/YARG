using System.Collections.Generic;
using TMPro;
using UnityEngine;
using YARG.Core;
using YARG.Localization;
using YARG.Themes.NoteSkins;

namespace YARG.Menu.ProfileList
{
    // QoL fork: "Note Skin" row under "Note Theme". The row is a runtime copy of the theme row, so the
    // ProfileListMenu prefab is untouched.
    public partial class ProfileSidebar
    {
        private const string NOTE_SKIN_ROW_NAME = "Note Skin Select";

        private GameObject _noteSkinRow;
        private GameObject _themeRow;
        private TMP_Dropdown _noteSkinDropdown;

        // Index 0 = null (the theme's notes)
        private readonly List<string> _noteSkinsByIndex = new();

        private bool EnsureNoteSkinRow()
        {
            if (_noteSkinRow != null) return true;
            if (_themeDropdown == null || _sidebarContent == null) return false;

            // The theme dropdown's ancestor that is a direct child of the sidebar content is the whole row
            var row = _themeDropdown.transform;
            while (row.parent != null && row.parent != _sidebarContent.transform)
            {
                row = row.parent;
            }

            if (row.parent == null) return false;

            _themeRow = row.gameObject;
            _noteSkinRow = Instantiate(_themeRow, row.parent);
            _noteSkinRow.name = NOTE_SKIN_ROW_NAME;
            _noteSkinRow.transform.SetSiblingIndex(row.GetSiblingIndex() + 1);

            var label = _noteSkinRow.transform.Find("Option Name");
            if (label != null && label.TryGetComponent<TextMeshProUGUI>(out var labelText))
            {
                labelText.text = Localize.Key("Menu.ProfileList.NoteSkin").ToUpperInvariant();
            }

            _noteSkinDropdown = _noteSkinRow.GetComponentInChildren<TMP_Dropdown>(true);

            // Replace the copied event: its persistent listener would call ChangeTheme
            _noteSkinDropdown.onValueChanged = new TMP_Dropdown.DropdownEvent();
            _noteSkinDropdown.onValueChanged.AddListener(ChangeNoteSkin);

            return true;
        }

        private void PopulateNoteSkinOptions()
        {
            if (!EnsureNoteSkinRow()) return;

            NoteSkinManager.Rescan();

            _noteSkinsByIndex.Clear();
            _noteSkinDropdown.options.Clear();

            _noteSkinsByIndex.Add(null);
            _noteSkinDropdown.options.Add(new($"<color=#1CCFFF>{Localize.Key("Menu.ProfileList.NoteSkinTheme")}</color>"));

            foreach (var name in NoteSkinManager.SkinNames)
            {
                _noteSkinsByIndex.Add(name);
                _noteSkinDropdown.options.Add(new(NoteSkinManager.IsBuiltIn(name)
                    ? $"{name} <alpha=#60>{Localize.Key("Menu.ProfileList.NoteSkinExample")}"
                    : name));
            }

            if (_profile != null)
            {
                UpdateNoteSkinValue();
            }
        }

        private void UpdateNoteSkinValue()
        {
            if (_noteSkinDropdown == null || _profile == null) return;

            var selected = NoteSkinManager.GetSelection(_profile.Id);
            int index = selected == null ? 0 : _noteSkinsByIndex.FindIndex(i => i != null &&
                string.Equals(i, selected, System.StringComparison.OrdinalIgnoreCase));

            if (index < 0)
            {
                // The chosen folder is gone: show it, so the choice isn't silently lost
                _noteSkinsByIndex.Add(selected);
                _noteSkinDropdown.options.Add(new(
                    $"{selected} <alpha=#60>{Localize.Key("Menu.ProfileList.NoteSkinMissing")}"));
                index = _noteSkinsByIndex.Count - 1;
            }

            _noteSkinDropdown.SetValueWithoutNotify(index);
            _noteSkinDropdown.RefreshShownValue();
        }

        private void UpdateNoteSkinRowVisibility()
        {
            if (_noteSkinRow == null || _themeRow == null || _profile == null) return;

            // Pro keys notes aren't skinnable
            _noteSkinRow.SetActive(_themeRow.activeSelf && _profile.GameMode != GameMode.ProKeys);
        }

        private void ChangeNoteSkin(int index)
        {
            if (_profile == null || index < 0 || index >= _noteSkinsByIndex.Count) return;

            NoteSkinManager.SetSelection(_profile.Id, _noteSkinsByIndex[index]);
        }
    }
}
