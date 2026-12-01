using UnityEngine;

namespace YARG.Menu.Data
{
    public class MenuData : MonoSingleton<MenuData>
    {
        public static NavigationIcons NavigationIcons => Instance._navigationIcons;
        /// <summary>The menu palette, with the selected menu skin's colours applied (a copy; the asset is untouched).</summary>
        public static MenuColors Colors => YARG.Skins.MenuSkinManager.ApplyColors(Instance._colors);

        [SerializeField]
        private NavigationIcons _navigationIcons;
        [SerializeField]    
        private MenuColors _colors;
    }
}