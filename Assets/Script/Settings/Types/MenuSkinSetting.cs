using System;
using YARG.Localization;
using YARG.Skins;

namespace YARG.Settings.Types
{
    /// <summary>
    /// "Menu Skin: Default / &lt;folders in custom/menuSkins&gt;". The value is the folder name; empty is Default.
    /// The list is rebuilt each time it is shown, so new folders appear without restarting.
    /// </summary>
    public class MenuSkinSetting : DropdownSetting<string>
    {
        public override bool RefreshOnShow => true;

        public MenuSkinSetting(string value, Action<string> onChange = null)
            : base(value ?? string.Empty, onChange, localizable: false)
        {
        }

        public override void UpdateValues()
        {
            _possibleValues.Clear();
            _possibleValues.Add(string.Empty);

            try
            {
                _possibleValues.AddRange(MenuSkinManager.GetSkinNames());
            }
            catch (Exception)
            {
                // Paths may not be set up yet when settings are first constructed
            }

            if (!string.IsNullOrEmpty(_value) && !_possibleValues.Contains(_value))
            {
                _possibleValues.Add(_value);
            }
        }

        public override string ValueToString(string value)
        {
            return string.IsNullOrEmpty(value)
                ? Localize.Key("Settings.Setting.MenuSkin.Default")
                : value;
        }
    }
}
