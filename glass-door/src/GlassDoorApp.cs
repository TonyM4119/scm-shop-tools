// SCM Glass Door - replacement for SCM Glass Rabbet 2.0
//
// Glass Rabbet tab : door size + BOTH rails + BOTH stiles (opening is calculated),
//                    rabbet depth/width, glass slot on/off.  Writes SCMGlassDoor#.xxl
//                    which calls Job\SUB\MATIC_V.PGM and Job\SUB\GlassDoor.PGM.
// Four Side Profile: same as the old app (Edges.xml -> FourSideProfile.PGM).
//
// Talks to PanelMac exactly like the old app: Winxiso converts .xxl -> .pgm, then
// SCM's Supervisor.dll (Superv\EXEC.DAT / STATUS.DAT) loads it in area A.
//
// Build (32-bit, needs Supervisor.dll next to it):
//   mcs -target:winexe -platform:x86 -sdk:4.5 -out:"SCM Glass Door.exe" -win32icon:glassdoor.ico
//       -r:System.Windows.Forms.dll -r:System.Drawing.dll -r:System.Data.dll -r:System.Xml.dll
//       -r:System.Core.dll -r:Supervisor.dll GlassDoorApp.cs

using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.IO.Compression;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("SCM Glass Door")]
[assembly: System.Reflection.AssemblyVersion("1.2.0.0")]

namespace GlassDoor
{
    static class Paths
    {
        // Same Xilog the old app used (C:\Program Files\...), which on the new PCs is a
        // link to the real install; fall back to Program Files (x86).
        public static string Xilog
        {
            get
            {
                foreach (var e in new[] { "ProgramW6432", "ProgramFiles", "ProgramFiles(x86)" })
                {
                    var pf = Environment.GetEnvironmentVariable(e);
                    if (string.IsNullOrEmpty(pf)) continue;
                    var d = Path.Combine(pf, "Scm Group", "Xilog Plus");
                    if (Directory.Exists(Path.Combine(d, "Job"))) return d;
                }
                return @"C:\Program Files\Scm Group\Xilog Plus";
            }
        }
        public static string Job { get { return Path.Combine(Xilog, "Job"); } }
        public static string Sub { get { return Path.Combine(Job, "SUB"); } }

        public static string Edges
        {
            get
            {
                foreach (var e in new[] { "ProgramW6432", "ProgramFiles", "ProgramFiles(x86)" })
                {
                    var pf = Environment.GetEnvironmentVariable(e);
                    if (string.IsNullOrEmpty(pf)) continue;
                    var f = Path.Combine(pf, "Scm Group", "SCM Cabinet Door", "Edges.xml");
                    if (File.Exists(f)) return f;
                }
                return @"C:\Program Files\Scm Group\SCM Cabinet Door\Edges.xml";
            }
        }

        // Winxiso converts .xxl to .pgm. Look in Xilog's Bin folders, then on PATH.
        public static string Winxiso
        {
            get
            {
                var tries = new List<string> { Path.Combine(Xilog, "Bin", "Winxiso.exe") };
                foreach (var e in new[] { "ProgramFiles(x86)", "ProgramW6432", "ProgramFiles" })
                {
                    var pf = Environment.GetEnvironmentVariable(e);
                    if (!string.IsNullOrEmpty(pf)) tries.Add(Path.Combine(pf, "Scm Group", "Xilog Plus", "Bin", "Winxiso.exe"));
                }
                foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
                    if (dir.Trim().Length > 0) tries.Add(Path.Combine(dir.Trim(), "Winxiso.exe"));
                foreach (var t in tries) { try { if (File.Exists(t)) return t; } catch { } }
                return null;
            }
        }

        public static string Settings
        {
            get
            {
                var d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SCM Glass Door");
                Directory.CreateDirectory(d);
                return Path.Combine(d, "settings.ini");
            }
        }
    }

    // Simple key=value settings
    class Store
    {
        readonly Dictionary<string, string> v = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public Store()
        {
            try
            {
                if (File.Exists(Paths.Settings))
                    foreach (var l in File.ReadAllLines(Paths.Settings))
                    {
                        int i = l.IndexOf('=');
                        if (i > 0) v[l.Substring(0, i).Trim()] = l.Substring(i + 1).Trim();
                    }
            }
            catch { }
        }
        public string Get(string k, string d) { string s; return v.TryGetValue(k, out s) ? s : d; }
        public void Set(string k, string s) { v[k] = s; }
        public void Save()
        {
            try { File.WriteAllLines(Paths.Settings, v.Select(p => p.Key + "=" + p.Value).ToArray()); } catch { }
        }
    }

    // Everything that touches Supervisor.dll lives here. The DLL is only touched inside
    // NoInlining methods called from try blocks, so a missing/unloadable DLL shows a
    // message instead of crashing the app.
    class Link
    {
        object comm;
        // One slot per side of the table. Each remembers the command number PanelMac was given.
        public int LeftCmd, RightCmd;
        public bool LeftFree = true, RightFree = true;
        public bool Available { get { return LeftFree && RightFree; } }
        public string Error;

