#:property TargetFramework=net10.0-windows
#:property UseWindowsForms=true
#:property OutputType=Exe
#:property PublishAot=false

// Generates src/RegLens.App/Assets/RegLens.ico (PNG-compressed frames, 16-256 px) from a vector drawing.
// GDI+ is used (rather than WPF) so the tool also works in non-interactive sessions.
// Usage (from the repository root): dotnet run tools/MakeIcon.cs
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

var output = args.Length > 0 ? args[0] : Path.Combine("src", "RegLens.App", "Assets", "RegLens.ico");
int[] sizes = [16, 20, 24, 32, 40, 48, 64, 256];
var images = sizes.Select(Render).ToList();

using var ms = new MemoryStream();
using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true))
{
    w.Write((ushort)0);
    w.Write((ushort)1);
    w.Write((ushort)sizes.Length);
    var offset = 6 + 16 * sizes.Length;
    for (var i = 0; i < sizes.Length; i++)
    {
        var dim = (byte)(sizes[i] >= 256 ? 0 : sizes[i]);
        w.Write(dim); w.Write(dim); w.Write((byte)0); w.Write((byte)0);
        w.Write((ushort)1); w.Write((ushort)32);
        w.Write((uint)images[i].Length); w.Write((uint)offset);
        offset += images[i].Length;
    }
    foreach (var img in images) w.Write(img);
}
Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
File.WriteAllBytes(output, ms.ToArray());
Console.WriteLine($"Wrote {output} ({ms.Length} bytes)");

static byte[] Render(int size)
{
    var s = size / 32f;
    using var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
    using (var g = Graphics.FromImage(bmp))
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.Clear(Color.Transparent);

        using var blue = new SolidBrush(Color.FromArgb(0x1F, 0x5F, 0xAD));
        using var light = new SolidBrush(Color.FromArgb(0xA9, 0xCB, 0xF0));
        using var white = new SolidBrush(Color.White);
        using var glass = new SolidBrush(Color.FromArgb(0xF0, 0xFF, 0xFF, 0xFF));
        using var dark = new Pen(Color.FromArgb(0x26, 0x26, 0x26), 2.4f * s);
        using var handle = new Pen(Color.FromArgb(0x26, 0x26, 0x26), 3.4f * s) { StartCap = LineCap.Round, EndCap = LineCap.Round };

        // A key/value table...
        using (var body = RoundedRect(new RectangleF(1 * s, 2 * s, 26 * s, 24 * s), 2 * s)) g.FillPath(blue, body);
        for (var row = 0; row < 4; row++)
        {
            var y = (6 + row * 5) * s;
            g.FillRectangle(light, 4 * s, y, 5 * s, 3 * s);
            g.FillRectangle(white, 11 * s, y, 13 * s, 3 * s);
        }
        // ...under a lens.
        g.DrawLine(handle, 25.5f * s, 25.5f * s, 30f * s, 30f * s);
        g.FillEllipse(glass, 15 * s, 15 * s, 12 * s, 12 * s);
        g.DrawEllipse(dark, 15 * s, 15 * s, 12 * s, 12 * s);
    }
    using var stream = new MemoryStream();
    bmp.Save(stream, ImageFormat.Png);
    return stream.ToArray();
}

static GraphicsPath RoundedRect(RectangleF r, float radius)
{
    var d = radius * 2;
    var path = new GraphicsPath();
    path.AddArc(r.Left, r.Top, d, d, 180, 90);
    path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
    path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
    path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
    path.CloseFigure();
    return path;
}
