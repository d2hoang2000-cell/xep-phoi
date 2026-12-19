using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace XepPhoi
{
    public class DwgConversionResult
    {
        public Dictionary<string, string> DwgToDxfMap { get; set; }
        public Dictionary<string, double> DwgUnitScaleMap { get; set; }
        public List<string> Errors { get; set; }
        public string UsedConverter { get; set; }

        public DwgConversionResult()
        {
            this.DwgToDxfMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            this.DwgUnitScaleMap = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            this.Errors = new List<string>();
            this.UsedConverter = "";
        }
    }

    public static class DwgConverter
    {
        public static double ScaleFromCadUnitVars(int insUnits, int lUnits, int measurement, bool hasMeasurement, out bool imperialHint)
        {
            imperialHint = false; // luon 1:1 nhu so hien trong CAD (template moi may khac nhau)
            return 1.0;
        }

        private static double UnusedUnitMap(int insUnits)
        {
            if (insUnits == 1) return 25.4;
            if (insUnits == 2) return 304.8;
            if (insUnits == 4) return 1.0;
            if (insUnits == 5) return 10.0;
            if (insUnits == 6) return 1000.0;
            return 1.0;
        }

        /// <summary>
        /// Ctrl+V nhanh: gui lenh vao CADian/AutoCAD dang mo de xuat cac net vua Ctrl+C (ssget "_P")
        /// bang DXFOUT ngay trong phien CAD do (nhu lenh XP). Tra ve null neu khong duoc -> dung cach cu.
        /// </summary>
        public static string TryExportCopiedFromActiveCad(int timeoutMs)
        {
            string[] progIds = new string[] { "Icad.Application", "AutoCAD.Application", "ZWCAD.Application" };
            foreach (string pid in progIds)
            {
                dynamic doc = null;
                try
                {
                    object appObj = Marshal.GetActiveObject(pid);
                    if (appObj == null) continue;
                    dynamic app = appObj;
                    doc = app.ActiveDocument;
                }
                catch { doc = null; }
                if (doc == null) continue;

                try
                {
                    int cmdActive = 0;
                    try { cmdActive = Convert.ToInt32(doc.GetVariable("CMDACTIVE")); } catch { }
                    if (cmdActive != 0) return null; // CAD dang ban lenh khac -> khong chen ngang

                    string dir = Path.Combine(Path.GetTempPath(), "XepPhoi_Direct_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff"));
                    Directory.CreateDirectory(dir);
                    string outDxf = Path.Combine(dir, "copied.dxf");
                    string ssFlag = Path.Combine(dir, "ss.txt");
                    string lspPath = Path.Combine(dir, "xp_clip.lsp");
                    string o = outDxf.Replace("\\", "/");
                    string s = ssFlag.Replace("\\", "/");

                    StringBuilder lsp = new StringBuilder();
                    lsp.AppendLine("(defun C:XPCLIPV ( / ss f)");
                    lsp.AppendLine("  (setq ss (ssget \"_P\"))");
                    lsp.AppendLine("  (if (not ss) (setq ss (ssget \"_I\")))");
                    lsp.AppendLine("  (setq f (open \"" + s + "\" \"w\")) (write-line (if ss (itoa (sslength ss)) \"nil\") f) (close f)");
                    lsp.AppendLine("  (if ss (progn (setvar \"FILEDIA\" 0) (command \"_.DXFOUT\" \"" + o + "\" \"_O\" ss \"\" \"16\") (setvar \"FILEDIA\" 1)))");
                    lsp.AppendLine("  (princ))");
                    File.WriteAllText(lspPath, lsp.ToString(), new UTF8Encoding(false));

                    doc.SendCommand("(load \"" + lspPath.Replace("\\", "/") + "\")\n");
                    doc.SendCommand("XPCLIPV\n");

                    DateTime until = DateTime.Now.AddMilliseconds(Math.Max(3000, timeoutMs));
                    long lastLen = -1;
                    bool ok = false;
                    while (DateTime.Now < until)
                    {
                        System.Threading.Thread.Sleep(100);
                        if (File.Exists(ssFlag))
                        {
                            string sc = "";
                            try { sc = File.ReadAllText(ssFlag).Trim(); } catch { }
                            if (sc == "nil") break;
                        }
                        if (!File.Exists(outDxf)) continue;
                        long len = 0;
                        try { len = new FileInfo(outDxf).Length; } catch { }
                        if (len > 0 && len == lastLen && EndsWithEof(outDxf)) { ok = true; break; }
                        lastLen = len;
                    }

                    // Ket thuc phan lenh con cho trong CAD (DXFOUT cua CADian con doi them 1 cau hoi)
                    try { doc.SendCommand("\u001b\u001b"); } catch { }
                    System.Threading.Thread.Sleep(150);
                    try { doc.SetVariable("FILEDIA", 1); } catch { }

                    return ok ? outDxf : null;
                }
                catch { }
                return null;
            }
            return null;
        }

        private static bool EndsWithEof(string path)
        {
            try
            {
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    int n = (int)Math.Min(64, fs.Length);
                    if (n <= 0) return false;
                    fs.Seek(-n, SeekOrigin.End);
                    byte[] buf = new byte[n];
                    fs.Read(buf, 0, n);
                    string tail = Encoding.ASCII.GetString(buf);
                    return tail.Contains("EOF");
                }
            }
            catch { return false; }
        }

        public static double GetActiveCadUnitScale(out bool imperialHint)
        {
            imperialHint = false;
            string[] progIds = new string[] { "Icad.Application", "Icad.Application.14.0.x64", "CADian.Application", "IntelliCAD.Application", "AutoCAD.Application", "ZWCAD.Application" };
            foreach (string pid in progIds)
            {
                try
                {
                    object appObj = Marshal.GetActiveObject(pid);
                    if (appObj == null) continue;
                    dynamic app = appObj;
                    dynamic doc = app.ActiveDocument;
                    if (doc == null) continue;
                    int ins = 0;
                    int lun = 0;
                    int meas = 1;
                    bool hasMeas = false;
                    try { ins = Convert.ToInt32(doc.GetVariable("INSUNITS")); } catch { }
                    try { lun = Convert.ToInt32(doc.GetVariable("LUNITS")); } catch { }
                    try { meas = Convert.ToInt32(doc.GetVariable("MEASUREMENT")); hasMeas = true; } catch { }
                    return ScaleFromCadUnitVars(ins, lun, meas, hasMeas, out imperialHint);
                }
                catch { }
            }
            return 1.0;
        }

        public static string FindCadianExe()
        {
            string direct2026 = @"C:\CADian\CADian 2026 Classic\Icad.exe";
            if (File.Exists(direct2026)) return direct2026;

            string[] roots = new string[]
            {
                @"C:\",
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)
            };

            foreach (string root in roots)
            {
                if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) continue;
                try
                {
                    string[] dirs = Directory.GetDirectories(root, "CADian*");
                    Array.Sort(dirs);
                    Array.Reverse(dirs);
                    foreach (string d in dirs)
                    {
                        string direct = Path.Combine(d, "Icad.exe");
                        if (File.Exists(direct)) return direct;
                        string[] found = Directory.GetFiles(d, "Icad.exe", SearchOption.AllDirectories);
                        if (found.Length > 0) return found[0];
                    }
                }
                catch { }
            }
            return "";
        }

        public static string FindOdaExe()
        {
            string[] roots = new string[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)
            };

            foreach (string root in roots)
            {
                if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) continue;
                string odaRoot = Path.Combine(root, "ODA");
                if (!Directory.Exists(odaRoot)) continue;
                try
                {
                    string[] found = Directory.GetFiles(odaRoot, "ODAFileConverter.exe", SearchOption.AllDirectories);
                    if (found.Length > 0) return found[0];
                }
                catch { }
            }
            return "";
        }

        public static DwgConversionResult ConvertBatch(List<string> dwgFiles)
        {
            DwgConversionResult result = new DwgConversionResult();
            if (dwgFiles == null || dwgFiles.Count == 0) return result;

            string tempRoot = Path.Combine(Path.GetTempPath(), "XepPhoi_DWG_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff"));
            Directory.CreateDirectory(tempRoot);

            // Tier 1: ODA File Converter (completely silent headless batch)
            string odaExe = FindOdaExe();
            if (!string.IsNullOrEmpty(odaExe))
            {
                if (TryConvertViaOda(odaExe, dwgFiles, tempRoot, result))
                {
                    result.UsedConverter = "ODA File Converter";
                    return result;
                }
            }

            // Tier 2: CADian Icad.exe AutoLISP batch (isolated minimized session, no MDI _.OPEN hang)
            string cadianExe = FindCadianExe();
            if (!string.IsNullOrEmpty(cadianExe))
            {
                if (TryConvertViaCadianScript(cadianExe, dwgFiles, tempRoot, result))
                {
                    result.UsedConverter = "CADian";
                    return result;
                }
            }

            // Tier 3: Active COM CAD session (AutoCAD / ZWCAD / CADian)
            if (TryConvertViaCom(dwgFiles, tempRoot, result))
            {
                result.UsedConverter = "CAD đang mở";
                return result;
            }

            result.Errors.Add(
                "Không tìm thấy bộ chuyển đổi DWG (CADian, AutoCAD/ZWCAD đang mở, hoặc ODA File Converter).\r\n" +
                "Bạn có thể mở CADian/AutoCAD rồi thử lại, cài ODA File Converter miễn phí, hoặc chuyển bản vẽ sang .DXF.");
            return result;
        }

        private static bool TryConvertViaCom(List<string> dwgFiles, string tempRoot, DwgConversionResult result)
        {
            string[] progIds = new string[] { "Icad.Application", "Icad.Application.14.0.x64", "CADian.Application", "IntelliCAD.Application", "AutoCAD.Application", "ZWCAD.Application" };
            object appObj = null;
            foreach (string pid in progIds)
            {
                try
                {
                    appObj = Marshal.GetActiveObject(pid);
                    if (appObj != null) break;
                }
                catch { }
            }
            if (appObj == null) return false;

            try
            {
                dynamic app = appObj;
                dynamic docs = app.Documents;
                int idx = 0;
                foreach (string dwg in dwgFiles)
                {
                    if (!File.Exists(dwg)) continue;
                    idx++;
                    string outDxf = Path.Combine(tempRoot, string.Format("part_{0:0000}_{1}.dxf", idx, SanitizeFileName(Path.GetFileNameWithoutExtension(dwg))));
                    dynamic doc = null;
                    try
                    {
                        doc = docs.Open(dwg, true);
                        try
                        {
                            int ins = 0, lun = 0, meas = 1;
                            bool hasMeas = false, impHint = false;
                            try { ins = Convert.ToInt32(doc.GetVariable("INSUNITS")); } catch { }
                            try { lun = Convert.ToInt32(doc.GetVariable("LUNITS")); } catch { }
                            try { meas = Convert.ToInt32(doc.GetVariable("MEASUREMENT")); hasMeas = true; } catch { }
                            double sc = ScaleFromCadUnitVars(ins, lun, meas, hasMeas, out impHint);
                            if (sc > 1.01) result.DwgUnitScaleMap[dwg] = sc;
                            else if (impHint) result.DwgUnitScaleMap[dwg] = -25.4;
                        }
                        catch { }
                        int[] dxfFormats = new int[] { 61, 49, 25, 13 };
                        bool saved = false;
                        for (int fi = 0; fi < dxfFormats.Length && !saved; fi++)
                        {
                            try
                            {
                                doc.SaveAs(outDxf, dxfFormats[fi]);
                                if (File.Exists(outDxf)) saved = true;
                            }
                            catch { }
                        }
                        if (!saved) doc.SaveAs(outDxf, 13);
                        doc.Close(false);
                        if (File.Exists(outDxf)) result.DwgToDxfMap[dwg] = outDxf;
                    }
                    catch (Exception ex)
                    {
                        try { if (doc != null) doc.Close(false); } catch { }
                        result.Errors.Add("Lỗi đọc DWG " + Path.GetFileName(dwg) + ": " + ex.Message);
                    }
                }
                return result.DwgToDxfMap.Count > 0;
            }
            catch
            {
                return false;
            }
        }

        private static bool TryConvertViaCadianScript(string icadExe, List<string> dwgFiles, string tempRoot, DwgConversionResult result)
        {
            try
            {
                string lspPath = Path.Combine(tempRoot, "convert_batch.lsp");
                string scrPath = Path.Combine(tempRoot, "run_convert.scr");
                Dictionary<string, string> expected = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

                StringBuilder lsp = new StringBuilder();
                lsp.AppendLine("(defun C:XP_CONV ( / )");
                lsp.AppendLine("  (setvar \"FILEDIA\" 0)");
                lsp.AppendLine("  (setvar \"CMDECHO\" 0)");
                lsp.AppendLine("  (setvar \"INSUNITS\" 0)");
                // Chan CAD tu scale khi INSERT (may dung template inch co INSUNITSDEFTARGET=1 -> nho 25.4 lan)
                lsp.AppendLine("  (vl-catch-all-apply 'setvar (list \"INSUNITSDEFSOURCE\" 0))");
                lsp.AppendLine("  (vl-catch-all-apply 'setvar (list \"INSUNITSDEFTARGET\" 0))");
                lsp.AppendLine("  (setvar \"EXPERT\" 5)");

                int idx = 0;
                foreach (string dwg in dwgFiles)
                {
                    if (!File.Exists(dwg)) continue;
                    idx++;
                    string stagedDwg = Path.Combine(tempRoot, string.Format("in_{0:0000}.dwg", idx));
                    File.Copy(dwg, stagedDwg, true);
                    string outDxf = Path.Combine(tempRoot, string.Format("part_{0:0000}.dxf", idx));
                    expected[dwg] = outDxf;

                    string inEsc = stagedDwg.Replace("\\", "/");
                    string outEsc = outDxf.Replace("\\", "/");
                    lsp.AppendLine("  (vl-catch-all-apply '(lambda () (command \"_.ERASE\" \"_ALL\" \"\")))");
                    lsp.AppendLine("  (vl-catch-all-apply '(lambda () (command \"_.-INSERT\" \"*" + inEsc + "\" \"0,0,0\" \"1\" \"0\")))");
                    lsp.AppendLine("  (vl-catch-all-apply '(lambda () (command \"_.DXFOUT\" \"" + outEsc + "\" \"16\")))");
                }

                lsp.AppendLine("  (setvar \"FILEDIA\" 1)");
                lsp.AppendLine("  (command \"_.QUIT\" \"_Y\")");
                lsp.AppendLine("  (princ)");
                lsp.AppendLine(")");
                File.WriteAllText(lspPath, lsp.ToString(), new UTF8Encoding(false));

                string scrContent = "(load \"" + lspPath.Replace("\\", "/") + "\")\r\nXP_CONV\r\n";
                File.WriteAllText(scrPath, scrContent, new UTF8Encoding(false));

                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = icadExe;
                psi.Arguments = "/nologo /b \"" + scrPath + "\"";
                psi.UseShellExecute = true;
                psi.WindowStyle = ProcessWindowStyle.Minimized;

                Process proc = Process.Start(psi);
                if (proc != null)
                {
                    if (!proc.WaitForExit(Math.Max(30000, dwgFiles.Count * 8000)))
                    {
                        try { proc.Kill(); } catch { }
                    }
                }

                foreach (KeyValuePair<string, string> kv in expected)
                {
                    if (File.Exists(kv.Value)) result.DwgToDxfMap[kv.Key] = kv.Value;
                }
                return result.DwgToDxfMap.Count > 0;
            }
            catch (Exception ex)
            {
                result.Errors.Add("Lỗi chạy CADian: " + ex.Message);
                return false;
            }
        }

        private static bool TryConvertViaOda(string odaExe, List<string> dwgFiles, string tempRoot, DwgConversionResult result)
        {
            try
            {
                string inStage = Path.Combine(tempRoot, "oda_in");
                string outStage = Path.Combine(tempRoot, "oda_out");
                Directory.CreateDirectory(inStage);
                Directory.CreateDirectory(outStage);

                Dictionary<string, string> stagedToOrig = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                int idx = 0;
                foreach (string dwg in dwgFiles)
                {
                    if (!File.Exists(dwg)) continue;
                    idx++;
                    string safeName = string.Format("part_{0:0000}_{1}.dwg", idx, SanitizeFileName(Path.GetFileNameWithoutExtension(dwg)));
                    File.Copy(dwg, Path.Combine(inStage, safeName), true);
                    stagedToOrig[Path.GetFileNameWithoutExtension(safeName)] = dwg;
                }

                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = odaExe;
                psi.Arguments = string.Format("\"{0}\" \"{1}\" ACAD2018 DXF 0 1 \"*.DWG\"", inStage, outStage);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;

                Process proc = Process.Start(psi);
                if (proc != null)
                {
                    proc.WaitForExit(Math.Max(30000, dwgFiles.Count * 5000));
                }

                foreach (KeyValuePair<string, string> kv in stagedToOrig)
                {
                    string outDxf = Path.Combine(outStage, kv.Key + ".dxf");
                    if (File.Exists(outDxf)) result.DwgToDxfMap[kv.Value] = outDxf;
                }
                return result.DwgToDxfMap.Count > 0;
            }
            catch (Exception ex)
            {
                result.Errors.Add("Lỗi ODA File Converter: " + ex.Message);
                return false;
            }
        }

        private static string SanitizeFileName(string name)
        {
            foreach (char c in Path.GetInvalidFileNameChars())
            {
                name = name.Replace(c, '_');
            }
            return name.Replace(' ', '_');
        }
    }
}
