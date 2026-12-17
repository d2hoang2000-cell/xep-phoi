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
            DxfGeometry geom = ParseGeometry(filePath, texts);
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

        public static List<PartItem> ParseMultiParts(string filePath, string fallbackPrefix, double defaultThickness)
        {
            List<PartItem> results = new List<PartItem>();
            DxfGeometry rawGeom = new DxfGeometry();
            List<string> rawTexts = new List<string>();
            List<TextEntity> posTexts = new List<TextEntity>();

            ParseRaw(filePath, rawGeom, rawTexts, posTexts);

            // Collect primitive bounding boxes for Union-Find clustering
            List<object> prims = new List<object>();
            List<double[]> boxes = new List<double[]>(); // minX, minY, maxX, maxY

            foreach (Line2D l in rawGeom.Lines)
            {
                prims.Add(l);
                boxes.Add(new double[] {
                    Math.Min(l.Start.X, l.End.X), Math.Min(l.Start.Y, l.End.Y),
                    Math.Max(l.Start.X, l.End.X), Math.Max(l.Start.Y, l.End.Y)
                });
            }
            foreach (Arc2D a in rawGeom.Arcs)
            {
                List<Point2D> pts = a.ToPoints(12);
                prims.Add(a);
                boxes.Add(PointsBBox(pts));
            }
            foreach (Circle2D c in rawGeom.Circles)
            {
                prims.Add(c);
                boxes.Add(new double[] {
                    c.Center.X - c.Radius, c.Center.Y - c.Radius,
                    c.Center.X + c.Radius, c.Center.Y + c.Radius
                });
            }
            foreach (Polyline2D pl in rawGeom.Polylines)
            {
                if (pl.Points == null || pl.Points.Count == 0) continue;
                prims.Add(pl);
                boxes.Add(PointsBBox(pl.Points));
            }

            if (prims.Count == 0)
            {
                return results;
            }

            int n = prims.Count;
            int[] parent = new int[n];
            for (int i = 0; i < n; i++) parent[i] = i;

            double tol = 2.0;
            for (int i = 0; i < n; i++)
            {
                double[] a = boxes[i];
                for (int j = i + 1; j < n; j++)
                {
                    double[] b = boxes[j];
                    bool overlapOrTouch =
                        a[0] - tol <= b[2] && a[2] + tol >= b[0] &&
                        a[1] - tol <= b[3] && a[3] + tol >= b[1];
                    if (overlapOrTouch)
                    {
                        Union(parent, i, j);
                    }
                }
            }

            Dictionary<int, List<int>> clusterMap = new Dictionary<int, List<int>>();
            for (int i = 0; i < n; i++)
            {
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
                if ((maxX - minX) < 5.0 && (maxY - minY) < 5.0) continue;
                clusters.Add(new KeyValuePair<double[], List<int>>(new double[] { minX, minY, maxX, maxY }, indices));
            }

            // Merge clusters that are completely contained inside another (e.g., isolated holes or slots)
            bool merged = true;
            while (merged && clusters.Count > 1)
            {
                merged = false;
                for (int i = 0; i < clusters.Count && !merged; i++)
                {
                    double[] a = clusters[i].Key;
                    for (int j = 0; j < clusters.Count; j++)
                    {
                        if (i == j) continue;
                        double[] b = clusters[j].Key;
                        if (a[0] >= b[0] - 0.5 && a[1] >= b[1] - 0.5 && a[2] <= b[2] + 0.5 && a[3] <= b[3] + 0.5)
                        {
                            clusters[j].Value.AddRange(clusters[i].Value);
                            clusters.RemoveAt(i);
                            merged = true;
                            break;
                        }
                    }
                }
            }

            if (clusters.Count == 0) return results;

            // Sort clusters: top-to-bottom (higher Y first, bucketed), then left-to-right
            clusters = clusters
                .OrderByDescending(c => Math.Round((c.Key[1] + c.Key[3]) * 0.5 / 200.0))
                .ThenBy(c => c.Key[0])
                .ToList();

            string prefix = string.IsNullOrEmpty(fallbackPrefix) ? "CAD" : fallbackPrefix;
            string dummyMat;
            double fileThk = 0;
            int fileQty = 0;
            TryParseParentFolder(filePath, out dummyMat, out fileThk);
            if (fileThk <= 0)
            {
                double t2;
                int q2;
                ParseFilenameMetadata(Path.GetFileNameWithoutExtension(filePath), out dummyMat, out t2, out q2);
                if (t2 > 0) fileThk = t2;
                if (q2 > 0) fileQty = q2;
            }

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

                PartItem part = new PartItem();
                part.Selected = true;
                part.SourcePath = filePath;
                part.IsManual = false;
                part.Geometry = g;
                part.Length = Math.Round(Math.Max(g.Width, g.Height), 1);
                part.Width = Math.Round(Math.Min(g.Width, g.Height), 1);
                part.Thickness = (fileThk > 0) ? fileThk : Math.Max(0, defaultThickness);
                part.Quantity = (clusters.Count == 1 && fileQty > 0) ? fileQty : 1;

                // Try find closest nearby text label for this cluster
                string detectedName;
                int detectedQty;
                double detectedThk;
                if (TryFindClusterLabel(cl.Key, posTexts, out detectedName, out detectedQty, out detectedThk))
                {
                    part.Name = detectedName;
                    if (detectedQty > 0) part.Quantity = detectedQty;
                    if (detectedThk > 0) part.Thickness = detectedThk;
                }
                else
                {
                    part.Name = string.Format("{0}_{1}", prefix, partIdx);
                }

                partIdx++;
                results.Add(part);
            }

            return results;
        }

        private static bool TryFindClusterLabel(double[] bbox, List<TextEntity> texts,
            out string partName, out int qty, out double thk)
        {
            partName = "";
            qty = 0;
            thk = 0;
            if (texts == null || texts.Count == 0) return false;

            double w = bbox[2] - bbox[0];
            double h = bbox[3] - bbox[1];
            double cx = (bbox[0] + bbox[2]) * 0.5;
            double cy = (bbox[1] + bbox[3]) * 0.5;
            double searchMargin = Math.Max(150.0, Math.Max(w, h) * 0.35);

            double bestDist = double.MaxValue;
            string bestRaw = "";

            foreach (TextEntity te in texts)
            {
                string cleaned = CleanMText(te.Text);
                if (string.IsNullOrWhiteSpace(cleaned)) continue;
                // Skip pure numeric strings (dimensions)
                double dummyNum;
                if (double.TryParse(cleaned.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out dummyNum)) continue;

                bool inExpanded =
                    te.X >= bbox[0] - searchMargin && te.X <= bbox[2] + searchMargin &&
                    te.Y >= bbox[1] - searchMargin && te.Y <= bbox[3] + searchMargin;
                if (!inExpanded) continue;

                double dx = te.X - cx;
                double dy = te.Y - cy;
                double dist = Math.Sqrt(dx * dx + dy * dy);
                if (dist < bestDist)
                {
                    bestDist = dist;
                    bestRaw = cleaned;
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
            DxfGeometry geom = new DxfGeometry();
            ParseRaw(filePath, geom, collectedTexts, null);
            AnalyzeContoursAndArea(geom);
            return geom;
        }

        private static void ParseRaw(string filePath, DxfGeometry geom, List<string> collectedTexts, List<TextEntity> posTexts)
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

                    if (sectionName == "BLOCKS")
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

            ParseEntities(entitiesPairs, 0, entitiesPairs.Count, blocks, geom, collectedTexts, posTexts, 0, 0, 1, 1, 0, 0);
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
            int depth)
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
                    while (i < end && pairs[i].Code != 0)
                    {
                        if (pairs[i].Code == 8) layer = pairs[i].Value;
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
                    List<Point2D> expanded = ExpandBulges(pts, bulges, closed);
                    if (expanded.Count >= 2)
                    {
                        geom.Polylines.Add(new Polyline2D(expanded, closed, layer));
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
                    double x1 = 0, y1 = 0, x2 = 0, y2 = 0;
                    for (int k = entStart; k < entEnd; k++)
                    {
                        int c = pairs[k].Code;
                        if (c == 8) layer = pairs[k].Value;
                        else if (c == 10) x1 = ParseDouble(pairs[k].Value);
                        else if (c == 20) y1 = ParseDouble(pairs[k].Value);
                        else if (c == 11) x2 = ParseDouble(pairs[k].Value);
                        else if (c == 21) y2 = ParseDouble(pairs[k].Value);
                    }
                    geom.Lines.Add(new Line2D(xform(x1, y1), xform(x2, y2), layer));
                }
                else if (entType == "LWPOLYLINE")
                {
                    string layer = "0";
                    int flags = 0;
                    List<Point2D> pts = new List<Point2D>();
                    List<double> bulges = new List<double>();
                    double curX = 0;
                    bool hasX = false;
                    for (int k = entStart; k < entEnd; k++)
                    {
                        int c = pairs[k].Code;
                        if (c == 8) layer = pairs[k].Value;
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
                    bool closed = (flags & 1) != 0;
                    if (!closed && pts.Count >= 3 && pts[0].DistanceTo(pts[pts.Count - 1]) < 0.01)
                    {
                        closed = true;
                    }
                    List<Point2D> expanded = ExpandBulges(pts, bulges, closed);
                    if (expanded.Count >= 2)
                    {
                        geom.Polylines.Add(new Polyline2D(expanded, closed, layer));
                    }
                }
                else if (entType == "CIRCLE")
                {
                    string layer = "0";
                    double cx = 0, cy = 0, r = 0;
                    for (int k = entStart; k < entEnd; k++)
                    {
                        int c = pairs[k].Code;
                        if (c == 8) layer = pairs[k].Value;
                        else if (c == 10) cx = ParseDouble(pairs[k].Value);
                        else if (c == 20) cy = ParseDouble(pairs[k].Value);
                        else if (c == 40) r = ParseDouble(pairs[k].Value);
                    }
                    if (r > 0.001)
                    {
                        geom.Circles.Add(new Circle2D(xform(cx, cy), r * avgScale, layer));
                    }
                }
                else if (entType == "ARC")
                {
                    string layer = "0";
                    double cx = 0, cy = 0, r = 0, sa = 0, ea = 360;
                    for (int k = entStart; k < entEnd; k++)
                    {
                        int c = pairs[k].Code;
                        if (c == 8) layer = pairs[k].Value;
                        else if (c == 10) cx = ParseDouble(pairs[k].Value);
                        else if (c == 20) cy = ParseDouble(pairs[k].Value);
                        else if (c == 40) r = ParseDouble(pairs[k].Value);
                        else if (c == 50) sa = ParseDouble(pairs[k].Value);
                        else if (c == 51) ea = ParseDouble(pairs[k].Value);
                    }
                    if (r > 0.001)
                    {
                        geom.Arcs.Add(new Arc2D(xform(cx, cy), r * avgScale, sa + rotDeg, ea + rotDeg, layer));
                    }
                }
                else if (entType == "ELLIPSE")
                {
                    string layer = "0";
                    double cx = 0, cy = 0, mx = 1, my = 0, ratio = 1, sp = 0, ep = Math.PI * 2.0;
                    for (int k = entStart; k < entEnd; k++)
                    {
                        int c = pairs[k].Code;
                        if (c == 8) layer = pairs[k].Value;
                        else if (c == 10) cx = ParseDouble(pairs[k].Value);
                        else if (c == 20) cy = ParseDouble(pairs[k].Value);
                        else if (c == 11) mx = ParseDouble(pairs[k].Value);
                        else if (c == 21) my = ParseDouble(pairs[k].Value);
                        else if (c == 40) ratio = ParseDouble(pairs[k].Value);
                        else if (c == 41) sp = ParseDouble(pairs[k].Value);
                        else if (c == 42) ep = ParseDouble(pairs[k].Value);
                    }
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
                    geom.Polylines.Add(new Polyline2D(pts, closed, layer));
                }
                else if (entType == "SPLINE")
                {
                    string layer = "0";
                    int flags = 0;
                    List<Point2D> ctrlPts = new List<Point2D>();
                    List<Point2D> fitPts = new List<Point2D>();
                    double cx = 0, fx = 0;
                    bool hasCx = false, hasFx = false;
                    for (int k = entStart; k < entEnd; k++)
                    {
                        int c = pairs[k].Code;
                        if (c == 8) layer = pairs[k].Value;
                        else if (c == 70) flags = ParseInt(pairs[k].Value);
                        else if (c == 10) { cx = ParseDouble(pairs[k].Value); hasCx = true; }
                        else if (c == 20 && hasCx) { ctrlPts.Add(xform(cx, ParseDouble(pairs[k].Value))); hasCx = false; }
                        else if (c == 11) { fx = ParseDouble(pairs[k].Value); hasFx = true; }
                        else if (c == 21 && hasFx) { fitPts.Add(xform(fx, ParseDouble(pairs[k].Value))); hasFx = false; }
                    }
                    List<Point2D> usePts = fitPts.Count >= 2 ? fitPts : ctrlPts;
                    if (usePts.Count >= 2)
                    {
                        geom.Polylines.Add(new Polyline2D(usePts, (flags & 1) != 0, layer));
                    }
                }
                else if (entType == "TEXT" || entType == "MTEXT")
                {
                    double textX = 0, textY = 0;
                    StringBuilder textBuf = new StringBuilder();
                    for (int k = entStart; k < entEnd; k++)
                    {
                        int c = pairs[k].Code;
                        if (c == 10) textX = ParseDouble(pairs[k].Value);
                        else if (c == 20) textY = ParseDouble(pairs[k].Value);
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
                        ParseEntities(blk.EntityPairs, 0, blk.EntityPairs.Count, blocks, geom, texts, posTexts,
                            insertWorld.X, insertWorld.Y, sx * isx, sy * isy, rotDeg + irot, depth + 1);
                    }
                }
            }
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
            foreach (Polyline2D pl in geom.Polylines)
            {
                if (pl.Points.Count >= 3 && (pl.IsClosed || pl.Points[0].DistanceTo(pl.Points[pl.Points.Count - 1]) < 0.5))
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

            // 4. Concave Raster Boundary-Trace Fallback (handles T-junctions, bend lines, and small gaps)
            if (bestPoly == null || bestPoly.Count < 3)
            {
                List<Point2D> traced = ExtractConcaveContourFromEntities(geom);
                if (traced != null && traced.Count >= 3 && coversOuter(traced))
                {
                    bestPoly = traced;
                    bestArea = Math.Abs(DxfGeometry.PolygonArea(traced));
                    outerCircle = null;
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
