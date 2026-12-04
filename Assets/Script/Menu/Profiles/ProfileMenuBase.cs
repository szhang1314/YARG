using YARG.Localization;
using YARG.Menu.QolKit;

namespace YARG.Menu.Profiles
{
    /// <summary>
    /// Shared base of the QoL profile menus: a <see cref="QolListScreen"/> (stock header, list and sidebar,
    /// built in code from the stock pieces) plus the Menu.Profiles localization helpers.
    /// </summary>
    public abstract class ProfileMenuBase : QolListScreen
    {
        protected static string Key(string key) => Localize.Key("Menu.Profiles." + key);

        protected static string KeyFormat(string key, params object[] args) =>
            string.Format(Localize.Key("Menu.Profiles." + key), args);

        /// <summary>"◀ Value ▶" for rows that Left/Right change.</summary>
        protected static string Cycler(string label, string value) =>
            KeyFormat("Cycler", label, value);
    }
}
