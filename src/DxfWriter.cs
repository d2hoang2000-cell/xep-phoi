using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace XepPhoi
{
    public static class DxfWriter
    {
        private static string F(double v)
        {
            if (double.IsNaN(v) || double.IsInfinity(v)) return "0";
            return v.ToString("0.###", CultureInfo.InvariantCulture);
        }

        public static void SaveNestingDxf(string filePath, NestingResult result)
        {
            List<Point2D> sheetOrigins = ComputeSheetOrigins(result);

            double extMinX = 0, extMinY = 0, extMaxX = 1000, extMaxY = 1000;
            if (result.Sheets.Count > 0)
            {
                extMinX = double.MaxValue;
                extMinY = double.MaxValue;
                extMaxX = double.MinValue;
                extMaxY = double.MinValue;
                for (int i = 0; i < result.Sheets.Count; i++)
                {
                    NestedSheet s = result.Sheets[i];
                    Point2D o = sheetOrigins[i];
                    if (o.X < extMinX) extMinX = o.X;
                    if (o.Y < extMinY) extMinY = o.Y;
                    if (o.X + s.SheetLength > extMaxX) extMaxX = o.X + s.SheetLength;
                    if (o.Y + s.SheetWidth + 220.0 > extMaxY) extMaxY = o.Y + s.SheetWidth + 220.0;
                }
            }

            StringBuilder sb = new StringBuilder(65536);

            // HEADER (AC1009 = AutoCAD R12 — universally valid in CADian, AutoCAD, ZWCAD, CypCut, SolidWorks)
            WritePair(sb, 0, "SECTION");
            WritePair(sb, 2, "HEADER");
            WritePair(sb, 9, "$ACADVER");
            WritePair(sb, 1, "AC1009");
            WritePair(sb, 9, "$EXTMIN");
            WritePair(sb, 10, F(extMinX));
            WritePair(sb, 20, F(extMinY));
            WritePair(sb, 30, "0");
            WritePair(sb, 9, "$EXTMAX");
            WritePair(sb, 10, F(extMaxX));
            WritePair(sb, 20, F(extMaxY));
            WritePair(sb, 30, "0");
            WritePair(sb, 9, "$MEASUREMENT");
            WritePair(sb, 70, "1");
            WritePair(sb, 0, "ENDSEC");

            // TABLES (LTYPE, LAYER, STYLE)
            WritePair(sb, 0, "SECTION");
            WritePair(sb, 2, "TABLES");

            // LTYPE table
            WritePair(sb, 0, "TABLE");
            WritePair(sb, 2, "LTYPE");
            WritePair(sb, 70, "1");
            WritePair(sb, 0, "LTYPE");
            WritePair(sb, 2, "CONTINUOUS");
            WritePair(sb, 70, "0");
            WritePair(sb, 3, "Solid line");
            WritePair(sb, 72, "65");
            WritePair(sb, 73, "0");
            WritePair(sb, 40, "0.0");
            WritePair(sb, 0, "ENDTAB");

            // LAYER table (exact count = 6)
            WritePair(sb, 0, "TABLE");
            WritePair(sb, 2, "LAYER");
            WritePair(sb, 70, "6");
            WriteLayer(sb, "0", 7);
            WriteLayer(sb, "PHOI", 1);      // Red
            WriteLayer(sb, "LE_BIA", 8);    // Gray
            WriteLayer(sb, "CHI_TIET", 3);  // Green
            WriteLayer(sb, "LO", 2);        // Yellow
            WriteLayer(sb, "TEXT", 2);      // Yellow
            WritePair(sb, 0, "ENDTAB");

            // STYLE table
            WritePair(sb, 0, "TABLE");
            WritePair(sb, 2, "STYLE");
            WritePair(sb, 70, "1");
            WritePair(sb, 0, "STYLE");
            WritePair(sb, 2, "STANDARD");
            WritePair(sb, 70, "0");
            WritePair(sb, 40, "0.0");
            WritePair(sb, 41, "1.0");
            WritePair(sb, 50, "0.0");
            WritePair(sb, 71, "0");
            WritePair(sb, 42, "2.5");
            WritePair(sb, 3, "txt");
            WritePair(sb, 4, "");
            WritePair(sb, 0, "ENDTAB");

            WritePair(sb, 0, "ENDSEC");

            // ENTITIES
            WritePair(sb, 0, "SECTION");
            WritePair(sb, 2, "ENTITIES");

            for (int i = 0; i < result.Sheets.Count; i++)
            {
                NestedSheet s = result.Sheets[i];
                double sx = sheetOrigins[i].X;
                double sy = sheetOrigins[i].Y;

                WriteRect(sb, sx, sy, s.SheetLength, s.SheetWidth, "PHOI");

                if (s.EdgeMargin > 0.1)
                {
                    WriteRect(sb, sx + s.EdgeMargin, sy + s.EdgeMargin,
                        Math.Max(0, s.SheetLength - 2.0 * s.EdgeMargin),
                        Math.Max(0, s.SheetWidth - 2.0 * s.EdgeMargin), "LE_BIA");
                }

                string headerText = s.GetHeaderTitleAscii();
                double maxHByWidth = (s.SheetLength * 0.92) / Math.Max(10.0, headerText.Length * 0.95);
                double headerH = Math.Max(20.0, Math.Min(85.0, Math.Min(s.SheetWidth * 0.05, maxHByWidth)));
                WriteText(sb, sx, sy + s.SheetWidth + headerH * 0.55, headerH, headerText, "TEXT", 0.0);

                foreach (PlacedPart pp in s.PlacedParts)
                {
                    double px = sx + pp.X;
                    double py = sy + pp.Y;
                    WriteGeometryEntities(sb, pp.Geometry, px, py);
                }
            }

            WritePair(sb, 0, "ENDSEC");
            WritePair(sb, 0, "EOF");

            string dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }
            File.WriteAllText(filePath, sb.ToString(), new UTF8Encoding(false));
        }

        private static List<Point2D> ComputeSheetOrigins(NestingResult result)
        {
            List<Point2D> origins = new List<Point2D>(new Point2D[result.Sheets.Count]);
            double rowGapY = 600.0;
            double colGapX = 400.0;
            double curX = 0;
            double curY = 0;
            double maxRowH = 0;
            double prevThk = double.NaN;
            string prevMat = "";

            for (int i = 0; i < result.Sheets.Count; i++)
            {
                NestedSheet s = result.Sheets[i];
                string curMat = (s.Material ?? "").Trim();
                bool newRow = !double.IsNaN(prevThk) &&
                    (Math.Abs(s.Thickness - prevThk) > 0.05 || !string.Equals(curMat, prevMat, StringComparison.OrdinalIgnoreCase));
                if (newRow)
                {
                    curX = 0;
                    curY -= (maxRowH + rowGapY);
                    maxRowH = 0;
                }
                origins[i] = new Point2D(curX, curY);
                curX += s.SheetLength + colGapX;
                if (s.SheetWidth > maxRowH) maxRowH = s.SheetWidth;
                prevThk = s.Thickness;
                prevMat = curMat;
            }
            return origins;
        }

        private static void WriteGeometryEntities(StringBuilder sb, DxfGeometry geom, double ox, double oy)
        {
            if (geom == null) return;
            bool wrote = false;

            if (geom.Polylines != null)
            {
                foreach (Polyline2D pl in geom.Polylines)
                {
                    if (pl.Points == null || pl.Points.Count < 2) continue;
                    WriteR12Polyline(sb, pl.Points, pl.IsClosed, ox, oy, "CHI_TIET");
                    wrote = true;
                }
            }
            if (geom.Lines != null)
            {
                foreach (Line2D l in geom.Lines)
                {
                    WriteLine(sb, ox + l.Start.X, oy + l.Start.Y, ox + l.End.X, oy + l.End.Y, "CHI_TIET");
                    wrote = true;
                }
            }
            if (geom.Arcs != null)
            {
                foreach (Arc2D a in geom.Arcs)
                {
                    WritePair(sb, 0, "ARC");
                    WritePair(sb, 8, "CHI_TIET");
                    WritePair(sb, 10, F(ox + a.Center.X));
                    WritePair(sb, 20, F(oy + a.Center.Y));
                    WritePair(sb, 30, "0");
                    WritePair(sb, 40, F(a.Radius));
                    WritePair(sb, 50, F(a.StartAngleDeg));
                    WritePair(sb, 51, F(a.EndAngleDeg));
                    wrote = true;
                }
            }
            if (geom.Circles != null)
            {
                foreach (Circle2D c in geom.Circles)
                {
                    bool isHole = (geom.Holes != null && geom.Holes.Any(h =>
                        Math.Abs(h.Center.X - c.Center.X) < 0.1 &&
                        Math.Abs(h.Center.Y - c.Center.Y) < 0.1 &&
                        Math.Abs(h.Radius - c.Radius) < 0.1));
                    WritePair(sb, 0, "CIRCLE");
                    WritePair(sb, 8, isHole ? "LO" : "CHI_TIET");
                    WritePair(sb, 10, F(ox + c.Center.X));
                    WritePair(sb, 20, F(oy + c.Center.Y));
                    WritePair(sb, 30, "0");
                    WritePair(sb, 40, F(c.Radius));
                    wrote = true;
                }
            }
            if (!wrote && geom.OuterPolygon != null && geom.OuterPolygon.Count >= 3)
            {
                WriteR12Polyline(sb, geom.OuterPolygon, true, ox, oy, "CHI_TIET");
            }
        }

        private static void WriteLayer(StringBuilder sb, string name, int colorIndex)
        {
            WritePair(sb, 0, "LAYER");
            WritePair(sb, 2, name);
            WritePair(sb, 70, "0");
            WritePair(sb, 62, colorIndex.ToString());
            WritePair(sb, 6, "CONTINUOUS");
        }

        private static void WriteRect(StringBuilder sb, double x, double y, double w, double h, string layer)
        {
            List<Point2D> pts = new List<Point2D>(4);
            pts.Add(new Point2D(0, 0));
            pts.Add(new Point2D(w, 0));
            pts.Add(new Point2D(w, h));
            pts.Add(new Point2D(0, h));
            WriteR12Polyline(sb, pts, true, x, y, layer);
        }

        private static void WriteR12Polyline(StringBuilder sb, List<Point2D> pts, bool closed, double ox, double oy, string layer)
        {
            WritePair(sb, 0, "POLYLINE");
            WritePair(sb, 8, layer);
            WritePair(sb, 66, "1");
            WritePair(sb, 10, "0");
            WritePair(sb, 20, "0");
            WritePair(sb, 30, "0");
            WritePair(sb, 70, closed ? "1" : "0");
            foreach (Point2D p in pts)
            {
                WritePair(sb, 0, "VERTEX");
                WritePair(sb, 8, layer);
                WritePair(sb, 10, F(ox + p.X));
                WritePair(sb, 20, F(oy + p.Y));
                WritePair(sb, 30, "0");
            }
            WritePair(sb, 0, "SEQEND");
            WritePair(sb, 8, layer);
        }

        private static void WriteLine(StringBuilder sb, double x1, double y1, double x2, double y2, string layer)
        {
            WritePair(sb, 0, "LINE");
            WritePair(sb, 8, layer);
            WritePair(sb, 10, F(x1));
            WritePair(sb, 20, F(y1));
            WritePair(sb, 30, "0");
            WritePair(sb, 11, F(x2));
            WritePair(sb, 21, F(y2));
            WritePair(sb, 31, "0");
        }

        private static void WriteText(StringBuilder sb, double x, double y, double height, string text, string layer)
        {
            WriteText(sb, x, y, height, text, layer, 0.0);
        }

        private static void WriteText(StringBuilder sb, double x, double y, double height, string text, string layer, double rotDeg)
        {
            WritePair(sb, 0, "TEXT");
            WritePair(sb, 8, layer);
            WritePair(sb, 10, F(x));
            WritePair(sb, 20, F(y));
            WritePair(sb, 30, "0");
            WritePair(sb, 40, F(height));
            if (Math.Abs(rotDeg) > 0.01)
            {
                WritePair(sb, 50, F(rotDeg));
            }
            WritePair(sb, 1, SanitizeAscii(text));
            WritePair(sb, 7, "STANDARD");
        }

        private static string SanitizeAscii(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            StringBuilder sb = new StringBuilder(s.Length);
            foreach (char c in s)
            {
                if (c >= 32 && c <= 126) sb.Append(c);
                else if (c == '×') sb.Append('x');
                else if (c == '—' || c == '–') sb.Append('-');
                else if (c == '•') sb.Append('-');
                else sb.Append('_');
            }
            return sb.ToString();
        }

        private static void WritePair(StringBuilder sb, int code, string value)
        {
            sb.Append(code.ToString(CultureInfo.InvariantCulture));
            sb.Append("\r\n");
            sb.Append(value ?? "");
            sb.Append("\r\n");
        }
    }
}