        public Link()
        {
            try { comm = Create(Paths.Xilog + "\\"); }
            catch (Exception ex) { Error = "Supervisor.dll: " + ex.Message; }
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static object Create(string dir) { return new Supervisor.XilogComm(dir); }
        static Supervisor.XilogComm X(object o) { return (Supervisor.XilogComm)o; }

        public bool Connected { get { try { return comm != null && IsConn(comm); } catch { return false; } } }
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static bool IsConn(object o) { return X(o).IsConnected; }

        // Called by the timer, like the old app
        public void Poll()
        {
            if (comm == null) return;
            try { DoPoll(); } catch (Exception ex) { Error = ex.Message; }
        }
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        void DoPoll()
        {
            var c = X(comm);
            var status = c.ReadStatus();
            if (!c.IsConnected) { c.Connect(); return; }
            bool whole = LeftCmd == RightCmd;   // long door on AD: tracked under area A
            if (!LeftFree) LeftFree = IsDone(c, status, "A", LeftCmd);
            if (!RightFree) RightFree = whole ? LeftFree : IsDone(c, status, "D", RightCmd);
        }

        static bool IsDone(Supervisor.XilogComm c, string status, string area, int cmd)
        {
            return string.Equals(c.CheckProgramStatus(status, area, cmd), "DONE", StringComparison.OrdinalIgnoreCase);
        }

        // field: AB = left side, DC = right side, AD = whole table (long doors, takes both sides)
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public void Load(string pgmName, string field)
        {
            var c = X(comm);
            // The area letter is the field's first letter: AB/AD -> A (left), DC -> D (right).
            // PanelMac warns "Area unmatching" if they don't agree.
            c.SetCommand(field.Substring(0, 1), pgmName, field);
            int n = c.CommandNo;
            if (field == "DC") { RightCmd = n; RightFree = false; }
            else if (field == "AD") { LeftCmd = RightCmd = n; LeftFree = RightFree = false; }
            else { LeftCmd = n; LeftFree = false; }
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        // Cancels only the program on one side. A long door (AD) covers both sides, so it is
        // cancelled from either button.
        public bool Cancel(bool right)
        {
            var c = X(comm);
            bool whole = !LeftFree && !RightFree && LeftCmd == RightCmd;
            if (whole) { c.CancelCommand(LeftCmd); LeftFree = RightFree = true; return true; }
            if (right) { if (RightFree) return false; c.CancelCommand(RightCmd); RightFree = true; return true; }
            if (LeftFree) return false;
            c.CancelCommand(LeftCmd); LeftFree = true; return true;
        }
    }

    static class Num
    {
        public static readonly CultureInfo C = CultureInfo.InvariantCulture;
        public static bool Try(string s, out double d)
        {
            return double.TryParse((s ?? "").Trim(), NumberStyles.Float, C, out d)
                || double.TryParse((s ?? "").Trim(), NumberStyles.Float, CultureInfo.CurrentCulture, out d);
        }
        public static string F(double d) { return d.ToString("0.####", C); }
    }

    class MainForm : Form
    {
        static readonly Color Dark = Color.FromArgb(32, 36, 44), Green = Color.FromArgb(32, 140, 72), Wood = Color.FromArgb(214, 184, 128), WoodDark = Color.FromArgb(160, 124, 70);

        readonly Store store = new Store();
        readonly Link link = new Link();
        readonly Timer timer = new Timer { Interval = 1000 };

        // --- Updater: pulls new app versions from the public GitHub repo ---
        const string AppVersion = "1.2.0";
        const string Repo = "TonyM4119/scm-shop-tools";
        const string ManifestUrl = "https://raw.githubusercontent.com/TonyM4119/scm-shop-tools/main/glass-door/version.txt";
        TabControl tabs; TabPage adminTab; RadioButton rbAccord, rbM100; Label lVersion, lUpdateStatus; Button btnCheckUpdate;

        // Glass tab
        TextBox tH, tW, tT, tRail0, tRail1, tStile0, tStile1, tRabD, tRabW, tSlotD, tChkL, tChkW;
        CheckBox cSlot, cSmallDoor;
        Label lOpening, lWarn;
        Panel diagram;
        // Four side tab
        TextBox fH, fW, fT;
        ComboBox cLeft, cRight, cTop, cBottom;
        TextBox fGFeed, fCGFeed;
        DataTable edges;
        // Bottom bar
        Panel statusLight; Label statusText;

        public MainForm()
        {
            Text = "SCM Glass Door";
            Font = new Font("Segoe UI", 10f);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(900, 600);
            BackColor = Color.White;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            tabs = new TabControl { Location = new Point(12, 12), Size = new Size(876, 520), Font = new Font("Segoe UI", 10.5f) };
            var tabGlass = new TabPage("Glass Rabbet") { BackColor = Color.White };
            var tabFour = new TabPage("Four Side Profile") { BackColor = Color.White };
            tabs.TabPages.Add(tabGlass); tabs.TabPages.Add(tabFour);
            BuildGlass(tabGlass);
            BuildFour(tabFour);

            statusLight = new Panel { Location = new Point(14, 548), Size = new Size(22, 22), BackColor = Color.Red };
            statusText = new Label { Location = new Point(42, 548), Size = new Size(560, 40), Text = "NOT connected to PanelMac" };
            var btnClearL = new Button { Text = "Clear left", Location = new Point(612, 544), Size = new Size(136, 34), FlatStyle = FlatStyle.System };
            var btnClearR = new Button { Text = "Clear right", Location = new Point(752, 544), Size = new Size(136, 34), FlatStyle = FlatStyle.System };
            btnClearL.Click += (s, e) => ClearSide(false);
            btnClearR.Click += (s, e) => ClearSide(true);
            Controls.AddRange(new Control[] { tabs, statusLight, statusText, btnClearL, btnClearR });

            // Version text in the bottom-right corner. Double-click it to show/hide the hidden admin menu.
            lVersion = new Label { Text = "v" + AppVersion, Location = new Point(ClientSize.Width - 96, ClientSize.Height - 18), Size = new Size(90, 16), ForeColor = Color.FromArgb(150, 150, 150), Font = new Font("Segoe UI", 8f), TextAlign = ContentAlignment.MiddleRight };
            lVersion.DoubleClick += (s, e) => ToggleAdmin();
            Controls.Add(lVersion); lVersion.BringToFront();
            BuildAdmin();

            LoadSettings();
            CleanOldJobs();
            timer.Tick += (s, e) => { timer.Stop(); link.Poll(); RefreshStatus(); timer.Start(); };
            Shown += (s, e) =>
            {
                timer.Start(); EnsureGlassDoorSub(false);
                // Developer self-test (not used in normal running): send both programs and close
                if (Environment.GetEnvironmentVariable("GLASSDOOR_SELFTEST") == "1")
                {
                    SendGlass(Side.Both); link.LeftFree = link.RightFree = true;
                    foreach (var c in new[] { cLeft, cRight, cTop, cBottom }) if (c.Items.Count > 0) c.SelectedIndex = Math.Min(1, c.Items.Count - 1);
                    SendFour(Side.Right); Close();
                }
            };
            FormClosing += (s, e) => SaveSettings();
        }

        // ------------------------------------------------------------------ Glass tab
        void BuildGlass(TabPage p)
        {
            int x = 16, y = 14;
            p.Controls.Add(Group("Door", x, y, 300, 128, g =>
            {
                tH = Field(g, "Height (X length)", 0);
                tW = Field(g, "Width (Y)", 1);
                tT = Field(g, "Thickness", 2);
            }));
            p.Controls.Add(Group("Frame - measure all four", x, y + 136, 300, 160, g =>
            {
                tRail0 = Field(g, "Rail at X0 (pin corner)", 0);
                tRail1 = Field(g, "Rail at right end", 1);
                tStile0 = Field(g, "Stile at Y0 (pin side)", 2);
                tStile1 = Field(g, "Stile at far side", 3);
            }));
            p.Controls.Add(Group("Rabbet", x, y + 304, 300, 128, g =>
            {
                tRabD = Field(g, "Depth", 0);
                tRabW = Field(g, "Width", 1);
                cSlot = new CheckBox { Text = "Cut glass slot, depth:", Location = new Point(12, 92), AutoSize = true };
                tSlotD = new TextBox { Location = new Point(196, 89), Width = 88 };
                cSlot.CheckedChanged += (s, e) => { tSlotD.Enabled = cSlot.Checked; Recalc(); };
                g.Controls.Add(cSlot); g.Controls.Add(tSlotD);
            }));

            diagram = new DoubleBufferedPanel { Location = new Point(332, 20), Size = new Size(520, 300), BackColor = Color.FromArgb(246, 247, 249) };
            diagram.Paint += DrawDiagram;
            p.Controls.Add(diagram);

            lOpening = new Label { Location = new Point(332, 328), Size = new Size(520, 26), Font = new Font("Segoe UI", 11f, FontStyle.Bold), ForeColor = Dark };
            p.Controls.Add(lOpening);
            p.Controls.Add(Group("Check (optional) - measured opening", 332, 358, 300, 80, g =>
            {
                cSmallDoor = new CheckBox { Text = "Use as the opening  (small door - left side only)", Location = new Point(12, 18), AutoSize = true };
                g.Controls.Add(cSmallDoor);
                g.Controls.Add(new Label { Text = "Length", Location = new Point(12, 50), AutoSize = true });
                tChkL = new TextBox { Location = new Point(70, 47), Width = 70 };
                g.Controls.Add(new Label { Text = "Width", Location = new Point(152, 50), AutoSize = true });
                tChkW = new TextBox { Location = new Point(204, 47), Width = 70 };
                g.Controls.Add(tChkL); g.Controls.Add(tChkW);
            }));
            lWarn = new Label { Location = new Point(640, 358), Size = new Size(212, 80), ForeColor = Color.FromArgb(190, 60, 20) };
            p.Controls.Add(lWarn);

            var gb = SendButtons(p, side => SendGlass(side));
            // Small-door mode runs on the left side only, so grey out Both / Right while it is on.
            cSmallDoor.CheckedChanged += (s, e) => { gb[1].Enabled = !cSmallDoor.Checked; gb[2].Enabled = !cSmallDoor.Checked; Recalc(); };

            foreach (var t in new[] { tH, tW, tT, tRail0, tRail1, tStile0, tStile1, tRabD, tRabW, tSlotD, tChkL, tChkW })
                t.TextChanged += (s, e) => Recalc();
            var parts = new Dictionary<TextBox, string> { { tH, "H" }, { tW, "W" }, { tRail0, "Rail0" }, { tRail1, "Rail1" }, { tStile0, "Stile0" }, { tStile1, "Stile1" }, { tRabW, "RabW" } };
            foreach (var kv in parts)
            {
                var key = kv.Value;
                kv.Key.Enter += (s, e) => { focusPart = key; diagram.Invalidate(); };
                kv.Key.Leave += (s, e) => { if (focusPart == key) { focusPart = ""; diagram.Invalidate(); } };
            }
        }

        class DoubleBufferedPanel : Panel { public DoubleBufferedPanel() { DoubleBuffered = true; } }

        static GroupBox Group(string title, int x, int y, int w, int h, Action<GroupBox> fill)
        {
            var g = new GroupBox { Text = title, Location = new Point(x, y), Size = new Size(w, h) };
            fill(g);
            return g;
        }

        static TextBox Field(GroupBox g, string label, int row)
        {
            g.Controls.Add(new Label { Text = label, Location = new Point(12, 28 + row * 32), Size = new Size(184, 24) });
            var t = new TextBox { Location = new Point(196, 25 + row * 32), Width = 88 };
            g.Controls.Add(t);
            return t;
        }

        static double V(TextBox t) { double d; return Num.Try(t.Text, out d) ? d : double.NaN; }

        // Effective frame + opening. In small-door override mode the FAR rail/stile grow so the
        // opening equals the measured Check values; otherwise everything is exactly as entered.
        // (The glass sub computes OpenL = DX - RailL - RailR, so growing RailR forces the opening.)
        void EffFrame(out double railL, out double railR, out double stileB, out double stileT, out double oL, out double oW)
        {
            double H = V(tH), W = V(tW);
            railL = V(tRail0); railR = V(tRail1); stileB = V(tStile0); stileT = V(tStile1);
            oL = H - railL - railR; oW = W - stileB - stileT;
            if (cSmallDoor != null && cSmallDoor.Checked)
            {
                double cL = V(tChkL), cW = V(tChkW);
                if (!double.IsNaN(cL) && cL > 0) { oL = cL; railR = H - railL - cL; }
                if (!double.IsNaN(cW) && cW > 0) { oW = cW; stileT = W - stileB - cW; }
            }
        }

        // Returns problems that must be fixed (errors) and things worth a look (warnings)
        void Check(out List<string> errors, out List<string> warnings)
        {
            errors = new List<string>(); warnings = new List<string>();
            double H = V(tH), W = V(tW), T = V(tT), r0 = V(tRail0), r1 = V(tRail1), s0 = V(tStile0), s1 = V(tStile1), rd = V(tRabD), rw = V(tRabW), sd = V(tSlotD);
            var all = new[] { H, W, T, r0, r1, s0, s1, rd, rw };
            if (all.Any(double.IsNaN) || (cSlot.Checked && double.IsNaN(sd))) { errors.Add("Fill in every size with a number."); return; }
            if (all.Any(d => d <= 0)) { errors.Add("Sizes must be greater than 0."); return; }
            bool ov = cSmallDoor != null && cSmallDoor.Checked;
            double railL, railR, stileB, stileT, oL, oW;
            EffFrame(out railL, out railR, out stileB, out stileT, out oL, out oW);
            if (ov && railR <= 0) errors.Add("Measured opening length is too long for this door height - no room for the far rail.");
            if (ov && stileT <= 0) errors.Add("Measured opening width is too wide for this door - no room for the far stile.");
            if (oL < 2 || oW < 2) errors.Add("Opening would be under 2\" - check the sizes.");
            if (rd >= T) errors.Add("Rabbet depth must be less than the door thickness.");
            if (cSlot.Checked && sd <= 0) errors.Add("Slot depth must be greater than 0 (or untick the slot).");
            double frame = new[] { railL, railR, stileB, stileT }.Min();
            double reach = rw + (cSlot.Checked ? 0.25 : 0);
            if (frame > 0 && reach >= frame) errors.Add("Rabbet" + (cSlot.Checked ? " + slot" : "") + " (" + Num.F(reach) + "\") is as wide as the narrowest rail/stile (" + Num.F(frame) + "\").");
            else if (frame > 0 && frame - reach < 0.5) warnings.Add("Only " + Num.F(frame - reach) + "\" of frame left outside the rabbet.");
            double cL = V(tChkL), cW = V(tChkW);
            const double tol = 1.0 / 32;
            if (ov)
            {
                warnings.Add("Small-door mode: opening forced to " + In(oL) + " x " + In(oW) + ", far rail/stile grown to fit, left side only.");
            }
            else
            {
                if (!double.IsNaN(cL) && cL > 0 && Math.Abs(cL - oL) > tol) warnings.Add("Measured opening length " + Num.F(cL) + "\" vs calculated " + Num.F(oL) + "\".");
                if (!double.IsNaN(cW) && cW > 0 && Math.Abs(cW - oW) > tol) warnings.Add("Measured opening width " + Num.F(cW) + "\" vs calculated " + Num.F(oW) + "\".");
                if (Math.Abs(r0 - r1) > tol) warnings.Add("Rails differ by " + Num.F(Math.Abs(r0 - r1)) + "\" - opening is placed from the X0 rail.");
                if (Math.Abs(s0 - s1) > tol) warnings.Add("Stiles differ by " + Num.F(Math.Abs(s0 - s1)) + "\" - opening is placed from the Y0 stile.");
            }
        }

        void Recalc()
        {
            double railL, railR, stileB, stileT, oL, oW;
            EffFrame(out railL, out railR, out stileB, out stileT, out oL, out oW);
            bool ov = cSmallDoor != null && cSmallDoor.Checked;
            lOpening.Text = double.IsNaN(oL) || double.IsNaN(oW) ? "Opening: -" : (ov ? "Opening (forced): " : "Opening: ") + Num.F(oL) + "\" long  x  " + Num.F(oW) + "\" wide";
            List<string> err, warn; Check(out err, out warn);
            lWarn.ForeColor = err.Count > 0 ? Color.FromArgb(200, 30, 30) : Color.FromArgb(190, 110, 10);
            lWarn.Text = string.Join("\n", err.Concat(warn).Take(3).ToArray());
            diagram.Invalidate();
        }

        // Which box has the cursor, so the drawing can highlight that part
        string focusPart = "";

        static string In(double d) { return double.IsNaN(d) ? "?" : Num.F(d) + "\""; }

        void DimLine(Graphics g, PointF a, PointF b, string text, bool vertical, Color col)
        {
            using (var pen = new Pen(col, 1f) { CustomStartCap = new System.Drawing.Drawing2D.AdjustableArrowCap(3, 4), CustomEndCap = new System.Drawing.Drawing2D.AdjustableArrowCap(3, 4) })
                g.DrawLine(pen, a, b);
            var f = new Font("Segoe UI", 9f, FontStyle.Bold);
            var sz = g.MeasureString(text, f);
            var mid = new PointF((a.X + b.X) / 2, (a.Y + b.Y) / 2);
            RectangleF r = vertical ? new RectangleF(mid.X - sz.Width / 2, mid.Y - sz.Height / 2, sz.Width, sz.Height)
                                    : new RectangleF(mid.X - sz.Width / 2 - 2, mid.Y - sz.Height / 2, sz.Width + 4, sz.Height);
            using (var bg = new SolidBrush(diagram.BackColor)) g.FillRectangle(bg, r);
            using (var br = new SolidBrush(col)) g.DrawString(text, f, br, r.X + (vertical ? 0 : 2), r.Y);
        }

        void DrawDiagram(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            // the numbers as typed (shown on the drawing even if the shape can't be drawn)
            double tHv = V(tH), tWv = V(tW), tr0 = V(tRail0), tr1 = V(tRail1), ts0 = V(tStile0), ts1 = V(tStile1), trw = V(tRabW);
            // In small-door mode the far rail/stile grow to force the measured opening - draw them that way.
            if (cSmallDoor != null && cSmallDoor.Checked)
            {
                double cL = V(tChkL), cW = V(tChkW);
                if (!double.IsNaN(cL) && cL > 0 && !double.IsNaN(tHv) && !double.IsNaN(tr0)) tr1 = tHv - tr0 - cL;
                if (!double.IsNaN(cW) && cW > 0 && !double.IsNaN(tWv) && !double.IsNaN(ts0)) ts1 = tWv - ts0 - cW;
            }
            double H = tHv, W = tWv, r0 = tr0, r1 = tr1, s0 = ts0, s1 = ts1, rw = trw;
            bool valid = !new[] { H, W, r0, r1, s0, s1 }.Any(d => double.IsNaN(d) || d <= 0) && r0 + r1 < H && s0 + s1 < W;
            if (!valid) { H = 50; W = 25; r0 = r1 = s0 = s1 = 2.5; }
            if (double.IsNaN(rw) || rw < 0) rw = 0.5;

            // room around the door for the size labels
            var area = new RectangleF(86, 50, diagram.Width - 86 - 150, diagram.Height - 50 - 62);
            float k = (float)Math.Min(area.Width / H, area.Height / W);
            float dw = (float)(H * k), dh = (float)(W * k);
            float ox = area.X + (area.Width - dw) / 2, oy = area.Y + (area.Height - dh) / 2;
            Func<double, double, PointF> P = (px, py) => new PointF(ox + (float)(px * k), oy + dh - (float)(py * k));   // Y0 at the bottom
            var door = new RectangleF(ox, oy, dw, dh);
            var o1 = P(r0, W - s1); var o2 = P(H - r1, s0);
            var open = RectangleF.FromLTRB(o1.X, o1.Y, o2.X, o2.Y);

            Color hi = Color.FromArgb(30, 120, 220), ink = Color.FromArgb(40, 44, 52), dim = Color.FromArgb(90, 96, 108);
            using (var b = new SolidBrush(Wood)) g.FillRectangle(b, door);
            // highlight the part being typed in
            RectangleF? part = null;
            switch (focusPart)
            {
                case "Rail0": part = RectangleF.FromLTRB(door.Left, door.Top, open.Left, door.Bottom); break;
                case "Rail1": part = RectangleF.FromLTRB(open.Right, door.Top, door.Right, door.Bottom); break;
                case "Stile0": part = RectangleF.FromLTRB(door.Left, open.Bottom, door.Right, door.Bottom); break;
                case "Stile1": part = RectangleF.FromLTRB(door.Left, door.Top, door.Right, open.Top); break;
            }
            if (part.HasValue) using (var b = new SolidBrush(Color.FromArgb(150, hi))) g.FillRectangle(b, part.Value);
            using (var pen = new Pen(WoodDark, 2)) g.DrawRectangle(pen, door.X, door.Y, door.Width, door.Height);
            var rab1 = P(r0 - rw, W - s1 + rw); var rab2 = P(H - r1 + rw, s0 - rw);
            using (var pen = new Pen(Color.FromArgb(120, 70, 30), 1.5f) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dash })
                g.DrawRectangle(pen, rab1.X, rab1.Y, rab2.X - rab1.X, rab2.Y - rab1.Y);
            g.FillRectangle(Brushes.White, open);
            g.DrawRectangle(Pens.DimGray, open.X, open.Y, open.Width, open.Height);

            var f = new Font("Segoe UI", 9f, FontStyle.Bold);
            var fs = new Font("Segoe UI", 8.5f);
            Func<string, Color> C = key => focusPart == key ? hi : ink;
            var cc = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            var rr = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center };
            var ll = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center };

