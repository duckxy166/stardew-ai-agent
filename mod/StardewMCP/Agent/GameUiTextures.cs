using System;
using System.Threading.Tasks;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;

namespace StardewMCP.Agent;

/// <summary>
/// Serves <c>/ui/dialogue-box.png</c> and <c>/ui/menu-box.png</c>: the dialogue box and small menu box cut from the menu
/// texture the game has loaded (so a recolour mod shows up too), made into PNGs by <see cref="UiImages"/>. Read once on
/// the game thread and kept until the game loads another menu texture.
/// </summary>
internal static class GameUiTextures
{
    public const string DialogueBoxFile = "dialogue-box.png", MenuBoxFile = "menu-box.png";

    // game thread only
    private static Texture2D? _from;
    private static byte[]? _dialogueBox, _menuBox;

    /// <summary>The PNG for <paramref name="file"/>, or null while the game has no menu texture (or the name is unknown).</summary>
    public static async Task<byte[]?> Png(string file)
    {
        if (file is not (DialogueBoxFile or MenuBoxFile)) return null;
        var (box, menu) = await GameThread.Host.Run(Read, TimeSpan.FromSeconds(5));
        return file == DialogueBoxFile ? box : menu;
    }

    private static (byte[]?, byte[]?) Read()
    {
        var tex = Game1.menuTexture;
        if (tex is null || tex.IsDisposed || tex.Width < UiImages.SheetWidth || tex.Height < UiImages.SheetHeight)
            return (null, null);
        if (!ReferenceEquals(tex, _from))
        {
            var pixels = new Color[UiImages.SheetWidth * UiImages.SheetHeight];
            tex.GetData(0, new Rectangle(0, 0, UiImages.SheetWidth, UiImages.SheetHeight), pixels, 0, pixels.Length);
            var sheet = new byte[pixels.Length * 4];
            for (int i = 0; i < pixels.Length; i++)
            {
                sheet[i * 4] = pixels[i].R;
                sheet[i * 4 + 1] = pixels[i].G;
                sheet[i * 4 + 2] = pixels[i].B;
                sheet[i * 4 + 3] = pixels[i].A;
            }
            UiImages.Unpremultiply(sheet);
            _dialogueBox = UiImages.Png(UiImages.BoxSize, UiImages.BoxSize, UiImages.DialogueBox(sheet));
            _menuBox = UiImages.Png(UiImages.MenuBoxSize, UiImages.MenuBoxSize, UiImages.MenuBox(sheet));
            _from = tex;
        }
        return (_dialogueBox, _menuBox);
    }
}
