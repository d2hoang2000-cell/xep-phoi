using System;
using System.Collections.Generic;
using System.Linq;

namespace XepPhoi
{
    public static class NestingEngine
    {
        private struct RectD
        {
            public double X;
            public double Y;
            public double W;
            public double H;

            public RectD(double x, double y, double w, double h)
            {
                this.X = x;
                this.Y = y;
                this.W = w;
                this.H = h;
            }

            public double Right { get { return this.X + this.W; } }
            public double Top { get { return this.Y + this.H; } }
            public double Area { get { return this.W * this.H; } }
        }

        private class WorkItem
        {
            public PartItem SourcePart;
            public string DisplayName;
            public DxfGeometry BaseGeom;
            public double AlignAngleDeg;
            public DxfGeometry Geom0;
            public DxfGeometry Geom90;
            public double W;
            public double H;
            public double AreaMm2;

            public bool IsPair;
            public WorkItem SecondItem;
            public DxfGeometry SecondGeom180;
            public double FirstOffsetX;
            public double FirstOffsetY;
            public double SecondOffsetX;
            public double SecondOffsetY;
        }

        private class PairCacheEntry
        {
            public bool Found;
            public DxfGeometry Geom180;
            public double FirstOffsetX;
            public double FirstOffsetY;
            public double SecondOffsetX;
            public double SecondOffsetY;
            public double PairW;
            public double PairH;
        }

        private enum Heuristic
        {
            BestShortSideFit,
            BestAreaFit,
            BottomLeft
        }

        private class MaxRectsBin
        {
            public double BinW;
            public double BinH;
            public double Margin;
            public double Kerf;
            public List<RectD> FreeRects;

            public MaxRectsBin(double binW, double binH, double margin, double kerf)
            {
                this.BinW = binW;
                this.BinH = binH;
                this.Margin = margin;
                this.Kerf = kerf;
                this.FreeRects = new List<RectD>();
                double uw = Math.Max(0, binW - 2.0 * margin);
                double uh = Math.Max(0, binH - 2.0 * margin);
                if (uw > 0 && uh > 0)
                {
                    this.FreeRects.Add(new RectD(margin, margin, uw, uh));
                }
            }

            public bool TryPlace(double partW, double partH, Heuristic heur, out double bestX, out double bestY, out int bestRot)
            {
                bestX = 0;
                bestY = 0;
                bestRot = 0;

                double bestScore1 = double.MaxValue;
                double bestScore2 = double.MaxValue;
                bool found = false;

                double usableRight = this.BinW - this.Margin + 1e-4;
                double usableTop = this.BinH - this.Margin + 1e-4;

                for (int i = 0; i < this.FreeRects.Count; i++)
                {
                    RectD fr = this.FreeRects[i];

                    if (partW <= fr.W + 1e-4 && partH <= fr.H + 1e-4 &&
                        fr.X + partW <= usableRight && fr.Y + partH <= usableTop)
                    {
                        double s1, s2;
                        ScorePlacement(fr, partW, partH, heur, out s1, out s2);
                        if (s1 < bestScore1 - 1e-6 || (Math.Abs(s1 - bestScore1) <= 1e-6 && s2 < bestScore2 - 1e-6))
                        {
                            bestScore1 = s1;
                            bestScore2 = s2;
                            bestX = fr.X;
                            bestY = fr.Y;
                            bestRot = 0;
                            found = true;
                        }
                    }

                    if (Math.Abs(partW - partH) > 0.5 &&
                        partH <= fr.W + 1e-4 && partW <= fr.H + 1e-4 &&
                        fr.X + partH <= usableRight && fr.Y + partW <= usableTop)
                    {
                        double s1, s2;
                        ScorePlacement(fr, partH, partW, heur, out s1, out s2);
                        if (s1 < bestScore1 - 1e-6 || (Math.Abs(s1 - bestScore1) <= 1e-6 && s2 < bestScore2 - 1e-6))
                        {
                            bestScore1 = s1;
                            bestScore2 = s2;
                            bestX = fr.X;
                            bestY = fr.Y;
                            bestRot = 90;
                            found = true;
                        }
                    }
                }

                if (found)
                {
                    double pw = (bestRot == 0) ? partW : partH;
                    double ph = (bestRot == 0) ? partH : partW;
                    double rw = Math.Min(pw + this.Kerf, this.BinW - this.Margin - bestX);
                    double rh = Math.Min(ph + this.Kerf, this.BinH - this.Margin - bestY);
                    if (rw < pw) rw = pw;
                    if (rh < ph) rh = ph;
                    PlaceRect(new RectD(bestX, bestY, rw, rh));
                }

                return found;
            }

            private static void ScorePlacement(RectD fr, double w, double h, Heuristic heur, out double s1, out double s2)
            {
                double leftoverX = fr.W - w;
                double leftoverY = fr.H - h;
                if (heur == Heuristic.BestShortSideFit)
                {
                    s1 = Math.Min(leftoverX, leftoverY);
                    s2 = Math.Max(leftoverX, leftoverY);
                }
                else if (heur == Heuristic.BestAreaFit)
                {
                    s1 = fr.Area - w * h;
                    s2 = Math.Min(leftoverX, leftoverY);
                }
                else
                {
                    s1 = fr.Y + h;
                    s2 = fr.X;
                }
            }

            public void PlaceRect(RectD placed)
            {
                List<RectD> newFree = new List<RectD>();
                for (int i = 0; i < this.FreeRects.Count; i++)
                {
                    RectD fr = this.FreeRects[i];
                    if (!Intersects(fr, placed))
                    {
                        newFree.Add(fr);
                        continue;
                    }

                    if (placed.X < fr.Right && placed.Right > fr.X)
                    {
                        if (placed.Y > fr.Y && placed.Y < fr.Top)
                        {
                            newFree.Add(new RectD(fr.X, fr.Y, fr.W, placed.Y - fr.Y));
                        }
                        if (placed.Top < fr.Top)
                        {
                            newFree.Add(new RectD(fr.X, placed.Top, fr.W, fr.Top - placed.Top));
                        }
                    }

                    if (placed.Y < fr.Top && placed.Top > fr.Y)
                    {
                        if (placed.X > fr.X && placed.X < fr.Right)
                        {
                            newFree.Add(new RectD(fr.X, fr.Y, placed.X - fr.X, fr.H));
                        }
                        if (placed.Right < fr.Right)
                        {
                            newFree.Add(new RectD(placed.Right, fr.Y, fr.Right - placed.Right, fr.H));
                        }
                    }
                }

                this.FreeRects = PruneFreeList(newFree);
            }

            private static bool Intersects(RectD a, RectD b)
            {
                return !(b.X >= a.Right - 1e-6 || b.Right <= a.X + 1e-6 ||
                         b.Y >= a.Top - 1e-6 || b.Top <= a.Y + 1e-6);
            }

            private static List<RectD> PruneFreeList(List<RectD> list)
            {
                List<RectD> clean = new List<RectD>(list.Count);
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i].W > 0.5 && list[i].H > 0.5) clean.Add(list[i]);
                }

                bool[] remove = new bool[clean.Count];
                for (int i = 0; i < clean.Count; i++)
                {
                    if (remove[i]) continue;
                    for (int j = i + 1; j < clean.Count; j++)
                    {
                        if (remove[j]) continue;
                        if (IsContainedIn(clean[i], clean[j])) { remove[i] = true; break; }
                        if (IsContainedIn(clean[j], clean[i])) { remove[j] = true; }
                    }
                }

