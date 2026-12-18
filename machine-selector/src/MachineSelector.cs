// Machine Selector for SCM Xilog Plus
// Lets one PC run Xilog Plus for several SCM machines. Each machine's
// configuration lives in  %ProgramData%\Xilog Machines\<Machine>\
// and is switched in by linking Xilog's machine folders (and C:\Kvara)
// to the chosen machine's set and copying its settings files into Bin.
//
// Command line:
//   (none)            show the selector window
//   /setup [/lock]    first-time pick (optionally lock this PC to that machine)
//   /tool <Name>      start a tool (e.g. GlassRabbet) if the current machine allows it
//   /start            start PanelMac directly if a machine is already chosen and locked
//
// Simulation mode (Simulation=1 in selector.ini) sets [COM] LINE=NONE in Bin\Xilog3.ini so
// PanelMac runs with no machine connected, and swaps Paddle.exe for PaddleStub.exe (the real
// Paddle hangs without a controller). It is never saved into a machine's pack.
//
// Built for .NET Framework 4 (included with Windows 10/11).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.IO.Compression;
using System.Security.Principal;
using System.Text;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("Machine Selector")]
[assembly: System.Reflection.AssemblyProduct("Xilog Plus Machine Selector")]
[assembly: System.Reflection.AssemblyVersion("1.1.0.0")]

namespace XilogMachineSelector
{
    // ------------------------------------------------------------------ INI
    class Ini
    {
        readonly string path;
        readonly List<string> lines;
        public Ini(string path)
        {
            this.path = path;
            lines = File.Exists(path) ? File.ReadAllLines(path, Encoding.Default).ToList() : new List<string>();
        }
        public string Get(string section, string key, string def = "")
        {
            string cur = "";
            foreach (var raw in lines)
            {
                var l = raw.Trim();
                if (l.StartsWith("[") && l.EndsWith("]")) { cur = l.Substring(1, l.Length - 2); continue; }
                if (!cur.Equals(section, StringComparison.OrdinalIgnoreCase)) continue;
                int eq = l.IndexOf('=');
                if (eq > 0 && l.Substring(0, eq).Trim().Equals(key, StringComparison.OrdinalIgnoreCase))
                    return l.Substring(eq + 1).Trim();
            }
            return def;
        }
        public void Set(string section, string key, string value)
        {
            string cur = ""; int secEnd = -1; bool inSec = false;
            for (int i = 0; i < lines.Count; i++)
            {
                var l = lines[i].Trim();
                if (l.StartsWith("[") && l.EndsWith("]"))
                {
                    if (inSec) { secEnd = i; break; }
                    cur = l.Substring(1, l.Length - 2);
                    inSec = cur.Equals(section, StringComparison.OrdinalIgnoreCase);
                    if (inSec) secEnd = lines.Count;
                    continue;
                }
                if (!inSec) continue;
                int eq = l.IndexOf('=');
                if (eq > 0 && l.Substring(0, eq).Trim().Equals(key, StringComparison.OrdinalIgnoreCase))
                { lines[i] = key + "=" + value; Save(); return; }
            }
            if (secEnd < 0) { lines.Add("[" + section + "]"); lines.Add(key + "=" + value); }
            else lines.Insert(secEnd, key + "=" + value);
            Save();
        }
        void Save() { File.WriteAllLines(path, lines.ToArray(), Encoding.Default); }
    }

    // -------------------------------------------------------------- Machine
    class Machine
    {
        public string Name, Title, Description, Folder;
        public int PaddleHeight;   // 0 = leave Paddle's window as it opens
        public HashSet<string> Tools = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public string XilogPack { get { return Path.Combine(Folder, "Xilog Plus"); } }
        public string KvaraPack { get { return Path.Combine(Folder, "Kvara"); } }
        public string FilesPack { get { return Path.Combine(Folder, "Files"); } }

        public static Machine Load(string folder)
        {
            var m = new Machine { Folder = folder, Name = Path.GetFileName(folder) };
            var ini = new Ini(Path.Combine(folder, "machine.ini"));
            m.Title = ini.Get("Machine", "Title", m.Name);
            m.Description = ini.Get("Machine", "Description", "");
            int.TryParse(ini.Get("Machine", "PaddleHeight", "0"), out m.PaddleHeight);
            foreach (var t in ini.Get("Machine", "Tools", "").Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
                m.Tools.Add(t.Trim());
            return m;
        }
    }

    // ------------------------------------------------------------- Switcher
    static class Switcher
    {
        public static readonly string Root =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Xilog Machines");
        public static readonly string IniPath = Path.Combine(Root, "selector.ini");
        public static readonly string LogPath = Path.Combine(Root, "selector.log");

        // Xilog folders that belong to a machine (linked, not copied)
        public static readonly string[] LinkedFolders = { "Cfg", "Job", "Fxc", "TlgBmp", "Apc", "PADDLE", "Laser", "Rip", "Syc" };
        // Programs that must be closed before switching
        public static readonly string[] Blockers = { "PanelMac", "Paddle", "KvServer", "Parsifal", "Epl", "Winxiso",
            "SCM Glass Rabbet 2.0", "SCM Glass Rabbet", "SCM Glass Door", "SCM Cabinet Door", "PortaDoorMT" };

