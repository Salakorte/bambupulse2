using System.Windows;
using System.Windows.Media;

namespace BambuPulse.App.Controls;

public sealed class PrinterIllustration : FrameworkElement
{
    public static readonly DependencyProperty ModelProperty = Register(nameof(Model), "");
    public static readonly DependencyProperty ProgressProperty = Register(nameof(Progress), 0d);
    public static readonly DependencyProperty ToolPositionProperty = Register(nameof(ToolPosition), 0.5d);
    public static readonly DependencyProperty AccentProperty = Register<Brush>(nameof(Accent), Brushes.MediumAquamarine);
    public static readonly DependencyProperty AccentSurfaceProperty = Register<Brush>(nameof(AccentSurface), Brushes.Teal);

    public string Model { get => (string)GetValue(ModelProperty); set => SetValue(ModelProperty, value); }
    public double Progress { get => (double)GetValue(ProgressProperty); set => SetValue(ProgressProperty, value); }
    public double ToolPosition { get => (double)GetValue(ToolPositionProperty); set => SetValue(ToolPositionProperty, value); }
    public Brush Accent { get => (Brush)GetValue(AccentProperty); set => SetValue(AccentProperty, value); }
    public Brush AccentSurface { get => (Brush)GetValue(AccentSurfaceProperty); set => SetValue(AccentSurfaceProperty, value); }

    internal bool HasP1sEnclosure => Model == "P1S";

    private const double NozzleZ = 68;
    private const double PartFront = 24;
    private const double PartBack = 47;
    private const double PartLeft = 25;
    private const double PartRight = 68;

    private static readonly Brush Shadow = Paint(0x191D22, 110);
    private static readonly Brush Panel = Paint(0x343A40);
    private static readonly Brush SidePanel = Paint(0x292F35);
    private static readonly Brush Lid = Paint(0x454D54);
    private static readonly Brush LidGlass = Paint(0x242D34);
    private static readonly Brush BackWall = Paint(0x1A2229);
    private static readonly Brush Floor = Paint(0x151B21);
    private static readonly Brush Glass = Paint(0x223B48, 35);
    private static readonly Brush Reflection = Paint(0xAFDCE8, 30);
    private static readonly Brush Deck = Paint(0x5E5645);
    private static readonly Brush DeckEdge = Paint(0x413B31);
    private static readonly Brush DeckBacking = Paint(0x252A2E);
    private static readonly Brush Lcd = Paint(0xA4B89B);
    private static readonly Brush Nozzle = Paint(0xD7AB6C);
    private static readonly Pen Bevel = Line(0x727E87, 0.85);
    private static readonly Pen Trim = Line(0x525E67, 0.85);
    private static readonly Pen Rails = Line(0x707D86, 1.3);
    private static readonly Pen Pale = Line(0xA0ACB4, 1);
    private static readonly Pen Dark = Line(0x191F26, 0.8);
    private static readonly Pen BedPattern = Line(0x9B9076, 0.50);
    private static readonly Pen PanelInset = Line(0x181E25, 1);
    private static readonly Pen LcdInk = Line(0x536653, 0.55);

    private static readonly Geometry ChamberOpening = Front(8, 92, 9, 99);
    private static readonly Drawing CaseDrawing = Record(DrawCase);
    private static readonly Drawing FrameDrawing = Record(DrawFrame);
    private static readonly Drawing DoorDrawing = Record(DrawDoor);

    private static DependencyProperty Register<T>(string name, T initial) =>
        DependencyProperty.Register(name, typeof(T), typeof(PrinterIllustration),
            new FrameworkPropertyMetadata(initial, FrameworkPropertyMetadataOptions.AffectsRender));

    // X is the front edge, Y is depth and Z is vertical. The whole scene shares these axes.
    private static Point Project(double x, double y, double z) =>
        new(24 + 0.87 * x + 0.34 * y, 129 + 0.087 * x - 0.235 * y - 0.88 * z);

