using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using StardewMCP.Agent;
using Xunit;

public class UiImagesTests
{
    // a fake menu sheet: every 64 px tile one flat colour (R = tile column, G = tile row), alpha 255
    private static byte[] Sheet()
    {
        var s = new byte[UiImages.SheetWidth * UiImages.SheetHeight * 4];
        for (int y = 0; y < UiImages.SheetHeight; y++)
            for (int x = 0; x < UiImages.SheetWidth; x++)
            {
                int i = (y * UiImages.SheetWidth + x) * 4;
                s[i] = (byte)(x / 64 * 10); s[i + 1] = (byte)(y / 64 * 10); s[i + 2] = 7; s[i + 3] = 255;
            }
        return s;
    }

    private static (byte r, byte g) At(byte[] img, int width, int x, int y) => (img[(y * width + x) * 4], img[(y * width + x) * 4 + 1]);

    [Fact]
    public void DialogueBoxPutsTheGamesTilesInANineSlice()
    {
        var box = UiImages.DialogueBox(Sheet());
        Assert.Equal(UiImages.BoxSize * UiImages.BoxSize * 4, box.Length);
        Assert.Equal(((byte)0, (byte)0), At(box, 192, 10, 10));      // top-left corner tile (0,0)
        Assert.Equal(((byte)20, (byte)0), At(box, 192, 100, 10));    // top edge tile (128,0)
        Assert.Equal(((byte)30, (byte)0), At(box, 192, 180, 10));    // top-right corner (192,0)
        Assert.Equal(((byte)0, (byte)20), At(box, 192, 10, 100));    // left edge (0,128)
        Assert.Equal(((byte)30, (byte)30), At(box, 192, 180, 180));  // bottom-right corner (192,192)
    }

    [Fact]
    public void DialogueBoxFillShowsWhereTheFrameIsTransparent()
    {
        var sheet = Sheet();
        for (int y = 0; y < 64; y++)  // clear the inner half of the top-left corner tile
            for (int x = 32; x < 64; x++)
                sheet[(y * UiImages.SheetWidth + x) * 4 + 3] = 0;
        var box = UiImages.DialogueBox(sheet);
        Assert.Equal(((byte)10, (byte)20), At(box, 192, 40, 40));    // the fill tile (64,128)
        Assert.Equal(0, box[(10 * 192 + 40) * 4 + 3]);                // outside the 28 px inset nothing is drawn
    }

    [Fact]
    public void MenuBoxIsTheSixtyPixelBoxBelowTheDialogueTiles()
    {
        var box = UiImages.MenuBox(Sheet());
        Assert.Equal(60 * 60 * 4, box.Length);
        Assert.Equal(((byte)0, (byte)40), At(box, 60, 5, 5));
    }

    [Fact]
    public void UnpremultiplyRestoresStraightColour()
    {
        var px = new byte[] { 50, 25, 0, 128, 200, 100, 0, 255, 9, 9, 9, 0 };
        UiImages.Unpremultiply(px);
        Assert.Equal(new byte[] { 99, 49, 0, 128, 200, 100, 0, 255, 9, 9, 9, 0 }, px);
    }

    [Fact]
    public void PngHoldsThePixels()
    {
        var rgba = Enumerable.Range(0, 3 * 2 * 4).Select(i => (byte)(i * 9)).ToArray();
        var png = UiImages.Png(3, 2, rgba);
        Assert.Equal(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, png.Take(8).ToArray());
        Assert.Equal("IHDR", System.Text.Encoding.ASCII.GetString(png, 12, 4));
        Assert.Equal(3, png[19]);
        Assert.Equal(2, png[23]);
        int idat = IndexOf(png, "IDAT");
        int len = png[idat - 4] << 24 | png[idat - 3] << 16 | png[idat - 2] << 8 | png[idat - 1];
        using var z = new ZLibStream(new MemoryStream(png, idat + 4, len), CompressionMode.Decompress);
        var rows = new MemoryStream();
        z.CopyTo(rows);
        var raw = rows.ToArray();
        Assert.Equal(2 * (1 + 3 * 4), raw.Length);
        Assert.Equal(rgba.Take(12), raw.Skip(1).Take(12));
        Assert.Equal(rgba.Skip(12), raw.Skip(14));
        Assert.EndsWith("IEND", System.Text.Encoding.ASCII.GetString(png, png.Length - 8, 4));
    }

    [Fact]
    public void WrongSheetSizeIsRefused() =>
        Assert.Throws<ArgumentException>(() => UiImages.DialogueBox(new byte[16]));

    private static int IndexOf(byte[] b, string s)
    {
        var t = System.Text.Encoding.ASCII.GetBytes(s);
        for (int i = 0; i + t.Length <= b.Length; i++)
            if (b.AsSpan(i, t.Length).SequenceEqual(t)) return i;
        return -1;
    }
}