                List<RectD> result = new List<RectD>();
                for (int i = 0; i < clean.Count; i++)
                {
                    if (!remove[i]) result.Add(clean[i]);
                }
                return result;
            }

            private static bool IsContainedIn(RectD a, RectD b)
            {
                return a.X >= b.X - 1e-5 && a.Y >= b.Y - 1e-5 &&
                       a.Right <= b.Right + 1e-5 && a.Top <= b.Top + 1e-5;
            }
        }

        private class PartBitset
        {
            public DxfGeometry Geom;
            public double AngleDeg;
            public int MaskW;
            public int MaskH;
            public int WordsPerRow;
            public ulong[] Rows; // flat [y * WordsPerRow + w]
        }

        private class TrueShapeGrid
        {
            public double CellSize;
            public int GridW;
            public int GridH;
            public int WordsPerRow;
            public ulong[] Occupied;

            public TrueShapeGrid(double sheetL, double sheetW, double cellSize)
            {
                this.CellSize = cellSize;
                this.GridW = Math.Max(1, (int)Math.Ceiling(sheetL / cellSize));
                this.GridH = Math.Max(1, (int)Math.Ceiling(sheetW / cellSize));
                this.WordsPerRow = (this.GridW + 63) / 64;
                this.Occupied = new ulong[this.GridH * this.WordsPerRow];
            }

            public void MarkPlacedPart(PlacedPart pp, double kerf)
            {
                if (pp == null || pp.Geometry == null) return;
                List<Point2D> outer = pp.Geometry.OuterPolygon;
                if (outer == null || outer.Count < 3)
                {
                    outer = DxfGeometry.CreateRectangle(Math.Max(1, pp.PlacedLength), Math.Max(1, pp.PlacedWidth)).OuterPolygon;
                }

                double pad = Math.Max(kerf, 0.5);
                int kerfCells = Math.Max(1, (int)Math.Ceiling(pad / this.CellSize));

                // Compute bounding box in grid coordinates (with kerf dilation)
                int minGx = Math.Max(0, (int)Math.Floor((pp.X - pad) / this.CellSize));
                int maxGx = Math.Min(this.GridW - 1, (int)Math.Ceiling((pp.X + pp.PlacedLength + pad) / this.CellSize));
                int minGy = Math.Max(0, (int)Math.Floor((pp.Y - pad) / this.CellSize));
                int maxGy = Math.Min(this.GridH - 1, (int)Math.Ceiling((pp.Y + pp.PlacedWidth + pad) / this.CellSize));

                // Shift outer polygon to sheet coordinates
                List<Point2D> outerW = new List<Point2D>(outer.Count);
                for (int i = 0; i < outer.Count; i++)
                {
                    outerW.Add(new Point2D(outer[i].X + pp.X, outer[i].Y + pp.Y));
                }

                // Shift cutouts to sheet coordinates
                List<List<Point2D>> cutoutsW = null;
                if (pp.Geometry.InnerCutouts != null && pp.Geometry.InnerCutouts.Count > 0)
                {
                    cutoutsW = new List<List<Point2D>>();
                    foreach (List<Point2D> ic in pp.Geometry.InnerCutouts)
                    {
                        if (ic == null || ic.Count < 3) continue;
                        List<Point2D> cw = new List<Point2D>(ic.Count);
                        for (int i = 0; i < ic.Count; i++)
                        {
                            cw.Add(new Point2D(ic[i].X + pp.X, ic[i].Y + pp.Y));
                        }
                        cutoutsW.Add(cw);
                    }
                }

                int localW = maxGx - minGx + 1;
                int localH = maxGy - minGy + 1;
                if (localW <= 0 || localH <= 0) return;

                // Scanline fill outer polygon into local bool mask
                bool[] solid = new bool[localW * localH];
                List<double> xs = new List<double>();
                for (int gy = minGy; gy <= maxGy; gy++)
                {
                    double cy = (gy + 0.5) * this.CellSize;
                    xs.Clear();
                    ScanlineIntersections(outerW, cy, xs);
                    xs.Sort();
                    int rowBase = (gy - minGy) * localW;
                    for (int k = 0; k + 1 < xs.Count; k += 2)
                    {
                        int x0 = Math.Max(minGx, (int)Math.Floor(xs[k] / this.CellSize));
                        int x1 = Math.Min(maxGx, (int)Math.Ceiling(xs[k + 1] / this.CellSize));
                        for (int gx = x0; gx <= x1; gx++)
                        {
                            solid[rowBase + (gx - minGx)] = true;
                        }
                    }
                }

                // Also rasterize all actual entity segments (catches thin end-ears/flanges missed by polygon simplification)
                List<Line2D> entSegs = pp.Geometry.GetAllEntitySegments();
                foreach (Line2D seg in entSegs)
                {
                    int sx0 = (int)Math.Floor((seg.Start.X + pp.X) / this.CellSize);
                    int sy0 = (int)Math.Floor((seg.Start.Y + pp.Y) / this.CellSize);
                    int sx1 = (int)Math.Floor((seg.End.X + pp.X) / this.CellSize);
                    int sy1 = (int)Math.Floor((seg.End.Y + pp.Y) / this.CellSize);
                    RasterizeLineLocal(solid, localW, localH, minGx, minGy, sx0, sy0, sx1, sy1);
                }

                // Dilate solid by kerfCells so parts stay separated by kerf
                for (int ly = 0; ly < localH; ly++)
                {
                    int rowBase = ly * localW;
                    int gy = minGy + ly;
                    int gy0 = Math.Max(0, gy - kerfCells);
                    int gy1 = Math.Min(this.GridH - 1, gy + kerfCells);
                    for (int lx = 0; lx < localW; lx++)
                    {
                        if (!solid[rowBase + lx]) continue;
                        int gx = minGx + lx;
                        int gx0 = Math.Max(0, gx - kerfCells);
                        int gx1 = Math.Min(this.GridW - 1, gx + kerfCells);
                        for (int ty = gy0; ty <= gy1; ty++)
                        {
                            SetRange(ty, gx0, gx1);
                        }
                    }
                }

                // Punch out inner cutouts (shrunk inward by kerf + cellSize for clearance)
                if (cutoutsW != null)
                {
                    double clearSq = (pad + this.CellSize) * (pad + this.CellSize);
                    foreach (List<Point2D> cw in cutoutsW)
                    {
                        double cMinX = double.MaxValue, cMinY = double.MaxValue;
                        double cMaxX = double.MinValue, cMaxY = double.MinValue;
                        for (int i = 0; i < cw.Count; i++)
                        {
                            if (cw[i].X < cMinX) cMinX = cw[i].X;
                            if (cw[i].Y < cMinY) cMinY = cw[i].Y;
                            if (cw[i].X > cMaxX) cMaxX = cw[i].X;
                            if (cw[i].Y > cMaxY) cMaxY = cw[i].Y;
                        }
                        int cgx0 = Math.Max(0, (int)Math.Floor(cMinX / this.CellSize));
                        int cgx1 = Math.Min(this.GridW - 1, (int)Math.Ceiling(cMaxX / this.CellSize));
                        int cgy0 = Math.Max(0, (int)Math.Floor(cMinY / this.CellSize));
                        int cgy1 = Math.Min(this.GridH - 1, (int)Math.Ceiling(cMaxY / this.CellSize));

                        for (int gy = cgy0; gy <= cgy1; gy++)
                        {
                            double cy = (gy + 0.5) * this.CellSize;
                            xs.Clear();
                            ScanlineIntersections(cw, cy, xs);
                            xs.Sort();
                            for (int k = 0; k + 1 < xs.Count; k += 2)
                            {
                                int x0 = Math.Max(cgx0, (int)Math.Floor(xs[k] / this.CellSize));
                                int x1 = Math.Min(cgx1, (int)Math.Ceiling(xs[k + 1] / this.CellSize));
                                for (int gx = x0; gx <= x1; gx++)
                                {
                                    double cx = (gx + 0.5) * this.CellSize;
                                    if (MinDistToPolySq(cx, cy, cw) > clearSq)
                                    {
                                        ClearBit(gy, gx);
                                    }
                                }
                            }
                        }
                    }
                }
            }

            private static void RasterizeLineLocal(bool[] solid, int localW, int localH, int minGx, int minGy,
                int x0, int y0, int x1, int y1)
            {
                int dx = Math.Abs(x1 - x0);
                int dy = Math.Abs(y1 - y0);
                int sx = (x0 < x1) ? 1 : -1;
                int sy = (y0 < y1) ? 1 : -1;
                int err = dx - dy;
                while (true)
                {
                    int lx = x0 - minGx;
                    int ly = y0 - minGy;
                    if (lx >= 0 && lx < localW && ly >= 0 && ly < localH)
                    {
                        solid[ly * localW + lx] = true;
                    }
                    if (x0 == x1 && y0 == y1) break;
                    int e2 = err * 2;
                    if (e2 > -dy) { err -= dy; x0 += sx; }
                    if (e2 < dx) { err += dx; y0 += sy; }
                }
            }

            private void SetRange(int gy, int gx0, int gx1)
            {
                int rowOffset = gy * this.WordsPerRow;
                int w0 = gx0 >> 6;
                int w1 = gx1 >> 6;
                int b0 = gx0 & 63;
                int b1 = gx1 & 63;

                if (w0 == w1)
                {
                    ulong mask = (~0UL << b0) & (~0UL >> (63 - b1));
                    this.Occupied[rowOffset + w0] |= mask;
                }
                else
                {
                    this.Occupied[rowOffset + w0] |= (~0UL << b0);
                    for (int w = w0 + 1; w < w1; w++)
                    {
                        this.Occupied[rowOffset + w] = ~0UL;
                    }
                    this.Occupied[rowOffset + w1] |= (~0UL >> (63 - b1));
                }
            }

            private void ClearBit(int gy, int gx)
            {
                this.Occupied[gy * this.WordsPerRow + (gx >> 6)] &= ~(1UL << (gx & 63));
            }

            public bool TryFindFit(PartBitset mask, int minGx, int maxGx, int minGy, int maxGy, int stride, out int fitGx, out int fitGy)
            {
                fitGx = 0;
                fitGy = 0;
                int limX = maxGx - mask.MaskW + 1;
                int limY = maxGy - mask.MaskH + 1;
                if (limX < minGx || limY < minGy) return false;
                if (stride < 1) stride = 1;

                for (int gy = minGy; gy <= limY; gy += stride)
                {
                    for (int gx = minGx; gx <= limX; gx += stride)
                    {
                        if (FitsAt(mask, gx, gy))
                        {
                            fitGx = gx;
                            fitGy = gy;
                            return true;
                        }
                    }
                }
                return false;
            }

            private bool FitsAt(PartBitset mask, int gx, int gy)
            {
                int wordIdx = gx >> 6;
                int bitShift = gx & 63;
                int invShift = 64 - bitShift;
                int mWpr = mask.WordsPerRow;
                int gWpr = this.WordsPerRow;

                for (int my = 0; my < mask.MaskH; my++)
                {
                    int gRow = (gy + my) * gWpr + wordIdx;
                    int mRow = my * mWpr;
                    for (int mw = 0; mw < mWpr; mw++)
                    {
                        ulong mWord = mask.Rows[mRow + mw];
                        if (mWord == 0) continue;
                        if ((this.Occupied[gRow + mw] & (mWord << bitShift)) != 0) return false;
                        if (bitShift > 0 && mw + wordIdx + 1 < gWpr)
                        {
                            if ((this.Occupied[gRow + mw + 1] & (mWord >> invShift)) != 0) return false;
                        }
                    }
                }
                return true;
            }
        }

        private static PartBitset BuildPartBitset(DxfGeometry g, double angleDeg, double cellSize)
        {
            int maskW = Math.Max(1, (int)Math.Ceiling(g.Width / cellSize));
            int maskH = Math.Max(1, (int)Math.Ceiling(g.Height / cellSize));
            int wpr = (maskW + 63) / 64;
            ulong[] rows = new ulong[maskH * wpr];

            List<Point2D> poly = g.OuterPolygon;
            if (poly == null || poly.Count < 3)
            {
                poly = DxfGeometry.CreateRectangle(Math.Max(1, g.Width), Math.Max(1, g.Height)).OuterPolygon;
            }

            List<double> xs = new List<double>();
            for (int gy = 0; gy < maskH; gy++)
            {
                double cy = (gy + 0.5) * cellSize;
                xs.Clear();
                ScanlineIntersections(poly, cy, xs);
                xs.Sort();
                int rowBase = gy * wpr;
                for (int k = 0; k + 1 < xs.Count; k += 2)
                {
                    int x0 = Math.Max(0, (int)Math.Floor(xs[k] / cellSize));
                    int x1 = Math.Min(maskW - 1, (int)Math.Ceiling(xs[k + 1] / cellSize));
                    for (int gx = x0; gx <= x1; gx++)
                    {
                        rows[rowBase + (gx >> 6)] |= (1UL << (gx & 63));
                    }
                }
            }

            // Also rasterize all actual entity segments so thin ears/tabs are never missed
            List<Line2D> segs = g.GetAllEntitySegments();
            foreach (Line2D seg in segs)
            {
                int sx0 = Math.Max(0, Math.Min(maskW - 1, (int)Math.Floor(seg.Start.X / cellSize)));
                int sy0 = Math.Max(0, Math.Min(maskH - 1, (int)Math.Floor(seg.Start.Y / cellSize)));
                int sx1 = Math.Max(0, Math.Min(maskW - 1, (int)Math.Floor(seg.End.X / cellSize)));
                int sy1 = Math.Max(0, Math.Min(maskH - 1, (int)Math.Floor(seg.End.Y / cellSize)));
                int dx = Math.Abs(sx1 - sx0);
                int dy = Math.Abs(sy1 - sy0);
                int stepX = (sx0 < sx1) ? 1 : -1;
                int stepY = (sy0 < sy1) ? 1 : -1;
                int err = dx - dy;
                while (true)
                {
                    rows[sy0 * wpr + (sx0 >> 6)] |= (1UL << (sx0 & 63));
                    if (sx0 == sx1 && sy0 == sy1) break;
                    int e2 = err * 2;
                    if (e2 > -dy) { err -= dy; sx0 += stepX; }
                    if (e2 < dx) { err += dx; sy0 += stepY; }
                }
            }

            PartBitset pb = new PartBitset();
            pb.Geom = g;
            pb.AngleDeg = angleDeg;
            pb.MaskW = maskW;
            pb.MaskH = maskH;
            pb.WordsPerRow = wpr;
            pb.Rows = rows;
            return pb;
        }

        private static void ScanlineIntersections(List<Point2D> poly, double y, List<double> outXs)
        {
            int n = poly.Count;
            for (int i = 0, j = n - 1; i < n; j = i++)
            {
                Point2D p1 = poly[j];
                Point2D p2 = poly[i];
                if ((p1.Y <= y && p2.Y > y) || (p2.Y <= y && p1.Y > y))
                {
                    double t = (y - p1.Y) / (p2.Y - p1.Y);
                    outXs.Add(p1.X + t * (p2.X - p1.X));
                }
            }
        }

        private static double MinDistToPolySq(double x, double y, List<Point2D> poly)
        {
            Point2D p = new Point2D(x, y);
            double best = double.MaxValue;
            int n = poly.Count;
            for (int i = 0; i < n; i++)
            {
                double d = PointToSegmentDistSq(p, poly[i], poly[(i + 1) % n]);
                if (d < best) best = d;
            }
            return best;
        }

        private static double FindBestAlignmentAngle(DxfGeometry geom)
        {
            if (geom == null || geom.OuterPolygon == null || geom.OuterPolygon.Count < 3) return 0.0;
            double baseArea = geom.Width * geom.Height;
            if (baseArea <= 1.0) return 0.0;

            List<Point2D> poly = geom.OuterPolygon;
            List<KeyValuePair<double, double>> edges = new List<KeyValuePair<double, double>>();
            for (int i = 0; i < poly.Count; i++)
            {
                Point2D a = poly[i];
                Point2D b = poly[(i + 1) % poly.Count];
                double dx = b.X - a.X;
                double dy = b.Y - a.Y;
                double len = Math.Sqrt(dx * dx + dy * dy);
                if (len < 1.0) continue;
                double angDeg = -(Math.Atan2(dy, dx) * 180.0 / Math.PI);
                angDeg = ((angDeg % 90.0) + 90.0) % 90.0;
                edges.Add(new KeyValuePair<double, double>(len, angDeg));
            }

            edges = edges.OrderByDescending(e => e.Key).Take(6).ToList();
            double bestAngle = 0.0;
            double bestArea = baseArea;

            foreach (KeyValuePair<double, double> e in edges)
            {
                double cand = Math.Round(e.Value, 2);
                if (cand < 0.2 || cand > 89.8) continue;
                DxfGeometry rot = geom.GetRotated(cand);
                double area = rot.Width * rot.Height;
                if (area < bestArea * 0.99)
                {
                    bestArea = area;
                    bestAngle = cand;
                }
            }

            return bestAngle;
        }

        private static List<double> BuildCandidateAngles(int rotStepDeg)
        {
            int step = rotStepDeg;
            if (step != 90 && step != 45 && step != 15 && step != 5) step = 15;

            List<double> angles = new List<double>();
            HashSet<int> added = new HashSet<int>();
            int[] primaries = new int[] { 0, 90, 180, 270 };
            foreach (int a in primaries)
            {
                angles.Add(a);
                added.Add(a);
            }
            for (int a = step; a < 360; a += step)
            {
                if (!added.Contains(a))
                {
                    angles.Add(a);
                    added.Add(a);
                }
            }
            return angles;
        }

        public static NestingResult Run(List<PartItem> parts, NestingSettings settings)
        {
            NestingResult result = new NestingResult();
            if (parts == null || settings == null) return result;

            double sheetL = Math.Max(100, settings.SheetLength);
            double sheetW = Math.Max(100, settings.SheetWidth);
            double margin = Math.Max(0, settings.EdgeMargin);
            double kerf = Math.Max(0, settings.Kerf);
            int setMult = Math.Max(1, settings.SetMultiplier);
            int rotStep = settings.RotationStepDeg > 0 ? settings.RotationStepDeg : 15;

            // Build deduplicated allowed sheet sizes sorted ascending by Area
            List<SheetSizeOption> allowedSizes = new List<SheetSizeOption>();
            if (settings.AllowedSheetSizes != null && settings.AllowedSheetSizes.Count > 0)
            {
                HashSet<string> seen = new HashSet<string>();
                foreach (SheetSizeOption opt in settings.AllowedSheetSizes)
                {
                    if (opt == null || opt.Length < 100 || opt.Width < 100) continue;
                    SheetSizeOption norm = new SheetSizeOption(opt.Length, opt.Width);
                    string k = string.Format("{0:0}x{1:0}", norm.Length, norm.Width);
                    if (seen.Add(k)) allowedSizes.Add(norm);
                }
            }
            if (allowedSizes.Count == 0)
            {
                allowedSizes.Add(new SheetSizeOption(sheetL, sheetW));
            }
            allowedSizes = allowedSizes.OrderBy(s => s.Area).ToList();

            double maxSheetL = allowedSizes[allowedSizes.Count - 1].Length;
            double maxSheetW = allowedSizes[allowedSizes.Count - 1].Width;
            double usableL = Math.Max(10, maxSheetL - 2.0 * margin);
            double usableW = Math.Max(10, maxSheetW - 2.0 * margin);
            double baseCellSize = Math.Max(3.0, Math.Ceiling(Math.Max(maxSheetL, maxSheetW) / 950.0));

            List<PartItem> activeParts = parts.Where(p => p != null && p.Selected && p.Quantity > 0).ToList();
            if (activeParts.Count == 0)
            {
                result.Warnings.Add("Chưa có chi tiết nào được chọn để xếp phôi.");
                return result;
            }

            List<double> candAngles = BuildCandidateAngles(rotStep);
            Dictionary<string, PartBitset> bitsetCache = new Dictionary<string, PartBitset>();
            Dictionary<string, PairCacheEntry> pairCache = new Dictionary<string, PairCacheEntry>();

            IEnumerable<IGrouping<string, PartItem>> groups = activeParts
                .GroupBy(p => ((p.Material ?? "").Trim().ToUpperInvariant()) + "|" + Math.Round(p.Thickness, 2).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture))
                .OrderBy(g => (g.First().Material ?? "").Trim().ToUpperInvariant())
                .ThenBy(g => Math.Round(g.First().Thickness, 2));

            foreach (IGrouping<string, PartItem> grp in groups)
            {
                string material = (grp.First().Material ?? "").Trim();
                double thickness = Math.Round(grp.First().Thickness, 2);
                string grpLabel = NestedSheet.FormatGroupLabel(material, thickness);

                List<SheetSizeOption> groupAllowed = allowedSizes;
                List<SheetSizeOption> customSizes;
                if (settings.GroupSheetSizes != null &&
                    settings.GroupSheetSizes.TryGetValue(grpLabel, out customSizes) &&
                    customSizes != null && customSizes.Count > 0)
                {
                    List<SheetSizeOption> normCustom = new List<SheetSizeOption>();
                    HashSet<string> seenC = new HashSet<string>();
                    foreach (SheetSizeOption opt in customSizes)
                    {
                        if (opt == null || opt.Length < 100 || opt.Width < 100) continue;
                        SheetSizeOption norm = new SheetSizeOption(opt.Length, opt.Width);
                        string ck = string.Format("{0:0}x{1:0}", norm.Length, norm.Width);
                        if (seenC.Add(ck)) normCustom.Add(norm);
                    }
                    if (normCustom.Count > 0)
                    {
                        groupAllowed = normCustom.OrderBy(s => s.Area).ToList();
                    }
                }

                double grpMaxL = groupAllowed[groupAllowed.Count - 1].Length;
                double grpMaxW = groupAllowed[groupAllowed.Count - 1].Width;
                double grpUsableL = Math.Max(10, grpMaxL - 2.0 * margin);
                double grpUsableW = Math.Max(10, grpMaxW - 2.0 * margin);

                List<WorkItem> items = new List<WorkItem>();

                foreach (PartItem p in grp)
                {
                    DxfGeometry origGeom = (p.Geometry != null && p.Geometry.Width > 0 && p.Geometry.Height > 0)
                        ? p.Geometry.Clone()
                        : DxfGeometry.CreateRectangle(Math.Max(1, p.Length), Math.Max(1, p.Width));
                    origGeom.Normalize();

                    double alignAngle = FindBestAlignmentAngle(origGeom);
                    DxfGeometry baseGeom = (alignAngle > 0.01) ? origGeom.GetRotated(alignAngle) : origGeom.Clone();
                    if (baseGeom.Height > baseGeom.Width)
                    {
                        baseGeom = baseGeom.GetRotated(90.0);
                        alignAngle = (alignAngle + 90.0) % 360.0;
                    }

                    double maxDim = baseGeom.Width;
                    double minDim = baseGeom.Height;
                    bool fits = false;
                    foreach (SheetSizeOption sz in groupAllowed)
                    {
                        double ul = Math.Max(10, sz.Length - 2.0 * margin);
                        double uw = Math.Max(10, sz.Width - 2.0 * margin);
                        if ((maxDim <= ul + 0.01 && minDim <= uw + 0.01) ||
                            (minDim <= ul + 0.01 && maxDim <= uw + 0.01))
                        {
                            fits = true;
                            break;
                        }
                    }

                    if (!fits)
                    {
                        result.Warnings.Add(string.Format("Chi tiết \"{0}\" (dày {1}mm, {2:0}×{3:0}) lớn hơn tất cả khổ phôi đã chọn (tối đa {4:0}×{5:0}).",
                            p.Name, NestedSheet.FormatThickness(thickness), maxDim, minDim, grpUsableL, grpUsableW));
                    }

                    int totalQty = p.Quantity * setMult;
                    for (int q = 0; q < totalQty; q++)
                    {
                        WorkItem wi = new WorkItem();
                        wi.SourcePart = p;
                        wi.DisplayName = p.Name;
                        wi.BaseGeom = origGeom;
                        wi.AlignAngleDeg = alignAngle;
                        wi.Geom0 = baseGeom.Clone();
                        wi.Geom90 = baseGeom.GetRotated(90.0);
                        wi.W = baseGeom.Width;
                        wi.H = baseGeom.Height;
                        wi.AreaMm2 = baseGeom.NetAreaMm2 > 0 ? baseGeom.NetAreaMm2 : (wi.W * wi.H);
                        items.Add(wi);
                    }
                }

                List<SheetSizeOption> initActive = FilterActiveSizesForRemaining(groupAllowed, items, margin);
                double initUsableL = Math.Max(10, initActive[initActive.Count - 1].Length - 2.0 * margin);
                double initUsableW = Math.Max(10, initActive[initActive.Count - 1].Width - 2.0 * margin);

                // Pair tapered / non-rectangular parts head-to-tail (0° + 180°) when it saves >= 5%
                List<WorkItem> remaining = TryCreateInterlockedPairs(items, kerf, initUsableL, initUsableW, pairCache)
                    .OrderByDescending(x => x.W * x.H)
                    .ThenByDescending(x => Math.Max(x.W, x.H))
                    .ToList();

                int sheetNum = 1;
                int safety = 0;
                while (remaining.Count > 0 && safety < 5000)
                {
                    safety++;
                    List<SheetSizeOption> stepSizes = FilterActiveSizesForRemaining(groupAllowed, remaining, margin);
                    double stepUsableL = Math.Max(10, stepSizes[stepSizes.Count - 1].Length - 2.0 * margin);
                    double stepUsableW = Math.Max(10, stepSizes[stepSizes.Count - 1].Width - 2.0 * margin);

                    if (stepSizes.Count == 1)
                    {
                        SheetSizeOption only = stepSizes[0];
                        NestedSheet bestSheet = PackSingleSheetBest(remaining, only.Length, only.Width, margin, kerf, material, thickness, sheetNum);

                        if (bestSheet == null || bestSheet.PlacedParts.Count == 0)
                        {
                            WorkItem forced = remaining[0];
                            remaining.RemoveAt(0);
                            double fw = Math.Max(only.Length, Math.Ceiling(forced.W + 2.0 * margin));
                            double fh = Math.Max(only.Width, Math.Ceiling(forced.H + 2.0 * margin));
                            NestedSheet ns = new NestedSheet();
                            ns.SheetNumber = sheetNum++;
                            ns.Material = material;
                            ns.Thickness = thickness;
                            ns.SheetLength = fw;
                            ns.SheetWidth = fh;
                            ns.EdgeMargin = margin;
                            ns.Kerf = kerf;
                            AddWorkItemToSheet(forced, margin, margin, 0, ns);
                            result.Sheets.Add(ns);
                        }
                        else
                        {
                            RemovePlacedFromRemaining(remaining, bestSheet);
                            sheetNum++;
                            if (remaining.Count > 0)
                            {
                                FillPocketsAndCutouts(bestSheet, remaining, kerf, margin, baseCellSize, candAngles, bitsetCache, stepUsableL, stepUsableW, pairCache);
                            }
                            result.Sheets.Add(bestSheet);
                        }
                    }
                    else
                    {
                        // Multi-size optimization: try every active size and pick the best one
                        // 1. If any size finishes ALL remaining parts, choose the SMALLEST sheet area.
                        // 2. Otherwise choose the size with highest material utilization (placedArea / sheetArea).
                        NestedSheet bestFinishSheet = null;
                        List<WorkItem> bestFinishRem = null;
                        double bestFinishArea = double.MaxValue;

                        NestedSheet bestUtilSheet = null;
                        List<WorkItem> bestUtilRem = null;
                        double bestUtilRatio = -1.0;
                        double bestUtilPlacedArea = -1.0;

                        foreach (SheetSizeOption sz in stepSizes)
                        {
                            NestedSheet trial = PackSingleSheetBest(remaining, sz.Length, sz.Width, margin, kerf, material, thickness, sheetNum);
                            if (trial == null || trial.PlacedParts.Count == 0) continue;

                            List<WorkItem> trialRem = new List<WorkItem>(remaining);
                            RemovePlacedFromRemaining(trialRem, trial);

                            if (trialRem.Count > 0)
                            {
                                FillPocketsAndCutouts(trial, trialRem, kerf, margin, baseCellSize, candAngles, bitsetCache, stepUsableL, stepUsableW, pairCache);
                            }

                            if (trialRem.Count == 0)
                            {
                                if (sz.Area < bestFinishArea)
                                {
                                    bestFinishArea = sz.Area;
                                    bestFinishSheet = trial;
                                    bestFinishRem = trialRem;
                                }
                            }
                            else
                            {
                                double placedArea = 0;
                                foreach (PlacedPart pp in trial.PlacedParts)
                                {
                                    placedArea += (pp.Geometry != null && pp.Geometry.NetAreaMm2 > 0)
                                        ? pp.Geometry.NetAreaMm2
                                        : (pp.PlacedLength * pp.PlacedWidth);
                                }
                                double ratio = (sz.Area > 0) ? (placedArea / sz.Area) : 0;
                                if (ratio > bestUtilRatio + 0.005 ||
                                    (Math.Abs(ratio - bestUtilRatio) <= 0.005 && placedArea > bestUtilPlacedArea))
                                {
                                    bestUtilRatio = ratio;
                                    bestUtilPlacedArea = placedArea;
                                    bestUtilSheet = trial;
                                    bestUtilRem = trialRem;
                                }
                            }
                        }

                        NestedSheet chosenSheet = (bestFinishSheet != null) ? bestFinishSheet : bestUtilSheet;
                        List<WorkItem> chosenRem = (bestFinishSheet != null) ? bestFinishRem : bestUtilRem;

                        if (chosenSheet == null)
                        {
                            WorkItem forced = remaining[0];
                            remaining.RemoveAt(0);
                            double fw = Math.Max(grpMaxL, Math.Ceiling(forced.W + 2.0 * margin));
                            double fh = Math.Max(grpMaxW, Math.Ceiling(forced.H + 2.0 * margin));
                            NestedSheet ns = new NestedSheet();
                            ns.SheetNumber = sheetNum++;
                            ns.Material = material;
                            ns.Thickness = thickness;
                            ns.SheetLength = fw;
                            ns.SheetWidth = fh;
                            ns.EdgeMargin = margin;
                            ns.Kerf = kerf;
                            AddWorkItemToSheet(forced, margin, margin, 0, ns);
                            result.Sheets.Add(ns);
                        }
                        else
                        {
                            remaining = chosenRem;
                            sheetNum++;
                            result.Sheets.Add(chosenSheet);
                        }
                    }
                }
            }

            result.RebuildCounts();
            return result;
        }

        private static List<SheetSizeOption> FilterActiveSizesForRemaining(
            List<SheetSizeOption> groupAllowed, List<WorkItem> remaining, double margin)
        {
            if (groupAllowed == null || groupAllowed.Count <= 1 || remaining == null || remaining.Count == 0)
            {
                return groupAllowed;
            }

            List<SheetSizeOption> standardSizes = new List<SheetSizeOption>();
            List<SheetSizeOption> oversizedSizes = new List<SheetSizeOption>();
            foreach (SheetSizeOption sz in groupAllowed)
            {
                if (sz.Length <= 3000.1 && sz.Width <= 1500.1) standardSizes.Add(sz);
                else oversizedSizes.Add(sz);
            }

            if (standardSizes.Count == 0 || oversizedSizes.Count == 0)
            {
                return groupAllowed;
            }

            bool needOversized = false;
            for (int i = 0; i < remaining.Count; i++)
            {
                WorkItem wi = remaining[i];
                double pw = (wi.Geom0 != null) ? wi.Geom0.Width : wi.W;
                double ph = (wi.Geom0 != null) ? wi.Geom0.Height : wi.H;

                bool fitsStandard = false;
                for (int s = 0; s < standardSizes.Count; s++)
                {
                    double ul = Math.Max(10, standardSizes[s].Length - 2.0 * margin);
                    double uw = Math.Max(10, standardSizes[s].Width - 2.0 * margin);
                    if ((pw <= ul + 0.01 && ph <= uw + 0.01) || (ph <= ul + 0.01 && pw <= uw + 0.01))
                    {
                        fitsStandard = true;
                        break;
                    }
                }
                if (!fitsStandard)
                {
                    needOversized = true;
                    break;
                }
            }

            return needOversized ? groupAllowed : standardSizes;
        }

        private static void FillPocketsAndCutouts(
            NestedSheet sheet,
            List<WorkItem> remaining,
            double kerf,
            double margin,
            double cellSize,
            List<double> candAngles,
            Dictionary<string, PartBitset> bitsetCache,
            double maxUsableL,
            double maxUsableW,
            Dictionary<string, PairCacheEntry> pairCache)
        {
            if (remaining.Count == 0) return;

            TrueShapeGrid grid = new TrueShapeGrid(sheet.SheetLength, sheet.SheetWidth, cellSize);
            foreach (PlacedPart existing in sheet.PlacedParts)
            {
                grid.MarkPlacedPart(existing, kerf);
            }

            int minGx = Math.Max(0, (int)Math.Ceiling(margin / cellSize));
            int maxGx = Math.Min(grid.GridW - 1, (int)Math.Floor((sheet.SheetLength - margin) / cellSize));
            int minGy = Math.Max(0, (int)Math.Ceiling(margin / cellSize));
            int maxGy = Math.Min(grid.GridH - 1, (int)Math.Floor((sheet.SheetWidth - margin) / cellSize));
            if (maxGx <= minGx || maxGy <= minGy) return;

            // Unpair any remaining pairs into singles so single small parts can slip into pockets/holes
            List<WorkItem> singles = new List<WorkItem>();
            foreach (WorkItem wi in remaining)
            {
                if (wi.IsPair)
                {
                    WorkItem a = new WorkItem();
                    a.SourcePart = wi.SourcePart;
                    a.DisplayName = wi.DisplayName;
                    a.BaseGeom = wi.BaseGeom;
                    a.AlignAngleDeg = wi.AlignAngleDeg;
                    a.Geom0 = wi.Geom0;
                    a.Geom90 = wi.Geom90;
                    a.W = wi.Geom0.Width;
                    a.H = wi.Geom0.Height;
                    a.AreaMm2 = wi.AreaMm2;
                    singles.Add(a);
                    singles.Add(wi.SecondItem);
                }
                else
                {
                    singles.Add(wi);
                }
            }
            singles = singles.OrderByDescending(x => x.AreaMm2).ToList();

            int stride = (sheet.PlacedParts.Count > 80 && singles.Count > 40 && candAngles.Count > 24) ? 2 : 1;
            double freeArea = Math.Max(0, (sheet.SheetLength - 2.0 * margin) * (sheet.SheetWidth - 2.0 * margin));
            foreach (PlacedPart existing in sheet.PlacedParts)
            {
                double ea = (existing.Geometry != null && existing.Geometry.NetAreaMm2 > 0)
                    ? existing.Geometry.NetAreaMm2
                    : (existing.PlacedLength * existing.PlacedWidth);
                freeArea -= ea;
            }
            if (freeArea < 0) freeArea = 0;

            HashSet<string> failedPartKeys = new HashSet<string>();
            HashSet<string> failedAngleKeys = new HashSet<string>();
            Dictionary<string, int> resumeRowByAngleKey = new Dictionary<string, int>();
            List<WorkItem> stillRemaining = new List<WorkItem>();

            for (int i = 0; i < singles.Count; i++)
            {
                WorkItem wi = singles[i];
                string partKey = (wi.DisplayName ?? "") + "|" + Math.Round(wi.BaseGeom.Width, 1) + "x" + Math.Round(wi.BaseGeom.Height, 1);
                if (wi.AreaMm2 > freeArea + 1.0 || failedPartKeys.Contains(partKey))
                {
                    stillRemaining.Add(wi);
                    continue;
                }

                bool placed = false;

                for (int ai = 0; ai < candAngles.Count; ai++)
                {
                    double relDeg = candAngles[ai];
                    double absDeg = (wi.AlignAngleDeg + relDeg) % 360.0;
                    string key = partKey + "|" + absDeg.ToString("0.##");
                    if (failedAngleKeys.Contains(key))
                    {
                        continue;
                    }

                    PartBitset pb;
                    if (!bitsetCache.TryGetValue(key, out pb))
                    {
                        DxfGeometry rotGeom = wi.BaseGeom.GetRotated(absDeg);
                        pb = BuildPartBitset(rotGeom, absDeg, cellSize);
                        bitsetCache[key] = pb;
                    }

                    if (pb.Geom.Width > sheet.SheetLength - 2.0 * margin + 0.1 ||
                        pb.Geom.Height > sheet.SheetWidth - 2.0 * margin + 0.1)
                    {
                        failedAngleKeys.Add(key);
                        continue;
                    }

                    int startGy = minGy;
                    int prevRow;
                    if (resumeRowByAngleKey.TryGetValue(key, out prevRow) && prevRow > startGy)
                    {
                        startGy = prevRow;
                    }

                    int fitGx, fitGy;
                    if (!grid.TryFindFit(pb, minGx, maxGx, startGy, maxGy, stride, out fitGx, out fitGy))
                    {
                        failedAngleKeys.Add(key);
                        continue;
                    }

                    resumeRowByAngleKey[key] = fitGy;
                    double px = Math.Max(margin, Math.Round(fitGx * cellSize, 2));
                    double py = Math.Max(margin, Math.Round(fitGy * cellSize, 2));
                    if (px + pb.Geom.Width > sheet.SheetLength - margin + 0.5 ||
                        py + pb.Geom.Height > sheet.SheetWidth - margin + 0.5)
                    {
                        continue;
                    }

                    PlacedPart pp = new PlacedPart();
                    pp.Part = wi.SourcePart;
                    pp.DisplayName = wi.DisplayName;
                    pp.X = px;
                    pp.Y = py;
                    pp.RotationDeg = Math.Round(absDeg, 2);
                    pp.BaseGeometry = wi.BaseGeom;
                    pp.Geometry = pb.Geom.Clone();
                    pp.PlacedLength = pb.Geom.Width;
                    pp.PlacedWidth = pb.Geom.Height;

                    // Final exact geometric safety check against all parts on this sheet
                    bool collides = false;
                    for (int e = 0; e < sheet.PlacedParts.Count; e++)
                    {
                        if (PreviewCanvas.PartsActuallyOverlap(pp, sheet.PlacedParts[e]))
                        {
                            collides = true;
                            break;
                        }
                    }

                    if (!collides)
                    {
                        sheet.PlacedParts.Add(pp);
                        grid.MarkPlacedPart(pp, kerf);
                        freeArea = Math.Max(0, freeArea - wi.AreaMm2);
                        placed = true;
                        break;
                    }
                }

                if (!placed)
                {
                    failedPartKeys.Add(partKey);
                    stillRemaining.Add(wi);
                }
            }

            remaining.Clear();
            List<WorkItem> repaired = TryCreateInterlockedPairs(stillRemaining, kerf, maxUsableL, maxUsableW, pairCache)
                .OrderByDescending(x => x.W * x.H)
                .ThenByDescending(x => Math.Max(x.W, x.H))
                .ToList();
            remaining.AddRange(repaired);
        }

        private static NestedSheet PackSingleSheetBest(
            List<WorkItem> remaining,
            double sheetL,
            double sheetW,
            double margin,
            double kerf,
            string material,
            double thickness,
            int sheetNumber)
        {
            Heuristic[] heuristics = new Heuristic[]
            {
                Heuristic.BestShortSideFit,
                Heuristic.BestAreaFit,
                Heuristic.BottomLeft
            };

            bool hasMultipleSizes = false;
            int totalRemainingParts = 0;
            if (remaining.Count > 0)
            {
                double firstW = remaining[0].W;
                double firstH = remaining[0].H;
                for (int i = 0; i < remaining.Count; i++)
                {
                    WorkItem wi = remaining[i];
                    totalRemainingParts += wi.IsPair ? 2 : 1;
                    if (!hasMultipleSizes && (Math.Abs(wi.W - firstW) > 0.5 || Math.Abs(wi.H - firstH) > 0.5))
                    {
                        hasMultipleSizes = true;
                    }
                }
            }

            List<List<WorkItem>> orders = new List<List<WorkItem>>(hasMultipleSizes ? 4 : 1);
            orders.Add(remaining);
            if (hasMultipleSizes)
            {
                orders.Add(remaining.OrderByDescending(x => Math.Max(x.W, x.H)).ThenByDescending(x => x.W * x.H).ToList());
                orders.Add(remaining.OrderByDescending(x => x.W + x.H).ThenByDescending(x => x.W * x.H).ToList());
                orders.Add(remaining.OrderByDescending(x => Math.Min(x.W, x.H)).ThenByDescending(x => x.W * x.H).ToList());
            }

            NestedSheet best = null;
            int bestCount = -1;
            double bestArea = -1;

            foreach (List<WorkItem> ordered in orders)
            {
                foreach (Heuristic h in heuristics)
                {
                    NestedSheet candidate = new NestedSheet();
                    candidate.SheetNumber = sheetNumber;
                    candidate.Material = material ?? "";
                    candidate.Thickness = thickness;
                    candidate.SheetLength = sheetL;
                    candidate.SheetWidth = sheetW;
                    candidate.EdgeMargin = margin;
                    candidate.Kerf = kerf;

                    MaxRectsBin bin = new MaxRectsBin(sheetL, sheetW, margin, kerf);
                    double area = 0;

                    for (int i = 0; i < ordered.Count; i++)
                    {
                        WorkItem wi = ordered[i];
                        double px, py;
                        int rot;
                        if (bin.TryPlace(wi.W, wi.H, h, out px, out py, out rot))
                        {
                            AddWorkItemToSheet(wi, px, py, rot, candidate);
                            area += wi.IsPair ? (wi.AreaMm2 * 2.0) : wi.AreaMm2;
                        }
                    }

                    if (candidate.PlacedParts.Count > 0 &&
                        (area > bestArea + 1e-4 || (Math.Abs(area - bestArea) <= 1e-4 && candidate.PlacedParts.Count > bestCount)))
                    {
                        bestArea = area;
                        bestCount = candidate.PlacedParts.Count;
                        best = candidate;
                        if (bestCount >= totalRemainingParts)
                        {
                            return best;
                        }
                    }
                }
            }

            return best;
        }

        private static void AddWorkItemToSheet(WorkItem wi, double px, double py, int rot, NestedSheet sheet)
        {
            if (!wi.IsPair)
            {
                DxfGeometry g = (rot == 90) ? wi.Geom90 : wi.Geom0;
                sheet.PlacedParts.Add(CreatePlacedPart(wi, px, py, (wi.AlignAngleDeg + rot) % 360.0, g));
            }
            else if (rot == 0)
            {
                sheet.PlacedParts.Add(CreatePlacedPart(wi, px + wi.FirstOffsetX, py + wi.FirstOffsetY, wi.AlignAngleDeg % 360.0, wi.Geom0));
                sheet.PlacedParts.Add(CreatePlacedPart(wi.SecondItem, px + wi.SecondOffsetX, py + wi.SecondOffsetY, (wi.SecondItem.AlignAngleDeg + 180.0) % 360.0, wi.SecondGeom180));
            }
            else
            {
                DxfGeometry g1 = wi.Geom0.GetRotated(90.0);
                DxfGeometry g2 = wi.SecondGeom180.GetRotated(90.0);
                double pairH = wi.H;
                double p1x = pairH - (wi.FirstOffsetY + wi.Geom0.Height);
                double p1y = wi.FirstOffsetX;
                double p2x = pairH - (wi.SecondOffsetY + wi.SecondGeom180.Height);
                double p2y = wi.SecondOffsetX;
                sheet.PlacedParts.Add(CreatePlacedPart(wi, px + p1x, py + p1y, (wi.AlignAngleDeg + 90.0) % 360.0, g1));
                sheet.PlacedParts.Add(CreatePlacedPart(wi.SecondItem, px + p2x, py + p2y, (wi.SecondItem.AlignAngleDeg + 270.0) % 360.0, g2));
            }
        }

        private static PlacedPart CreatePlacedPart(WorkItem wi, double x, double y, double rotDeg, DxfGeometry g)
        {
            PlacedPart pp = new PlacedPart();
            pp.Part = wi.SourcePart;
            pp.DisplayName = wi.DisplayName;
            pp.X = Math.Round(x, 3);
            pp.Y = Math.Round(y, 3);
            pp.RotationDeg = Math.Round(rotDeg, 2);
            pp.BaseGeometry = wi.BaseGeom;
            pp.Geometry = g.Clone();
            pp.PlacedLength = g.Width;
            pp.PlacedWidth = g.Height;
            return pp;
        }

        private static void RemovePlacedFromRemaining(List<WorkItem> remaining, NestedSheet sheet)
        {
            foreach (PlacedPart pp in sheet.PlacedParts)
            {
                bool removed = false;
                for (int i = 0; i < remaining.Count; i++)
                {
                    WorkItem wi = remaining[i];
                    if (!wi.IsPair && object.ReferenceEquals(wi.SourcePart, pp.Part) && wi.DisplayName == pp.DisplayName)
                    {
                        remaining.RemoveAt(i);
                        removed = true;
                        break;
                    }
                }
                if (removed) continue;

                for (int i = 0; i < remaining.Count; i++)
                {
                    WorkItem wi = remaining[i];
                    if (wi.IsPair && object.ReferenceEquals(wi.SourcePart, pp.Part) && wi.DisplayName == pp.DisplayName)
                    {
                        remaining[i] = wi.SecondItem;
                        break;
                    }
                }
            }
        }

        private static List<WorkItem> TryCreateInterlockedPairs(
            List<WorkItem> items,
            double gap,
            double maxUsableL,
            double maxUsableW,
            Dictionary<string, PairCacheEntry> pairCache)
        {
            List<WorkItem> output = new List<WorkItem>();
            bool[] used = new bool[items.Count];

            for (int i = 0; i < items.Count; i++)
            {
                if (used[i]) continue;
                WorkItem a = items[i];
                double bboxArea = a.W * a.H;
                double fillRatio = (bboxArea > 0) ? (a.AreaMm2 / bboxArea) : 1.0;

                if (fillRatio < 0.94 && a.Geom0.OuterPolygon != null && a.Geom0.OuterPolygon.Count >= 3)
                {
                    int twinIdx = -1;
                    for (int j = i + 1; j < items.Count; j++)
                    {
                        if (!used[j] && items[j].DisplayName == a.DisplayName && object.ReferenceEquals(items[j].SourcePart, a.SourcePart))
                        {
                            twinIdx = j;
                            break;
                        }
                    }

                    if (twinIdx >= 0)
                    {
                        string cacheKey = (a.DisplayName ?? "") + "|" + Math.Round(a.W, 2) + "x" + Math.Round(a.H, 2) + "|" + Math.Round(a.AreaMm2, 1);
                        PairCacheEntry entry;
                        if (!pairCache.TryGetValue(cacheKey, out entry))
                        {
                            entry = new PairCacheEntry();
                            DxfGeometry g180 = a.Geom0.GetRotated(180.0);
                            double fOx, fOy, sOx, sOy, pw, ph;
                            if (FindBestPairOffset(a.Geom0, g180, gap, out fOx, out fOy, out sOx, out sOy, out pw, out ph) &&
                                pw * ph <= 2.0 * a.W * a.H * 0.95)
                            {
                                entry.Found = true;
                                entry.Geom180 = g180;
                                entry.FirstOffsetX = fOx;
                                entry.FirstOffsetY = fOy;
                                entry.SecondOffsetX = sOx;
                                entry.SecondOffsetY = sOy;
                                entry.PairW = pw;
                                entry.PairH = ph;
                            }
                            pairCache[cacheKey] = entry;
                        }

                        if (entry.Found)
                        {
                            bool fitsSheet = (entry.PairW <= maxUsableL + 0.01 && entry.PairH <= maxUsableW + 0.01) ||
                                             (entry.PairH <= maxUsableL + 0.01 && entry.PairW <= maxUsableW + 0.01);
                            if (fitsSheet)
                            {
                                WorkItem b = items[twinIdx];
                                used[i] = true;
                                used[twinIdx] = true;
                                WorkItem pair = new WorkItem();
                                pair.SourcePart = a.SourcePart;
                                pair.DisplayName = a.DisplayName;
                                pair.BaseGeom = a.BaseGeom;
                                pair.AlignAngleDeg = a.AlignAngleDeg;
                                pair.Geom0 = a.Geom0;
                                pair.Geom90 = a.Geom90;
                                pair.W = entry.PairW;
                                pair.H = entry.PairH;
                                pair.AreaMm2 = a.AreaMm2;
                                pair.IsPair = true;
                                pair.SecondItem = b;
                                pair.SecondGeom180 = entry.Geom180;
                                pair.FirstOffsetX = entry.FirstOffsetX;
                                pair.FirstOffsetY = entry.FirstOffsetY;
                                pair.SecondOffsetX = entry.SecondOffsetX;
                                pair.SecondOffsetY = entry.SecondOffsetY;
                                output.Add(pair);
                                continue;
                            }
                        }
                    }
                }

                used[i] = true;
                output.Add(a);
            }

            return output;
        }

        private static bool FindBestPairOffset(DxfGeometry g0, DxfGeometry g180, double gap,
            out double bestFirstOx, out double bestFirstOy,
            out double bestSecondOx, out double bestSecondOy,
            out double bestPairW, out double bestPairH)
        {
            bestFirstOx = 0.0;
            bestFirstOy = 0.0;
            bestSecondOx = g0.Width + gap;
            bestSecondOy = 0.0;
            bestPairW = g0.Width + gap + g180.Width;
            bestPairH = Math.Max(g0.Height, g180.Height);
            double horizArea = bestPairW * bestPairH;
            double vertArea = Math.Max(g0.Width, g180.Width) * (g0.Height + gap + g180.Height);
            double bestArea = Math.Min(horizArea, vertArea);
            bool improved = false;
            int winAxis = 0; // 1 = horizontal (+X/-X), 2 = vertical (+Y/-Y)
            int winDir = 1;
            double winPerp = 0.0;

            List<Point2D> polyA = g0.OuterPolygon;
            List<Point2D> polyB = g180.OuterPolygon;
            List<Line2D> segsA = g0.GetAllEntitySegments();
            List<Line2D> segsB = g180.GetAllEntitySegments();
            double pad = Math.Max(gap, 0.5);

            double[] perpRatios = new double[] { -0.50, -0.40, -0.30, -0.20, -0.10, 0.0, 0.10, 0.20, 0.30, 0.40, 0.50 };

            // Search 1: Horizontal slides (+X and -X)
            for (int ri = 0; ri < perpRatios.Length; ri++)
            {
                double oy = perpRatios[ri] * g0.Height;
                for (int dir = -1; dir <= 1; dir += 2)
                {
                    double safeX = (dir > 0) ? (g0.Width + gap) : -(g180.Width + gap);
                    double bestX;
                    if (TrySlide1D(polyA, segsA, polyB, segsB, pad, true, safeX, oy, out bestX))
                    {
                        if (EvaluatePairCandidate(g0, g180, bestX, oy, ref bestArea,
                            ref bestFirstOx, ref bestFirstOy, ref bestSecondOx, ref bestSecondOy,
                            ref bestPairW, ref bestPairH))
                        {
                            improved = true;
                            winAxis = 1;
                            winDir = dir;
                            winPerp = oy;
                        }
                    }
                }
            }

            // Search 2: Vertical slides (+Y and -Y)
            for (int ri = 0; ri < perpRatios.Length; ri++)
            {
                double ox = perpRatios[ri] * g0.Width;
                for (int dir = -1; dir <= 1; dir += 2)
                {
                    double safeY = (dir > 0) ? (g0.Height + gap) : -(g180.Height + gap);
                    double bestY;
                    if (TrySlide1D(polyA, segsA, polyB, segsB, pad, false, safeY, ox, out bestY))
                    {
                        if (EvaluatePairCandidate(g0, g180, ox, bestY, ref bestArea,
                            ref bestFirstOx, ref bestFirstOy, ref bestSecondOx, ref bestSecondOy,
                            ref bestPairW, ref bestPairH))
                        {
                            improved = true;
                            winAxis = 2;
                            winDir = dir;
                            winPerp = ox;
                        }
                    }
                }
            }

            // Local refinement around the winning perpendicular offset
            if (improved && winAxis != 0)
            {
                double perpSpan = (winAxis == 1) ? g0.Height : g0.Width;
                for (int k = -2; k <= 2; k++)
                {
                    if (k == 0) continue;
                    double perp = winPerp + k * 0.03 * perpSpan;
                    if (winAxis == 1)
                    {
                        double safeX = (winDir > 0) ? (g0.Width + gap) : -(g180.Width + gap);
                        double bestX;
                        if (TrySlide1D(polyA, segsA, polyB, segsB, pad, true, safeX, perp, out bestX))
                        {
                            EvaluatePairCandidate(g0, g180, bestX, perp, ref bestArea,
                                ref bestFirstOx, ref bestFirstOy, ref bestSecondOx, ref bestSecondOy,
                                ref bestPairW, ref bestPairH);
                        }
                    }
                    else
                    {
                        double safeY = (winDir > 0) ? (g0.Height + gap) : -(g180.Height + gap);
                        double bestY;
                        if (TrySlide1D(polyA, segsA, polyB, segsB, pad, false, safeY, perp, out bestY))
                        {
                            EvaluatePairCandidate(g0, g180, perp, bestY, ref bestArea,
                                ref bestFirstOx, ref bestFirstOy, ref bestSecondOx, ref bestSecondOy,
                                ref bestPairW, ref bestPairH);
                        }
                    }
                }
            }

            return improved;
        }

        private static bool TrySlide1D(
            List<Point2D> polyA, List<Line2D> segsA,
            List<Point2D> polyB, List<Line2D> segsB,
            double pad, bool horizontal, double safeCoord, double fixedCoord, out double resultCoord)
        {
            double startX = horizontal ? 0.0 : fixedCoord;
            double startY = horizontal ? fixedCoord : 0.0;
            if (!GeometriesCollide(polyA, segsA, polyB, segsB, startX, startY, pad))
            {
                resultCoord = 0.0;
                return true;
            }

            double farX = horizontal ? safeCoord : fixedCoord;
            double farY = horizontal ? fixedCoord : safeCoord;
            if (GeometriesCollide(polyA, segsA, polyB, segsB, farX, farY, pad))
            {
                resultCoord = safeCoord;
                return false;
            }

            double unsafeC = 0.0;
            double safeC = safeCoord;
            for (int iter = 0; iter < 14; iter++)
            {
                double mid = (unsafeC + safeC) * 0.5;
                double mx = horizontal ? mid : fixedCoord;
                double my = horizontal ? fixedCoord : mid;
                if (GeometriesCollide(polyA, segsA, polyB, segsB, mx, my, pad)) unsafeC = mid;
                else safeC = mid;
            }

            resultCoord = safeC;
            return true;
        }

        private static bool EvaluatePairCandidate(
            DxfGeometry g0, DxfGeometry g180, double ox, double oy, ref double bestArea,
            ref double bestFirstOx, ref double bestFirstOy,
            ref double bestSecondOx, ref double bestSecondOy,
            ref double bestPairW, ref double bestPairH)
        {
            double minX = Math.Min(0.0, ox);
            double minY = Math.Min(0.0, oy);
            double maxX = Math.Max(g0.Width, ox + g180.Width);
            double maxY = Math.Max(g0.Height, oy + g180.Height);
            double pw = maxX - minX;
            double ph = maxY - minY;
            if (pw * ph < bestArea - 1.0)
            {
                bestArea = pw * ph;
                bestFirstOx = -minX;
                bestFirstOy = -minY;
                bestSecondOx = ox - minX;
                bestSecondOy = oy - minY;
                bestPairW = pw;
                bestPairH = ph;
                return true;
            }
            return false;
        }

        private static bool GeometriesCollide(
            List<Point2D> polyA, List<Line2D> segsA,
            List<Point2D> polyB, List<Line2D> segsB,
            double ox, double oy, double minDist)
        {
            if (PolygonsCollide(polyA, polyB, ox, oy, minDist)) return true;

            double minDistSq = minDist * minDist;
            for (int i = 0; i < segsA.Count; i++)
            {
                Point2D a1 = segsA[i].Start;
                Point2D a2 = segsA[i].End;
                double aMinX = Math.Min(a1.X, a2.X) - minDist;
                double aMaxX = Math.Max(a1.X, a2.X) + minDist;
                double aMinY = Math.Min(a1.Y, a2.Y) - minDist;
                double aMaxY = Math.Max(a1.Y, a2.Y) + minDist;

                for (int j = 0; j < segsB.Count; j++)
                {
                    Point2D b1 = new Point2D(segsB[j].Start.X + ox, segsB[j].Start.Y + oy);
                    Point2D b2 = new Point2D(segsB[j].End.X + ox, segsB[j].End.Y + oy);
                    if (Math.Max(b1.X, b2.X) < aMinX || Math.Min(b1.X, b2.X) > aMaxX ||
                        Math.Max(b1.Y, b2.Y) < aMinY || Math.Min(b1.Y, b2.Y) > aMaxY)
                    {
                        continue;
                    }
                    if (SegmentsIntersect(a1, a2, b1, b2)) return true;
                    if (SegmentToSegmentDistSq(a1, a2, b1, b2) < minDistSq) return true;
                }
            }
            return false;
        }

        private static bool PolygonsCollide(List<Point2D> polyA, List<Point2D> polyB, double ox, double oy, double minDist)
        {
            List<Point2D> shiftedB = new List<Point2D>(polyB.Count);
            for (int i = 0; i < polyB.Count; i++)
            {
                shiftedB.Add(new Point2D(polyB[i].X + ox, polyB[i].Y + oy));
            }
            foreach (Point2D p in shiftedB) { if (PointInPolygon(p, polyA)) return true; }
            foreach (Point2D p in polyA) { if (PointInPolygon(p, shiftedB)) return true; }

            double minDistSq = minDist * minDist;
            for (int i = 0; i < polyA.Count; i++)
            {
                Point2D a1 = polyA[i];
                Point2D a2 = polyA[(i + 1) % polyA.Count];
                for (int j = 0; j < shiftedB.Count; j++)
                {
                    Point2D b1 = shiftedB[j];
                    Point2D b2 = shiftedB[(j + 1) % shiftedB.Count];
                    if (SegmentsIntersect(a1, a2, b1, b2)) return true;
                    if (SegmentToSegmentDistSq(a1, a2, b1, b2) < minDistSq) return true;
                }
            }
            return false;
        }

        private static bool PointInPolygon(Point2D p, List<Point2D> poly)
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

        private static bool SegmentsIntersect(Point2D a1, Point2D a2, Point2D b1, Point2D b2)
        {
            double d1 = Direction(b1, b2, a1);
            double d2 = Direction(b1, b2, a2);
            double d3 = Direction(a1, a2, b1);
            double d4 = Direction(a1, a2, b2);
            return (((d1 > 0 && d2 < 0) || (d1 < 0 && d2 > 0)) &&
                    ((d3 > 0 && d4 < 0) || (d3 < 0 && d4 > 0)));
        }

        private static double Direction(Point2D a, Point2D b, Point2D c)
        {
            return (c.X - a.X) * (b.Y - a.Y) - (b.X - a.X) * (c.Y - a.Y);
        }

        private static double SegmentToSegmentDistSq(Point2D a1, Point2D a2, Point2D b1, Point2D b2)
        {
            double d1 = PointToSegmentDistSq(a1, b1, b2);
            double d2 = PointToSegmentDistSq(a2, b1, b2);
            double d3 = PointToSegmentDistSq(b1, a1, a2);
            double d4 = PointToSegmentDistSq(b2, a1, a2);
            return Math.Min(Math.Min(d1, d2), Math.Min(d3, d4));
        }

        private static double PointToSegmentDistSq(Point2D p, Point2D a, Point2D b)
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
    }
}
