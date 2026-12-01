using System;
using System.IO;
using YARG.Localization;
using YARG.Venue;

namespace YARG.Settings.Types
{
    /// <summary>
    /// The background used by "Global Background Mode: Fixed": any file the global background folders offer.
    /// Stores the full path; shows it relative to its folder. The list is rebuilt each time it is shown.
    /// </summary>
    public class GlobalBackgroundFileSetting : DropdownSetting<string>
    {
        public override bool RefreshOnShow => true;

        public GlobalBackgroundFileSetting(string value, Action<string> onChange = null)
            : base(value ?? string.Empty, onChange, localizable: false)
        {
        }

        public override void UpdateValues()
        {
            _possibleValues.Clear();
            _possibleValues.Add(string.Empty);

            try
            {
                _possibleValues.AddRange(VenueLoader.GetGlobalBackgroundFiles());
            }
            catch (Exception)
            {
                // Settings are built before paths exist in some contexts; an empty list is fine then
            }

            // Keep a vanished file selectable so the dropdown still shows it (it falls back to shuffle)
            if (!string.IsNullOrEmpty(_value) && !_possibleValues.Contains(_value))
            {
                _possibleValues.Add(_value);
            }
        }

        public override string ValueToString(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return Localize.Key("Settings.Setting.GlobalBackgroundFixedFile.None");
            }

            return VenueLoader.GetGlobalBackgroundDisplayName(value) + (File.Exists(value) ? "" : " (missing)");
        }
    }
}