    internal static (double Bed, double PartTop) BuildHeights(double fraction)
    {
        var result = Math.Clamp(double.IsFinite(fraction) ? fraction : 0, 0, 1);
        const double clearance = 0.8;
        return (NozzleZ - clearance - (9 + 42 * result), NozzleZ - clearance);
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawEllipse(Shadow, null, new Point(80, 134), 62, 8);
        if (HasP1sEnclosure)
        {
            dc.DrawDrawing(CaseDrawing);
            dc.PushClip(ChamberOpening);
            DrawInterior(dc);
            dc.Pop();
            dc.DrawDrawing(DoorDrawing);
        }
        else
        {
            dc.DrawDrawing(FrameDrawing);
            DrawInterior(dc);
        }
    }

    private static void DrawCase(DrawingContext dc)
    {
        dc.DrawGeometry(Lid, Bevel, Horizontal(0, 100, 0, 72, 117));
        dc.DrawGeometry(LidGlass, Trim, Horizontal(5, 95, 5, 67, 117.15));
        dc.DrawGeometry(SidePanel, Bevel, Side(100, 0, 72, 0, 117));
        dc.DrawGeometry(Panel, Trim, Side(100.15, 7, 65, 6, 109));
        for (var height = 15; height <= 25; height += 3)
            dc.DrawLine(Trim, Project(100.2, 46, height), Project(100.2, 63, height));

        dc.DrawGeometry(Panel, Bevel, Front(0, 100, 0, 117));
        dc.DrawGeometry(Floor, PanelInset, Front(8, 92, 9, 99));
    }

    private static void DrawFrame(DrawingContext dc)
    {
        dc.DrawGeometry(Panel, Trim, Front(0, 100, 0, 8));
        dc.DrawGeometry(SidePanel, Trim, Side(100, 0, 72, 0, 8));
        dc.DrawGeometry(Panel, Trim, Horizontal(0, 100, 0, 72, 8));
        dc.DrawGeometry(Panel, Bevel, Front(0, 6, 7, 111));
        dc.DrawGeometry(Panel, Bevel, Side(100, 65, 72, 7, 111));
        dc.DrawGeometry(Panel, Bevel, Horizontal(0, 100, 0, 5, 111));
        dc.DrawGeometry(Panel, Bevel, Horizontal(95, 100, 5, 72, 111));
    }

    private void DrawInterior(DrawingContext dc)
    {
        if (HasP1sEnclosure)
        {
            dc.DrawGeometry(BackWall, Dark, Front(2, 98, 1, 110, 70));
            dc.DrawGeometry(Floor, Dark, Horizontal(2, 98, 2, 70, 1));
            dc.DrawLine(Rails, Project(13, 64, 3), Project(13, 64, 112));
            dc.DrawLine(Rails, Project(80, 64, 3), Project(80, 64, 112));
        }

        var (bed, partTop) = BuildHeights(Progress);
        const double bedLeft = 10, bedRight = 84, bedFront = 8, bedBack = 60;
        dc.DrawGeometry(DeckBacking, Dark, Front(bedLeft, bedRight, bed - 4, bed, bedFront));
        dc.DrawGeometry(DeckEdge, Trim, Side(bedRight, bedFront, bedBack, bed - 4, bed));
        dc.DrawGeometry(Deck, BedPattern, Horizontal(bedLeft, bedRight, bedFront, bedBack, bed));

        for (var x = 18; x < bedRight; x += 8)
            dc.DrawLine(BedPattern, Project(x, bedFront, bed), Project(x, bedBack, bed));
        for (var y = 16; y < bedBack; y += 8)
            dc.DrawLine(BedPattern, Project(bedLeft, y, bed), Project(bedRight, y, bed));

        var layerPen = new Pen(Accent, 0.55);
        var edge = new Pen(Accent, 0.85);
        dc.DrawGeometry(AccentSurface, edge, Front(PartLeft, PartRight, bed, partTop, PartFront));
        dc.DrawGeometry(AccentSurface, edge, Side(PartRight, PartFront, PartBack, bed, partTop));
        dc.DrawGeometry(Accent, edge, Horizontal(PartLeft, PartRight, PartFront, PartBack, partTop));
        for (var layer = bed + 4; layer < partTop - 1; layer += 4)
        {
            dc.DrawLine(layerPen, Project(PartLeft, PartFront, layer), Project(PartRight, PartFront, layer));
            dc.DrawLine(layerPen, Project(PartRight, PartFront, layer), Project(PartRight, PartBack, layer));
        }

        const double headDepth = 29;
        var headX = PartLeft + 7 + (PartRight - PartLeft - 14) * ToolPosition;
        dc.DrawLine(Rails, Project(7, headDepth, NozzleZ + 17), Project(92, headDepth, NozzleZ + 17));
        dc.DrawGeometry(SidePanel, Bevel, Side(headX + 9, headDepth - 5, headDepth + 4, NozzleZ + 6, NozzleZ + 23));
        dc.DrawGeometry(Panel, Pale, Front(headX - 9, headX + 9, NozzleZ + 6, NozzleZ + 23, headDepth - 5));
        dc.DrawEllipse(LidGlass, Trim, Project(headX, headDepth - 5, NozzleZ + 14), 3.8, 3.8);
        var tip = Project(headX, headDepth, NozzleZ);
        dc.DrawGeometry(Nozzle, Dark, Polygon(Project(headX - 2.3, headDepth, NozzleZ + 6),
            Project(headX + 2.3, headDepth, NozzleZ + 6), tip));
    }

