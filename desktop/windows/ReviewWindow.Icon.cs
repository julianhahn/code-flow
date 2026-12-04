using System;
using System.Drawing;
using System.Windows.Forms;

sealed partial class ReviewWindow
{
    bool VerifyWindowIcon()
    {
        const int getIcon = 0x7f;
        var small = SendMessage(Handle, getIcon, IntPtr.Zero, IntPtr.Zero);
        var large = SendMessage(Handle, getIcon, new IntPtr(1), IntPtr.Zero);
        if (small == IntPtr.Zero || large == IntPtr.Zero) return false;
        using (var exeIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath))
        using (var windowIcon = Icon.FromHandle(large))
        using (var expected = DrawWindowIcon(exeIcon))
        using (var actual = DrawWindowIcon(windowIcon)) {
            for (int y = 0; y < actual.Height; y++)
                for (int x = 0; x < actual.Width; x++)
                    if (actual.GetPixel(x, y).ToArgb() != expected.GetPixel(x, y).ToArgb()) return false;
            return true;
        }
    }

    static Bitmap DrawWindowIcon(Icon icon)
    {
        var bitmap = new Bitmap(32, 32);
        using (var source = icon.ToBitmap())
        using (var graphics = Graphics.FromImage(bitmap)) {
            graphics.Clear(Color.White);
            graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
            graphics.DrawImage(source, new Rectangle(0, 0, bitmap.Width, bitmap.Height));
        }
        return bitmap;
    }
}
