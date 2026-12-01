using System.Collections.Generic;
using TMPro;
using UnityEngine;
using YARG.Localization;
using YARG.Menu.Data;
using YARG.Menu.Persistent;
using YARG.Player;

namespace YARG.Menu.ProfileList
{
    // QoL fork: "Person" row at the top of the sidebar. A person is someone whose taste the song
    // recommendations follow and can play through several instrument connections (YARG profiles).
    // The row is a runtime copy of the theme row, so the ProfileListMenu prefab is untouched.
    public partial class ProfileSidebar
    {
        private const string PERSON_ROW_NAME = "Person Select";
        private const string ACTION_COLOR    = "#1CCFFF";

        private enum PersonEntryKind
        {
            None,
            Person,
            New,
            Rename,
            Delete,
        }

        private GameObject _personRow;
        private TMP_Dropdown _personDropdown;

        private readonly List<(PersonEntryKind Kind, Person Person)> _personEntries = new();

        private bool EnsurePersonRow()
        {
            if (_personRow != null) return true;
            if (_themeDropdown == null || _sidebarContent == null) return false;

            // Same lookup as the note skin row: the theme dropdown's ancestor directly under the sidebar content
            var row = _themeDropdown.transform;
            while (row.parent != null && row.parent != _sidebarContent.transform)
            {
                row = row.parent;
            }

            if (row.parent == null) return false;

            _personRow = Instantiate(row.gameObject, row.parent);
            _personRow.name = PERSON_ROW_NAME;
            _personRow.transform.SetSiblingIndex(0);

            var label = _personRow.transform.Find("Option Name");
            if (label != null && label.TryGetComponent<TextMeshProUGUI>(out var labelText))
            {
                labelText.text = Localize.Key("Menu.ProfileList.Person").ToUpperInvariant();
            }

            _personDropdown = _personRow.GetComponentInChildren<TMP_Dropdown>(true);

            // Replace the copied event: its persistent listener would call ChangeTheme
            _personDropdown.onValueChanged = new TMP_Dropdown.DropdownEvent();
            _personDropdown.onValueChanged.AddListener(ChangePerson);

            return true;
        }

        /// <summary>Rebuilds the entries for the current connection and selects its person.</summary>
        private void UpdatePersonOptions()
        {
            if (!EnsurePersonRow() || _profile == null) return;

            var owner = PeopleStore.OwnerOf(_profile.Id);

            _personEntries.Clear();
            _personDropdown.options.Clear();

            AddPersonEntry(PersonEntryKind.None, null, ActionText(Localize.Key("Menu.ProfileList.PersonNone")));

            int selected = 0;
            foreach (var person in PeopleStore.People)
            {
                if (person == owner) selected = _personEntries.Count;
                AddPersonEntry(PersonEntryKind.Person, person, person.Name);
            }

            AddPersonEntry(PersonEntryKind.New, null, ActionText(Localize.Key("Menu.ProfileList.PersonNew")));
            if (owner != null)
            {
                AddPersonEntry(PersonEntryKind.Rename, owner,
                    ActionText(Localize.KeyFormat("Menu.ProfileList.PersonRename", owner.Name)));
                AddPersonEntry(PersonEntryKind.Delete, owner,
                    ActionText(Localize.KeyFormat("Menu.ProfileList.PersonDelete", owner.Name)));
            }

            _personDropdown.SetValueWithoutNotify(selected);
            _personDropdown.RefreshShownValue();
        }

        private static string ActionText(string text) => $"<color={ACTION_COLOR}>{text}</color>";

        private void AddPersonEntry(PersonEntryKind kind, Person person, string text)
        {
            _personEntries.Add((kind, person));
            _personDropdown.options.Add(new(text));
        }

        private void UpdatePersonRowVisibility()
        {
            // Every connection can belong to a person, whatever its instrument
            if (_personRow != null) _personRow.SetActive(true);
        }

        private void ChangePerson(int index)
        {
            if (_profile == null || index < 0 || index >= _personEntries.Count) return;

            var connectionId = _profile.Id;
            var (kind, person) = _personEntries[index];
            switch (kind)
            {
                case PersonEntryKind.None:
                    PeopleStore.Assign(connectionId, null);
                    break;
                case PersonEntryKind.Person:
                    PeopleStore.Assign(connectionId, person);
                    break;
                case PersonEntryKind.New:
                    DialogManager.Instance.ShowRenameDialog(Localize.Key("Menu.ProfileList.PersonNewTitle"), name =>
                    {
                        if (!ValidPersonName(name, null)) return;
                        PeopleStore.Assign(connectionId, PeopleStore.Create(name));
                        UpdatePersonOptions();
                    });
                    break;
                case PersonEntryKind.Rename:
                    DialogManager.Instance.ShowRenameDialog(
                        Localize.KeyFormat("Menu.ProfileList.PersonRenameTitle", person.Name), name =>
                        {
                            if (!ValidPersonName(name, person)) return;
                            PeopleStore.Rename(person, name);
                            UpdatePersonOptions();
                        });
                    break;
                case PersonEntryKind.Delete:
                    ConfirmDeletePerson(person);
                    break;
            }

            // Show the real choice again (the action entries aren't choices; a dialog refreshes it when done)
            UpdatePersonOptions();
        }

        private static bool ValidPersonName(string name, Person except)
        {
            if (string.IsNullOrWhiteSpace(name)) return false;

            if (PeopleStore.NameTaken(name.Trim(), except))
            {
                ToastManager.ToastWarning(Localize.KeyFormat("Menu.ProfileList.PersonNameTaken", name.Trim()));
                return false;
            }

            return true;
        }

        private void ConfirmDeletePerson(Person person)
        {
            var dialog = DialogManager.Instance.ShowMessage(
                Localize.KeyFormat("Menu.ProfileList.PersonDeleteTitle", person.Name),
                Localize.KeyFormat("Menu.ProfileList.PersonDeleteMessage", person.Name));
            dialog.ClearButtons();

            dialog.AddDialogButton("Menu.Common.Cancel", MenuData.Colors.BrightButton,
                () => DialogManager.Instance.ClearDialog());

            dialog.AddDialogButton("Menu.Common.Delete", MenuData.Colors.CancelButton, () =>
            {
                PeopleStore.Delete(person);
                UpdatePersonOptions();
                DialogManager.Instance.ClearDialog();
            });
        }
    }
}
