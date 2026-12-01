using UnityEngine;
using UnityEngine.Assertions;

namespace YARG.Menu
{
    public class MenuObject : MonoBehaviour
    {
        [field: SerializeField]
        public MenuManager.Menu Menu { get; private set; }

        [field: SerializeField]
        public bool HideBelow { get; private set; } = true;

        /// <summary>For menus built in code. Call before the object is first activated.</summary>
        public void Initialize(MenuManager.Menu menu, bool hideBelow)
        {
            Menu = menu;
            HideBelow = hideBelow;
        }

        private void Start()
        {
            Assert.AreNotEqual(Menu, MenuManager.Menu.None);
        }

        public void CloseMenu()
        {
            MenuManager.Instance.PopMenu();
        }
    }
}