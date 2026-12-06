#:property TargetFramework=net10.0-windows
#:property UseWPF=true
#:property PublishAot=false
#:property PublishTrimmed=false
// Part of `node tools/icon-font/icons.mjs`: reads the icons (SVG path data on a 24 grid), widens each "line" with a
// round pen of W, joins it with the "solid" parts into one outline, moves it into the font's em (y up) and writes the
// contours as lines and cubic curves for build.py.
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;

var input = JsonDocument.Parse(File.ReadAllText(args[0])).RootElement;
double w = input.GetProperty("W").GetDouble(), x0 = input.GetProperty("x0").GetDouble(), y0 = input.GetProperty("y0").GetDouble();
double size = input.GetProperty("size").GetDouble(), upm = input.GetProperty("upm").GetDouble(), k = upm / size;
const double Tol = 0.002;
var pen = new Pen(Brushes.Black, w) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
pen.Freeze();

var outIcons = new List<object>();
foreach (var icon in input.GetProperty("icons").EnumerateArray())
{
    Geometry all = Geometry.Empty;
    foreach (var d in icon.GetProperty("line").EnumerateArray())
        all = Geometry.Combine(all, Geometry.Parse(d.GetString()).GetWidenedPathGeometry(pen, Tol, ToleranceType.Absolute), GeometryCombineMode.Union, null, Tol, ToleranceType.Absolute);
    foreach (var d in icon.GetProperty("solid").EnumerateArray())
    {
        var g = Geometry.Parse("F1 " + d.GetString());
        all = Geometry.Combine(all, g, GeometryCombineMode.Union, null, Tol, ToleranceType.Absolute);
    }
    var outline = all.GetOutlinedPathGeometry(Tol, ToleranceType.Absolute);
    Point P(Point p) => new((p.X - x0) * k, upm - (p.Y - y0) * k);
    var contours = new List<List<double[]>>();
    foreach (var f in outline.Figures)
    {
        // each item: [x, y] a line to, or [x1, y1, x2, y2, x, y] a cubic to; the first is the start
        var c = new List<double[]>();
        var s = P(f.StartPoint);
        c.Add([s.X, s.Y]);
        foreach (var seg in f.Segments)
        {
            switch (seg)
            {
                case LineSegment l: { var p = P(l.Point); c.Add([p.X, p.Y]); break; }
                case PolyLineSegment pl: foreach (var q in pl.Points) { var p = P(q); c.Add([p.X, p.Y]); } break;
                case BezierSegment b: { var a = P(b.Point1); var bb = P(b.Point2); var p = P(b.Point3); c.Add([a.X, a.Y, bb.X, bb.Y, p.X, p.Y]); break; }
                case PolyBezierSegment pb:
                    for (int i = 0; i + 2 < pb.Points.Count; i += 3)
                    { var a = P(pb.Points[i]); var bb = P(pb.Points[i + 1]); var p = P(pb.Points[i + 2]); c.Add([a.X, a.Y, bb.X, bb.Y, p.X, p.Y]); }
                    break;
                default: throw new InvalidOperationException($"{icon.GetProperty("id")}: segment {seg.GetType().Name}");
            }
        }
        contours.Add(c);
    }
    outIcons.Add(new { cp = icon.GetProperty("cp").GetString(), id = icon.GetProperty("id").GetString(), contours });
}
File.WriteAllText(args[1], JsonSerializer.Serialize(outIcons));
Console.WriteLine($"outlines: {outIcons.Count}");
