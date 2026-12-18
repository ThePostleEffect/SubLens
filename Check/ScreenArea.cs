using System;
using System.Drawing;
using System.Drawing.Imaging;
namespace SubLens;

// Display capture belongs only to the diagnostic app.
internal sealed class ScreenArea : IDisposable
{
    readonly Bitmap bitmap;
    readonly Graphics drawing;
    readonly Rectangle area;
    public Bitmap Current => bitmap;
    public ScreenArea(Rectangle rect)
    {
        area = rect;
        bitmap = new Bitmap(area.Width, area.Height, PixelFormat.Format24bppRgb);
        drawing = Graphics.FromImage(bitmap);
    }
    public Bitmap Capture()
    {
        drawing.CopyFromScreen(area.Location,Point.Empty,area.Size,CopyPixelOperation.SourceCopy);
        return bitmap;
    }
    public void Dispose() { drawing.Dispose(); bitmap.Dispose(); }
}
