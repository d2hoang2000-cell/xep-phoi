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
        public List<string> Errors { get; set; }
        public string UsedConverter { get; set; }

        public DwgConversionResult()
        {
            this.DwgToDxfMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            this.Errors = new List<string>();
            this.UsedConverter = "";
        }
    }

    public static class DwgConverter
    {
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
            string[] progIds = new string[] { "Icad.Application", "AutoCAD.Application", "ZWCAD.Application" };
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
                        doc.SaveAs(outDxf, 13);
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