            // overall sizes: Height (X) along the top, Width (Y) down the right side
            DimLine(g, new PointF(door.Left, door.Top - 30), new PointF(door.Right, door.Top - 30), "Height " + In(tHv), false, focusPart == "H" ? hi : dim);
            float wx = door.Right + 118;
            DimLine(g, new PointF(wx, door.Top), new PointF(wx, door.Bottom), "Width\n" + In(tWv), true, focusPart == "W" ? hi : dim);

            // each frame member next to where it is
            using (var b = new SolidBrush(C("Rail0"))) g.DrawString("Rail X0\n" + In(tr0), f, b, new RectangleF(0, door.Y, door.X - 8, door.Height), rr);
            using (var b = new SolidBrush(C("Rail1"))) g.DrawString("Rail\n" + In(tr1), f, b, new RectangleF(door.Right + 8, door.Y, 90, door.Height), ll);
            using (var b = new SolidBrush(C("Stile1"))) g.DrawString("Stile  " + In(ts1), f, b, new RectangleF(door.X, door.Top - 18, door.Width, 16), cc);
            using (var b = new SolidBrush(C("Stile0"))) g.DrawString("Stile Y0  " + In(ts0), f, b, new RectangleF(door.X, door.Bottom + 3, door.Width, 16), cc);