        public static string KvaraPath { get { return Path.Combine(Path.GetPathRoot(Environment.SystemDirectory), "Kvara"); } }

        public static string XilogDir
        {
            get
            {
                var ini = new Ini(IniPath);
                var d = ini.Get("Selector", "XilogDir", "");
                if (d != "" && Directory.Exists(d)) return d;
                foreach (var pf in new[] { Environment.GetEnvironmentVariable("ProgramFiles(x86)"), Environment.GetEnvironmentVariable("ProgramFiles") })
                {
                    if (string.IsNullOrEmpty(pf)) continue;
                    var p = Path.Combine(pf, @"Scm Group\Xilog Plus");
                    if (File.Exists(Path.Combine(p, @"Bin\PanelMac.exe"))) return p;
                }
                return Path.Combine(Environment.GetEnvironmentVariable("ProgramFiles(x86)") ?? @"C:\Program Files (x86)", @"Scm Group\Xilog Plus");
            }
        }

        public static List<Machine> Machines()
        {
            var list = new List<Machine>();
            if (!Directory.Exists(Root)) return list;
            foreach (var d in Directory.GetDirectories(Root).OrderBy(x => x))
                if (Directory.Exists(Path.Combine(d, "Xilog Plus"))) list.Add(Machine.Load(d));
            return list;
        }

        public static string Current { get { return new Ini(IniPath).Get("Selector", "Current", ""); } }
        public static bool Locked { get { return new Ini(IniPath).Get("Selector", "Locked", "0") == "1"; } }

        // ---- Self-update from the public GitHub repo (TonyM4119/scm-shop-tools) ----
        public const string AppVersion = "1.1.0";
        public const string Repo = "TonyM4119/scm-shop-tools";
        public const string ManifestUrl = "https://raw.githubusercontent.com/TonyM4119/scm-shop-tools/main/machine-selector/version.txt";

        static void UseTls12() { try { ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | (SecurityProtocolType)768 | SecurityProtocolType.Tls; } catch { } }

        // No update while PanelMac or any switch-blocking program is running.
        public static bool UpdateBlocked(out string why)
        {
            var running = RunningBlockers();
            if (running.Count > 0) { why = "Close these first: " + string.Join(", ", running.Select(p => p.ProcessName).Distinct().ToArray()) + "."; return true; }
            why = null; return false;
        }

        // version.txt: line 1 = version, line 2 = download URL of the zip
        public static bool FetchManifest(out string version, out string url, out string error)
        {
            version = null; url = null; error = null;
            try
            {
                UseTls12();
                var req = (HttpWebRequest)WebRequest.Create(ManifestUrl + "?t=" + DateTime.UtcNow.Ticks);
                req.UserAgent = "SCM-Machine-Selector-Updater";
                req.Timeout = 20000;
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var sr = new StreamReader(resp.GetResponseStream()))
                {
                    var lines = sr.ReadToEnd().Replace("\r", "").Split('\n').Where(l => l.Trim().Length > 0).ToArray();
                    if (lines.Length < 2) { error = "version.txt is missing or incomplete in the repo."; return false; }
                    version = lines[0].Trim(); url = lines[1].Trim(); return true;
                }
            }
            catch (Exception ex) { error = ex.Message; return false; }
        }

        public static bool IsNewer(string candidate, string current)
        {
            Func<string, int[]> parse = s =>
            {
                var parts = (s ?? "").TrimStart('v', 'V').Split('.');
                var n = new int[4];
                for (int i = 0; i < parts.Length && i < 4; i++)
                    int.TryParse(new string(parts[i].Trim().TakeWhile(char.IsDigit).ToArray()), out n[i]);
                return n;
            };
            var a = parse(candidate); var b = parse(current);
            for (int i = 0; i < 4; i++) if (a[i] != b[i]) return a[i] > b[i];
            return false;
        }

        // Stage the new version, then hand off to Updater.exe which swaps the files once
        // this closes and reopens the Selector. Returns null on success, else an error string.
        public static string DownloadAndApply(string ver, string url)
        {
            string appDir = AppDomain.CurrentDomain.BaseDirectory;
            string zip = Path.Combine(appDir, "_update.zip");
            string pending = Path.Combine(appDir, "_pending");
            try
            {
                UseTls12();
                using (var wc = new WebClient()) { wc.Headers.Add("User-Agent", "SCM-Machine-Selector-Updater"); wc.DownloadFile(url, zip); }
                if (Directory.Exists(pending)) Directory.Delete(pending, true);
                ZipFile.ExtractToDirectory(zip, pending);
                try { File.Delete(zip); } catch { }
                string helper = Path.Combine(appDir, "Updater.exe");
                if (!File.Exists(helper)) return "Updater.exe is missing next to the Selector - can't finish the swap.";
                var psi = new ProcessStartInfo(helper,
                    "\"" + Process.GetCurrentProcess().Id + "\" \"" + pending + "\" \"" + appDir.TrimEnd('\\') + "\" \"" + Application.ExecutablePath + "\"")
                { UseShellExecute = false };
                Process.Start(psi);
                Application.Exit();
                return null;
            }
            catch (Exception ex)
            {
                try { if (Directory.Exists(pending)) Directory.Delete(pending, true); } catch { }
                return "Update failed: " + ex.Message;
            }
        }

