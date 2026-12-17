using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace XepPhoi
{
    class TestRunner
    {
        static int Main(string[] args)
        {
            string rootDir = (args.Length > 0) ? args[0] : Directory.GetCurrentDirectory();
            string fRect = Path.Combine(rootDir, "samples", "CAD", "SS400 10", "P1_BasePlate.dxf");
            string fTaper = Path.Combine(rootDir, "samples", "CAD", "SS400 10", "P2_TaperedWeb.dxf");
            string fSmall16 = Path.Combine(rootDir, "samples", "CAD", "SS400 16", "B1_Gusset.dxf");

            // 1. Parse sample DXFs (rectangle with holes + tapered trapezoid)
            PartItem p1 = DxfParser.ParseFile(fRect);
            Assert(Math.Abs(p1.Thickness - 10) < 0.01, "P1 thickness = 10");
            Assert(Math.Abs(p1.Length - 1200) < 0.5 && Math.Abs(p1.Width - 600) < 0.5, "P1 dims 1200x600");
            Assert(p1.Geometry.Holes.Count == 4, "P1 has 4 holes");
            p1.Quantity = 4;

            PartItem p2 = DxfParser.ParseFile(fTaper);
            Assert(Math.Abs(p2.Length - 2000) < 0.5 && Math.Abs(p2.Width - 900) < 0.5, "P2 dims 2000x900");
            p2.Quantity = 4;

            PartItem p3 = DxfParser.ParseFile(fSmall16);
            Assert(Math.Abs(p3.Thickness - 16) < 0.01, "P3 thickness = 16");
            p3.Quantity = 3;

            // 2. Add manual rectangular part
            PartItem m1 = PartItem.CreateManual("Tam_Tay_1", 10, 500, 300, 5);
            Assert(m1.IsManual && Math.Abs(m1.Length - 500) < 0.1 && m1.Quantity == 5, "Manual part created");

            List<PartItem> parts = new List<PartItem> { p1, p2, p3, m1 };
            Console.WriteLine("PASS: DXF parsing (rect+holes, taper) and manual part creation");

            // 3. Nest on 1220x2440 with Kerf=2, Margin=10
            NestingSettings s1 = new NestingSettings();
            s1.SheetLength = 2440;
            s1.SheetWidth = 1220;
            s1.Kerf = 2;
            s1.EdgeMargin = 10;

            NestingResult r1 = NestingEngine.Run(parts, s1);
            Assert(r1.TotalSheets > 0, "Result has sheets");
            Assert(r1.SheetCountByThickness.ContainsKey(10) && r1.SheetCountByThickness.ContainsKey(16), "Grouped by thickness 10 and 16");
            VerifyBoundsAndCount(r1, parts);
            Console.WriteLine(string.Format("PASS: Nesting 1220x2440 (total {0} sheets: 10mm={1}, 16mm={2})",
                r1.TotalSheets, r1.SheetCountByThickness[10], r1.SheetCountByThickness[16]));

            // 4. Nest on 1500x6000 with Kerf=2, Margin=10
            NestingSettings s2 = new NestingSettings();
            s2.SheetLength = 6000;
            s2.SheetWidth = 1500;
            s2.Kerf = 2;
            s2.EdgeMargin = 10;

            NestingResult r2 = NestingEngine.Run(parts, s2);
            Assert(r2.TotalSheets < r1.TotalSheets, "Larger 1500x6000 sheet uses fewer sheets than 1220x2440");
            VerifyBoundsAndCount(r2, parts);
            Console.WriteLine(string.Format("PASS: Nesting 1500x6000 (total {0} sheets: 10mm={1}, 16mm={2})",
                r2.TotalSheets, r2.SheetCountByThickness[10], r2.SheetCountByThickness[16]));

            // 5. Export DXF (strict R12 AC1009) & round-trip verify
            string tmpDxf = Path.Combine(Path.GetTempPath(), "xepphoi_simple_test.dxf");
            DxfWriter.SaveNestingDxf(tmpDxf, r1);
            string dxfText = File.ReadAllText(tmpDxf, Encoding.UTF8);
            Assert(dxfText.Contains("AC1009") && dxfText.Contains("LTYPE") && dxfText.Contains("LAYER") &&
                   dxfText.Contains("STYLE") && dxfText.Contains("POLYLINE") && dxfText.Contains("VERTEX") &&
                   dxfText.Contains("SEQEND") && dxfText.Contains("EOF") && !dxfText.Contains("LWPOLYLINE"),
                "Exported DXF must be valid R12 (AC1009) with LTYPE/LAYER/STYLE/POLYLINE/VERTEX/SEQEND and no LWPOLYLINE");
            DxfGeometry parsedBack = DxfParser.ParseGeometry(tmpDxf, null);
            Assert(parsedBack.Width > 1000 && parsedBack.Height > 500 && parsedBack.Polylines.Count >= 4,
                "Round-trip parsed DXF must contain valid sheet/part geometry");
            File.Delete(tmpDxf);
            Console.WriteLine("PASS: DXF export valid R12 (AC1009) structure + round-trip");

            // 6. Regression test: SolidWorks-style LINE + corner ARC + CIRCLE holes + internal closed LWPOLYLINE slot
            string swDxf = Path.Combine(Path.GetTempPath(), "sw_line_arc_slot_test.dxf");
            WriteSolidWorksLineArcSlotDxf(swDxf, 262, 516, 10);
            PartItem swPart = DxfParser.ParseFile(swDxf);
            Assert(Math.Abs(swPart.Length - 516) < 0.5 && Math.Abs(swPart.Width - 262) < 0.5,
                string.Format("SW part dims expected 516x262, got {0:0.#}x{1:0.#}", swPart.Length, swPart.Width));
            Assert(swPart.Geometry.Holes.Count == 6,
                string.Format("SW part expected 6 holes, got {0}", swPart.Geometry.Holes.Count));
            double ox0 = swPart.Geometry.OuterPolygon.Min(p => p.X);
            double oy0 = swPart.Geometry.OuterPolygon.Min(p => p.Y);
            double ox1 = swPart.Geometry.OuterPolygon.Max(p => p.X);
            double oy1 = swPart.Geometry.OuterPolygon.Max(p => p.Y);
            Assert((ox1 - ox0) >= 262 * 0.95 && (oy1 - oy0) >= 516 * 0.95,
                string.Format("SW OuterPolygon must cover full 262x516 contour, got {0:0.#}x{1:0.#}", ox1 - ox0, oy1 - oy0));

            swPart.Thickness = 2;
            swPart.Quantity = 6;
            NestingResult rSw = NestingEngine.Run(new List<PartItem> { swPart }, s1);
            VerifyBoundsAndCount(rSw, new List<PartItem> { swPart });
            VerifyNoBoundingBoxOverlaps(rSw);
            File.Delete(swDxf);
            Console.WriteLine("PASS: SolidWorks LINE+ARC+CIRCLE+slot contour detection & non-overlapping nesting");

            // 7. SetMultiplier test (x3 sets)
            NestingSettings sMult = new NestingSettings();
            sMult.SheetLength = 2440;
            sMult.SheetWidth = 1220;
            sMult.Kerf = 2;
            sMult.EdgeMargin = 10;
            sMult.SetMultiplier = 3;
            NestingResult rMult = NestingEngine.Run(parts, sMult);
            int expectedMultParts = 3 * parts.Sum(p => p.Quantity);
            int actualMultParts = rMult.Sheets.Sum(s => s.PlacedParts.Count);
            Assert(actualMultParts == expectedMultParts,
                string.Format("SetMultiplier x3 expected {0} parts, got {1}", expectedMultParts, actualMultParts));
            foreach (NestedSheet s in rMult.Sheets)
            {
                foreach (PlacedPart pp in s.PlacedParts)
                {
                    Assert(pp.X >= s.EdgeMargin - 1.0 && pp.Y >= s.EdgeMargin - 1.0 &&
                           pp.X + pp.PlacedLength <= s.SheetLength - s.EdgeMargin + 1.0 &&
                           pp.Y + pp.PlacedWidth <= s.SheetWidth - s.EdgeMargin + 1.0,
                        string.Format("Part {0} out of bounds on sheet #{1}", pp.DisplayName, s.SheetNumber));
                }
            }
            Console.WriteLine(string.Format("PASS: SetMultiplier x3 ({0} parts -> {1} sheets)", actualMultParts, rMult.TotalSheets));

            // 8. Smart Snap test
            NestedSheet snapSheet = new NestedSheet();
            snapSheet.SheetLength = 2440;
            snapSheet.SheetWidth = 1220;
            snapSheet.EdgeMargin = 10;
            snapSheet.Kerf = 2;

            PlacedPart fixedP = new PlacedPart();
            fixedP.DisplayName = "A";
            fixedP.X = 10;
            fixedP.Y = 10;
            fixedP.PlacedLength = 500;
            fixedP.PlacedWidth = 300;
            snapSheet.PlacedParts.Add(fixedP);

            PlacedPart movingP = new PlacedPart();
            movingP.DisplayName = "B";
            movingP.X = 600;
            movingP.Y = 100;
            movingP.PlacedLength = 400;
            movingP.PlacedWidth = 250;
            snapSheet.PlacedParts.Add(movingP);

            double sxOut, syOut, gx, gy;
            bool snappedX, snappedY;
            PreviewCanvas.ComputeSnappedPosition(snapSheet, movingP, 515, 14, 10, false,
                out sxOut, out syOut, out snappedX, out gx, out snappedY, out gy);
            Assert(snappedX && Math.Abs(sxOut - 512) < 0.01, "Snap X expected 512 (510+kerf 2), got " + sxOut);
            Assert(snappedY && Math.Abs(syOut - 10) < 0.01, "Snap Y expected 10 (EdgeMargin), got " + syOut);

            PreviewCanvas.ComputeSnappedPosition(snapSheet, movingP, 515, 14, 10, true,
                out sxOut, out syOut, out snappedX, out gx, out snappedY, out gy);
            Assert(!snappedX && !snappedY && Math.Abs(sxOut - 515) < 0.01 && Math.Abs(syOut - 14) < 0.01,
                "Snap disabled (Alt) must leave raw coordinates unchanged");
            Console.WriteLine("PASS: Smart Snap (kerf + margin + Alt free drag)");

            // 9. Multi-part DXF clustering + nearby TEXT naming + _SL extraction
            string mpDxf = Path.Combine(Path.GetTempPath(), "multi_part_cad_test.dxf");
            WriteMultiPartTestDxf(mpDxf);
            List<PartItem> mpParts = DxfParser.ParseMultiParts(mpDxf, "CAD", 2.0);
            Assert(mpParts.Count == 3, "ParseMultiParts expected 3 parts, got " + mpParts.Count);
            PartItem left = mpParts.FirstOrDefault(x => x.Name == "P_LEFT");
            Assert(left != null && left.Quantity == 3 && left.Geometry.Holes.Count == 2 && Math.Abs(left.Thickness - 2.0) < 0.01,
                "P_LEFT expected qty=3, holes=2, thickness=2");
            PartItem mid = mpParts.FirstOrDefault(x => x.Name == "P_MID");
            Assert(mid != null && mid.Quantity == 1 && mid.Geometry.Holes.Count == 1,
                "P_MID expected qty=1, holes=1");
            PartItem third = mpParts.FirstOrDefault(x => x.Name.StartsWith("CAD_"));
            Assert(third != null && third.Quantity == 1 && Math.Abs(third.Thickness - 2.0) < 0.01,
                "Unnamed third part should get CAD_ fallback name and default thickness=2");
            File.Delete(mpDxf);
            Console.WriteLine("PASS: ParseMultiParts (3 clustered parts + nearby TEXT + _SL)");

            // 11. Exact polygon overlap test: concave C-shape recess vs real overlap
            DxfGeometry cGeom = new DxfGeometry();
            cGeom.OuterPolygon = new List<Point2D>
            {
                new Point2D(0, 0),
                new Point2D(200, 0),
                new Point2D(200, 100),
                new Point2D(100, 100),
                new Point2D(100, 500),
                new Point2D(200, 500),
                new Point2D(200, 600),
                new Point2D(0, 600)
            };
            cGeom.Width = 200;
            cGeom.Height = 600;

            PlacedPart cPart = new PlacedPart();
            cPart.DisplayName = "C_SHAPE";
            cPart.X = 0;
            cPart.Y = 0;
            cPart.PlacedLength = 200;
            cPart.PlacedWidth = 600;
            cPart.Geometry = cGeom;

            PlacedPart stripInRecess = new PlacedPart();
            stripInRecess.DisplayName = "STRIP";
            stripInRecess.X = 110; // inside empty recess (100..200, 100..500)
            stripInRecess.Y = 120;
            stripInRecess.PlacedLength = 40;
            stripInRecess.PlacedWidth = 340;
            stripInRecess.Geometry = DxfGeometry.CreateRectangle(40, 340);

            Assert(!PreviewCanvas.PartsActuallyOverlap(cPart, stripInRecess),
                "Strip inside empty concave recess must NOT be flagged as overlapping");

            PlacedPart stripOverlap = new PlacedPart();
            stripOverlap.DisplayName = "STRIP";
            stripOverlap.X = 70; // crosses into solid web (0..100)
            stripOverlap.Y = 120;
            stripOverlap.PlacedLength = 40;
            stripOverlap.PlacedWidth = 340;
            stripOverlap.Geometry = DxfGeometry.CreateRectangle(40, 340);

            Assert(PreviewCanvas.PartsActuallyOverlap(cPart, stripOverlap),
                "Strip crossing solid body MUST be flagged as overlapping");
            Console.WriteLine("PASS: Exact polygon overlap detection (concave recess vs real collision)");

            // 12. True-Shape Pocket Fill test (SMP-05350 scenario: 3 tabbed large plates + 6 small plates -> 1 sheet)
            DxfGeometry tabGeom = new DxfGeometry();
            tabGeom.OuterPolygon = new List<Point2D>
            {
                new Point2D(0, 120),
                new Point2D(100, 120),
                new Point2D(100, 0),
                new Point2D(140, 0),
                new Point2D(140, 120),
                new Point2D(760, 120),
                new Point2D(760, 1060),
                new Point2D(140, 1060),
                new Point2D(140, 1180),
                new Point2D(100, 1180),
                new Point2D(100, 1060),
                new Point2D(0, 1060)
            };
            tabGeom.Normalize();
            tabGeom.NetAreaMm2 = Math.Abs(DxfGeometry.PolygonArea(tabGeom.OuterPolygon));

            PartItem bigTab = new PartItem();
            bigTab.Selected = true;
            bigTab.Name = "BIG_TAB";
            bigTab.Thickness = 2;
            bigTab.Length = 1180;
            bigTab.Width = 760;
            bigTab.Quantity = 3;
            bigTab.Geometry = tabGeom;

            PartItem smallStrip = PartItem.CreateManual("SMALL_200x80", 2, 200, 80, 6);

            NestingSettings sPocket = new NestingSettings();
            sPocket.SheetLength = 2440;
            sPocket.SheetWidth = 1220;
            sPocket.Kerf = 2;
            sPocket.EdgeMargin = 10;
            sPocket.RotationStepDeg = 15;

            NestingResult rPocket = NestingEngine.Run(new List<PartItem> { bigTab, smallStrip }, sPocket);
            Assert(rPocket.TotalSheets == 1,
                "Pocket Fill must pack 3 tabbed 760x1180 + 6 small 200x80 plates into 1 sheet, got " + rPocket.TotalSheets);
            Assert(rPocket.Sheets[0].PlacedParts.Count == 9, "All 9 parts must be placed");
            for (int i = 0; i < rPocket.Sheets[0].PlacedParts.Count; i++)
            {
                for (int j = i + 1; j < rPocket.Sheets[0].PlacedParts.Count; j++)
                {
                    Assert(!PreviewCanvas.PartsActuallyOverlap(rPocket.Sheets[0].PlacedParts[i], rPocket.Sheets[0].PlacedParts[j]),
                        string.Format("Pocket fill collision between {0} and {1}",
                            rPocket.Sheets[0].PlacedParts[i].DisplayName, rPocket.Sheets[0].PlacedParts[j].DisplayName));
                }
            }
            Console.WriteLine("PASS: True-Shape Pocket Fill (3 tabbed + 6 small -> 1 sheet, 0 collisions)");

            // 13. Part-in-Hole Nesting test (1000x1000 frame with 600x600 cutout + 300x300 inner plate -> 1 sheet)
            string frameDxf = Path.Combine(Path.GetTempPath(), "frame_with_cutout_test.dxf");
            StringBuilder fsb = new StringBuilder();
            fsb.AppendLine("0\r\nSECTION\r\n2\r\nENTITIES");
            fsb.AppendLine("0\r\nLWPOLYLINE\r\n8\r\n0\r\n90\r\n4\r\n70\r\n1");
            fsb.AppendLine("10\r\n0\r\n20\r\n0\r\n10\r\n1000\r\n20\r\n0\r\n10\r\n1000\r\n20\r\n1000\r\n10\r\n0\r\n20\r\n1000");
            fsb.AppendLine("0\r\nLWPOLYLINE\r\n8\r\n0\r\n90\r\n4\r\n70\r\n1");
            fsb.AppendLine("10\r\n200\r\n20\r\n200\r\n10\r\n800\r\n20\r\n200\r\n10\r\n800\r\n20\r\n800\r\n10\r\n200\r\n20\r\n800");
            fsb.AppendLine("0\r\nENDSEC\r\n0\r\nEOF");
            File.WriteAllText(frameDxf, fsb.ToString(), new UTF8Encoding(false));

            PartItem framePart = DxfParser.ParseFile(frameDxf);
            framePart.Thickness = 3;
            framePart.Quantity = 1;
            Assert(framePart.Geometry.InnerCutouts.Count == 1, "Frame must detect 1 inner cutout");
            PartItem innerPlate = PartItem.CreateManual("INNER_300", 3, 300, 300, 1);

            NestingSettings sHole = new NestingSettings();
            sHole.SheetLength = 1220;
            sHole.SheetWidth = 1220;
            sHole.Kerf = 2;
            sHole.EdgeMargin = 10;
            sHole.RotationStepDeg = 90;

            NestingResult rHole = NestingEngine.Run(new List<PartItem> { framePart, innerPlate }, sHole);
            Assert(rHole.TotalSheets == 1 && rHole.Sheets[0].PlacedParts.Count == 2,
                "Part-in-Hole must place 300x300 plate inside 1000x1000 frame on 1 sheet, got " + rHole.TotalSheets);
            Assert(!PreviewCanvas.PartsActuallyOverlap(rHole.Sheets[0].PlacedParts[0], rHole.Sheets[0].PlacedParts[1]),
                "Inner plate inside cutout must NOT report overlap");
            File.Delete(frameDxf);
            Console.WriteLine("PASS: Part-in-Hole Nesting (300x300 inside 600x600 frame cutout -> 1 sheet)");

            // 14. Arbitrary-angle rotation test
            DxfGeometry rg = DxfGeometry.CreateRectangle(400, 100);
            DxfGeometry r12 = rg.GetRotated(12.5);
            DxfGeometry r30 = rg.GetRotated(30.0);
            Assert(r12.Width > 400 && r12.Height > 100, "12.5 deg rotation expands bbox");
            Assert(r30.Width > 300 && r30.Height > 250, "30 deg rotation valid dims");
            DxfGeometry r360 = rg.GetRotated(360.0);
            Assert(Math.Abs(r360.Width - 400) < 0.01 && Math.Abs(r360.Height - 100) < 0.01, "360 deg round-trip exact");
            Console.WriteLine("PASS: Arbitrary-angle rotation (12.5, 30, 360 deg)");

            // 15. Disconnected / T-junction SolidWorks tabbed part (exact SMP-05350 scenario)
            string tabDxf = Path.Combine(Path.GetTempPath(), "sw_tjunction_tab_test.dxf");
            StringBuilder tsb = new StringBuilder();
            tsb.AppendLine("0\r\nSECTION\r\n2\r\nENTITIES");
            // Outer tabbed polygon as separate LINEs with a 1.0mm gap at (0,120)
            AppendLine(tsb, 0, 121, 100, 120);
            AppendLine(tsb, 100, 120, 100, 0);
            AppendLine(tsb, 100, 0, 140, 0);
            AppendLine(tsb, 140, 0, 140, 120);
            AppendLine(tsb, 140, 120, 760, 120);
            AppendLine(tsb, 760, 120, 760, 1060);
            AppendLine(tsb, 760, 1060, 140, 1060);
            AppendLine(tsb, 140, 1060, 140, 1180);
            AppendLine(tsb, 140, 1180, 100, 1180);
            AppendLine(tsb, 100, 1180, 100, 1060);
            AppendLine(tsb, 100, 1060, 0, 1060);
            AppendLine(tsb, 0, 1060, 0, 120);
            // Internal fold line creating T-junctions on the contour
            AppendLine(tsb, 100, 120, 140, 120);
            AppendLine(tsb, 100, 1060, 140, 1060);
            tsb.AppendLine("0\r\nENDSEC\r\n0\r\nEOF");
            File.WriteAllText(tabDxf, tsb.ToString(), new UTF8Encoding(false));

            PartItem tjPart = DxfParser.ParseFile(tabDxf);
            double polyArea = Math.Abs(DxfGeometry.PolygonArea(tjPart.Geometry.OuterPolygon));
            double boxArea = tjPart.Geometry.Width * tjPart.Geometry.Height;
            Assert(polyArea < boxArea * 0.88,
                string.Format("T-junction tabbed plate must keep concave pockets (area {0:0} < 88% of bbox {1:0})", polyArea, boxArea));
            tjPart.Thickness = 2;
            tjPart.Quantity = 3;

            PartItem smallPocket = PartItem.CreateManual("POCKET_250x60", 2, 250, 60, 12);
            NestingResult rTj = NestingEngine.Run(new List<PartItem> { tjPart, smallPocket }, sPocket);
            Assert(rTj.TotalSheets == 1 && rTj.Sheets[0].PlacedParts.Count == 15,
                string.Format("T-junction tabbed plate pocket fill must pack all 15 parts into 1 sheet, got {0} sheets / {1} on #1",
                    rTj.TotalSheets, rTj.Sheets[0].PlacedParts.Count));
            File.Delete(tabDxf);
            Console.WriteLine("PASS: T-junction tabbed plate concave extraction + 15-part pocket fill (1 sheet)");

            // 16. Multi-size sheet optimization test (minimize total raw sheet area)
            PartItem p4 = PartItem.CreateManual("PANEL_1400x700", 2, 1400, 700, 4);
            NestingSettings sMulti = new NestingSettings();
            sMulti.Kerf = 2;
            sMulti.EdgeMargin = 10;
            sMulti.RotationStepDeg = 90;
            sMulti.AllowedSheetSizes = new List<SheetSizeOption>
            {
                new SheetSizeOption(2440, 1220),
                new SheetSizeOption(3000, 1500)
            };

            NestingResult rMulti4 = NestingEngine.Run(new List<PartItem> { p4 }, sMulti);
            Assert(rMulti4.TotalSheets == 1 && Math.Abs(rMulti4.Sheets[0].SheetLength - 3000) < 1,
                "4 x 1400x700 should pick 1 sheet of 3000x1500 (smallest finishing area), got " + rMulti4.TotalSheets + " sheets");

            PartItem p5 = PartItem.CreateManual("PANEL_1400x700", 2, 1400, 700, 5);
            NestingResult rMulti5 = NestingEngine.Run(new List<PartItem> { p5 }, sMulti);
            Assert(rMulti5.TotalSheets == 2,
                "5 x 1400x700 should pick 2 sheets, got " + rMulti5.TotalSheets);
            bool has3000 = rMulti5.Sheets.Any(s => Math.Abs(s.SheetLength - 3000) < 1);
            bool has2440 = rMulti5.Sheets.Any(s => Math.Abs(s.SheetLength - 2440) < 1);
            Assert(has3000 && has2440,
                "5 x 1400x700 must combine 1 sheet 3000x1500 + 1 sheet 2440x1220, got: " + rMulti5.GetSummaryBreakdown());
            Console.WriteLine("PASS: Multi-size optimization (" + rMulti5.GetSummaryBreakdown() + ")");

            // 17. Material + Thickness grouping test (SS400 2mm vs SUS304 2mm vs empty 2mm)
            PartItem mA = PartItem.CreateManual("A", "SS400", 2, 500, 300, 2);
            PartItem mB = PartItem.CreateManual("B", "SUS304", 2, 500, 300, 2);
            PartItem mC = PartItem.CreateManual("C", "", 2, 500, 300, 1);
            NestingSettings sMat = new NestingSettings();
            sMat.AllowedSheetSizes = new List<SheetSizeOption> { new SheetSizeOption(2500, 1220) };
            sMat.Kerf = 2;
            sMat.EdgeMargin = 10;
            NestingResult rMat = NestingEngine.Run(new List<PartItem> { mA, mB, mC }, sMat);
            Assert(rMat.TotalSheets == 3, "SS400 2mm, SUS304 2mm, and empty 2mm must nest on 3 separate sheets, got " + rMat.TotalSheets);
            string brk = rMat.GetSummaryBreakdown();
            Assert(brk.Contains("SS400 2mm") && brk.Contains("SUS304 2mm") && brk.Contains("2mm:"),
                "Summary breakdown must show material+thickness labels, got: " + brk);
            Assert(NestedSheet.FormatGroupLabel("", 2) == "2mm" && NestedSheet.FormatGroupLabel("SS400", 2) == "SS400 2mm",
                "FormatGroupLabel mismatch");
            Console.WriteLine("PASS: Material + Thickness grouping (" + brk + ")");

            // 18. Thin-ear U-channel collision regression test (CP106548 scenario)
            DxfGeometry uGeom = new DxfGeometry();
            uGeom.Lines.Add(new Line2D(new Point2D(0, 0), new Point2D(18, 0), "0"));
            uGeom.Lines.Add(new Line2D(new Point2D(18, 0), new Point2D(18, 125), "0"));
            uGeom.Lines.Add(new Line2D(new Point2D(18, 125), new Point2D(1200, 125), "0"));
            uGeom.Lines.Add(new Line2D(new Point2D(1200, 125), new Point2D(1200, 0), "0"));
            uGeom.Lines.Add(new Line2D(new Point2D(1200, 0), new Point2D(1218, 0), "0"));
            uGeom.Lines.Add(new Line2D(new Point2D(1218, 0), new Point2D(1218, 143), "0"));
            uGeom.Lines.Add(new Line2D(new Point2D(1218, 143), new Point2D(0, 143), "0"));
            uGeom.Lines.Add(new Line2D(new Point2D(0, 143), new Point2D(0, 0), "0"));
            // Even if OuterPolygon only captures the main bar (1218 x 18 at top), GetAllEntitySegments protects the ears!
            uGeom.OuterPolygon = DxfGeometry.CreateRectangle(1218, 18).OuterPolygon;
            uGeom.Width = 1218;
            uGeom.Height = 143;
            uGeom.NetAreaMm2 = 1218 * 18 + 2 * 18 * 125;

            PartItem uPart = new PartItem();
            uPart.Selected = true;
            uPart.Name = "U_CHANNEL";
            uPart.Material = "SS400";
            uPart.Thickness = 2;
            uPart.Length = 1218;
            uPart.Width = 143;
            uPart.Quantity = 6;
            uPart.Geometry = uGeom;

            PartItem strip371 = PartItem.CreateManual("STRIP_371", "SS400", 2, 371, 50, 12);

            NestingSettings sU = new NestingSettings();
            sU.AllowedSheetSizes = new List<SheetSizeOption> { new SheetSizeOption(3000, 1500) };
            sU.Kerf = 2;
            sU.EdgeMargin = 10;
            sU.RotationStepDeg = 15;

            NestingResult rU = NestingEngine.Run(new List<PartItem> { uPart, strip371 }, sU);
            foreach (NestedSheet sh in rU.Sheets)
            {
                for (int i = 0; i < sh.PlacedParts.Count; i++)
                {
                    for (int j = i + 1; j < sh.PlacedParts.Count; j++)
                    {
                        Assert(!PreviewCanvas.PartsActuallyOverlap(sh.PlacedParts[i], sh.PlacedParts[j]),
                            string.Format("Thin-ear U-channel collision between {0} and {1} on sheet #{2}",
                                sh.PlacedParts[i].DisplayName, sh.PlacedParts[j].DisplayName, sh.SheetNumber));
                    }
                }
            }
            Console.WriteLine("PASS: Thin-ear U-channel zero collisions (" + rU.GetSummaryBreakdown() + ")");

            // 17. 180-degree head-to-tail interlocking (-X/-Y + multi-sheet accounting)
            DxfGeometry chamferGeom = new DxfGeometry();
            List<Point2D> chamferPts = new List<Point2D>
            {
                new Point2D(70, 0),
                new Point2D(149, 0),
                new Point2D(149, 110),
                new Point2D(0, 110),
                new Point2D(0, 70)
            };
            chamferGeom.Polylines.Add(new Polyline2D(chamferPts, true, "0"));
            chamferGeom.OuterPolygon = new List<Point2D>(chamferPts);
            chamferGeom.NetAreaMm2 = DxfGeometry.PolygonArea(chamferPts);
            chamferGeom.Normalize();

            PartItem chamferPart68 = new PartItem
            {
                Name = "SBSP-P04-02-05",
                Material = "SS400",
                Thickness = 2,
                Length = chamferGeom.Width,
                Width = chamferGeom.Height,
                Quantity = 68,
                Selected = true,
                Geometry = chamferGeom
            };
            NestingSettings s17 = new NestingSettings
            {
                SheetLength = 2500,
                SheetWidth = 1220,
                EdgeMargin = 10,
                Kerf = 2,
                SetMultiplier = 1,
                RotationStepDeg = 15
            };
            NestingResult r17 = NestingEngine.Run(new List<PartItem> { chamferPart68 }, s17);
            Assert(r17.Sheets.Count == 1, "Expected 68 chamfered parts on 1 sheet, got " + r17.Sheets.Count);
            int placed17 = 0;
            int rot180Or270 = 0;
            foreach (NestedSheet sh in r17.Sheets)
            {
                placed17 += sh.PlacedParts.Count;
                for (int i = 0; i < sh.PlacedParts.Count; i++)
                {
                    double rot = ((sh.PlacedParts[i].RotationDeg % 360.0) + 360.0) % 360.0;
                    if (Math.Abs(rot - 180.0) < 5.0 || Math.Abs(rot - 270.0) < 5.0) rot180Or270++;
                    for (int j = i + 1; j < sh.PlacedParts.Count; j++)
                    {
                        Assert(!PreviewCanvas.PartsActuallyOverlap(sh.PlacedParts[i], sh.PlacedParts[j]),
                            "Collision in Test 17 (68 parts)");
                    }
                }
            }
            Assert(placed17 == 68, "Expected 68 placed parts, got " + placed17);
            Assert(rot180Or270 >= 30, "Expected >= 30 interlocked 180/270-deg parts, got " + rot180Or270);

            PartItem chamferPart200 = new PartItem
            {
                Name = "SBSP-P04-02-05",
                Material = "SS400",
                Thickness = 2,
                Length = chamferGeom.Width,
                Width = chamferGeom.Height,
                Quantity = 200,
                Selected = true,
                Geometry = chamferGeom
            };
            NestingResult r17Multi = NestingEngine.Run(new List<PartItem> { chamferPart200 }, s17);
            int placed17Multi = 0;
            foreach (NestedSheet sh in r17Multi.Sheets)
            {
                placed17Multi += sh.PlacedParts.Count;
                for (int i = 0; i < sh.PlacedParts.Count; i++)
                {
                    for (int j = i + 1; j < sh.PlacedParts.Count; j++)
                    {
                        Assert(!PreviewCanvas.PartsActuallyOverlap(sh.PlacedParts[i], sh.PlacedParts[j]),
                            "Collision in Test 17 (200 parts)");
                    }
                }
            }
            Assert(placed17Multi == 200, "Expected 200 placed parts across sheets, got " + placed17Multi);
            Console.WriteLine("PASS: 180-deg interlocking (-X/-Y + multi-sheet: " + rot180Or270 + "/68 rotated, 200-> " + r17Multi.Sheets.Count + " sheets)");

            Console.WriteLine("ALL TESTS PASSED");
            return 0;
        }

        private static void WriteMultiPartTestDxf(string path)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("0\r\nSECTION\r\n2\r\nENTITIES");

            // Part 1: 400x200 rect at (0,0) + 2 holes + TEXT "P_LEFT_SL3"
            sb.AppendLine("0\r\nLWPOLYLINE\r\n8\r\n0\r\n90\r\n4\r\n70\r\n1");
            sb.AppendLine("10\r\n0\r\n20\r\n0\r\n10\r\n400\r\n20\r\n0\r\n10\r\n400\r\n20\r\n200\r\n10\r\n0\r\n20\r\n200");
            sb.AppendLine("0\r\nCIRCLE\r\n8\r\n0\r\n10\r\n60\r\n20\r\n100\r\n40\r\n10");
            sb.AppendLine("0\r\nCIRCLE\r\n8\r\n0\r\n10\r\n340\r\n20\r\n100\r\n40\r\n10");
            sb.AppendLine("0\r\nTEXT\r\n8\r\n0\r\n10\r\n150\r\n20\r\n-40\r\n40\r\n20\r\n1\r\nP_LEFT_SL3");

            // Part 2: 300x300 LINE+ARC at (800,0) + 1 hole + TEXT "P_MID"
            AppendLine(sb, 810, 0, 1090, 0);
            AppendLine(sb, 1100, 10, 1100, 290);
            AppendLine(sb, 1090, 300, 810, 300);
            AppendLine(sb, 800, 290, 800, 10);
            AppendArc(sb, 810, 10, 10, 180, 270);
            AppendArc(sb, 1090, 10, 10, 270, 360);
            AppendArc(sb, 1090, 290, 10, 0, 90);
            AppendArc(sb, 810, 290, 10, 90, 180);
            sb.AppendLine("0\r\nCIRCLE\r\n8\r\n0\r\n10\r\n950\r\n20\r\n150\r\n40\r\n12");
            sb.AppendLine("0\r\nTEXT\r\n8\r\n0\r\n10\r\n920\r\n20\r\n-40\r\n40\r\n20\r\n1\r\nP_MID");

            // Part 3: 500x150 rect at (1600,0) with NO text
            sb.AppendLine("0\r\nLWPOLYLINE\r\n8\r\n0\r\n90\r\n4\r\n70\r\n1");
            sb.AppendLine("10\r\n1600\r\n20\r\n0\r\n10\r\n2100\r\n20\r\n0\r\n10\r\n2100\r\n20\r\n150\r\n10\r\n1600\r\n20\r\n150");

            sb.AppendLine("0\r\nENDSEC\r\n0\r\nEOF");
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }

        private static void VerifyNoBoundingBoxOverlaps(NestingResult res)
        {
            foreach (NestedSheet s in res.Sheets)
            {
                for (int i = 0; i < s.PlacedParts.Count; i++)
                {
                    PlacedPart a = s.PlacedParts[i];
                    for (int j = i + 1; j < s.PlacedParts.Count; j++)
                    {
                        PlacedPart b = s.PlacedParts[j];
                        bool ox = a.X < b.X + b.PlacedLength - 0.5 && a.X + a.PlacedLength > b.X + 0.5;
                        bool oy = a.Y < b.Y + b.PlacedWidth - 0.5 && a.Y + a.PlacedWidth > b.Y + 0.5;
                        Assert(!(ox && oy),
                            string.Format("Overlap detected between {0} and {1} on sheet #{2}", a.DisplayName, b.DisplayName, s.SheetNumber));
                    }
                }
            }
        }

        private static void WriteSolidWorksLineArcSlotDxf(string path, double w, double h, double r)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("0\r\nSECTION\r\n2\r\nENTITIES");
            // 4 straight edge LINEs
            AppendLine(sb, r, 0, w - r, 0);
            AppendLine(sb, w, r, w, h - r);
            AppendLine(sb, w - r, h, r, h);
            AppendLine(sb, 0, h - r, 0, r);
            // 4 corner ARCs
            AppendArc(sb, r, r, r, 180, 270);
            AppendArc(sb, w - r, r, r, 270, 360);
            AppendArc(sb, w - r, h - r, r, 0, 90);
            AppendArc(sb, r, h - r, r, 90, 180);
            // 6 bolt hole CIRCLEs (R=5)
            double[,] holes = new double[,]
            {
                { 40, 40 }, { w - 40, 40 },
                { 40, h * 0.5 }, { w - 40, h * 0.5 },
                { 40, h - 40 }, { w - 40, h - 40 }
            };
            for (int i = 0; i < 6; i++)
            {
                sb.AppendLine("0\r\nCIRCLE\r\n8\r\n0");
                sb.AppendLine("10\r\n" + holes[i, 0]);
                sb.AppendLine("20\r\n" + holes[i, 1]);
                sb.AppendLine("40\r\n5");
            }
            // 1 internal closed LWPOLYLINE slot (15 x 300)
            sb.AppendLine("0\r\nLWPOLYLINE\r\n8\r\n0\r\n90\r\n4\r\n70\r\n1");
            sb.AppendLine("10\r\n120\r\n20\r\n100");
            sb.AppendLine("10\r\n135\r\n20\r\n100");
            sb.AppendLine("10\r\n135\r\n20\r\n400");
            sb.AppendLine("10\r\n120\r\n20\r\n400");

            sb.AppendLine("0\r\nENDSEC\r\n0\r\nEOF");
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }

        private static void AppendLine(StringBuilder sb, double x1, double y1, double x2, double y2)
        {
            sb.AppendLine("0\r\nLINE\r\n8\r\n0");
            sb.AppendLine("10\r\n" + x1 + "\r\n20\r\n" + y1);
            sb.AppendLine("11\r\n" + x2 + "\r\n21\r\n" + y2);
        }

        private static void AppendArc(StringBuilder sb, double cx, double cy, double r, double sa, double ea)
        {
            sb.AppendLine("0\r\nARC\r\n8\r\n0");
            sb.AppendLine("10\r\n" + cx + "\r\n20\r\n" + cy);
            sb.AppendLine("40\r\n" + r);
            sb.AppendLine("50\r\n" + sa + "\r\n51\r\n" + ea);
        }

        private static void VerifyBoundsAndCount(NestingResult res, List<PartItem> parts)
        {
            int expectedTotalParts = parts.Sum(p => p.Quantity);
            int actualTotalParts = res.Sheets.Sum(s => s.PlacedParts.Count);
            Assert(actualTotalParts == expectedTotalParts,
                string.Format("Part count mismatch: expected {0}, placed {1}", expectedTotalParts, actualTotalParts));

            foreach (NestedSheet s in res.Sheets)
            {
                foreach (PlacedPart pp in s.PlacedParts)
                {
                    Assert(pp.X >= s.EdgeMargin - 1.0 && pp.Y >= s.EdgeMargin - 1.0,
                        string.Format("Part {0} violates margin on sheet #{1}", pp.DisplayName, s.SheetNumber));
                    Assert(pp.X + pp.PlacedLength <= s.SheetLength - s.EdgeMargin + 1.0 &&
                           pp.Y + pp.PlacedWidth <= s.SheetWidth - s.EdgeMargin + 1.0,
                        string.Format("Part {0} out of bounds on sheet #{1}", pp.DisplayName, s.SheetNumber));
                }
            }
        }

        private static void Assert(bool cond, string msg)
        {
            if (!cond)
            {
                Console.Error.WriteLine("FAIL: " + msg);
                Environment.Exit(1);
            }
        }
    }
}
