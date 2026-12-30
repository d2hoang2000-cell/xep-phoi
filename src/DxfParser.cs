using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace XepPhoi
{
    public static class DxfParser
    {
        private struct DxfPair
        {
            public int Code;
            public string Value;

            public DxfPair(int code, string value)
            {
                this.Code = code;
                this.Value = value;
            }
        }

        private struct TextEntity
        {
            public string Text;
            public double X;
            public double Y;
            public double Height;
            public string Layer;
        }

        private class DxfBlock
        {
            public string Name;
            public Point2D BasePoint;
            public List<DxfPair> EntityPairs;

            public DxfBlock()
            {
                this.Name = "";
                this.BasePoint = new Point2D(0, 0);
                this.EntityPairs = new List<DxfPair>();
            }
        }

        public static PartItem ParseFile(string filePath)
        {
            return ParseFile(filePath, 1.0, false);
        }

        public static PartItem ParseFile(string filePath, double fallbackUnitScale, bool fallbackImperialHint)
        {
            PartItem part = new PartItem();
            part.Selected = true;
            part.SourcePath = filePath;
            part.IsManual = false;
            string rawName = Path.GetFileNameWithoutExtension(filePath);
            part.Name = rawName;
            part.Material = "";
            part.Thickness = 0;
            part.Quantity = 1;

            List<string> texts = new List<string>();
            DxfGeometry geom = ParseGeometry(filePath, texts, fallbackUnitScale, fallbackImperialHint);
            part.Geometry = geom;
            part.Length = Math.Round(Math.Max(geom.Width, geom.Height), 1);
            part.Width = Math.Round(Math.Min(geom.Width, geom.Height), 1);

            // Best-effort material, thickness & quantity detection from parent folder, filename, or DXF text
            string matFromFolder = "";
            double thkFromFolder = 0;
            if (TryParseParentFolder(filePath, out matFromFolder, out thkFromFolder))
            {
                if (!string.IsNullOrEmpty(matFromFolder)) part.Material = matFromFolder;
                if (thkFromFolder > 0) part.Thickness = thkFromFolder;
            }

            string matFromName = "";
            double thkFromName = 0;
            int qtyFromName = 0;
            ParseFilenameMetadata(rawName, out matFromName, out thkFromName, out qtyFromName);
            if (string.IsNullOrEmpty(part.Material) && !string.IsNullOrEmpty(matFromName)) part.Material = matFromName;
            if (part.Thickness <= 0 && thkFromName > 0) part.Thickness = thkFromName;
            if (qtyFromName > 0) part.Quantity = qtyFromName;

            if (texts.Count > 0)
            {
                string matFromText = "";
                double thkFromText = 0;
                int qtyFromText = 0;
                ParseTextsMetadata(texts, out matFromText, out thkFromText, out qtyFromText);
                if (string.IsNullOrEmpty(part.Material) && !string.IsNullOrEmpty(matFromText)) part.Material = matFromText;
                if (part.Thickness <= 0 && thkFromText > 0) part.Thickness = thkFromText;
                if (qtyFromName <= 0 && qtyFromText > 0) part.Quantity = qtyFromText;
            }

            return part;
        }

        private class GroupFrameInfo
        {
            public double[] BBox;
            public string Material;
            public double Thickness;
        }

        private class RowHeaderInfo
        {
            public double X;
            public double Y;
            public string Material;
            public double Thickness;
        }

        private class BlockInsertCandidate
        {
            public string BlockName;
            public double[] WorldBBox;
            public DxfGeometry Geometry;
        }

        private static bool IsNonCuttingLayer(string layer)
        {
            if (string.IsNullOrEmpty(layer)) return false;
            string u = layer.Trim().ToUpperInvariant();
            string[] skipTokens = new string[]
            {
                "DEFPOINTS", "DIM", "TEXT", "TXT", "NOTE", "ANNO",
                "MARK", "ETCH", "SCRIBE", "BEND", "CENTER", "AXIS",
                "FRAME", "BORDER", "TITLE", "HIDDEN", "CONSTRUCT",
                "TANGENT", "TOOL_CENTER", "DTC_FRAME",
                "ENGRAV", "GRAV", "KHAC", "CHU", "LOGO", "SIGN",
                "KHUNG", "HATCH", "REF", "AUX", "GUIDE", "SKETCH",
                "FOLD", "CREASE", "STAMP", "SCORE", "SYMBOL", "SYM",
                "LABEL", "INFO", "TABLE", "BOM", "VIEW", "VP",
                "SHEET", "PHU", "KHUAT", "KICH", "TAM", "DETAIL",
                "SEC", "CUTLINE", "IV_BEND", "IV_FEATURE", "IV_ALTREP", "SW_BEND"
            };
            for (int i = 0; i < skipTokens.Length; i++)
            {
                if (u.Contains(skipTokens[i])) return true;
            }
            return false;
        }

        private static bool HasAnyCuttingEntity(DxfGeometry g)
        {
            if (g == null) return false;
            foreach (Line2D l in g.Lines) { if (!IsNonCuttingLayer(l.Layer)) return true; }
            foreach (Arc2D a in g.Arcs) { if (!IsNonCuttingLayer(a.Layer)) return true; }
            foreach (Circle2D c in g.Circles) { if (!IsNonCuttingLayer(c.Layer)) return true; }
            foreach (Polyline2D pl in g.Polylines) { if (!IsNonCuttingLayer(pl.Layer)) return true; }
            return false;
        }

        private static bool AreAllEntitiesColor(DxfGeometry g, int colorIndex)
        {
            if (g == null) return false;
            int total = 0;
            foreach (Line2D l in g.Lines) { total++; if (l.ColorIndex != colorIndex) return false; }
            foreach (Arc2D a in g.Arcs) { total++; if (a.ColorIndex != colorIndex) return false; }
            foreach (Circle2D c in g.Circles) { total++; if (c.ColorIndex != colorIndex) return false; }
            foreach (Polyline2D pl in g.Polylines) { total++; if (pl.ColorIndex != colorIndex) return false; }
            return total > 0;
        }

        private static void SeparateMarkingFromGeometry(DxfGeometry g)
        {
            if (g == null) return;
            bool hasCutting = false;
            bool hasWhiteCutting = false;
            foreach (Line2D l in g.Lines)
            {
                if (!IsNonCuttingLayer(l.Layer)) { hasCutting = true; if (l.ColorIndex == 7 || l.ColorIndex == 0) hasWhiteCutting = true; }
            }
            foreach (Arc2D a in g.Arcs)
            {
                if (!IsNonCuttingLayer(a.Layer)) { hasCutting = true; if (a.ColorIndex == 7 || a.ColorIndex == 0) hasWhiteCutting = true; }
            }
            foreach (Circle2D c in g.Circles)
            {
                if (!IsNonCuttingLayer(c.Layer)) { hasCutting = true; if (c.ColorIndex == 7 || c.ColorIndex == 0) hasWhiteCutting = true; }
            }
            foreach (Polyline2D pl in g.Polylines)
            {
                if (!IsNonCuttingLayer(pl.Layer)) { hasCutting = true; if (pl.ColorIndex == 7 || pl.ColorIndex == 0) hasWhiteCutting = true; }
            }
            if (!hasCutting) return;

            List<Line2D> keepL = new List<Line2D>(g.Lines.Count);
            foreach (Line2D l in g.Lines)
            {
                if (IsNonCuttingLayer(l.Layer) || (hasWhiteCutting && l.ColorIndex != 7 && l.ColorIndex != 0))
                    g.MarkingLines.Add(l);
                else keepL.Add(l);
            }
            g.Lines = keepL;

            List<Arc2D> keepA = new List<Arc2D>(g.Arcs.Count);
            foreach (Arc2D a in g.Arcs)
            {
                if (IsNonCuttingLayer(a.Layer) || (hasWhiteCutting && a.ColorIndex != 7 && a.ColorIndex != 0))
                    g.MarkingArcs.Add(a);
                else keepA.Add(a);
            }
            g.Arcs = keepA;

            List<Circle2D> keepC = new List<Circle2D>(g.Circles.Count);
            foreach (Circle2D c in g.Circles)
            {
                if (IsNonCuttingLayer(c.Layer) || (hasWhiteCutting && c.ColorIndex != 7 && c.ColorIndex != 0))
                    g.MarkingCircles.Add(c);
                else keepC.Add(c);
            }
            g.Circles = keepC;

            List<Polyline2D> keepP = new List<Polyline2D>(g.Polylines.Count);
            foreach (Polyline2D pl in g.Polylines)
            {
                if (IsNonCuttingLayer(pl.Layer) || (hasWhiteCutting && pl.ColorIndex != 7 && pl.ColorIndex != 0))
                    g.MarkingPolylines.Add(pl);
                else keepP.Add(pl);
            }
            g.Polylines = keepP;
        }

        private static void AddAllPrimitivesAsMarking(DxfGeometry src, DxfGeometry dst)
        {
            if (src == null || dst == null) return;
            foreach (Line2D l in src.Lines) dst.MarkingLines.Add(l);
            foreach (Arc2D a in src.Arcs) dst.MarkingArcs.Add(a);
            foreach (Circle2D c in src.Circles) dst.MarkingCircles.Add(c);
            foreach (Polyline2D pl in src.Polylines) dst.MarkingPolylines.Add(pl);
        }

        private static Point2D GetPrimitiveMidpoint(object prim)
        {
            if (prim is Line2D)
            {
                Line2D l = (Line2D)prim;
                return new Point2D((l.Start.X + l.End.X) * 0.5, (l.Start.Y + l.End.Y) * 0.5);
            }
            if (prim is Arc2D)
            {
                Arc2D a = (Arc2D)prim;
                double midAng = (a.StartAngleDeg + a.EndAngleDeg) * 0.5 * Math.PI / 180.0;
                return new Point2D(a.Center.X + a.Radius * Math.Cos(midAng), a.Center.Y + a.Radius * Math.Sin(midAng));
            }
            if (prim is Circle2D)
            {
                return ((Circle2D)prim).Center;
            }
            if (prim is Polyline2D)
            {
                Polyline2D pl = (Polyline2D)prim;
                if (pl.Points != null && pl.Points.Count > 0)
                {
                    double sx = 0, sy = 0;
                    for (int i = 0; i < pl.Points.Count; i++) { sx += pl.Points[i].X; sy += pl.Points[i].Y; }
                    return new Point2D(sx / pl.Points.Count, sy / pl.Points.Count);
                }
            }
            return new Point2D(0, 0);
        }

        private static double DistToPolygonEdgesSq(Point2D p, List<Point2D> poly)
        {
            if (poly == null || poly.Count < 2) return double.MaxValue;
            double best = double.MaxValue;
            int n = poly.Count;
            for (int i = 0, j = n - 1; i < n; j = i++)
            {
                double d = ClusterPtToSegDistSq(p, poly[j], poly[i]);
                if (d < best) best = d;
            }
            return best;
        }

        private static void AttachMarkingPrimitivesToParts(List<object> markingPrims, List<PartItem> parts, List<double[]> partWorldBoxes)
        {
            if (markingPrims == null || markingPrims.Count == 0 || parts == null || parts.Count == 0) return;
            for (int m = 0; m < markingPrims.Count; m++)
            {
                object mp = markingPrims[m];
                Point2D mid = GetPrimitiveMidpoint(mp);
                int bestIdx = -1;
                double bestArea = double.MaxValue;
                for (int p = 0; p < parts.Count && p < partWorldBoxes.Count; p++)
                {
                    double[] pb = partWorldBoxes[p];
                    if (mid.X < pb[0] - 3.0 || mid.X > pb[2] + 3.0 || mid.Y < pb[1] - 3.0 || mid.Y > pb[3] + 3.0) continue;
                    List<Point2D> poly = (parts[p].Geometry != null) ? parts[p].Geometry.OuterPolygon : null;
                    if (poly != null && poly.Count >= 3)
                    {
                        Point2D localPt = new Point2D(mid.X - pb[0], mid.Y - pb[1]);
                        if (!IsPointInsidePoly(localPt, poly) && DistToPolygonEdgesSq(localPt, poly) > 25.0) continue;
                    }
                    double area = (pb[2] - pb[0]) * (pb[3] - pb[1]);
                    if (area < bestArea)
                    {
                        bestArea = area;
                        bestIdx = p;
                    }
                }
                if (bestIdx >= 0 && parts[bestIdx].Geometry != null)
                {
                    double[] pb = partWorldBoxes[bestIdx];
                    double dx = -pb[0];
                    double dy = -pb[1];
                    DxfGeometry dst = parts[bestIdx].Geometry;
                    if (mp is Line2D)
                    {
                        Line2D l = (Line2D)mp;
                        dst.MarkingLines.Add(new Line2D(new Point2D(l.Start.X + dx, l.Start.Y + dy), new Point2D(l.End.X + dx, l.End.Y + dy), "MARKING"));
                    }
                    else if (mp is Arc2D)
                    {
                        Arc2D a = (Arc2D)mp;
                        dst.MarkingArcs.Add(new Arc2D(new Point2D(a.Center.X + dx, a.Center.Y + dy), a.Radius, a.StartAngleDeg, a.EndAngleDeg, "MARKING"));
                    }
                    else if (mp is Circle2D)
                    {
                        Circle2D c = (Circle2D)mp;
                        dst.MarkingCircles.Add(new Circle2D(new Point2D(c.Center.X + dx, c.Center.Y + dy), c.Radius, "MARKING"));
                    }
                    else if (mp is Polyline2D)
                    {
                        Polyline2D pl = (Polyline2D)mp;
                        List<Point2D> pts = new List<Point2D>(pl.Points.Count);
                        for (int k = 0; k < pl.Points.Count; k++) pts.Add(new Point2D(pl.Points[k].X + dx, pl.Points[k].Y + dy));
                        dst.MarkingPolylines.Add(new Polyline2D(pts, pl.IsClosed, "MARKING"));
                    }
                }
            }
        }

        private static bool IsAxisAlignedRectPolyline(Polyline2D pl, double[] fb)
        {
            if (pl == null || !pl.IsClosed || pl.Points == null || pl.Points.Count < 4 || pl.Points.Count > 5) return false;
            double tol = 1.0;
            for (int k = 0; k < pl.Points.Count; k++)
            {
                Point2D p = pl.Points[k];
                bool nearX = (Math.Abs(p.X - fb[0]) <= tol || Math.Abs(p.X - fb[2]) <= tol);
                bool nearY = (Math.Abs(p.Y - fb[1]) <= tol || Math.Abs(p.Y - fb[3]) <= tol);
                if (!nearX || !nearY) return false;
            }
            return true;
        }

        private static bool IsAxisAlignedRectCluster(List<int> indices, List<object> prims, double[] fb)
        {
            if (indices == null || indices.Count == 0) return false;
            if (indices.Count == 1)
            {
                return IsAxisAlignedRectPolyline(prims[indices[0]] as Polyline2D, fb);
            }
            if (indices.Count != 4) return false;
            double tol = 1.0;
            for (int k = 0; k < indices.Count; k++)
            {
                Line2D l = prims[indices[k]] as Line2D;
                if (l == null) return false;
                bool sNearX = (Math.Abs(l.Start.X - fb[0]) <= tol || Math.Abs(l.Start.X - fb[2]) <= tol);
                bool sNearY = (Math.Abs(l.Start.Y - fb[1]) <= tol || Math.Abs(l.Start.Y - fb[3]) <= tol);
                bool eNearX = (Math.Abs(l.End.X - fb[0]) <= tol || Math.Abs(l.End.X - fb[2]) <= tol);
                bool eNearY = (Math.Abs(l.End.Y - fb[1]) <= tol || Math.Abs(l.End.Y - fb[3]) <= tol);
                if (!sNearX || !sNearY || !eNearX || !eNearY) return false;
            }
            return true;
        }

        private static bool HasGroupHeaderTextInside(double[] fb, List<TextEntity> posTexts)
        {
            if (posTexts == null || posTexts.Count == 0) return false;
            for (int k = 0; k < posTexts.Count; k++)
            {
                TextEntity te = posTexts[k];
                if (te.X < fb[0] - 5.0 || te.X > fb[2] + 5.0 || te.Y < fb[1] - 5.0 || te.Y > fb[3] + 5.0) continue;
                string cleaned = CleanMText(te.Text);
                string gm;
                double gt;
                if (!string.IsNullOrEmpty(cleaned) && TryParseGroupHeaderText(cleaned, out gm, out gt))
                {
                    return true;
                }
            }
            return false;
        }

        private static List<double[]> CollectRectFrameBoxes(DxfGeometry rawGeom)
        {
            List<double[]> rectFrames = new List<double[]>();
            if (rawGeom == null) return rectFrames;

            List<Polyline2D> allPolys = new List<Polyline2D>();
            if (rawGeom.Polylines != null) allPolys.AddRange(rawGeom.Polylines);
            if (rawGeom.MarkingPolylines != null) allPolys.AddRange(rawGeom.MarkingPolylines);

            foreach (Polyline2D pl in allPolys)
            {
                if (pl == null || pl.Points == null || pl.Points.Count < 4) continue;
                if (!((pl.ColorIndex != 7 && pl.ColorIndex != 0) || IsNonCuttingLayer(pl.Layer))) continue;
                double[] fb = PointsBBox(pl.Points);
                if (IsAxisAlignedRectPolyline(pl, fb))
                {
                    rectFrames.Add(fb);
                }
            }
            return rectFrames;
        }

        private static double[] FindEnclosingSinglePartFrame(double[] partBox, List<double[]> rectFrames, List<double[]> allPartBoxes)
        {
            if (partBox == null || rectFrames == null || rectFrames.Count == 0) return null;
            double partArea = Math.Max(1.0, (partBox[2] - partBox[0]) * (partBox[3] - partBox[1]));
            double[] bestFrame = null;
            double bestArea = double.MaxValue;

            foreach (double[] fb in rectFrames)
            {
                if (partBox[0] < fb[0] - 2.0 || partBox[1] < fb[1] - 2.0 ||
                    partBox[2] > fb[2] + 2.0 || partBox[3] > fb[3] + 2.0)
                {
                    continue;
                }
                double fbArea = (fb[2] - fb[0]) * (fb[3] - fb[1]);
                if (fbArea <= partArea * 1.05) continue;

                bool containsOtherPart = false;
                if (allPartBoxes != null)
                {
                    for (int i = 0; i < allPartBoxes.Count; i++)
                    {
                        double[] ob = allPartBoxes[i];
                        if (Math.Abs(ob[0] - partBox[0]) < 0.01 && Math.Abs(ob[1] - partBox[1]) < 0.01 &&
                            Math.Abs(ob[2] - partBox[2]) < 0.01 && Math.Abs(ob[3] - partBox[3]) < 0.01)
                        {
                            continue;
                        }
                        double ocx = (ob[0] + ob[2]) * 0.5;
                        double ocy = (ob[1] + ob[3]) * 0.5;
                        if (ocx >= fb[0] && ocx <= fb[2] && ocy >= fb[1] && ocy <= fb[3])
                        {
                            containsOtherPart = true;
                            break;
                        }
                    }
                }
                if (containsOtherPart) continue;

                if (fbArea < bestArea)
                {
                    bestArea = fbArea;
                    bestFrame = fb;
                }
            }
            return bestFrame;
        }

        private static RowHeaderInfo FindNearestRowHeader(double[] refBox, List<RowHeaderInfo> headers)
        {
            if (refBox == null || headers == null || headers.Count == 0) return null;
            double midY = (refBox[1] + refBox[3]) * 0.5;

            RowHeaderInfo bestLeft = null;
            double bestLeftDist = double.MaxValue;
            RowHeaderInfo bestAny = null;
            double bestAnyDist = double.MaxValue;

            foreach (RowHeaderInfo h in headers)
            {
                double dy = Math.Abs(h.Y - midY);
                if (h.X <= refBox[0] + 50.0)
                {
                    if (dy < bestLeftDist)
                    {
                        bestLeftDist = dy;
                        bestLeft = h;
                    }
                }
                if (dy < bestAnyDist)
                {
                    bestAnyDist = dy;
                    bestAny = h;
                }
            }
            return (bestLeft != null) ? bestLeft : bestAny;
        }

        private static int GetPrimitiveColor(object prim)
        {
            if (prim is Line2D) return ((Line2D)prim).ColorIndex;
            if (prim is Arc2D) return ((Arc2D)prim).ColorIndex;
            if (prim is Circle2D) return ((Circle2D)prim).ColorIndex;
            if (prim is Polyline2D) return ((Polyline2D)prim).ColorIndex;
            return 7;
        }

        private static int ResolveEntityColor(int rawColor, string layer, Dictionary<string, int> layerColors)
        {
            if (rawColor > 0 && rawColor != 256) return rawColor;
            int lc;
            if (layerColors != null && !string.IsNullOrEmpty(layer) && layerColors.TryGetValue(layer, out lc) && lc > 0)
            {
                return lc;
            }
            return 7;
        }

        private static bool IsMeaningfulBlockName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return false;
            string n = name.Trim();
            if (n.StartsWith("*") || n.StartsWith("A$", StringComparison.OrdinalIgnoreCase) ||
                n.StartsWith("_") || n.StartsWith("DTC_", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            double dummy;
            if (double.TryParse(n.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out dummy)) return false;
            return true;
        }

        private static List<Line2D> ExtractPrimitiveSegments(object prim)
        {
            List<Line2D> segs = new List<Line2D>();
            if (prim is Line2D)
            {
                segs.Add((Line2D)prim);
            }
            else if (prim is Arc2D)
            {
                Arc2D a = (Arc2D)prim;
                List<Point2D> pts = a.ToPoints(12);
                for (int i = 0; i + 1 < pts.Count; i++)
                {
                    segs.Add(new Line2D(pts[i], pts[i + 1], a.Layer));
                }
            }
            else if (prim is Circle2D)
            {
                Circle2D c = (Circle2D)prim;
                int steps = 12;
                for (int i = 0; i < steps; i++)
                {
                    double a0 = (2.0 * Math.PI * i) / steps;
                    double a1 = (2.0 * Math.PI * (i + 1)) / steps;
                    Point2D p0 = new Point2D(c.Center.X + c.Radius * Math.Cos(a0), c.Center.Y + c.Radius * Math.Sin(a0));
                    Point2D p1 = new Point2D(c.Center.X + c.Radius * Math.Cos(a1), c.Center.Y + c.Radius * Math.Sin(a1));
                    segs.Add(new Line2D(p0, p1, c.Layer));
                }
            }
            else if (prim is Polyline2D)
            {
                Polyline2D pl = (Polyline2D)prim;
                if (pl.Points != null && pl.Points.Count >= 2)
                {
                    for (int i = 0; i + 1 < pl.Points.Count; i++)
                    {
                        segs.Add(new Line2D(pl.Points[i], pl.Points[i + 1], pl.Layer));
                    }
                    if (pl.IsClosed && pl.Points.Count >= 3)
                    {
                        segs.Add(new Line2D(pl.Points[pl.Points.Count - 1], pl.Points[0], pl.Layer));
                    }
                }
            }
            return segs;
        }

        private static bool PrimitivesActuallyTouch(List<Line2D> segsA, List<Line2D> segsB, double tol)
        {
            if (segsA == null || segsB == null || segsA.Count == 0 || segsB.Count == 0) return false;
            double tolSq = tol * tol;
            for (int i = 0; i < segsA.Count; i++)
            {
                Point2D a1 = segsA[i].Start;
                Point2D a2 = segsA[i].End;
                double aMinX = Math.Min(a1.X, a2.X) - tol;
                double aMaxX = Math.Max(a1.X, a2.X) + tol;
                double aMinY = Math.Min(a1.Y, a2.Y) - tol;
                double aMaxY = Math.Max(a1.Y, a2.Y) + tol;

                for (int j = 0; j < segsB.Count; j++)
                {
                    Point2D b1 = segsB[j].Start;
                    Point2D b2 = segsB[j].End;
                    if (Math.Max(b1.X, b2.X) < aMinX || Math.Min(b1.X, b2.X) > aMaxX ||
                        Math.Max(b1.Y, b2.Y) < aMinY || Math.Min(b1.Y, b2.Y) > aMaxY)
                    {
                        continue;
                    }
                    if (ClusterSegsIntersect(a1, a2, b1, b2)) return true;
                    if (ClusterSegDistSq(a1, a2, b1, b2) <= tolSq) return true;
                }
            }
            return false;
        }

        private static Point2D GetClusterRepresentativePoint(List<int> indices, List<Line2D>[] primSegs)
        {
            foreach (int idx in indices)
            {
                List<Line2D> s = primSegs[idx];
                if (s != null && s.Count > 0)
                {
                    return new Point2D((s[0].Start.X + s[0].End.X) * 0.5, (s[0].Start.Y + s[0].End.Y) * 0.5);
                }
            }
            return new Point2D(0, 0);
        }

        private static List<Point2D> GetClusterOuterPolygon(List<int> indices, List<object> prims)
        {
            DxfGeometry tmp = new DxfGeometry();
            foreach (int idx in indices)
            {
                object obj = prims[idx];
                if (obj is Line2D) { Line2D l = (Line2D)obj; tmp.Lines.Add(new Line2D(l.Start, l.End, l.Layer)); }
                else if (obj is Arc2D) { Arc2D a = (Arc2D)obj; tmp.Arcs.Add(new Arc2D(a.Center, a.Radius, a.StartAngleDeg, a.EndAngleDeg, a.Layer)); }
                else if (obj is Circle2D) { Circle2D c = (Circle2D)obj; tmp.Circles.Add(new Circle2D(c.Center, c.Radius, c.Layer)); }
                else if (obj is Polyline2D) { Polyline2D pl = (Polyline2D)obj; tmp.Polylines.Add(new Polyline2D(new List<Point2D>(pl.Points), pl.IsClosed, pl.Layer)); }
            }
            AnalyzeContoursAndArea(tmp);
            return tmp.OuterPolygon;
        }

        private static bool IsPointInsidePoly(Point2D p, List<Point2D> poly)
        {
            bool inside = false;
            int n = poly.Count;
            for (int i = 0, j = n - 1; i < n; j = i++)
            {
                if (((poly[i].Y > p.Y) != (poly[j].Y > p.Y)) &&
                    (p.X < (poly[j].X - poly[i].X) * (p.Y - poly[i].Y) / ((poly[j].Y - poly[i].Y) + 1e-12) + poly[i].X))
                {
                    inside = !inside;
                }
            }
            return inside;
        }

        private static bool ClusterSegsIntersect(Point2D a1, Point2D a2, Point2D b1, Point2D b2)
        {
            double d1 = ClusterOrient2D(b1, b2, a1);
            double d2 = ClusterOrient2D(b1, b2, a2);
            double d3 = ClusterOrient2D(a1, a2, b1);
            double d4 = ClusterOrient2D(a1, a2, b2);
            return (((d1 > 0 && d2 < 0) || (d1 < 0 && d2 > 0)) &&
                    ((d3 > 0 && d4 < 0) || (d3 < 0 && d4 > 0)));
        }

        private static double ClusterOrient2D(Point2D a, Point2D b, Point2D c)
        {
            return (c.X - a.X) * (b.Y - a.Y) - (b.X - a.X) * (c.Y - a.Y);
        }

        private static double ClusterSegDistSq(Point2D a1, Point2D a2, Point2D b1, Point2D b2)
        {
            double d1 = ClusterPtToSegDistSq(a1, b1, b2);
            double d2 = ClusterPtToSegDistSq(a2, b1, b2);
            double d3 = ClusterPtToSegDistSq(b1, a1, a2);
            double d4 = ClusterPtToSegDistSq(b2, a1, a2);
            return Math.Min(Math.Min(d1, d2), Math.Min(d3, d4));
        }

        private static double ClusterPtToSegDistSq(Point2D p, Point2D a, Point2D b)
        {
            double dx = b.X - a.X;
            double dy = b.Y - a.Y;
            double lenSq = dx * dx + dy * dy;
            if (lenSq < 1e-9)
            {
                double ex = p.X - a.X;
                double ey = p.Y - a.Y;
                return ex * ex + ey * ey;
            }
            double t = ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / lenSq;
            if (t < 0) t = 0;
            else if (t > 1) t = 1;
            double rx = p.X - (a.X + t * dx);
            double ry = p.Y - (a.Y + t * dy);
            return rx * rx + ry * ry;
        }

        public static List<PartItem> ParseMultiParts(string filePath, string fallbackPrefix, double defaultThickness)
        {
            return ParseMultiParts(filePath, fallbackPrefix, defaultThickness, false);
        }

        public static List<PartItem> ParseMultiParts(string filePath, string fallbackPrefix, double defaultThickness, bool mergeDuplicates)
        {
            return ParseMultiParts(filePath, fallbackPrefix, defaultThickness, mergeDuplicates, 1.0, false);
        }

        public static List<PartItem> ParseMultiParts(string filePath, string fallbackPrefix, double defaultThickness, bool mergeDuplicates, double fallbackUnitScale, bool fallbackImperialHint)
        {
            List<PartItem> results = new List<PartItem>();
            DxfGeometry rawGeom = new DxfGeometry();
            List<string> rawTexts = new List<string>();
            List<TextEntity> posTexts = new List<TextEntity>();
            List<BlockInsertCandidate> topInserts = new List<BlockInsertCandidate>();

            ParseRaw(filePath, rawGeom, rawTexts, posTexts, topInserts, fallbackUnitScale, fallbackImperialHint);

            string prefix = string.IsNullOrEmpty(fallbackPrefix) ? "CAD" : fallbackPrefix;
            string folderMat;
            double fileThk = 0;
            int fileQty = 0;
            TryParseParentFolder(filePath, out folderMat, out fileThk);
            if (fileThk <= 0)
            {
                string nmMat;
                double t2;
                int q2;
                ParseFilenameMetadata(Path.GetFileNameWithoutExtension(filePath), out nmMat, out t2, out q2);
                if (string.IsNullOrEmpty(folderMat) && !string.IsNullOrEmpty(nmMat)) folderMat = nmMat;
                if (t2 > 0) fileThk = t2;
                if (q2 > 0) fileQty = q2;
            }

            // Priority 1: Top-level BLOCK (INSERT) parts
            if (topInserts.Count > 0)
            {
                List<BlockInsertCandidate> partBlocks = new List<BlockInsertCandidate>();
                List<GroupFrameInfo> blkFrames = new List<GroupFrameInfo>();
                for (int i = 0; i < topInserts.Count; i++)
                {
                    double[] fb = topInserts[i].WorldBBox;
                    double fArea = (fb[2] - fb[0]) * (fb[3] - fb[1]);
                    int enclosed = 0;
                    for (int j = 0; j < topInserts.Count; j++)
                    {
                        if (i == j) continue;
                        double[] cb = topInserts[j].WorldBBox;
                        double cArea = (cb[2] - cb[0]) * (cb[3] - cb[1]);
                        if (cb[0] >= fb[0] - 1.0 && cb[1] >= fb[1] - 1.0 &&
                            cb[2] <= fb[2] + 1.0 && cb[3] <= fb[3] + 1.0 &&
                            fArea > cArea * 1.8)
                        {
                            enclosed++;
                        }
                    }
                    if (enclosed >= 2)
                    {
                        GroupFrameInfo gfi = new GroupFrameInfo();
                        gfi.BBox = fb;
                        gfi.Material = "";
                        gfi.Thickness = 0;
                        blkFrames.Add(gfi);
                    }
                    else
                    {
                        partBlocks.Add(topInserts[i]);
                    }
                }

                if (partBlocks.Count > 0)
                {
                    string globalMat = "";
                    double globalThk = 0;
                    List<RowHeaderInfo> rowHeaders = new List<RowHeaderInfo>();
                    List<TextEntity> blkTexts = new List<TextEntity>(posTexts.Count);
                    foreach (TextEntity te in posTexts)
                    {
                        string cleaned = CleanMText(te.Text);
                        string gm;
                        double gt;
                        bool isHdr = false;
                        if (!string.IsNullOrEmpty(cleaned) && TryParseGroupHeaderText(cleaned, out gm, out gt))
                        {
                            bool insidePart = false;
                            foreach (BlockInsertCandidate bc in partBlocks)
                            {
                                double[] cb = bc.WorldBBox;
                                if (te.X >= cb[0] && te.X <= cb[2] && te.Y >= cb[1] && te.Y <= cb[3])
                                {
                                    insidePart = true;
                                    break;
                                }
                            }
                            if (!insidePart)
                            {
                                isHdr = true;
                                if (string.IsNullOrEmpty(globalMat) && !string.IsNullOrEmpty(gm)) globalMat = gm;
                                if (globalThk <= 0 && gt > 0) globalThk = gt;
                                RowHeaderInfo rh = new RowHeaderInfo();
                                rh.X = te.X;
                                rh.Y = te.Y;
                                rh.Material = gm;
                                rh.Thickness = gt;
                                rowHeaders.Add(rh);
                                foreach (GroupFrameInfo gfi in blkFrames)
                                {
                                    double[] fb = gfi.BBox;
                                    if (te.X >= fb[0] - 5.0 && te.X <= fb[2] + 5.0 &&
                                        te.Y >= fb[1] - 5.0 && te.Y <= fb[3] + 5.0)
                                    {
                                        if (string.IsNullOrEmpty(gfi.Material) && !string.IsNullOrEmpty(gm)) gfi.Material = gm;
                                        if (gfi.Thickness <= 0 && gt > 0) gfi.Thickness = gt;
                                    }
                                }
                            }
                        }
                        if (!isHdr) blkTexts.Add(te);
                    }

                    partBlocks = partBlocks
                        .OrderByDescending(b => Math.Round((b.WorldBBox[1] + b.WorldBBox[3]) * 0.5 / 200.0))
                        .ThenBy(b => b.WorldBBox[0])
                        .ToList();

                    List<double[]> rectFrames = CollectRectFrameBoxes(rawGeom);
                    List<double[]> allBlkBoxes = new List<double[]>(partBlocks.Count);
                    foreach (BlockInsertCandidate bc in partBlocks) allBlkBoxes.Add(bc.WorldBBox);

                    List<bool> blkExplicit = new List<bool>(partBlocks.Count);
                    int blkIdx = 1;
                    foreach (BlockInsertCandidate bc in partBlocks)
                    {
                        double[] partFrame = FindEnclosingSinglePartFrame(bc.WorldBBox, rectFrames, allBlkBoxes);
                        PartItem part = new PartItem();
                        part.Selected = true;
                        part.SourcePath = filePath;
                        part.IsManual = false;
                        part.Geometry = bc.Geometry;
                        part.Length = Math.Round(Math.Max(bc.Geometry.Width, bc.Geometry.Height), 1);
                        part.Width = Math.Round(Math.Min(bc.Geometry.Width, bc.Geometry.Height), 1);
                        part.Material = !string.IsNullOrEmpty(folderMat) ? folderMat : "";
                        part.Thickness = (fileThk > 0) ? fileThk : 0;
                        part.Quantity = 1;

                        double pcx = (bc.WorldBBox[0] + bc.WorldBBox[2]) * 0.5;
                        double pcy = (bc.WorldBBox[1] + bc.WorldBBox[3]) * 0.5;
                        foreach (GroupFrameInfo gfi in blkFrames)
                        {
                            double[] fb = gfi.BBox;
                            if (pcx >= fb[0] && pcx <= fb[2] && pcy >= fb[1] && pcy <= fb[3])
                            {
                                if (string.IsNullOrEmpty(part.Material) && !string.IsNullOrEmpty(gfi.Material)) part.Material = gfi.Material;
                                if (part.Thickness <= 0 && gfi.Thickness > 0) part.Thickness = gfi.Thickness;
                            }
                        }

                        if ((string.IsNullOrEmpty(part.Material) || part.Thickness <= 0) && rowHeaders.Count > 0)
                        {
                            RowHeaderInfo rh = FindNearestRowHeader(partFrame ?? bc.WorldBBox, rowHeaders);
                            if (rh != null)
                            {
                                if (string.IsNullOrEmpty(part.Material) && !string.IsNullOrEmpty(rh.Material)) part.Material = rh.Material;
                                if (part.Thickness <= 0 && rh.Thickness > 0) part.Thickness = rh.Thickness;
                            }
                        }

                        if (string.IsNullOrEmpty(part.Material) && !string.IsNullOrEmpty(globalMat)) part.Material = globalMat;
                        if (part.Thickness <= 0) part.Thickness = (globalThk > 0) ? globalThk : Math.Max(0, defaultThickness);

                        string detName;
                        int detQty;
                        double detThk;
                        bool isExp = false;
                        if (TryFindClusterLabel(bc.WorldBBox, partFrame, blkTexts, out detName, out detQty, out detThk))
                        {
                            part.Name = detName;
                            isExp = true;
                            if (detQty > 0) part.Quantity = detQty;
                            if (detThk > 0) part.Thickness = detThk;
                        }
                        else if (IsMeaningfulBlockName(bc.BlockName))
                        {
                            part.Name = bc.BlockName.Trim();
                            isExp = true;
                        }
                        else
                        {
                            part.Name = string.Format("{0}_{1:00}", prefix, blkIdx);
                        }

                        blkIdx++;
                        results.Add(part);
                        blkExplicit.Add(isExp);
                    }

                    if (mergeDuplicates && results.Count > 1)
                    {
                        results = DeduplicateParts(results, blkExplicit, prefix);
                    }
                    return results;
                }
            }

            // Priority 2: Loose geometry clustering (skip non-cutting layers if cutting layers exist)
            bool hasCuttingLayer = false;
            foreach (Line2D l in rawGeom.Lines) { if (!IsNonCuttingLayer(l.Layer)) { hasCuttingLayer = true; break; } }
            if (!hasCuttingLayer) { foreach (Arc2D a in rawGeom.Arcs) { if (!IsNonCuttingLayer(a.Layer)) { hasCuttingLayer = true; break; } } }
            if (!hasCuttingLayer) { foreach (Circle2D c in rawGeom.Circles) { if (!IsNonCuttingLayer(c.Layer)) { hasCuttingLayer = true; break; } } }
            if (!hasCuttingLayer) { foreach (Polyline2D pl in rawGeom.Polylines) { if (!IsNonCuttingLayer(pl.Layer)) { hasCuttingLayer = true; break; } } }

            // Collect primitive bounding boxes for Union-Find clustering
            List<object> prims = new List<object>();
            List<double[]> boxes = new List<double[]>(); // minX, minY, maxX, maxY
            List<object> markingPrims = new List<object>();
            foreach (Line2D ml in rawGeom.MarkingLines) markingPrims.Add(ml);
            foreach (Arc2D ma in rawGeom.MarkingArcs) markingPrims.Add(ma);
            foreach (Circle2D mc in rawGeom.MarkingCircles) markingPrims.Add(mc);
            foreach (Polyline2D mpl in rawGeom.MarkingPolylines) markingPrims.Add(mpl);

            foreach (Line2D l in rawGeom.Lines)
            {
                if (hasCuttingLayer && IsNonCuttingLayer(l.Layer)) { markingPrims.Add(l); continue; }
                prims.Add(l);
                boxes.Add(new double[] {
                    Math.Min(l.Start.X, l.End.X), Math.Min(l.Start.Y, l.End.Y),
                    Math.Max(l.Start.X, l.End.X), Math.Max(l.Start.Y, l.End.Y)
                });
            }
            foreach (Arc2D a in rawGeom.Arcs)
            {
                if (hasCuttingLayer && IsNonCuttingLayer(a.Layer)) { markingPrims.Add(a); continue; }
                List<Point2D> pts = a.ToPoints(12);
                prims.Add(a);
                boxes.Add(PointsBBox(pts));
            }
            foreach (Circle2D c in rawGeom.Circles)
            {
                if (hasCuttingLayer && IsNonCuttingLayer(c.Layer)) { markingPrims.Add(c); continue; }
                prims.Add(c);
                boxes.Add(new double[] {
                    c.Center.X - c.Radius, c.Center.Y - c.Radius,
                    c.Center.X + c.Radius, c.Center.Y + c.Radius
                });
            }
            foreach (Polyline2D pl in rawGeom.Polylines)
            {
                if (pl.Points == null || pl.Points.Count == 0) continue;
                if (hasCuttingLayer && IsNonCuttingLayer(pl.Layer)) { markingPrims.Add(pl); continue; }
                prims.Add(pl);
                boxes.Add(PointsBBox(pl.Points));
            }

            if (prims.Count == 0 && markingPrims.Count > 0)
            {
                foreach (object mp in markingPrims)
                {
                    if (mp is Line2D)
                    {
                        Line2D l = (Line2D)mp;
                        prims.Add(l);
                        boxes.Add(new double[] {
                            Math.Min(l.Start.X, l.End.X), Math.Min(l.Start.Y, l.End.Y),
                            Math.Max(l.Start.X, l.End.X), Math.Max(l.Start.Y, l.End.Y)
                        });
                    }
                    else if (mp is Arc2D)
                    {
                        Arc2D a = (Arc2D)mp;
                        prims.Add(a);
                        boxes.Add(PointsBBox(a.ToPoints(12)));
                    }
                    else if (mp is Circle2D)
                    {
                        Circle2D c = (Circle2D)mp;
                        prims.Add(c);
                        boxes.Add(new double[] {
                            c.Center.X - c.Radius, c.Center.Y - c.Radius,
                            c.Center.X + c.Radius, c.Center.Y + c.Radius
                        });
                    }
                    else if (mp is Polyline2D)
                    {
                        Polyline2D pl = (Polyline2D)mp;
                        if (pl.Points == null || pl.Points.Count == 0) continue;
                        prims.Add(pl);
                        boxes.Add(PointsBBox(pl.Points));
                    }
                }
                markingPrims.Clear();
            }

            if (prims.Count == 0)
            {
                return results;
            }

            int n = prims.Count;
            bool[] skipFramePrim = new bool[n];
            List<GroupFrameInfo> groupFrames = new List<GroupFrameInfo>();

            // Pre-clustering: detect closed axis-aligned rect frames (e.g., green outer box or labeled group frame) BEFORE Union-Find so they don't swallow parts inside
            for (int i = 0; i < n; i++)
            {
                Polyline2D pl = prims[i] as Polyline2D;
                if (pl == null) continue;
                double[] fb = boxes[i];
                if (!IsAxisAlignedRectPolyline(pl, fb)) continue;
                double fw = fb[2] - fb[0];
                double fh = fb[3] - fb[1];
                double fArea = fw * fh;
                if (fw < 200.0 || fh < 100.0 || fArea < 40000.0) continue;
                bool isColoredOrLabeled = (pl.ColorIndex != 7 && pl.ColorIndex != 0) || HasGroupHeaderTextInside(fb, posTexts);
                if (!isColoredOrLabeled) continue;

                int enclosedParts = 0;
                for (int j = 0; j < n; j++)
                {
                    if (i == j) continue;
                    // Count closed polylines or arcs strictly inside (prevents mistaking 2 bend lines or holes in 1 part for a frame)
                    if (!(prims[j] is Polyline2D || prims[j] is Arc2D)) continue;
                    double[] cb = boxes[j];
                    double cw = cb[2] - cb[0];
                    double ch = cb[3] - cb[1];
                    if ((cw < 10.0 && ch < 10.0) || cw * ch < 100.0) continue;
                    if (cb[0] >= fb[0] + 1.0 && cb[1] >= fb[1] + 1.0 &&
                        cb[2] <= fb[2] - 1.0 && cb[3] <= fb[3] - 1.0 &&
                        fArea > cw * ch * 1.8)
                    {
                        enclosedParts++;
                        if (enclosedParts >= 2) break;
                    }
                }

                if (enclosedParts >= 2)
                {
                    skipFramePrim[i] = true;
                    GroupFrameInfo gfi = new GroupFrameInfo();
                    gfi.BBox = fb;
                    gfi.Material = "";
                    gfi.Thickness = 0;
                    groupFrames.Add(gfi);
                }
            }

            // Color filtering: when white/default (ACI 7/0) cutting contours exist, exclude colored non-frame entities (e.g., yellow marking/bend/text)
            int whiteCount = 0;
            int coloredCount = 0;
            int totalNonFrame = 0;
            bool hasWhiteClosed = false;
            for (int i = 0; i < n; i++)
            {
                if (skipFramePrim[i]) continue;
                totalNonFrame++;
                int col = GetPrimitiveColor(prims[i]);
                if (col == 7 || col == 0)
                {
                    whiteCount++;
                    Polyline2D pl = prims[i] as Polyline2D;
                    if ((pl != null && pl.IsClosed) || prims[i] is Circle2D)
                    {
                        hasWhiteClosed = true;
                    }
                }
                else
                {
                    coloredCount++;
                }
            }
            if (coloredCount > 0 && (hasWhiteClosed || (whiteCount > 0 && whiteCount * 5 >= totalNonFrame)))
            {
                for (int i = 0; i < n; i++)
                {
                    if (skipFramePrim[i]) continue;
                    int col = GetPrimitiveColor(prims[i]);
                    if (col != 7 && col != 0)
                    {
                        skipFramePrim[i] = true;
                        markingPrims.Add(prims[i]);
                    }
                }
            }

            int[] parent = new int[n];
            List<Line2D>[] primSegs = new List<Line2D>[n];
            for (int i = 0; i < n; i++)
            {
                parent[i] = i;
                primSegs[i] = ExtractPrimitiveSegments(prims[i]);
            }

            double tol = 1.5;
            for (int i = 0; i < n; i++)
            {
                if (skipFramePrim[i]) continue;
                double[] a = boxes[i];
                for (int j = i + 1; j < n; j++)
                {
                    if (skipFramePrim[j]) continue;
                    if (Find(parent, i) == Find(parent, j)) continue;
                    double[] b = boxes[j];
                    bool bboxOverlap =
                        a[0] - tol <= b[2] && a[2] + tol >= b[0] &&
                        a[1] - tol <= b[3] && a[3] + tol >= b[1];
                    if (bboxOverlap && PrimitivesActuallyTouch(primSegs[i], primSegs[j], tol))
                    {
                        Union(parent, i, j);
                    }
                }
            }

            Dictionary<int, List<int>> clusterMap = new Dictionary<int, List<int>>();
            for (int i = 0; i < n; i++)
            {
                if (skipFramePrim[i]) continue;
                int root = Find(parent, i);
                List<int> list;
                if (!clusterMap.TryGetValue(root, out list))
                {
                    list = new List<int>();
                    clusterMap[root] = list;
                }
                list.Add(i);
            }

            // Build world bbox per cluster and filter tiny noise (<5x5mm)
            List<KeyValuePair<double[], List<int>>> clusters = new List<KeyValuePair<double[], List<int>>>();
            foreach (List<int> indices in clusterMap.Values)
            {
                double minX = double.MaxValue, minY = double.MaxValue;
                double maxX = double.MinValue, maxY = double.MinValue;
                foreach (int idx in indices)
                {
                    double[] b = boxes[idx];
                    if (b[0] < minX) minX = b[0];
                    if (b[1] < minY) minY = b[1];
                    if (b[2] > maxX) maxX = b[2];
                    if (b[3] > maxY) maxY = b[3];
                }
                double cw = maxX - minX;
                double ch = maxY - minY;
                if (cw < 0.05 && ch < 0.05) continue;
                clusters.Add(new KeyValuePair<double[], List<int>>(new double[] { minX, minY, maxX, maxY }, indices));
            }

            // Also detect 4-line enclosing group frames after clustering
            List<TextEntity> partTexts = posTexts;
            if (clusters.Count >= 3)
            {
                bool[] isFrame = new bool[clusters.Count];
                for (int i = 0; i < clusters.Count; i++)
                {
                    double[] fb = clusters[i].Key;
                    if (!IsAxisAlignedRectCluster(clusters[i].Value, prims, fb)) continue;
                    bool clusterIsColored = false;
                    foreach (int idx in clusters[i].Value)
                    {
                        int col = GetPrimitiveColor(prims[idx]);
                        if (col != 7 && col != 0) { clusterIsColored = true; break; }
                    }
                    if (!clusterIsColored && !HasGroupHeaderTextInside(fb, posTexts)) continue;
                    int enclosedCount = 0;
                    for (int j = 0; j < clusters.Count; j++)
                    {
                        if (i == j) continue;
                        if (clusters[j].Value.Count == 1 && prims[clusters[j].Value[0]] is Circle2D) continue;
                        double[] cb = clusters[j].Key;
                        double cw = cb[2] - cb[0];
                        double ch = cb[3] - cb[1];
                        if ((cw < 10.0 && ch < 10.0) || cw * ch < 100.0) continue;
                        if (cb[0] >= fb[0] - 1.0 && cb[1] >= fb[1] - 1.0 &&
                            cb[2] <= fb[2] + 1.0 && cb[3] <= fb[3] + 1.0 &&
                            (fb[2] - fb[0]) * (fb[3] - fb[1]) > cw * ch * 1.8)
                        {
                            enclosedCount++;
                        }
                    }
                    if (enclosedCount >= 2)
                    {
                        isFrame[i] = true;
                    }
                }

                List<KeyValuePair<double[], List<int>>> nonFrames = new List<KeyValuePair<double[], List<int>>>();
                for (int i = 0; i < clusters.Count; i++)
                {
                    if (isFrame[i])
                    {
                        GroupFrameInfo gfi = new GroupFrameInfo();
                        gfi.BBox = clusters[i].Key;
                        gfi.Material = "";
                        gfi.Thickness = 0;
                        groupFrames.Add(gfi);
                    }
                    else
                    {
                        nonFrames.Add(clusters[i]);
                    }
                }
                clusters = nonFrames;
            }

            List<RowHeaderInfo> looseRowHeaders = new List<RowHeaderInfo>();
            {
                // Extract Material / Thickness from header texts (groupFrames or rowHeaders) and keep them out of part label matching
                List<TextEntity> filtered = new List<TextEntity>(posTexts.Count);
                foreach (TextEntity te in posTexts)
                {
                    string cleaned = CleanMText(te.Text);
                    string gm;
                    double gt;
                    bool usedAsHeader = false;
                    if (!string.IsNullOrEmpty(cleaned) && TryParseGroupHeaderText(cleaned, out gm, out gt))
                    {
                        bool insideChild = false;
                        foreach (KeyValuePair<double[], List<int>> cl in clusters)
                        {
                            double[] cb = cl.Key;
                            if (te.X >= cb[0] && te.X <= cb[2] && te.Y >= cb[1] && te.Y <= cb[3])
                            {
                                insideChild = true;
                                break;
                            }
                        }

                        if (groupFrames.Count > 0)
                        {
                            foreach (GroupFrameInfo gfi in groupFrames)
                            {
                                double[] fb = gfi.BBox;
                                if (te.X >= fb[0] - 5.0 && te.X <= fb[2] + 5.0 &&
                                    te.Y >= fb[1] - 5.0 && te.Y <= fb[3] + 5.0)
                                {
                                    if (!insideChild || te.Y >= fb[3] - (fb[3] - fb[1]) * 0.2)
                                    {
                                        if (string.IsNullOrEmpty(gfi.Material) && !string.IsNullOrEmpty(gm)) gfi.Material = gm;
                                        if (gfi.Thickness <= 0 && gt > 0) gfi.Thickness = gt;
                                        usedAsHeader = true;
                                    }
                                }
                            }
                        }

                        if (!usedAsHeader && !insideChild)
                        {
                            RowHeaderInfo rh = new RowHeaderInfo();
                            rh.X = te.X;
                            rh.Y = te.Y;
                            rh.Material = gm;
                            rh.Thickness = gt;
                            looseRowHeaders.Add(rh);
                            usedAsHeader = true;
                        }
                    }
                    if (!usedAsHeader) filtered.Add(te);
                }
                partTexts = filtered;
            }

            // Merge clusters that are actually inside another cluster's outer polygon (e.g., isolated holes or slots)
            bool merged = true;
            while (merged && clusters.Count > 1)
            {
                merged = false;
                for (int i = 0; i < clusters.Count && !merged; i++)
                {
                    double[] a = clusters[i].Key;
                    Point2D repPt = GetClusterRepresentativePoint(clusters[i].Value, primSegs);
                    for (int j = 0; j < clusters.Count; j++)
                    {
                        if (i == j) continue;
                        double[] b = clusters[j].Key;
                        if (a[0] >= b[0] - 0.5 && a[1] >= b[1] - 0.5 && a[2] <= b[2] + 0.5 && a[3] <= b[3] + 0.5)
                        {
                            List<Point2D> hostPoly = GetClusterOuterPolygon(clusters[j].Value, prims);
                            Point2D localRep = new Point2D(repPt.X - b[0], repPt.Y - b[1]);
                            if (hostPoly != null && hostPoly.Count >= 3 && IsPointInsidePoly(localRep, hostPoly))
                            {
                                clusters[j].Value.AddRange(clusters[i].Value);
                                clusters.RemoveAt(i);
                                merged = true;
                                break;
                            }
                        }
                    }
                }
            }

            if (clusters.Count == 0) return results;

            // Filter standalone tiny noise (<5x5mm, or <12x28mm exploded text when larger parts exist) AFTER inner holes/slots have merged into their host parts
            {
                bool hasLarge = false;
                for (int i = 0; i < clusters.Count; i++)
                {
                    double[] cb = clusters[i].Key;
                    if ((cb[2] - cb[0]) >= 30.0 || (cb[3] - cb[1]) >= 30.0) { hasLarge = true; break; }
                }
                List<KeyValuePair<double[], List<int>>> keptClusters = new List<KeyValuePair<double[], List<int>>>(clusters.Count);
                for (int i = 0; i < clusters.Count; i++)
                {
                    double[] cb = clusters[i].Key;
                    double cw = cb[2] - cb[0];
                    double ch = cb[3] - cb[1];
                    if (cw < 5.0 && ch < 5.0) continue;
                    if (mergeDuplicates && hasLarge && ((cw < 12.0 && ch < 28.0) || (ch < 12.0 && cw < 28.0))) continue;
                    keptClusters.Add(clusters[i]);
                }
                clusters = keptClusters;
            }

            if (clusters.Count == 0) return results;

            // Sort clusters: top-to-bottom (higher Y first, bucketed), then left-to-right
            clusters = clusters
                .OrderByDescending(c => Math.Round((c.Key[1] + c.Key[3]) * 0.5 / 200.0))
                .ThenBy(c => c.Key[0])
                .ToList();

            List<double[]> looseRectFrames = CollectRectFrameBoxes(rawGeom);
            List<double[]> allClusterBoxes = new List<double[]>(clusters.Count);
            foreach (KeyValuePair<double[], List<int>> cl in clusters) allClusterBoxes.Add(cl.Key);

            List<bool> hasExplicitNames = new List<bool>();
            List<bool> partHasClosed = new List<bool>();
            List<bool> partInsideLabeledFrame = new List<bool>();
            List<double> partMaxDim = new List<double>();
            List<double[]> partWorldBoxes = new List<double[]>();
            List<List<int>> partClusterIndices = new List<List<int>>();
            int partIdx = 1;
            foreach (KeyValuePair<double[], List<int>> cl in clusters)
            {
                DxfGeometry g = new DxfGeometry();
                foreach (int idx in cl.Value)
                {
                    object obj = prims[idx];
                    if (obj is Line2D) { Line2D l = (Line2D)obj; g.Lines.Add(new Line2D(l.Start, l.End, l.Layer)); }
                    else if (obj is Arc2D) { Arc2D a = (Arc2D)obj; g.Arcs.Add(new Arc2D(a.Center, a.Radius, a.StartAngleDeg, a.EndAngleDeg, a.Layer)); }
                    else if (obj is Circle2D) { Circle2D c = (Circle2D)obj; g.Circles.Add(new Circle2D(c.Center, c.Radius, c.Layer)); }
                    else if (obj is Polyline2D) { Polyline2D pl = (Polyline2D)obj; g.Polylines.Add(new Polyline2D(new List<Point2D>(pl.Points), pl.IsClosed, pl.Layer)); }
                }
                AnalyzeContoursAndArea(g);
                if (!g.HasClosedContour && g.Circles.Count == 0 && (g.Lines.Count + g.Arcs.Count + g.Polylines.Count) <= 1 &&
                    (clusters.Count > 1 || g.Width < 2.0 || g.Height < 2.0))
                {
                    foreach (int idx in cl.Value) markingPrims.Add(prims[idx]);
                    continue;
                }

                double[] partFrame = FindEnclosingSinglePartFrame(cl.Key, looseRectFrames, allClusterBoxes);

                PartItem part = new PartItem();
                part.Selected = true;
                part.SourcePath = filePath;
                part.IsManual = false;
                part.Geometry = g;
                part.Length = Math.Round(Math.Max(g.Width, g.Height), 1);
                part.Width = Math.Round(Math.Min(g.Width, g.Height), 1);
                part.Material = "";
                part.Thickness = (fileThk > 0) ? fileThk : 0;
                part.Quantity = (clusters.Count == 1 && fileQty > 0) ? fileQty : 1;

                // Apply enclosing group frame Material / Thickness if found
                bool inLabeledFrame = false;
                if (groupFrames.Count > 0)
                {
                    double pcx = (cl.Key[0] + cl.Key[2]) * 0.5;
                    double pcy = (cl.Key[1] + cl.Key[3]) * 0.5;
                    GroupFrameInfo bestFrame = null;
                    double bestArea = double.MaxValue;
                    foreach (GroupFrameInfo gfi in groupFrames)
                    {
                        double[] fb = gfi.BBox;
                        if (pcx >= fb[0] && pcx <= fb[2] && pcy >= fb[1] && pcy <= fb[3])
                        {
                            double area = (fb[2] - fb[0]) * (fb[3] - fb[1]);
                            if (area < bestArea)
                            {
                                bestArea = area;
                                bestFrame = gfi;
                            }
                        }
                    }
                    if (bestFrame != null)
                    {
                        if (string.IsNullOrEmpty(part.Material) && !string.IsNullOrEmpty(bestFrame.Material))
                        {
                            part.Material = bestFrame.Material;
                        }
                        if (part.Thickness <= 0 && bestFrame.Thickness > 0)
                        {
                            part.Thickness = bestFrame.Thickness;
                        }
                        if (bestFrame.Thickness > 0 || !string.IsNullOrEmpty(bestFrame.Material))
                        {
                            inLabeledFrame = true;
                        }
                    }
                }

                if ((string.IsNullOrEmpty(part.Material) || part.Thickness <= 0) && looseRowHeaders.Count > 0)
                {
                    RowHeaderInfo rh = FindNearestRowHeader(partFrame ?? cl.Key, looseRowHeaders);
                    if (rh != null)
                    {
                        if (string.IsNullOrEmpty(part.Material) && !string.IsNullOrEmpty(rh.Material)) part.Material = rh.Material;
                        if (part.Thickness <= 0 && rh.Thickness > 0) part.Thickness = rh.Thickness;
                    }
                }
                if (part.Thickness <= 0) part.Thickness = Math.Max(0, defaultThickness);

                // Try find closest nearby text label for this cluster
                string detectedName;
                int detectedQty;
                double detectedThk;
                bool explicitName = false;
                if (TryFindClusterLabel(cl.Key, partFrame, partTexts, out detectedName, out detectedQty, out detectedThk))
                {
                    part.Name = detectedName;
                    explicitName = true;
                    if (detectedQty > 0) part.Quantity = detectedQty;
                    if (detectedThk > 0) part.Thickness = detectedThk;
                }
                else
                {
                    part.Name = string.Format("{0}_{1:00}", prefix, partIdx);
                }

                partIdx++;
                results.Add(part);
                hasExplicitNames.Add(explicitName);
                partHasClosed.Add(g.HasClosedContour);
                partInsideLabeledFrame.Add(inLabeledFrame);
                partMaxDim.Add(Math.Max(g.Width, g.Height));
                partWorldBoxes.Add(cl.Key);
                partClusterIndices.Add(cl.Value);
            }

            // Drop stray open curves/splines when at least one closed part exists, and drop small exploded title-block junk outside labeled frames
            bool anyClosed = false;
            int labeledCount = 0;
            for (int i = 0; i < results.Count; i++)
            {
                if (partHasClosed[i]) anyClosed = true;
                if (partInsideLabeledFrame[i]) labeledCount++;
            }
            if (anyClosed || labeledCount >= 2)
            {
                List<PartItem> kept = new List<PartItem>(results.Count);
                List<bool> keptExp = new List<bool>(hasExplicitNames.Count);
                List<double[]> keptBoxes = new List<double[]>(partWorldBoxes.Count);
                for (int i = 0; i < results.Count; i++)
                {
                    if (anyClosed && !partHasClosed[i])
                    {
                        foreach (int idx in partClusterIndices[i]) markingPrims.Add(prims[idx]);
                        continue;
                    }
                    if (labeledCount >= 2 && !partInsideLabeledFrame[i] &&
                        string.IsNullOrEmpty(results[i].Material) && results[i].Thickness <= 0 &&
                        partMaxDim[i] < 120.0)
                    {
                        continue;
                    }
                    kept.Add(results[i]);
                    keptExp.Add(hasExplicitNames[i]);
                    keptBoxes.Add(partWorldBoxes[i]);
                }
                if (kept.Count > 0)
                {
                    results = kept;
                    hasExplicitNames = keptExp;
                    partWorldBoxes = keptBoxes;
                }
            }

            AttachMarkingPrimitivesToParts(markingPrims, results, partWorldBoxes);

            if (mergeDuplicates && results.Count > 1)
            {
                results = DeduplicateParts(results, hasExplicitNames, prefix);
            }

            return results;
        }

        private static bool TryParseGroupHeaderText(string text, out string material, out double thickness)
        {
            material = "";
            thickness = 0;
            if (string.IsNullOrWhiteSpace(text)) return false;
            string s = text.Trim();

            // e.g., "3 mm 5052", "3mm 5052", "2.0mm SS400"
            Match mLead = Regex.Match(s, @"^(\d+(?:[.,]\d+)?)\s*mm\s+([A-Za-z0-9\-_]+)$", RegexOptions.IgnoreCase);
            if (mLead.Success)
            {
                double t;
                if (double.TryParse(mLead.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out t) && t > 0 && t <= 300)
                {
                    thickness = t;
                    material = mLead.Groups[2].Value.Trim();
                    return true;
                }
            }

            // e.g., "SS400 2mm", "5052 3mm", "SS400 2"
            Match mTrail = Regex.Match(s, @"^([A-Za-z][A-Za-z0-9\-_]*)\s+(\d+(?:[.,]\d+)?)\s*(?:mm)?$", RegexOptions.IgnoreCase);
            if (mTrail.Success)
            {
                double t;
                if (double.TryParse(mTrail.Groups[2].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out t) && t > 0 && t <= 300)
                {
                    material = mTrail.Groups[1].Value.Trim();
                    thickness = t;
                    return true;
                }
            }

            // e.g., "3 mm"
            Match mOnlyThk = Regex.Match(s, @"^(\d+(?:[.,]\d+)?)\s*mm$", RegexOptions.IgnoreCase);
            if (mOnlyThk.Success)
            {
                double t;
                if (double.TryParse(mOnlyThk.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out t) && t > 0 && t <= 300)
                {
                    thickness = t;
                    return true;
                }
            }

            return false;
        }

        private static List<PartItem> DeduplicateParts(List<PartItem> parts, List<bool> hasExplicitNames, string prefix)
        {
            List<PartItem> merged = new List<PartItem>();
            List<bool> mergedExplicit = new List<bool>();

            for (int i = 0; i < parts.Count; i++)
            {
                PartItem cand = parts[i];
                bool candExplicit = (i < hasExplicitNames.Count) ? hasExplicitNames[i] : false;
                int matchIdx = -1;

                for (int m = 0; m < merged.Count; m++)
                {
                    PartItem existing = merged[m];
                    if (!string.Equals((existing.Material ?? "").Trim(), (cand.Material ?? "").Trim(), StringComparison.OrdinalIgnoreCase)) continue;
                    if (Math.Abs(existing.Thickness - cand.Thickness) > 0.05) continue;

                    bool bothExplicitSameName = mergedExplicit[m] && candExplicit &&
                        string.Equals(existing.Name, cand.Name, StringComparison.OrdinalIgnoreCase) &&
                        Math.Abs(existing.Length - cand.Length) <= 2.0 &&
                        Math.Abs(existing.Width - cand.Width) <= 2.0;

                    if (bothExplicitSameName || AreGeometriesCongruentByRotation(existing.Geometry, cand.Geometry))
                    {
                        matchIdx = m;
                        break;
                    }
                }

                if (matchIdx >= 0)
                {
                    merged[matchIdx].Quantity += cand.Quantity;
                    if (!mergedExplicit[matchIdx] && candExplicit)
                    {
                        merged[matchIdx].Name = cand.Name;
                        mergedExplicit[matchIdx] = true;
                    }
                }
                else
                {
                    merged.Add(cand);
                    mergedExplicit.Add(candExplicit);
                }
            }

            int autoIdx = 1;
            for (int i = 0; i < merged.Count; i++)
            {
                if (!mergedExplicit[i])
                {
                    merged[i].Name = string.Format("{0}_{1:00}", prefix, autoIdx);
                    autoIdx++;
                }
            }

            return merged;
        }

        private static bool AreGeometriesCongruentByRotation(DxfGeometry a, DxfGeometry b)
        {
            if (a == null || b == null) return false;
            int holesA = (a.Holes != null) ? a.Holes.Count : 0;
            int holesB = (b.Holes != null) ? b.Holes.Count : 0;
            if (holesA != holesB) return false;

            double maxDimA = Math.Max(a.Width, a.Height);
            double minDimA = Math.Min(a.Width, a.Height);
            double maxDimB = Math.Max(b.Width, b.Height);
            double minDimB = Math.Min(b.Width, b.Height);
            if (Math.Abs(maxDimA - maxDimB) > Math.Max(3.0, maxDimA * 0.05) &&
                Math.Abs(a.NetAreaMm2 - b.NetAreaMm2) > Math.Max(25.0, Math.Max(a.NetAreaMm2, b.NetAreaMm2) * 0.03))
            {
                return false;
            }

            double areaDiff = Math.Abs(a.NetAreaMm2 - b.NetAreaMm2);
            double areaTol = Math.Max(25.0, Math.Max(a.NetAreaMm2, b.NetAreaMm2) * 0.03);
            if (areaDiff > areaTol) return false;

            List<Point2D> polyA = a.OuterPolygon;
            List<Point2D> polyB = b.OuterPolygon;
            if (polyA == null || polyB == null || polyA.Count < 3 || polyB.Count < 3)
            {
                return Math.Abs(maxDimA - maxDimB) <= 2.0 && Math.Abs(minDimA - minDimB) <= 2.0;
            }

            double perimA = PolygonPerimeter(polyA);
            double perimB = PolygonPerimeter(polyB);
            if (Math.Abs(perimA - perimB) > Math.Max(10.0, Math.Max(perimA, perimB) * 0.03))
            {
                return false;
            }

            if (holesA > 0)
            {
                List<double> rA = a.Holes.Select(h => h.Radius).OrderBy(r => r).ToList();
                List<double> rB = b.Holes.Select(h => h.Radius).OrderBy(r => r).ToList();
                for (int i = 0; i < holesA; i++)
                {
                    if (Math.Abs(rA[i] - rB[i]) > 0.8) return false;
                }
            }

            Point2D cA = PolygonCentroid(polyA);
            Point2D cB = PolygonCentroid(polyB);

            // Find longest edge of polyA
            double longestLen = -1;
            double longestAngA = 0;
            for (int i = 0; i < polyA.Count; i++)
            {
                Point2D p1 = polyA[i];
                Point2D p2 = polyA[(i + 1) % polyA.Count];
                double dx = p2.X - p1.X;
                double dy = p2.Y - p1.Y;
                double len = Math.Sqrt(dx * dx + dy * dy);
                if (len > longestLen)
                {
                    longestLen = len;
                    longestAngA = Math.Atan2(dy, dx);
                }
            }

            List<double> candAngles = new List<double>();
            double edgeLenTol = Math.Max(2.5, longestLen * 0.06);
            for (int i = 0; i < polyB.Count; i++)
            {
                Point2D p1 = polyB[i];
                Point2D p2 = polyB[(i + 1) % polyB.Count];
                double dx = p2.X - p1.X;
                double dy = p2.Y - p1.Y;
                double len = Math.Sqrt(dx * dx + dy * dy);
                if (Math.Abs(len - longestLen) <= edgeLenTol)
                {
                    candAngles.Add(longestAngA - Math.Atan2(dy, dx));
                    if (candAngles.Count >= 6) break;
                }
            }

            if (candAngles.Count == 0)
            {
                candAngles.Add(0.0);
                candAngles.Add(Math.PI * 0.5);
                candAngles.Add(Math.PI);
                candAngles.Add(Math.PI * 1.5);
            }

            double vertTolSq = 2.5 * 2.5;
            foreach (double rotRad in candAngles)
            {
                double cos = Math.Cos(rotRad);
                double sin = Math.Sin(rotRad);

                List<Point2D> rotB = new List<Point2D>(polyB.Count);
                for (int i = 0; i < polyB.Count; i++)
                {
                    double dx = polyB[i].X - cB.X;
                    double dy = polyB[i].Y - cB.Y;
                    rotB.Add(new Point2D(cA.X + dx * cos - dy * sin, cA.Y + dx * sin + dy * cos));
                }

                bool ok = true;
                for (int i = 0; i < rotB.Count; i++)
                {
                    if (MinDistToPolygonBoundarySq(rotB[i], polyA) > vertTolSq)
                    {
                        ok = false;
                        break;
                    }
                }
                if (!ok) continue;

                for (int i = 0; i < polyA.Count; i++)
                {
                    if (MinDistToPolygonBoundarySq(polyA[i], rotB) > vertTolSq)
                    {
                        ok = false;
                        break;
                    }
                }
                if (!ok) continue;

                if (holesA > 0)
                {
                    for (int i = 0; i < holesB; i++)
                    {
                        double dx = b.Holes[i].Center.X - cB.X;
                        double dy = b.Holes[i].Center.Y - cB.Y;
                        double rx = cA.X + dx * cos - dy * sin;
                        double ry = cA.Y + dx * sin + dy * cos;
                        bool matchedHole = false;
                        for (int j = 0; j < holesA; j++)
                        {
                            double hdx = a.Holes[j].Center.X - rx;
                            double hdy = a.Holes[j].Center.Y - ry;
                            if (hdx * hdx + hdy * hdy <= vertTolSq && Math.Abs(a.Holes[j].Radius - b.Holes[i].Radius) <= 0.8)
                            {
                                matchedHole = true;
                                break;
                            }
                        }
                        if (!matchedHole)
                        {
                            ok = false;
                            break;
                        }
                    }
                }

                if (ok) return true;
            }

            return false;
        }

        private static double PolygonPerimeter(List<Point2D> poly)
        {
            double p = 0;
            for (int i = 0; i < poly.Count; i++)
            {
                p += poly[i].DistanceTo(poly[(i + 1) % poly.Count]);
            }
            return p;
        }

        private static Point2D PolygonCentroid(List<Point2D> poly)
        {
            double sumX = 0, sumY = 0;
            for (int i = 0; i < poly.Count; i++)
            {
                sumX += poly[i].X;
                sumY += poly[i].Y;
            }
            return new Point2D(sumX / poly.Count, sumY / poly.Count);
        }

        private static double MinDistToPolygonBoundarySq(Point2D p, List<Point2D> poly)
        {
            double best = double.MaxValue;
            int n = poly.Count;
            for (int i = 0; i < n; i++)
            {
                Point2D a = poly[i];
                Point2D b = poly[(i + 1) % n];
                double dx = b.X - a.X;
                double dy = b.Y - a.Y;
                double lenSq = dx * dx + dy * dy;
                double dSq;
                if (lenSq < 1e-9)
                {
                    double ex = p.X - a.X;
                    double ey = p.Y - a.Y;
                    dSq = ex * ex + ey * ey;
                }
                else
                {
                    double t = ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / lenSq;
                    if (t < 0) t = 0;
                    else if (t > 1) t = 1;
                    double rx = p.X - (a.X + t * dx);
                    double ry = p.Y - (a.Y + t * dy);
                    dSq = rx * rx + ry * ry;
                }
                if (dSq < best) best = dSq;
            }
            return best;
        }

        private static bool TryFindClusterLabel(double[] bbox, List<TextEntity> texts,
            out string partName, out int qty, out double thk)
        {
            return TryFindClusterLabel(bbox, null, texts, out partName, out qty, out thk);
        }

        private static bool TryFindClusterLabel(double[] bbox, double[] frameBBox, List<TextEntity> texts,
            out string partName, out int qty, out double thk)
        {
            partName = "";
            qty = 0;
            thk = 0;
            if (texts == null || texts.Count == 0) return false;

            double bestScore = double.MaxValue;
            string bestRaw = "";

            // Pass 1: If part is enclosed by a dedicated single-part frame (e.g. DTC_FRAME_RED), match its top-left or inside label
            if (frameBBox != null)
            {
                double fcx = (frameBBox[0] + frameBBox[2]) * 0.5;
                double fcy = (frameBBox[1] + frameBBox[3]) * 0.5;
                foreach (TextEntity te in texts)
                {
                    string cleaned = CleanMText(te.Text);
                    if (string.IsNullOrWhiteSpace(cleaned)) continue;
                    double dummyNum;
                    if (double.TryParse(cleaned.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out dummyNum)) continue;
                    string gm;
                    double gt;
                    if (TryParseGroupHeaderText(cleaned, out gm, out gt)) continue;

                    bool aboveFrame =
                        te.X >= frameBBox[0] - 30.0 && te.X <= frameBBox[2] + 30.0 &&
                        te.Y >= frameBBox[3] - 25.0 && te.Y <= frameBBox[3] + 80.0;
                    bool insideFrame =
                        te.X >= frameBBox[0] - 5.0 && te.X <= frameBBox[2] + 5.0 &&
                        te.Y >= frameBBox[1] - 5.0 && te.Y <= frameBBox[3] + 5.0;

                    if (!aboveFrame && !insideFrame) continue;

                    double score;
                    if (aboveFrame)
                    {
                        double dx = te.X - frameBBox[0];
                        double dy = te.Y - frameBBox[3];
                        score = Math.Sqrt(dx * dx + dy * dy);
                    }
                    else
                    {
                        double dx = te.X - fcx;
                        double dy = te.Y - fcy;
                        score = Math.Sqrt(dx * dx + dy * dy) + 20.0;
                    }

                    if (score < bestScore)
                    {
                        bestScore = score;
                        bestRaw = cleaned;
                    }
                }
            }

            // Pass 2: Fallback to bbox-edge + estimated text-width proximity (avoids wide strips stealing labels from rows below)
            if (string.IsNullOrEmpty(bestRaw))
            {
                double w = bbox[2] - bbox[0];
                double h = bbox[3] - bbox[1];
                double marginX = Math.Max(150.0, Math.Min(300.0, w * 0.35));
                double marginY = Math.Max(120.0, Math.Min(250.0, h * 0.5 + 80.0));

                foreach (TextEntity te in texts)
                {
                    string cleaned = CleanMText(te.Text);
                    if (string.IsNullOrWhiteSpace(cleaned)) continue;
                    double dummyNum;
                    if (double.TryParse(cleaned.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out dummyNum)) continue;
                    string gm;
                    double gt;
                    if (TryParseGroupHeaderText(cleaned, out gm, out gt)) continue;

                    double estTextW = cleaned.Length * ((te.Height > 1.0) ? te.Height * 0.7 : 18.0);
                    if (te.X > bbox[2] + marginX || (te.X + estTextW) < bbox[0] - marginX) continue;
                    if (te.Y < bbox[1] - marginY || te.Y > bbox[3] + marginY) continue;

                    double dx = 0;
                    if (te.X > bbox[2]) dx = te.X - bbox[2];
                    else if (te.X + estTextW < bbox[0]) dx = bbox[0] - (te.X + estTextW);

                    double dy = 0;
                    if (te.Y > bbox[3]) dy = te.Y - bbox[3];
                    else if (te.Y < bbox[1]) dy = bbox[1] - te.Y;

                    double score = Math.Sqrt(dx * dx + dy * dy) + 0.05 * Math.Abs(te.X - bbox[0]);
                    if (te.Y < bbox[1] - 5.0) score += 60.0;

                    if (score < bestScore)
                    {
                        bestScore = score;
                        bestRaw = cleaned;
                    }
                }
            }

            if (string.IsNullOrEmpty(bestRaw)) return false;

            // Extract _SL<qty>, SL:<qty>, QTY:<qty>
            Match qtyM = Regex.Match(bestRaw, @"(?:_SL|_QTY|SL|QTY)[:=\-\s]*(\d+)", RegexOptions.IgnoreCase);
            if (qtyM.Success)
            {
                int q;
                if (int.TryParse(qtyM.Groups[1].Value, out q) && q > 0 && q < 100000) qty = q;
                bestRaw = bestRaw.Remove(qtyM.Index, qtyM.Length).Trim(' ', '_', '-', '|', ':');
            }

            // Optional thickness tag
            Match thkM = Regex.Match(bestRaw, @"(?:^|[_\-\s])(?:PL|T=)(\d+(?:[.,]\d+)?)", RegexOptions.IgnoreCase);
            if (thkM.Success)
            {
                double tv;
                if (double.TryParse(thkM.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out tv) && tv > 0 && tv <= 300)
                {
                    thk = tv;
                }
            }

            partName = bestRaw.Trim();
            return !string.IsNullOrEmpty(partName);
        }

        private static string CleanMText(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            string s = raw;
            s = Regex.Replace(s, @"\\[A-Za-z][^;]*;", "");
            s = s.Replace("\\P", " ").Replace("{", "").Replace("}", "").Trim();
            return Regex.Replace(s, @"\s+", " ");
        }

        private static double[] PointsBBox(List<Point2D> pts)
        {
            double x0 = double.MaxValue, y0 = double.MaxValue;
            double x1 = double.MinValue, y1 = double.MinValue;
            for (int i = 0; i < pts.Count; i++)
            {
                if (pts[i].X < x0) x0 = pts[i].X;
                if (pts[i].Y < y0) y0 = pts[i].Y;
                if (pts[i].X > x1) x1 = pts[i].X;
                if (pts[i].Y > y1) y1 = pts[i].Y;
            }
            return new double[] { x0, y0, x1, y1 };
        }

        private static int Find(int[] parent, int i)
        {
            while (parent[i] != i)
            {
                parent[i] = parent[parent[i]];
                i = parent[i];
            }
            return i;
        }

        private static void Union(int[] parent, int a, int b)
        {
            int ra = Find(parent, a);
            int rb = Find(parent, b);
            if (ra != rb) parent[ra] = rb;
        }

        public static DxfGeometry ParseGeometry(string filePath, List<string> collectedTexts)
        {
            return ParseGeometry(filePath, collectedTexts, 1.0, false);
        }

        public static DxfGeometry ParseGeometry(string filePath, List<string> collectedTexts, double fallbackUnitScale, bool fallbackImperialHint)
        {
            DxfGeometry geom = new DxfGeometry();
            ParseRaw(filePath, geom, collectedTexts, null, null, fallbackUnitScale, fallbackImperialHint);
            SeparateMarkingFromGeometry(geom);
            AnalyzeContoursAndArea(geom);
            return geom;
        }

        private static void ParseRaw(string filePath, DxfGeometry geom, List<string> collectedTexts, List<TextEntity> posTexts)
        {
            ParseRaw(filePath, geom, collectedTexts, posTexts, null, 1.0, false);
        }

        private static void ParseRaw(string filePath, DxfGeometry geom, List<string> collectedTexts, List<TextEntity> posTexts, List<BlockInsertCandidate> topLevelInserts, double fallbackUnitScale, bool fallbackImperialHint)
        {
            string[] lines = File.ReadAllLines(filePath, Encoding.UTF8);

            // Detect UTF-8 mojibake/ANSI is harmless for ASCII DXF group codes.
            List<DxfPair> pairs = new List<DxfPair>(lines.Length / 2 + 1);
            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                int code;
                if (int.TryParse(lines[i].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out code))
                {
                    pairs.Add(new DxfPair(code, lines[i + 1].Trim()));
                }
            }

            Dictionary<string, DxfBlock> blocks = new Dictionary<string, DxfBlock>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, int> layerColors = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> hiddenLayers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<DxfPair> entitiesPairs = new List<DxfPair>();
            double unitScale = 1.0;
            bool imperialMeasurementHint = false;

            int idx = 0;
            while (idx < pairs.Count)
            {
                if (pairs[idx].Code == 0 && string.Equals(pairs[idx].Value, "SECTION", StringComparison.OrdinalIgnoreCase))
                {
                    idx++;
                    string sectionName = "";
                    if (idx < pairs.Count && pairs[idx].Code == 2)
                    {
                        sectionName = pairs[idx].Value.ToUpperInvariant();
                        idx++;
                    }

                    int secStart = idx;
                    while (idx < pairs.Count && !(pairs[idx].Code == 0 && string.Equals(pairs[idx].Value, "ENDSEC", StringComparison.OrdinalIgnoreCase)))
                    {
                        idx++;
                    }
                    int secEnd = idx;

                    if (sectionName == "HEADER")
                    {
                        unitScale = ParseHeaderUnitScale(pairs, secStart, secEnd, out imperialMeasurementHint);
                    }
                    else if (sectionName == "TABLES")
                    {
                        ParseLayerTable(pairs, secStart, secEnd, layerColors, hiddenLayers);
                    }
                    else if (sectionName == "BLOCKS")
                    {
                        ParseBlocksSection(pairs, secStart, secEnd, blocks);
                    }
                    else if (sectionName == "ENTITIES")
                    {
                        for (int k = secStart; k < secEnd; k++)
                        {
                            entitiesPairs.Add(pairs[k]);
                        }
                    }
                }
                idx++;
            }

            if (Math.Abs(unitScale - 1.0) < 1e-6 && !imperialMeasurementHint)
            {
                if (fallbackUnitScale > 1.01) unitScale = fallbackUnitScale;
                else if (fallbackImperialHint) imperialMeasurementHint = true;
            }

            if (Math.Abs(unitScale - 1.0) < 1e-6 && imperialMeasurementHint)
            {
                double rawSpan = ComputeRawSpan(entitiesPairs, blocks);
                if (rawSpan > 0.1 && rawSpan <= 240.0)
                {
                    unitScale = 25.4;
                }
            }

            ParseEntities(entitiesPairs, 0, entitiesPairs.Count, blocks, geom, collectedTexts, posTexts, 0, 0, unitScale, unitScale, 0, 0, topLevelInserts, layerColors, hiddenLayers);
        }

        public static double GetAppliedUnitScale(string filePath)
        {
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath)) return 1.0;
            try
            {
                string[] lines = File.ReadAllLines(filePath, Encoding.UTF8);
                List<DxfPair> pairs = new List<DxfPair>(lines.Length / 2 + 1);
                for (int i = 0; i + 1 < lines.Length; i += 2)
                {
                    int code;
                    if (int.TryParse(lines[i].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out code))
                    {
                        pairs.Add(new DxfPair(code, lines[i + 1].Trim()));
                    }
                }
                double unitScale = 1.0;
                bool imperialHint = false;
                Dictionary<string, DxfBlock> blocks = new Dictionary<string, DxfBlock>(StringComparer.OrdinalIgnoreCase);
                List<DxfPair> entitiesPairs = new List<DxfPair>();
                int idx = 0;
                while (idx < pairs.Count)
                {
                    if (pairs[idx].Code == 0 && string.Equals(pairs[idx].Value, "SECTION", StringComparison.OrdinalIgnoreCase))
                    {
                        idx++;
                        string sectionName = "";
                        if (idx < pairs.Count && pairs[idx].Code == 2)
                        {
                            sectionName = pairs[idx].Value.ToUpperInvariant();
                            idx++;
                        }
                        int secStart = idx;
                        while (idx < pairs.Count && !(pairs[idx].Code == 0 && string.Equals(pairs[idx].Value, "ENDSEC", StringComparison.OrdinalIgnoreCase)))
                        {
                            idx++;
                        }
                        int secEnd = idx;
                        if (sectionName == "HEADER") unitScale = ParseHeaderUnitScale(pairs, secStart, secEnd, out imperialHint);
                        else if (sectionName == "BLOCKS") ParseBlocksSection(pairs, secStart, secEnd, blocks);
                        else if (sectionName == "ENTITIES")
                        {
                            for (int k = secStart; k < secEnd; k++) entitiesPairs.Add(pairs[k]);
                        }
                    }
                    idx++;
                }
                if (Math.Abs(unitScale - 1.0) < 1e-6 && imperialHint)
                {
                    double rawSpan = ComputeRawSpan(entitiesPairs, blocks);
                    if (rawSpan > 0.1 && rawSpan <= 240.0) unitScale = 25.4;
                }
                return unitScale;
            }
            catch
            {
                return 1.0;
            }
        }

        private static double ComputeRawSpan(List<DxfPair> entitiesPairs, Dictionary<string, DxfBlock> blocks)
        {
            double span = ComputePairsSpan(entitiesPairs);
            if (span <= 0.1 && blocks != null && blocks.Count > 0)
            {
                foreach (DxfBlock blk in blocks.Values)
                {
                    if (blk == null || blk.EntityPairs == null) continue;
                    double bs = ComputePairsSpan(blk.EntityPairs);
                    if (bs > span) span = bs;
                }
            }
            return span;
        }

        private static double ComputePairsSpan(List<DxfPair> pairList)
        {
            if (pairList == null || pairList.Count == 0) return 0.0;
            double rMinX = double.MaxValue, rMinY = double.MaxValue;
            double rMaxX = double.MinValue, rMaxY = double.MinValue;
            double maxCircleDiam = 0.0;
            string curEnt = "";
            for (int k = 0; k < pairList.Count; k++)
            {
                int c = pairList[k].Code;
                if (c == 0)
                {
                    curEnt = (pairList[k].Value ?? "").Trim().ToUpperInvariant();
                }
                else if (c == 10 || c == 11)
                {
                    if (curEnt == "INSERT") continue;
                    double vx = ParseDouble(pairList[k].Value);
                    if (vx < rMinX) rMinX = vx;
                    if (vx > rMaxX) rMaxX = vx;
                }
                else if (c == 20 || c == 21)
                {
                    if (curEnt == "INSERT") continue;
                    double vy = ParseDouble(pairList[k].Value);
                    if (vy < rMinY) rMinY = vy;
                    if (vy > rMaxY) rMaxY = vy;
                }
                else if (c == 40 && (curEnt == "CIRCLE" || curEnt == "ARC"))
                {
                    double diam = ParseDouble(pairList[k].Value) * 2.0;
                    if (diam > maxCircleDiam) maxCircleDiam = diam;
                }
            }
            double xySpan = (rMaxX >= rMinX && rMaxY >= rMinY) ? Math.Max(rMaxX - rMinX, rMaxY - rMinY) : 0.0;
            return Math.Max(xySpan, maxCircleDiam);
        }

        private static double ParseHeaderUnitScale(List<DxfPair> pairs, int start, int end, out bool imperialMeasurementHint)
        {
            int insUnits = 0;
            for (int i = start; i < end; i++)
            {
                if (pairs[i].Code == 9)
                {
                    string varName = (pairs[i].Value ?? "").Trim().ToUpperInvariant();
                    if (varName == "$INSUNITS" && i + 1 < end && pairs[i + 1].Code == 70)
                    {
                        insUnits = ParseInt(pairs[i + 1].Value);
                    }
                }
            }
            // Giu nguyen 1:1 dung nhu so hien trong CAD. $INSUNITS/$MEASUREMENT chi phu thuoc template
            // cua tung may (may dung template inch van ve so mm) nen KHONG tu nhan/chia ty le.
            imperialMeasurementHint = false;
            if (insUnits == 1) return 1.0;
            if (insUnits == 2) return 1.0;
            if (insUnits == 4) return 1.0;
            if (insUnits == 5) return 1.0;
            if (insUnits == 6) return 1.0;
            return 1.0;
        }

        private static void ParseLayerTable(
            List<DxfPair> pairs,
            int start,
            int end,
            Dictionary<string, int> layerColors,
            HashSet<string> hiddenLayers)
        {
            int i = start;
            while (i < end)
            {
                if (pairs[i].Code == 0 && string.Equals(pairs[i].Value, "LAYER", StringComparison.OrdinalIgnoreCase))
                {
                    i++;
                    string name = "";
                    int color = 7;
                    int flags = 0;
                    while (i < end && pairs[i].Code != 0)
                    {
                        int c = pairs[i].Code;
                        if (c == 2) name = pairs[i].Value;
                        else if (c == 62) color = ParseInt(pairs[i].Value);
                        else if (c == 70) flags = ParseInt(pairs[i].Value);
                        i++;
                    }
                    if (!string.IsNullOrEmpty(name))
                    {
                        if (color < 0 || (flags & 1) != 0)
                        {
                            hiddenLayers.Add(name);
                        }
                        int absColor = Math.Abs(color);
                        layerColors[name] = (absColor > 0) ? absColor : 7;
                    }
                    continue;
                }
                i++;
            }
        }

        private static void ParseBlocksSection(List<DxfPair> pairs, int start, int end, Dictionary<string, DxfBlock> blocks)
        {
            int i = start;
            while (i < end)
            {
                if (pairs[i].Code == 0 && string.Equals(pairs[i].Value, "BLOCK", StringComparison.OrdinalIgnoreCase))
                {
                    i++;
                    DxfBlock blk = new DxfBlock();
                    double bx = 0, by = 0;
                    while (i < end && pairs[i].Code != 0)
                    {
                        if (pairs[i].Code == 2) blk.Name = pairs[i].Value;
                        else if (pairs[i].Code == 10) bx = ParseDouble(pairs[i].Value);
                        else if (pairs[i].Code == 20) by = ParseDouble(pairs[i].Value);
                        i++;
                    }
                    blk.BasePoint = new Point2D(bx, by);
                    while (i < end && !(pairs[i].Code == 0 && string.Equals(pairs[i].Value, "ENDBLK", StringComparison.OrdinalIgnoreCase)))
                    {
                        blk.EntityPairs.Add(pairs[i]);
                        i++;
                    }
                    if (!string.IsNullOrEmpty(blk.Name) && !blocks.ContainsKey(blk.Name))
                    {
                        blocks[blk.Name] = blk;
                    }
                }
                else
                {
                    i++;
                }
            }
        }

        private static void ParseEntities(
            List<DxfPair> pairs,
            int start,
            int end,
            Dictionary<string, DxfBlock> blocks,
            DxfGeometry geom,
            List<string> texts,
            List<TextEntity> posTexts,
            double tx,
            double ty,
            double sx,
            double sy,
            double rotDeg,
            int depth,
            List<BlockInsertCandidate> topLevelInserts,
            Dictionary<string, int> layerColors,
            HashSet<string> hiddenLayers)
        {
            if (depth > 8) return;
            double rotRad = rotDeg * Math.PI / 180.0;
            double cosR = Math.Cos(rotRad);
            double sinR = Math.Sin(rotRad);

            Func<double, double, Point2D> xform = delegate(double x, double y)
            {
                double x1 = x * sx;
                double y1 = y * sy;
                double xr = x1 * cosR - y1 * sinR;
                double yr = x1 * sinR + y1 * cosR;
                return new Point2D(xr + tx, yr + ty);
            };

            double avgScale = Math.Max(0.0001, (Math.Abs(sx) + Math.Abs(sy)) * 0.5);

            int i = start;
            while (i < end)
            {
                if (pairs[i].Code != 0)
                {
                    i++;
                    continue;
                }

                string entType = pairs[i].Value.ToUpperInvariant();
                i++;
                int entStart = i;

                if (entType == "POLYLINE")
                {
                    string layer = "0";
                    int flags = 0;
                    int rawColor = 256;
                    while (i < end && pairs[i].Code != 0)
                    {
                        if (pairs[i].Code == 8) layer = pairs[i].Value;
                        else if (pairs[i].Code == 62) rawColor = ParseInt(pairs[i].Value);
                        else if (pairs[i].Code == 70) flags = ParseInt(pairs[i].Value);
                        i++;
                    }
                    bool closed = (flags & 1) != 0;
                    List<Point2D> pts = new List<Point2D>();
                    List<double> bulges = new List<double>();
                    while (i < end)
                    {
                        if (pairs[i].Code == 0)
                        {
                            string sub = pairs[i].Value.ToUpperInvariant();
                            if (sub == "SEQEND")
                            {
                                i++;
                                while (i < end && pairs[i].Code != 0) i++;
                                break;
                            }
                            if (sub == "VERTEX")
                            {
                                i++;
                                double vx = 0, vy = 0, bulge = 0;
                                while (i < end && pairs[i].Code != 0)
                                {
                                    if (pairs[i].Code == 10) vx = ParseDouble(pairs[i].Value);
                                    else if (pairs[i].Code == 20) vy = ParseDouble(pairs[i].Value);
                                    else if (pairs[i].Code == 42) bulge = ParseDouble(pairs[i].Value);
                                    i++;
                                }
                                pts.Add(xform(vx, vy));
                                bulges.Add(bulge);
                                continue;
                            }
                            break;
                        }
                        i++;
                    }
                    if (hiddenLayers != null && !string.IsNullOrEmpty(layer) && hiddenLayers.Contains(layer)) continue;
                    List<Point2D> expanded = ExpandBulges(pts, bulges, closed);
                    if (expanded.Count >= 2)
                    {
                        Polyline2D pl = new Polyline2D(expanded, closed, layer);
                        pl.ColorIndex = ResolveEntityColor(rawColor, layer, layerColors);
                        geom.Polylines.Add(pl);
                    }
                    continue;
                }

                while (i < end && pairs[i].Code != 0)
                {
                    i++;
                }
                int entEnd = i;

                if (entType == "LINE")
                {
                    string layer = "0";
                    int rawColor = 256;
                    double x1 = 0, y1 = 0, x2 = 0, y2 = 0;
                    for (int k = entStart; k < entEnd; k++)
                    {
                        int c = pairs[k].Code;
                        if (c == 8) layer = pairs[k].Value;
                        else if (c == 62) rawColor = ParseInt(pairs[k].Value);
                        else if (c == 10) x1 = ParseDouble(pairs[k].Value);
                        else if (c == 20) y1 = ParseDouble(pairs[k].Value);
                        else if (c == 11) x2 = ParseDouble(pairs[k].Value);
                        else if (c == 21) y2 = ParseDouble(pairs[k].Value);
                    }
                    if (hiddenLayers != null && !string.IsNullOrEmpty(layer) && hiddenLayers.Contains(layer)) continue;
                    Line2D l2 = new Line2D(xform(x1, y1), xform(x2, y2), layer);
                    l2.ColorIndex = ResolveEntityColor(rawColor, layer, layerColors);
                    geom.Lines.Add(l2);
                }
                else if (entType == "LWPOLYLINE")
                {
                    string layer = "0";
                    int flags = 0;
                    int rawColor = 256;
                    List<Point2D> pts = new List<Point2D>();
                    List<double> bulges = new List<double>();
                    double curX = 0;
                    bool hasX = false;
                    for (int k = entStart; k < entEnd; k++)
                    {
                        int c = pairs[k].Code;
                        if (c == 8) layer = pairs[k].Value;
                        else if (c == 62) rawColor = ParseInt(pairs[k].Value);
                        else if (c == 70) flags = ParseInt(pairs[k].Value);
                        else if (c == 10)
                        {
                            curX = ParseDouble(pairs[k].Value);
                            hasX = true;
                        }
                        else if (c == 20 && hasX)
                        {
                            double curY = ParseDouble(pairs[k].Value);
                            pts.Add(xform(curX, curY));
                            bulges.Add(0);
                            hasX = false;
                        }
                        else if (c == 42 && bulges.Count > 0)
                        {
                            bulges[bulges.Count - 1] = ParseDouble(pairs[k].Value);
                        }
                    }
                    if (hiddenLayers != null && !string.IsNullOrEmpty(layer) && hiddenLayers.Contains(layer)) continue;
                    bool closed = (flags & 1) != 0;
                    if (!closed && pts.Count >= 3 && pts[0].DistanceTo(pts[pts.Count - 1]) < 0.01)
                    {
                        closed = true;
                    }
                    List<Point2D> expanded = ExpandBulges(pts, bulges, closed);
                    if (expanded.Count >= 2)
                    {
                        Polyline2D pl = new Polyline2D(expanded, closed, layer);
                        pl.ColorIndex = ResolveEntityColor(rawColor, layer, layerColors);
                        geom.Polylines.Add(pl);
                    }
                }
                else if (entType == "CIRCLE")
                {
                    string layer = "0";
                    int rawColor = 256;
                    double cx = 0, cy = 0, r = 0;
                    for (int k = entStart; k < entEnd; k++)
                    {
                        int c = pairs[k].Code;
                        if (c == 8) layer = pairs[k].Value;
                        else if (c == 62) rawColor = ParseInt(pairs[k].Value);
                        else if (c == 10) cx = ParseDouble(pairs[k].Value);
                        else if (c == 20) cy = ParseDouble(pairs[k].Value);
                        else if (c == 40) r = ParseDouble(pairs[k].Value);
                    }
                    if (hiddenLayers != null && !string.IsNullOrEmpty(layer) && hiddenLayers.Contains(layer)) continue;
                    if (r > 0.001)
                    {
                        Circle2D c2 = new Circle2D(xform(cx, cy), r * avgScale, layer);
                        c2.ColorIndex = ResolveEntityColor(rawColor, layer, layerColors);
                        geom.Circles.Add(c2);
                    }
                }
                else if (entType == "ARC")
                {
                    string layer = "0";
                    int rawColor = 256;
                    double cx = 0, cy = 0, r = 0, sa = 0, ea = 360;
                    for (int k = entStart; k < entEnd; k++)
                    {
                        int c = pairs[k].Code;
                        if (c == 8) layer = pairs[k].Value;
                        else if (c == 62) rawColor = ParseInt(pairs[k].Value);
                        else if (c == 10) cx = ParseDouble(pairs[k].Value);
                        else if (c == 20) cy = ParseDouble(pairs[k].Value);
                        else if (c == 40) r = ParseDouble(pairs[k].Value);
                        else if (c == 50) sa = ParseDouble(pairs[k].Value);
                        else if (c == 51) ea = ParseDouble(pairs[k].Value);
                    }
                    if (hiddenLayers != null && !string.IsNullOrEmpty(layer) && hiddenLayers.Contains(layer)) continue;
                    if (r > 0.001)
                    {
                        Arc2D a2 = new Arc2D(xform(cx, cy), r * avgScale, sa + rotDeg, ea + rotDeg, layer);
                        a2.ColorIndex = ResolveEntityColor(rawColor, layer, layerColors);
                        geom.Arcs.Add(a2);
                    }
                }
                else if (entType == "ELLIPSE")
                {
                    string layer = "0";
                    int rawColor = 256;
                    double cx = 0, cy = 0, mx = 1, my = 0, ratio = 1, sp = 0, ep = Math.PI * 2.0;
                    for (int k = entStart; k < entEnd; k++)
                    {
                        int c = pairs[k].Code;
                        if (c == 8) layer = pairs[k].Value;
                        else if (c == 62) rawColor = ParseInt(pairs[k].Value);
                        else if (c == 10) cx = ParseDouble(pairs[k].Value);
                        else if (c == 20) cy = ParseDouble(pairs[k].Value);
                        else if (c == 11) mx = ParseDouble(pairs[k].Value);
                        else if (c == 21) my = ParseDouble(pairs[k].Value);
                        else if (c == 40) ratio = ParseDouble(pairs[k].Value);
                        else if (c == 41) sp = ParseDouble(pairs[k].Value);
                        else if (c == 42) ep = ParseDouble(pairs[k].Value);
                    }
                    if (hiddenLayers != null && !string.IsNullOrEmpty(layer) && hiddenLayers.Contains(layer)) continue;
                    double majLen = Math.Sqrt(mx * mx + my * my);
                    double minLen = majLen * ratio;
                    double axisAng = Math.Atan2(my, mx);
                    int segs = 24;
                    List<Point2D> pts = new List<Point2D>();
                    if (ep <= sp) ep += Math.PI * 2.0;
                    for (int s = 0; s <= segs; s++)
                    {
                        double t = sp + (ep - sp) * s / segs;
                        double lx = majLen * Math.Cos(t);
                        double ly = minLen * Math.Sin(t);
                        double wx = cx + lx * Math.Cos(axisAng) - ly * Math.Sin(axisAng);
                        double wy = cy + lx * Math.Sin(axisAng) + ly * Math.Cos(axisAng);
                        pts.Add(xform(wx, wy));
                    }
                    bool closed = Math.Abs((ep - sp) - Math.PI * 2.0) < 0.05;
                    Polyline2D epl = new Polyline2D(pts, closed, layer);
                    epl.ColorIndex = ResolveEntityColor(rawColor, layer, layerColors);
                    geom.Polylines.Add(epl);
                }
                else if (entType == "SPLINE")
                {
                    string layer = "0";
                    int flags = 0;
                    int rawColor = 256;
                    List<Point2D> ctrlPts = new List<Point2D>();
                    List<Point2D> fitPts = new List<Point2D>();
                    double cx = 0, fx = 0;
                    bool hasCx = false, hasFx = false;
                    for (int k = entStart; k < entEnd; k++)
                    {
                        int c = pairs[k].Code;
                        if (c == 8) layer = pairs[k].Value;
                        else if (c == 62) rawColor = ParseInt(pairs[k].Value);
                        else if (c == 70) flags = ParseInt(pairs[k].Value);
                        else if (c == 10) { cx = ParseDouble(pairs[k].Value); hasCx = true; }
                        else if (c == 20 && hasCx) { ctrlPts.Add(xform(cx, ParseDouble(pairs[k].Value))); hasCx = false; }
                        else if (c == 11) { fx = ParseDouble(pairs[k].Value); hasFx = true; }
                        else if (c == 21 && hasFx) { fitPts.Add(xform(fx, ParseDouble(pairs[k].Value))); hasFx = false; }
                    }
                    if (hiddenLayers != null && !string.IsNullOrEmpty(layer) && hiddenLayers.Contains(layer)) continue;
                    List<Point2D> usePts = fitPts.Count >= 2 ? fitPts : ctrlPts;
                    if (usePts.Count >= 2)
                    {
                        Polyline2D spl = new Polyline2D(usePts, (flags & 1) != 0, layer);
                        spl.ColorIndex = ResolveEntityColor(rawColor, layer, layerColors);
                        geom.Polylines.Add(spl);
                    }
                }
                else if (entType == "TEXT" || entType == "MTEXT")
                {
                    string layer = "0";
                    double textX = 0, textY = 0, textH = 0;
                    StringBuilder textBuf = new StringBuilder();
                    for (int k = entStart; k < entEnd; k++)
                    {
                        int c = pairs[k].Code;
                        if (c == 8) layer = pairs[k].Value;
                        else if (c == 10) textX = ParseDouble(pairs[k].Value);
                        else if (c == 20) textY = ParseDouble(pairs[k].Value);
                        else if (c == 40) textH = ParseDouble(pairs[k].Value);
                        else if (c == 1 || c == 3)
                        {
                            string txt = pairs[k].Value;
                            if (!string.IsNullOrWhiteSpace(txt))
                            {
                                textBuf.Append(txt);
                                if (texts != null) texts.Add(txt);
                            }
                        }
                    }
                    if (posTexts != null && textBuf.Length > 0)
                    {
                        Point2D tp = xform(textX, textY);
                        TextEntity te = new TextEntity();
                        te.Text = textBuf.ToString();
                        te.X = tp.X;
                        te.Y = tp.Y;
                        te.Height = textH * Math.Abs(sy);
                        te.Layer = layer ?? "";
                        posTexts.Add(te);
                    }
                }
                else if (entType == "INSERT")
                {
                    string blkName = "";
                    double ix = 0, iy = 0, isx = 1, isy = 1, irot = 0;
                    for (int k = entStart; k < entEnd; k++)
                    {
                        int c = pairs[k].Code;
                        if (c == 2) blkName = pairs[k].Value;
                        else if (c == 10) ix = ParseDouble(pairs[k].Value);
                        else if (c == 20) iy = ParseDouble(pairs[k].Value);
                        else if (c == 41) isx = ParseDouble(pairs[k].Value);
                        else if (c == 42) isy = ParseDouble(pairs[k].Value);
                        else if (c == 50) irot = ParseDouble(pairs[k].Value);
                    }
                    if (!string.IsNullOrEmpty(blkName) && blocks.ContainsKey(blkName))
                    {
                        DxfBlock blk = blocks[blkName];
                        Point2D insertWorld = xform(ix - blk.BasePoint.X * isx, iy - blk.BasePoint.Y * isy);
                        if (depth == 0 && topLevelInserts != null)
                        {
                            if (IsNonCuttingLayer(blkName)) continue;
                            DxfGeometry blkGeom = new DxfGeometry();
                            ParseEntities(blk.EntityPairs, 0, blk.EntityPairs.Count, blocks, blkGeom, texts, posTexts,
                                insertWorld.X, insertWorld.Y, sx * isx, sy * isy, rotDeg + irot, depth + 1, null, layerColors, hiddenLayers);
                            if (!HasAnyCuttingEntity(blkGeom))
                            {
                                AddAllPrimitivesAsMarking(blkGeom, geom);
                                continue;
                            }
                            bool allYellow = AreAllEntitiesColor(blkGeom, 2);
                            double[] wb = ComputeGeometryWorldBBox(blkGeom);
                            if (wb != null)
                            {
                                if (!allYellow) SeparateMarkingFromGeometry(blkGeom);
                                AnalyzeContoursAndArea(blkGeom);
                                if (((wb[2] - wb[0]) >= 15.0 || (wb[3] - wb[1]) >= 15.0) && blkGeom.HasClosedContour && !allYellow)
                                {
                                    BlockInsertCandidate bic = new BlockInsertCandidate();
                                    bic.BlockName = blkName;
                                    bic.WorldBBox = wb;
                                    bic.Geometry = blkGeom;
                                    topLevelInserts.Add(bic);
                                }
                                else if (!allYellow && (blkGeom.HasClosedContour || (blkGeom.Lines.Count + blkGeom.Arcs.Count + blkGeom.Polylines.Count) >= 2))
                                {
                                    MergeGeometryInto(blkGeom, geom);
                                }
                                else
                                {
                                    AddAllPrimitivesAsMarking(blkGeom, geom);
                                }
                            }
                        }
                        else
                        {
                            ParseEntities(blk.EntityPairs, 0, blk.EntityPairs.Count, blocks, geom, texts, posTexts,
                                insertWorld.X, insertWorld.Y, sx * isx, sy * isy, rotDeg + irot, depth + 1, null, layerColors, hiddenLayers);
                        }
                    }
                }
            }
        }

        private static double[] ComputeGeometryWorldBBox(DxfGeometry g)
        {
            if (g == null) return null;
            double minX = double.MaxValue, minY = double.MaxValue;
            double maxX = double.MinValue, maxY = double.MinValue;
            bool any = false;

            foreach (Line2D l in g.Lines)
            {
                if (l.Start.X < minX) minX = l.Start.X; if (l.Start.Y < minY) minY = l.Start.Y;
                if (l.Start.X > maxX) maxX = l.Start.X; if (l.Start.Y > maxY) maxY = l.Start.Y;
                if (l.End.X < minX) minX = l.End.X; if (l.End.Y < minY) minY = l.End.Y;
                if (l.End.X > maxX) maxX = l.End.X; if (l.End.Y > maxY) maxY = l.End.Y;
                any = true;
            }
            foreach (Arc2D a in g.Arcs)
            {
                List<Point2D> pts = a.ToPoints(12);
                foreach (Point2D p in pts)
                {
                    if (p.X < minX) minX = p.X; if (p.Y < minY) minY = p.Y;
                    if (p.X > maxX) maxX = p.X; if (p.Y > maxY) maxY = p.Y;
                    any = true;
                }
            }
            foreach (Circle2D c in g.Circles)
            {
                if (c.Center.X - c.Radius < minX) minX = c.Center.X - c.Radius;
                if (c.Center.Y - c.Radius < minY) minY = c.Center.Y - c.Radius;
                if (c.Center.X + c.Radius > maxX) maxX = c.Center.X + c.Radius;
                if (c.Center.Y + c.Radius > maxY) maxY = c.Center.Y + c.Radius;
                any = true;
            }
            foreach (Polyline2D pl in g.Polylines)
            {
                if (pl.Points == null) continue;
                foreach (Point2D p in pl.Points)
                {
                    if (p.X < minX) minX = p.X; if (p.Y < minY) minY = p.Y;
                    if (p.X > maxX) maxX = p.X; if (p.Y > maxY) maxY = p.Y;
                    any = true;
                }
            }
            if (!any) return null;
            return new double[] { minX, minY, maxX, maxY };
        }

        private static void MergeGeometryInto(DxfGeometry src, DxfGeometry dst)
        {
            if (src == null || dst == null) return;
            dst.Lines.AddRange(src.Lines);
            dst.Arcs.AddRange(src.Arcs);
            dst.Circles.AddRange(src.Circles);
            dst.Polylines.AddRange(src.Polylines);
        }

        private static List<Point2D> ExpandBulges(List<Point2D> pts, List<double> bulges, bool closed)
        {
            List<Point2D> outPts = new List<Point2D>();
            if (pts.Count == 0) return outPts;
            int count = closed ? pts.Count : (pts.Count - 1);
            for (int i = 0; i < count; i++)
            {
                Point2D p1 = pts[i];
                Point2D p2 = pts[(i + 1) % pts.Count];
                double b = (i < bulges.Count) ? bulges[i] : 0;
                outPts.Add(p1);
                if (Math.Abs(b) > 0.001)
                {
                    double chord = p1.DistanceTo(p2);
                    if (chord > 0.01)
                    {
                        double theta = 4.0 * Math.Atan(Math.Abs(b));
                        double r = chord / (2.0 * Math.Sin(theta * 0.5));
                        double distToCenter = Math.Sqrt(Math.Max(0, r * r - (chord * chord) * 0.25));
                        Point2D mid = new Point2D((p1.X + p2.X) * 0.5, (p1.Y + p2.Y) * 0.5);
                        double dx = (p2.X - p1.X) / chord;
                        double dy = (p2.Y - p1.Y) / chord;
                        // Perpendicular unit vector
                        double nx = -dy;
                        double ny = dx;
                        double sign = (b > 0) ? 1.0 : -1.0;
                        if (theta > Math.PI) sign = -sign;
                        Point2D center = new Point2D(mid.X + nx * distToCenter * sign, mid.Y + ny * distToCenter * sign);
                        double startAng = Math.Atan2(p1.Y - center.Y, p1.X - center.X);
                        double sweep = (b > 0) ? theta : -theta;
                        int segs = Math.Max(4, (int)Math.Ceiling(Math.Abs(sweep) / (Math.PI / 12.0)));
                        for (int s = 1; s < segs; s++)
                        {
                            double ang = startAng + sweep * s / segs;
                            outPts.Add(new Point2D(center.X + r * Math.Cos(ang), center.Y + r * Math.Sin(ang)));
                        }
                    }
                }
            }
            if (!closed)
            {
                outPts.Add(pts[pts.Count - 1]);
            }
            return outPts;
        }

        private static void AnalyzeContoursAndArea(DxfGeometry geom)
        {
            geom.Normalize();

            double bestArea = 0;
            List<Point2D> bestPoly = null;
            Circle2D outerCircle = null;

            double minW = geom.Width * 0.60;
            double minH = geom.Height * 0.60;

            Func<List<Point2D>, bool> coversOuter = delegate(List<Point2D> pts)
            {
                if (pts == null || pts.Count < 3) return false;
                if (geom.Width <= 0.1 || geom.Height <= 0.1) return true;
                double x0 = double.MaxValue, y0 = double.MaxValue;
                double x1 = double.MinValue, y1 = double.MinValue;
                for (int i = 0; i < pts.Count; i++)
                {
                    Point2D p = pts[i];
                    if (p.X < x0) x0 = p.X;
                    if (p.Y < y0) y0 = p.Y;
                    if (p.X > x1) x1 = p.X;
                    if (p.Y > y1) y1 = p.Y;
                }
                return (x1 - x0) >= minW && (y1 - y0) >= minH;
            };

            // 1. Check closed LWPOLYLINE / POLYLINE entities
            double polyCloseTol = Math.Max(1.5, Math.Min(10.0, Math.Max(geom.Width, geom.Height) * 0.003));
            foreach (Polyline2D pl in geom.Polylines)
            {
                if (pl.Points.Count >= 3 && (pl.IsClosed || pl.Points[0].DistanceTo(pl.Points[pl.Points.Count - 1]) <= polyCloseTol))
                {
                    if (!coversOuter(pl.Points)) continue;
                    double a = Math.Abs(DxfGeometry.PolygonArea(pl.Points));
                    if (a > bestArea)
                    {
                        bestArea = a;
                        bestPoly = new List<Point2D>(pl.Points);
                        outerCircle = null;
                    }
                }
            }

            // 2. Stitch separate LINE / ARC / open POLYLINE segments into closed loops
            List<List<Point2D>> stitchedLoops = StitchClosedLoops(geom);
            foreach (List<Point2D> loop in stitchedLoops)
            {
                if (!coversOuter(loop)) continue;
                double a = Math.Abs(DxfGeometry.PolygonArea(loop));
                if (a > bestArea)
                {
                    bestArea = a;
                    bestPoly = loop;
                    outerCircle = null;
                }
            }

            // 3. Check full CIRCLE entities (only if circle spans >= 60% of bbox)
            foreach (Circle2D c in geom.Circles)
            {
                List<Point2D> cPts = c.ToPoints(32);
                if (!coversOuter(cPts)) continue;
                double a = Math.PI * c.Radius * c.Radius;
                if (a > bestArea)
                {
                    bestArea = a;
                    outerCircle = c;
                    bestPoly = cPts;
                }
            }

            geom.HasClosedContour = (bestPoly != null && bestPoly.Count >= 3) || (outerCircle != null);

            // 4. Concave Raster Boundary-Trace Fallback (handles T-junctions, bend lines, and small gaps)
            if (bestPoly == null || bestPoly.Count < 3)
            {
                List<Point2D> traced = ExtractConcaveContourFromEntities(geom);
                if (traced != null && traced.Count >= 3 && coversOuter(traced))
                {
                    bestPoly = traced;
                    bestArea = Math.Abs(DxfGeometry.PolygonArea(traced));
                    outerCircle = null;
                    if ((geom.Lines.Count + geom.Arcs.Count + geom.Polylines.Count + geom.Circles.Count) >= 3)
                    {
                        geom.HasClosedContour = true;
                    }
                }
            }

            // 5. Final Fallback: Convex Hull over ALL points
            if (bestPoly == null || bestPoly.Count < 3)
            {
                List<Point2D> allPts = new List<Point2D>();
                foreach (Line2D l in geom.Lines)
                {
                    allPts.Add(l.Start);
                    allPts.Add(l.End);
                }
                foreach (Arc2D a in geom.Arcs)
                {
                    allPts.AddRange(a.ToPoints(12));
                }
                foreach (Polyline2D pl in geom.Polylines)
                {
                    allPts.AddRange(pl.Points);
                }
                foreach (Circle2D c in geom.Circles)
                {
                    allPts.AddRange(c.ToPoints(16));
                }
                if (allPts.Count >= 3)
                {
                    List<Point2D> hull = ConvexHull(allPts);
                    if (hull.Count >= 3)
                    {
                        bestPoly = hull;
                        bestArea = Math.Abs(DxfGeometry.PolygonArea(hull));
                        outerCircle = null;
                    }
                }
            }

            if (bestPoly != null && bestPoly.Count >= 3)
            {
                geom.OuterPolygon = bestPoly;
            }
            else if (geom.Width > 0 && geom.Height > 0)
            {
                geom.OuterPolygon = DxfGeometry.CreateRectangle(geom.Width, geom.Height).OuterPolygon;
                bestArea = geom.Width * geom.Height;
            }

            double holeArea = 0;
            geom.InnerCutouts.Clear();
            foreach (Circle2D c in geom.Circles)
            {
                if (outerCircle != null && object.ReferenceEquals(c, outerCircle)) continue;
                geom.Holes.Add(new Circle2D(c.Center, c.Radius, c.Layer));
                holeArea += Math.PI * c.Radius * c.Radius;
                if (c.Radius >= 25.0)
                {
                    geom.InnerCutouts.Add(c.ToPoints(24));
                }
            }

            // Collect large internal closed polylines & stitched loops as usable cutouts for part-in-hole nesting
            double outerAreaRef = Math.Max(1.0, bestArea);
            foreach (Polyline2D pl in geom.Polylines)
            {
                if (pl.Points.Count >= 3 && (pl.IsClosed || pl.Points[0].DistanceTo(pl.Points[pl.Points.Count - 1]) < 0.5))
                {
                    double a = Math.Abs(DxfGeometry.PolygonArea(pl.Points));
                    if (a >= 400.0 && a < outerAreaRef * 0.92 && !IsSameContour(pl.Points, geom.OuterPolygon))
                    {
                        geom.InnerCutouts.Add(new List<Point2D>(pl.Points));
                    }
                }
            }
            foreach (List<Point2D> loop in stitchedLoops)
            {
                double a = Math.Abs(DxfGeometry.PolygonArea(loop));
                if (a >= 400.0 && a < outerAreaRef * 0.92 && !IsSameContour(loop, geom.OuterPolygon))
                {
                    bool dup = false;
                    foreach (List<Point2D> existing in geom.InnerCutouts)
                    {
                        if (IsSameContour(loop, existing)) { dup = true; break; }
                    }
                    if (!dup) geom.InnerCutouts.Add(loop);
                }
            }

            double bboxArea = geom.Width * geom.Height;
            double net = bestArea - holeArea;
            if (net <= 0 || (bboxArea > 0 && net > bboxArea * 1.05))
            {
                net = Math.Max(0, bboxArea - holeArea);
            }
            geom.NetAreaMm2 = Math.Max(0, net);
        }

        private static bool IsSameContour(List<Point2D> a, List<Point2D> b)
        {
            if (a == null || b == null || a.Count < 3 || b.Count < 3) return false;
            double[] ba = PointsBBox(a);
            double[] bb = PointsBBox(b);
            return Math.Abs(ba[0] - bb[0]) < 1.0 && Math.Abs(ba[1] - bb[1]) < 1.0 &&
                   Math.Abs(ba[2] - bb[2]) < 1.0 && Math.Abs(ba[3] - bb[3]) < 1.0;
        }

        private static bool IsAuxiliaryLayer(string layer)
        {
            if (string.IsNullOrEmpty(layer)) return false;
            string u = layer.ToUpperInvariant();
            return u.Contains("BEND") || u.Contains("HIDDEN") || u.Contains("CENTER") ||
                   u.Contains("DIM") || u.Contains("TEXT") || u.Contains("DEFPOINTS") ||
                   u.Contains("AXIS") || u.Contains("DASH");
        }

        private static List<List<Point2D>> StitchClosedLoops(DxfGeometry geom)
        {
            List<List<Point2D>> segments = new List<List<Point2D>>();

            foreach (Line2D l in geom.Lines)
            {
                if (IsAuxiliaryLayer(l.Layer)) continue;
                if (l.Start.DistanceTo(l.End) < 0.01) continue;
                List<Point2D> seg = new List<Point2D>(2);
                seg.Add(l.Start);
                seg.Add(l.End);
                segments.Add(seg);
            }
            foreach (Arc2D a in geom.Arcs)
            {
                if (IsAuxiliaryLayer(a.Layer)) continue;
                List<Point2D> pts = a.ToPoints(12);
                if (pts.Count >= 2 && pts[0].DistanceTo(pts[pts.Count - 1]) >= 0.01)
                {
                    segments.Add(pts);
                }
            }
            foreach (Polyline2D pl in geom.Polylines)
            {
                if (IsAuxiliaryLayer(pl.Layer)) continue;
                if (!pl.IsClosed && pl.Points.Count >= 2 && pl.Points[0].DistanceTo(pl.Points[pl.Points.Count - 1]) >= 0.5)
                {
                    segments.Add(new List<Point2D>(pl.Points));
                }
            }

            List<List<Point2D>> loops = new List<List<Point2D>>();
            if (segments.Count == 0) return loops;

            bool[] used = new bool[segments.Count];
            double tol = 1.5;

            for (int i = 0; i < segments.Count; i++)
            {
                if (used[i]) continue;
                used[i] = true;
                List<Point2D> chain = new List<Point2D>(segments[i]);
                bool extended = true;
                while (extended)
                {
                    extended = false;
                    Point2D tail = chain[chain.Count - 1];
                    Point2D head = chain[0];
                    if (chain.Count >= 3 && tail.DistanceTo(head) <= tol)
                    {
                        break;
                    }

                    // Extend at tail; prefer outermost turning angle if multiple segments meet (T-junction)
                    int bestIdx = -1;
                    bool reverse = false;
                    double bestScore = double.MaxValue;
                    Point2D prev = (chain.Count >= 2) ? chain[chain.Count - 2] : new Point2D(tail.X - 1, tail.Y);
                    double inAng = Math.Atan2(tail.Y - prev.Y, tail.X - prev.X);

                    for (int j = 0; j < segments.Count; j++)
                    {
                        if (used[j]) continue;
                        List<Point2D> cand = segments[j];
                        double dStart = tail.DistanceTo(cand[0]);
                        if (dStart <= tol)
                        {
                            double outAng = Math.Atan2(cand[1].Y - cand[0].Y, cand[1].X - cand[0].X);
                            double turn = ((outAng - inAng) + Math.PI * 3.0) % (Math.PI * 2.0);
                            double score = dStart * 0.2 + turn;
                            if (score < bestScore) { bestScore = score; bestIdx = j; reverse = false; }
                        }
                        double dEnd = tail.DistanceTo(cand[cand.Count - 1]);
                        if (dEnd <= tol)
                        {
                            Point2D pLast = cand[cand.Count - 1];
                            Point2D pPrev = cand[cand.Count - 2];
                            double outAng = Math.Atan2(pPrev.Y - pLast.Y, pPrev.X - pLast.X);
                            double turn = ((outAng - inAng) + Math.PI * 3.0) % (Math.PI * 2.0);
                            double score = dEnd * 0.2 + turn;
                            if (score < bestScore) { bestScore = score; bestIdx = j; reverse = true; }
                        }
                    }

                    if (bestIdx >= 0)
                    {
                        used[bestIdx] = true;
                        List<Point2D> seg = segments[bestIdx];
                        if (reverse)
                        {
                            for (int k = seg.Count - 2; k >= 0; k--) chain.Add(seg[k]);
                        }
                        else
                        {
                            for (int k = 1; k < seg.Count; k++) chain.Add(seg[k]);
                        }
                        extended = true;
                    }
                    else
                    {
                        // Try extending at head if tail dead-ended
                        int hIdx = -1;
                        bool hRev = false;
                        double hBestDist = tol;
                        for (int j = 0; j < segments.Count; j++)
                        {
                            if (used[j]) continue;
                            List<Point2D> cand = segments[j];
                            double dEnd = head.DistanceTo(cand[cand.Count - 1]);
                            if (dEnd <= hBestDist) { hBestDist = dEnd; hIdx = j; hRev = false; }
                            double dStart = head.DistanceTo(cand[0]);
                            if (dStart <= hBestDist) { hBestDist = dStart; hIdx = j; hRev = true; }
                        }
                        if (hIdx >= 0)
                        {
                            used[hIdx] = true;
                            List<Point2D> seg = segments[hIdx];
                            List<Point2D> prepend = new List<Point2D>();
                            if (hRev)
                            {
                                for (int k = seg.Count - 1; k >= 1; k--) prepend.Add(seg[k]);
                            }
                            else
                            {
                                for (int k = 0; k < seg.Count - 1; k++) prepend.Add(seg[k]);
                            }
                            prepend.AddRange(chain);
                            chain = prepend;
                            extended = true;
                        }
                    }
                }

                if (chain.Count >= 4 && chain[0].DistanceTo(chain[chain.Count - 1]) <= tol)
                {
                    chain.RemoveAt(chain.Count - 1);
                    if (chain.Count >= 3) loops.Add(chain);
                }
            }

            return loops;
        }

        private static List<Point2D> ExtractConcaveContourFromEntities(DxfGeometry geom)
        {
            if (geom == null || geom.Width < 5.0 || geom.Height < 5.0) return null;

            double maxDim = Math.Max(geom.Width, geom.Height);
            double step = Math.Max(2.0, Math.Min(5.0, maxDim / 250.0));
            int pad = 2;
            int gw = (int)Math.Ceiling(geom.Width / step) + pad * 2 + 1;
            int gh = (int)Math.Ceiling(geom.Height / step) + pad * 2 + 1;
            if (gw < 5 || gh < 5 || gw * gh > 350000) return null;

            // 0 = empty, 1 = boundary wall, 2 = exterior empty
            byte[] grid = new byte[gw * gh];

            Action<Point2D, Point2D> drawSeg = delegate(Point2D a, Point2D b)
            {
                int x0 = (int)Math.Round(a.X / step) + pad;
                int y0 = (int)Math.Round(a.Y / step) + pad;
                int x1 = (int)Math.Round(b.X / step) + pad;
                int y1 = (int)Math.Round(b.Y / step) + pad;
                int dx = Math.Abs(x1 - x0);
                int dy = Math.Abs(y1 - y0);
                int sx = (x0 < x1) ? 1 : -1;
                int sy = (y0 < y1) ? 1 : -1;
                int err = dx - dy;
                while (true)
                {
                    if (x0 >= 0 && x0 < gw && y0 >= 0 && y0 < gh)
                    {
                        grid[y0 * gw + x0] = 1;
                    }
                    if (x0 == x1 && y0 == y1) break;
                    int e2 = err * 2;
                    if (e2 > -dy) { err -= dy; x0 += sx; }
                    if (e2 < dx) { err += dx; y0 += sy; }
                }
            };

            int segCount = 0;
            foreach (Line2D l in geom.Lines)
            {
                if (IsAuxiliaryLayer(l.Layer)) continue;
                drawSeg(l.Start, l.End);
                segCount++;
            }
            foreach (Arc2D a in geom.Arcs)
            {
                if (IsAuxiliaryLayer(a.Layer)) continue;
                List<Point2D> pts = a.ToPoints(12);
                for (int i = 0; i + 1 < pts.Count; i++) drawSeg(pts[i], pts[i + 1]);
                segCount++;
            }
            foreach (Polyline2D pl in geom.Polylines)
            {
                if (IsAuxiliaryLayer(pl.Layer)) continue;
                int cnt = pl.IsClosed ? pl.Points.Count : (pl.Points.Count - 1);
                for (int i = 0; i < cnt; i++)
                {
                    drawSeg(pl.Points[i], pl.Points[(i + 1) % pl.Points.Count]);
                }
                segCount++;
            }
            if (segCount == 0) return null;

            // Flood-fill exterior from border using 4-connectivity
            Queue<int> q = new Queue<int>();
            q.Enqueue(0);
            grid[0] = 2;
            while (q.Count > 0)
            {
                int idx = q.Dequeue();
                int cx = idx % gw;
                int cy = idx / gw;
                if (cx > 0 && grid[idx - 1] == 0) { grid[idx - 1] = 2; q.Enqueue(idx - 1); }
                if (cx + 1 < gw && grid[idx + 1] == 0) { grid[idx + 1] = 2; q.Enqueue(idx + 1); }
                if (cy > 0 && grid[idx - gw] == 0) { grid[idx - gw] = 2; q.Enqueue(idx - gw); }
                if (cy + 1 < gh && grid[idx + gw] == 0) { grid[idx + gw] = 2; q.Enqueue(idx + gw); }
            }

            // Solid = anything NOT exterior (grid != 2)
            // Find topmost-leftmost solid boundary pixel for Moore-Neighbor tracing
            int startX = -1, startY = -1;
            for (int y = 0; y < gh && startY < 0; y++)
            {
                for (int x = 0; x < gw; x++)
                {
                    if (grid[y * gw + x] != 2)
                    {
                        startX = x;
                        startY = y;
                        break;
                    }
                }
            }
            if (startX < 0) return null;

            // Moore-Neighbor clockwise directions (starting from W)
            int[] dx8 = new int[] { -1, -1, 0, 1, 1, 1, 0, -1 };
            int[] dy8 = new int[] { 0, -1, -1, -1, 0, 1, 1, 1 };

            List<Point2D> trace = new List<Point2D>();
            int px = startX, py = startY;
            int backtrackDir = 0; // came from West
            int maxSteps = gw * gh * 2;
            for (int s = 0; s < maxSteps; s++)
            {
                trace.Add(new Point2D(
                    Math.Max(0, Math.Min(geom.Width, (px - pad) * step)),
                    Math.Max(0, Math.Min(geom.Height, (py - pad) * step))));

                bool moved = false;
                for (int d = 1; d <= 8; d++)
                {
                    int nd = (backtrackDir + d) & 7;
                    int nx = px + dx8[nd];
                    int ny = py + dy8[nd];
                    if (nx >= 0 && nx < gw && ny >= 0 && ny < gh && grid[ny * gw + nx] != 2)
                    {
                        px = nx;
                        py = ny;
                        backtrackDir = (nd + 4) & 7;
                        moved = true;
                        break;
                    }
                }
                if (!moved) break;
                if (px == startX && py == startY && s > 4) break;
            }

            if (trace.Count < 8) return null;
            List<Point2D> simplified = SimplifyRdp(trace, step * 0.75);
            return (simplified.Count >= 3) ? simplified : null;
        }

        private static List<Point2D> SimplifyRdp(List<Point2D> pts, double epsilon)
        {
            if (pts.Count <= 4) return pts;
            bool[] keep = new bool[pts.Count];
            keep[0] = true;
            keep[pts.Count - 1] = true;
            RdpRecurse(pts, 0, pts.Count - 1, epsilon, keep);
            List<Point2D> res = new List<Point2D>();
            for (int i = 0; i < pts.Count; i++)
            {
                if (keep[i]) res.Add(pts[i]);
            }
            return res;
        }

        private static void RdpRecurse(List<Point2D> pts, int first, int last, double eps, bool[] keep)
        {
            if (last - first <= 1) return;
            double maxDist = -1;
            int maxIdx = -1;
            Point2D a = pts[first];
            Point2D b = pts[last];
            double dx = b.X - a.X;
            double dy = b.Y - a.Y;
            double len = Math.Sqrt(dx * dx + dy * dy);
            for (int i = first + 1; i < last; i++)
            {
                double dist;
                if (len < 1e-6) dist = pts[i].DistanceTo(a);
                else dist = Math.Abs(dy * pts[i].X - dx * pts[i].Y + b.X * a.Y - b.Y * a.X) / len;
                if (dist > maxDist) { maxDist = dist; maxIdx = i; }
            }
            if (maxDist > eps && maxIdx > first)
            {
                keep[maxIdx] = true;
                RdpRecurse(pts, first, maxIdx, eps, keep);
                RdpRecurse(pts, maxIdx, last, eps, keep);
            }
        }

        private static List<Point2D> ConvexHull(List<Point2D> points)
        {
            List<Point2D> pts = points.OrderBy(p => p.X).ThenBy(p => p.Y).ToList();
            if (pts.Count <= 2) return pts;

            List<Point2D> lower = new List<Point2D>();
            foreach (Point2D p in pts)
            {
                while (lower.Count >= 2 && Cross(lower[lower.Count - 2], lower[lower.Count - 1], p) <= 0)
                {
                    lower.RemoveAt(lower.Count - 1);
                }
                lower.Add(p);
            }

            List<Point2D> upper = new List<Point2D>();
            for (int i = pts.Count - 1; i >= 0; i--)
            {
                Point2D p = pts[i];
                while (upper.Count >= 2 && Cross(upper[upper.Count - 2], upper[upper.Count - 1], p) <= 0)
                {
                    upper.RemoveAt(upper.Count - 1);
                }
                upper.Add(p);
            }

            lower.RemoveAt(lower.Count - 1);
            upper.RemoveAt(upper.Count - 1);
            lower.AddRange(upper);
            return lower;
        }

        private static double Cross(Point2D o, Point2D a, Point2D b)
        {
            return (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);
        }

        public static bool TryParseParentFolder(string filePath, out string material, out double thickness)
        {
            material = "";
            thickness = 0;
            string dir = Path.GetDirectoryName(filePath);
            if (string.IsNullOrEmpty(dir)) return false;
            string folderName = Path.GetFileName(dir).Trim();
            if (string.IsNullOrEmpty(folderName)) return false;

            // Skip generic folder names
            string upper = folderName.ToUpperInvariant();
            if (upper == "CAD" || upper == "DXF" || upper == "DWG" || upper == "SAMPLES") return false;

            // Match "<Material> <Thickness>" e.g. "SS400 10", "SUS304 2.5", "CT3 6mm", "SS400 16.0"
            Match m = Regex.Match(folderName, @"^(.+?)\s+(\d+(?:[.,]\d+)?)\s*(?:mm|MM)?$");
            if (m.Success)
            {
                material = m.Groups[1].Value.Trim();
                string numStr = m.Groups[2].Value.Replace(',', '.');
                double val;
                if (double.TryParse(numStr, NumberStyles.Float, CultureInfo.InvariantCulture, out val) && val > 0 && val <= 500)
                {
                    thickness = val;
                    return true;
                }
            }
            return false;
        }

        private static void ParseFilenameMetadata(string name, out string material, out double thickness, out int quantity)
        {
            material = "";
            thickness = 0;
            quantity = 0;

            Match matM = Regex.Match(name, @"(?<![A-Za-z0-9])(SS400|SS540|SUS304|SUS316|SUS201|CT3|A36|Q345B?|Q235B?|SM490A?|SPCC|SPHC|AL5052|AL6061)(?![A-Za-z0-9])", RegexOptions.IgnoreCase);
            if (matM.Success)
            {
                material = matM.Groups[1].Value.ToUpperInvariant();
            }

            Match thkM = Regex.Match(name, @"(?:^|[_\-\s])(?:PL|T|THK)[_\-\s]*(\d+(?:[.,]\d+)?)(?=$|[_\-\sA-Za-z])", RegexOptions.IgnoreCase);
            if (thkM.Success)
            {
                double val;
                if (double.TryParse(thkM.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out val) && val > 0 && val <= 300)
                {
                    thickness = val;
                }
            }

            Match qtyM = Regex.Match(name, @"(?:_SL|_QTY|_X|SL|QTY)[_\-\s]*(\d+)(?=$|[_\-\s])", RegexOptions.IgnoreCase);
            if (qtyM.Success)
            {
                int q;
                if (int.TryParse(qtyM.Groups[1].Value, out q) && q > 0 && q < 100000)
                {
                    quantity = q;
                }
            }
        }

        private static void ParseTextsMetadata(List<string> texts, out string material, out double thickness, out int quantity)
        {
            material = "";
            thickness = 0;
            quantity = 0;

            string combined = string.Join(" | ", texts.ToArray());
            if (string.IsNullOrEmpty(material))
            {
                Match matM = Regex.Match(combined, @"\b(SS400|SS540|SUS304|SUS316|CT3|A36|Q345B?|Q235B?|SM490A?|SPCC|SPHC)\b", RegexOptions.IgnoreCase);
                if (matM.Success) material = matM.Groups[1].Value.ToUpperInvariant();
            }
            if (thickness <= 0)
            {
                Match thkM = Regex.Match(combined, @"(?:PL|T=|THK:?|DAY:?)\s*(\d+(?:[.,]\d+)?)", RegexOptions.IgnoreCase);
                if (thkM.Success)
                {
                    double val;
                    if (double.TryParse(thkM.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out val) && val > 0 && val <= 300)
                    {
                        thickness = val;
                    }
                }
            }
            if (quantity <= 0)
            {
                Match qtyM = Regex.Match(combined, @"(?:QTY|SL|SO LUONG)[:=\s]*(\d+)", RegexOptions.IgnoreCase);
                if (qtyM.Success)
                {
                    int q;
                    if (int.TryParse(qtyM.Groups[1].Value, out q) && q > 0 && q < 100000)
                    {
                        quantity = q;
                    }
                }
            }
        }

        private static double ParseDouble(string s)
        {
            double v;
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v))
            {
                return v;
            }
            return 0;
        }

        private static int ParseInt(string s)
        {
            int v;
            if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v))
            {
                return v;
            }
            return 0;
        }
    }
}
