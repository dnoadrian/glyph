// Measures how much light every glyph really puts on screen: each character is drawn with
// the same font, weight and cell size as the wallpaper renderer, and its ink is averaged.
// The preview uses this table so the scaled-down image matches the real screen.
using System.Runtime.InteropServices;
using Glyph.Core;

namespace Glyph.Tui;

static unsafe class GlyphCover
{
    [DllImport("gdi32")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32")] static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFO bi, uint u, out IntPtr bits, IntPtr s, uint o);
    [DllImport("gdi32")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32")] static extern bool DeleteObject(IntPtr o);
    [DllImport("gdi32", CharSet = CharSet.Unicode)] static extern IntPtr CreateFont(int h, int w, int e, int o, int weight, uint i, uint u, uint s, uint cs, uint op, uint cp, uint q, uint pf, string face);
    [DllImport("gdi32")] static extern uint SetTextColor(IntPtr dc, uint c);
    [DllImport("gdi32")] static extern int SetBkMode(IntPtr dc, int m);
    [DllImport("gdi32", CharSet = CharSet.Unicode)] static extern bool TextOut(IntPtr dc, int x, int y, string s, int n);
    [DllImport("gdi32", CharSet = CharSet.Unicode)] static extern bool GetTextExtentPoint32(IntPtr dc, string s, int n, out SIZE sz);
    [DllImport("gdi32", CharSet = CharSet.Unicode)] static extern bool GetTextMetrics(IntPtr dc, out TEXTMETRIC tm);
    [DllImport("gdi32")] static extern bool GdiFlush();
    [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; }
    [StructLayout(LayoutKind.Sequential)] struct BITMAPINFOHEADER { public int biSize, biWidth, biHeight; public short biPlanes, biBitCount; public int biCompression, biSizeImage, biX, biY, biClrUsed, biClrImportant; }
    [StructLayout(LayoutKind.Sequential)] struct BITMAPINFO { public BITMAPINFOHEADER h; public int c0; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct TEXTMETRIC { public int tmHeight, tmAscent, tmDescent, tmInternalLeading, tmExternalLeading, tmAveCharWidth, tmMaxCharWidth, tmWeight, tmOverhang, tmDigitizedAspectX, tmDigitizedAspectY; public char tmFirstChar, tmLastChar, tmDefaultChar, tmBreakChar; public byte tmItalic, tmUnderlined, tmStruckOut, tmPitchAndFamily, tmCharSet; }

    // cover[code] for code = glyph index | 128 (bold); same layout as the cell data
    public static float[] Measure(int cw = Grid.CellW, int ch = Grid.CellH)
    {
        var cover = new float[256];
        try
        {
            int ng = Glyphs.Chars.Length, aw = cw * ng * 2;
            var bi = new BITMAPINFO { h = new BITMAPINFOHEADER { biSize = 40, biWidth = aw, biHeight = -ch, biPlanes = 1, biBitCount = 32 } };
            IntPtr dc = CreateCompatibleDC(IntPtr.Zero);
            IntPtr bmp = CreateDIBSection(dc, ref bi, 0, out IntPtr bits, IntPtr.Zero, 0);
            IntPtr old = SelectObject(dc, bmp);
            SetBkMode(dc, 1); SetTextColor(dc, 0xFFFFFF);
            int fontPx = (int)Math.Round(ch * 0.92);
            for (int bold = 0; bold < 2; bold++)
            {
                IntPtr font = CreateFont(-fontPx, 0, 0, 0, bold == 1 ? 700 : 400, 0, 0, 0, 0, 0, 0, 4, 1, "Consolas");
                IntPtr of = SelectObject(dc, font);
                GetTextMetrics(dc, out var tm);
                for (int i = 0; i < ng; i++)
                {
                    string s = Glyphs.Chars[i].ToString();
                    GetTextExtentPoint32(dc, s, 1, out var sz);
                    TextOut(dc, (bold * ng + i) * cw + (cw - sz.cx) / 2, (ch - tm.tmHeight) / 2, s, 1);
                }
                SelectObject(dc, of); DeleteObject(font);
            }
            GdiFlush();
            byte* p = (byte*)bits;
            for (int bold = 0; bold < 2; bold++)
                for (int i = 0; i < ng; i++)
                {
                    double sum = 0;
                    for (int y = 0; y < ch; y++)
                        for (int x = 0; x < cw; x++)
                        {
                            byte* px = p + (y * aw + (bold * ng + i) * cw + x) * 4;
                            sum += Math.Max(px[0], Math.Max(px[1], px[2]));
                        }
                    cover[i | (bold << 7)] = (float)(sum / 255.0 / (cw * ch));
                }
            SelectObject(dc, old); DeleteObject(bmp); DeleteDC(dc);
        }
        catch { return null; }
        return cover;
    }
}