    private static void DrawDoor(DrawingContext dc)
    {
        dc.DrawGeometry(Glass, Bevel, Front(8, 92, 9, 99));
        dc.DrawGeometry(Reflection, null, Polygon(Project(11, 0, 97), Project(31, 0, 97),
            Project(11, 0, 66)));
        dc.DrawGeometry(Reflection, null, Polygon(Project(52, 0, 11), Project(64, 0, 11),
            Project(91, 0, 62), Project(91, 0, 76)));
        dc.DrawLine(Pale, Project(86, 0, 54), Project(86, 0, 68));
        dc.DrawGeometry(LidGlass, Trim, Front(7, 49, 101, 114));
        dc.DrawGeometry(Lcd, Dark, Front(10, 35, 104, 111));
        dc.DrawLine(LcdInk, Project(13, 0, 108), Project(32, 0, 108));
        dc.DrawLine(LcdInk, Project(13, 0, 106), Project(26, 0, 106));
        dc.DrawEllipse(Panel, Pale, Project(42, 0, 107.5), 3.1, 3.1);
        dc.DrawLine(Trim, Project(78, 0, 103), Project(91, 0, 103));
    }

    private static Geometry Front(double left, double right, double bottom, double top, double y = 0) =>
        Polygon(Project(left, y, bottom), Project(right, y, bottom), Project(right, y, top), Project(left, y, top));

    private static Geometry Side(double x, double front, double back, double bottom, double top) =>
        Polygon(Project(x, front, bottom), Project(x, back, bottom), Project(x, back, top), Project(x, front, top));

    private static Geometry Horizontal(double left, double right, double front, double back, double z) =>
        Polygon(Project(left, front, z), Project(right, front, z), Project(right, back, z), Project(left, back, z));

    private static Geometry Polygon(Point first, params Point[] rest)
    {
        var result = new StreamGeometry();
        using (var path = result.Open())
        {
            path.BeginFigure(first, true, true);
            path.PolyLineTo(rest, true, false);
        }
        result.Freeze();
        return result;
    }

    private static Drawing Record(Action<DrawingContext> draw)
    {
        var drawing = new DrawingGroup();
        using (var context = drawing.Open()) draw(context);
        drawing.Freeze();
        return drawing;
    }

    private static Brush Paint(int rgb, byte opacity = 255)
    {
        var brush = new SolidColorBrush(Color.FromArgb(opacity, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        brush.Freeze();
        return brush;
    }

    private static Pen Line(int rgb, double width)
    {
        var pen = new Pen(Paint(rgb), width);
        pen.Freeze();
        return pen;
    }
}
