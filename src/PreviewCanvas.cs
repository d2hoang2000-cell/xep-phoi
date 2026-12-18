using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace XepPhoi
{
    public class PreviewCanvas : UserControl
    {
        private NestingResult _result;
        private List<Point2D> _sheetOrigins;
        private string _thicknessFilter;
        private double _zoom = 0.1;
        private double _panX = 40;
        private double _panY = 40;

        private bool _isPanning;
        private Point _lastMouse;

        private NestedSheet _selectedSheet;
        private List<PlacedPart> _selectedParts;
        private bool _isDraggingPart;
        private Point2D _dragStartLocal;
        private List<Point2D> _dragInitialPositions;
        private bool _isBoxSelecting;
        private Point _boxStartScreen;
        private Point _boxCurrentScreen;
        private bool _mouseDownOnUnselected;
        private PlacedPart _pressedUnselectedPart;
        private NestedSheet _pressedUnselectedSheet;

        private bool _isMeasureMode;
        private int _measureStep;
        private Point2D _measureP1;
        private Point2D _measureP2;
        private bool _hasMeasureHoverSnap;
        private Point2D _measureHoverWorld;

        private bool _hasSnapX;
        private double _snapGuideX;
        private bool _hasSnapY;
        private double _snapGuideY;

        private class RowBadge
        {
            public RectangleF Bounds;
            public string Line1;
            public string Line2;
            public string Line3;
        }

        private bool _isPartGalleryMode;
        private List<PartItem> _galleryParts;
        private List<PartItem> _orderedGalleryParts;
        private List<RectangleF> _galleryCardBounds;
        private List<RowBadge> _galleryGroupBadges;
        private List<RowBadge> _sheetRowBadges;
        private PartItem _highlightedPart;

        public bool IsPartGalleryMode
        {
            get { return this._isPartGalleryMode; }
        }

        public event EventHandler SelectedPartChanged;
        public event EventHandler BeforeTransform;
        public event EventHandler PartsDeleted;
        public event EventHandler MeasureModeChanged;
        private bool _dragTransformNotified;

        public bool IsMeasureMode
        {
            get { return this._isMeasureMode; }
        }

        public void SetMeasureMode(bool enabled)
        {
            if (this._isPartGalleryMode) enabled = false;
            this._isMeasureMode = enabled;
            this._measureStep = 0;
            this._hasMeasureHoverSnap = false;
            this._isBoxSelecting = false;
            this._isDraggingPart = false;
            this._mouseDownOnUnselected = false;
            this.Cursor = enabled ? Cursors.Cross : Cursors.Default;
            if (this.MeasureModeChanged != null) this.MeasureModeChanged(this, EventArgs.Empty);
            this.Invalidate();
        }

        public void ToggleMeasureMode()
        {
            SetMeasureMode(!this._isMeasureMode);
        }

        public bool HasSelectedPart
        {
            get { return this._selectedParts != null && this._selectedParts.Count > 0; }
        }

        public int SelectedCount
        {
            get { return (this._selectedParts != null) ? this._selectedParts.Count : 0; }
        }

        public double SelectedPartAngle
        {
            get { return (this._selectedParts != null && this._selectedParts.Count > 0) ? this._selectedParts[0].RotationDeg : 0.0; }
        }

        private Dictionary<string, Color> _partColorMap;

        private static readonly Color[] PartPalette = new Color[]
        {
            Color.FromArgb(72, 214, 128),  // mint green
            Color.FromArgb(88, 178, 255),  // sky blue
            Color.FromArgb(255, 168, 86),  // soft orange
            Color.FromArgb(196, 142, 255), // lavender
            Color.FromArgb(76, 224, 214),  // cyan/teal
            Color.FromArgb(255, 132, 176), // rose pink
            Color.FromArgb(182, 224, 88),  // lime
            Color.FromArgb(255, 206, 98),  // warm amber
            Color.FromArgb(130, 164, 255), // periwinkle
            Color.FromArgb(255, 148, 118), // coral
            Color.FromArgb(118, 232, 182), // seafoam
            Color.FromArgb(218, 162, 235)  // orchid
        };

        public PreviewCanvas()
        {
            this.DoubleBuffered = true;
            this.BackColor = Color.FromArgb(24, 28, 34);
            this.TabStop = true;
            this._sheetOrigins = new List<Point2D>();
            this._selectedParts = new List<PlacedPart>();
            this._dragInitialPositions = new List<Point2D>();
            this._galleryParts = new List<PartItem>();
            this._orderedGalleryParts = new List<PartItem>();
            this._galleryCardBounds = new List<RectangleF>();
            this._galleryGroupBadges = new List<RowBadge>();
            this._sheetRowBadges = new List<RowBadge>();
            this._thicknessFilter = "Tất cả";
            this._partColorMap = new Dictionary<string, Color>(StringComparer.OrdinalIgnoreCase);
        }

        public void SetData(NestingResult result, string thicknessFilter)
        {
            this._isPartGalleryMode = false;
            this._result = result;
            this._thicknessFilter = string.IsNullOrEmpty(thicknessFilter) ? "Tất cả" : thicknessFilter;
            this._selectedParts.Clear();
            this._selectedSheet = null;
            this._isBoxSelecting = false;
            this._mouseDownOnUnselected = false;
            this._isDraggingPart = false;
            this._hasSnapX = false;
            this._hasSnapY = false;
            this._measureStep = 0;
            this._hasMeasureHoverSnap = false;
            BuildPartColorMap();
            ComputeLayoutOrigins();
            ZoomToFit();
        }

        public void SetPartsPreview(List<PartItem> parts, PartItem highlighted, bool resetZoom)
        {
            this._isPartGalleryMode = true;
            this._galleryParts = (parts != null) ? new List<PartItem>(parts) : new List<PartItem>();
            this._highlightedPart = highlighted;
            this._selectedParts.Clear();
            this._selectedSheet = null;
            this._isBoxSelecting = false;
            this._mouseDownOnUnselected = false;
            this._isDraggingPart = false;
            this._hasSnapX = false;
            this._hasSnapY = false;
            if (this._isMeasureMode) SetMeasureMode(false);

            this._partColorMap.Clear();
            int idx = 0;
            foreach (PartItem p in this._galleryParts)
            {
                string key = p.Name ?? "";
                if (!this._partColorMap.ContainsKey(key))
                {
                    this._partColorMap[key] = PartPalette[idx % PartPalette.Length];
                    idx++;
                }
            }

            ComputeGalleryLayout();
            if (resetZoom) ZoomToFit();
            else this.Invalidate();
        }

        private void ComputeGalleryLayout()
        {
            this._galleryCardBounds.Clear();
            this._galleryGroupBadges.Clear();
            this._orderedGalleryParts.Clear();
            if (this._galleryParts == null || this._galleryParts.Count == 0) return;

            float cardW = 300f;
            float cardH = 220f;
            float gapX = 34f;
            float gapY = 74f;
            float groupGapY = 96f;
            float badgeW = 190f;
            float badgeGap = 32f;
            int maxCols = 5;

            Dictionary<string, List<PartItem>> grouped = new Dictionary<string, List<PartItem>>();
            List<string> sortedKeys = new List<string>();
            foreach (PartItem p in this._galleryParts)
            {
                string matKey = (p.Material ?? "").Trim().ToUpperInvariant();
                string gKey = matKey + "|" + Math.Round(p.Thickness, 2).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
                List<PartItem> list;
                if (!grouped.TryGetValue(gKey, out list))
                {
                    list = new List<PartItem>();
                    grouped[gKey] = list;
                    sortedKeys.Add(gKey);
                }
                list.Add(p);
            }
            sortedKeys.Sort(delegate(string a, string b)
            {
                PartItem pa = grouped[a][0];
                PartItem pb = grouped[b][0];
                int c = string.Compare((pa.Material ?? "").Trim(), (pb.Material ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
                if (c != 0) return c;
                return Math.Round(pa.Thickness, 2).CompareTo(Math.Round(pb.Thickness, 2));
            });

            float curY = 0f;
            foreach (string gKey in sortedKeys)
            {
                List<PartItem> grp = grouped[gKey];
                PartItem first = grp[0];
                int totalQty = 0;
                foreach (PartItem p in grp) totalQty += p.Quantity;

                int rows = (int)Math.Ceiling((double)grp.Count / maxCols);
                float grpStartY = curY;

                for (int i = 0; i < grp.Count; i++)
                {
                    int col = i % maxCols;
                    int row = i / maxCols;
                    float cx = col * (cardW + gapX);
                    float cy = grpStartY + row * (cardH + gapY);
                    this._orderedGalleryParts.Add(grp[i]);
                    this._galleryCardBounds.Add(new RectangleF(cx, cy, cardW, cardH));
                }

                float grpHeight = rows * cardH + Math.Max(0, rows - 1) * gapY;
                RowBadge badge = new RowBadge();
                badge.Bounds = new RectangleF(-badgeW - badgeGap, grpStartY, badgeW, grpHeight);
                badge.Line1 = NestedSheet.FormatGroupLabel(first.Material, first.Thickness);
                badge.Line2 = grp.Count.ToString() + " mã";
                badge.Line3 = totalQty.ToString() + " chi tiết";
                this._galleryGroupBadges.Add(badge);

                curY = grpStartY + grpHeight + groupGapY;
            }
        }

        private void BuildPartColorMap()
        {
            this._partColorMap.Clear();
            if (this._result == null || this._result.Sheets == null) return;
            int idx = 0;
            foreach (NestedSheet s in this._result.Sheets)
            {
                foreach (PlacedPart pp in s.PlacedParts)
                {
                    string key = pp.DisplayName ?? "";
                    if (!this._partColorMap.ContainsKey(key))
                    {
                        this._partColorMap[key] = PartPalette[idx % PartPalette.Length];
                        idx++;
                    }
                }
            }
        }

        private Color GetPartColor(string displayName)
        {
            Color c;
            if (this._partColorMap.TryGetValue(displayName ?? "", out c)) return c;
            return PartPalette[0];
        }

        public static void ComputeSnappedPosition(
            NestedSheet sheet,
            PlacedPart moving,
            double rawX,
            double rawY,
            double snapThresholdMm,
            bool disableSnap,
            out double outX,
            out double outY,
            out bool snappedX,
            out double guideX,
            out bool snappedY,
            out double guideY)
        {
            outX = rawX;
            outY = rawY;
            snappedX = false;
            snappedY = false;
            guideX = 0;
            guideY = 0;

            if (disableSnap || sheet == null || moving == null) return;

            double kerf = Math.Max(0, sheet.Kerf);
            double margin = Math.Max(0, sheet.EdgeMargin);

            double bestDx = snapThresholdMm + 1e-6;
            double bestDy = snapThresholdMm + 1e-6;

            // Sheet margin X candidates
            double xLeftMargin = margin;
            double xRightMargin = sheet.SheetLength - margin - moving.PlacedLength;
            TrySnapAxis(rawX, xLeftMargin, xLeftMargin, ref bestDx, ref outX, ref snappedX, ref guideX);
            TrySnapAxis(rawX, xRightMargin, sheet.SheetLength - margin, ref bestDx, ref outX, ref snappedX, ref guideX);

            // Sheet margin Y candidates
            double yBottomMargin = margin;
            double yTopMargin = sheet.SheetWidth - margin - moving.PlacedWidth;
            TrySnapAxis(rawY, yBottomMargin, yBottomMargin, ref bestDy, ref outY, ref snappedY, ref guideY);
            TrySnapAxis(rawY, yTopMargin, sheet.SheetWidth - margin, ref bestDy, ref outY, ref snappedY, ref guideY);

            // Adjacent part candidates (exact kerf spacing + edge alignment)
            foreach (PlacedPart other in sheet.PlacedParts)
            {
                if (object.ReferenceEquals(other, moving)) continue;

                // X snap relative to other
                TrySnapAxis(rawX, other.X + other.PlacedLength + kerf, other.X + other.PlacedLength + kerf, ref bestDx, ref outX, ref snappedX, ref guideX);
                TrySnapAxis(rawX, other.X - kerf - moving.PlacedLength, other.X - kerf, ref bestDx, ref outX, ref snappedX, ref guideX);
                TrySnapAxis(rawX, other.X, other.X, ref bestDx, ref outX, ref snappedX, ref guideX);
                TrySnapAxis(rawX, other.X + other.PlacedLength - moving.PlacedLength, other.X + other.PlacedLength, ref bestDx, ref outX, ref snappedX, ref guideX);

                // Y snap relative to other
                TrySnapAxis(rawY, other.Y + other.PlacedWidth + kerf, other.Y + other.PlacedWidth + kerf, ref bestDy, ref outY, ref snappedY, ref guideY);
                TrySnapAxis(rawY, other.Y - kerf - moving.PlacedWidth, other.Y - kerf, ref bestDy, ref outY, ref snappedY, ref guideY);
                TrySnapAxis(rawY, other.Y, other.Y, ref bestDy, ref outY, ref snappedY, ref guideY);
                TrySnapAxis(rawY, other.Y + other.PlacedWidth - moving.PlacedWidth, other.Y + other.PlacedWidth, ref bestDy, ref outY, ref snappedY, ref guideY);
            }
        }

        private static void TrySnapAxis(double raw, double candidate, double guidePos,
            ref double bestDiff, ref double outVal, ref bool snapped, ref double guideVal)
        {
            double d = Math.Abs(raw - candidate);
            if (d <= bestDiff)
            {
                bestDiff = d;
                outVal = candidate;
                snapped = true;
                guideVal = guidePos;
            }
        }

        private static void ComputeGroupSnappedDelta(
            NestedSheet sheet,
            List<PlacedPart> movingParts,
            List<Point2D> initPositions,
            double rawDx,
            double rawDy,
            double snapThresholdMm,
            bool disableSnap,
            out double outDx,
            out double outDy,
            out bool snappedX,
            out double guideX,
            out bool snappedY,
            out double guideY)
        {
            outDx = rawDx;
            outDy = rawDy;
            snappedX = false;
            snappedY = false;
            guideX = 0;
            guideY = 0;

            if (sheet == null || movingParts == null || movingParts.Count == 0 || initPositions == null || initPositions.Count != movingParts.Count)
            {
                return;
            }

            if (movingParts.Count == 1)
            {
                double outX, outY;
                ComputeSnappedPosition(sheet, movingParts[0], initPositions[0].X + rawDx, initPositions[0].Y + rawDy,
                    snapThresholdMm, disableSnap, out outX, out outY, out snappedX, out guideX, out snappedY, out guideY);
                outDx = outX - initPositions[0].X;
                outDy = outY - initPositions[0].Y;
                return;
            }

            if (disableSnap) return;

            double gMinX = double.MaxValue, gMinY = double.MaxValue;
            double gMaxX = double.MinValue, gMaxY = double.MinValue;
            for (int i = 0; i < movingParts.Count; i++)
            {
                double ix = initPositions[i].X;
                double iy = initPositions[i].Y;
                if (ix < gMinX) gMinX = ix;
                if (iy < gMinY) gMinY = iy;
                if (ix + movingParts[i].PlacedLength > gMaxX) gMaxX = ix + movingParts[i].PlacedLength;
                if (iy + movingParts[i].PlacedWidth > gMaxY) gMaxY = iy + movingParts[i].PlacedWidth;
            }

            double gW = gMaxX - gMinX;
            double gH = gMaxY - gMinY;
            double rawMinX = gMinX + rawDx;
            double rawMinY = gMinY + rawDy;
            double outMinX = rawMinX;
            double outMinY = rawMinY;

            double kerf = Math.Max(0, sheet.Kerf);
            double margin = Math.Max(0, sheet.EdgeMargin);
            double bestDx = snapThresholdMm + 1e-6;
            double bestDy = snapThresholdMm + 1e-6;

            TrySnapAxis(rawMinX, margin, margin, ref bestDx, ref outMinX, ref snappedX, ref guideX);
            TrySnapAxis(rawMinX, sheet.SheetLength - margin - gW, sheet.SheetLength - margin, ref bestDx, ref outMinX, ref snappedX, ref guideX);
            TrySnapAxis(rawMinY, margin, margin, ref bestDy, ref outMinY, ref snappedY, ref guideY);
            TrySnapAxis(rawMinY, sheet.SheetWidth - margin - gH, sheet.SheetWidth - margin, ref bestDy, ref outMinY, ref snappedY, ref guideY);

            foreach (PlacedPart other in sheet.PlacedParts)
            {
                if (movingParts.Contains(other)) continue;

                TrySnapAxis(rawMinX, other.X + other.PlacedLength + kerf, other.X + other.PlacedLength + kerf, ref bestDx, ref outMinX, ref snappedX, ref guideX);
                TrySnapAxis(rawMinX, other.X - kerf - gW, other.X - kerf, ref bestDx, ref outMinX, ref snappedX, ref guideX);
                TrySnapAxis(rawMinX, other.X, other.X, ref bestDx, ref outMinX, ref snappedX, ref guideX);
                TrySnapAxis(rawMinX, other.X + other.PlacedLength - gW, other.X + other.PlacedLength, ref bestDx, ref outMinX, ref snappedX, ref guideX);

                TrySnapAxis(rawMinY, other.Y + other.PlacedWidth + kerf, other.Y + other.PlacedWidth + kerf, ref bestDy, ref outMinY, ref snappedY, ref guideY);
                TrySnapAxis(rawMinY, other.Y - kerf - gH, other.Y - kerf, ref bestDy, ref outMinY, ref snappedY, ref guideY);
                TrySnapAxis(rawMinY, other.Y, other.Y, ref bestDy, ref outMinY, ref snappedY, ref guideY);
                TrySnapAxis(rawMinY, other.Y + other.PlacedWidth - gH, other.Y + other.PlacedWidth, ref bestDy, ref outMinY, ref snappedY, ref guideY);
            }

            outDx = outMinX - gMinX;
            outDy = outMinY - gMinY;
        }

        public void SetThicknessFilter(string filter)
        {
            this._thicknessFilter = string.IsNullOrEmpty(filter) ? "Tất cả" : filter;
            this._selectedParts.Clear();
            this._selectedSheet = null;
            ComputeLayoutOrigins();
            ZoomToFit();
        }

        private List<NestedSheet> GetVisibleSheets()
        {
            List<NestedSheet> list = new List<NestedSheet>();
            if (this._result == null || this._result.Sheets == null) return list;
            foreach (NestedSheet s in this._result.Sheets)
            {
                string key = NestedSheet.FormatGroupLabel(s.Material, s.Thickness);
                if (this._thicknessFilter == "Tất cả" || key == this._thicknessFilter)
                {
                    list.Add(s);
                }
            }
            return list;
        }

        private void ComputeLayoutOrigins()
        {
            this._sheetOrigins.Clear();
            this._sheetRowBadges.Clear();
            List<NestedSheet> sheets = GetVisibleSheets();
            if (sheets.Count == 0) return;

            double rowGapY = 620.0;
            double colGapX = 360.0;
            double curX = 0;
            double curY = 0;
            double maxH = 0;
            double prevThk = double.NaN;
            string prevMat = "";
            int rowCount = 0;
            NestedSheet rowFirst = sheets[0];
            bool rowMixedSizes = false;

            Action<string, double, double, double, int, NestedSheet, bool> flushBadge = delegate(string mat, double thk, double ry, double rh, int cnt, NestedSheet first, bool mixed)
            {
                double bw = Math.Max(680.0, first.SheetLength * 0.28);
                double bgap = Math.Max(140.0, first.SheetLength * 0.06);
                RowBadge b = new RowBadge();
                b.Bounds = new RectangleF((float)(-bw - bgap), (float)ry, (float)bw, (float)Math.Max(200.0, rh));
                b.Line1 = NestedSheet.FormatGroupLabel(mat, thk);
                b.Line2 = cnt.ToString() + " tấm";
                b.Line3 = mixed
                    ? "Nhiều khổ"
                    : string.Format("{0:0}×{1:0}×{2}", first.SheetLength, first.SheetWidth, NestedSheet.FormatThickness(thk));
                this._sheetRowBadges.Add(b);
            };

            foreach (NestedSheet s in sheets)
            {
                string curMat = (s.Material ?? "").Trim();
                bool newRow = !double.IsNaN(prevThk) &&
                    (Math.Abs(s.Thickness - prevThk) > 0.05 || !string.Equals(curMat, prevMat, StringComparison.OrdinalIgnoreCase));
                if (newRow)
                {
                    flushBadge(prevMat, prevThk, curY, maxH, rowCount, rowFirst, rowMixedSizes);
                    curX = 0;
                    curY += maxH + rowGapY;
                    maxH = 0;
                    rowCount = 0;
                    rowFirst = s;
                    rowMixedSizes = false;
                }
                else if (rowCount > 0 &&
                         (Math.Abs(s.SheetLength - rowFirst.SheetLength) > 1.0 || Math.Abs(s.SheetWidth - rowFirst.SheetWidth) > 1.0))
                {
                    rowMixedSizes = true;
                }
                this._sheetOrigins.Add(new Point2D(curX, curY));
                curX += s.SheetLength + colGapX;
                if (s.SheetWidth > maxH) maxH = s.SheetWidth;
                prevThk = s.Thickness;
                prevMat = curMat;
                rowCount++;
            }

            if (rowCount > 0 && !double.IsNaN(prevThk))
            {
                flushBadge(prevMat, prevThk, curY, maxH, rowCount, rowFirst, rowMixedSizes);
            }
        }

        public void ZoomToFit()
        {
            if (this._isPartGalleryMode)
            {
                if (this._galleryCardBounds == null || this._galleryCardBounds.Count == 0 || this.Width < 20 || this.Height < 20)
                {
                    this.Invalidate();
                    return;
                }
                double gMinX = double.MaxValue, gMinY = double.MaxValue;
                double gMaxX = double.MinValue, gMaxY = double.MinValue;
                for (int i = 0; i < this._galleryCardBounds.Count; i++)
                {
                    RectangleF r = this._galleryCardBounds[i];
                    if (r.Left < gMinX) gMinX = r.Left;
                    if (r.Top - 52 < gMinY) gMinY = r.Top - 52;
                    if (r.Right > gMaxX) gMaxX = r.Right;
                    if (r.Bottom > gMaxY) gMaxY = r.Bottom;
                }
                for (int i = 0; i < this._galleryGroupBadges.Count; i++)
                {
                    RectangleF br = this._galleryGroupBadges[i].Bounds;
                    if (br.Left < gMinX) gMinX = br.Left;
                    if (br.Top < gMinY) gMinY = br.Top;
                    if (br.Right > gMaxX) gMaxX = br.Right;
                    if (br.Bottom > gMaxY) gMaxY = br.Bottom;
                }
                double gW = Math.Max(50, gMaxX - gMinX);
                double gH = Math.Max(50, gMaxY - gMinY);
                double gPad = 32;
                double gzx = (this.Width - gPad * 2) / gW;
                double gzy = (this.Height - gPad * 2) / gH;
                this._zoom = Math.Max(0.005, Math.Min(3.0, Math.Min(gzx, gzy)));
                this._panX = (this.Width - gW * this._zoom) * 0.5 - gMinX * this._zoom;
                this._panY = (this.Height - gH * this._zoom) * 0.5 - gMinY * this._zoom;
                this.Invalidate();
                return;
            }

            List<NestedSheet> sheets = GetVisibleSheets();
            if (sheets.Count == 0 || this.Width < 20 || this.Height < 20)
            {
                this.Invalidate();
                return;
            }

            double minX = double.MaxValue, minY = double.MaxValue;
            double maxX = double.MinValue, maxY = double.MinValue;
            for (int i = 0; i < sheets.Count; i++)
            {
                Point2D o = this._sheetOrigins[i];
                NestedSheet s = sheets[i];
                if (o.X < minX) minX = o.X;
                if (o.Y - 240 < minY) minY = o.Y - 240;
                if (o.X + s.SheetLength > maxX) maxX = o.X + s.SheetLength;
                if (o.Y + s.SheetWidth > maxY) maxY = o.Y + s.SheetWidth;
            }
            for (int i = 0; i < this._sheetRowBadges.Count; i++)
            {
                RectangleF br = this._sheetRowBadges[i].Bounds;
                if (br.Left < minX) minX = br.Left;
                if (br.Top < minY) minY = br.Top;
                if (br.Right > maxX) maxX = br.Right;
                if (br.Bottom > maxY) maxY = br.Bottom;
            }

            double worldW = Math.Max(100, maxX - minX);
            double worldH = Math.Max(100, maxY - minY);
            double pad = 36;
            double zx = (this.Width - pad * 2) / worldW;
            double zy = (this.Height - pad * 2) / worldH;
            this._zoom = Math.Max(0.005, Math.Min(2.0, Math.Min(zx, zy)));

            double drawW = worldW * this._zoom;
            double drawH = worldH * this._zoom;
            this._panX = (this.Width - drawW) * 0.5 - minX * this._zoom;
            this._panY = (this.Height - drawH) * 0.5 - minY * this._zoom;
            this.Invalidate();
        }

        public void RotateSelectedPart90()
        {
            RotateSelectedPartBy(90.0);
        }

        public void RotateSelectedPartBy(double deltaDeg)
        {
            if (this._selectedParts.Count == 0 || this._selectedSheet == null) return;
            if (this._selectedParts.Count == 1)
            {
                SetSelectedPartAngle(this._selectedParts[0].RotationDeg + deltaDeg);
                return;
            }

            double minX = double.MaxValue, minY = double.MaxValue;
            double maxX = double.MinValue, maxY = double.MinValue;
            for (int i = 0; i < this._selectedParts.Count; i++)
            {
                PlacedPart pp = this._selectedParts[i];
                if (pp.X < minX) minX = pp.X;
                if (pp.Y < minY) minY = pp.Y;
                if (pp.X + pp.PlacedLength > maxX) maxX = pp.X + pp.PlacedLength;
                if (pp.Y + pp.PlacedWidth > maxY) maxY = pp.Y + pp.PlacedWidth;
            }
            double gcx = (minX + maxX) * 0.5;
            double gcy = (minY + maxY) * 0.5;

            if (this.BeforeTransform != null) this.BeforeTransform(this, EventArgs.Empty);

            double rad = deltaDeg * Math.PI / 180.0;
            double cos = Math.Cos(rad);
            double sin = Math.Sin(rad);

            for (int i = 0; i < this._selectedParts.Count; i++)
            {
                PlacedPart pp = this._selectedParts[i];
                if (pp.BaseGeometry == null && pp.Geometry != null)
                {
                    pp.BaseGeometry = pp.Geometry.GetRotated(-pp.RotationDeg);
                }
                if (pp.BaseGeometry == null) continue;

                double pcx = pp.X + pp.PlacedLength * 0.5;
                double pcy = pp.Y + pp.PlacedWidth * 0.5;
                double dx = pcx - gcx;
                double dy = pcy - gcy;
                double rdx = dx * cos - dy * sin;
                double rdy = dx * sin + dy * cos;

                double norm = (((pp.RotationDeg + deltaDeg) % 360.0) + 360.0) % 360.0;
                pp.RotationDeg = Math.Round(norm, 2);
                pp.Geometry = pp.BaseGeometry.GetRotated(pp.RotationDeg);
                pp.PlacedLength = pp.Geometry.Width;
                pp.PlacedWidth = pp.Geometry.Height;
                pp.X = Math.Round((gcx + rdx) - pp.PlacedLength * 0.5, 1);
                pp.Y = Math.Round((gcy + rdy) - pp.PlacedWidth * 0.5, 1);
            }

            CheckOverlaps(this._selectedSheet);
            if (this.SelectedPartChanged != null) this.SelectedPartChanged(this, EventArgs.Empty);
            this.Invalidate();
        }

        public void SetSelectedPartAngle(double angleDeg)
        {
            if (this._selectedParts.Count == 0 || this._selectedSheet == null) return;
            if (this._selectedParts.Count > 1)
            {
                double delta = angleDeg - this._selectedParts[0].RotationDeg;
                RotateSelectedPartBy(delta);
                return;
            }

            PlacedPart pp = this._selectedParts[0];
            if (pp.BaseGeometry == null && pp.Geometry != null)
            {
                pp.BaseGeometry = pp.Geometry.GetRotated(-pp.RotationDeg);
            }
            if (pp.BaseGeometry == null) return;

            double cx = pp.X + pp.PlacedLength * 0.5;
            double cy = pp.Y + pp.PlacedWidth * 0.5;

            if (this.BeforeTransform != null) this.BeforeTransform(this, EventArgs.Empty);

            double norm = ((angleDeg % 360.0) + 360.0) % 360.0;
            pp.RotationDeg = Math.Round(norm, 2);
            pp.Geometry = pp.BaseGeometry.GetRotated(pp.RotationDeg);
            pp.PlacedLength = pp.Geometry.Width;
            pp.PlacedWidth = pp.Geometry.Height;
            pp.X = Math.Round(cx - pp.PlacedLength * 0.5, 1);
            pp.Y = Math.Round(cy - pp.PlacedWidth * 0.5, 1);

            CheckOverlaps(this._selectedSheet);
            if (this.SelectedPartChanged != null) this.SelectedPartChanged(this, EventArgs.Empty);
            this.Invalidate();
        }

        public void DeleteSelectedParts()
        {
            if (this._selectedParts.Count == 0 || this._selectedSheet == null) return;
            if (this.BeforeTransform != null) this.BeforeTransform(this, EventArgs.Empty);

            NestedSheet sheet = this._selectedSheet;
            foreach (PlacedPart pp in this._selectedParts)
            {
                sheet.PlacedParts.Remove(pp);
            }
            this._selectedParts.Clear();
            this._selectedSheet = null;
            CheckOverlaps(sheet);
            if (this.SelectedPartChanged != null) this.SelectedPartChanged(this, EventArgs.Empty);
            if (this.PartsDeleted != null) this.PartsDeleted(this, EventArgs.Empty);
            this.Invalidate();
        }

        public void ClearSelection()
        {
            this._selectedParts.Clear();
            this._selectedSheet = null;
            this._isBoxSelecting = false;
            this._isDraggingPart = false;
            this._mouseDownOnUnselected = false;
            this._pressedUnselectedPart = null;
            this._pressedUnselectedSheet = null;
            if (this.SelectedPartChanged != null) this.SelectedPartChanged(this, EventArgs.Empty);
            this.Invalidate();
        }

        private PointF WorldToScreen(double wx, double wy)
        {
            return new PointF((float)(wx * this._zoom + this._panX), (float)(wy * this._zoom + this._panY));
        }

        private Point2D ScreenToWorld(int sx, int sy)
        {
            return new Point2D((sx - this._panX) / this._zoom, (sy - this._panY) / this._zoom);
        }

        public void RefreshAfterStateRestore()
        {
            this._selectedParts.Clear();
            this._selectedSheet = null;
            this._isBoxSelecting = false;
            this._isDraggingPart = false;
            this._mouseDownOnUnselected = false;
            if (this._result != null && this._result.Sheets != null)
            {
                foreach (NestedSheet s in this._result.Sheets)
                {
                    CheckOverlaps(s);
                }
            }
            if (this.SelectedPartChanged != null) this.SelectedPartChanged(this, EventArgs.Empty);
            this.Invalidate();
        }

        private void CheckOverlaps(NestedSheet sheet)
        {
            for (int i = 0; i < sheet.PlacedParts.Count; i++)
            {
                sheet.PlacedParts[i].HasOverlap = false;
            }
            for (int i = 0; i < sheet.PlacedParts.Count; i++)
            {
                PlacedPart a = sheet.PlacedParts[i];
                if (a.X < -0.5 || a.Y < -0.5 ||
                    a.X + a.PlacedLength > sheet.SheetLength + 0.5 ||
                    a.Y + a.PlacedWidth > sheet.SheetWidth + 0.5)
                {
                    a.HasOverlap = true;
                }
                for (int j = i + 1; j < sheet.PlacedParts.Count; j++)
                {
                    PlacedPart b = sheet.PlacedParts[j];
                    if (PartsActuallyOverlap(a, b))
                    {
                        a.HasOverlap = true;
                        b.HasOverlap = true;
                    }
                }
            }
        }

        public static bool PartsActuallyOverlap(PlacedPart a, PlacedPart b)
        {
            if (a == null || b == null) return false;
            bool overlapX = a.X < b.X + b.PlacedLength - 0.5 && a.X + a.PlacedLength > b.X + 0.5;
            bool overlapY = a.Y < b.Y + b.PlacedWidth - 0.5 && a.Y + a.PlacedWidth > b.Y + 0.5;
            if (!(overlapX && overlapY)) return false;

            // If both parts have valid outer polygons, run exact 2D polygon + entity-segment overlap test
            if (a.Geometry != null && a.Geometry.OuterPolygon != null && a.Geometry.OuterPolygon.Count >= 3 &&
                b.Geometry != null && b.Geometry.OuterPolygon != null && b.Geometry.OuterPolygon.Count >= 3)
            {
                if (IsPartInsideAnyCutout(b, a) || IsPartInsideAnyCutout(a, b))
                {
                    return false;
                }
                if (PolygonsOverlap(a.Geometry.OuterPolygon, a.X, a.Y, b.Geometry.OuterPolygon, b.X, b.Y))
                {
                    return true;
                }
                return EntitySegmentsCollide(a, b);
            }

            return true;
        }

        private static bool EntitySegmentsCollide(PlacedPart a, PlacedPart b)
        {
            if (a.Geometry == null || b.Geometry == null) return false;
            List<Line2D> segsA = a.Geometry.GetAllEntitySegments();
            List<Line2D> segsB = b.Geometry.GetAllEntitySegments();
            if (segsA.Count == 0 || segsB.Count == 0) return false;

            double minClear = 0.4;
            double minClearSq = minClear * minClear;
            for (int i = 0; i < segsA.Count; i++)
            {
                Point2D a1 = new Point2D(segsA[i].Start.X + a.X, segsA[i].Start.Y + a.Y);
                Point2D a2 = new Point2D(segsA[i].End.X + a.X, segsA[i].End.Y + a.Y);
                double aMinX = Math.Min(a1.X, a2.X) - minClear;
                double aMaxX = Math.Max(a1.X, a2.X) + minClear;
                double aMinY = Math.Min(a1.Y, a2.Y) - minClear;
                double aMaxY = Math.Max(a1.Y, a2.Y) + minClear;

                for (int j = 0; j < segsB.Count; j++)
                {
                    Point2D b1 = new Point2D(segsB[j].Start.X + b.X, segsB[j].Start.Y + b.Y);
                    Point2D b2 = new Point2D(segsB[j].End.X + b.X, segsB[j].End.Y + b.Y);
                    if (Math.Max(b1.X, b2.X) < aMinX || Math.Min(b1.X, b2.X) > aMaxX ||
                        Math.Max(b1.Y, b2.Y) < aMinY || Math.Min(b1.Y, b2.Y) > aMaxY)
                    {
                        continue;
                    }
                    if (SegmentsProperlyIntersect(a1, a2, b1, b2)) return true;
                    if (PointToSegDistSq(a1, b1, b2) < minClearSq ||
                        PointToSegDistSq(a2, b1, b2) < minClearSq ||
                        PointToSegDistSq(b1, a1, a2) < minClearSq ||
                        PointToSegDistSq(b2, a1, a2) < minClearSq)
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private static bool IsPartInsideAnyCutout(PlacedPart inner, PlacedPart host)
        {
            if (host.Geometry == null || host.Geometry.InnerCutouts == null || host.Geometry.InnerCutouts.Count == 0)
            {
                return false;
            }
            List<Point2D> inPoly = inner.Geometry.OuterPolygon;
            if (inPoly == null || inPoly.Count < 3) return false;

            List<Point2D> inWorld = new List<Point2D>(inPoly.Count);
            for (int i = 0; i < inPoly.Count; i++)
            {
                inWorld.Add(new Point2D(inPoly[i].X + inner.X, inPoly[i].Y + inner.Y));
            }

            foreach (List<Point2D> cutoutLocal in host.Geometry.InnerCutouts)
            {
                if (cutoutLocal == null || cutoutLocal.Count < 3) continue;
                List<Point2D> cutWorld = new List<Point2D>(cutoutLocal.Count);
                for (int i = 0; i < cutoutLocal.Count; i++)
                {
                    cutWorld.Add(new Point2D(cutoutLocal[i].X + host.X, cutoutLocal[i].Y + host.Y));
                }

                bool allInside = true;
                for (int i = 0; i < inWorld.Count; i++)
                {
                    if (!IsPointStrictlyInside(inWorld[i], cutWorld, 0.2))
                    {
                        allInside = false;
                        break;
                    }
                }
                if (!allInside) continue;

                bool edgeCross = false;
                for (int i = 0; i < inWorld.Count && !edgeCross; i++)
                {
                    Point2D a1 = inWorld[i];
                    Point2D a2 = inWorld[(i + 1) % inWorld.Count];
                    for (int j = 0; j < cutWorld.Count; j++)
                    {
                        if (SegmentsProperlyIntersect(a1, a2, cutWorld[j], cutWorld[(j + 1) % cutWorld.Count]))
                        {
                            edgeCross = true;
                            break;
                        }
                    }
                }
                if (!edgeCross) return true;
            }
            return false;
        }

        private static bool PolygonsOverlap(List<Point2D> polyA, double ax, double ay, List<Point2D> polyB, double bx, double by)
        {
            List<Point2D> a = new List<Point2D>(polyA.Count);
            double acx = 0, acy = 0;
            for (int i = 0; i < polyA.Count; i++)
            {
                Point2D p = new Point2D(polyA[i].X + ax, polyA[i].Y + ay);
                a.Add(p);
                acx += p.X;
                acy += p.Y;
            }
            acx /= a.Count;
            acy /= a.Count;

            List<Point2D> b = new List<Point2D>(polyB.Count);
            double bcx = 0, bcy = 0;
            for (int i = 0; i < polyB.Count; i++)
            {
                Point2D p = new Point2D(polyB[i].X + bx, polyB[i].Y + by);
                b.Add(p);
                bcx += p.X;
                bcy += p.Y;
            }
            bcx /= b.Count;
            bcy /= b.Count;

            // 1. Strict edge-edge intersection
            for (int i = 0; i < a.Count; i++)
            {
                Point2D a1 = a[i];
                Point2D a2 = a[(i + 1) % a.Count];
                for (int j = 0; j < b.Count; j++)
                {
                    Point2D b1 = b[j];
                    Point2D b2 = b[(j + 1) % b.Count];
                    if (SegmentsProperlyIntersect(a1, a2, b1, b2)) return true;
                }
            }

            // 2. Any vertex strictly inside the other polygon (> 0.3 mm from boundary)
            double minClear = 0.3;
            for (int i = 0; i < a.Count; i++)
            {
                if (IsPointStrictlyInside(a[i], b, minClear)) return true;
            }
            for (int j = 0; j < b.Count; j++)
            {
                if (IsPointStrictlyInside(b[j], a, minClear)) return true;
            }

            // 3. Centroid containment (only if centroid is actually inside its own polygon — concave shapes!)
            Point2D ac = new Point2D(acx, acy);
            Point2D bc = new Point2D(bcx, bcy);
            if (IsPointStrictlyInside(ac, a, minClear) && IsPointStrictlyInside(ac, b, minClear)) return true;
            if (IsPointStrictlyInside(bc, b, minClear) && IsPointStrictlyInside(bc, a, minClear)) return true;

            return false;
        }

        private static bool SegmentsProperlyIntersect(Point2D a1, Point2D a2, Point2D b1, Point2D b2)
        {
            double eps = 1e-5;
            double d1 = Cross(b1, b2, a1);
            double d2 = Cross(b1, b2, a2);
            double d3 = Cross(a1, a2, b1);
            double d4 = Cross(a1, a2, b2);
            return ((d1 > eps && d2 < -eps) || (d1 < -eps && d2 > eps)) &&
                   ((d3 > eps && d4 < -eps) || (d3 < -eps && d4 > eps));
        }

        private static double Cross(Point2D o, Point2D a, Point2D b)
        {
            return (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);
        }

        private static bool IsPointStrictlyInside(Point2D p, List<Point2D> poly, double minBorderDist)
        {
            if (!PointInPoly(p, poly)) return false;
            double minSq = minBorderDist * minBorderDist;
            for (int i = 0; i < poly.Count; i++)
            {
                if (PointToSegDistSq(p, poly[i], poly[(i + 1) % poly.Count]) <= minSq)
                {
                    return false;
                }
            }
            return true;
        }

        private static bool PointInPoly(Point2D p, List<Point2D> poly)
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

        private static double PointToSegDistSq(Point2D p, Point2D a, Point2D b)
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

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            if (this._isPartGalleryMode)
            {
                PaintGallery(g);
                return;
            }

            List<NestedSheet> sheets = GetVisibleSheets();
            if (sheets.Count == 0)
            {
                using (Font f = new Font("Segoe UI", 12, FontStyle.Regular))
                using (Brush b = new SolidBrush(Color.FromArgb(165, 178, 195)))
                using (StringFormat sf = new StringFormat())
                {
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    g.DrawString("Kéo thả file DXF / DWG vào đây hoặc bấm \"Chọn DXF/DWG\" / \"+ Nhập tay\"\nrồi nhấn \"XẾP PHÔI & ĐẾM TẤM\".",
                        f, b, new RectangleF(0, 0, this.Width, this.Height), sf);
                }
                return;
            }

            using (Pen sheetPen = new Pen(Color.FromArgb(240, 82, 82), 2f))
            using (Pen marginPen = new Pen(Color.FromArgb(120, 128, 140), 1f))
            using (Pen partPen = new Pen(Color.FromArgb(65, 225, 118), 1.4f))
            using (Pen selectedPen = new Pen(Color.FromArgb(255, 220, 55), 2.4f))
            using (Pen overlapPen = new Pen(Color.FromArgb(255, 65, 65), 2.3f))
            using (Pen holePen = new Pen(Color.FromArgb(255, 215, 65), 1f))
            using (Brush bgSheet = new SolidBrush(Color.FromArgb(34, 40, 48)))
            using (Brush partFill = new SolidBrush(Color.FromArgb(46, 65, 225, 118)))
            using (Brush selFill = new SolidBrush(Color.FromArgb(72, 255, 220, 55)))
            using (Brush ovFill = new SolidBrush(Color.FromArgb(88, 255, 65, 65)))
            using (Font headerFont = new Font("Segoe UI", 9.5f, FontStyle.Bold))
            using (Font partFont = new Font("Segoe UI", 7.8f, FontStyle.Bold))
            using (Font dimFont = new Font("Segoe UI", 7f, FontStyle.Regular))
            using (Brush whiteBrush = new SolidBrush(Color.FromArgb(240, 245, 250)))
            using (Brush yellowBrush = new SolidBrush(Color.FromArgb(255, 222, 92)))
            using (Brush subBrush = new SolidBrush(Color.FromArgb(200, 218, 205)))
            {
                marginPen.DashStyle = DashStyle.Dash;

                // Draw left-side thickness row badges
                DrawRowBadges(g, this._sheetRowBadges);

                using (StringFormat hdrSf = new StringFormat(StringFormatFlags.NoWrap))
                using (StringFormat partSf = new StringFormat())
                {
                hdrSf.Trimming = StringTrimming.EllipsisCharacter;
                hdrSf.LineAlignment = StringAlignment.Far;
                partSf.Alignment = StringAlignment.Center;
                partSf.LineAlignment = StringAlignment.Center;

                // Pass 1: Draw all sheet backgrounds, headers, borders, and margins first
                for (int i = 0; i < sheets.Count; i++)
                {
                    NestedSheet s = sheets[i];
                    Point2D o = this._sheetOrigins[i];

                    PointF pTL = WorldToScreen(o.X, o.Y);
                    float sw = (float)(s.SheetLength * this._zoom);
                    float sh = (float)(s.SheetWidth * this._zoom);

                    // Clipped compact header that never overlaps adjacent sheets
                    string hdrText;
                    if (sw >= 220f)
                    {
                        hdrText = string.Format("TẤM #{0} — {1:0}×{2:0}×{3} ({4} ct)",
                            s.SheetNumber, s.SheetLength, s.SheetWidth, NestedSheet.FormatThickness(s.Thickness), s.PlacedParts.Count);
                    }
                    else if (sw >= 85f)
                    {
                        hdrText = string.Format("#{0} ({1} ct)", s.SheetNumber, s.PlacedParts.Count);
                    }
                    else
                    {
                        hdrText = string.Format("#{0}", s.SheetNumber);
                    }
                    RectangleF hdrRect = new RectangleF(pTL.X, pTL.Y - 22f, Math.Max(26f, sw), 20f);
                    g.DrawString(hdrText, headerFont, yellowBrush, hdrRect, hdrSf);

                    g.FillRectangle(bgSheet, pTL.X, pTL.Y, sw, sh);
                    g.DrawRectangle(sheetPen, pTL.X, pTL.Y, sw, sh);

                    if (s.EdgeMargin > 0.1)
                    {
                        float m = (float)(s.EdgeMargin * this._zoom);
                        if (sw > m * 2 && sh > m * 2)
                        {
                            g.DrawRectangle(marginPen, pTL.X + m, pTL.Y + m, sw - m * 2, sh - m * 2);
                        }
                    }
                }

                // Pass 2: Draw unselected parts across all sheets, then selected/dragged parts on top
                for (int drawSelected = 0; drawSelected < 2; drawSelected++)
                {
                    bool wantSelected = (drawSelected == 1);
                    for (int i = 0; i < sheets.Count; i++)
                    {
                        NestedSheet s = sheets[i];
                        Point2D o = this._sheetOrigins[i];

                        foreach (PlacedPart pp in s.PlacedParts)
                        {
                            bool isSel = this._selectedParts.Contains(pp);
                            if (isSel != wantSelected) continue;

                            double worldBaseX = o.X + pp.X;
                            double worldBaseY = o.Y + (s.SheetWidth - pp.Y - pp.PlacedWidth);

                            Color baseColor = GetPartColor(pp.DisplayName);
                        Brush fBrush = pp.HasOverlap
                            ? ovFill
                            : (isSel ? selFill : new SolidBrush(Color.FromArgb(54, baseColor)));
                        Pen oPen = pp.HasOverlap
                            ? overlapPen
                            : (isSel ? selectedPen : new Pen(baseColor, 1.5f));
                        bool disposeDynamic = (!pp.HasOverlap && !isSel);

                        DxfGeometry pg = pp.Geometry;
                        // 1. Draw translucent fill for outer body (or bounding rectangle fallback)
                        if (pg != null && pg.OuterPolygon != null && pg.OuterPolygon.Count >= 3)
                        {
                            PointF[] polyPts = new PointF[pg.OuterPolygon.Count];
                            for (int k = 0; k < pg.OuterPolygon.Count; k++)
                            {
                                Point2D lp = pg.OuterPolygon[k];
                                polyPts[k] = WorldToScreen(worldBaseX + lp.X, o.Y + (s.SheetWidth - (pp.Y + lp.Y)));
                            }
                            g.FillPolygon(fBrush, polyPts);
                        }
                        else
                        {
                            PointF rp = WorldToScreen(worldBaseX, worldBaseY);
                            float pw = (float)(pp.PlacedLength * this._zoom);
                            float ph = (float)(pp.PlacedWidth * this._zoom);
                            g.FillRectangle(fBrush, rp.X, rp.Y, pw, ph);
                        }

                        // 2. Draw all actual DXF geometry entities (Polylines, Lines, Arcs, Circles)
                        bool drewEntity = false;
                        if (pg != null)
                        {
                            if (pg.Polylines != null && pg.Polylines.Count > 0)
                            {
                                foreach (Polyline2D pl in pg.Polylines)
                                {
                                    if (pl.Points == null || pl.Points.Count < 2) continue;
                                    PointF[] pts = new PointF[pl.Points.Count];
                                    for (int k = 0; k < pl.Points.Count; k++)
                                    {
                                        Point2D lp = pl.Points[k];
                                        pts[k] = WorldToScreen(worldBaseX + lp.X, o.Y + (s.SheetWidth - (pp.Y + lp.Y)));
                                    }
                                    if (pl.IsClosed && pts.Length >= 3)
                                    {
                                        g.DrawPolygon(oPen, pts);
                                    }
                                    else
                                    {
                                        g.DrawLines(oPen, pts);
                                    }
                                    drewEntity = true;
                                }
                            }

                            if (pg.Lines != null && pg.Lines.Count > 0)
                            {
                                foreach (Line2D l in pg.Lines)
                                {
                                    PointF p1 = WorldToScreen(worldBaseX + l.Start.X, o.Y + (s.SheetWidth - (pp.Y + l.Start.Y)));
                                    PointF p2 = WorldToScreen(worldBaseX + l.End.X, o.Y + (s.SheetWidth - (pp.Y + l.End.Y)));
                                    g.DrawLine(oPen, p1, p2);
                                    drewEntity = true;
                                }
                            }

                            if (pg.Arcs != null && pg.Arcs.Count > 0)
                            {
                                foreach (Arc2D a in pg.Arcs)
                                {
                                    List<Point2D> arcPts = a.ToPoints(12);
                                    if (arcPts.Count < 2) continue;
                                    PointF[] pts = new PointF[arcPts.Count];
                                    for (int k = 0; k < arcPts.Count; k++)
                                    {
                                        Point2D lp = arcPts[k];
                                        pts[k] = WorldToScreen(worldBaseX + lp.X, o.Y + (s.SheetWidth - (pp.Y + lp.Y)));
                                    }
                                    g.DrawLines(oPen, pts);
                                    drewEntity = true;
                                }
                            }

                            if (pg.Circles != null && pg.Circles.Count > 0)
                            {
                                foreach (Circle2D c in pg.Circles)
                                {
                                    bool isHole = false;
                                    if (pg.Holes != null)
                                    {
                                        for (int hIdx = 0; hIdx < pg.Holes.Count; hIdx++)
                                        {
                                            Circle2D h = pg.Holes[hIdx];
                                            if (Math.Abs(h.Center.X - c.Center.X) < 0.1 &&
                                                Math.Abs(h.Center.Y - c.Center.Y) < 0.1 &&
                                                Math.Abs(h.Radius - c.Radius) < 0.1)
                                            {
                                                isHole = true;
                                                break;
                                            }
                                        }
                                    }
                                    float hr = (float)(c.Radius * this._zoom);
                                    if (hr >= 0.8f)
                                    {
                                        PointF hc = WorldToScreen(worldBaseX + c.Center.X, o.Y + (s.SheetWidth - (pp.Y + c.Center.Y)));
                                        g.DrawEllipse(isHole ? holePen : oPen, hc.X - hr, hc.Y - hr, hr * 2, hr * 2);
                                    }
                                    drewEntity = true;
                                }
                            }
                        }

                        if (!drewEntity)
                        {
                            if (pg != null && pg.OuterPolygon != null && pg.OuterPolygon.Count >= 3)
                            {
                                PointF[] polyPts = new PointF[pg.OuterPolygon.Count];
                                for (int k = 0; k < pg.OuterPolygon.Count; k++)
                                {
                                    Point2D lp = pg.OuterPolygon[k];
                                    polyPts[k] = WorldToScreen(worldBaseX + lp.X, o.Y + (s.SheetWidth - (pp.Y + lp.Y)));
                                }
                                g.DrawPolygon(oPen, polyPts);
                            }
                            else
                            {
                                PointF rp = WorldToScreen(worldBaseX, worldBaseY);
                                float pw = (float)(pp.PlacedLength * this._zoom);
                                float ph = (float)(pp.PlacedWidth * this._zoom);
                                g.DrawRectangle(oPen, rp.X, rp.Y, pw, ph);
                            }
                        }

                        if (disposeDynamic)
                        {
                            fBrush.Dispose();
                            oPen.Dispose();
                        }

                        float boxW = (float)(pp.PlacedLength * this._zoom);
                        float boxH = (float)(pp.PlacedWidth * this._zoom);
                        if (boxW > 32 && boxH > 16)
                        {
                            PointF rp = WorldToScreen(worldBaseX, worldBaseY);
                            if (boxW > 64 && boxH > 34)
                            {
                                string label = string.Format("{0}\n{1:0}×{2:0}", pp.DisplayName, pp.PlacedLength, pp.PlacedWidth);
                                g.DrawString(label, dimFont, whiteBrush, new RectangleF(rp.X, rp.Y, boxW, boxH), partSf);
                            }
                            else
                            {
                                g.DrawString(pp.DisplayName, partFont, whiteBrush, new RectangleF(rp.X, rp.Y, boxW, boxH), partSf);
                            }
                        }
                    }
                }
                }
                }

                // Draw cyan dashed snap guide lines while dragging on the active sheet
                if (this._isDraggingPart && this._selectedSheet != null && (this._hasSnapX || this._hasSnapY))
                {
                    int selSheetIdx = sheets.IndexOf(this._selectedSheet);
                    if (selSheetIdx >= 0 && selSheetIdx < this._sheetOrigins.Count)
                    {
                        NestedSheet s = this._selectedSheet;
                        Point2D o = this._sheetOrigins[selSheetIdx];
                        using (Pen snapPen = new Pen(Color.FromArgb(200, 0, 235, 255), 1.2f))
                        {
                            snapPen.DashStyle = DashStyle.Dash;
                            if (this._hasSnapX)
                            {
                                PointF sx1 = WorldToScreen(o.X + this._snapGuideX, o.Y);
                                PointF sx2 = WorldToScreen(o.X + this._snapGuideX, o.Y + s.SheetWidth);
                                g.DrawLine(snapPen, sx1, sx2);
                            }
                            if (this._hasSnapY)
                            {
                                double wy = o.Y + (s.SheetWidth - this._snapGuideY);
                                PointF sy1 = WorldToScreen(o.X, wy);
                                PointF sy2 = WorldToScreen(o.X + s.SheetLength, wy);
                                g.DrawLine(snapPen, sy1, sy2);
                            }
                        }
                    }
                }

                // Draw AutoCAD-style selection box (Window blue L->R, Crossing dashed green R->L)
                if (this._isBoxSelecting)
                {
                    int rx = Math.Min(this._boxStartScreen.X, this._boxCurrentScreen.X);
                    int ry = Math.Min(this._boxStartScreen.Y, this._boxCurrentScreen.Y);
                    int rw = Math.Abs(this._boxCurrentScreen.X - this._boxStartScreen.X);
                    int rh = Math.Abs(this._boxCurrentScreen.Y - this._boxStartScreen.Y);
                    if (rw >= 3 || rh >= 3)
                    {
                        bool isCrossing = (this._boxCurrentScreen.X < this._boxStartScreen.X);
                        Color fillCol = isCrossing ? Color.FromArgb(42, 50, 220, 100) : Color.FromArgb(42, 60, 150, 255);
                        Color borderCol = isCrossing ? Color.FromArgb(225, 70, 240, 120) : Color.FromArgb(225, 90, 175, 255);
                        using (Brush boxFill = new SolidBrush(fillCol))
                        using (Pen boxPen = new Pen(borderCol, 1.5f))
                        {
                            if (isCrossing) boxPen.DashStyle = DashStyle.Dash;
                            g.FillRectangle(boxFill, rx, ry, rw, rh);
                            g.DrawRectangle(boxPen, rx, ry, rw, rh);
                        }
                    }
                }

                // Draw CAD distance measurement overlay
                if (this._isMeasureMode)
                {
                    if (this._hasMeasureHoverSnap)
                    {
                        PointF hs = WorldToScreen(this._measureHoverWorld.X, this._measureHoverWorld.Y);
                        using (Pen snapBoxPen = new Pen(Color.FromArgb(255, 0, 235, 255), 1.8f))
                        {
                            g.DrawRectangle(snapBoxPen, hs.X - 4.5f, hs.Y - 4.5f, 9f, 9f);
                        }
                    }

                    if (this._measureStep == 1 || this._measureStep == 2)
                    {
                        PointF s1 = WorldToScreen(this._measureP1.X, this._measureP1.Y);
                        PointF s2 = WorldToScreen(this._measureP2.X, this._measureP2.Y);
                        double dxMm = Math.Abs(this._measureP2.X - this._measureP1.X);
                        double dyMm = Math.Abs(this._measureP2.Y - this._measureP1.Y);
                        double distMm = Math.Sqrt(dxMm * dxMm + dyMm * dyMm);

                        if (dxMm > 0.5 && dyMm > 0.5)
                        {
                            using (Pen legPen = new Pen(Color.FromArgb(150, 255, 210, 90), 1.2f))
                            {
                                legPen.DashStyle = DashStyle.Dash;
                                PointF corner = new PointF(s2.X, s1.Y);
                                g.DrawLine(legPen, s1, corner);
                                g.DrawLine(legPen, corner, s2);
                            }
                        }

                        using (Pen measPen = new Pen(Color.FromArgb(255, 255, 90, 50), 2.0f))
                        using (Brush ptBrush = new SolidBrush(Color.FromArgb(255, 255, 224, 90)))
                        {
                            g.DrawLine(measPen, s1, s2);
                            g.FillEllipse(ptBrush, s1.X - 3.5f, s1.Y - 3.5f, 7f, 7f);
                            g.FillEllipse(ptBrush, s2.X - 3.5f, s2.Y - 3.5f, 7f, 7f);

                            float ldx = s2.X - s1.X;
                            float ldy = s2.Y - s1.Y;
                            float llen = (float)Math.Sqrt(ldx * ldx + ldy * ldy);
                            if (llen > 4f)
                            {
                                float nx = -ldy / llen * 6f;
                                float ny = ldx / llen * 6f;
                                g.DrawLine(measPen, s1.X - nx, s1.Y - ny, s1.X + nx, s1.Y + ny);
                                g.DrawLine(measPen, s2.X - nx, s2.Y - ny, s2.X + nx, s2.Y + ny);
                            }
                        }

                        string measLabel = (dxMm < 0.2 || dyMm < 0.2)
                            ? string.Format("{0:0.#} mm", distMm)
                            : string.Format("{0:0.#} mm  (ΔX: {1:0.#} • ΔY: {2:0.#})", distMm, dxMm, dyMm);

                        using (Font measFont = new Font("Segoe UI", 9.5f, FontStyle.Bold))
                        using (Brush badgeBg = new SolidBrush(Color.FromArgb(230, 20, 26, 34)))
                        using (Pen badgeBorder = new Pen(Color.FromArgb(255, 255, 110, 60), 1.4f))
                        using (Brush badgeText = new SolidBrush(Color.FromArgb(255, 255, 230, 100)))
                        {
                            SizeF sz = g.MeasureString(measLabel, measFont);
                            float mx = (s1.X + s2.X) * 0.5f - (sz.Width + 14f) * 0.5f;
                            float my = (s1.Y + s2.Y) * 0.5f - sz.Height - 12f;
                            if (my < 6f) my = (s1.Y + s2.Y) * 0.5f + 12f;
                            RectangleF badgeRect = new RectangleF(mx, my, sz.Width + 14f, sz.Height + 6f);
                            g.FillRectangle(badgeBg, badgeRect);
                            g.DrawRectangle(badgeBorder, badgeRect.X, badgeRect.Y, badgeRect.Width, badgeRect.Height);
                            using (StringFormat msf = new StringFormat())
                            {
                                msf.Alignment = StringAlignment.Center;
                                msf.LineAlignment = StringAlignment.Center;
                                g.DrawString(measLabel, measFont, badgeText, badgeRect, msf);
                            }
                        }
                    }
                }
            }
        }

        private void DrawRowBadges(Graphics g, List<RowBadge> badges)
        {
            if (badges == null || badges.Count == 0) return;
            using (Brush bg = new SolidBrush(Color.FromArgb(30, 52, 82)))
            using (Brush accent = new SolidBrush(Color.FromArgb(255, 206, 86)))
            using (Pen border = new Pen(Color.FromArgb(72, 118, 178), 1.4f))
            using (Brush titleBrush = new SolidBrush(Color.FromArgb(255, 224, 102)))
            using (Brush subBrush = new SolidBrush(Color.FromArgb(225, 236, 248)))
            using (Font fBig = new Font("Segoe UI", 10.5f, FontStyle.Bold))
            using (Font fMid = new Font("Segoe UI", 9.0f, FontStyle.Bold))
            using (Font fSmall = new Font("Segoe UI", 8.0f, FontStyle.Regular))
            using (StringFormat sf = new StringFormat(StringFormatFlags.NoWrap))
            {
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                sf.Trimming = StringTrimming.EllipsisCharacter;

                foreach (RowBadge b in badges)
                {
                    PointF tl = WorldToScreen(b.Bounds.Left, b.Bounds.Top);
                    float bw = (float)(b.Bounds.Width * this._zoom);
                    float bh = (float)(b.Bounds.Height * this._zoom);
                    if (bw < 18f || bh < 18f) continue;

                    RectangleF rect = new RectangleF(tl.X, tl.Y, bw, bh);
                    g.FillRectangle(bg, rect);
                    g.FillRectangle(accent, tl.X, tl.Y, Math.Min(6f, Math.Max(3f, bw * 0.05f)), bh);
                    g.DrawRectangle(border, tl.X, tl.Y, bw, bh);

                    float cy = tl.Y + bh * 0.5f;
                    if (bh >= 62f && bw >= 64f)
                    {
                        g.DrawString(b.Line1, fBig, titleBrush, new RectangleF(tl.X + 6f, cy - 26f, bw - 10f, 20f), sf);
                        g.DrawString(b.Line2, fMid, subBrush, new RectangleF(tl.X + 6f, cy - 5f, bw - 10f, 18f), sf);
                        g.DrawString(b.Line3, fSmall, subBrush, new RectangleF(tl.X + 6f, cy + 14f, bw - 10f, 16f), sf);
                    }
                    else if (bh >= 28f && bw >= 42f)
                    {
                        g.DrawString(b.Line1, fSmall, titleBrush, new RectangleF(tl.X + 4f, tl.Y + 2f, bw - 6f, bh - 4f), sf);
                    }
                }
            }
        }

        private void PaintGallery(Graphics g)
        {
            if (this._orderedGalleryParts == null || this._orderedGalleryParts.Count == 0)
            {
                using (Font f = new Font("Segoe UI", 12, FontStyle.Regular))
                using (Brush b = new SolidBrush(Color.FromArgb(165, 178, 195)))
                using (StringFormat sf = new StringFormat())
                {
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    g.DrawString("Kéo thả file DXF / DWG vào đây hoặc bấm \"+ Thêm DXF/DWG\" / \"+ Nhập tay\"\nđể xem trước hình dạng chi tiết trước khi xếp phôi.",
                        f, b, new RectangleF(0, 0, this.Width, this.Height), sf);
                }
                return;
            }

            // Left-side thickness group badges
            DrawRowBadges(g, this._galleryGroupBadges);

            using (Brush cardBg = new SolidBrush(Color.FromArgb(34, 40, 48)))
            using (Pen cardPen = new Pen(Color.FromArgb(72, 84, 100), 1.3f))
            using (Pen hlCardPen = new Pen(Color.FromArgb(255, 220, 55), 2.5f))
            using (Pen holePen = new Pen(Color.FromArgb(255, 215, 65), 1.1f))
            using (Font nameFont = new Font("Segoe UI", 8.5f, FontStyle.Bold))
            using (Font subFont = new Font("Segoe UI", 7.8f, FontStyle.Regular))
            using (Brush whiteBrush = new SolidBrush(Color.FromArgb(238, 244, 250)))
            using (Brush subBrush = new SolidBrush(Color.FromArgb(175, 194, 216)))
            using (Brush yellowBrush = new SolidBrush(Color.FromArgb(255, 222, 92)))
            using (StringFormat lineSf = new StringFormat(StringFormatFlags.NoWrap))
            {
                lineSf.Trimming = StringTrimming.EllipsisCharacter;
                lineSf.LineAlignment = StringAlignment.Center;

                for (int i = 0; i < this._orderedGalleryParts.Count && i < this._galleryCardBounds.Count; i++)
                {
                    PartItem p = this._orderedGalleryParts[i];
                    RectangleF card = this._galleryCardBounds[i];
                    bool isHl = object.ReferenceEquals(p, this._highlightedPart);

                    PointF pTL = WorldToScreen(card.Left, card.Top);
                    float cw = (float)(card.Width * this._zoom);
                    float ch = (float)(card.Height * this._zoom);

                    g.FillRectangle(cardBg, pTL.X, pTL.Y, cw, ch);
                    g.DrawRectangle(isHl ? hlCardPen : cardPen, pTL.X, pTL.Y, cw, ch);

                    // 2-line clipped header strictly inside card width (zero overlap)
                    if (cw >= 36f)
                    {
                        RectangleF rLine1 = new RectangleF(pTL.X, pTL.Y - 33f, cw, 17f);
                        RectangleF rLine2 = new RectangleF(pTL.X, pTL.Y - 17f, cw, 15f);
                        g.DrawString(p.Name, nameFont, isHl ? yellowBrush : whiteBrush, rLine1, lineSf);
                        string sub = string.Format("{0:0.#}×{1:0.#}  •  SL: {2}", p.Length, p.Width, p.Quantity);
                        g.DrawString(sub, subFont, subBrush, rLine2, lineSf);
                    }

                    // Auto-scale each part cleanly to fill its card
                    DxfGeometry pg = p.Geometry;
                    double pw = (pg != null && pg.Width > 0) ? pg.Width : Math.Max(1, p.Length);
                    double ph = (pg != null && pg.Height > 0) ? pg.Height : Math.Max(1, p.Width);
                    float innerPadX = cw * 0.12f;
                    float innerPadY = ch * 0.12f;
                    float innerW = Math.Max(4f, cw - innerPadX * 2f);
                    float innerH = Math.Max(4f, ch - innerPadY * 2f);
                    float partScale = (float)Math.Min(innerW / pw, innerH / ph);
                    float drawW = (float)(pw * partScale);
                    float drawH = (float)(ph * partScale);
                    float ox = pTL.X + (cw - drawW) * 0.5f;
                    float oy = pTL.Y + (ch - drawH) * 0.5f;

                    Color baseCol = isHl ? Color.FromArgb(255, 220, 55) : GetPartColor(p.Name);
                    using (Brush fBrush = new SolidBrush(Color.FromArgb(56, baseCol)))
                    using (Pen oPen = new Pen(baseCol, isHl ? 2.0f : 1.5f))
                    {
                        if (pg != null && pg.OuterPolygon != null && pg.OuterPolygon.Count >= 3)
                        {
                            PointF[] polyPts = new PointF[pg.OuterPolygon.Count];
                            for (int k = 0; k < pg.OuterPolygon.Count; k++)
                            {
                                Point2D lp = pg.OuterPolygon[k];
                                polyPts[k] = new PointF(ox + (float)(lp.X * partScale), oy + (float)((ph - lp.Y) * partScale));
                            }
                            g.FillPolygon(fBrush, polyPts);
                        }
                        else
                        {
                            g.FillRectangle(fBrush, ox, oy, drawW, drawH);
                        }

                        bool drew = false;
                        if (pg != null)
                        {
                            if (pg.Polylines != null)
                            {
                                foreach (Polyline2D pl in pg.Polylines)
                                {
                                    if (pl.Points == null || pl.Points.Count < 2) continue;
                                    PointF[] pts = new PointF[pl.Points.Count];
                                    for (int k = 0; k < pl.Points.Count; k++)
                                    {
                                        pts[k] = new PointF(ox + (float)(pl.Points[k].X * partScale), oy + (float)((ph - pl.Points[k].Y) * partScale));
                                    }
                                    if (pl.IsClosed && pts.Length >= 3) g.DrawPolygon(oPen, pts);
                                    else g.DrawLines(oPen, pts);
                                    drew = true;
                                }
                            }
                            if (pg.Lines != null)
                            {
                                foreach (Line2D l in pg.Lines)
                                {
                                    g.DrawLine(oPen,
                                        new PointF(ox + (float)(l.Start.X * partScale), oy + (float)((ph - l.Start.Y) * partScale)),
                                        new PointF(ox + (float)(l.End.X * partScale), oy + (float)((ph - l.End.Y) * partScale)));
                                    drew = true;
                                }
                            }
                            if (pg.Arcs != null)
                            {
                                foreach (Arc2D a in pg.Arcs)
                                {
                                    List<Point2D> ap = a.ToPoints(12);
                                    if (ap.Count < 2) continue;
                                    PointF[] pts = new PointF[ap.Count];
                                    for (int k = 0; k < ap.Count; k++)
                                    {
                                        pts[k] = new PointF(ox + (float)(ap[k].X * partScale), oy + (float)((ph - ap[k].Y) * partScale));
                                    }
                                    g.DrawLines(oPen, pts);
                                    drew = true;
                                }
                            }
                            if (pg.Circles != null)
                            {
                                foreach (Circle2D c in pg.Circles)
                                {
                                    bool isHole = (pg.Holes != null && pg.Holes.Exists(h =>
                                        Math.Abs(h.Center.X - c.Center.X) < 0.1 &&
                                        Math.Abs(h.Center.Y - c.Center.Y) < 0.1 &&
                                        Math.Abs(h.Radius - c.Radius) < 0.1));
                                    float hr = (float)(c.Radius * partScale);
                                    if (hr >= 0.8f)
                                    {
                                        float hx = ox + (float)(c.Center.X * partScale);
                                        float hy = oy + (float)((ph - c.Center.Y) * partScale);
                                        g.DrawEllipse(isHole ? holePen : oPen, hx - hr, hy - hr, hr * 2, hr * 2);
                                    }
                                    drew = true;
                                }
                            }
                        }

                        if (!drew)
                        {
                            g.DrawRectangle(oPen, ox, oy, drawW, drawH);
                        }
                    }
                }
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            double factor = (e.Delta > 0) ? 1.18 : (1.0 / 1.18);
            double oldZoom = this._zoom;
            double newZoom = Math.Max(0.005, Math.Min(3.0, oldZoom * factor));

            double worldX = (e.X - this._panX) / oldZoom;
            double worldY = (e.Y - this._panY) / oldZoom;
            this._zoom = newZoom;
            this._panX = e.X - worldX * newZoom;
            this._panY = e.Y - worldY * newZoom;
            this.Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            this.Focus();
            this._lastMouse = e.Location;

            if (e.Button == MouseButtons.Middle || e.Button == MouseButtons.Right)
            {
                this._isPanning = true;
                return;
            }

            if (e.Button == MouseButtons.Left)
            {
                if (this._isPartGalleryMode)
                {
                    this._isPanning = true;
                    return;
                }
                if (this._isMeasureMode)
                {
                    bool snapped;
                    Point2D pt = SnapMeasurePoint(ScreenToWorld(e.X, e.Y), (Control.ModifierKeys & Keys.Alt) != 0, out snapped);
                    if (this._measureStep == 0 || this._measureStep == 2)
                    {
                        this._measureP1 = pt;
                        this._measureP2 = pt;
                        this._measureStep = 1;
                    }
                    else
                    {
                        if ((Control.ModifierKeys & Keys.Shift) != 0)
                        {
                            if (Math.Abs(pt.X - this._measureP1.X) >= Math.Abs(pt.Y - this._measureP1.Y)) pt.Y = this._measureP1.Y;
                            else pt.X = this._measureP1.X;
                        }
                        this._measureP2 = pt;
                        this._measureStep = 2;
                    }
                    this.Invalidate();
                    return;
                }
                Point2D wp = ScreenToWorld(e.X, e.Y);
                List<NestedSheet> sheets = GetVisibleSheets();
                NestedSheet hitSheet = null;
                PlacedPart hitPart = null;
                double hitLocalX = 0;
                double hitLocalY = 0;

                for (int i = 0; i < sheets.Count && hitPart == null; i++)
                {
                    NestedSheet s = sheets[i];
                    Point2D o = this._sheetOrigins[i];
                    for (int j = s.PlacedParts.Count - 1; j >= 0; j--)
                    {
                        PlacedPart pp = s.PlacedParts[j];
                        double localX = wp.X - o.X;
                        double localY = s.SheetWidth - (wp.Y - o.Y);
                        if (localX >= pp.X && localX <= pp.X + pp.PlacedLength &&
                            localY >= pp.Y && localY <= pp.Y + pp.PlacedWidth)
                        {
                            hitSheet = s;
                            hitPart = pp;
                            hitLocalX = localX;
                            hitLocalY = localY;
                            break;
                        }
                    }
                }

                bool modAdd = (Control.ModifierKeys & (Keys.Control | Keys.Shift)) != 0;
                if (hitPart != null)
                {
                    if (modAdd)
                    {
                        if (this._selectedSheet == null || object.ReferenceEquals(this._selectedSheet, hitSheet))
                        {
                            this._selectedSheet = hitSheet;
                            if (this._selectedParts.Contains(hitPart))
                            {
                                this._selectedParts.Remove(hitPart);
                                if (this._selectedParts.Count == 0) this._selectedSheet = null;
                            }
                            else
                            {
                                this._selectedParts.Add(hitPart);
                            }
                        }
                        else
                        {
                            this._selectedSheet = hitSheet;
                            this._selectedParts.Clear();
                            this._selectedParts.Add(hitPart);
                        }
                        if (this.SelectedPartChanged != null) this.SelectedPartChanged(this, EventArgs.Empty);
                        this.Invalidate();
                        return;
                    }

                    if (this._selectedParts.Contains(hitPart) && object.ReferenceEquals(this._selectedSheet, hitSheet))
                    {
                        this._isDraggingPart = true;
                        this._dragTransformNotified = false;
                        this._dragStartLocal = new Point2D(hitLocalX, hitLocalY);
                        this._dragInitialPositions.Clear();
                        for (int k = 0; k < this._selectedParts.Count; k++)
                        {
                            this._dragInitialPositions.Add(new Point2D(this._selectedParts[k].X, this._selectedParts[k].Y));
                        }
                        return;
                    }

                    // Click on unselected part: select on MouseUp, or promote to box-select if dragged
                    this._mouseDownOnUnselected = true;
                    this._pressedUnselectedPart = hitPart;
                    this._pressedUnselectedSheet = hitSheet;
                    this._boxStartScreen = e.Location;
                    this._boxCurrentScreen = e.Location;
                    this._isBoxSelecting = false;
                    return;
                }

                // Empty space: start AutoCAD-style box selection
                this._isBoxSelecting = true;
                this._mouseDownOnUnselected = false;
                this._pressedUnselectedPart = null;
                this._pressedUnselectedSheet = null;
                this._boxStartScreen = e.Location;
                this._boxCurrentScreen = e.Location;
                return;
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (this._isPanning)
            {
                this._panX += (e.X - this._lastMouse.X);
                this._panY += (e.Y - this._lastMouse.Y);
                this._lastMouse = e.Location;
                this.Invalidate();
                return;
            }

            if (this._isMeasureMode && !this._isPartGalleryMode)
            {
                bool snapped;
                Point2D pt = SnapMeasurePoint(ScreenToWorld(e.X, e.Y), (Control.ModifierKeys & Keys.Alt) != 0, out snapped);
                this._hasMeasureHoverSnap = snapped;
                this._measureHoverWorld = pt;
                if (this._measureStep == 1)
                {
                    if ((Control.ModifierKeys & Keys.Shift) != 0)
                    {
                        if (Math.Abs(pt.X - this._measureP1.X) >= Math.Abs(pt.Y - this._measureP1.Y)) pt.Y = this._measureP1.Y;
                        else pt.X = this._measureP1.X;
                    }
                    this._measureP2 = pt;
                }
                this.Invalidate();
                return;
            }

            if (this._mouseDownOnUnselected)
            {
                if (Math.Abs(e.X - this._boxStartScreen.X) >= 5 || Math.Abs(e.Y - this._boxStartScreen.Y) >= 5)
                {
                    this._mouseDownOnUnselected = false;
                    this._pressedUnselectedPart = null;
                    this._pressedUnselectedSheet = null;
                    this._isBoxSelecting = true;
                    this._boxCurrentScreen = e.Location;
                    this.Invalidate();
                }
                return;
            }

            if (this._isBoxSelecting)
            {
                this._boxCurrentScreen = e.Location;
                this.Invalidate();
                return;
            }

            if (this._isDraggingPart && this._selectedParts.Count > 0 && this._selectedSheet != null)
            {
                List<NestedSheet> sheets = GetVisibleSheets();
                int idx = sheets.IndexOf(this._selectedSheet);
                if (idx >= 0 && this._dragInitialPositions.Count == this._selectedParts.Count)
                {
                    Point2D wp = ScreenToWorld(e.X, e.Y);
                    Point2D o = this._sheetOrigins[idx];
                    double curLocalX = wp.X - o.X;
                    double curLocalY = this._selectedSheet.SheetWidth - (wp.Y - o.Y);
                    double rawDx = curLocalX - this._dragStartLocal.X;
                    double rawDy = curLocalY - this._dragStartLocal.Y;
                    double snapThresholdMm = Math.Max(8.0, Math.Min(50.0, 12.0 / Math.Max(0.005, this._zoom)));
                    bool disableSnap = (Control.ModifierKeys & Keys.Alt) != 0;

                    double outDx, outDy, gx, gy;
                    bool sx, sy;
                    ComputeGroupSnappedDelta(this._selectedSheet, this._selectedParts, this._dragInitialPositions,
                        rawDx, rawDy, snapThresholdMm, disableSnap, out outDx, out outDy, out sx, out gx, out sy, out gy);

                    if (!this._dragTransformNotified && (Math.Abs(outDx) > 0.2 || Math.Abs(outDy) > 0.2))
                    {
                        this._dragTransformNotified = true;
                        if (this.BeforeTransform != null) this.BeforeTransform(this, EventArgs.Empty);
                    }

                    for (int k = 0; k < this._selectedParts.Count; k++)
                    {
                        this._selectedParts[k].X = Math.Round(this._dragInitialPositions[k].X + outDx, 1);
                        this._selectedParts[k].Y = Math.Round(this._dragInitialPositions[k].Y + outDy, 1);
                    }
                    this._hasSnapX = sx;
                    this._snapGuideX = gx;
                    this._hasSnapY = sy;
                    this._snapGuideY = gy;

                    CheckOverlaps(this._selectedSheet);
                    this.Invalidate();
                }
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);

            if (e.Button == MouseButtons.Left)
            {
                if (this._mouseDownOnUnselected && this._pressedUnselectedPart != null)
                {
                    this._selectedSheet = this._pressedUnselectedSheet;
                    this._selectedParts.Clear();
                    this._selectedParts.Add(this._pressedUnselectedPart);
                    if (this.SelectedPartChanged != null) this.SelectedPartChanged(this, EventArgs.Empty);
                }
                else if (this._isBoxSelecting)
                {
                    int dx = Math.Abs(e.X - this._boxStartScreen.X);
                    int dy = Math.Abs(e.Y - this._boxStartScreen.Y);
                    bool modAdd = (Control.ModifierKeys & (Keys.Control | Keys.Shift)) != 0;

                    if (dx < 5 && dy < 5)
                    {
                        if (!modAdd)
                        {
                            this._selectedParts.Clear();
                            this._selectedSheet = null;
                            if (this.SelectedPartChanged != null) this.SelectedPartChanged(this, EventArgs.Empty);
                        }
                    }
                    else
                    {
                        bool isCrossing = (e.X < this._boxStartScreen.X);
                        Point2D w1 = ScreenToWorld(this._boxStartScreen.X, this._boxStartScreen.Y);
                        Point2D w2 = ScreenToWorld(e.X, e.Y);
                        double wMinX = Math.Min(w1.X, w2.X);
                        double wMaxX = Math.Max(w1.X, w2.X);
                        double wMinY = Math.Min(w1.Y, w2.Y);
                        double wMaxY = Math.Max(w1.Y, w2.Y);

                        List<NestedSheet> sheets = GetVisibleSheets();
                        NestedSheet bestSheet = null;
                        List<PlacedPart> bestMatches = null;

                        if (modAdd && this._selectedSheet != null)
                        {
                            int sIdx = sheets.IndexOf(this._selectedSheet);
                            if (sIdx >= 0)
                            {
                                bestSheet = this._selectedSheet;
                                bestMatches = FindPartsInWorldBox(bestSheet, this._sheetOrigins[sIdx], wMinX, wMaxX, wMinY, wMaxY, isCrossing);
                            }
                        }
                        else
                        {
                            for (int i = 0; i < sheets.Count; i++)
                            {
                                List<PlacedPart> m = FindPartsInWorldBox(sheets[i], this._sheetOrigins[i], wMinX, wMaxX, wMinY, wMaxY, isCrossing);
                                if (m.Count > 0 && (bestMatches == null || m.Count > bestMatches.Count))
                                {
                                    bestSheet = sheets[i];
                                    bestMatches = m;
                                }
                            }
                        }

                        if (bestSheet != null && bestMatches != null && bestMatches.Count > 0)
                        {
                            if (!modAdd)
                            {
                                this._selectedSheet = bestSheet;
                                this._selectedParts.Clear();
                            }
                            foreach (PlacedPart pp in bestMatches)
                            {
                                if (!this._selectedParts.Contains(pp)) this._selectedParts.Add(pp);
                            }
                            if (this.SelectedPartChanged != null) this.SelectedPartChanged(this, EventArgs.Empty);
                        }
                        else if (!modAdd)
                        {
                            this._selectedParts.Clear();
                            this._selectedSheet = null;
                            if (this.SelectedPartChanged != null) this.SelectedPartChanged(this, EventArgs.Empty);
                        }
                    }
                }
            }

            if (this._isDraggingPart && this._selectedSheet != null && this._selectedParts.Count > 0)
            {
                List<NestedSheet> sheets = GetVisibleSheets();
                int srcIdx = sheets.IndexOf(this._selectedSheet);
                if (srcIdx >= 0 && srcIdx < this._sheetOrigins.Count)
                {
                    NestedSheet srcSheet = this._selectedSheet;
                    Point2D srcO = this._sheetOrigins[srcIdx];

                    double sumCx = 0.0;
                    double sumCy = 0.0;
                    for (int k = 0; k < this._selectedParts.Count; k++)
                    {
                        PlacedPart pp = this._selectedParts[k];
                        sumCx += srcO.X + pp.X + pp.PlacedLength * 0.5;
                        sumCy += srcO.Y + (srcSheet.SheetWidth - pp.Y - pp.PlacedWidth * 0.5);
                    }
                    double avgCx = sumCx / this._selectedParts.Count;
                    double avgCy = sumCy / this._selectedParts.Count;

                    NestedSheet dstSheet = null;
                    Point2D dstO = new Point2D(0.0, 0.0);
                    for (int i = 0; i < sheets.Count && i < this._sheetOrigins.Count; i++)
                    {
                        if (object.ReferenceEquals(sheets[i], srcSheet)) continue;
                        Point2D o = this._sheetOrigins[i];
                        if (avgCx >= o.X && avgCx <= o.X + sheets[i].SheetLength &&
                            avgCy >= o.Y && avgCy <= o.Y + sheets[i].SheetWidth)
                        {
                            dstSheet = sheets[i];
                            dstO = o;
                            break;
                        }
                    }

                    if (dstSheet != null)
                    {
                        if (!this._dragTransformNotified && this.BeforeTransform != null)
                        {
                            this.BeforeTransform(this, EventArgs.Empty);
                            this._dragTransformNotified = true;
                        }
                        for (int k = 0; k < this._selectedParts.Count; k++)
                        {
                            PlacedPart pp = this._selectedParts[k];
                            double worldX = srcO.X + pp.X;
                            double worldBottomY = srcO.Y + (srcSheet.SheetWidth - pp.Y);
                            pp.X = Math.Round(worldX - dstO.X, 1);
                            pp.Y = Math.Round(dstSheet.SheetWidth - (worldBottomY - dstO.Y), 1);
                            srcSheet.PlacedParts.Remove(pp);
                            dstSheet.PlacedParts.Add(pp);
                        }
                        this._selectedSheet = dstSheet;
                        CheckOverlaps(srcSheet);
                        CheckOverlaps(dstSheet);
                        if (this.PartsDeleted != null) this.PartsDeleted(this, EventArgs.Empty);
                    }
                }
            }

            this._isPanning = false;
            this._isDraggingPart = false;
            this._isBoxSelecting = false;
            this._mouseDownOnUnselected = false;
            this._pressedUnselectedPart = null;
            this._pressedUnselectedSheet = null;
            this._hasSnapX = false;
            this._hasSnapY = false;
            this.Invalidate();
        }

        private static List<PlacedPart> FindPartsInWorldBox(
            NestedSheet sheet, Point2D origin,
            double wMinX, double wMaxX, double wMinY, double wMaxY, bool isCrossing)
        {
            List<PlacedPart> matches = new List<PlacedPart>();
            double locMinX = wMinX - origin.X;
            double locMaxX = wMaxX - origin.X;
            double locMinY = sheet.SheetWidth - (wMaxY - origin.Y);
            double locMaxY = sheet.SheetWidth - (wMinY - origin.Y);

            foreach (PlacedPart pp in sheet.PlacedParts)
            {
                if (isCrossing)
                {
                    if (pp.X <= locMaxX && pp.X + pp.PlacedLength >= locMinX &&
                        pp.Y <= locMaxY && pp.Y + pp.PlacedWidth >= locMinY)
                    {
                        matches.Add(pp);
                    }
                }
                else
                {
                    if (pp.X >= locMinX && pp.X + pp.PlacedLength <= locMaxX &&
                        pp.Y >= locMinY && pp.Y + pp.PlacedWidth <= locMaxY)
                    {
                        matches.Add(pp);
                    }
                }
            }
            return matches;
        }

        private Point2D SnapMeasurePoint(Point2D rawWorld, bool disableSnap, out bool snapped)
        {
            snapped = false;
            if (disableSnap) return rawWorld;

            double thresh = Math.Max(4.0, Math.Min(40.0, 12.0 / Math.Max(0.005, this._zoom)));
            double bestDistSq = thresh * thresh;
            Point2D bestPt = rawWorld;

            List<NestedSheet> sheets = GetVisibleSheets();
            for (int i = 0; i < sheets.Count; i++)
            {
                NestedSheet s = sheets[i];
                Point2D o = this._sheetOrigins[i];
                if (rawWorld.X < o.X - thresh || rawWorld.X > o.X + s.SheetLength + thresh ||
                    rawWorld.Y < o.Y - thresh || rawWorld.Y > o.Y + s.SheetWidth + thresh)
                {
                    continue;
                }

                TryMeasureSnapCandidate(rawWorld, o.X, o.Y, ref bestDistSq, ref bestPt, ref snapped);
                TryMeasureSnapCandidate(rawWorld, o.X + s.SheetLength, o.Y, ref bestDistSq, ref bestPt, ref snapped);
                TryMeasureSnapCandidate(rawWorld, o.X, o.Y + s.SheetWidth, ref bestDistSq, ref bestPt, ref snapped);
                TryMeasureSnapCandidate(rawWorld, o.X + s.SheetLength, o.Y + s.SheetWidth, ref bestDistSq, ref bestPt, ref snapped);

                if (s.EdgeMargin > 0.1)
                {
                    double m = s.EdgeMargin;
                    TryMeasureSnapCandidate(rawWorld, o.X + m, o.Y + m, ref bestDistSq, ref bestPt, ref snapped);
                    TryMeasureSnapCandidate(rawWorld, o.X + s.SheetLength - m, o.Y + m, ref bestDistSq, ref bestPt, ref snapped);
                    TryMeasureSnapCandidate(rawWorld, o.X + m, o.Y + s.SheetWidth - m, ref bestDistSq, ref bestPt, ref snapped);
                    TryMeasureSnapCandidate(rawWorld, o.X + s.SheetLength - m, o.Y + s.SheetWidth - m, ref bestDistSq, ref bestPt, ref snapped);
                }

                foreach (PlacedPart pp in s.PlacedParts)
                {
                    double px0 = o.X + pp.X;
                    double px1 = px0 + pp.PlacedLength;
                    double py0 = o.Y + (s.SheetWidth - pp.Y - pp.PlacedWidth);
                    double py1 = py0 + pp.PlacedWidth;
                    if (rawWorld.X < px0 - thresh || rawWorld.X > px1 + thresh ||
                        rawWorld.Y < py0 - thresh || rawWorld.Y > py1 + thresh)
                    {
                        continue;
                    }

                    TryMeasureSnapCandidate(rawWorld, px0, py0, ref bestDistSq, ref bestPt, ref snapped);
                    TryMeasureSnapCandidate(rawWorld, px1, py0, ref bestDistSq, ref bestPt, ref snapped);
                    TryMeasureSnapCandidate(rawWorld, px0, py1, ref bestDistSq, ref bestPt, ref snapped);
                    TryMeasureSnapCandidate(rawWorld, px1, py1, ref bestDistSq, ref bestPt, ref snapped);

                    if (pp.Geometry != null && pp.Geometry.OuterPolygon != null)
                    {
                        for (int k = 0; k < pp.Geometry.OuterPolygon.Count; k++)
                        {
                            Point2D lp = pp.Geometry.OuterPolygon[k];
                            double vx = o.X + pp.X + lp.X;
                            double vy = o.Y + (s.SheetWidth - (pp.Y + lp.Y));
                            TryMeasureSnapCandidate(rawWorld, vx, vy, ref bestDistSq, ref bestPt, ref snapped);
                        }
                    }
                }
            }

            return bestPt;
        }

        private static void TryMeasureSnapCandidate(Point2D rawWorld, double cx, double cy,
            ref double bestDistSq, ref Point2D bestPt, ref bool snapped)
        {
            double dx = rawWorld.X - cx;
            double dy = rawWorld.Y - cy;
            double dSq = dx * dx + dy * dy;
            if (dSq <= bestDistSq)
            {
                bestDistSq = dSq;
                bestPt = new Point2D(cx, cy);
                snapped = true;
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.M)
            {
                ToggleMeasureMode();
            }
            else if (e.KeyCode == Keys.Escape && this._isMeasureMode)
            {
                SetMeasureMode(false);
            }
            else if (e.KeyCode == Keys.R && this._selectedParts.Count > 0)
            {
                RotateSelectedPartBy(90.0);
            }
            else if (e.KeyCode == Keys.Q && this._selectedParts.Count > 0)
            {
                RotateSelectedPartBy(e.Shift ? -1.0 : -5.0);
            }
            else if (e.KeyCode == Keys.E && this._selectedParts.Count > 0)
            {
                RotateSelectedPartBy(e.Shift ? 1.0 : 5.0);
            }
            else if (e.KeyCode == Keys.Delete && this._selectedParts.Count > 0)
            {
                DeleteSelectedParts();
            }
            else if (e.KeyCode == Keys.Escape)
            {
                ClearSelection();
            }
            else if (e.KeyCode == Keys.F)
            {
                ZoomToFit();
            }
        }
    }
}