        public static void Log(string s)
        {
            try { Directory.CreateDirectory(Root); File.AppendAllText(LogPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + s + Environment.NewLine); }
            catch { }
        }

        public static List<Process> RunningBlockers()
        {
            var found = new List<Process>();
            foreach (var n in Blockers) found.AddRange(Process.GetProcessesByName(n));
            return found;
        }

        static bool IsLink(string path)
        {
            return Directory.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) == FileAttributes.ReparsePoint;
        }

        static void Cmd(string args)
        {
            var psi = new ProcessStartInfo("cmd.exe", "/c " + args) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            using (var p = Process.Start(psi))
            {
                string o = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
                p.WaitForExit();
                if (p.ExitCode != 0) throw new Exception("Command failed: " + args + "\n" + o.Trim());
            }
        }

        // Point 'link' at 'target'. A real folder already at 'link' is kept by renaming it.
        static void Link(string link, string target)
        {
            if (IsLink(link)) Cmd("rmdir \"" + link + "\"");
            else if (Directory.Exists(link) && !Directory.EnumerateFileSystemEntries(link).Any())
                Directory.Delete(link);
            else if (Directory.Exists(link))
            {
                string keep = link + ".before-selector-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
                Directory.Move(link, keep);
                Log("Kept existing folder as " + keep);
            }
            Directory.CreateDirectory(Path.GetDirectoryName(link));
            Cmd("mklink /J \"" + link + "\" \"" + target + "\"");
        }

        static void Unlink(string link)
        {
            if (IsLink(link)) Cmd("rmdir \"" + link + "\"");
        }