            // opening (calculated) in the middle
            double oL = tHv - tr0 - tr1, oW = tWv - ts0 - ts1;
            string openTxt = valid ? "OPENING\n" + In(oL) + "  x  " + In(oW) : "OPENING\n(check sizes)";
            using (var b = new SolidBrush(valid ? Color.FromArgb(110, 110, 110) : Color.Firebrick)) g.DrawString(openTxt, new Font("Segoe UI", 10.5f, FontStyle.Bold), b, open, cc);

            // rabbet width note on the left rail side
            string rabTxt = "rabbet " + In(trw) + (cSlot.Checked ? " + slot" : "");
            using (var b = new SolidBrush(focusPart == "RabW" ? hi : Color.FromArgb(120, 70, 30))) g.DrawString(rabTxt, fs, b, open.X + 4, open.Bottom - 18);

            // stops / origin
            using (var b = new SolidBrush(Color.FromArgb(200, 40, 40))) g.FillEllipse(b, door.X - 6, door.Bottom - 6, 12, 12);
            g.DrawString("X0,Y0 (pins)", fs, Brushes.Firebrick, door.X - 80, door.Bottom + 22);
            g.DrawString("X →", fs, Brushes.DimGray, door.Right - 24, door.Bottom + 22);
            g.DrawString("dashed = rabbet", fs, Brushes.DimGray, diagram.Width - 104, 4);
        }

