using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace XepPhoi
{
    public struct Point2D
    {
        public double X;
        public double Y;

        public Point2D(double x, double y)
        {
            this.X = x;
            this.Y = y;
        }

        public double DistanceTo(Point2D other)
        {
            double dx = this.X - other.X;
            double dy = this.Y - other.Y;
            return Math.Sqrt(dx * dx + dy * dy);
        }

        public Point2D Rotate(double angleRad)
        {
            double c = Math.Cos(angleRad);
            double s = Math.Sin(angleRad);
            return new Point2D(this.X * c - this.Y * s, this.X * s + this.Y * c);
        }
    }

    public class Line2D
    {
        public Point2D Start { get; set; }
        public Point2D End { get; set; }
        public string Layer { get; set; }
        public int ColorIndex { get; set; }

        public Line2D(Point2D start, Point2D end, string layer)
        {
            this.Start = start;
            this.End = end;
            this.Layer = layer ?? "0";
            this.ColorIndex = 7;
        }
    }

    public class Arc2D
    {
        public Point2D Center { get; set; }
        public double Radius { get; set; }
        public double StartAngleDeg { get; set; }
        public double EndAngleDeg { get; set; }
        public string Layer { get; set; }
        public int ColorIndex { get; set; }

        public Arc2D(Point2D center, double radius, double startAngleDeg, double endAngleDeg, string layer)
        {
            this.Center = center;
            this.Radius = radius;
            this.StartAngleDeg = startAngleDeg;
            this.EndAngleDeg = endAngleDeg;
            this.Layer = layer ?? "0";
            this.ColorIndex = 7;
        }

        public List<Point2D> ToPoints(int minSegments)
        {
            List<Point2D> pts = new List<Point2D>();
            double start = this.StartAngleDeg;
            double end = this.EndAngleDeg;
            while (end < start)
            {
                end += 360.0;
            }
            double sweep = end - start;
            if (sweep <= 0.0001) sweep = 360.0;
            int segs = Math.Max(minSegments, (int)Math.Ceiling(sweep / 15.0));
            for (int i = 0; i <= segs; i++)
            {
                double ang = (start + sweep * i / segs) * Math.PI / 180.0;
                pts.Add(new Point2D(this.Center.X + this.Radius * Math.Cos(ang), this.Center.Y + this.Radius * Math.Sin(ang)));
            }
            return pts;
        }
    }

    public class Circle2D
    {
        public Point2D Center { get; set; }
        public double Radius { get; set; }
        public string Layer { get; set; }
        public int ColorIndex { get; set; }

        public Circle2D(Point2D center, double radius, string layer)
        {
            this.Center = center;
            this.Radius = radius;
            this.Layer = layer ?? "0";
            this.ColorIndex = 7;
        }

        public List<Point2D> ToPoints(int segments)
        {
            List<Point2D> pts = new List<Point2D>();
            for (int i = 0; i < segments; i++)
            {
                double ang = 2.0 * Math.PI * i / segments;
                pts.Add(new Point2D(this.Center.X + this.Radius * Math.Cos(ang), this.Center.Y + this.Radius * Math.Sin(ang)));
            }
            return pts;
        }
    }

    public class Polyline2D
    {
        public List<Point2D> Points { get; set; }
        public bool IsClosed { get; set; }
        public string Layer { get; set; }
        public int ColorIndex { get; set; }

        public Polyline2D(List<Point2D> points, bool isClosed, string layer)
        {
            this.Points = points ?? new List<Point2D>();
            this.IsClosed = isClosed;
            this.Layer = layer ?? "0";
            this.ColorIndex = 7;
        }
    }

    public class DxfGeometry
    {
        public List<Line2D> Lines { get; set; }
        public List<Arc2D> Arcs { get; set; }
        public List<Circle2D> Circles { get; set; }
        public List<Polyline2D> Polylines { get; set; }
        public List<Line2D> MarkingLines { get; set; }
        public List<Arc2D> MarkingArcs { get; set; }
        public List<Circle2D> MarkingCircles { get; set; }
        public List<Polyline2D> MarkingPolylines { get; set; }
        public List<Point2D> OuterPolygon { get; set; }
        public List<Circle2D> Holes { get; set; }
        public List<List<Point2D>> InnerCutouts { get; set; }
        public double Width { get; set; }
        public double Height { get; set; }
        public double NetAreaMm2 { get; set; }
        public bool HasClosedContour { get; set; }

        public DxfGeometry()
        {
            this.Lines = new List<Line2D>();
            this.Arcs = new List<Arc2D>();
            this.Circles = new List<Circle2D>();
            this.Polylines = new List<Polyline2D>();
            this.MarkingLines = new List<Line2D>();
            this.MarkingArcs = new List<Arc2D>();
            this.MarkingCircles = new List<Circle2D>();
            this.MarkingPolylines = new List<Polyline2D>();
            this.OuterPolygon = new List<Point2D>();
            this.Holes = new List<Circle2D>();
            this.InnerCutouts = new List<List<Point2D>>();
        }

        public DxfGeometry Clone()
        {
            DxfGeometry copy = new DxfGeometry();
            foreach (Line2D l in this.Lines)
            {
                copy.Lines.Add(new Line2D(l.Start, l.End, l.Layer));
            }
            foreach (Arc2D a in this.Arcs)
            {
                copy.Arcs.Add(new Arc2D(a.Center, a.Radius, a.StartAngleDeg, a.EndAngleDeg, a.Layer));
            }
            foreach (Circle2D c in this.Circles)
            {
                copy.Circles.Add(new Circle2D(c.Center, c.Radius, c.Layer));
            }
            foreach (Polyline2D p in this.Polylines)
            {
                copy.Polylines.Add(new Polyline2D(new List<Point2D>(p.Points), p.IsClosed, p.Layer));
            }
            if (this.MarkingLines != null)
            {
                foreach (Line2D l in this.MarkingLines)
                {
                    copy.MarkingLines.Add(new Line2D(l.Start, l.End, l.Layer));
                }
            }
            if (this.MarkingArcs != null)
            {
                foreach (Arc2D a in this.MarkingArcs)
                {
                    copy.MarkingArcs.Add(new Arc2D(a.Center, a.Radius, a.StartAngleDeg, a.EndAngleDeg, a.Layer));
                }
            }
            if (this.MarkingCircles != null)
            {
                foreach (Circle2D c in this.MarkingCircles)
                {
                    copy.MarkingCircles.Add(new Circle2D(c.Center, c.Radius, c.Layer));
                }
            }
            if (this.MarkingPolylines != null)
            {
                foreach (Polyline2D p in this.MarkingPolylines)
                {
                    copy.MarkingPolylines.Add(new Polyline2D(new List<Point2D>(p.Points), p.IsClosed, p.Layer));
                }
            }
            copy.OuterPolygon = new List<Point2D>(this.OuterPolygon);
            foreach (Circle2D h in this.Holes)
            {
                copy.Holes.Add(new Circle2D(h.Center, h.Radius, h.Layer));
            }
            if (this.InnerCutouts != null)
            {
                foreach (List<Point2D> ic in this.InnerCutouts)
                {
                    copy.InnerCutouts.Add(new List<Point2D>(ic));
                }
            }
            copy.Width = this.Width;
            copy.Height = this.Height;
            copy.NetAreaMm2 = this.NetAreaMm2;
            copy.HasClosedContour = this.HasClosedContour;
            return copy;
        }

        public void Normalize()
        {
            double minX = double.MaxValue;
            double minY = double.MaxValue;
            double maxX = double.MinValue;
            double maxY = double.MinValue;
            bool hasPts = false;

            Action<Point2D> include = delegate(Point2D p)
            {
                if (double.IsNaN(p.X) || double.IsNaN(p.Y) || double.IsInfinity(p.X) || double.IsInfinity(p.Y)) return;
                if (p.X < minX) minX = p.X;
                if (p.Y < minY) minY = p.Y;
                if (p.X > maxX) maxX = p.X;
                if (p.Y > maxY) maxY = p.Y;
                hasPts = true;
            };

            foreach (Line2D l in this.Lines) { include(l.Start); include(l.End); }
            foreach (Arc2D a in this.Arcs) { foreach (Point2D p in a.ToPoints(12)) include(p); }
            foreach (Circle2D c in this.Circles)
            {
                include(new Point2D(c.Center.X - c.Radius, c.Center.Y - c.Radius));
                include(new Point2D(c.Center.X + c.Radius, c.Center.Y + c.Radius));
            }
            foreach (Polyline2D pl in this.Polylines) { foreach (Point2D p in pl.Points) include(p); }
            foreach (Point2D p in this.OuterPolygon) { include(p); }

            if (!hasPts)
            {
                this.Width = 0;
                this.Height = 0;
                return;
            }

            double dx = -minX;
            double dy = -minY;

            foreach (Line2D l in this.Lines)
            {
                l.Start = new Point2D(l.Start.X + dx, l.Start.Y + dy);
                l.End = new Point2D(l.End.X + dx, l.End.Y + dy);
            }
            foreach (Arc2D a in this.Arcs)
            {
                a.Center = new Point2D(a.Center.X + dx, a.Center.Y + dy);
            }
            foreach (Circle2D c in this.Circles)
            {
                c.Center = new Point2D(c.Center.X + dx, c.Center.Y + dy);
            }
            foreach (Polyline2D pl in this.Polylines)
            {
                for (int i = 0; i < pl.Points.Count; i++)
                {
                    pl.Points[i] = new Point2D(pl.Points[i].X + dx, pl.Points[i].Y + dy);
                }
            }
            for (int i = 0; i < this.OuterPolygon.Count; i++)
            {
                this.OuterPolygon[i] = new Point2D(this.OuterPolygon[i].X + dx, this.OuterPolygon[i].Y + dy);
            }
            foreach (Circle2D h in this.Holes)
            {
                h.Center = new Point2D(h.Center.X + dx, h.Center.Y + dy);
            }
            if (this.InnerCutouts != null)
            {
                foreach (List<Point2D> ic in this.InnerCutouts)
                {
                    for (int i = 0; i < ic.Count; i++)
                    {
                        ic[i] = new Point2D(ic[i].X + dx, ic[i].Y + dy);
                    }
                }
            }
            if (this.MarkingLines != null)
            {
                foreach (Line2D l in this.MarkingLines)
                {
                    l.Start = new Point2D(l.Start.X + dx, l.Start.Y + dy);
                    l.End = new Point2D(l.End.X + dx, l.End.Y + dy);
                }
            }
            if (this.MarkingArcs != null)
            {
                foreach (Arc2D a in this.MarkingArcs)
                {
                    a.Center = new Point2D(a.Center.X + dx, a.Center.Y + dy);
                }
            }
            if (this.MarkingCircles != null)
            {
                foreach (Circle2D c in this.MarkingCircles)
                {
                    c.Center = new Point2D(c.Center.X + dx, c.Center.Y + dy);
                }
            }
            if (this.MarkingPolylines != null)
            {
                foreach (Polyline2D pl in this.MarkingPolylines)
                {
                    for (int i = 0; i < pl.Points.Count; i++)
                    {
                        pl.Points[i] = new Point2D(pl.Points[i].X + dx, pl.Points[i].Y + dy);
                    }
                }
            }

            this.Width = Math.Max(0, maxX - minX);
            this.Height = Math.Max(0, maxY - minY);
        }

        public DxfGeometry GetRotated(double angleDeg)
        {
            double norm = ((angleDeg % 360.0) + 360.0) % 360.0;
            if (norm < 0.001 || Math.Abs(norm - 360.0) < 0.001) return this.Clone();

            double rad = norm * Math.PI / 180.0;
            DxfGeometry res = new DxfGeometry();

            foreach (Line2D l in this.Lines)
            {
                res.Lines.Add(new Line2D(l.Start.Rotate(rad), l.End.Rotate(rad), l.Layer));
            }
            foreach (Arc2D a in this.Arcs)
            {
                res.Arcs.Add(new Arc2D(a.Center.Rotate(rad), a.Radius, a.StartAngleDeg + norm, a.EndAngleDeg + norm, a.Layer));
            }
            foreach (Circle2D c in this.Circles)
            {
                res.Circles.Add(new Circle2D(c.Center.Rotate(rad), c.Radius, c.Layer));
            }
            foreach (Polyline2D p in this.Polylines)
            {
                List<Point2D> pts = new List<Point2D>(p.Points.Count);
                foreach (Point2D pt in p.Points) pts.Add(pt.Rotate(rad));
                res.Polylines.Add(new Polyline2D(pts, p.IsClosed, p.Layer));
            }
            foreach (Point2D pt in this.OuterPolygon)
            {
                res.OuterPolygon.Add(pt.Rotate(rad));
            }
            foreach (Circle2D h in this.Holes)
            {
                res.Holes.Add(new Circle2D(h.Center.Rotate(rad), h.Radius, h.Layer));
            }
            if (this.InnerCutouts != null)
            {
                foreach (List<Point2D> ic in this.InnerCutouts)
                {
                    List<Point2D> pts = new List<Point2D>(ic.Count);
                    foreach (Point2D pt in ic) pts.Add(pt.Rotate(rad));
                    res.InnerCutouts.Add(pts);
                }
            }
            if (this.MarkingLines != null)
            {
                foreach (Line2D l in this.MarkingLines)
                {
                    res.MarkingLines.Add(new Line2D(l.Start.Rotate(rad), l.End.Rotate(rad), l.Layer));
                }
            }
            if (this.MarkingArcs != null)
            {
                foreach (Arc2D a in this.MarkingArcs)
                {
                    res.MarkingArcs.Add(new Arc2D(a.Center.Rotate(rad), a.Radius, a.StartAngleDeg + norm, a.EndAngleDeg + norm, a.Layer));
                }
            }
            if (this.MarkingCircles != null)
            {
                foreach (Circle2D c in this.MarkingCircles)
                {
                    res.MarkingCircles.Add(new Circle2D(c.Center.Rotate(rad), c.Radius, c.Layer));
                }
            }
            if (this.MarkingPolylines != null)
            {
                foreach (Polyline2D p in this.MarkingPolylines)
                {
                    List<Point2D> pts = new List<Point2D>(p.Points.Count);
                    foreach (Point2D pt in p.Points) pts.Add(pt.Rotate(rad));
                    res.MarkingPolylines.Add(new Polyline2D(pts, p.IsClosed, p.Layer));
                }
            }

            res.NetAreaMm2 = this.NetAreaMm2;
            res.HasClosedContour = this.HasClosedContour;
            res.Normalize();
            return res;
        }

        public void Scale(double factor)
        {
            if (factor <= 0 || double.IsNaN(factor) || double.IsInfinity(factor) || Math.Abs(factor - 1.0) < 1e-9) return;
            foreach (Line2D l in this.Lines)
            {
                l.Start = new Point2D(l.Start.X * factor, l.Start.Y * factor);
                l.End = new Point2D(l.End.X * factor, l.End.Y * factor);
            }
            foreach (Arc2D a in this.Arcs)
            {
                a.Center = new Point2D(a.Center.X * factor, a.Center.Y * factor);
                a.Radius *= factor;
            }
            foreach (Circle2D c in this.Circles)
            {
                c.Center = new Point2D(c.Center.X * factor, c.Center.Y * factor);
                c.Radius *= factor;
            }
            foreach (Polyline2D pl in this.Polylines)
            {
                for (int i = 0; i < pl.Points.Count; i++) pl.Points[i] = new Point2D(pl.Points[i].X * factor, pl.Points[i].Y * factor);
            }
            if (this.MarkingLines != null)
            {
                foreach (Line2D l in this.MarkingLines)
                {
                    l.Start = new Point2D(l.Start.X * factor, l.Start.Y * factor);
                    l.End = new Point2D(l.End.X * factor, l.End.Y * factor);
                }
            }
            if (this.MarkingArcs != null)
            {
                foreach (Arc2D a in this.MarkingArcs)
                {
                    a.Center = new Point2D(a.Center.X * factor, a.Center.Y * factor);
                    a.Radius *= factor;
                }
            }
            if (this.MarkingCircles != null)
            {
                foreach (Circle2D c in this.MarkingCircles)
                {
                    c.Center = new Point2D(c.Center.X * factor, c.Center.Y * factor);
                    c.Radius *= factor;
                }
            }
            if (this.MarkingPolylines != null)
            {
                foreach (Polyline2D pl in this.MarkingPolylines)
                {
                    for (int i = 0; i < pl.Points.Count; i++) pl.Points[i] = new Point2D(pl.Points[i].X * factor, pl.Points[i].Y * factor);
                }
            }
            for (int i = 0; i < this.OuterPolygon.Count; i++) this.OuterPolygon[i] = new Point2D(this.OuterPolygon[i].X * factor, this.OuterPolygon[i].Y * factor);
            foreach (Circle2D h in this.Holes)
            {
                h.Center = new Point2D(h.Center.X * factor, h.Center.Y * factor);
                h.Radius *= factor;
            }
            if (this.InnerCutouts != null)
            {
                foreach (List<Point2D> ic in this.InnerCutouts)
                {
                    for (int i = 0; i < ic.Count; i++) ic[i] = new Point2D(ic[i].X * factor, ic[i].Y * factor);
                }
            }
            this.NetAreaMm2 *= (factor * factor);
            this.Normalize();
        }

        public static double PolygonArea(List<Point2D> pts)
        {
            if (pts == null || pts.Count < 3) return 0;
            double sum = 0;
            int n = pts.Count;
            for (int i = 0; i < n; i++)
            {
                Point2D p1 = pts[i];
                Point2D p2 = pts[(i + 1) % n];
                sum += p1.X * p2.Y - p2.X * p1.Y;
            }
            return sum * 0.5;
        }

        public static DxfGeometry CreateRectangle(double width, double height)
        {
            DxfGeometry g = new DxfGeometry();
            List<Point2D> pts = new List<Point2D>();
            pts.Add(new Point2D(0, 0));
            pts.Add(new Point2D(width, 0));
            pts.Add(new Point2D(width, height));
            pts.Add(new Point2D(0, height));
            g.OuterPolygon = new List<Point2D>(pts);
            g.Polylines.Add(new Polyline2D(pts, true, "CHI_TIET"));
            g.Width = width;
            g.Height = height;
            g.NetAreaMm2 = width * height;
            return g;
        }

        private static bool IsAuxLayerName(string layer)
        {
            if (string.IsNullOrEmpty(layer)) return false;
            string u = layer.ToUpperInvariant();
            return u.Contains("BEND") || u.Contains("HIDDEN") || u.Contains("CENTER") ||
                   u.Contains("DIM") || u.Contains("TEXT") || u.Contains("DEFPOINTS") ||
                   u.Contains("AXIS") || u.Contains("DASH");
        }

        public List<Line2D> GetAllEntitySegments()
        {
            List<Line2D> segs = new List<Line2D>();
            if (this.Lines != null)
            {
                foreach (Line2D l in this.Lines)
                {
                    if (IsAuxLayerName(l.Layer)) continue;
                    if (l.Start.DistanceTo(l.End) > 0.01) segs.Add(l);
                }
            }
            if (this.Arcs != null)
            {
                foreach (Arc2D a in this.Arcs)
                {
                    if (IsAuxLayerName(a.Layer)) continue;
                    List<Point2D> pts = a.ToPoints(8);
                    for (int i = 0; i + 1 < pts.Count; i++)
                    {
                        segs.Add(new Line2D(pts[i], pts[i + 1], a.Layer));
                    }
                }
            }
            if (this.Polylines != null)
            {
                foreach (Polyline2D pl in this.Polylines)
                {
                    if (IsAuxLayerName(pl.Layer) || pl.Points == null || pl.Points.Count < 2) continue;
                    int cnt = pl.IsClosed ? pl.Points.Count : (pl.Points.Count - 1);
                    for (int i = 0; i < cnt; i++)
                    {
                        Point2D p1 = pl.Points[i];
                        Point2D p2 = pl.Points[(i + 1) % pl.Points.Count];
                        if (p1.DistanceTo(p2) > 0.01) segs.Add(new Line2D(p1, p2, pl.Layer));
                    }
                }
            }
            if (segs.Count == 0 && this.OuterPolygon != null && this.OuterPolygon.Count >= 3)
            {
                for (int i = 0; i < this.OuterPolygon.Count; i++)
                {
                    segs.Add(new Line2D(this.OuterPolygon[i], this.OuterPolygon[(i + 1) % this.OuterPolygon.Count], "0"));
                }
            }
            return segs;
        }
    }

    public class PartItem
    {
        public bool Selected { get; set; }
        public string Name { get; set; }
        public string Material { get; set; }
        public double Thickness { get; set; }
        public double Length { get; set; }
        public double Width { get; set; }
        public int Quantity { get; set; }
        public string SourcePath { get; set; }
        public bool IsManual { get; set; }
        public bool InchConverted { get; set; }
        public DxfGeometry Geometry { get; set; }

        public PartItem()
        {
            this.Selected = true;
            this.Name = "";
            this.Material = "";
            this.Thickness = 10;
            this.Quantity = 1;
            this.SourcePath = "";
            this.IsManual = false;
        }

        public static PartItem CreateManual(string name, double thickness, double length, double width, int qty)
        {
            return CreateManual(name, "", thickness, length, width, qty);
        }

        public static PartItem CreateManual(string name, string material, double thickness, double length, double width, int qty)
        {
            PartItem p = new PartItem();
            p.Selected = true;
            p.Name = string.IsNullOrWhiteSpace(name) ? "Chi tiet" : name.Trim();
            p.Material = (material ?? "").Trim();
            p.Thickness = Math.Max(0, thickness);
            p.Length = Math.Max(1, length);
            p.Width = Math.Max(1, width);
            p.Quantity = Math.Max(1, qty);
            p.IsManual = true;
            p.SourcePath = "";
            p.Geometry = DxfGeometry.CreateRectangle(p.Length, p.Width);
            return p;
        }
    }

    public class SheetSizeOption
    {
        public double Length { get; set; }
        public double Width { get; set; }

        public double Area
        {
            get { return this.Length * this.Width; }
        }

        public SheetSizeOption(double length, double width)
        {
            this.Length = Math.Max(length, width);
            this.Width = Math.Min(length, width);
        }

        public override string ToString()
        {
            return string.Format("{0:0} x {1:0}", this.Width, this.Length);
        }
    }

    public class NestingSettings
    {
        public double SheetLength { get; set; }
        public double SheetWidth { get; set; }
        public double Kerf { get; set; }
        public double EdgeMargin { get; set; }
        public int SetMultiplier { get; set; }
        public int RotationStepDeg { get; set; }
        public List<SheetSizeOption> AllowedSheetSizes { get; set; }
        public Dictionary<string, List<SheetSizeOption>> GroupSheetSizes { get; set; }

        public NestingSettings()
        {
            this.SheetLength = 2440;
            this.SheetWidth = 1220;
            this.Kerf = 2;
            this.EdgeMargin = 10;
            this.SetMultiplier = 1;
            this.RotationStepDeg = 15;
            this.AllowedSheetSizes = new List<SheetSizeOption>();
            this.GroupSheetSizes = new Dictionary<string, List<SheetSizeOption>>(StringComparer.OrdinalIgnoreCase);
        }
    }

    public class PlacedPart
    {
        public PartItem Part { get; set; }
        public string DisplayName { get; set; }
        public double X { get; set; }
        public double Y { get; set; }
        public double RotationDeg { get; set; }
        public double PlacedLength { get; set; }
        public double PlacedWidth { get; set; }
        public DxfGeometry Geometry { get; set; }
        public DxfGeometry BaseGeometry { get; set; }
        public bool HasOverlap { get; set; }
    }

    public class NestedSheet
    {
        public int SheetNumber { get; set; }
        public string Material { get; set; }
        public double Thickness { get; set; }
        public double SheetLength { get; set; }
        public double SheetWidth { get; set; }
        public double EdgeMargin { get; set; }
        public double Kerf { get; set; }
        public List<PlacedPart> PlacedParts { get; set; }

        public NestedSheet()
        {
            this.Material = "";
            this.PlacedParts = new List<PlacedPart>();
        }

        public static string FormatGroupLabel(string material, double thickness)
        {
            string mat = (material ?? "").Trim();
            string thk = FormatThickness(thickness) + "mm";
            return string.IsNullOrEmpty(mat) ? thk : (mat + " " + thk);
        }

        public string GetHeaderTitle()
        {
            return string.Format("TẤM #{0} — {1} ({2:0}×{3:0}) — {4} chi tiết",
                this.SheetNumber,
                FormatGroupLabel(this.Material, this.Thickness),
                this.SheetLength,
                this.SheetWidth,
                this.PlacedParts.Count);
        }

        public string GetHeaderTitleAscii()
        {
            return string.Format("TAM #{0} - {1} ({2:0}x{3:0}) - {4} CHI TIET",
                this.SheetNumber,
                FormatGroupLabel(this.Material, this.Thickness),
                this.SheetLength,
                this.SheetWidth,
                this.PlacedParts.Count);
        }

        public static string FormatThickness(double t)
        {
            if (Math.Abs(t - Math.Round(t)) < 0.01)
            {
                return ((int)Math.Round(t)).ToString();
            }
            return t.ToString("0.##", CultureInfo.InvariantCulture);
        }
    }

    public class NestingResult
    {
        public List<NestedSheet> Sheets { get; set; }
        public Dictionary<double, int> SheetCountByThickness { get; set; }
        public int TotalSheets { get; set; }
        public List<string> Warnings { get; set; }

        public NestingResult()
        {
            this.Sheets = new List<NestedSheet>();
            this.SheetCountByThickness = new Dictionary<double, int>();
            this.Warnings = new List<string>();
        }

        public void RebuildCounts()
        {
            this.SheetCountByThickness.Clear();
            foreach (NestedSheet s in this.Sheets)
            {
                double key = Math.Round(s.Thickness, 2);
                int cur;
                if (this.SheetCountByThickness.TryGetValue(key, out cur))
                {
                    this.SheetCountByThickness[key] = cur + 1;
                }
                else
                {
                    this.SheetCountByThickness[key] = 1;
                }
            }
            this.TotalSheets = this.Sheets.Count;
        }

        public string GetSummaryBreakdown()
        {
            List<string> groups = new List<string>();
            IEnumerable<IGrouping<string, NestedSheet>> byGroup = this.Sheets
                .GroupBy(s => ((s.Material ?? "").Trim().ToUpperInvariant()) + "|" + Math.Round(s.Thickness, 2).ToString("0.##", CultureInfo.InvariantCulture))
                .OrderBy(g => (g.First().Material ?? "").Trim().ToUpperInvariant())
                .ThenBy(g => Math.Round(g.First().Thickness, 2));

            foreach (IGrouping<string, NestedSheet> grp in byGroup)
            {
                NestedSheet first = grp.First();
                string grpLabel = NestedSheet.FormatGroupLabel(first.Material, first.Thickness);
                List<IGrouping<string, NestedSheet>> byDim = grp
                    .GroupBy(s => string.Format("{0:0}×{1:0}", s.SheetLength, s.SheetWidth))
                    .OrderByDescending(dg => dg.First().SheetLength * dg.First().SheetWidth)
                    .ToList();

                if (byDim.Count == 1)
                {
                    groups.Add(string.Format("{0}: {1} tấm ({2})", grpLabel, grp.Count(), byDim[0].Key));
                }
                else
                {
                    List<string> parts = new List<string>();
                    foreach (IGrouping<string, NestedSheet> dg in byDim)
                    {
                        parts.Add(string.Format("{0} tấm {1}", dg.Count(), dg.Key));
                    }
                    groups.Add(string.Format("{0}: {1}", grpLabel, string.Join(" + ", parts.ToArray())));
                }
            }
            return string.Join("   •   ", groups.ToArray());
        }
    }
}