        // Files in the pack that are copied (not linked): everything outside the linked folders.
        static IEnumerable<string> CopiedFiles(Machine m)
        {
            var root = m.XilogPack;
            foreach (var f in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
            {
                var rel = f.Substring(root.Length + 1);
                var top = rel.Split('\\')[0];
                if (LinkedFolders.Any(x => x.Equals(top, StringComparison.OrdinalIgnoreCase))) continue;
                yield return rel;
            }
        }

        static IEnumerable<string> ExtraFiles(Machine m)
        {
            if (!Directory.Exists(m.FilesPack)) yield break;
            foreach (var f in Directory.GetFiles(m.FilesPack, "*", SearchOption.AllDirectories))
                yield return f.Substring(m.FilesPack.Length + 1);
        }

        static string ExtraTarget(string rel)
        {
            // Files\Program Files\...  -> C:\Program Files\...
            return Path.Combine(Path.GetPathRoot(Environment.SystemDirectory), rel);
        }

        // Save the live copies of the copied files back into the current machine's pack.
        static void SaveBack(Machine m, IProgress<string> p)
        {
            var app = XilogDir;
            foreach (var rel in CopiedFiles(m).ToList())
            {
                var live = Path.Combine(app, rel);
                if (!File.Exists(live)) continue;
                var packFile = Path.Combine(m.XilogPack, rel);
                bool isXi = rel.Equals(@"Bin\Xilog3.ini", StringComparison.OrdinalIgnoreCase);
                string packLine = isXi && File.Exists(packFile) ? new Ini(packFile).Get("COM", "LINE", "") : "";
                File.Copy(live, packFile, true);
                if (isXi && packLine != "") new Ini(packFile).Set("COM", "LINE", packLine);
            }
            foreach (var rel in ExtraFiles(m).ToList())
            {
                var live = ExtraTarget(rel);
                if (File.Exists(live)) File.Copy(live, Path.Combine(m.FilesPack, rel), true);
            }
            p.Report("Saved " + m.Title + " settings");
        }

        public static void SwitchTo(Machine target, List<Machine> all, IProgress<string> p)
        {
            var app = XilogDir;
            if (!File.Exists(Path.Combine(app, @"Bin\PanelMac.exe")))
                throw new Exception("Xilog Plus was not found in:\n" + app);

            var cur = all.FirstOrDefault(x => x.Name.Equals(Current, StringComparison.OrdinalIgnoreCase));
            Log("Switch " + (cur != null ? cur.Name : "(none)") + " -> " + target.Name);

            if (cur != null && Directory.Exists(cur.Folder)) SaveBack(cur, p);

            // Machine folders inside Xilog Plus
            foreach (var f in LinkedFolders)
            {
                var link = Path.Combine(app, f);
                var tgt = Path.Combine(target.XilogPack, f);
                if (Directory.Exists(tgt)) { Link(link, tgt); p.Report("Linked " + f); }
                else { Unlink(link); Directory.CreateDirectory(link); }
            }

            // Settings files (Bin\*.ini, Defcn, Kvara.ini, Superv\CELL.ini ...)
            foreach (var rel in CopiedFiles(target))
            {
                var dst = Path.Combine(app, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(dst));
                File.Copy(Path.Combine(target.XilogPack, rel), dst, true);
            }
            p.Report("Copied settings files");

            // C:\Kvara
            if (Directory.Exists(target.KvaraPack)) { Link(KvaraPath, target.KvaraPack); p.Report("Linked C:\\Kvara"); }

            // Machine-specific files elsewhere (e.g. Glass Rabbet's Edges.xml)
            foreach (var rel in ExtraFiles(target))
            {
                var dst = ExtraTarget(rel);
                Directory.CreateDirectory(Path.GetDirectoryName(dst));
                File.Copy(Path.Combine(target.FilesPack, rel), dst, true);
            }

            FixPaths(app, p);

            new Ini(IniPath).Set("Selector", "Current", target.Name);
            ApplyLine(target);
            ApplyPaddle();
            Log("Now on " + target.Name);
            p.Report("Ready: " + target.Title);
        }

        // Configs copied from 32-bit Windows PCs point at C:\Program Files\...; on 64-bit
        // Windows some of those programs live in Program Files (x86). Fix what doesn't exist.
        static string Fix32(string path)
        {
            if (string.IsNullOrEmpty(path) || Directory.Exists(path) || File.Exists(path)) return path;
            var pf = Environment.GetEnvironmentVariable("ProgramW6432") ?? @"C:\Program Files";
            var pf86 = Environment.GetEnvironmentVariable("ProgramFiles(x86)");
            if (pf86 != null && path.StartsWith(pf + "\\", StringComparison.OrdinalIgnoreCase))
            {
                var alt = pf86 + path.Substring(pf.Length);
                if (Directory.Exists(alt) || File.Exists(alt)) return alt;
            }
            return path;
        }

        static void FixPaths(string app, IProgress<string> p)
        {
            try
            {
                var xi = new Ini(Path.Combine(app, @"Bin\Xilog3.ini"));
                // Maestro: point at the installed copy (no trailing backslash, as on the original PCs)
                var maestro = MaestroDir();
                if (maestro != null)
                {
                    var v = xi.Get("XCAM", "executablePath", "");
                    if (!v.TrimEnd('\\').Equals(maestro, StringComparison.OrdinalIgnoreCase))
                    { xi.Set("XCAM", "executablePath", maestro); Log("Set XCAM.executablePath -> " + maestro); }
                }
                foreach (var k in new[] { new[] { "ALARMHELP", "viewer" } })
                {
                    var v = xi.Get(k[0], k[1], "");
                    var f = Fix32(v);
                    if (v != "" && f != v) { xi.Set(k[0], k[1], f); Log("Fixed " + k[0] + "." + k[1] + " -> " + f); }
                }
                // Program/output folders the machine expects (only on local drives that exist)
                var env = new Ini(Path.Combine(app, @"Cfg\Env.cfg"));
                foreach (var k in new[] { new[] { "EDITOR", "Path" }, new[] { "PANELMAC", "PgmPath" }, new[] { "PANELMAC", "MixPath" }, new[] { "PANELMAC", "DynPath" } })
                {
                    var v = env.Get(k[0], k[1], "");
                    if (v.Length < 4 || v[1] != ':' || Directory.Exists(v)) continue;
                    if (!Directory.Exists(Path.GetPathRoot(v))) continue;
                    var f = Fix32(v);
                    if (f != v && Directory.Exists(f)) { env.Set(k[0], k[1], f); Log("Fixed Env " + k[1] + " -> " + f); }
                    else if (!InProgramFiles(v)) { try { Directory.CreateDirectory(v); Log("Created " + v); } catch { } }
                }
            }
            catch (Exception ex) { Log("FixPaths: " + ex.Message); }
            p.Report("Checked paths");
        }

        static bool InProgramFiles(string path)
        {
            foreach (var e in new[] { "ProgramFiles", "ProgramFiles(x86)", "ProgramW6432" })
            {
                var pf = Environment.GetEnvironmentVariable(e);
                if (!string.IsNullOrEmpty(pf) && path.StartsWith(pf + "\\", StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        // Installed Maestro folder (the one that has the converter PanelMac loads)
        public static string MaestroDir()
        {
            foreach (var e in new[] { "ProgramFiles(x86)", "ProgramW6432", "ProgramFiles" })
            {
                var pf = Environment.GetEnvironmentVariable(e);
                if (string.IsNullOrEmpty(pf)) continue;
                var d = Path.Combine(pf, @"Scm Group\Maestro");
                if (File.Exists(Path.Combine(d, "PgmXWrapperConverter.dll"))) return d;
            }
            return null;
        }

        public static bool Simulation
        {
            get { return new Ini(IniPath).Get("Selector", "Simulation", "0") == "1"; }
            set { new Ini(IniPath).Set("Selector", "Simulation", value ? "1" : "0"); }
        }

        // LINE=NONE in simulation, otherwise the machine's own setting (normally NETWORK)
        public static void ApplyLine(Machine m)
        {
            try
            {
                var live = Path.Combine(XilogDir, @"Bin\Xilog3.ini");
                if (!File.Exists(live)) return;
                string want = "NONE";
                if (!Simulation)
                {
                    var packFile = m != null ? Path.Combine(m.XilogPack, @"Bin\Xilog3.ini") : null;
                    want = packFile != null && File.Exists(packFile) ? new Ini(packFile).Get("COM", "LINE", "NETWORK") : "NETWORK";
                    if (want.Equals("NONE", StringComparison.OrdinalIgnoreCase)) want = "NETWORK";
                }
                var xi = new Ini(live);
                if (!xi.Get("COM", "LINE", "").Equals(want, StringComparison.OrdinalIgnoreCase))
                { xi.Set("COM", "LINE", want); Log("LINE=" + want); }
            }
            catch (Exception ex) { Log("ApplyLine: " + ex.Message); }
        }

        // Simulation mode: swap Paddle.exe for a stand-in that exits at once (the real Paddle
        // hangs with no controller). The real one is kept as Paddle.real.exe.
        static bool IsStub(string f) { return File.Exists(f) && new FileInfo(f).Length < 64 * 1024; }

        public static void ApplyPaddle()
        {
            try
            {
                var bin = Path.Combine(XilogDir, "Bin");
                var paddle = Path.Combine(bin, "Paddle.exe");
                var saved = Path.Combine(bin, "Paddle.real.exe");
                var stub = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "PaddleStub.exe");
                if (Simulation)
                {
                    if (!File.Exists(stub)) return;
                    if (File.Exists(paddle) && !IsStub(paddle))
                    {
                        if (File.Exists(saved)) File.Delete(saved);
                        File.Move(paddle, saved);
                        Log("Paddle -> Paddle.real.exe (simulation)");
                    }
                    if (!File.Exists(paddle) && File.Exists(saved)) File.Copy(stub, paddle);
                }
                else if (File.Exists(saved))
                {
                    if (IsStub(paddle)) File.Delete(paddle);
                    if (!File.Exists(paddle)) { File.Move(saved, paddle); Log("Real Paddle restored"); }
                    else File.Delete(saved);   // a reinstall already put the real one back
                }
            }
            catch (Exception ex) { Log("ApplyPaddle: " + ex.Message); }
        }

        // Paddle saves where its window was when it closed; if that was minimized (-32000)
        // it would next open off-screen. Put it back at the top left.
        static void FixPaddlePosition()
        {
            try
            {
                var f = Path.Combine(XilogDir, @"Cfg\paddle.ini");
                if (!File.Exists(f)) return;
                var ini = new Ini(f);
                foreach (var k in new[] { "PosX", "PosY" })
                {
                    int v;
                    if (int.TryParse(ini.Get("Generale", k, "0"), out v) && (v < -2000 || v > 10000))
                    { ini.Set("Generale", k, "0"); Log("paddle.ini " + k + " " + v + " -> 0"); }
                }
            }
            catch (Exception ex) { Log("FixPaddlePosition: " + ex.Message); }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool MoveWindow(IntPtr h, int x, int y, int w, int ht, bool repaint);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool GetWindowRect(IntPtr h, out RECT r);
        struct RECT { public int L, T, R, B; }

        // Paddle's window can't be resized by hand and often opens far too tall.
        // Wait for it (up to 2 minutes), then set its height; repeat a few times
        // in case Paddle resizes itself while it starts up.
        public static int PaddleFix(int height)
        {
            var end = DateTime.Now.AddMinutes(2);
            int done = 0;
            while (DateTime.Now < end && done < 5)
            {
                System.Threading.Thread.Sleep(done == 0 ? 1000 : 2000);
                foreach (var pr in Process.GetProcessesByName("Paddle"))
                {
                    try
                    {
                        pr.Refresh();
                        var h = pr.MainWindowHandle;
                        if (h == IntPtr.Zero) continue;
                        RECT r;
                        if (!GetWindowRect(h, out r) || r.L < -2000) continue;   // minimized
                        if (r.B - r.T != height) MoveWindow(h, r.L, r.T, r.R - r.L, height, true);
                        if (done == 0) Log("Paddle height -> " + height);
                        done++;
                    }
                    catch { }
                }
            }
            return 0;
        }

        public static Machine CurrentMachine()
        {
            return Machines().FirstOrDefault(x => x.Name.Equals(Current, StringComparison.OrdinalIgnoreCase));
        }

        // SCM's ESAClear list: Kvara/ESA background programs that can keep running after PanelMac
        // closes. Left over, they make the next PanelMac start hang.
        public static readonly string[] EsaBackground = { "guicad", "basemenu", "kvisogui", "drvkey500", "kvserver",
            "tksscope", "newtksscope", "tkskey", "tksshare", "wbloc", "tksdiff", "ncrun", "lnk", "sim32", "paddle" };

        static int Kill(IEnumerable<string> names)
        {
            int n = 0;
            foreach (var name in names)
                foreach (var pr in Process.GetProcessesByName(name))
                {
                    try { pr.Kill(); pr.WaitForExit(5000); n++; Log("Closed " + name); } catch { }
                }
            return n;
        }

        // Before a start or a switch: only if PanelMac itself is closed
        public static void ClearLeftovers()
        {
            if (Process.GetProcessesByName("PanelMac").Length > 0) return;
            if (Kill(EsaBackground) > 0) System.Threading.Thread.Sleep(1000);
        }

        // Full ESAClear, for when PanelMac is frozen
        public static int ResetAll()
        {
            int n = Kill(new[] { "panelmac" }.Concat(EsaBackground).Concat(new[] { "parsifal", "epl" }));
            System.Threading.Thread.Sleep(1000);
            return n;
        }

        public static void Launch(string exe, string workDir)
        {
            Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = workDir, UseShellExecute = true });
        }

        // PanelMac starts Paddle by itself, so only PanelMac is launched here.
        public static void StartPanelMac()
        {
            var bin = Path.Combine(XilogDir, "Bin");
            if (Process.GetProcessesByName("PanelMac").Length > 0)
                throw new Exception("PanelMac is already running.");
            ClearLeftovers();
            ApplyLine(CurrentMachine());
            ApplyPaddle();
            FixPaddlePosition();
            Launch(Path.Combine(bin, "PanelMac.exe"), bin);
            var m = CurrentMachine();
            if (!Simulation && m != null && m.PaddleHeight > 0)
                Process.Start(new ProcessStartInfo(Application.ExecutablePath, "/paddlefix " + m.PaddleHeight) { UseShellExecute = false, CreateNoWindow = true });
        }
    }

    class Progress : IProgress<string>
    {
        readonly Action<string> a;
        public Progress(Action<string> a) { this.a = a; }
        public void Report(string v) { a(v); }
    }

    // ------------------------------------------------------------------- UI
    class MainForm : Form
    {
        readonly bool setupMode, lockAfterSetup;
        List<Machine> machines;
        Label lblCurrent, lblStatus;
        FlowLayoutPanel tiles;
        Button btnStart;
        CheckBox chkSim;
        Label lblSim;
        Label lblVersion;
        Button btnUpdate;

        static readonly Color Dark = Color.FromArgb(32, 38, 46);
        static readonly Color Accent = Color.FromArgb(0, 120, 70);
        static readonly Color Tile = Color.FromArgb(242, 244, 247);

        public MainForm(bool setup, bool lockIt)
        {
            setupMode = setup; lockAfterSetup = lockIt;
            Text = "Xilog Plus - Machine Selector";
            Font = new Font("Segoe UI", 10f);
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            ClientSize = new Size(760, 520);
            BackColor = Color.White;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            var header = new Panel { Dock = DockStyle.Top, Height = 110, BackColor = Dark };
            var lblSmall = new Label { Text = "THIS PC IS SET UP FOR", ForeColor = Color.FromArgb(170, 180, 190), AutoSize = true, Location = new Point(24, 18), Font = new Font("Segoe UI", 9f, FontStyle.Bold) };
            lblCurrent = new Label { ForeColor = Color.White, AutoSize = true, Location = new Point(20, 38), Font = new Font("Segoe UI", 28f, FontStyle.Bold) };
            lblSim = new Label { Text = "SIMULATION", ForeColor = Color.Black, BackColor = Color.FromArgb(255, 176, 32), AutoSize = true, Padding = new Padding(14, 8, 14, 8), Location = new Point(516, 34), Font = new Font("Segoe UI", 12f, FontStyle.Bold) };
            header.Controls.Add(lblSmall); header.Controls.Add(lblCurrent); header.Controls.Add(lblSim);

            var lblPick = new Label { Text = setupMode ? "Choose the machine this PC will run:" : "Switch machine (close PanelMac first):", AutoSize = true, Location = new Point(24, 126), Font = new Font("Segoe UI", 11f, FontStyle.Bold) };

            tiles = new FlowLayoutPanel { Location = new Point(20, 156), Size = new Size(720, 200), WrapContents = true, AutoScroll = true };

            chkSim = new CheckBox { Text = "Simulation mode\n(no machine connected)", AutoSize = true, Location = new Point(24, 374), Checked = Switcher.Simulation };
            chkSim.CheckedChanged += (s, e) =>
            {
                try
                {
                    if (Process.GetProcessesByName("PanelMac").Length > 0)
                    {
                        MessageBox.Show(this, "Close PanelMac first, then change Simulation mode.", "Machine Selector", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        chkSim.Checked = Switcher.Simulation; return;
                    }
                    Switcher.Simulation = chkSim.Checked;
                    Switcher.ClearLeftovers();
                    Switcher.ApplyLine(Switcher.CurrentMachine());
                    Switcher.ApplyPaddle();
                }
                catch (Exception ex) { Switcher.Log("Simulation: " + ex.Message); }
                Refresh2();
            };

            btnStart = new Button { Size = new Size(420, 56), Location = new Point(316, 370), FlatStyle = FlatStyle.Flat, BackColor = Accent, ForeColor = Color.White, Font = new Font("Segoe UI", 13f, FontStyle.Bold) };
            btnStart.FlatAppearance.BorderSize = 0;
            btnStart.Click += (s, e) => StartPanelMac();

            lblStatus = new Label { AutoSize = false, Location = new Point(24, 440), Size = new Size(500, 60), ForeColor = Color.DimGray };
            var btnReset = new Button { Text = "PanelMac stuck? Close all Xilog programs", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(8, 4, 8, 4), Location = new Point(316, 444), FlatStyle = FlatStyle.Flat, BackColor = Tile, ForeColor = Dark, Font = new Font("Segoe UI", 9f) };
            btnReset.FlatAppearance.BorderColor = Color.FromArgb(210, 214, 220);
            btnReset.Click += (s, e) =>
            {
                if (MessageBox.Show(this, "Force-close PanelMac, Paddle, the editor and all Xilog/ESA background programs?\n\nUnsaved changes in them will be lost.",
                    "Close all Xilog programs", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
                Cursor = Cursors.WaitCursor;
                int n = Switcher.ResetAll();
                Cursor = Cursors.Default;
                lblStatus.Text = n > 0 ? "Closed " + n + " program(s). You can start PanelMac again." : "Nothing was running.";
            };

            lblVersion = new Label { Text = "Machine Selector v" + Switcher.AppVersion, Location = new Point(24, 416), AutoSize = true, ForeColor = Color.DimGray, Font = new Font("Segoe UI", 8f) };
            btnUpdate = new Button { Text = "Check for update", Location = new Point(24, 438), Size = new Size(180, 30), FlatStyle = FlatStyle.Flat, BackColor = Tile, ForeColor = Dark, Font = new Font("Segoe UI", 9f) };
            btnUpdate.FlatAppearance.BorderColor = Color.FromArgb(210, 214, 220);
            btnUpdate.Click += (s, e) => CheckForUpdate();
            Controls.AddRange(new Control[] { header, lblPick, tiles, chkSim, btnStart, lblStatus, btnReset, lblVersion, btnUpdate });
            // Sizes depend on Windows display scaling: line things up once they are measured
            Load += (s, e) =>
            {
                lblSim.Left = header.ClientSize.Width - lblSim.Width - 24;
                lblSim.Top = (header.ClientSize.Height - lblSim.Height) / 2;
                btnReset.Left = btnStart.Right - btnReset.Width;
                btnReset.Top = btnStart.Bottom + 12;
                lblStatus.Top = btnReset.Top;
                lblStatus.Width = Math.Max(120, btnReset.Left - lblStatus.Left - 12);
                int need = Math.Max(btnReset.Bottom, lblStatus.Bottom) + 16;
                if (ClientSize.Height < need) ClientSize = new Size(ClientSize.Width, need);
            };
            AcceptButton = btnStart;
            Refresh2();
        }

        void Refresh2()
        {
            machines = Switcher.Machines();
            var cur = machines.FirstOrDefault(m => m.Name.Equals(Switcher.Current, StringComparison.OrdinalIgnoreCase));
            lblCurrent.Text = cur != null ? cur.Title : "No machine chosen";
            lblSim.Visible = Switcher.Simulation;
            btnStart.Enabled = cur != null;
            btnStart.Text = cur != null ? "\u25B6  Start PanelMac  -  " + cur.Title : "Choose a machine first";
            tiles.Controls.Clear();
            bool locked = Switcher.Locked && !setupMode;
            foreach (var m in machines)
            {
                var mm = m;
                bool isCur = cur != null && m.Name == cur.Name;
                var b = new Button
                {
                    Size = new Size(226, 180), Margin = new Padding(6), FlatStyle = FlatStyle.Flat,
                    BackColor = isCur ? Accent : Tile, ForeColor = isCur ? Color.White : Dark,
                    Text = m.Title + "\n\n" + m.Description + (isCur ? "\n\n\u2714 CURRENT" : ""),
                    Font = new Font("Segoe UI", 11f, FontStyle.Bold), TextAlign = ContentAlignment.MiddleCenter,
                    Enabled = !locked || isCur, Cursor = Cursors.Hand
                };
                b.FlatAppearance.BorderColor = isCur ? Accent : Color.FromArgb(210, 214, 220);
                b.Click += (s, e) => Pick(mm);
                tiles.Controls.Add(b);
            }
            if (machines.Count == 0)
                lblStatus.Text = "No machine configurations found in " + Switcher.Root;
            else if (locked)
                lblStatus.Text = "This PC is locked to " + (cur != null ? cur.Title : "?") + ". (To unlock, set Locked=0 in " + Switcher.IniPath + ")";
            else
                lblStatus.Text = "Xilog Plus: " + Switcher.XilogDir;
        }

        void Pick(Machine m)
        {
            if (m.Name.Equals(Switcher.Current, StringComparison.OrdinalIgnoreCase) && !setupMode) return;
            Switcher.ClearLeftovers();
            var running = Switcher.RunningBlockers();
            if (running.Count > 0)
            {
                var names = string.Join(", ", running.Select(p => p.ProcessName).Distinct());
                MessageBox.Show(this, "Please close these programs first:\n\n" + names + "\n\nThen pick the machine again.",
                    "Programs still running", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (MessageBox.Show(this,
                "Switch this PC to the " + m.Title + "?\n\nOnly connect to the " + m.Title + " with this setting.\n" +
                "Running PanelMac against the wrong machine can move axes and tools to wrong positions.",
                "Switch machine", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

            Cursor = Cursors.WaitCursor;
            try
            {
                Switcher.SwitchTo(m, machines, new Progress(s => { lblStatus.Text = s; lblStatus.Refresh(); }));
                if (setupMode && lockAfterSetup) new Ini(Switcher.IniPath).Set("Selector", "Locked", "1");
            }
            catch (Exception ex)
            {
                Switcher.Log("ERROR " + ex);
                MessageBox.Show(this, "Switching failed:\n\n" + ex.Message + "\n\nDetails are in " + Switcher.LogPath,
                    "Machine Selector", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally { Cursor = Cursors.Default; Refresh2(); }
        }

        void StartPanelMac()
        {
            try { Switcher.StartPanelMac(); Close(); }
            catch (Exception ex) { MessageBox.Show(this, "Could not start PanelMac:\n\n" + ex.Message, "Machine Selector", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        }

        void CheckForUpdate()
        {
            string why;
            if (Switcher.UpdateBlocked(out why)) { MessageBox.Show(this, why, "Update blocked", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            lblStatus.Text = "Checking for Selector update..."; lblStatus.Refresh();
            string ver, url, err;
            if (!Switcher.FetchManifest(out ver, out url, out err)) { lblStatus.Text = "Update check failed: " + err; return; }
            if (!Switcher.IsNewer(ver, Switcher.AppVersion)) { lblStatus.Text = "Machine Selector is up to date (v" + Switcher.AppVersion + ")."; return; }
            if (MessageBox.Show(this, "A newer Machine Selector is available.\n\nInstalled: v" + Switcher.AppVersion + "\nAvailable: v" + ver + "\n\nThe Selector will close, update, and reopen. Continue?", "Update available", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) { lblStatus.Text = "Update canceled."; return; }
            if (Switcher.UpdateBlocked(out why)) { MessageBox.Show(this, why, "Update blocked", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            lblStatus.Text = "Downloading v" + ver + "..."; lblStatus.Refresh();
            var e2 = Switcher.DownloadAndApply(ver, url);
            if (e2 != null) lblStatus.Text = e2;
        }
    }

    // ---------------------------------------------------------------- Main
    static class Program
    {
        static bool IsAdmin()
        {
            return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool SetProcessDPIAware();

        [STAThread]
        static int Main(string[] args)
        {
            try { SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            // Switching changes Program Files and C:\Kvara, and Xilog runs as admin: elevate once here.
            if (!IsAdmin())
            {
                try
                {
                    Process.Start(new ProcessStartInfo(Application.ExecutablePath,
                        string.Join(" ", args.Select(a => "\"" + a + "\""))) { Verb = "runas", UseShellExecute = true });
                }
                catch { }
                return 0;
            }

            try
            {
                Directory.CreateDirectory(Switcher.Root);
                var a = args.Select(x => x.ToLowerInvariant()).ToList();

                if (a.Contains("/paddlefix") && a.IndexOf("/paddlefix") + 1 < args.Length)
                {
                    int h; int.TryParse(args[a.IndexOf("/paddlefix") + 1], out h);
                    return h > 0 ? Switcher.PaddleFix(h) : 0;
                }

                if (a.Contains("/tool") && a.IndexOf("/tool") + 1 < args.Length)
                    return RunTool(args[a.IndexOf("/tool") + 1]);

                if (a.Contains("/start") && Switcher.Locked && Switcher.Current != "")
                {
                    Switcher.StartPanelMac();
                    return 0;
                }

                Application.Run(new MainForm(a.Contains("/setup"), a.Contains("/lock")));
                return 0;
            }
            catch (Exception ex)
            {
                Switcher.Log("FATAL " + ex);
                MessageBox.Show(ex.Message, "Machine Selector", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }

        // Tools that only make sense on some machines (set in each machine.ini: Tools=GlassRabbet,...)
        static int RunTool(string tool)
        {
            var toolsIni = new Ini(Path.Combine(Switcher.Root, "tools.ini"));
            string exe = Environment.ExpandEnvironmentVariables(toolsIni.Get(tool, "Exe", ""));
            string title = toolsIni.Get(tool, "Title", tool);
            var cur = Switcher.Machines().FirstOrDefault(m => m.Name.Equals(Switcher.Current, StringComparison.OrdinalIgnoreCase));

            if (cur == null)
            {
                MessageBox.Show("Choose a machine in the Machine Selector first.", title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return 1;
            }
            if (!cur.Tools.Contains(tool))
            {
                MessageBox.Show(title + " isn't used on the " + cur.Title + ".\n\nSwitch to a machine it's set up for in the Machine Selector.",
                    title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return 1;
            }
            if (!File.Exists(exe))
            {
                MessageBox.Show(title + " was not found:\n" + exe, title, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
            Switcher.Launch(exe, Path.GetDirectoryName(exe));
            return 0;
        }
    }
}