        void SendGlass(Side side)
        {
            if (cSmallDoor.Checked && side != Side.Left) { MessageBox.Show(this, "Small-door mode runs on the left side only.\n\nUse the Left side (AB) button.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            List<string> err, warn; Check(out err, out warn);
            if (err.Count > 0) { MessageBox.Show(this, string.Join("\n", err.ToArray()), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            if (warn.Count > 0 && MessageBox.Show(this, string.Join("\n", warn.ToArray()) + "\n\nSend anyway?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            double H = V(tH);
            var fields = Fields(side, H); if (fields == null) return;
            if (!ReadyToSend(fields)) return;
            if (!EnsureGlassDoorSub(true)) return;
            if (!ConfirmM100()) return;
            double railL, railR, stileB, stileT, oLx, oWx;
            EffFrame(out railL, out railR, out stileB, out stileT, out oLx, out oWx);
            string field = fields[0];
            var lines = new List<string>
            {
                "H DX=" + Num.F(H) + " DY=" + Num.F(V(tW)) + " DZ=" + Num.F(V(tT)) + " -" + field + " T=" + HdrToken + " R=1 *IN /DEF V=" + HdrV,
                ";",
                "S /\"" + Path.Combine(Paths.Sub, "MATIC_V.PGM") + "\"",
                ";",
                "PPAR RailL=" + Num.F(railL) + " ;Rail at X0",
                "PPAR RailR=" + Num.F(railR) + " ;Rail at right end" + (cSmallDoor.Checked ? " (grown for small-door opening)" : ""),
                "PPAR StileB=" + Num.F(stileB) + " ;Stile at Y0",
                "PPAR StileT=" + Num.F(stileT) + " ;Stile at far side",
                "PPAR RabbetD=" + Num.F(V(tRabD)) + " ;Rabbet Depth",
                "PPAR RabbetW=" + Num.F(V(tRabW)) + " ;Rabbet Width",
                "PPAR SlotD=" + (cSlot.Checked ? Num.F(V(tSlotD)) : "0") + " ;Slot Depth (0 = no slot)",
                "S /\"" + Path.Combine(Paths.Sub, "GlassDoor.PGM") + "\"",
                ";",
                ".EFO"
            };
            WriteAndLoad("SCMGlassDoor", lines, fields);
        }

        // ------------------------------------------------------------- Four side tab
        void BuildFour(TabPage p)
        {
            p.Controls.Add(Group("Door", 16, 14, 300, 128, g =>
            {
                fH = Field(g, "Height (X length)", 0);
                fW = Field(g, "Width (Y)", 1);
                fT = Field(g, "Thickness", 2);
            }));
            p.Controls.Add(Group("Edge profile for each side (from Edges.xml)", 332, 14, 520, 180, g =>
            {
                cLeft = Combo(g, "Left rail", 0);
                cRight = Combo(g, "Right rail", 1);
                cTop = Combo(g, "Top stile", 2);
                cBottom = Combo(g, "Bottom stile", 3);
            }));
            p.Controls.Add(Group("Feeds (in/min)", 16, 156, 300, 96, g =>
            {
                fGFeed = Field(g, "Grain (along the edge)", 0);
                fCGFeed = Field(g, "Cross grain (end grain)", 1);
            }));
            foreach (var c in new[] { cLeft, cRight, cTop, cBottom })
            {
                var cc = c;
                cc.SelectedIndexChanged += (s, e) => FillFeeds(cc.SelectedItem as EdgeItem);
            }
            SendButtons(p, side => SendFour(side));
            LoadEdges();
        }

        enum Side { Left, Right, Both }


        // Three send buttons along the bottom of a tab, laid out like the table: left | both | right
        Button[] SendButtons(TabPage p, Action<Side> send)
        {
            var defs = new[] {
                new { T = "◀  Left side (AB)", S = Side.Left, X = 332 },
                new { T = "Both sides", S = Side.Both, X = 509 },
                new { T = "Right side (DC)  ▶", S = Side.Right, X = 686 } };
            var made = new List<Button>();
            foreach (var d in defs)
            {
                var side = d.S;
                var b = new Button { Text = d.T, Location = new Point(d.X, 440), Size = new Size(166, 40), BackColor = Green, ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Font = new Font("Segoe UI", 10.5f, FontStyle.Bold) };
                b.FlatAppearance.BorderSize = 0;
                b.Click += (s, e) => send(side);
                p.Controls.Add(b);
                made.Add(b);
            }
            return made.ToArray();
        }

        // Which machine fields to load for a door of length H. Long doors (70"+) take the whole table (AD).
        string[] Fields(Side side, double H)
        {
            if (M100)
            {
                if (side != Side.Left) { MessageBox.Show(this, "M100 mode uses a single manual setup.\n\nUse the Left side button.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information); return null; }
                return new[] { "ij" };
            }
            if (H >= 70)
            {
                if (side != Side.Left) { MessageBox.Show(this, "Doors 70\" and longer use the whole table (field AD), so only one fits.\n\nUse the Left side button.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information); return null; }
                return new[] { "AD" };
            }
            if (side == Side.Left) return new[] { "AB" };
            if (side == Side.Right) return new[] { "DC" };
            return new[] { "AB", "DC" };
        }

        static ComboBox Combo(GroupBox g, string label, int row)
        {
            g.Controls.Add(new Label { Text = label, Location = new Point(12, 30 + row * 36), Size = new Size(110, 24) });
            var c = new ComboBox { Location = new Point(124, 27 + row * 36), Width = 380, DropDownStyle = ComboBoxStyle.DropDownList };
            g.Controls.Add(c);
            return c;
        }

        class EdgeItem
        {
            public DataRow Row;
            public string Tool { get { return Row["ToolNo"].ToString().Trim(); } }
            public string Profile { get { return Row["EdgeProfile"].ToString().Trim(); } }
            public override string ToString() { return Tool + " - " + Profile; }
        }

        void LoadEdges()
        {
            try
            {
                var ds = new DataSet();
                ds.ReadXml(Paths.Edges);
                edges = ds.Tables["Edges"];
                foreach (var c in new[] { cLeft, cRight, cTop, cBottom })
                {
                    c.Items.Clear();
                    foreach (DataRow r in edges.Rows) c.Items.Add(new EdgeItem { Row = r });
                }
            }
            catch (Exception ex) { edges = null; Debug.WriteLine(ex.Message); }
        }

        static string Col(DataRow r, string name)
        {
            return r.Table.Columns.Contains(name) && r[name] != DBNull.Value ? r[name].ToString().Trim() : "";
        }

        // Grain / cross-grain feeds are stored in in/min; the program wants mm/min (old app: x 25.4)
        static string Feed(string s) { double d; return Num.Try(s, out d) ? Num.F(d * 25.4) : s; }

        // Fill the feed boxes from the chosen edge: grain as stored, cross grain at HALF the stored value
        // (matches the lipping programs, e.g. 315 grain / 112.5 cross). Edit the boxes to slow a job down.
        void FillFeeds(EdgeItem it)
        {
            if (it == null) return;
            double g, c;
            if (Num.Try(Col(it.Row, "GrainFeed"), out g)) fGFeed.Text = Num.F(g);
            if (Num.Try(Col(it.Row, "CrossGrainFeed"), out c)) fCGFeed.Text = Num.F(c / 2);
        }

        void SendFour(Side side)
        {
            double H = V(fH), W = V(fW), T = V(fT);
            if (new[] { H, W, T }.Any(d => double.IsNaN(d) || d <= 0)) { MessageBox.Show(this, "Fill in the door height, width and thickness.", Text); return; }
            var sides = new[] { cLeft, cRight, cTop, cBottom };
            if (edges == null || sides.Any(c => c.SelectedItem == null)) { MessageBox.Show(this, "Pick an edge profile for all four sides." + (edges == null ? "\n\n(Edges.xml not found: " + Paths.Edges + ")" : ""), Text); return; }
            double gf = V(fGFeed), cf = V(fCGFeed);
            if (double.IsNaN(gf) || gf <= 0 || double.IsNaN(cf) || cf <= 0) { MessageBox.Show(this, "Fill in the grain and cross grain feeds (in/min).", Text); return; }
            if (cf > gf) { MessageBox.Show(this, "The cross grain feed is faster than the grain feed. Lower it before sending.", Text); return; }
            var fields = Fields(side, H); if (fields == null) return;
            if (!ReadyToSend(fields)) return;
            if (!ConfirmM100()) return;
            string field = fields[0];
            var lines = new List<string>
            {
                "H DX=" + Num.F(H) + " DY=" + Num.F(W) + " DZ=" + Num.F(T) + " -" + field + " T=" + HdrToken + " R=1 *IN /DEF BX=0.0625 BY=0.0625 V=" + HdrV,
                ";",
                "S /\"" + Path.Combine(Paths.Sub, "MATIC_V.PGM") + "\"",
                ";"
            };
            var names = new[] { "Left", "Right", "Top", "Bottom" };
            var what = new[] { "Left Rail", "Right Rail", "Top Stile", "Bottom Stile" };
            for (int i = 0; i < 4; i++)
            {
                var r = ((EdgeItem)sides[i].SelectedItem).Row;
                string n = names[i], w = what[i];
                lines.Add("PPAR " + n + "Tool=" + Col(r, "ToolNo") + "# ;" + w + " Tool Number");
                lines.Add("PPAR " + n + "RPM=" + Col(r, "RPM") + "# ;" + w + " Tool RPM");
                lines.Add("PPAR " + n + "GFeed=" + Num.F(gf * 25.4) + " ;" + w + " Grain Feed");
                lines.Add("PPAR " + n + "CGFeed=" + Num.F(cf * 25.4) + " ;" + w + " Cross Grain Feed");
                lines.Add("PPAR " + n + "Depth=" + Col(r, "Depth") + " ;" + w + " Depth");
                lines.Add("PPAR " + n + "HoodPos=" + Col(r, "HoodPos") + "# ;" + w + " Hood Pos");
                lines.Add("PPAR " + n + "SuppHoodPos=" + Col(r, "SuppHoodPos") + "# ;" + w + " Supp Hood Pos");
                lines.Add(";");
            }
            lines.Add("S /\"" + Path.Combine(Paths.Sub, "FourSideProfile.PGM") + "\"");
            lines.Add(";");
            lines.Add(".EFO");
            WriteAndLoad("SCMGlassDoor_FourSide", lines, fields);
        }

        // ------------------------------------------------------------------- common
        bool ReadyToSend(string[] fields)
        {
            if (link.Error != null && !link.Connected)
            {
                MessageBox.Show(this, "Can't talk to PanelMac: " + link.Error + "\n\nSupervisor.dll must be in the same folder as this program.", Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
            if (!link.Connected) { MessageBox.Show(this, "Not connected to PanelMac.\n\nStart PanelMac first, then try again.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); return false; }
            var busy = new List<string>();
            foreach (var f in fields)
            {
                if ((f == "AB" || f == "AD") && !link.LeftFree) busy.Add("left");
                if ((f == "DC" || f == "AD") && !link.RightFree) busy.Add("right");
            }
            if (busy.Count > 0)
            {
                MessageBox.Show(this, "The " + string.Join(" and ", busy.Distinct().ToArray()) + " side still has a program loaded or running.\n\nWait for it to finish, or use 'Clear loaded program'.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
            return true;
        }

        void WriteAndLoad(string baseName, List<string> lines, string[] fields)
        {
            try
            {
                string name = baseName; int n = 0;
                while (File.Exists(Path.Combine(Paths.Job, name + ".pgm"))) name = baseName + (++n);
                var xxl = Path.Combine(Paths.Job, name + ".xxl");
                File.WriteAllLines(xxl, lines.ToArray());
                if (!Convert(xxl)) return;
                // Same program on each side, like loading a lipping door on AB and DC
                foreach (var f in fields) link.Load(name, f);
                SaveSettings();
                RefreshStatus();
            }
            catch (Exception ex) { MessageBox.Show(this, "Could not send the program:\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error); }
        }

        // Winxiso "<file.xxl>" -s  ->  <file.pgm> next to it (same as the old app)
        bool Convert(string xxl, bool showErrors = true)
        {
            var wx = Paths.Winxiso;
            if (wx == null) { if (showErrors) MessageBox.Show(this, "Winxiso.exe not found (it is in Xilog Plus\\Bin).", Text, MessageBoxButtons.OK, MessageBoxIcon.Error); return false; }
            var psi = new ProcessStartInfo(wx, "\"" + xxl + "\" -s") { WorkingDirectory = Path.GetDirectoryName(wx), UseShellExecute = false, CreateNoWindow = true };
            using (var p = Process.Start(psi))
                if (!p.WaitForExit(60000)) { try { p.Kill(); } catch { } }
            var pgm = Path.ChangeExtension(xxl, ".pgm");
            if (File.Exists(pgm)) return true;
            if (showErrors) MessageBox.Show(this, "Winxiso did not create " + Path.GetFileName(pgm) + ".\nOpen " + Path.GetFileName(xxl) + " in the Xilog editor to see what's wrong.", Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }

        // GlassDoor.PGM must be in this machine's Job\SUB. If it isn't, convert the
        // GlassDoor.xxl that ships with this app into it (never overwrites an existing one,
        // because each machine keeps its own tool numbers in it).
        bool EnsureGlassDoorSub(bool showErrors)
        {
            try
            {
                var pgm = Path.Combine(Paths.Sub, "GlassDoor.pgm");
                if (File.Exists(pgm)) return true;
                var src = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "GlassDoor.xxl");
                if (!File.Exists(src)) { if (showErrors) MessageBox.Show(this, "GlassDoor.pgm is missing from " + Paths.Sub + " and GlassDoor.xxl is not next to this program.", Text); return false; }
                Directory.CreateDirectory(Paths.Sub);
                var dst = Path.Combine(Paths.Sub, "GlassDoor.xxl");
                File.Copy(src, dst, true);
                return Convert(dst, showErrors);
            }
            catch (Exception ex) { if (showErrors) MessageBox.Show(this, "Could not set up GlassDoor.pgm:\n" + ex.Message, Text); return false; }
        }

        // Like the old app: clear out the programs we wrote last time
        void CleanOldJobs()
        {
            try { foreach (var f in Directory.GetFiles(Paths.Job, "SCMGlassDoor*.*")) { try { File.Delete(f); } catch { } } } catch { }
        }

        void ClearSide(bool right)
        {
            string side = right ? "right" : "left";
            bool whole = !link.LeftFree && !link.RightFree && link.LeftCmd == link.RightCmd;
            bool free = right ? link.RightFree : link.LeftFree;
            if (free && !whole) { MessageBox.Show(this, "Nothing loaded on the " + side + " side.", Text); return; }
            string q = whole
                ? "A long door is loaded on the whole table (AD).\n\nClear it?"
                : "Clear the program on the " + side + " side?\n\nThe other side is not touched.";
            if (MessageBox.Show(this, q, Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            try { link.Cancel(right); }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, Text); }
            RefreshStatus();
        }

        void RefreshStatus()
        {
            bool ok = link.Connected;
            statusLight.BackColor = ok ? (link.Available ? Color.FromArgb(40, 170, 80) : Color.FromArgb(240, 170, 30)) : Color.Red;
            if (!ok) { statusText.Text = "NOT connected to PanelMac" + (link.Error != null ? "  (" + link.Error + ")" : ""); return; }
            bool whole = !link.LeftFree && link.LeftCmd == link.RightCmd;
            statusText.Text = "Connected   -   " + (whole ? "Whole table: program loaded"
                : "Left: " + (link.LeftFree ? "ready" : "program loaded") + "     Right: " + (link.RightFree ? "ready" : "program loaded"));
        }

        // ------------------------------------------------------- hidden admin tab / updater
        bool M100 { get { return rbM100 != null && rbM100.Checked; } }
        string HdrToken { get { return M100 ? "50397184" : "17891328"; } }
        string HdrV { get { return M100 ? "10" : "12"; } }

        // M100 mode is provisional - make the operator confirm before a send reaches the machine.
        bool ConfirmM100()
        {
            if (!M100) return true;
            return MessageBox.Show(this,
                "M100 mode is in testing.\n\nThe program uses the M100's field/table values taken from one sample program " +
                "(field ij, its table token, V=10) and is NOT verified. Dry-run and check it on the machine before cutting.\n\nSend anyway?",
                Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes;
        }

        void BuildAdmin()
        {
            adminTab = new TabPage("Admin") { BackColor = Color.White };

            var gUpd = new GroupBox { Text = "Software update", Location = new Point(16, 14), Size = new Size(400, 210) };
            gUpd.Controls.Add(new Label { Text = "Installed version:  v" + AppVersion, Location = new Point(16, 32), AutoSize = true, Font = new Font("Segoe UI", 10f) });
            gUpd.Controls.Add(new Label { Text = "Source:  github.com/" + Repo, Location = new Point(16, 58), AutoSize = true, ForeColor = Color.Gray, Font = new Font("Segoe UI", 9f) });
            btnCheckUpdate = new Button { Text = "Check for update", Location = new Point(16, 92), Size = new Size(200, 40), BackColor = Green, ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Font = new Font("Segoe UI", 10.5f, FontStyle.Bold) };
            btnCheckUpdate.FlatAppearance.BorderSize = 0;
            btnCheckUpdate.Click += (s, e) => CheckForUpdate();
            gUpd.Controls.Add(btnCheckUpdate);
            lUpdateStatus = new Label { Location = new Point(16, 142), Size = new Size(372, 56), ForeColor = Color.FromArgb(60, 60, 60), Font = new Font("Segoe UI", 9.5f) };
            gUpd.Controls.Add(lUpdateStatus);

            var gTest = new GroupBox { Text = "Testing - machine", Location = new Point(432, 14), Size = new Size(410, 210) };
            rbAccord = new RadioButton { Text = "Accord 20   (normal)", Location = new Point(16, 36), AutoSize = true, Checked = true };
            rbM100 = new RadioButton { Text = "M100   (manual pods - in testing)", Location = new Point(16, 70), AutoSize = true };
            var lMachineNote = new Label { Location = new Point(16, 110), Size = new Size(384, 90), ForeColor = Color.FromArgb(150, 70, 20), Font = new Font("Segoe UI", 9f) };
            EventHandler mc = (s, e) =>
            {
                store.Set("Machine", rbM100.Checked ? "M100" : "Accord20");
                lMachineNote.Text = rbM100.Checked
                    ? "M100 mode: programs use the M100's field (ij) and table values - provisional, verify on the machine before cutting. Left side only."
                    : "Accord 20 mode: normal operation (unchanged).";
                Recalc();
            };
            rbAccord.CheckedChanged += mc; rbM100.CheckedChanged += mc;
            gTest.Controls.AddRange(new Control[] { rbAccord, rbM100, lMachineNote });

            adminTab.Controls.Add(gUpd);
            adminTab.Controls.Add(gTest);
            // adminTab is added to the tab strip only when unlocked (double-click the version in the corner)
        }

        void ToggleAdmin()
        {
            if (tabs == null || adminTab == null) return;
            if (tabs.TabPages.Contains(adminTab)) tabs.TabPages.Remove(adminTab);
            else { tabs.TabPages.Add(adminTab); tabs.SelectedTab = adminTab; if (lUpdateStatus != null) lUpdateStatus.Text = ""; }
        }

        // Safety gate: never update while the app is talking to PanelMac or a program is loaded/running.
        bool UpdateAllowed(out string why)
        {
            why = null;
            if (link.Connected) { why = "Close PanelMac first.\nThe app is connected to the machine, and updates are blocked while connected."; return false; }
            if (!link.Available) { why = "A program is still loaded or running on the table.\nClear it, then try again."; return false; }
            return true;
        }

        void SetUpdateStatus(string s) { if (lUpdateStatus != null) { lUpdateStatus.Text = s; lUpdateStatus.Refresh(); } }

        void CheckForUpdate()
        {
            string why;
            if (!UpdateAllowed(out why)) { MessageBox.Show(this, why, "Update blocked", MessageBoxButtons.OK, MessageBoxIcon.Warning); SetUpdateStatus(why); return; }
            SetUpdateStatus("Checking github.com/" + Repo + " ...");
            string ver, url, err;
            if (!FetchManifest(out ver, out url, out err)) { SetUpdateStatus("Couldn't check for updates:\n" + err); return; }
            if (!IsNewer(ver, AppVersion)) { SetUpdateStatus("You're up to date  (v" + AppVersion + ")."); return; }
            if (MessageBox.Show(this, "A newer version is available.\n\nInstalled:  v" + AppVersion + "\nAvailable:  v" + ver + "\n\nThe app will close, update, and reopen. Continue?", "Update available", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) { SetUpdateStatus("Update canceled."); return; }
            if (!UpdateAllowed(out why)) { MessageBox.Show(this, why, "Update blocked", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            DownloadAndApply(ver, url);
        }

        static void UseTls12() { try { ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | (SecurityProtocolType)768 | SecurityProtocolType.Tls; } catch { } }

        // version.txt in the repo:  line 1 = version (e.g. 1.2.0), line 2 = download URL of the zip
        bool FetchManifest(out string version, out string url, out string error)
        {
            version = null; url = null; error = null;
            try
            {
                UseTls12();
                var req = (HttpWebRequest)WebRequest.Create(ManifestUrl + "?t=" + DateTime.UtcNow.Ticks);
                req.UserAgent = "SCM-Glass-Door-Updater";
                req.Timeout = 20000;
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var sr = new StreamReader(resp.GetResponseStream()))
                {
                    var lines = sr.ReadToEnd().Replace("\r", "").Split('\n').Where(l => l.Trim().Length > 0).ToArray();
                    if (lines.Length < 2) { error = "version.txt is missing or incomplete in the repo."; return false; }
                    version = lines[0].Trim();
                    url = lines[1].Trim();
                    return true;
                }
            }
            catch (Exception ex) { error = ex.Message; return false; }
        }

        // true if 'candidate' (a.b.c.d) is a newer version than 'current'
        static bool IsNewer(string candidate, string current)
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

        void DownloadAndApply(string ver, string url)
        {
            string appDir = AppDomain.CurrentDomain.BaseDirectory;
            string zip = Path.Combine(appDir, "_update.zip");
            string pending = Path.Combine(appDir, "_pending");
            try
            {
                SetUpdateStatus("Downloading v" + ver + " ...");
                UseTls12();
                using (var wc = new WebClient())
                {
                    wc.Headers.Add("User-Agent", "SCM-Glass-Door-Updater");
                    wc.DownloadFile(url, zip);
                }
                SetUpdateStatus("Unpacking ...");
                if (Directory.Exists(pending)) Directory.Delete(pending, true);
                ZipFile.ExtractToDirectory(zip, pending);
                try { File.Delete(zip); } catch { }
                string helper = Path.Combine(appDir, "Updater.exe");
                if (!File.Exists(helper)) { SetUpdateStatus("Updater.exe is missing next to the app - can't finish the swap."); return; }
                var psi = new ProcessStartInfo(helper,
                    "\"" + Process.GetCurrentProcess().Id + "\" \"" + pending + "\" \"" + appDir.TrimEnd('\\') + "\" \"" + Application.ExecutablePath + "\"")
                { UseShellExecute = false };
                Process.Start(psi);
                Application.Exit();   // close so the helper can swap the files, then it reopens the app
            }
            catch (Exception ex)
            {
                SetUpdateStatus("Update failed:\n" + ex.Message);
                try { if (Directory.Exists(pending)) Directory.Delete(pending, true); } catch { }
            }
        }

        // --------------------------------------------------------------- settings
        void LoadSettings()
        {
            Action<TextBox, string, string> L = (t, k, d) => t.Text = store.Get(k, d);
            L(tH, "DoorH", "50.6875"); L(tW, "DoorW", "25.375"); L(tT, "DoorT", "1.01");
            L(tRail0, "Rail0", "2.325"); L(tRail1, "Rail1", "2.325"); L(tStile0, "Stile0", "2.323"); L(tStile1, "Stile1", "2.323");
            L(tRabD, "RabbetD", "0.73"); L(tRabW, "RabbetW", "0.5"); L(tSlotD, "SlotD", "0.25");
            cSlot.Checked = store.Get("Slot", "0") == "1"; tSlotD.Enabled = cSlot.Checked;
            L(fH, "DoorH2", "30"); L(fW, "DoorW2", "15"); L(fT, "DoorT2", "0.75");
            Func<ComboBox, string, int> Pick = (c, k) =>
            {
                var want = store.Get(k, "");
                for (int i = 0; i < c.Items.Count; i++) if (c.Items[i].ToString() == want) { c.SelectedIndex = i; break; }
                return 0;
            };
            Pick(cLeft, "LeftEdge"); Pick(cRight, "RightEdge"); Pick(cTop, "TopEdge"); Pick(cBottom, "BottomEdge");
            bool m100 = store.Get("Machine", "Accord20") == "M100";
            if (rbM100 != null) { rbM100.Checked = m100; rbAccord.Checked = !m100; }
            Recalc();
        }

        void SaveSettings()
        {
            Action<string, TextBox> S = (k, t) => store.Set(k, t.Text.Trim());
            S("DoorH", tH); S("DoorW", tW); S("DoorT", tT); S("Rail0", tRail0); S("Rail1", tRail1); S("Stile0", tStile0); S("Stile1", tStile1);
            S("RabbetD", tRabD); S("RabbetW", tRabW); S("SlotD", tSlotD); store.Set("Slot", cSlot.Checked ? "1" : "0");
            S("DoorH2", fH); S("DoorW2", fW); S("DoorT2", fT);
            store.Set("LeftEdge", "" + cLeft.SelectedItem); store.Set("RightEdge", "" + cRight.SelectedItem);
            store.Set("TopEdge", "" + cTop.SelectedItem); store.Set("BottomEdge", "" + cBottom.SelectedItem);
            store.Set("Machine", rbM100 != null && rbM100.Checked ? "M100" : "Accord20");
            store.Save();
        }
    }

    static class Program
    {
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetProcessDPIAware();

        [STAThread]
        static void Main()
        {
            try { if (Environment.OSVersion.Version.Major >= 6) SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }
}
