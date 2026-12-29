using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using System.Globalization;

namespace Audion.Print;

public class Preview : Control
{
    public Sheet? Sheet;
    public Variant? Variant;
    public Request? Input;
    public Action<decimal[]>? Changed;
    public Bitmap? Photo;
    public bool Snap50;
    public bool ReadOnly;
    public int Highlight=-1;
    internal Box? RepairRegion;
    Rect image;
    int drag = -1;
    decimal next;
    static IBrush Ink(string hex) => Brush.Parse(hex);
    static void Caption(DrawingContext c, string text, double x, double y, string color = "#AFC0D1", double size = 12)
    {
        var t = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI", FontStyle.Normal, FontWeight.SemiBold), size, Ink(color));
        c.DrawText(t, new Point(x - t.Width / 2, y - t.Height / 2));
    }
    double Px(decimal x) => image.Left + image.Width * (double)(x / Variant!.Across);
    int At(Point p) => ReadOnly || Variant == null || !image.Contains(p) ? -1 :
        Array.FindIndex(Variant.Centres, x => Math.Abs(Px(x) - p.X) <= 12);
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        drag = At(e.GetPosition(this));
        if (drag < 0) return;
        next = Variant!.Centres[drag];
        e.Pointer.Capture(this); e.Handled = true;
    }
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var p = e.GetPosition(this);
        Cursor = drag >= 0 || At(p) >= 0 ? new Cursor(StandardCursorType.SizeWestEast) : Cursor.Default;
        if (drag < 0 || Variant == null || Input == null) return;
        if (image.Width > 0) next = Layout.DragSeam(Variant, drag, Input, (decimal)((p.X - image.X) / image.Width) * Variant.Across, Snap50);
        InvalidateVisual();
    }
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (drag < 0 || Variant == null) return;
        var centres = Variant.Centres.ToArray();
        centres[drag] = next; drag = -1;
        e.Pointer.Capture(null);
        Changed?.Invoke(centres);
        InvalidateVisual();
    }
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        drag = -1; InvalidateVisual(); base.OnPointerCaptureLost(e);
    }

    public override void Render(DrawingContext c)
    {
        double w = Bounds.Width, h = Bounds.Height;
        c.DrawRectangle(Ink("#10161D"), null, new Rect(0, 0, w, h));
        for (double x = 12; x < w; x += 20)
            for (double y = 12; y < h; y += 20) c.DrawEllipse(Ink("#293440"), null, new Point(x, y), .85, .85);
        if (Sheet is not { } s || (RepairRegion==null && (Variant==null || Input==null)) || w < 130 || h < 160)
        {
            Caption(c, "Нет раскладки", w / 2, h / 2);
            return;
        }
        var across=Variant?.Across??s.Bounds.Width;
        var along=Variant?.Along??s.Bounds.Height;
        bool rotated=Variant?.Rotated==true;
        double scale = Math.Min((w - 92) / (double)across, (h - (RepairRegion==null?108:56)) / (double)along);
        double width = scale * (double)across, height = scale * (double)along;
        image = new Rect((w - width) / 2, (h - height) / 2 + 4, width, height);
        var r = image;
        c.DrawRectangle(Brushes.White, null, r);
        var b = s.Bounds;
        using (c.PushTransform(rotated ?
            new Matrix(0, 1, -1, 0, r.Right, r.Top) : Matrix.CreateTranslation(r.X, r.Y)))
        {
            var page = new Rect(0, 0, rotated ? r.Height : r.Width, rotated ? r.Width : r.Height);
            Rect Local(Box f) => new((double)((f.X - b.X) / b.Width) * page.Width, (double)((f.Y - b.Y) / b.Height) * page.Height,
                (double)(f.Width / b.Width) * page.Width, (double)(f.Height / b.Height) * page.Height);
            if (Photo != null) c.DrawImage(Photo, page);
            else
            {
                foreach (var map in s.MapFrames) c.DrawRectangle(Ink("#DFEAF2"), new Pen(Ink("#8194A4")), Local(map));
                c.DrawRectangle(null, new Pen(Ink("#23303E")), Local(s.Frame));
            }
            if (s.Stamp != null) c.DrawRectangle(Ink("#40FFAB26"), new Pen(Ink("#D28A00"), 1.6), Local(s.Stamp));
            if(RepairRegion is {} region)
            {
                var area=Local(region);
                using(c.PushOpacity(.75))
                {
                    var shade=Ink("#10161D");
                    if(region.X>b.X)c.DrawRectangle(shade,null,new Rect(0,0,area.Left,page.Height));
                    if(region.Right<b.Right)c.DrawRectangle(shade,null,new Rect(area.Right,0,page.Width-area.Right,page.Height));
                    if(region.Y>b.Y)c.DrawRectangle(shade,null,new Rect(0,0,page.Width,area.Top));
                    if(region.Bottom<b.Bottom)c.DrawRectangle(shade,null,new Rect(0,area.Bottom,page.Width,page.Height-area.Bottom));
                }
                c.DrawRectangle(Ink("#4826E7AC"),new Pen(Ink("#26E7AC"),2),area);
                Caption(c,"Область допечатки на исходном листе",page.Width/2,-16,"#73DBBF");
                Caption(c,$"{b.Width:0.##} × {b.Height:0.##} мм",page.Width/2,page.Bottom+14);
                return;
            }
        }
        var v=Variant!;
        var req=Input!;
        if(ReadOnly && Highlight>=0 && Highlight<v.Parts.Length)
        {
            var selected=v.Parts[Highlight];
            var left=Px(selected.Start);
            var right=Px(selected.End);
            if(left>r.Left)c.DrawRectangle(Ink("#C010161D"),null,new Rect(r.Left,r.Top,left-r.Left,r.Height));
            if(right<r.Right)c.DrawRectangle(Ink("#C010161D"),null,new Rect(right,r.Top,r.Right-right,r.Height));
            c.DrawRectangle(null,new Pen(Ink("#26E7AC"),3),new Rect(left,r.Top,right-left,r.Height));
        }
        c.DrawRectangle(null, new Pen(Ink("#ADBBCB"), 1), r);
        Caption(c, $"{v.Across:N0} мм", w / 2, r.Top - 34);
        using (c.PushTransform(Matrix.CreateRotation(-Math.PI / 2) * Matrix.CreateTranslation(r.Left - 21, r.Center.Y)))
            Caption(c, $"{v.Along:N0} мм", 0, 0);
        var p = new Pen(Ink("#496073"));
        for (int i = 0; i < v.Parts.Length; i++)
        {
            decimal Centre(int n) => n == drag ? next : v.Centres[n];
            double a = i == 0 ? r.Left : Px(Centre(i - 1)), z = i == v.Parts.Length - 1 ? r.Right : Px(Centre(i));
            string color = i % 2 == 0 ? "#80CBFF" : "#73DBBF";
            c.DrawLine(new Pen(Ink(color), 2.5), new Point(a + 1, r.Top - 5), new Point(z - 1, r.Top - 5));
            c.DrawLine(p, new Point(a + 1, r.Bottom + 8), new Point(z - 1, r.Bottom + 8));
            decimal stripWidth = (i == v.Parts.Length - 1 ? v.Across : Centre(i) + req.Overlap / 2) - (i == 0 ? 0 : Centre(i - 1) - req.Overlap / 2);
            if (z - a > 52) Caption(c, $"{stripWidth:0}", (a + z) / 2, r.Bottom + 23, color);
        }
        for (int i = 0; i < v.Centres.Length; i++)
        {
            decimal centre = i == drag ? next : v.Centres[i];
            double x = Px(centre), o = (double)req.Overlap * scale;
            if (o > 0) c.DrawRectangle(Ink("#5E1597F7"), null, new Rect(x - o / 2, r.Y, o, r.Height));
            if (i == drag)
            {
                var range = Layout.SeamRange(v, i, req);
                c.DrawRectangle(Ink("#353997F1"), null, new Rect(Px(range.Min), r.Y, Math.Max(0, Px(range.Max) - Px(range.Min)), r.Height));
            }
            c.DrawLine(new Pen(Ink("#005EAD"), 1.8, DashStyle.Dash), new Point(x, r.Top), new Point(x, r.Bottom));
            if (ReadOnly) continue;
            c.DrawRectangle(Ink("#045FAD"), new Pen(Brushes.White, 1), new Rect(x - 11, r.Center.Y - 14, 22, 28), 6, 6);
            Caption(c, "↔", x, r.Center.Y - 1, "#FFFFFF", 15);
            if (i == drag)
            {
                double tx = Math.Clamp(x, 52, w - 52);
                c.DrawRectangle(Ink("#14344D"), null, new Rect(tx - 47, r.Center.Y - 48, 94, 26), 5, 5);
                Caption(c, $"{centre + req.Overlap / 2 - v.Parts[i].Start:0.#} мм", tx, r.Center.Y - 35, "#FFFFFF");
            }
        }
    }
}