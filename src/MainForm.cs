using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace XepPhoi
{
    public class MainForm : Form
    {
        private class PartStateSnap
        {
            public PartItem Ref;
            public bool Selected;
            public string Name;
            public string Material;
            public double Thickness;
            public double Length;
            public double Width;
            public int Quantity;
            public string SourcePath;
            public bool IsManual;
            public bool InchConverted;
            public DxfGeometry Geometry;
        }

        private class PlacedPartStateSnap
        {
            public NestedSheet Sheet;
            public PlacedPart Ref;
            public double X;
            public double Y;
            public double RotationDeg;
        }

        private class UndoSnapshot
        {
            public List<PartStateSnap> Parts;
            public NestingResult ResultRef;
            public List<PlacedPartStateSnap> PlacedStates;
            public bool WasGalleryMode;
        }

        private const int MaxUndoSteps = 30;
        private List<UndoSnapshot> _undoStack;
        private List<UndoSnapshot> _redoStack;
        private UndoSnapshot _pendingCellEditSnap;
        private List<PartItem> _bulkEditTargets;
        private int _bulkEditCol = -1;

        private List<PartItem> _parts;
        private NestingSettings _settings;
        private NestingResult _lastResult;
        private Dictionary<string, List<SheetSizeOption>> _groupSheetOverrides = new Dictionary<string, List<SheetSizeOption>>(StringComparer.OrdinalIgnoreCase);

        private DataGridView _dgvParts;
        private bool _suppressEvents;

        private CheckedListBox _clbSheetSizes;
        private NumericUpDown _numLength;
        private NumericUpDown _numWidth;
        private NumericUpDown _numKerf;
        private NumericUpDown _numMargin;
        private NumericUpDown _numSets;
        private ComboBox _cboRotStep;

        private Label _lblBanner;
        private ComboBox _cboFilter;
        private Button _btnToggleGallery;
        private Button _btnMeasure;
        private Button _btnNest;
        private bool _isNestingRunning;
        private NumericUpDown _numManualAngle;
        private bool _suppressAngleEvent;
        private PreviewCanvas _preview;
        private string[] _startupArgs;
        private System.Windows.Forms.Timer _inboxTimer;

        public MainForm() : this(null)
        {
        }

        public MainForm(string[] startupArgs)
        {
            this._startupArgs = startupArgs;
            this._parts = new List<PartItem>();
            this._settings = new NestingSettings();
            this._lastResult = null;
            this._undoStack = new List<UndoSnapshot>();
            this._redoStack = new List<UndoSnapshot>();

            BuildUi();
            this._inboxTimer = new System.Windows.Forms.Timer();
            this._inboxTimer.Interval = 300;
            this._inboxTimer.Tick += delegate { PollInboxRequests(); };
            this._inboxTimer.Start();

            this.Shown += delegate
            {
                if (this._startupArgs != null && this._startupArgs.Length > 0)
                {
                    if (this._startupArgs.Length >= 2 && string.Equals(this._startupArgs[0], "--multi", StringComparison.OrdinalIgnoreCase))
                    {
                        LoadMultiPartFile(this._startupArgs[1], false);
                    }
                    else
                    {
                        LoadIncomingPaths(this._startupArgs.ToList(), false);
                    }
                }
            };
        }

        private void BuildUi()
        {
            this.Text = "Xếp Phôi Đơn Giản - Đếm Số Tấm Phôi (DXF / DWG)";
            this.Size = new Size(1380, 800);
            this.MinimumSize = new Size(1060, 640);
            this.StartPosition = FormStartPosition.CenterScreen;
            this.Font = new Font("Segoe UI", 9f);
            try
            {
                Icon appIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (appIcon != null) this.Icon = appIcon;
            }
            catch { }
            this.BackColor = Color.FromArgb(244, 246, 250);
            this.AllowDrop = true;
            this.DragEnter += MainForm_DragEnter;
            this.DragDrop += MainForm_DragDrop;

            SplitContainer split = new SplitContainer();
            split.Dock = DockStyle.Fill;
            split.FixedPanel = FixedPanel.Panel1;
            split.Panel1MinSize = 480;
            split.SplitterWidth = 5;

            BuildLeftPanel(split.Panel1);
            BuildRightPanel(split.Panel2);

            this.Controls.Add(split);
            this.Load += delegate
            {
                try { split.SplitterDistance = 500; } catch { }
            };
        }

        private void BuildLeftPanel(SplitterPanel panel)
        {
            panel.BackColor = Color.FromArgb(245, 247, 250);
            panel.Padding = new Padding(8);

            // Group 3 (bottom): Action buttons
            Panel grpActions = new Panel();
            grpActions.Dock = DockStyle.Bottom;
            grpActions.Height = 62;
            grpActions.Padding = new Padding(0, 6, 0, 0);

            this._btnNest = new Button();
            this._btnNest.Text = "XẾP PHÔI && ĐẾM TẤM";
            this._btnNest.Font = new Font("Segoe UI", 10.5f, FontStyle.Bold);
            this._btnNest.BackColor = Color.FromArgb(28, 145, 72);
            this._btnNest.ForeColor = Color.White;
            this._btnNest.FlatStyle = FlatStyle.Flat;
            this._btnNest.FlatAppearance.BorderSize = 0;
            this._btnNest.Cursor = Cursors.Hand;
            this._btnNest.Dock = DockStyle.Fill;
            this._btnNest.Click += delegate { RunNesting(); };

            Button btnExport = new Button();
            btnExport.Text = "Xuất DXF";
            btnExport.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            btnExport.BackColor = Color.FromArgb(35, 100, 185);
            btnExport.ForeColor = Color.White;
            btnExport.FlatStyle = FlatStyle.Flat;
            btnExport.FlatAppearance.BorderSize = 0;
            btnExport.Cursor = Cursors.Hand;
            btnExport.Dock = DockStyle.Right;
            btnExport.Width = 104;
            btnExport.Click += delegate { ExportDxf(); };

            Panel spacer = new Panel();
            spacer.Dock = DockStyle.Right;
            spacer.Width = 8;

            grpActions.Controls.Add(this._btnNest);
            grpActions.Controls.Add(spacer);
            grpActions.Controls.Add(btnExport);

            // Group 2 (above actions): Sheet sizes & cutting parameters
            GroupBox grpSheet = new GroupBox();
            grpSheet.Text = "2. Khổ phôi && thông số cắt";
            grpSheet.Dock = DockStyle.Bottom;
            grpSheet.Height = 236;
            grpSheet.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
            grpSheet.ForeColor = Color.FromArgb(30, 58, 95);

            this._clbSheetSizes = new CheckedListBox();
            this._clbSheetSizes.Font = new Font("Segoe UI", 8.6f, FontStyle.Regular);
            this._clbSheetSizes.Location = new Point(12, 22);
            this._clbSheetSizes.Size = new Size(402, 58);
            this._clbSheetSizes.CheckOnClick = true;
            this._clbSheetSizes.MultiColumn = true;
            this._clbSheetSizes.ColumnWidth = 128;
            this._clbSheetSizes.Items.Add("1220 x 2500", true);
            this._clbSheetSizes.Items.Add("1250 x 2500", false);
            this._clbSheetSizes.Items.Add("1500 x 3000", false);
            this._clbSheetSizes.KeyDown += delegate(object s, KeyEventArgs ke)
            {
                if (ke.KeyCode == Keys.Delete) RemoveSelectedSheetSize();
            };
            ContextMenuStrip sizeMenu = new ContextMenuStrip();
            ToolStripMenuItem miDelSize = new ToolStripMenuItem("Xóa khổ đang chọn");
            miDelSize.Click += delegate { RemoveSelectedSheetSize(); };
            sizeMenu.Items.Add(miDelSize);
            this._clbSheetSizes.ContextMenuStrip = sizeMenu;
            grpSheet.Controls.Add(this._clbSheetSizes);

            AddLabel(grpSheet, "Khổ khác:", 12, 91, 64);
            this._numLength = CreateNum(78, 88, 68, 100, 100000, 2500, 0);
            AddLabel(grpSheet, "×", 149, 91, 14);
            this._numWidth = CreateNum(165, 88, 68, 100, 50000, 1220, 0);
            Button btnAddSize = CreateSmallBtn("+ Thêm khổ", 238, 87, 84, Color.FromArgb(232, 248, 236), Color.FromArgb(20, 125, 60));
            btnAddSize.Click += delegate { AddCustomSheetSize(); };
            Button btnDelSize = CreateSmallBtn("Xóa khổ", 326, 87, 78, Color.FromArgb(255, 242, 242), Color.FromArgb(180, 40, 40));
            btnDelSize.Click += delegate { RemoveSelectedSheetSize(); };
            grpSheet.Controls.Add(btnAddSize);
            grpSheet.Controls.Add(btnDelSize);

            AddLabel(grpSheet, "Mạch cắt (mm):", 12, 129, 108);
            this._numKerf = CreateNum(126, 126, 78, 0, 100, 2, 1);

            AddLabel(grpSheet, "Lề bìa (mm):", 218, 129, 108);
            this._numMargin = CreateNum(328, 126, 78, 0, 300, 10, 1);

            AddLabel(grpSheet, "Số bộ (×SL):", 12, 167, 108);
            this._numSets = CreateNum(126, 164, 78, 1, 1000, 1, 0);

            AddLabel(grpSheet, "Bước xoay:", 218, 167, 76);
            this._cboRotStep = new ComboBox();
            this._cboRotStep.DropDownStyle = ComboBoxStyle.DropDownList;
            this._cboRotStep.Font = new Font("Segoe UI", 8.6f, FontStyle.Regular);
            this._cboRotStep.Location = new Point(298, 164);
            this._cboRotStep.Size = new Size(108, 24);
            this._cboRotStep.Items.Add("90° (nhanh)");
            this._cboRotStep.Items.Add("45°");
            this._cboRotStep.Items.Add("15° (tối ưu)");
            this._cboRotStep.Items.Add("5° (rất sát)");
            this._cboRotStep.SelectedIndex = 2;

            Label lblMultiHint = new Label();
            lblMultiHint.Text = "Tick nhiều khổ để phần mềm tự phối hợp chọn khổ lợi tôn nhất.";
            lblMultiHint.Font = new Font("Segoe UI", 8.1f, FontStyle.Italic);
            lblMultiHint.ForeColor = Color.DimGray;
            lblMultiHint.Location = new Point(12, 200);
            lblMultiHint.Size = new Size(398, 20);

            grpSheet.Controls.Add(this._numLength);
            grpSheet.Controls.Add(this._numWidth);
            grpSheet.Controls.Add(this._numKerf);
            grpSheet.Controls.Add(this._numMargin);
            grpSheet.Controls.Add(this._numSets);
            grpSheet.Controls.Add(this._cboRotStep);
            grpSheet.Controls.Add(lblMultiHint);

            // Group 1 (fill): Parts list
            GroupBox grpParts = new GroupBox();
            grpParts.Text = "1. Danh sách chi tiết (kéo thả file DXF/DWG vào đây)";
            grpParts.Dock = DockStyle.Fill;
            grpParts.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
            grpParts.ForeColor = Color.FromArgb(30, 58, 95);

            Panel btnRow = new Panel();
            btnRow.Dock = DockStyle.Top;
            btnRow.Height = 38;

            Button btnAdd = CreateSmallBtn("+ Thêm DXF", 4, 5, 102, Color.FromArgb(30, 100, 185), Color.White);
            btnAdd.Click += delegate { ImportFiles(true); };

            Button btnSplit = CreateSmallBtn("Tách nhiều CT", 110, 5, 108, Color.FromArgb(228, 242, 252), Color.FromArgb(20, 82, 145));
            btnSplit.Click += delegate { ImportMultiPartFile(); };

            Button btnManual = CreateSmallBtn("+ Nhập tay", 222, 5, 84, Color.FromArgb(232, 248, 236), Color.FromArgb(20, 125, 60));
            btnManual.Click += delegate { AddManualPart(); };

            Button btnDel = CreateSmallBtn("Xóa chọn", 310, 5, 76, Color.FromArgb(255, 242, 242), Color.FromArgb(180, 40, 40));
            btnDel.Click += delegate { DeleteSelectedPart(); };

            Button btnClear = CreateSmallBtn("Xóa hết", 390, 5, 72, Color.FromArgb(242, 244, 247), Color.FromArgb(80, 88, 100));
            btnClear.Click += delegate { ClearAllParts(); };

            btnRow.Controls.Add(btnAdd);
            btnRow.Controls.Add(btnSplit);
            btnRow.Controls.Add(btnManual);
            btnRow.Controls.Add(btnDel);
            btnRow.Controls.Add(btnClear);

            this._dgvParts = new DataGridView();
            this._dgvParts.Dock = DockStyle.Fill;
            this._dgvParts.Font = new Font("Segoe UI", 8.8f, FontStyle.Regular);
            this._dgvParts.AllowUserToAddRows = false;
            this._dgvParts.AllowUserToDeleteRows = false;
            this._dgvParts.RowHeadersVisible = false;
            this._dgvParts.BackgroundColor = Color.White;
            this._dgvParts.EnableHeadersVisualStyles = false;
            this._dgvParts.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(40, 74, 118);
            this._dgvParts.ColumnHeadersDefaultCellStyle.ForeColor = Color.White;
            this._dgvParts.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI", 8.6f, FontStyle.Bold);
            this._dgvParts.ColumnHeadersHeight = 32;
            this._dgvParts.SelectionMode = DataGridViewSelectionMode.CellSelect;
            this._dgvParts.MultiSelect = true;

            ContextMenuStrip gridMenu = new ContextMenuStrip();
            ToolStripMenuItem miBulkThk = new ToolStripMenuItem("Đổi Độ dày cho các dòng đang chọn...");
            miBulkThk.Click += delegate
            {
                decimal val;
                if (PromptNumber("Đổi Độ dày hàng loạt", "Độ dày mới (mm):", 2.0m, 1, 0, 500, out val))
                {
                    ApplyBulkThickness((double)val);
                }
            };
            ToolStripMenuItem miBulkQty = new ToolStripMenuItem("Đổi Số lượng (SL) cho các dòng đang chọn...");
            miBulkQty.Click += delegate
            {
                decimal val;
                if (PromptNumber("Đổi Số lượng hàng loạt", "Số lượng mới:", 1, 0, 0, 10000, out val))
                {
                    ApplyBulkQuantity((int)val);
                }
            };
            ToolStripMenuItem miSelAll = new ToolStripMenuItem("Chọn tất cả");
            miSelAll.Click += delegate
            {
                foreach (PartItem p in this._parts) p.Selected = true;
                RefreshPartsGrid();
            };
            ToolStripMenuItem miUnSelAll = new ToolStripMenuItem("Bỏ chọn tất cả");
            miUnSelAll.Click += delegate
            {
                foreach (PartItem p in this._parts) p.Selected = false;
                RefreshPartsGrid();
            };
            ToolStripMenuItem miGroupSizes = new ToolStripMenuItem("Chọn khổ phôi riêng cho nhóm này...");
            miGroupSizes.Click += delegate { ConfigureGroupSheetSizes(); };
            ToolStripMenuItem miClearGroupSizes = new ToolStripMenuItem("Xóa khổ riêng (dùng khổ chung)");
            miClearGroupSizes.Click += delegate { ClearGroupSheetSizes(); };
            ToolStripMenuItem miScaleInToMm = new ToolStripMenuItem("Đổi hệ Inch → mm (×25.4) cho dòng đang chọn");
            miScaleInToMm.Click += delegate { ApplyBulkScale(25.4); };
            ToolStripMenuItem miScaleMmToIn = new ToolStripMenuItem("Đổi hệ mm → Inch (÷25.4) cho dòng đang chọn");
            miScaleMmToIn.Click += delegate { ApplyBulkScale(1.0 / 25.4); };
            gridMenu.Items.Add(miBulkThk);
            gridMenu.Items.Add(miBulkQty);
            gridMenu.Items.Add(miScaleInToMm);
            gridMenu.Items.Add(miScaleMmToIn);
            gridMenu.Items.Add(new ToolStripSeparator());
            gridMenu.Items.Add(miGroupSizes);
            gridMenu.Items.Add(miClearGroupSizes);
            gridMenu.Items.Add(new ToolStripSeparator());
            gridMenu.Items.Add(miSelAll);
            gridMenu.Items.Add(miUnSelAll);
            this._dgvParts.ContextMenuStrip = gridMenu;

            DataGridViewCheckBoxColumn colSel = new DataGridViewCheckBoxColumn();
            colSel.HeaderText = "Chọn";
            colSel.Width = 42;
            this._dgvParts.Columns.Add(colSel);

            AddTextCol(this._dgvParts, "Tên chi tiết", 124, false);
            AddTextCol(this._dgvParts, "Vật liệu", 68, false);
            AddTextCol(this._dgvParts, "Dày (mm)", 68, false);
            AddTextCol(this._dgvParts, "Dài", 56, false);
            AddTextCol(this._dgvParts, "Rộng", 56, false);
            AddTextCol(this._dgvParts, "SL", 42, false);

            this._dgvParts.SelectionChanged += delegate
            {
                if (this._suppressEvents) return;
                if (this._preview != null && this._preview.IsPartGalleryMode)
                {
                    List<PartItem> sel = GetHighlightedParts();
                    PartItem hl = (sel.Count > 0) ? sel[0] : null;
                    this._preview.SetPartsPreview(this._parts, hl, false);
                }
            };
            this._dgvParts.CellBeginEdit += delegate(object s, DataGridViewCellCancelEventArgs ce)
            {
                if (!this._suppressEvents)
                {
                    this._pendingCellEditSnap = CaptureSnapshot();
                    if ((ce.ColumnIndex == 2 || ce.ColumnIndex == 3 || ce.ColumnIndex == 6) && this._dgvParts.SelectedCells.Count > 1)
                    {
                        List<PartItem> targets = new List<PartItem>();
                        foreach (DataGridViewCell cell in this._dgvParts.SelectedCells)
                        {
                            if (cell.ColumnIndex == ce.ColumnIndex && cell.OwningRow != null)
                            {
                                PartItem pt = cell.OwningRow.Tag as PartItem;
                                if (pt != null && !targets.Contains(pt)) targets.Add(pt);
                            }
                        }
                        if (targets.Count > 1)
                        {
                            this._bulkEditTargets = targets;
                            this._bulkEditCol = ce.ColumnIndex;
                        }
                        else
                        {
                            this._bulkEditTargets = null;
                            this._bulkEditCol = -1;
                        }
                    }
                    else
                    {
                        this._bulkEditTargets = null;
                        this._bulkEditCol = -1;
                    }
                }
            };
            this._dgvParts.CellEndEdit += delegate
            {
                this._bulkEditTargets = null;
                this._bulkEditCol = -1;
                this._pendingCellEditSnap = null;
            };
            this._dgvParts.CellValueChanged += DgvParts_CellValueChanged;
            this._dgvParts.CurrentCellDirtyStateChanged += delegate
            {
                if (this._dgvParts.IsCurrentCellDirty && this._dgvParts.CurrentCell is DataGridViewCheckBoxCell)
                {
                    this._dgvParts.CommitEdit(DataGridViewDataErrorContexts.Commit);
                }
            };

            grpParts.Controls.Add(this._dgvParts);
            grpParts.Controls.Add(btnRow);

            panel.Controls.Add(grpParts);
            panel.Controls.Add(grpSheet);
            panel.Controls.Add(grpActions);
        }

        private void BuildRightPanel(SplitterPanel panel)
        {
            panel.BackColor = Color.FromArgb(24, 28, 34);

            // Top high-contrast sheet count banner
            Panel bannerPanel = new Panel();
            bannerPanel.Dock = DockStyle.Top;
            bannerPanel.Height = 52;
            bannerPanel.BackColor = Color.FromArgb(20, 48, 82);

            this._lblBanner = new Label();
            this._lblBanner.Dock = DockStyle.Fill;
            this._lblBanner.Text = "TỔNG CỘNG: 0 TẤM PHÔI   |   Chưa xếp phôi";
            this._lblBanner.Font = new Font("Segoe UI", 13f, FontStyle.Bold);
            this._lblBanner.ForeColor = Color.FromArgb(255, 224, 102);
            this._lblBanner.TextAlign = ContentAlignment.MiddleLeft;
            this._lblBanner.Padding = new Padding(14, 0, 10, 0);
            bannerPanel.Controls.Add(this._lblBanner);

            // Canvas toolbar
            Panel toolbar = new Panel();
            toolbar.Dock = DockStyle.Top;
            toolbar.Height = 38;
            toolbar.BackColor = Color.FromArgb(36, 42, 50);

            Label lblF = new Label();
            lblF.Text = "Hiển thị:";
            lblF.ForeColor = Color.FromArgb(220, 228, 238);
            lblF.Location = new Point(12, 10);
            lblF.Size = new Size(56, 20);

            this._cboFilter = new ComboBox();
            this._cboFilter.DropDownStyle = ComboBoxStyle.DropDownList;
            this._cboFilter.Location = new Point(70, 7);
            this._cboFilter.Size = new Size(118, 24);
            this._cboFilter.Items.Add("Tất cả");
            this._cboFilter.SelectedIndex = 0;
            this._cboFilter.SelectedIndexChanged += delegate
            {
                if (this._cboFilter.SelectedItem != null)
                {
                    this._preview.SetThicknessFilter(this._cboFilter.SelectedItem.ToString());
                }
            };

            Button btnFit = CreateSmallBtn("Vừa khung (F)", 196, 6, 94, Color.FromArgb(58, 68, 82), Color.White);
            btnFit.Click += delegate { this._preview.ZoomToFit(); };

            Button btnRot = CreateSmallBtn("Xoay 90° (R)", 294, 6, 90, Color.FromArgb(58, 68, 82), Color.White);
            btnRot.Click += delegate { this._preview.RotateSelectedPart90(); };

            Button btnRotM = CreateSmallBtn("-5° (Q)", 388, 6, 56, Color.FromArgb(58, 68, 82), Color.White);
            btnRotM.Click += delegate { this._preview.RotateSelectedPartBy((Control.ModifierKeys & Keys.Shift) != 0 ? -1.0 : -5.0); };

            Button btnRotP = CreateSmallBtn("+5° (E)", 448, 6, 56, Color.FromArgb(58, 68, 82), Color.White);
            btnRotP.Click += delegate { this._preview.RotateSelectedPartBy((Control.ModifierKeys & Keys.Shift) != 0 ? 1.0 : 5.0); };

            Label lblAng = new Label();
            lblAng.Text = "Góc:";
            lblAng.ForeColor = Color.FromArgb(220, 228, 238);
            lblAng.Location = new Point(510, 10);
            lblAng.Size = new Size(34, 20);

            this._numManualAngle = CreateNum(545, 7, 62, 0, 359.9m, 0, 1);
            this._numManualAngle.Enabled = false;
            this._numManualAngle.ValueChanged += delegate
            {
                if (this._suppressAngleEvent) return;
                this._preview.SetSelectedPartAngle((double)this._numManualAngle.Value);
            };

            this._btnToggleGallery = CreateSmallBtn("Xem chi tiết", 616, 6, 98, Color.FromArgb(46, 94, 130), Color.White);
            this._btnToggleGallery.Click += delegate
            {
                if (this._preview.IsPartGalleryMode && this._lastResult != null && this._lastResult.TotalSheets > 0)
                {
                    this._preview.SetData(this._lastResult, this._cboFilter.SelectedItem != null ? this._cboFilter.SelectedItem.ToString() : "Tất cả");
                    this._btnToggleGallery.Text = "Xem chi tiết";
                    UpdateNestingBanner();
                }
                else
                {
                    ShowPartsGallery(true);
                }
            };

            this._btnMeasure = CreateSmallBtn("Đo (M)", 720, 6, 68, Color.FromArgb(58, 68, 82), Color.White);
            this._btnMeasure.Click += delegate { this._preview.ToggleMeasureMode(); this._preview.Focus(); };

            Label lblHint = new Label();
            lblHint.Text = "Kéo trái: quét chọn • Bấm chọn rồi kéo • Del: xóa • Alt: tự do";
            lblHint.ForeColor = Color.FromArgb(170, 182, 198);
            lblHint.Font = new Font("Segoe UI", 8.0f, FontStyle.Regular);
            lblHint.Location = new Point(796, 11);
            lblHint.Size = new Size(340, 18);

            toolbar.Controls.Add(lblF);
            toolbar.Controls.Add(this._cboFilter);
            toolbar.Controls.Add(btnFit);
            toolbar.Controls.Add(btnRot);
            toolbar.Controls.Add(btnRotM);
            toolbar.Controls.Add(btnRotP);
            toolbar.Controls.Add(lblAng);
            toolbar.Controls.Add(this._numManualAngle);
            toolbar.Controls.Add(this._btnToggleGallery);
            toolbar.Controls.Add(this._btnMeasure);
            toolbar.Controls.Add(lblHint);

            this._preview = new PreviewCanvas();
            this._preview.Dock = DockStyle.Fill;
            this._preview.MeasureModeChanged += delegate
            {
                if (this._btnMeasure != null)
                {
                    this._btnMeasure.BackColor = this._preview.IsMeasureMode
                        ? Color.FromArgb(215, 110, 20)
                        : Color.FromArgb(58, 68, 82);
                }
            };
            this._preview.BeforeTransform += delegate { PushUndoState(); };
            this._preview.PartsDeleted += delegate
            {
                if (this._lastResult != null)
                {
                    this._lastResult.RebuildCounts();
                    UpdateNestingBanner();
                }
            };
            this._preview.SelectedPartChanged += delegate
            {
                this._suppressAngleEvent = true;
                this._numManualAngle.Enabled = this._preview.HasSelectedPart;
                if (this._preview.HasSelectedPart)
                {
                    decimal a = (decimal)Math.Round(this._preview.SelectedPartAngle, 1);
                    if (a >= 360m) a = 0m;
                    if (a < 0m) a = 0m;
                    this._numManualAngle.Value = a;
                }
                else
                {
                    this._numManualAngle.Value = 0m;
                }
                this._suppressAngleEvent = false;
            };

            panel.Controls.Add(this._preview);
            panel.Controls.Add(toolbar);
            panel.Controls.Add(bannerPanel);
        }

        private void RemoveSelectedSheetSize()
        {
            int idx = this._clbSheetSizes.SelectedIndex;
            if (idx < 0 || idx >= this._clbSheetSizes.Items.Count)
            {
                MessageBox.Show("Hãy bấm chọn 1 khổ phôi trong danh sách rồi nhấn \"Xóa khổ\" (hoặc phím Delete).",
                    "Xóa khổ phôi", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            this._clbSheetSizes.Items.RemoveAt(idx);
            if (this._clbSheetSizes.Items.Count > 0)
            {
                this._clbSheetSizes.SelectedIndex = Math.Min(idx, this._clbSheetSizes.Items.Count - 1);
            }
        }

        private void AddCustomSheetSize()
        {
            SheetSizeOption opt = new SheetSizeOption((double)this._numLength.Value, (double)this._numWidth.Value);
            string label = opt.ToString();
            for (int i = 0; i < this._clbSheetSizes.Items.Count; i++)
            {
                if (string.Equals(this._clbSheetSizes.Items[i].ToString(), label, StringComparison.OrdinalIgnoreCase))
                {
                    this._clbSheetSizes.SetItemChecked(i, true);
                    return;
                }
            }
            int idx = this._clbSheetSizes.Items.Add(label, true);
            this._clbSheetSizes.SelectedIndex = idx;
        }

        private List<SheetSizeOption> GetCheckedSheetSizes()
        {
            List<SheetSizeOption> list = new List<SheetSizeOption>();
            foreach (object item in this._clbSheetSizes.CheckedItems)
            {
                string s = (item ?? "").ToString();
                string[] parts = s.Split(new char[] { 'x', 'X', '×' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 2)
                {
                    double a, b;
                    if (double.TryParse(parts[0].Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out a) &&
                        double.TryParse(parts[1].Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out b) &&
                        a >= 100 && b >= 100)
                    {
                        list.Add(new SheetSizeOption(a, b));
                    }
                }
            }
            return list;
        }

        private void ShowPartsGallery(bool resetZoom)
        {
            List<PartItem> sel = GetHighlightedParts();
            PartItem hl = (sel.Count > 0) ? sel[0] : null;
            this._preview.SetPartsPreview(this._parts, hl, resetZoom);
            if (this._btnToggleGallery != null)
            {
                this._btnToggleGallery.Text = (this._lastResult != null && this._lastResult.TotalSheets > 0) ? "Xem sơ đồ phôi" : "Xem chi tiết";
            }
            int totalQty = 0;
            foreach (PartItem p in this._parts) totalQty += p.Quantity;
            this._lblBanner.Text = string.Format("XEM TRƯỚC CHI TIẾT: {0} mã ({1} chi tiết) — Bấm \"XẾP PHÔI && ĐẾM TẤM\" để xếp",
                this._parts.Count, totalQty);
        }

        private void UpdateNestingBanner()
        {
            if (this._lastResult == null) return;
            string multTag = (this._settings.SetMultiplier > 1)
                ? string.Format(" (×{0} bộ)", this._settings.SetMultiplier)
                : "";
            this._lblBanner.Text = string.Format("TỔNG CỘNG: {0} TẤM PHÔI{1}   |   {2}",
                this._lastResult.TotalSheets,
                multTag,
                this._lastResult.GetSummaryBreakdown());
        }

        private void MainForm_DragEnter(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                e.Effect = DragDropEffects.Copy;
            }
        }

        private void MainForm_DragDrop(object sender, DragEventArgs e)
        {
            string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files == null || files.Length == 0) return;
            List<string> valid = files.Where(f =>
            {
                if (Directory.Exists(f)) return true;
                string ext = Path.GetExtension(f).ToLowerInvariant();
                return ext == ".dxf" || ext == ".dwg" || ext == ".csv";
            }).ToList();
            if (valid.Count > 0)
            {
                LoadIncomingPaths(valid, this._parts.Count > 0);
            }
        }

        private void PollInboxRequests()
        {
            try
            {
                string inboxDir = Path.Combine(Path.GetTempPath(), "XepPhoi_Inbox");
                if (!Directory.Exists(inboxDir)) return;
                string[] files = Directory.GetFiles(inboxDir, "req_*.txt");
                if (files.Length == 0) return;
                Array.Sort(files);

                bool importedAny = false;
                foreach (string req in files)
                {
                    string targetPath = "";
                    try
                    {
                        targetPath = File.ReadAllText(req, System.Text.Encoding.UTF8).Trim().Trim('"');
                        File.Delete(req);
                    }
                    catch { }

                    if (!string.IsNullOrEmpty(targetPath) && File.Exists(targetPath))
                    {
                        LoadMultiPartFile(targetPath, true);
                        importedAny = true;
                    }
                }

                if (importedAny)
                {
                    if (this.WindowState == FormWindowState.Minimized)
                    {
                        this.WindowState = FormWindowState.Normal;
                    }
                    this.Activate();
                }
            }
            catch { }
        }

        private void ImportMultiPartFile()
        {
            OpenFileDialog dlg = new OpenFileDialog();
            dlg.Multiselect = false;
            dlg.Filter = "Bản vẽ CAD chứa nhiều chi tiết (*.dxf;*.dwg)|*.dxf;*.dwg|File DXF (*.dxf)|*.dxf|File DWG (*.dwg)|*.dwg";
            dlg.Title = "Chọn 1 file DXF/DWG chứa nhiều chi tiết để tự tách & gộp SL";
            if (dlg.ShowDialog() != DialogResult.OK) return;
            LoadMultiPartFile(dlg.FileName, this._parts.Count > 0);
        }

        private void LoadMultiPartFile(string filePath, bool append)
        {
            LoadMultiPartFile(filePath, append, false);
        }

        private void LoadMultiPartFile(string filePath, bool append, bool fromCadClipboard)
        {
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath)) return;

            string targetDxf = filePath;
            double dwgHintScale = 1.0;
            bool dwgImpHint = false;
            if (fromCadClipboard)
            {
                dwgHintScale = DwgConverter.GetActiveCadUnitScale(out dwgImpHint);
            }

            List<string> errors = new List<string>();
            if (Path.GetExtension(filePath).Equals(".dwg", StringComparison.OrdinalIgnoreCase))
            {
                DwgConversionResult conv = DwgConverter.ConvertBatch(new List<string> { filePath });
                double mappedScale;
                if (conv.DwgUnitScaleMap.TryGetValue(filePath, out mappedScale))
                {
                    if (mappedScale > 1.01) dwgHintScale = mappedScale;
                    else if (mappedScale < -1.0) dwgImpHint = true;
                }
                string tmpDxf;
                if (conv.DwgToDxfMap.TryGetValue(filePath, out tmpDxf) && File.Exists(tmpDxf))
                {
                    targetDxf = tmpDxf;
                }
                else
                {
                    errors.AddRange(conv.Errors);
                    if (errors.Count > 0)
                    {
                        MessageBox.Show(string.Join("\r\n", errors.Take(6).ToArray()), "Lỗi đọc file DWG", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                    return;
                }
            }

            try
            {
                List<PartItem> extracted = DxfParser.ParseMultiParts(targetDxf, "CT", 0, true, dwgHintScale, dwgImpHint);
                if (extracted.Count == 0)
                {
                    DxfGeometry diag = DxfParser.ParseGeometry(targetDxf, null, dwgHintScale, dwgImpHint);
                    int rawEnts = diag.Lines.Count + diag.Arcs.Count + diag.Circles.Count + diag.Polylines.Count +
                        diag.MarkingLines.Count + diag.MarkingArcs.Count + diag.MarkingCircles.Count + diag.MarkingPolylines.Count;
                    MessageBox.Show(
                        string.Format("Không tìm thấy chi tiết nào trong bản vẽ đã chọn.\r\n(Kiểm tra DXF: {0} nét, kích thước {1:0.#}×{2:0.#} mm — lưu ý chỉ hỗ trợ nét 2D trong Model Space).",
                            rawEnts, diag.Width, diag.Height),
                        "Tách nhiều chi tiết", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                PushUndoState();
                if (!append) this._parts.Clear();
                HashSet<string> existingNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (PartItem ep in this._parts)
                {
                    if (!string.IsNullOrEmpty(ep.Name)) existingNames.Add(ep.Name.Trim());
                }
                int nextCtNum = 1;
                foreach (PartItem p in extracted)
                {
                    if (append && !string.IsNullOrEmpty(p.Name) &&
                        p.Name.StartsWith("CT_", StringComparison.OrdinalIgnoreCase) &&
                        existingNames.Contains(p.Name.Trim()))
                    {
                        while (existingNames.Contains(string.Format("CT_{0:00}", nextCtNum)))
                        {
                            nextCtNum++;
                        }
                        p.Name = string.Format("CT_{0:00}", nextCtNum);
                        nextCtNum++;
                    }
                    if (!string.IsNullOrEmpty(p.Name)) existingNames.Add(p.Name.Trim());
                    p.SourcePath = filePath;
                    this._parts.Add(p);
                }

                RefreshPartsGrid();
                if (this._lastResult == null || this._preview.IsPartGalleryMode) ShowPartsGallery(true);
                else
                {
                    int totalQty = 0;
                    foreach (PartItem p in extracted) totalQty += p.Quantity;
                    this._lblBanner.Text = string.Format("ĐÃ NẠP THÊM: {0} mã ({1} chi tiết) — Bấm \"XẾP PHÔI && ĐẾM TẤM\" để cập nhật", extracted.Count, totalQty);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("Lỗi tách chi tiết: " + ex.Message, "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void ImportFiles(bool append)
        {
            OpenFileDialog dlg = new OpenFileDialog();
            dlg.Multiselect = true;
            dlg.Filter = "Bản vẽ & Danh sách (*.dxf;*.dwg;*.csv)|*.dxf;*.dwg;*.csv|File DXF (*.dxf)|*.dxf|File DWG (*.dwg)|*.dwg|Danh sách Xếp Phôi (*.csv)|*.csv|Tất cả (*.*)|*.*";
            dlg.Title = append ? "Chọn thêm file DXF/DWG/CSV" : "Chọn file DXF/DWG/CSV";
            if (dlg.ShowDialog() != DialogResult.OK) return;
            LoadIncomingPaths(dlg.FileNames.ToList(), append);
        }

        private void LoadIncomingPaths(List<string> inputs, bool append)
        {
            if (inputs == null || inputs.Count == 0) return;
            List<string> directFiles = new List<string>();
            bool curAppend = append;

            foreach (string raw in inputs)
            {
                if (string.IsNullOrEmpty(raw)) continue;
                string item = raw.Trim().Trim('"');
                if (Directory.Exists(item))
                {
                    string csv = Path.Combine(item, "xep_phoi_list.csv");
                    if (File.Exists(csv))
                    {
                        LoadFromManifestCsv(csv, curAppend);
                        curAppend = true;
                    }
                    else
                    {
                        List<string> found = Directory.GetFiles(item, "*.*", SearchOption.AllDirectories)
                            .Where(f =>
                            {
                                string ext = Path.GetExtension(f).ToLowerInvariant();
                                if (ext != ".dxf" && ext != ".dwg") return false;
                                string fn = Path.GetFileNameWithoutExtension(f);
                                return !fn.EndsWith("_TOTAL", StringComparison.OrdinalIgnoreCase);
                            })
                            .ToList();
                        directFiles.AddRange(found);
                    }
                }
                else if (File.Exists(item))
                {
                    string ext = Path.GetExtension(item).ToLowerInvariant();
                    if (ext == ".csv")
                    {
                        LoadFromManifestCsv(item, curAppend);
                        curAppend = true;
                    }
                    else if (ext == ".dxf" || ext == ".dwg")
                    {
                        directFiles.Add(item);
                    }
                }
            }

            if (directFiles.Count > 0)
            {
                LoadFilePaths(directFiles, curAppend);
            }
        }

        private void LoadFromManifestCsv(string csvPath, bool append)
        {
            List<string[]> rows = ParseCsvRows(csvPath);
            if (rows.Count == 0) return;

            PushUndoState();
            if (!append) this._parts.Clear();

            string baseDir = Path.GetDirectoryName(csvPath) ?? "";
            List<string> resolvedPaths = new List<string>();
            List<string> names = new List<string>();
            List<string> materials = new List<string>();
            List<double> thicknesses = new List<double>();
            List<int> quantities = new List<int>();
            List<string> dwgToConvert = new List<string>();

            for (int r = 0; r < rows.Count; r++)
            {
                string[] cols = rows[r];
                if (cols.Length == 0) continue;
                string fPath = (cols[0] ?? "").Trim();
                if (r == 0 && fPath.Equals("FilePath", StringComparison.OrdinalIgnoreCase)) continue;
                if (string.IsNullOrEmpty(fPath)) continue;
                if (!Path.IsPathRooted(fPath) && !string.IsNullOrEmpty(baseDir))
                {
                    fPath = Path.Combine(baseDir, fPath);
                }
                if (!File.Exists(fPath)) continue;

                string pName = (cols.Length > 1 && !string.IsNullOrEmpty(cols[1].Trim())) ? cols[1].Trim() : Path.GetFileNameWithoutExtension(fPath);
                string pMat = (cols.Length > 2) ? cols[2].Trim() : "";
                double pThk = (cols.Length > 3) ? ParseDbl(cols[3]) : -1;
                int pQty = 1;
                if (cols.Length > 4)
                {
                    int q;
                    if (int.TryParse(cols[4].Trim(), out q) && q > 0) pQty = q;
                }

                resolvedPaths.Add(fPath);
                names.Add(pName);
                materials.Add(pMat);
                thicknesses.Add(pThk);
                quantities.Add(pQty);

                if (Path.GetExtension(fPath).Equals(".dwg", StringComparison.OrdinalIgnoreCase))
                {
                    dwgToConvert.Add(fPath);
                }
            }

            DwgConversionResult conv = (dwgToConvert.Count > 0) ? DwgConverter.ConvertBatch(dwgToConvert) : null;
            List<string> errors = new List<string>();

            for (int i = 0; i < resolvedPaths.Count; i++)
            {
                string fPath = resolvedPaths[i];
                string parseTarget = fPath;
                if (Path.GetExtension(fPath).Equals(".dwg", StringComparison.OrdinalIgnoreCase))
                {
                    string tmpDxf = null;
                    if (conv == null || !conv.DwgToDxfMap.TryGetValue(fPath, out tmpDxf) || !File.Exists(tmpDxf))
                    {
                        continue;
                    }
                    parseTarget = tmpDxf;
                }

                try
                {
                    double hScale = 1.0;
                    bool hImp = false;
                    if (conv != null && Path.GetExtension(fPath).Equals(".dwg", StringComparison.OrdinalIgnoreCase))
                    {
                        double mappedScale;
                        if (conv.DwgUnitScaleMap.TryGetValue(fPath, out mappedScale))
                        {
                            if (mappedScale > 1.01) hScale = mappedScale;
                            else if (mappedScale < -1.0) hImp = true;
                        }
                    }
                    PartItem p = DxfParser.ParseFile(parseTarget, hScale, hImp);
                    p.SourcePath = fPath;
                    p.Name = names[i];
                    if (!string.IsNullOrEmpty(materials[i])) p.Material = materials[i];
                    if (thicknesses[i] >= 0) p.Thickness = thicknesses[i];
                    p.Quantity = quantities[i];

                    string foldMat;
                    double foldThk;
                    if (DxfParser.TryParseParentFolder(fPath, out foldMat, out foldThk))
                    {
                        if (string.IsNullOrEmpty(p.Material) && !string.IsNullOrEmpty(foldMat)) p.Material = foldMat;
                        if (p.Thickness <= 0 && foldThk > 0) p.Thickness = foldThk;
                    }
                    this._parts.Add(p);
                }
                catch (Exception ex)
                {
                    errors.Add(Path.GetFileName(fPath) + ": " + ex.Message);
                }
            }

            if (conv != null && conv.Errors != null) errors.AddRange(conv.Errors);

            RefreshPartsGrid();
            if (this._lastResult == null || this._preview.IsPartGalleryMode) ShowPartsGallery(true);
            if (errors.Count > 0)
            {
                MessageBox.Show(string.Join("\r\n", errors.Take(8).ToArray()), "Thông báo nạp danh sách", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        public static List<string[]> ParseCsvRows(string filePath)
        {
            List<string[]> rows = new List<string[]>();
            if (!File.Exists(filePath)) return rows;
            string text = File.ReadAllText(filePath, System.Text.Encoding.UTF8);
            List<string> curRow = new List<string>();
            System.Text.StringBuilder field = new System.Text.StringBuilder();
            bool inQuotes = false;

            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (inQuotes)
                {
                    if (c == '"')
                    {
                        if (i + 1 < text.Length && text[i + 1] == '"')
                        {
                            field.Append('"');
                            i++;
                        }
                        else
                        {
                            inQuotes = false;
                        }
                    }
                    else
                    {
                        field.Append(c);
                    }
                }
                else
                {
                    if (c == '"')
                    {
                        inQuotes = true;
                    }
                    else if (c == ',')
                    {
                        curRow.Add(field.ToString());
                        field.Length = 0;
                    }
                    else if (c == '\r' || c == '\n')
                    {
                        if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                        curRow.Add(field.ToString());
                        field.Length = 0;
                        if (curRow.Count > 1 || (curRow.Count == 1 && curRow[0].Length > 0))
                        {
                            rows.Add(curRow.ToArray());
                        }
                        curRow.Clear();
                    }
                    else
                    {
                        field.Append(c);
                    }
                }
            }
            if (field.Length > 0 || curRow.Count > 0)
            {
                curRow.Add(field.ToString());
                rows.Add(curRow.ToArray());
            }
            return rows;
        }

        private void LoadFilePaths(List<string> paths, bool append)
        {
            if (paths != null && paths.Count > 0) PushUndoState();
            if (!append) this._parts.Clear();

            List<string> dxfFiles = new List<string>();
            List<string> dwgFiles = new List<string>();
            foreach (string f in paths)
            {
                string ext = Path.GetExtension(f).ToLowerInvariant();
                if (ext == ".dwg") dwgFiles.Add(f);
                else if (ext == ".dxf") dxfFiles.Add(f);
            }

            List<string> errors = new List<string>();
            foreach (string df in dxfFiles)
            {
                try
                {
                    this._parts.Add(DxfParser.ParseFile(df));
                }
                catch (Exception ex)
                {
                    errors.Add(Path.GetFileName(df) + ": " + ex.Message);
                }
            }

            if (dwgFiles.Count > 0)
            {
                DwgConversionResult conv = DwgConverter.ConvertBatch(dwgFiles);
                foreach (string dwg in dwgFiles)
                {
                    string tmpDxf;
                    if (conv.DwgToDxfMap.TryGetValue(dwg, out tmpDxf) && File.Exists(tmpDxf))
                    {
                        try
                        {
                            double hScale = 1.0;
                            bool hImp = false;
                            double mappedScale;
                            if (conv.DwgUnitScaleMap.TryGetValue(dwg, out mappedScale))
                            {
                                if (mappedScale > 1.01) hScale = mappedScale;
                                else if (mappedScale < -1.0) hImp = true;
                            }
                            PartItem p = DxfParser.ParseFile(tmpDxf, hScale, hImp);
                            p.SourcePath = dwg;
                            p.Name = Path.GetFileNameWithoutExtension(dwg);
                            string parsedMat;
                            double thk;
                            if (DxfParser.TryParseParentFolder(dwg, out parsedMat, out thk))
                            {
                                if (string.IsNullOrEmpty(p.Material) && !string.IsNullOrEmpty(parsedMat)) p.Material = parsedMat;
                                if (thk > 0) p.Thickness = thk;
                            }
                            this._parts.Add(p);
                        }
                        catch (Exception ex)
                        {
                            errors.Add(Path.GetFileName(dwg) + ": " + ex.Message);
                        }
                    }
                }
                errors.AddRange(conv.Errors);
            }

            RefreshPartsGrid();
            if (this._lastResult == null || this._preview.IsPartGalleryMode) ShowPartsGallery(true);
            if (errors.Count > 0)
            {
                MessageBox.Show(string.Join("\r\n", errors.Take(8).ToArray()), "Thông báo nạp file", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void AddManualPart()
        {
            Form dlg = new Form();
            dlg.Text = "Thêm nhanh chi tiết hình chữ nhật";
            dlg.Size = new Size(340, 250);
            dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
            dlg.MaximizeBox = false;
            dlg.MinimizeBox = false;
            dlg.StartPosition = FormStartPosition.CenterParent;
            dlg.Font = new Font("Segoe UI", 9f);

            AddLabel(dlg, "Tên chi tiết:", 18, 22, 100);
            TextBox txtName = new TextBox();
            txtName.Text = "Tam_" + (this._parts.Count + 1).ToString();
            txtName.Location = new Point(126, 19);
            txtName.Size = new Size(180, 23);

            AddLabel(dlg, "Độ dày (mm):", 18, 56, 100);
            NumericUpDown numT = CreateNum(126, 53, 180, 0, 500, 10, 1);

            AddLabel(dlg, "Dài (mm):", 18, 90, 100);
            NumericUpDown numL = CreateNum(126, 87, 180, 1, 100000, 800, 1);

            AddLabel(dlg, "Rộng (mm):", 18, 124, 100);
            NumericUpDown numW = CreateNum(126, 121, 180, 1, 50000, 400, 1);

            AddLabel(dlg, "Số lượng:", 18, 158, 100);
            NumericUpDown numQ = CreateNum(126, 155, 180, 1, 10000, 2, 0);

            Button btnOk = new Button();
            btnOk.Text = "Thêm";
            btnOk.DialogResult = DialogResult.OK;
            btnOk.Location = new Point(126, 190);
            btnOk.Size = new Size(86, 28);
            btnOk.BackColor = Color.FromArgb(28, 145, 72);
            btnOk.ForeColor = Color.White;
            btnOk.FlatStyle = FlatStyle.Flat;

            Button btnCancel = new Button();
            btnCancel.Text = "Hủy";
            btnCancel.DialogResult = DialogResult.Cancel;
            btnCancel.Location = new Point(220, 190);
            btnCancel.Size = new Size(86, 28);

            dlg.Controls.Add(txtName);
            dlg.Controls.Add(numT);
            dlg.Controls.Add(numL);
            dlg.Controls.Add(numW);
            dlg.Controls.Add(numQ);
            dlg.Controls.Add(btnOk);
            dlg.Controls.Add(btnCancel);
            dlg.AcceptButton = btnOk;
            dlg.CancelButton = btnCancel;

            if (dlg.ShowDialog(this) == DialogResult.OK)
            {
                PushUndoState();
                PartItem p = PartItem.CreateManual(
                    txtName.Text.Trim(),
                    (double)numT.Value,
                    (double)numL.Value,
                    (double)numW.Value,
                    (int)numQ.Value);
                this._parts.Add(p);
                RefreshPartsGrid();
                if (this._lastResult == null || this._preview.IsPartGalleryMode) ShowPartsGallery(true);
            }
        }

        private void DeleteSelectedPart()
        {
            List<PartItem> toRemove = GetHighlightedParts();
            if (toRemove.Count == 0) return;
            PushUndoState();
            foreach (PartItem p in toRemove) this._parts.Remove(p);
            RefreshPartsGrid();
            if (this._lastResult == null || this._preview.IsPartGalleryMode) ShowPartsGallery(true);
        }

        private List<PartItem> GetHighlightedParts()
        {
            List<PartItem> list = new List<PartItem>();
            foreach (DataGridViewRow row in this._dgvParts.SelectedRows)
            {
                PartItem p = row.Tag as PartItem;
                if (p != null && !list.Contains(p)) list.Add(p);
            }
            foreach (DataGridViewCell cell in this._dgvParts.SelectedCells)
            {
                if (cell.OwningRow != null)
                {
                    PartItem p = cell.OwningRow.Tag as PartItem;
                    if (p != null && !list.Contains(p)) list.Add(p);
                }
            }
            return list;
        }

        private void ApplyBulkThickness(double newThickness)
        {
            List<PartItem> targets = GetHighlightedParts();
            if (targets.Count == 0)
            {
                MessageBox.Show("Hãy bôi đen ít nhất 1 dòng trong bảng trước.", "Đặt Độ dày hàng loạt", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            PushUndoState();
            foreach (PartItem p in targets)
            {
                p.Thickness = Math.Max(0, newThickness);
            }
            RefreshPartsGridKeepSelection(targets);
        }

        private void ApplyBulkScale(double factor)
        {
            List<PartItem> targets = GetHighlightedParts();
            if (targets.Count == 0)
            {
                MessageBox.Show("Hãy bôi đen ít nhất 1 dòng trong bảng trước.", "Quy đổi đơn vị", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            bool toMm = factor > 1.0;
            List<PartItem> todo = new List<PartItem>();
            foreach (PartItem p in targets)
            {
                // Inch->mm chi ap dung 1 lan; mm->Inch chi de tra lai dong da doi
                if (toMm && !p.InchConverted) todo.Add(p);
                else if (!toMm && p.InchConverted) todo.Add(p);
            }
            if (todo.Count == 0)
            {
                MessageBox.Show(toMm
                    ? "Các dòng đã chọn đã được đổi Inch → mm rồi (không nhân thêm lần nữa)."
                    : "Các dòng đã chọn chưa từng đổi Inch → mm nên không cần đổi ngược.",
                    "Quy đổi đơn vị", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            PushUndoState();
            foreach (PartItem p in todo)
            {
                p.InchConverted = toMm;
                if (p.Geometry != null)
                {
                    DxfGeometry scaledGeom = p.Geometry.Clone();
                    scaledGeom.Scale(factor);
                    p.Geometry = scaledGeom;
                    p.Length = Math.Round(Math.Max(p.Geometry.Width, p.Geometry.Height), 1);
                    p.Width = Math.Round(Math.Min(p.Geometry.Width, p.Geometry.Height), 1);
                }
                else
                {
                    p.Length = Math.Round(p.Length * factor, 1);
                    p.Width = Math.Round(p.Width * factor, 1);
                }
            }
            RefreshPartsGridKeepSelection(targets);
            if (this._lastResult == null || this._preview.IsPartGalleryMode) ShowPartsGallery(true);
        }

        private void ApplyBulkQuantity(int newQty)
        {
            List<PartItem> targets = GetHighlightedParts();
            if (targets.Count == 0)
            {
                MessageBox.Show("Hãy bôi đen ít nhất 1 dòng trong bảng trước.", "Đổi Số lượng hàng loạt", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            PushUndoState();
            foreach (PartItem p in targets)
            {
                p.Quantity = Math.Max(0, newQty);
            }
            RefreshPartsGridKeepSelection(targets);
        }

        private void ConfigureGroupSheetSizes()
        {
            List<PartItem> hl = GetHighlightedParts();
            if (hl.Count == 0)
            {
                MessageBox.Show("Hãy bấm chọn 1 chi tiết thuộc nhóm Vật liệu + Độ dày muốn đặt khổ riêng.",
                    "Khổ riêng theo nhóm", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            string grpLabel = NestedSheet.FormatGroupLabel(hl[0].Material, hl[0].Thickness);

            Form dlg = new Form();
            dlg.Text = "Khổ phôi riêng cho nhóm: " + grpLabel;
            dlg.Size = new Size(340, 290);
            dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
            dlg.MaximizeBox = false;
            dlg.MinimizeBox = false;
            dlg.StartPosition = FormStartPosition.CenterParent;

            Label lbl = new Label();
            lbl.Text = "Tick chọn các khổ phôi áp dụng riêng cho nhóm " + grpLabel + ":";
            lbl.Location = new Point(14, 12);
            lbl.Size = new Size(300, 32);

            CheckedListBox clb = new CheckedListBox();
            clb.CheckOnClick = true;
            clb.Location = new Point(14, 48);
            clb.Size = new Size(296, 148);

            List<SheetSizeOption> curOverride = null;
            this._groupSheetOverrides.TryGetValue(grpLabel, out curOverride);
            HashSet<string> preChecked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (curOverride != null && curOverride.Count > 0)
            {
                foreach (SheetSizeOption o in curOverride) preChecked.Add(o.ToString());
            }
            else
            {
                foreach (object item in this._clbSheetSizes.CheckedItems)
                {
                    if (item != null) preChecked.Add(item.ToString());
                }
            }

            foreach (object item in this._clbSheetSizes.Items)
            {
                if (item == null) continue;
                string txt = item.ToString();
                clb.Items.Add(txt, preChecked.Contains(txt));
            }

            Button btnOk = new Button();
            btnOk.Text = "Áp dụng";
            btnOk.DialogResult = DialogResult.OK;
            btnOk.Location = new Point(134, 210);
            btnOk.Size = new Size(84, 28);
            btnOk.BackColor = Color.FromArgb(28, 145, 72);
            btnOk.ForeColor = Color.White;
            btnOk.FlatStyle = FlatStyle.Flat;

            Button btnCancel = new Button();
            btnCancel.Text = "Hủy";
            btnCancel.DialogResult = DialogResult.Cancel;
            btnCancel.Location = new Point(226, 210);
            btnCancel.Size = new Size(84, 28);

            dlg.Controls.Add(lbl);
            dlg.Controls.Add(clb);
            dlg.Controls.Add(btnOk);
            dlg.Controls.Add(btnCancel);
            dlg.AcceptButton = btnOk;
            dlg.CancelButton = btnCancel;

            if (dlg.ShowDialog(this) == DialogResult.OK)
            {
                List<SheetSizeOption> chosen = new List<SheetSizeOption>();
                foreach (object item in clb.CheckedItems)
                {
                    SheetSizeOption opt;
                    if (TryParseSheetSizeLabel((item ?? "").ToString(), out opt))
                    {
                        chosen.Add(opt);
                    }
                }
                if (chosen.Count > 0)
                {
                    this._groupSheetOverrides[grpLabel] = chosen;
                    this._lblBanner.Text = string.Format("ĐÃ GÁN KHỔ RIÊNG CHO [{0}]: {1} — Bấm \"XẾP PHÔI && ĐẾM TẤM\"",
                        grpLabel, string.Join(", ", chosen.Select(s => s.ToString()).ToArray()));
                }
            }
        }

        private void ClearGroupSheetSizes()
        {
            List<PartItem> hl = GetHighlightedParts();
            if (hl.Count == 0) return;
            string grpLabel = NestedSheet.FormatGroupLabel(hl[0].Material, hl[0].Thickness);
            if (this._groupSheetOverrides.Remove(grpLabel))
            {
                this._lblBanner.Text = string.Format("ĐÃ XÓA KHỔ RIÊNG CỦA [{0}] (dùng chung danh sách khổ phôi)", grpLabel);
            }
        }

        private static bool TryParseSheetSizeLabel(string s, out SheetSizeOption opt)
        {
            opt = null;
            if (string.IsNullOrEmpty(s)) return false;
            string[] parts = s.Split(new char[] { 'x', 'X', '×' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2)
            {
                double a, b;
                if (double.TryParse(parts[0].Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out a) &&
                    double.TryParse(parts[1].Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out b) &&
                    a >= 100 && b >= 100)
                {
                    opt = new SheetSizeOption(a, b);
                    return true;
                }
            }
            return false;
        }

        private void RefreshPartsGridKeepSelection(List<PartItem> keepSelected)
        {
            RefreshPartsGrid();
            if (keepSelected == null || keepSelected.Count == 0) return;
            this._dgvParts.ClearSelection();
            foreach (DataGridViewRow row in this._dgvParts.Rows)
            {
                PartItem p = row.Tag as PartItem;
                if (p != null && keepSelected.Contains(p))
                {
                    row.Cells[3].Selected = true;
                }
            }
        }

        private bool PromptNumber(string title, string labelText, decimal defaultVal, int decimals, decimal min, decimal max, out decimal result)
        {
            result = defaultVal;
            Form dlg = new Form();
            dlg.Text = title;
            dlg.Size = new Size(300, 145);
            dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
            dlg.MaximizeBox = false;
            dlg.MinimizeBox = false;
            dlg.StartPosition = FormStartPosition.CenterParent;
            dlg.Font = new Font("Segoe UI", 9f);

            AddLabel(dlg, labelText, 16, 22, 130);
            NumericUpDown num = CreateNum(150, 19, 118, min, max, Math.Max(min, Math.Min(max, defaultVal)), decimals);

            Button btnOk = new Button();
            btnOk.Text = "Áp dụng";
            btnOk.DialogResult = DialogResult.OK;
            btnOk.Location = new Point(98, 66);
            btnOk.Size = new Size(84, 28);
            btnOk.BackColor = Color.FromArgb(28, 145, 72);
            btnOk.ForeColor = Color.White;
            btnOk.FlatStyle = FlatStyle.Flat;

            Button btnCancel = new Button();
            btnCancel.Text = "Hủy";
            btnCancel.DialogResult = DialogResult.Cancel;
            btnCancel.Location = new Point(188, 66);
            btnCancel.Size = new Size(80, 28);

            dlg.Controls.Add(num);
            dlg.Controls.Add(btnOk);
            dlg.Controls.Add(btnCancel);
            dlg.AcceptButton = btnOk;
            dlg.CancelButton = btnCancel;

            if (dlg.ShowDialog(this) == DialogResult.OK)
            {
                result = num.Value;
                return true;
            }
            return false;
        }

        private void ClearAllParts()
        {
            if (this._parts.Count == 0) return;
            if (MessageBox.Show("Xóa toàn bộ danh sách chi tiết?", "Xác nhận", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
            {
                PushUndoState();
                this._parts.Clear();
                this._lastResult = null;
                RefreshPartsGrid();
                this._lblBanner.Text = "TỔNG CỘNG: 0 TẤM PHÔI   |   Chưa xếp phôi";
                this._preview.SetData(null, "Tất cả");
            }
        }

        private void RunNesting()
        {
            if (this._isNestingRunning) return;

            if (this._parts.Count == 0)
            {
                MessageBox.Show("Chưa có chi tiết nào. Hãy chọn file DXF/DWG hoặc bấm \"+ Nhập tay\".", "Xếp phôi", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            List<SheetSizeOption> checkedSizes = GetCheckedSheetSizes();
            if (checkedSizes.Count == 0)
            {
                MessageBox.Show("Hãy tick chọn ít nhất 1 khổ phôi trong nhóm \"2. Khổ phôi & thông số cắt\".",
                    "Xếp phôi", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            this._settings.AllowedSheetSizes = checkedSizes;
            this._settings.SheetLength = checkedSizes[0].Length;
            this._settings.SheetWidth = checkedSizes[0].Width;
            this._settings.Kerf = (double)this._numKerf.Value;
            this._settings.EdgeMargin = (double)this._numMargin.Value;
            this._settings.SetMultiplier = (int)this._numSets.Value;
            int rotIdx = this._cboRotStep.SelectedIndex;
            this._settings.RotationStepDeg = (rotIdx == 0) ? 90 : (rotIdx == 1) ? 45 : (rotIdx == 3) ? 5 : 15;

            List<PartItem> partsSnap = new List<PartItem>(this._parts);
            NestingSettings runSettings = new NestingSettings();
            runSettings.SheetLength = this._settings.SheetLength;
            runSettings.SheetWidth = this._settings.SheetWidth;
            runSettings.AllowedSheetSizes = new List<SheetSizeOption>(checkedSizes);
            runSettings.Kerf = this._settings.Kerf;
            runSettings.EdgeMargin = this._settings.EdgeMargin;
            runSettings.SetMultiplier = this._settings.SetMultiplier;
            runSettings.RotationStepDeg = this._settings.RotationStepDeg;
            runSettings.GroupSheetSizes = new Dictionary<string, List<SheetSizeOption>>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, List<SheetSizeOption>> kv in this._groupSheetOverrides)
            {
                if (kv.Value != null && kv.Value.Count > 0)
                {
                    runSettings.GroupSheetSizes[kv.Key] = new List<SheetSizeOption>(kv.Value);
                }
            }

            this._isNestingRunning = true;
            if (this._btnNest != null)
            {
                this._btnNest.Enabled = false;
                this._btnNest.Text = "Đang xếp phôi...";
            }
            this._lblBanner.Text = "ĐANG XẾP PHÔI... Vui lòng chờ trong giây lát";
            this.Cursor = Cursors.WaitCursor;

            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                NestingResult res = null;
                Exception err = null;
                try
                {
                    res = NestingEngine.Run(partsSnap, runSettings);
                }
                catch (Exception ex)
                {
                    err = ex;
                }

                try
                {
                    if (!this.IsDisposed)
                    {
                        this.BeginInvoke((MethodInvoker)delegate
                        {
                            this._isNestingRunning = false;
                            if (this._btnNest != null)
                            {
                                this._btnNest.Enabled = true;
                                this._btnNest.Text = "XẾP PHÔI && ĐẾM TẤM";
                            }
                            this.Cursor = Cursors.Default;

                            if (err != null)
                            {
                                MessageBox.Show("Lỗi xếp phôi: " + err.Message, "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
                                return;
                            }

                            this._lastResult = res;
                            if (this._lastResult == null || this._lastResult.TotalSheets == 0)
                            {
                                this._lblBanner.Text = "TỔNG CỘNG: 0 TẤM PHÔI   |   Không có chi tiết được xếp";
                                MessageBox.Show("Không có chi tiết nào được chọn (hoặc SL = 0).", "Xếp phôi", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                                return;
                            }

                            UpdateNestingBanner();
                            if (this._btnToggleGallery != null) this._btnToggleGallery.Text = "Xem chi tiết";

                            this._suppressEvents = true;
                            this._cboFilter.Items.Clear();
                            this._cboFilter.Items.Add("Tất cả");
                            foreach (string lbl in this._lastResult.Sheets
                                .Select(s => NestedSheet.FormatGroupLabel(s.Material, s.Thickness))
                                .Distinct())
                            {
                                this._cboFilter.Items.Add(lbl);
                            }
                            this._cboFilter.SelectedIndex = 0;
                            this._suppressEvents = false;

                            this._preview.SetData(this._lastResult, "Tất cả");

                            if (this._lastResult.Warnings.Count > 0)
                            {
                                MessageBox.Show(string.Join("\r\n", this._lastResult.Warnings.Take(6).ToArray()),
                                    "Lưu ý kích thước", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                            }
                        });
                    }
                }
                catch { }
            });
        }

        private void ExportDxf()
        {
            if (this._lastResult == null || this._lastResult.TotalSheets == 0)
            {
                MessageBox.Show("Chưa có sơ đồ xếp phôi. Hãy bấm \"XẾP PHÔI & ĐẾM TẤM\" trước.", "Xuất DXF", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            SaveFileDialog sfd = new SaveFileDialog();
            sfd.Filter = "File DXF (*.dxf)|*.dxf";
            sfd.FileName = "SO_DO_XEP_PHOI.dxf";
            sfd.OverwritePrompt = true;
            if (sfd.ShowDialog() != DialogResult.OK) return;

            try
            {
                DxfWriter.SaveNestingDxf(sfd.FileName, this._lastResult);
                MessageBox.Show("Đã xuất file DXF thành công:\r\n" + sfd.FileName, "Xuất DXF", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Lỗi xuất DXF: " + ex.Message, "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void RefreshPartsGrid()
        {
            this._suppressEvents = true;
            this._dgvParts.Rows.Clear();
            foreach (PartItem p in this._parts)
            {
                int rIdx = this._dgvParts.Rows.Add(
                    p.Selected,
                    p.Name,
                    p.Material ?? "",
                    NestedSheet.FormatThickness(p.Thickness),
                    p.Length.ToString("0.#", CultureInfo.InvariantCulture),
                    p.Width.ToString("0.#", CultureInfo.InvariantCulture),
                    p.Quantity
                );
                DataGridViewRow row = this._dgvParts.Rows[rIdx];
                row.Tag = p;
                row.Cells[4].ReadOnly = !p.IsManual;
                row.Cells[5].ReadOnly = !p.IsManual;
            }
            this._suppressEvents = false;
        }

        private void DgvParts_CellValueChanged(object sender, DataGridViewCellEventArgs e)
        {
            if (this._suppressEvents || e.RowIndex < 0) return;
            DataGridViewRow row = this._dgvParts.Rows[e.RowIndex];
            PartItem p = row.Tag as PartItem;
            if (p == null) return;

            if (this._pendingCellEditSnap != null)
            {
                PushSnapshotObject(this._pendingCellEditSnap);
                this._pendingCellEditSnap = null;
            }
            else
            {
                PushUndoState();
            }

            try
            {
                if (e.ColumnIndex == 0)
                {
                    p.Selected = Convert.ToBoolean(row.Cells[0].Value);
                }
                else if (e.ColumnIndex == 1)
                {
                    string name = (row.Cells[1].Value ?? "").ToString().Trim();
                    if (!string.IsNullOrEmpty(name)) p.Name = name;
                }
                else if (e.ColumnIndex == 2)
                {
                    string mat = (row.Cells[2].Value ?? "").ToString().Trim();
                    if (this._bulkEditTargets != null && this._bulkEditCol == 2 && this._bulkEditTargets.Count > 1)
                    {
                        this._suppressEvents = true;
                        foreach (PartItem target in this._bulkEditTargets)
                        {
                            target.Material = mat;
                        }
                        foreach (DataGridViewRow r in this._dgvParts.Rows)
                        {
                            PartItem rp = r.Tag as PartItem;
                            if (rp != null && this._bulkEditTargets.Contains(rp))
                            {
                                r.Cells[2].Value = mat;
                            }
                        }
                        this._suppressEvents = false;
                    }
                    else
                    {
                        p.Material = mat;
                    }
                    if (this._preview != null && this._preview.IsPartGalleryMode) ShowPartsGallery(false);
                }
                else if (e.ColumnIndex == 3)
                {
                    double t = ParseDbl(row.Cells[3].Value);
                    if (t >= 0)
                    {
                        if (this._bulkEditTargets != null && this._bulkEditCol == 3 && this._bulkEditTargets.Count > 1)
                        {
                            string fmt = NestedSheet.FormatThickness(t);
                            this._suppressEvents = true;
                            foreach (PartItem target in this._bulkEditTargets)
                            {
                                target.Thickness = t;
                            }
                            foreach (DataGridViewRow r in this._dgvParts.Rows)
                            {
                                PartItem rp = r.Tag as PartItem;
                                if (rp != null && this._bulkEditTargets.Contains(rp))
                                {
                                    r.Cells[3].Value = fmt;
                                }
                            }
                            this._suppressEvents = false;
                        }
                        else
                        {
                            p.Thickness = t;
                        }
                        if (this._preview != null && this._preview.IsPartGalleryMode) ShowPartsGallery(false);
                    }
                }
                else if (e.ColumnIndex == 4 && p.IsManual)
                {
                    double l = ParseDbl(row.Cells[4].Value);
                    if (l > 0)
                    {
                        p.Length = l;
                        p.Geometry = DxfGeometry.CreateRectangle(p.Length, p.Width);
                    }
                }
                else if (e.ColumnIndex == 5 && p.IsManual)
                {
                    double w = ParseDbl(row.Cells[5].Value);
                    if (w > 0)
                    {
                        p.Width = w;
                        p.Geometry = DxfGeometry.CreateRectangle(p.Length, p.Width);
                    }
                }
                else if (e.ColumnIndex == 6)
                {
                    int q;
                    if (int.TryParse((row.Cells[6].Value ?? "1").ToString(), out q) && q >= 0)
                    {
                        if (this._bulkEditTargets != null && this._bulkEditCol == 6 && this._bulkEditTargets.Count > 1)
                        {
                            this._suppressEvents = true;
                            foreach (PartItem target in this._bulkEditTargets)
                            {
                                target.Quantity = q;
                            }
                            foreach (DataGridViewRow r in this._dgvParts.Rows)
                            {
                                PartItem rp = r.Tag as PartItem;
                                if (rp != null && this._bulkEditTargets.Contains(rp))
                                {
                                    r.Cells[6].Value = q;
                                }
                            }
                            this._suppressEvents = false;
                        }
                        else
                        {
                            p.Quantity = q;
                        }
                        if (this._preview != null && this._preview.IsPartGalleryMode) ShowPartsGallery(false);
                    }
                }
            }
            catch { }
            finally
            {
                this._bulkEditTargets = null;
                this._bulkEditCol = -1;
            }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            bool editingText = (this.ActiveControl is TextBoxBase) || (this.ActiveControl is NumericUpDown) || this._dgvParts.IsCurrentCellInEditMode;
            if (!editingText)
            {
                if (keyData == (Keys.Control | Keys.Z))
                {
                    PerformUndo();
                    return true;
                }
                if (keyData == (Keys.Control | Keys.Y))
                {
                    PerformRedo();
                    return true;
                }
                if (keyData == (Keys.Control | Keys.V))
                {
                    if (TryPasteFromCadClipboard())
                    {
                        return true;
                    }
                    if (this._dgvParts.ContainsFocus)
                    {
                        PasteIntoGridCells();
                        return true;
                    }
                }
                if (this._dgvParts.ContainsFocus)
                {
                    if (keyData == (Keys.Control | Keys.C))
                    {
                        CopySelectedGridCells();
                        return true;
                    }
                }
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private bool TryPasteFromCadClipboard()
        {
            try
            {
                IDataObject data = Clipboard.GetDataObject();
                if (data == null) return false;

                string[] formats = data.GetFormats();
                bool triedDirect = false;
                if (formats != null)
                {
                    foreach (string fmt in formats)
                    {
                        if (string.IsNullOrEmpty(fmt)) continue;
                        string upper = fmt.ToUpperInvariant();
                        if (upper.Contains("AUTOCAD") || upper.Contains("INTELLICAD") ||
                            upper.Contains("CADIAN") || upper.Contains("ZWCAD") ||
                            upper.Contains("DWG") || upper.Contains("DXF"))
                        {
                            // Nhanh: nho CAD dang mo xuat thang cac net vua Ctrl+C (nhu lenh XP)
                            if (!triedDirect)
                            {
                                triedDirect = true;
                                string directDxf = null;
                                Cursor oldCur = this.Cursor;
                                try
                                {
                                    this.Cursor = Cursors.WaitCursor;
                                    directDxf = DwgConverter.TryExportCopiedFromActiveCad(10000);
                                }
                                catch { directDxf = null; }
                                finally { this.Cursor = oldCur; }
                                if (!string.IsNullOrEmpty(directDxf) && File.Exists(directDxf))
                                {
                                    LoadMultiPartFile(directDxf, this._parts.Count > 0, true);
                                    return true;
                                }
                            }

                            // Du phong: chuyen DWG trong clipboard bang CADian chay ngam
                            object raw = null;
                            try { raw = data.GetData(fmt); } catch { }
                            byte[] bytes = ExtractClipboardBytes(raw);
                            if (bytes != null && bytes.Length > 0)
                            {
                                string cadFile = TryExtractCadFileFromBytes(bytes);
                                if (!string.IsNullOrEmpty(cadFile) && File.Exists(cadFile))
                                {
                                    string ext = Path.GetExtension(cadFile);
                                    if (string.IsNullOrEmpty(ext)) ext = ".dwg";
                                    string localCopy = Path.Combine(Path.GetTempPath(), "XepPhoi_Clip_" + DateTime.UtcNow.Ticks + ext);
                                    File.Copy(cadFile, localCopy, true);
                                    LoadMultiPartFile(localCopy, this._parts.Count > 0, true);
                                    return true;
                                }
                            }
                        }
                    }
                }

                if (Clipboard.ContainsFileDropList())
                {
                    System.Collections.Specialized.StringCollection sc = Clipboard.GetFileDropList();
                    if (sc != null && sc.Count > 0)
                    {
                        List<string> paths = new List<string>();
                        foreach (string s in sc)
                        {
                            if (!string.IsNullOrEmpty(s)) paths.Add(s);
                        }
                        if (paths.Count == 1 && (paths[0].EndsWith(".dxf", StringComparison.OrdinalIgnoreCase) || paths[0].EndsWith(".dwg", StringComparison.OrdinalIgnoreCase)))
                        {
                            LoadMultiPartFile(paths[0], this._parts.Count > 0);
                            return true;
                        }
                        if (paths.Count > 1)
                        {
                            LoadIncomingPaths(paths, this._parts.Count > 0);
                            return true;
                        }
                    }
                }
            }
            catch { }
            return false;
        }

        private static byte[] ExtractClipboardBytes(object raw)
        {
            if (raw == null) return null;
            if (raw is byte[]) return (byte[])raw;
            MemoryStream ms = raw as MemoryStream;
            if (ms != null) return ms.ToArray();
            Stream st = raw as Stream;
            if (st != null)
            {
                using (MemoryStream copy = new MemoryStream())
                {
                    byte[] buf = new byte[4096];
                    int read;
                    while ((read = st.Read(buf, 0, buf.Length)) > 0) copy.Write(buf, 0, read);
                    return copy.ToArray();
                }
            }
            string str = raw as string;
            if (!string.IsNullOrEmpty(str)) return System.Text.Encoding.Unicode.GetBytes(str);
            return null;
        }

        private static string TryExtractCadFileFromBytes(byte[] bytes)
        {
            if (bytes == null || bytes.Length < 6) return "";

            // Raw DWG header ("AC10xx") embedded directly in clipboard stream
            if (bytes[0] == 'A' && bytes[1] == 'C' && bytes[2] == '1' && bytes[3] == '0')
            {
                string directDwg = Path.Combine(Path.GetTempPath(), "XepPhoi_RawClip_" + DateTime.UtcNow.Ticks + ".dwg");
                File.WriteAllBytes(directDwg, bytes);
                return directDwg;
            }

            string pattern = @"[A-Za-z]:\\[^\x00-\x1F\r\n""<>|*?\uFFFD]+?\.(?:dwg|dxf)";
            string[] candidatesText = new string[]
            {
                System.Text.Encoding.Unicode.GetString(bytes),
                System.Text.Encoding.Default.GetString(bytes)
            };

            foreach (string txt in candidatesText)
            {
                System.Text.RegularExpressions.MatchCollection matches =
                    System.Text.RegularExpressions.Regex.Matches(txt, pattern, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                foreach (System.Text.RegularExpressions.Match m in matches)
                {
                    string path = m.Value.Trim();
                    if (File.Exists(path)) return path;
                }
            }

            return "";
        }

        private void CopySelectedGridCells()
        {
            if (this._dgvParts.SelectedCells.Count == 0) return;
            int minR = int.MaxValue, maxR = -1;
            int minC = int.MaxValue, maxC = -1;
            foreach (DataGridViewCell cell in this._dgvParts.SelectedCells)
            {
                if (cell.RowIndex < minR) minR = cell.RowIndex;
                if (cell.RowIndex > maxR) maxR = cell.RowIndex;
                if (cell.ColumnIndex < minC) minC = cell.ColumnIndex;
                if (cell.ColumnIndex > maxC) maxC = cell.ColumnIndex;
            }
            if (maxR < minR || maxC < minC) return;

            if (minR == maxR && minC == maxC)
            {
                object v = this._dgvParts.Rows[minR].Cells[minC].Value;
                Clipboard.SetText((v ?? "").ToString());
                return;
            }

            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int r = minR; r <= maxR; r++)
            {
                if (r > minR) sb.AppendLine();
                for (int c = minC; c <= maxC; c++)
                {
                    if (c > minC) sb.Append('\t');
                    DataGridViewCell cell = this._dgvParts.Rows[r].Cells[c];
                    if (cell.Selected)
                    {
                        sb.Append((cell.Value ?? "").ToString());
                    }
                }
            }
            Clipboard.SetText(sb.ToString());
        }

        private void PasteIntoGridCells()
        {
            if (this._dgvParts.SelectedCells.Count == 0) return;
            if (!Clipboard.ContainsText()) return;
            string raw = Clipboard.GetText();
            if (raw == null) return;

            raw = raw.Replace("\r\n", "\n").Replace("\r", "\n");
            while (raw.EndsWith("\n")) raw = raw.Substring(0, raw.Length - 1);
            if (raw.Length == 0) return;

            string[] lines = raw.Split('\n');
            List<string[]> matrix = new List<string[]>(lines.Length);
            foreach (string line in lines)
            {
                matrix.Add(line.Split('\t'));
            }

            PushUndoState();
            this._suppressEvents = true;
            try
            {
                if (matrix.Count == 1 && matrix[0].Length == 1)
                {
                    // Single value pasted onto 1 or many selected cells (like Excel fill)
                    string val = matrix[0][0].Trim();
                    foreach (DataGridViewCell cell in this._dgvParts.SelectedCells)
                    {
                        ApplyTextToGridCell(cell.RowIndex, cell.ColumnIndex, val);
                    }
                }
                else
                {
                    // Multi-row / multi-col block pasted starting at top-left selected cell
                    int minR = int.MaxValue;
                    int minC = int.MaxValue;
                    foreach (DataGridViewCell cell in this._dgvParts.SelectedCells)
                    {
                        if (cell.RowIndex < minR) minR = cell.RowIndex;
                        if (cell.ColumnIndex < minC) minC = cell.ColumnIndex;
                    }
                    for (int dr = 0; dr < matrix.Count; dr++)
                    {
                        int tr = minR + dr;
                        if (tr >= this._dgvParts.Rows.Count) break;
                        string[] cols = matrix[dr];
                        for (int dc = 0; dc < cols.Length; dc++)
                        {
                            int tc = minC + dc;
                            if (tc >= this._dgvParts.Columns.Count) break;
                            ApplyTextToGridCell(tr, tc, cols[dc].Trim());
                        }
                    }
                }
            }
            finally
            {
                this._suppressEvents = false;
            }

            if (this._preview != null && this._preview.IsPartGalleryMode)
            {
                ShowPartsGallery(false);
            }
        }

        private void ApplyTextToGridCell(int rIdx, int cIdx, string val)
        {
            if (rIdx < 0 || rIdx >= this._dgvParts.Rows.Count) return;
            DataGridViewRow row = this._dgvParts.Rows[rIdx];
            PartItem p = row.Tag as PartItem;
            if (p == null) return;

            if (cIdx == 1)
            {
                if (!string.IsNullOrEmpty(val))
                {
                    p.Name = val;
                    row.Cells[1].Value = val;
                }
            }
            else if (cIdx == 2)
            {
                p.Material = val;
                row.Cells[2].Value = val;
            }
            else if (cIdx == 3)
            {
                double t = ParseDbl(val);
                if (t >= 0)
                {
                    p.Thickness = t;
                    row.Cells[3].Value = NestedSheet.FormatThickness(t);
                }
            }
            else if (cIdx == 4 && p.IsManual)
            {
                double l = ParseDbl(val);
                if (l > 0)
                {
                    p.Length = l;
                    p.Geometry = DxfGeometry.CreateRectangle(p.Length, p.Width);
                    row.Cells[4].Value = p.Length.ToString("0.#", CultureInfo.InvariantCulture);
                }
            }
            else if (cIdx == 5 && p.IsManual)
            {
                double w = ParseDbl(val);
                if (w > 0)
                {
                    p.Width = w;
                    p.Geometry = DxfGeometry.CreateRectangle(p.Length, p.Width);
                    row.Cells[5].Value = p.Width.ToString("0.#", CultureInfo.InvariantCulture);
                }
            }
            else if (cIdx == 6)
            {
                int q;
                if (int.TryParse(val, out q) && q >= 0)
                {
                    p.Quantity = q;
                    row.Cells[6].Value = q;
                }
            }
        }

        private UndoSnapshot CaptureSnapshot()
        {
            UndoSnapshot snap = new UndoSnapshot();
            snap.Parts = new List<PartStateSnap>(this._parts.Count);
            foreach (PartItem p in this._parts)
            {
                PartStateSnap ps = new PartStateSnap();
                ps.Ref = p;
                ps.Selected = p.Selected;
                ps.Name = p.Name;
                ps.Material = p.Material;
                ps.Thickness = p.Thickness;
                ps.Length = p.Length;
                ps.Width = p.Width;
                ps.Quantity = p.Quantity;
                ps.SourcePath = p.SourcePath;
                ps.IsManual = p.IsManual;
                ps.InchConverted = p.InchConverted;
                ps.Geometry = p.Geometry;
                snap.Parts.Add(ps);
            }
            snap.ResultRef = this._lastResult;
            snap.WasGalleryMode = (this._preview != null && this._preview.IsPartGalleryMode);
            snap.PlacedStates = new List<PlacedPartStateSnap>();
            if (this._lastResult != null && this._lastResult.Sheets != null)
            {
                foreach (NestedSheet s in this._lastResult.Sheets)
                {
                    foreach (PlacedPart pp in s.PlacedParts)
                    {
                        PlacedPartStateSnap pps = new PlacedPartStateSnap();
                        pps.Sheet = s;
                        pps.Ref = pp;
                        pps.X = pp.X;
                        pps.Y = pp.Y;
                        pps.RotationDeg = pp.RotationDeg;
                        snap.PlacedStates.Add(pps);
                    }
                }
            }
            return snap;
        }

        private void PushUndoState()
        {
            PushSnapshotObject(CaptureSnapshot());
        }

        private void PushSnapshotObject(UndoSnapshot snap)
        {
            if (snap == null) return;
            this._undoStack.Add(snap);
            if (this._undoStack.Count > MaxUndoSteps)
            {
                this._undoStack.RemoveAt(0);
            }
            this._redoStack.Clear();
        }

        private void RestoreSnapshot(UndoSnapshot snap)
        {
            if (snap == null) return;

            this._parts.Clear();
            foreach (PartStateSnap ps in snap.Parts)
            {
                PartItem p = ps.Ref;
                p.Selected = ps.Selected;
                p.Name = ps.Name;
                p.Material = ps.Material;
                p.Thickness = ps.Thickness;
                p.Length = ps.Length;
                p.Width = ps.Width;
                p.Quantity = ps.Quantity;
                p.SourcePath = ps.SourcePath;
                p.IsManual = ps.IsManual;
                p.InchConverted = ps.InchConverted;
                p.Geometry = ps.Geometry;
                this._parts.Add(p);
            }
            RefreshPartsGrid();

            this._lastResult = snap.ResultRef;
            if (this._lastResult != null && snap.PlacedStates != null)
            {
                if (this._lastResult.Sheets != null)
                {
                    foreach (NestedSheet s in this._lastResult.Sheets)
                    {
                        s.PlacedParts.Clear();
                    }
                }
                foreach (PlacedPartStateSnap pps in snap.PlacedStates)
                {
                    PlacedPart pp = pps.Ref;
                    pp.X = pps.X;
                    pp.Y = pps.Y;
                    if (Math.Abs(pp.RotationDeg - pps.RotationDeg) > 0.01)
                    {
                        if (pp.BaseGeometry == null && pp.Geometry != null)
                        {
                            pp.BaseGeometry = pp.Geometry.GetRotated(-pp.RotationDeg);
                        }
                        pp.RotationDeg = pps.RotationDeg;
                        if (pp.BaseGeometry != null)
                        {
                            pp.Geometry = pp.BaseGeometry.GetRotated(pp.RotationDeg);
                            pp.PlacedLength = pp.Geometry.Width;
                            pp.PlacedWidth = pp.Geometry.Height;
                        }
                    }
                    if (pps.Sheet != null)
                    {
                        pps.Sheet.PlacedParts.Add(pp);
                    }
                }
                this._lastResult.RebuildCounts();
            }

            if (snap.WasGalleryMode || this._lastResult == null)
            {
                ShowPartsGallery(false);
            }
            else
            {
                if (this._preview.IsPartGalleryMode)
                {
                    string filter = (this._cboFilter.SelectedItem != null) ? this._cboFilter.SelectedItem.ToString() : "Tất cả";
                    this._preview.SetData(this._lastResult, filter);
                }
                else
                {
                    this._preview.RefreshAfterStateRestore();
                }
                UpdateNestingBanner();
                if (this._btnToggleGallery != null) this._btnToggleGallery.Text = "Xem chi tiết";
            }
        }

        private void PerformUndo()
        {
            if (this._undoStack.Count == 0) return;
            UndoSnapshot current = CaptureSnapshot();
            UndoSnapshot prev = this._undoStack[this._undoStack.Count - 1];
            this._undoStack.RemoveAt(this._undoStack.Count - 1);
            this._redoStack.Add(current);
            RestoreSnapshot(prev);
        }

        private void PerformRedo()
        {
            if (this._redoStack.Count == 0) return;
            UndoSnapshot current = CaptureSnapshot();
            UndoSnapshot next = this._redoStack[this._redoStack.Count - 1];
            this._redoStack.RemoveAt(this._redoStack.Count - 1);
            this._undoStack.Add(current);
            RestoreSnapshot(next);
        }

        private static double ParseDbl(object val)
        {
            double v;
            string s = (val ?? "0").ToString().Replace(',', '.');
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return v;
            return -1;
        }

        private static void AddLabel(Control parent, string text, int x, int y, int w)
        {
            Label l = new Label();
            l.Text = text;
            l.Font = new Font("Segoe UI", 8.8f, FontStyle.Regular);
            l.ForeColor = Color.FromArgb(40, 50, 65);
            l.Location = new Point(x, y);
            l.Size = new Size(w, 20);
            parent.Controls.Add(l);
        }

        private static NumericUpDown CreateNum(int x, int y, int w, decimal min, decimal max, decimal val, int decimals)
        {
            NumericUpDown n = new NumericUpDown();
            n.Font = new Font("Segoe UI", 9f, FontStyle.Regular);
            n.Location = new Point(x, y);
            n.Size = new Size(w, 23);
            n.Minimum = min;
            n.Maximum = max;
            n.Value = val;
            n.DecimalPlaces = decimals;
            return n;
        }

        private static Button CreateSmallBtn(string text, int x, int y, int w, Color bg, Color fg)
        {
            Button b = new Button();
            b.Text = text;
            b.Font = new Font("Segoe UI", 8.3f, FontStyle.Bold);
            b.Location = new Point(x, y);
            b.Size = new Size(w, 26);
            b.BackColor = bg;
            b.ForeColor = fg;
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 1;
            b.FlatAppearance.BorderColor = Color.FromArgb(190, 200, 215);
            b.Cursor = Cursors.Hand;
            return b;
        }

        private static void AddTextCol(DataGridView dgv, string header, int width, bool readOnly)
        {
            DataGridViewTextBoxColumn col = new DataGridViewTextBoxColumn();
            col.HeaderText = header;
            col.Width = width;
            col.ReadOnly = readOnly;
            dgv.Columns.Add(col);
        }
    }
}
