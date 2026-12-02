using System;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace StardewMCP.Agent;

/// <summary>
/// The game's own box textures as PNG files for the overlay's <c>?player=pN</c> strip, so it draws the real dialogue box
/// instead of an imitation. The pixels are read from the player's loaded menu texture at run time (<see cref="GameUiTextures"/>);
/// no game image ships with the mod. Works on the top <see cref="SheetWidth"/> x <see cref="SheetHeight"/> of
/// <c>Maps/MenuTiles</c> as RGBA bytes. Game-free (unit tests).
/// </summary>
public static class UiImages
{
    /// <summary>The part of the menu texture read: the dialogue box tiles (0,0)-(256,256) and the small menu box at (0,256).</summary>
    public const int SheetWidth = 256, SheetHeight = 320;

    /// <summary>Size of <see cref="DialogueBox"/>: a 9-slice with 64 px slices.</summary>
    public const int BoxSize = 192, BoxSlice = 64;

    /// <summary>Size of <see cref="MenuBox"/>: a 9-slice with 20 px slices (what <c>IClickableMenu.drawTextureBox</c> draws).</summary>
    public const int MenuBoxSize = 60, MenuBoxSlice = 20;

    /// <summary>
    /// <c>Game1.drawDialogueBox</c> as one image: the fill tile (64,128) stretched over the box 28 px in from the edge, then
    /// the four corner tiles and four edge tiles of 64 px on top. Stretching the middle row and column gives any size.
    /// </summary>
    public static byte[] DialogueBox(byte[] sheet)
    {
        Check(sheet);
        var box = new byte[BoxSize * BoxSize * 4];
        const int inset = 28, fill = BoxSize - 2 * inset;
        for (int y = 0; y < fill; y++)
            for (int x = 0; x < fill; x++)
                Copy(sheet, 64 + x * 64 / fill, 128 + y * 64 / fill, box, BoxSize, inset + x, inset + y, blend: false);
        // (box column, box row) <- (sheet x, sheet y) of the frame tiles; the middle is the fill
        int[,] tiles = { { 0, 0, 0, 0 }, { 1, 0, 128, 0 }, { 2, 0, 192, 0 }, { 0, 1, 0, 128 },
                         { 2, 1, 192, 128 }, { 0, 2, 0, 192 }, { 1, 2, 128, 192 }, { 2, 2, 192, 192 } };
        for (int t = 0; t < tiles.GetLength(0); t++)
            for (int y = 0; y < 64; y++)
                for (int x = 0; x < 64; x++)
                    Copy(sheet, tiles[t, 2] + x, tiles[t, 3] + y, box, BoxSize, tiles[t, 0] * 64 + x, tiles[t, 1] * 64 + y, blend: true);
        return box;
    }

    /// <summary>The small menu box at (0,256,60,60), the game's frame for tooltips and small menus.</summary>
    public static byte[] MenuBox(byte[] sheet)
    {
        Check(sheet);
        var box = new byte[MenuBoxSize * MenuBoxSize * 4];
        for (int y = 0; y < MenuBoxSize; y++)
            for (int x = 0; x < MenuBoxSize; x++)
                Copy(sheet, x, 256 + y, box, MenuBoxSize, x, y, blend: false);
        return box;
    }

    /// <summary>Textures the game loads have premultiplied alpha; a PNG stores it straight.</summary>
    public static void Unpremultiply(byte[] rgba)
    {
        for (int i = 0; i < rgba.Length; i += 4)
        {
            int a = rgba[i + 3];
            if (a is 0 or 255) continue;
            for (int c = 0; c < 3; c++) rgba[i + c] = (byte)Math.Min(255, rgba[i + c] * 255 / a);
        }
    }

    /// <summary>An 8-bit RGBA PNG of <paramref name="rgba"/> (row by row, no filter).</summary>
    public static byte[] Png(int width, int height, byte[] rgba)
    {
        if (rgba.Length != width * height * 4) throw new ArgumentException("rgba must hold width * height pixels", nameof(rgba));
        var png = new MemoryStream();
        png.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        var header = new byte[13];
        BigEndian(header, 0, width);
        BigEndian(header, 4, height);
        header[8] = 8;  // bits per channel
        header[9] = 6;  // RGBA
        Chunk(png, "IHDR", header);
        var rows = new MemoryStream();
        for (int y = 0; y < height; y++)
        {
            rows.WriteByte(0);
            rows.Write(rgba, y * width * 4, width * 4);
        }
        var packed = new MemoryStream();
        using (var z = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true)) rows.WriteTo(z);
        Chunk(png, "IDAT", packed.ToArray());
        Chunk(png, "IEND", Array.Empty<byte>());
        return png.ToArray();
    }

    private static void Check(byte[] sheet)
    {
        if (sheet.Length != SheetWidth * SheetHeight * 4)
            throw new ArgumentException($"sheet must be {SheetWidth}x{SheetHeight} RGBA", nameof(sheet));
    }

    /// <summary>One pixel from the sheet into a box; <paramref name="blend"/> lays it over what is there (straight alpha).</summary>
    private static void Copy(byte[] sheet, int sx, int sy, byte[] box, int boxWidth, int bx, int by, bool blend)
    {
        int s = (sy * SheetWidth + sx) * 4, d = (by * boxWidth + bx) * 4;
        int a = sheet[s + 3];
        if (!blend || a == 255 || box[d + 3] == 0)
        {
            if (blend && a == 0) return;
            Buffer.BlockCopy(sheet, s, box, d, 4);
            return;
        }
        if (a == 0) return;
        int under = box[d + 3] * (255 - a) / 255, outA = a + under;
        for (int c = 0; c < 3; c++) box[d + c] = (byte)((sheet[s + c] * a + box[d + c] * under) / outA);
        box[d + 3] = (byte)outA;
    }

    private static void Chunk(Stream png, string type, byte[] data)
    {
        var len = new byte[4];
        BigEndian(len, 0, data.Length);
        png.Write(len);
        var body = new byte[4 + data.Length];
        Encoding.ASCII.GetBytes(type, 0, 4, body, 0);
        Buffer.BlockCopy(data, 0, body, 4, data.Length);
        png.Write(body);
        var crc = new byte[4];
        BigEndian(crc, 0, (int)Crc32(body));
        png.Write(crc);
    }

    private static void BigEndian(byte[] b, int at, int v)
    {
        b[at] = (byte)(v >> 24); b[at + 1] = (byte)(v >> 16); b[at + 2] = (byte)(v >> 8); b[at + 3] = (byte)v;
    }

    private static uint Crc32(byte[] data)
    {
        uint c = 0xFFFFFFFF;
        foreach (var b in data)
        {
            c ^= b;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
        }
        return ~c;
    }
}
