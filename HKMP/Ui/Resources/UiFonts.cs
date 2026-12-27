#if GAME_12620
using TMProOld;
#else
using TMPro;
#endif
using UnityEngine;
using Logger = Hkmp.Logging.Logger;

namespace Hkmp.Ui.Resources;

/// <summary>
/// The font manager that stores fonts that are used in-game.
/// </summary>
internal static class UiFonts {
    /// <summary>
    /// The font used for UI.
    /// </summary>
    public static Font UIFontRegular;

    /// <summary>
    /// The font of the game's own menus, for headings.
    /// </summary>
    public static Font MenuFont;

    /// <summary>
    /// The font used for usernames above player objects.
    /// </summary>
    public static TMP_FontAsset InGameNameFont;

    /// <summary>
    /// Load the fonts by trying to find them in the game through Unity.
    /// </summary>
    public static void LoadFonts() {
        Font fallbackFont = null;
        foreach (var font in UnityEngine.Resources.FindObjectsOfTypeAll<Font>()) {
            if (!fallbackFont) {
                fallbackFont = font;
            }
            switch (font.name) {
                case "Perpetua":
                    UIFontRegular = font;
                    break;
                case "TrajanPro-Regular":
                    MenuFont = font;
                    break;
            }
        }

        foreach (var textMeshProFont in UnityEngine.Resources.FindObjectsOfTypeAll<TMP_FontAsset>()) {
            switch (textMeshProFont.name) {
                case "TrajanPro-Bold SDF":
                    InGameNameFont = textMeshProFont;
                    break;
            }
        }

        if (UIFontRegular == null) {
            Logger.Error("UI font regular is missing!");
            UIFontRegular = MenuFont ? MenuFont : fallbackFont;
        }

        if (MenuFont == null) {
            Logger.Warn("Menu font is missing, using the regular font");
            MenuFont = UIFontRegular;
        }

        if (InGameNameFont == null) {
            Logger.Error("In-game name font is missing!");
        }
    }
}
