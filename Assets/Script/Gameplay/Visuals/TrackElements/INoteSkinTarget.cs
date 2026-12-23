using YARG.Themes;
using YARG.Themes.NoteSkins;

namespace YARG.Gameplay.Visuals
{
    /// <summary>
    /// A note prefab that can draw note skin images. <see cref="ThemeManager"/> calls
    /// <see cref="SetNoteSkin"/> right before <see cref="IThemeNoteCreator.SetThemeModels"/>, once per prefab.
    /// </summary>
    public interface INoteSkinTarget
    {
        /// <param name="noteSkin">The skin, or null for the theme's notes only.</param>
        /// <param name="style">The visual style the prefab is built for.</param>
        void SetNoteSkin(NoteSkin noteSkin, VisualStyle style);
    }
}
