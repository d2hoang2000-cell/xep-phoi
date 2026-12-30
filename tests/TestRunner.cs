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
            Assert(mpParts.Count == 3, "ParseMultiParts expected 3 parts, got " + mpParts.Count + " [" +
                string.Join(", ", mpParts.Select(x => x.Name + ":" + x.Length + "x" + x.Width).ToArray()) + "]");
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

            // 18. ParseMultiParts with enclosing group frame ("3 mm 5052"), rotation deduplication, mirror separation, and named merge
            string multiDedupPath = Path.Combine(Path.GetTempPath(), "multi_dedup_test.dxf");
            WriteMultiDedupTestDxf(multiDedupPath);
            List<PartItem> dedupParts = DxfParser.ParseMultiParts(multiDedupPath, "CT", 0, true);
            Assert(dedupParts.Count == 3, "Expected 3 merged part groups, got " + dedupParts.Count +
                (dedupParts.Count > 0 ? (" [0]=" + dedupParts[0].Name + " " + dedupParts[0].Length + "x" + dedupParts[0].Width + " qty=" + dedupParts[0].Quantity) : ""));
            int totalDedupQty = 0;
            bool foundQty3 = false, foundQty1Mirror = false, foundNamed2 = false;
            foreach (PartItem dp in dedupParts)
            {
                totalDedupQty += dp.Quantity;
                Assert(string.Equals(dp.Material, "5052", StringComparison.OrdinalIgnoreCase), "Expected Material 5052, got " + dp.Material);
                Assert(Math.Abs(dp.Thickness - 3.0) < 0.01, "Expected Thickness 3, got " + dp.Thickness);
                if (dp.Name == "PART_A" && dp.Quantity == 2) foundNamed2 = true;
                else if (dp.Quantity == 3) foundQty3 = true;
                else if (dp.Quantity == 1) foundQty1Mirror = true;
            }
            Assert(totalDedupQty == 6 && foundQty3 && foundQty1Mirror && foundNamed2,
                "Unexpected Test 18 breakdown: totalQty=" + totalDedupQty);
            Console.WriteLine("PASS: ParseMultiParts frame filter (3 mm 5052) + rotation merge (3+1 mirror+2 named = 3 rows, SL=6)");

            // 19. Priority 1: BLOCK (INSERT) parts ignore stray exploded letters and non-cutting layers
            string blockMultiPath = Path.Combine(Path.GetTempPath(), "block_multi_test.dxf");
            WriteBlockMultiTestDxf(blockMultiPath);
            List<PartItem> blkParts = DxfParser.ParseMultiParts(blockMultiPath, "CT", 2, true);
            Assert(blkParts.Count == 2, "Expected 2 block part groups (BRACKET_1 x2, PLATE_2 x1), got " + blkParts.Count);
            PartItem bp1 = blkParts.Find(x => x.Name == "BRACKET_1");
            PartItem bp2 = blkParts.Find(x => x.Name == "PLATE_2");
            Assert(bp1 != null && bp1.Quantity == 2, "Expected BRACKET_1 qty=2");
            Assert(bp2 != null && bp2.Quantity == 1, "Expected PLATE_2 qty=1");
            Console.WriteLine("PASS: ParseMultiParts Block INSERT priority (BRACKET_1 qty=2, PLATE_2 qty=1, stray clutter ignored)");

            // 20. Oversized sheet rule: standard thickness (5052 3mm) stays on 1220x2500 even when 2000x6000 is checked;
            // oversized thickness (5052 4mm with 3290x526 part) uses 2000x6000 only while oversized parts remain.
            List<PartItem> ruleParts = new List<PartItem>
            {
                new PartItem { Name = "P3_A", Material = "5052", Thickness = 3, Length = 800, Width = 400, Quantity = 10, Selected = true, Geometry = DxfGeometry.CreateRectangle(800, 400) },
                new PartItem { Name = "P4_LONG", Material = "5052", Thickness = 4, Length = 3290, Width = 526, Quantity = 2, Selected = true, Geometry = DxfGeometry.CreateRectangle(3290, 526) },
                new PartItem { Name = "P4_SMALL", Material = "5052", Thickness = 4, Length = 500, Width = 400, Quantity = 4, Selected = true, Geometry = DxfGeometry.CreateRectangle(500, 400) }
            };
            NestingSettings s20 = new NestingSettings
            {
                SheetLength = 2500,
                SheetWidth = 1220,
                EdgeMargin = 10,
                Kerf = 2,
                SetMultiplier = 1,
                RotationStepDeg = 15,
                AllowedSheetSizes = new List<SheetSizeOption>
                {
                    new SheetSizeOption(1220, 2500),
                    new SheetSizeOption(2000, 6000)
                }
            };
            NestingResult r20 = NestingEngine.Run(ruleParts, s20);
            int sheets3mm = 0;
            bool saw4mm6000 = false;
            foreach (NestedSheet sh in r20.Sheets)
            {
                if (Math.Abs(sh.Thickness - 3.0) < 0.05)
                {
                    sheets3mm++;
                    Assert(Math.Abs(sh.SheetLength - 2500) < 1 && Math.Abs(sh.SheetWidth - 1220) < 1,
                        "5052 3mm must only use 2500x1220, got " + sh.SheetLength + "x" + sh.SheetWidth);
                }
                else if (Math.Abs(sh.Thickness - 4.0) < 0.05)
                {
                    if (Math.Abs(sh.SheetLength - 6000) < 1 && Math.Abs(sh.SheetWidth - 2000) < 1) saw4mm6000 = true;
                }
            }
            Assert(sheets3mm >= 1 && saw4mm6000, "Expected 3mm on 2500x1220 and 4mm using 6000x2000");
            VerifyNoBoundingBoxOverlaps(r20);
            Console.WriteLine("PASS: Oversized-sheet rule (" + r20.GetSummaryBreakdown() + ")");

            // 21. Overlapping-bbox curved parts stay separate while real inner holes still merge
            string curvedNestPath = Path.Combine(Path.GetTempPath(), "curved_nest_test.dxf");
            WriteCurvedNestedTestDxf(curvedNestPath);
            List<PartItem> curvedParts = DxfParser.ParseMultiParts(curvedNestPath, "CT", 3, true);
            Assert(curvedParts.Count == 2, "Expected 2 separate curved parts (not merged by bbox overlap), got " + curvedParts.Count);
            int holesSum = 0;
            foreach (PartItem cp in curvedParts) holesSum += (cp.Geometry != null && cp.Geometry.Holes != null) ? cp.Geometry.Holes.Count : 0;
            Assert(holesSum == 1, "Expected 1 inner circle hole preserved inside bottom curved part, got " + holesSum);
            Console.WriteLine("PASS: Overlapping-bbox curved parts separated cleanly (2 parts, 1 inner hole)");

            // 22. Layer/color/open-curve/off-layer/title-block-junk filtering in ParseMultiParts
            string filterDxfPath = Path.Combine(Path.GetTempPath(), "layer_color_filter_test.dxf");
            WriteLayerColorFilterTestDxf(filterDxfPath);
            List<PartItem> filteredParts = DxfParser.ParseMultiParts(filterDxfPath, "CT", 0, false);
            if (filteredParts.Count != 2)
            {
                foreach (PartItem fp in filteredParts)
                    Console.WriteLine("  GOT: " + fp.Name + " " + fp.Length + "x" + fp.Width + " mat=" + fp.Material + " thk=" + fp.Thickness);
            }
            Assert(filteredParts.Count == 2, "Expected exactly 2 real white closed parts, got " + filteredParts.Count);
            foreach (PartItem fp in filteredParts)
            {
                Assert(Math.Abs(fp.Thickness - 3.0) < 0.05 && string.Equals(fp.Material, "5052", StringComparison.OrdinalIgnoreCase),
                    "Expected 5052 3mm from green frame, got " + fp.Material + " " + fp.Thickness);
            }
            Console.WriteLine("PASS: Non-cutting layer/color/open-curve/off-layer/title-block junk filtered cleanly (2 parts)");

            // 23. Open-line tick INSERT blocks do NOT hijack Priority 1, and unjoined 4-LINE plates stitch without needing Join
            string tickUnjoinedPath = Path.Combine(Path.GetTempPath(), "tick_block_unjoined_test.dxf");
            WriteUnjoinedAndOpenTickBlockDxf(tickUnjoinedPath);
            List<PartItem> tickParts = DxfParser.ParseMultiParts(tickUnjoinedPath, "CT", 0, true);
            Assert(tickParts.Count == 1, "Expected 1 deduplicated 500x200 plate, got " + tickParts.Count);
            Assert(tickParts[0].Quantity == 2, "Expected Quantity=2 for 2 unjoined 500x200 plates, got " + tickParts[0].Quantity);
            Assert(Math.Abs(tickParts[0].Length - 500) < 1.0 && Math.Abs(tickParts[0].Width - 200) < 1.0,
                "Expected 500x200 plate, got " + tickParts[0].Length + "x" + tickParts[0].Width);
            Console.WriteLine("PASS: Open tick blocks ignored & unjoined 4-LINE plates stitched + deduplicated (qty=2)");

            // 24. White rect plate with 2 inner cutouts + gapped multi-segment curved plate NOT dropped by frame/closed checks
            string noDropPath = Path.Combine(Path.GetTempPath(), "no_drop_plates_test.dxf");
            WriteFrameWithCutoutsAndGapsTestDxf(noDropPath);
            List<PartItem> noDropParts = DxfParser.ParseMultiParts(noDropPath, "CT", 0, false);
            Assert(noDropParts.Count == 4, "Expected all 4 parts inside 4 mm 5052 frame, got " + noDropParts.Count);
            foreach (PartItem np in noDropParts)
            {
                Assert(Math.Abs(np.Thickness - 4.0) < 0.05 && string.Equals(np.Material, "5052", StringComparison.OrdinalIgnoreCase),
                    "Expected 5052 4mm from green frame, got " + np.Material + " " + np.Thickness);
            }
            Console.WriteLine("PASS: White plate with 2 cutouts + gapped multi-segment curved plate preserved cleanly (4 parts)");

            // 25. Multi-height DXF row spacing (no header overlap) + MARKING layer preservation in exported DXF
            string markSrcDxf = Path.Combine(Path.GetTempPath(), "marking_src_test.dxf");
            WriteMarkingPreservationTestDxf(markSrcDxf);
            List<PartItem> markParts = DxfParser.ParseMultiParts(markSrcDxf, "CT", 3, false);
            Assert(markParts.Count == 1, "Expected 1 part with marking line, got " + markParts.Count);
            Assert(markParts[0].Geometry != null && markParts[0].Geometry.MarkingLines.Count == 1,
                "Expected 1 MarkingLine attached to part, got " + (markParts[0].Geometry == null ? 0 : markParts[0].Geometry.MarkingLines.Count));

            NestingResult res25 = new NestingResult();
            NestedSheet row1Sh = new NestedSheet();
            row1Sh.SheetNumber = 1; row1Sh.Material = "5052"; row1Sh.Thickness = 3;
            row1Sh.SheetLength = 2500; row1Sh.SheetWidth = 1220; row1Sh.EdgeMargin = 10;
            PlacedPart ppMark = new PlacedPart();
            ppMark.Part = markParts[0]; ppMark.DisplayName = markParts[0].Name;
            ppMark.X = 10; ppMark.Y = 10;
            ppMark.Geometry = markParts[0].Geometry.GetRotated(90);
            ppMark.PlacedLength = ppMark.Geometry.Width; ppMark.PlacedWidth = ppMark.Geometry.Height;
            row1Sh.PlacedParts.Add(ppMark);

            NestedSheet row2Sh = new NestedSheet();
            row2Sh.SheetNumber = 1; row2Sh.Material = "5052"; row2Sh.Thickness = 4;
            row2Sh.SheetLength = 6000; row2Sh.SheetWidth = 2000; row2Sh.EdgeMargin = 10;
            res25.Sheets.Add(row1Sh);
            res25.Sheets.Add(row2Sh);

            string outDxf25 = Path.Combine(Path.GetTempPath(), "marking_and_rows_out.dxf");
            DxfWriter.SaveNestingDxf(outDxf25, res25);
            string dxf25Content = File.ReadAllText(outDxf25);
            Assert(dxf25Content.Contains("\r\nMARKING\r\n") || dxf25Content.Contains("\nMARKING\n"),
                "Exported DXF must contain MARKING layer");
            // Row 1 is at y=0 (height 1220); Row 2 (height 2000) must sit strictly below y=0 (top+header < 0)
            Assert(dxf25Content.Contains("-2500"),
                "Row 2 (2000mm tall) must be placed at y=-2500 below Row 1 (y=0) to prevent header overlap");
            Console.WriteLine("PASS: Multi-height DXF row spacing (no header overlap) & MARKING layer preserved in exported DXF");

            // 26. DXF unit scaling ($INSUNITS=1 Inches -> *25.4 mm) for both ParseFile and ParseMultiParts
            string inchDxfPath = Path.Combine(Path.GetTempPath(), "inch_units_test.dxf");
            WriteInchUnitsTestDxf(inchDxfPath);
            PartItem inchSingle = DxfParser.ParseFile(inchDxfPath);
            Assert(inchSingle.Length < 100 && inchSingle.Width < 30,
                "$INSUNITS=1 must stay 1:1 like CAD display, got " + inchSingle.Length + "x" + inchSingle.Width);
            Assert(inchSingle.Geometry != null && inchSingle.Geometry.Holes.Count == 1 &&
                   Math.Abs(inchSingle.Geometry.Holes[0].Radius - 0.5) < 0.05,
                "Expected raw 0.5 hole radius");
            List<PartItem> inchMulti = DxfParser.ParseMultiParts(inchDxfPath, "CT", 3, false);
            Assert(inchMulti.Count == 1 && Math.Abs(inchMulti[0].Length - inchSingle.Length) < 0.2,
                "Expected ParseMultiParts same raw size, got " + (inchMulti.Count > 0 ? inchMulti[0].Length : 0));
            Console.WriteLine("PASS: $INSUNITS ignored -> 1:1 dung so trong CAD");

            // 27. R12 / unitless DXF with $MEASUREMENT=0 (no $INSUNITS): small inch geometry scales x25.4, large mm stays 1:1
            string measInchPath = Path.Combine(Path.GetTempPath(), "meas0_inch_test.dxf");
            WriteMeasurementZeroTestDxf(measInchPath, 220.0, 211.2);
            PartItem measInch = DxfParser.ParseFile(measInchPath);
            Assert(Math.Abs(measInch.Length - 220.0) < 0.2 && Math.Abs(measInch.Width - 211.2) < 0.2,
                "Small mm part with $MEASUREMENT=0 must NOT be scaled x25.4, got " + measInch.Length + "x" + measInch.Width);

            string measMmPath = Path.Combine(Path.GetTempPath(), "meas0_mm_test.dxf");
            WriteMeasurementZeroTestDxf(measMmPath, 500.0, 300.0);
            PartItem measMm = DxfParser.ParseFile(measMmPath);
            Assert(Math.Abs(measMm.Length - 500.0) < 0.2 && Math.Abs(measMm.Width - 300.0) < 0.2,
                "Expected 500x300 mm preserved (not over-scaled), got " + measMm.Length + "x" + measMm.Width);
            Console.WriteLine("PASS: $MEASUREMENT=0 does not auto-scale (220x211.2 and 500x300 kept 1:1)");

            // 28. Single-circle & block-only $MEASUREMENT=0 inch scaling + GetAppliedUnitScale + Clone/Scale undo safety
            string circMeas0Path = Path.Combine(Path.GetTempPath(), "meas0_circle_test.dxf");
            WriteCircleMeasurementZeroTestDxf(circMeas0Path, 5.0); // R=5" -> D=10" = 254.0mm
            PartItem circMeas0 = DxfParser.ParseFile(circMeas0Path);
            Assert(Math.Abs(circMeas0.Length - 10.0) < 0.2 && Math.Abs(circMeas0.Width - 10.0) < 0.2,
                "Expected 10x10 (no auto scale) from R=5 circle with $MEASUREMENT=0, got " + circMeas0.Length + "x" + circMeas0.Width);
            Assert(Math.Abs(DxfParser.GetAppliedUnitScale(circMeas0Path) - 1.0) < 0.01,
                "Expected GetAppliedUnitScale == 1.0 for $MEASUREMENT=0 circle DXF");
            Assert(Math.Abs(DxfParser.GetAppliedUnitScale(measMmPath) - 1.0) < 0.01,
                "Expected GetAppliedUnitScale == 1.0 for large mm DXF");

            DxfGeometry origSnapGeom = DxfGeometry.CreateRectangle(80.8, 19.3);
            DxfGeometry clonedScaled = origSnapGeom.Clone();
            clonedScaled.Scale(25.4);
            Assert(Math.Abs(origSnapGeom.Width - 80.8) < 0.05 && Math.Abs(clonedScaled.Width - 2052.32) < 0.1,
                "Clone+Scale must preserve original geometry for Ctrl+Z undo");
            Console.WriteLine("PASS: Circle $MEASUREMENT=0 kept 1:1, GetAppliedUnitScale guard & Clone+Scale undo safety");

            // 29. Loose unjoined notched bracket sketch (4.0" x 2.5" < 5, 6 small R=0.12" holes, dashed fold line, INSUNITS=0 + fallbackUnitScale=25.4)
            string looseSketchPath = Path.Combine(Path.GetTempPath(), "loose_inch_bracket_sketch.dxf");
            WriteLooseInchBracketSketchDxf(looseSketchPath);
            List<PartItem> sketchParts = DxfParser.ParseMultiParts(looseSketchPath, "CT", 2, true, 25.4, false);
            Assert(sketchParts.Count == 1, "Expected 1 bracket part from loose inch sketch, got " + sketchParts.Count);
            Assert(Math.Abs(sketchParts[0].Length - 101.6) < 0.3 && Math.Abs(sketchParts[0].Width - 63.5) < 0.3,
                "Expected 101.6x63.5 mm from 4.0\"x2.5\" loose sketch, got " + sketchParts[0].Length + "x" + sketchParts[0].Width);
            Assert(sketchParts[0].Geometry != null && sketchParts[0].Geometry.Holes.Count == 6,
                "Expected all 6 small bolt holes preserved inside bracket, got " + (sketchParts[0].Geometry == null ? 0 : sketchParts[0].Geometry.Holes.Count));
            Console.WriteLine("PASS: Loose unjoined inch bracket sketch (101.6x63.5 mm, 6 small holes, dashed fold line) parsed cleanly");

            // 30. TOTAL drawing (GopBanVe_CADian.lsp): wide strip above small parts in DTC_FRAME_RED boxes + per-row SS400 2 / SS400 3 headers
            string totalRedPath = Path.Combine(Path.GetTempPath(), "total_red_frame_multi_row.dxf");
            WriteTotalRedFrameMultiRowTestDxf(totalRedPath, true);
            List<PartItem> totalRedParts = DxfParser.ParseMultiParts(totalRedPath, "CT", 0, true);
            Assert(totalRedParts.Count == 3, "Expected 3 parts from TOTAL red-frame drawing, got " + totalRedParts.Count);
            PartItem pStrip = totalRedParts.FirstOrDefault(p => p.Name == "ASP-P01-1800 x 40 x 2-01");
            PartItem pSmall1 = totalRedParts.FirstOrDefault(p => p.Name == "ASP-GSMB-T01-01");
            PartItem pSmall2 = totalRedParts.FirstOrDefault(p => p.Name == "SBSP-P04-02-03");
            Assert(pStrip != null && pStrip.Quantity == 1 && pStrip.Material == "SS400" && Math.Abs(pStrip.Thickness - 2.0) < 0.05,
                "Strip part mismatch in TOTAL red-frame test");
            Assert(pSmall1 != null && pSmall1.Quantity == 2 && pSmall1.Material == "SS400" && Math.Abs(pSmall1.Thickness - 3.0) < 0.05,
                "Small part 1 (64.8x30 in 450x120 red box) mismatch in TOTAL red-frame test");
            Assert(pSmall2 != null && pSmall2.Quantity == 2 && pSmall2.Material == "SS400" && Math.Abs(pSmall2.Thickness - 3.0) < 0.05,
                "Small part 2 (111.5x45.5 below strip) mismatch in TOTAL red-frame test");
            Console.WriteLine("PASS: TOTAL drawing with DTC_FRAME_RED preserves exact names, _SL quantities, and row thicknesses");

            // 31. Same multi-row layout WITHOUT DTC_FRAME_RED boxes (bbox-edge + text-width fallback)
            string totalNoRedPath = Path.Combine(Path.GetTempPath(), "total_no_red_frame_multi_row.dxf");
            WriteTotalRedFrameMultiRowTestDxf(totalNoRedPath, false);
            List<PartItem> totalNoRedParts = DxfParser.ParseMultiParts(totalNoRedPath, "CT", 0, true);
            Assert(totalNoRedParts.Count == 3, "Expected 3 parts from TOTAL no-frame drawing, got " + totalNoRedParts.Count);
            PartItem npStrip = totalNoRedParts.FirstOrDefault(p => p.Name == "ASP-P01-1800 x 40 x 2-01");
            PartItem npSmall1 = totalNoRedParts.FirstOrDefault(p => p.Name == "ASP-GSMB-T01-01");
            PartItem npSmall2 = totalNoRedParts.FirstOrDefault(p => p.Name == "SBSP-P04-02-03");
            Assert(npStrip != null && npStrip.Quantity == 1 && npStrip.Material == "SS400" && Math.Abs(npStrip.Thickness - 2.0) < 0.05,
                "Strip part mismatch in TOTAL no-frame fallback test");
            Assert(npSmall1 != null && npSmall1.Quantity == 2 && npSmall1.Material == "SS400" && Math.Abs(npSmall1.Thickness - 3.0) < 0.05,
                "Small part 1 mismatch in TOTAL no-frame fallback test");
            Assert(npSmall2 != null && npSmall2.Quantity == 2 && npSmall2.Material == "SS400" && Math.Abs(npSmall2.Thickness - 3.0) < 0.05,
                "Small part 2 mismatch in TOTAL no-frame fallback test");
            Console.WriteLine("PASS: TOTAL layout without red boxes preserves exact names, _SL quantities, and row thicknesses");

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
            System.Globalization.CultureInfo inv = System.Globalization.CultureInfo.InvariantCulture;
            sb.AppendLine("0\r\nLINE\r\n8\r\n0");
            sb.AppendLine("10\r\n" + x1.ToString(inv) + "\r\n20\r\n" + y1.ToString(inv));
            sb.AppendLine("11\r\n" + x2.ToString(inv) + "\r\n21\r\n" + y2.ToString(inv));
        }

        private static void AppendArc(StringBuilder sb, double cx, double cy, double r, double sa, double ea)
        {
            System.Globalization.CultureInfo inv = System.Globalization.CultureInfo.InvariantCulture;
            sb.AppendLine("0\r\nARC\r\n8\r\n0");
            sb.AppendLine("10\r\n" + cx.ToString(inv) + "\r\n20\r\n" + cy.ToString(inv));
            sb.AppendLine("40\r\n" + r.ToString(inv));
            sb.AppendLine("50\r\n" + sa.ToString(inv) + "\r\n51\r\n" + ea.ToString(inv));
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

        private static void AppendPoly(StringBuilder sb, double[] xy)
        {
            int count = xy.Length / 2;
            sb.AppendLine("0\r\nLWPOLYLINE\r\n8\r\n0\r\n90\r\n" + count + "\r\n70\r\n1");
            for (int i = 0; i < xy.Length; i += 2)
            {
                sb.AppendLine("10\r\n" + xy[i].ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) +
                              "\r\n20\r\n" + xy[i + 1].ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
            }
        }

        private static void WriteMultiDedupTestDxf(string path)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("0\r\nSECTION\r\n2\r\nENTITIES");

            // Outer group frame 2000x1000 with "3 mm 5052" text near top-left
            AppendPoly(sb, new double[] { 0, 0, 2000, 0, 2000, 1000, 0, 1000 });
            sb.AppendLine("0\r\nTEXT\r\n8\r\n0\r\n10\r\n40\r\n20\r\n950\r\n40\r\n25\r\n1\r\n3 mm 5052");

            // Base L-shape: (0,0)-(120,0)-(120,30)-(30,30)-(30,60)-(0,60) at (100,100)
            double[] l0 = new double[] { 100, 100, 220, 100, 220, 130, 130, 130, 130, 160, 100, 160 };
            AppendPoly(sb, l0);

            // Same L-shape rotated 90 deg CCW around (0,0) shifted to (400,100)
            double[] l90 = new double[] { 400, 100, 400, 220, 370, 220, 370, 130, 340, 130, 340, 100 };
            AppendPoly(sb, l90);

            // Same L-shape rotated 180 deg shifted to (600,200)
            double[] l180 = new double[] { 600, 200, 480, 200, 480, 170, 570, 170, 570, 140, 600, 140 };
            AppendPoly(sb, l180);

            // Mirrored L-shape (reflection: x -> -x) shifted to (800,100) — must NOT merge!
            double[] lMirror = new double[] { 800, 100, 680, 100, 680, 130, 770, 130, 770, 160, 800, 160 };
            AppendPoly(sb, lMirror);

            // Two named rectangular parts PART_A (200x80) at (100,500) and (400,500)
            AppendPoly(sb, new double[] { 100, 500, 300, 500, 300, 580, 100, 580 });
            sb.AppendLine("0\r\nTEXT\r\n8\r\n0\r\n10\r\n150\r\n20\r\n535\r\n40\r\n20\r\n1\r\nPART_A");

            AppendPoly(sb, new double[] { 400, 500, 600, 500, 600, 580, 400, 580 });
            sb.AppendLine("0\r\nTEXT\r\n8\r\n0\r\n10\r\n450\r\n20\r\n535\r\n40\r\n20\r\n1\r\nPART_A");

            sb.AppendLine("0\r\nENDSEC\r\n0\r\nEOF");
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }

        private static void WriteBlockMultiTestDxf(string path)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("0\r\nSECTION\r\n2\r\nBLOCKS");

            // Block BRACKET_1: 200x100
            sb.AppendLine("0\r\nBLOCK\r\n8\r\n0\r\n2\r\nBRACKET_1\r\n70\r\n0\r\n10\r\n0\r\n20\r\n0\r\n30\r\n0");
            AppendPoly(sb, new double[] { 0, 0, 200, 0, 200, 100, 0, 100 });
            sb.AppendLine("0\r\nENDBLK\r\n8\r\n0");

            // Block PLATE_2: 300x150
            sb.AppendLine("0\r\nBLOCK\r\n8\r\n0\r\n2\r\nPLATE_2\r\n70\r\n0\r\n10\r\n0\r\n20\r\n0\r\n30\r\n0");
            AppendPoly(sb, new double[] { 0, 0, 300, 0, 300, 150, 0, 150 });
            sb.AppendLine("0\r\nENDBLK\r\n8\r\n0");
            sb.AppendLine("0\r\nENDSEC");

            sb.AppendLine("0\r\nSECTION\r\n2\r\nENTITIES");
            // 2 INSERTs of BRACKET_1 (0 deg and 90 deg)
            sb.AppendLine("0\r\nINSERT\r\n8\r\n0\r\n2\r\nBRACKET_1\r\n10\r\n0\r\n20\r\n0\r\n41\r\n1\r\n42\r\n1\r\n50\r\n0");
            sb.AppendLine("0\r\nINSERT\r\n8\r\n0\r\n2\r\nBRACKET_1\r\n10\r\n400\r\n20\r\n0\r\n41\r\n1\r\n42\r\n1\r\n50\r\n90");
            // 1 INSERT of PLATE_2
            sb.AppendLine("0\r\nINSERT\r\n8\r\n0\r\n2\r\nPLATE_2\r\n10\r\n700\r\n20\r\n0\r\n41\r\n1\r\n42\r\n1\r\n50\r\n0");

            // Loose exploded tiny letter (8x5) & stray MARKING layer polyline outside blocks
            AppendPoly(sb, new double[] { 10, 250, 18, 250, 18, 255, 10, 255 });
            sb.AppendLine("0\r\nLWPOLYLINE\r\n8\r\nMARKING\r\n90\r\n4\r\n70\r\n1");
            sb.AppendLine("10\r\n50\r\n20\r\n250\r\n10\r\n150\r\n20\r\n250\r\n10\r\n150\r\n20\r\n300\r\n10\r\n50\r\n20\r\n300");

            sb.AppendLine("0\r\nENDSEC\r\n0\r\nEOF");
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }

        private static void WriteCurvedNestedTestDxf(string path)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("0\r\nSECTION\r\n2\r\nENTITIES");

            // Bottom arch plate: y=0 along bottom, curved top peaking at y=300 at x=500, ending at (1000, 120)
            AppendPoly(sb, new double[] {
                0, 80,
                250, 220,
                500, 300,
                750, 250,
                1000, 120,
                1000, 0,
                0, 0
            });
            // Inner hole strictly inside bottom arch plate
            sb.AppendLine("0\r\nCIRCLE\r\n8\r\n0\r\n10\r\n500\r\n20\r\n100\r\n40\r\n15");

            // Top thin curved strip sitting 20mm above bottom arch's top curve (bboxes overlap heavily in Y [100..340] vs [0..300])
            AppendPoly(sb, new double[] {
                0, 100,
                250, 240,
                500, 320,
                750, 270,
                1000, 140,
                1000, 165,
                750, 295,
                500, 345,
                250, 265,
                0, 125
            });

            sb.AppendLine("0\r\nENDSEC\r\n0\r\nEOF");
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }

        private static void WriteLayerColorFilterTestDxf(string path)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("0\r\nSECTION\r\n2\r\nTABLES\r\n0\r\nTABLE\r\n2\r\nLAYER");
            sb.AppendLine("0\r\nLAYER\r\n2\r\n0\r\n70\r\n0\r\n62\r\n7");
            sb.AppendLine("0\r\nLAYER\r\n2\r\nMARK\r\n70\r\n0\r\n62\r\n2");
            sb.AppendLine("0\r\nLAYER\r\n2\r\nOFF_LAYER\r\n70\r\n0\r\n62\r\n-7");
            sb.AppendLine("0\r\nENDTAB\r\n0\r\nENDSEC");
            sb.AppendLine("0\r\nSECTION\r\n2\r\nENTITIES");

            // Green (62=3) enclosing frame + header "3 mm 5052"
            sb.AppendLine("0\r\nLWPOLYLINE\r\n8\r\n0\r\n62\r\n3\r\n90\r\n4\r\n70\r\n1\r\n10\r\n0\r\n20\r\n0\r\n10\r\n2000\r\n20\r\n0\r\n10\r\n2000\r\n20\r\n1000\r\n10\r\n0\r\n20\r\n1000");
            sb.AppendLine("0\r\nTEXT\r\n8\r\n0\r\n10\r\n50\r\n20\r\n920\r\n1\r\n3 mm 5052");

            // 2 real white (62=7) closed parts inside green frame
            sb.AppendLine("0\r\nLWPOLYLINE\r\n8\r\n0\r\n62\r\n7\r\n90\r\n4\r\n70\r\n1\r\n10\r\n100\r\n20\r\n100\r\n10\r\n400\r\n20\r\n100\r\n10\r\n400\r\n20\r\n300\r\n10\r\n100\r\n20\r\n300");
            sb.AppendLine("0\r\nLWPOLYLINE\r\n8\r\n0\r\n62\r\n7\r\n90\r\n4\r\n70\r\n1\r\n10\r\n500\r\n20\r\n100\r\n10\r\n800\r\n20\r\n100\r\n10\r\n800\r\n20\r\n300\r\n10\r\n500\r\n20\r\n300");

            // Yellow (62=2) marking closed polyline on layer 0 (same layer, different color)
            sb.AppendLine("0\r\nLWPOLYLINE\r\n8\r\n0\r\n62\r\n2\r\n90\r\n4\r\n70\r\n1\r\n10\r\n900\r\n20\r\n100\r\n10\r\n1000\r\n20\r\n100\r\n10\r\n1000\r\n20\r\n180\r\n10\r\n900\r\n20\r\n180");

            // Open white curve/polyline on layer 0
            sb.AppendLine("0\r\nLWPOLYLINE\r\n8\r\n0\r\n62\r\n7\r\n90\r\n3\r\n70\r\n0\r\n10\r\n1100\r\n20\r\n100\r\n10\r\n1300\r\n20\r\n200\r\n10\r\n1500\r\n20\r\n150");

            // White closed rectangle on OFF_LAYER (layer turned OFF via negative color)
            sb.AppendLine("0\r\nLWPOLYLINE\r\n8\r\nOFF_LAYER\r\n90\r\n4\r\n70\r\n1\r\n10\r\n1100\r\n20\r\n400\r\n10\r\n1400\r\n20\r\n400\r\n10\r\n1400\r\n20\r\n600\r\n10\r\n1100\r\n20\r\n600");

            // Small 20x15 white closed square outside labeled frame (exploded title-block text)
            sb.AppendLine("0\r\nLWPOLYLINE\r\n8\r\n0\r\n62\r\n7\r\n90\r\n4\r\n70\r\n1\r\n10\r\n2200\r\n20\r\n0\r\n10\r\n2220\r\n20\r\n0\r\n10\r\n2220\r\n20\r\n15\r\n10\r\n2200\r\n20\r\n15");

            sb.AppendLine("0\r\nENDSEC\r\n0\r\nEOF");
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }

        private static void WriteUnjoinedAndOpenTickBlockDxf(string path)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("0\r\nSECTION\r\n2\r\nBLOCKS");
            sb.AppendLine("0\r\nBLOCK\r\n2\r\nTICK_MARK\r\n10\r\n0\r\n20\r\n0");
            sb.AppendLine("0\r\nLINE\r\n8\r\n0\r\n62\r\n2\r\n10\r\n0\r\n20\r\n0\r\n11\r\n33.8\r\n21\r\n9.1");
            sb.AppendLine("0\r\nENDBLK");
            sb.AppendLine("0\r\nENDSEC");

            sb.AppendLine("0\r\nSECTION\r\n2\r\nENTITIES");
            // 6 INSERTs of open yellow tick block
            for (int i = 0; i < 6; i++)
            {
                sb.AppendLine("0\r\nINSERT\r\n2\r\nTICK_MARK\r\n10\r\n" + (100 + i * 50) + "\r\n20\r\n500");
            }

            // 2 loose unjoined closed plates (4 separate LINEs each, 500x200, white 62=7)
            AppendLine(sb, 0, 0, 500, 0);
            AppendLine(sb, 500, 0, 500, 200);
            AppendLine(sb, 500, 200, 0, 200);
            AppendLine(sb, 0, 200, 0, 0);

            AppendLine(sb, 600, 0, 1100, 0);
            AppendLine(sb, 1100, 0, 1100, 200);
            AppendLine(sb, 1100, 200, 600, 200);
            AppendLine(sb, 600, 200, 600, 0);

            sb.AppendLine("0\r\nENDSEC\r\n0\r\nEOF");
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }

        private static void WriteFrameWithCutoutsAndGapsTestDxf(string path)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("0\r\nSECTION\r\n2\r\nENTITIES");

            // Green (62=3) enclosing frame + header "4 mm 5052"
            sb.AppendLine("0\r\nLWPOLYLINE\r\n8\r\n0\r\n62\r\n3\r\n90\r\n4\r\n70\r\n1\r\n10\r\n0\r\n20\r\n0\r\n10\r\n5000\r\n20\r\n0\r\n10\r\n5000\r\n20\r\n2500\r\n10\r\n0\r\n20\r\n2500");
            sb.AppendLine("0\r\nTEXT\r\n8\r\n0\r\n10\r\n50\r\n20\r\n2400\r\n1\r\n4 mm 5052");

            // 1. White rectangular plate (800x600) with 2 inner rectangular cutouts (100x50 each)
            sb.AppendLine("0\r\nLWPOLYLINE\r\n8\r\n0\r\n62\r\n7\r\n90\r\n4\r\n70\r\n1\r\n10\r\n100\r\n20\r\n100\r\n10\r\n900\r\n20\r\n100\r\n10\r\n900\r\n20\r\n700\r\n10\r\n100\r\n20\r\n700");
            sb.AppendLine("0\r\nLWPOLYLINE\r\n8\r\n0\r\n62\r\n7\r\n90\r\n4\r\n70\r\n1\r\n10\r\n200\r\n20\r\n200\r\n10\r\n300\r\n20\r\n200\r\n10\r\n300\r\n20\r\n250\r\n10\r\n200\r\n20\r\n250");
            sb.AppendLine("0\r\nLWPOLYLINE\r\n8\r\n0\r\n62\r\n7\r\n90\r\n4\r\n70\r\n1\r\n10\r\n500\r\n20\r\n200\r\n10\r\n600\r\n20\r\n200\r\n10\r\n600\r\n20\r\n250\r\n10\r\n500\r\n20\r\n250");

            // 2. White crescent/curved plate (1200x1000) made of 4 unjoined lines with a small 2mm gap + triangular inner cutout
            AppendLine(sb, 1200, 100, 2400, 100);
            AppendLine(sb, 2400, 100, 2400, 1100);
            AppendLine(sb, 2400, 1100, 1800, 900);
            AppendLine(sb, 1800, 900, 1200, 102); // 2mm gap at (1200,100)
            sb.AppendLine("0\r\nLWPOLYLINE\r\n8\r\n0\r\n62\r\n7\r\n90\r\n3\r\n70\r\n1\r\n10\r\n2000\r\n20\r\n400\r\n10\r\n2250\r\n20\r\n400\r\n10\r\n2150\r\n20\r\n650");

            // 3 & 4. Two small white trapezoidal stiffeners (200x40)
            sb.AppendLine("0\r\nLWPOLYLINE\r\n8\r\n0\r\n62\r\n7\r\n90\r\n4\r\n70\r\n1\r\n10\r\n100\r\n20\r\n900\r\n10\r\n300\r\n20\r\n900\r\n10\r\n280\r\n20\r\n940\r\n10\r\n120\r\n20\r\n940");
            sb.AppendLine("0\r\nLWPOLYLINE\r\n8\r\n0\r\n62\r\n7\r\n90\r\n4\r\n70\r\n1\r\n10\r\n400\r\n20\r\n900\r\n10\r\n600\r\n20\r\n900\r\n10\r\n580\r\n20\r\n940\r\n10\r\n420\r\n20\r\n940");

            sb.AppendLine("0\r\nENDSEC\r\n0\r\nEOF");
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }

        private static void WriteMarkingPreservationTestDxf(string path)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("0\r\nSECTION\r\n2\r\nENTITIES");
            // White (62=7) closed 500x300 plate
            sb.AppendLine("0\r\nLWPOLYLINE\r\n8\r\n0\r\n62\r\n7\r\n90\r\n4\r\n70\r\n1\r\n10\r\n0\r\n20\r\n0\r\n10\r\n500\r\n20\r\n0\r\n10\r\n500\r\n20\r\n300\r\n10\r\n0\r\n20\r\n300");
            // Yellow (62=2) bend/marking line inside the plate
            sb.AppendLine("0\r\nLINE\r\n8\r\n0\r\n62\r\n2\r\n10\r\n50\r\n20\r\n150\r\n11\r\n450\r\n21\r\n150");
            sb.AppendLine("0\r\nENDSEC\r\n0\r\nEOF");
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }

        private static void WriteInchUnitsTestDxf(string path)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("0\r\nSECTION\r\n2\r\nHEADER\r\n9\r\n$INSUNITS\r\n70\r\n1\r\n0\r\nENDSEC");
            sb.AppendLine("0\r\nSECTION\r\n2\r\nENTITIES");
            // 80.80315" x 19.3" (= 2052.4mm x 490.22mm)
            sb.AppendLine("0\r\nLWPOLYLINE\r\n8\r\n0\r\n90\r\n4\r\n70\r\n1\r\n10\r\n0\r\n20\r\n0\r\n10\r\n80.80315\r\n20\r\n0\r\n10\r\n80.80315\r\n20\r\n19.3\r\n10\r\n0\r\n20\r\n19.3");
            // 0.5" radius hole (= 12.7mm)
            sb.AppendLine("0\r\nCIRCLE\r\n8\r\n0\r\n10\r\n10\r\n20\r\n10\r\n40\r\n0.5");
            sb.AppendLine("0\r\nENDSEC\r\n0\r\nEOF");
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }

        private static void WriteMeasurementZeroTestDxf(string path, double w, double h)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("0\r\nSECTION\r\n2\r\nHEADER\r\n9\r\n$MEASUREMENT\r\n70\r\n0\r\n0\r\nENDSEC");
            sb.AppendLine("0\r\nSECTION\r\n2\r\nENTITIES");
            sb.AppendLine("0\r\nLWPOLYLINE\r\n8\r\n0\r\n90\r\n4\r\n70\r\n1\r\n10\r\n0\r\n20\r\n0\r\n10\r\n" + w.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\r\n20\r\n0\r\n10\r\n" + w.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\r\n20\r\n" + h.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\r\n10\r\n0\r\n20\r\n" + h.ToString(System.Globalization.CultureInfo.InvariantCulture));
            sb.AppendLine("0\r\nENDSEC\r\n0\r\nEOF");
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }

        private static void WriteCircleMeasurementZeroTestDxf(string path, double radiusInch)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("0\r\nSECTION\r\n2\r\nHEADER\r\n9\r\n$MEASUREMENT\r\n70\r\n0\r\n0\r\nENDSEC");
            sb.AppendLine("0\r\nSECTION\r\n2\r\nENTITIES");
            sb.AppendLine("0\r\nCIRCLE\r\n8\r\n0\r\n10\r\n10\r\n20\r\n10\r\n40\r\n" + radiusInch.ToString(System.Globalization.CultureInfo.InvariantCulture));
            sb.AppendLine("0\r\nENDSEC\r\n0\r\nEOF");
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }

        private static void WriteLooseInchBracketSketchDxf(string path)
        {
            StringBuilder sb = new StringBuilder();
            // Simulate convert_batch.lsp output where $INSUNITS = 0
            sb.AppendLine("0\r\nSECTION\r\n2\r\nHEADER\r\n9\r\n$INSUNITS\r\n70\r\n0\r\n0\r\nENDSEC");
            sb.AppendLine("0\r\nSECTION\r\n2\r\nENTITIES");
            // 4.0" x 2.5" unjoined bracket with notched flap & dashed fold line across y=1.1
            AppendLine(sb, 0.0, 1.1, 0.0, 2.5);
            AppendLine(sb, 0.0, 2.5, 4.0, 2.5);
            AppendLine(sb, 4.0, 2.5, 4.0, 1.1);
            AppendLine(sb, 4.0, 1.1, 3.6, 1.1);
            AppendLine(sb, 3.6, 1.1, 3.0, 0.0);
            AppendLine(sb, 3.0, 0.0, 1.0, 0.0);
            AppendLine(sb, 1.0, 0.0, 0.4, 1.1);
            AppendLine(sb, 0.4, 1.1, 0.0, 1.1);
            // 5 interior dashed fold segments along y=1.1
            for (int d = 0; d < 5; d++)
            {
                double x0 = 0.6 + d * 0.55;
                AppendLine(sb, x0, 1.1, x0 + 0.35, 1.1);
            }
            // 6 small bolt holes (R=0.12" -> D=0.24" = 6.1mm, smaller than 5.0 raw units AND smaller than 12mm!)
            double[] hx = new double[] { 0.3, 3.7, 1.85, 2.15, 1.2, 2.8 };
            double[] hy = new double[] { 1.9, 1.9, 0.7, 0.7, 0.25, 0.25 };
            for (int h = 0; h < 6; h++)
            {
                sb.AppendLine("0\r\nCIRCLE\r\n8\r\n0\r\n10\r\n" + hx[h].ToString(System.Globalization.CultureInfo.InvariantCulture) +
                              "\r\n20\r\n" + hy[h].ToString(System.Globalization.CultureInfo.InvariantCulture) + "\r\n40\r\n0.12");
            }
            sb.AppendLine("0\r\nENDSEC\r\n0\r\nEOF");
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }

        private static void WriteTotalRedFrameMultiRowTestDxf(string path, bool includeRedFrames)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("0\r\nSECTION\r\n2\r\nBLOCKS");

            // Block 1: 1800 x 67 strip
            sb.AppendLine("0\r\nBLOCK\r\n8\r\n0\r\n2\r\nDTC_1_1_ASP_P01\r\n70\r\n0\r\n10\r\n0\r\n20\r\n0\r\n30\r\n0");
            AppendPoly(sb, new double[] { 0, 0, 1800, 0, 1800, 67, 0, 67 });
            sb.AppendLine("0\r\nENDBLK\r\n8\r\n0");

            // Block 2: 64.8 x 30 small part
            sb.AppendLine("0\r\nBLOCK\r\n8\r\n0\r\n2\r\nDTC_1_2_ASP_GSMB\r\n70\r\n0\r\n10\r\n0\r\n20\r\n0\r\n30\r\n0");
            AppendPoly(sb, new double[] { 0, 0, 64.8, 0, 64.8, 30, 0, 30 });
            sb.AppendLine("0\r\nENDBLK\r\n8\r\n0");

            // Block 3: 111.5 x 45.5 small part
            sb.AppendLine("0\r\nBLOCK\r\n8\r\n0\r\n2\r\nDTC_1_3_SBSP_03\r\n70\r\n0\r\n10\r\n0\r\n20\r\n0\r\n30\r\n0");
            AppendPoly(sb, new double[] { 0, 0, 111.5, 0, 111.5, 45.5, 0, 45.5 });
            sb.AppendLine("0\r\nENDBLK\r\n8\r\n0");

            sb.AppendLine("0\r\nENDSEC");
            sb.AppendLine("0\r\nSECTION\r\n2\r\nENTITIES");

            // Row 1 (Y = 300..437): Header "SS400 2" on left, 1800x67 strip at X=385..2185, Y=335..402
            sb.AppendLine("0\r\nTEXT\r\n8\r\nDTC_GROUP_NAME\r\n62\r\n7\r\n10\r\n300\r\n20\r\n368\r\n40\r\n25\r\n1\r\nSS400 2");
            sb.AppendLine("0\r\nINSERT\r\n8\r\n0\r\n2\r\nDTC_1_1_ASP_P01\r\n10\r\n385\r\n20\r\n335\r\n41\r\n1\r\n42\r\n1\r\n50\r\n0");
            if (includeRedFrames)
            {
                sb.AppendLine("0\r\nLWPOLYLINE\r\n8\r\nDTC_FRAME_RED\r\n62\r\n1\r\n90\r\n4\r\n70\r\n1\r\n10\r\n350\r\n20\r\n300\r\n10\r\n2220\r\n20\r\n300\r\n10\r\n2220\r\n20\r\n437\r\n10\r\n350\r\n20\r\n437");
            }
            sb.AppendLine("0\r\nTEXT\r\n8\r\nDTC_PART_NAME\r\n62\r\n4\r\n10\r\n358\r\n20\r\n443\r\n40\r\n25\r\n1\r\nASP-P01-1800 x 40 x 2-01_SL1");

            // Row 2 (Y = 20..140): Header "SS400 3" on left
            sb.AppendLine("0\r\nTEXT\r\n8\r\nDTC_GROUP_NAME\r\n62\r\n7\r\n10\r\n300\r\n20\r\n80\r\n40\r\n25\r\n1\r\nSS400 3");

            // Small part 1 (64.8x30) centered in 450x120 red box (X=350..800, Y=20..140) -> part at X=542.6..607.4
            sb.AppendLine("0\r\nINSERT\r\n8\r\n0\r\n2\r\nDTC_1_2_ASP_GSMB\r\n10\r\n542.6\r\n20\r\n65\r\n41\r\n1\r\n42\r\n1\r\n50\r\n0");
            if (includeRedFrames)
            {
                sb.AppendLine("0\r\nLWPOLYLINE\r\n8\r\nDTC_FRAME_RED\r\n62\r\n1\r\n90\r\n4\r\n70\r\n1\r\n10\r\n350\r\n20\r\n20\r\n10\r\n800\r\n20\r\n20\r\n10\r\n800\r\n20\r\n140\r\n10\r\n350\r\n20\r\n140");
            }
            sb.AppendLine("0\r\nTEXT\r\n8\r\nDTC_PART_NAME\r\n62\r\n4\r\n10\r\n358\r\n20\r\n146\r\n40\r\n25\r\n1\r\nASP-GSMB-T01-01_SL2");

            // Small part 2 (111.5x45.5) centered in 430x120 red box (X=1100..1530, Y=20..140) directly below middle of Row 1 strip
            sb.AppendLine("0\r\nINSERT\r\n8\r\n0\r\n2\r\nDTC_1_3_SBSP_03\r\n10\r\n1259.25\r\n20\r\n57.25\r\n41\r\n1\r\n42\r\n1\r\n50\r\n0");
            if (includeRedFrames)
            {
                sb.AppendLine("0\r\nLWPOLYLINE\r\n8\r\nDTC_FRAME_RED\r\n62\r\n1\r\n90\r\n4\r\n70\r\n1\r\n10\r\n1100\r\n20\r\n20\r\n10\r\n1530\r\n20\r\n20\r\n10\r\n1530\r\n20\r\n140\r\n10\r\n1100\r\n20\r\n140");
            }
            sb.AppendLine("0\r\nTEXT\r\n8\r\nDTC_PART_NAME\r\n62\r\n4\r\n10\r\n1108\r\n20\r\n146\r\n40\r\n25\r\n1\r\nSBSP-P04-02-03_SL2");

            sb.AppendLine("0\r\nENDSEC\r\n0\r\nEOF");
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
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
