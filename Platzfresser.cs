// Platzfresser – findet heraus, was deine Festplatte vollmacht.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.VisualBasic.FileIO;

static class Program
{
    [STAThread]
    static void Main()
    {
        UI.Init();
        Application.Run(new Explorer());
    }
}

class DirNode
{
    public string Name, Path;
    public long Size, FilesSize;
    public int Files, AllFiles;
    public bool Denied;
    public DirNode Parent;
    public readonly List<DirNode> Kids = new List<DirNode>();
}

class Row
{
    public string Name, Path;
    public long Size;
    public bool Dir, Denied;
    public DirNode Node;
    public int Files;
}

class Scanner
{
    public volatile int Files, Dirs;
    public volatile string Current = "";
    public volatile bool Cancel;
    public readonly List<Row> Biggest = new List<Row>();
    long biggestMin;

    public DirNode Scan(string path)
    {
        DirNode root = new DirNode { Name = path, Path = path };
        Walk(root);
        Total(root);
        Biggest.Sort((a, b) => b.Size.CompareTo(a.Size));
        return root;
    }

    void Walk(DirNode n)
    {
        if (Cancel) return;
        Dirs++;
        Current = n.Path;
        IEnumerable<FileSystemInfo> entries;
        try { entries = new DirectoryInfo(n.Path).EnumerateFileSystemInfos(); }
        catch { n.Denied = true; return; }
        try
        {
            foreach (FileSystemInfo fi in entries)
            {
                if (Cancel) return;
                // Verknüpfte Ordner (Junctions) überspringen, sonst wird doppelt gezählt.
                if ((fi.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                if ((fi.Attributes & FileAttributes.Directory) != 0)
                {
                    DirNode k = new DirNode { Name = fi.Name, Path = fi.FullName, Parent = n };
                    n.Kids.Add(k);
                    Walk(k);
                }
                else
                {
                    long len = ((FileInfo)fi).Length;
                    n.FilesSize += len; n.Files++; Files++;
                    Offer(fi.FullName, fi.Name, len);
                }
            }
        }
        catch { n.Denied = true; }
    }

    void Offer(string path, string name, long len)
    {
        if (Biggest.Count >= 200 && len <= biggestMin) return;
        Biggest.Add(new Row { Name = name, Path = path, Size = len });
        if (Biggest.Count > 400)
        {
            Biggest.Sort((a, b) => b.Size.CompareTo(a.Size));
            Biggest.RemoveRange(200, Biggest.Count - 200);
            biggestMin = Biggest[Biggest.Count - 1].Size;
        }
    }

    static void Total(DirNode n)
    {
        n.Size = n.FilesSize; n.AllFiles = n.Files;
        foreach (DirNode k in n.Kids) { Total(k); n.Size += k.Size; n.AllFiles += k.AllFiles; }
    }
}

class Explorer : Form
{
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr h, string app, string id);

    readonly List<Btn> drives = new List<Btn>();
    readonly Btn folder = new Btn("Ordner wählen"), back = new Btn("Zurück"), stop = new Btn("Abbrechen");
    readonly Btn tabDirs = new Btn("Ordner"), tabFiles = new Btn("Größte Dateien");
    readonly ListBox list = new ListBox();
    readonly System.Windows.Forms.Timer progress = new System.Windows.Forms.Timer { Interval = 120 };
    readonly List<Row> rows = new List<Row>();
    Scanner scanner;
    DirNode root, current;
    bool showFiles, scanning;
    long maxRow;
    string error;

    public Explorer()
    {
        Text = "Platzfresser";
        Icon = UI.AppIcon();
        BackColor = UI.Bg;
        ClientSize = new Size(UI.P(780), UI.P(680));
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        DoubleBuffered = true;
        KeyPreview = true;

        int x = UI.P(22);
        foreach (DriveInfo d in DriveInfo.GetDrives())
        {
            try
            {
                if (!d.IsReady || (d.DriveType != DriveType.Fixed && d.DriveType != DriveType.Removable)) continue;
                string root = d.RootDirectory.FullName;
                Btn b = new Btn(root.TrimEnd('\\') + "   " + Fmt(d.AvailableFreeSpace) + " frei") { Font = UI.F(9.5f, true) };
                using (Graphics g = CreateGraphics()) b.Size = new Size((int)g.MeasureString(b.Text, b.Font).Width + UI.P(30), UI.P(38));
                b.Location = new Point(x, UI.P(84));
                b.Click += delegate { StartScan(root); };
                x += b.Width + UI.P(8);
                drives.Add(b); Controls.Add(b);
                if (drives.Count >= 5) break;
            }
            catch { }
        }
        folder.Size = new Size(UI.P(150), UI.P(38));
        folder.Font = UI.F(9.5f, true);
        folder.Location = new Point(Math.Min(x, UI.P(608)), UI.P(84));
        folder.Click += delegate
        {
            using (FolderBrowserDialog d = new FolderBrowserDialog { Description = "Welchen Ordner soll ich durchsuchen?" })
                if (d.ShowDialog(this) == DialogResult.OK) StartScan(d.SelectedPath);
        };
        Controls.Add(folder);

        back.Size = new Size(UI.P(100), UI.P(36));
        back.Font = UI.F(9.5f, true);
        back.Location = new Point(UI.P(22), UI.P(150));
        back.Click += delegate { GoUp(); };
        tabDirs.Size = tabFiles.Size = new Size(UI.P(140), UI.P(36));
        tabDirs.Font = tabFiles.Font = UI.F(9.5f, true);
        tabDirs.Location = new Point(UI.P(470), UI.P(150));
        tabFiles.Location = new Point(UI.P(618), UI.P(150));
        tabDirs.Click += delegate { showFiles = false; Fill(); };
        tabFiles.Click += delegate { showFiles = true; Fill(); };
        stop.Size = new Size(UI.P(160), UI.P(44));
        stop.Location = new Point(ClientSize.Width / 2 - UI.P(80), UI.P(420));
        stop.Click += delegate { if (scanner != null) scanner.Cancel = true; };
        Controls.AddRange(new Control[] { back, tabDirs, tabFiles, stop });

        list.Location = new Point(UI.P(22), UI.P(240));
        list.Size = new Size(UI.P(736), UI.P(418));
        list.BorderStyle = BorderStyle.None;
        list.BackColor = UI.Card;
        list.DrawMode = DrawMode.OwnerDrawFixed;
        list.ItemHeight = UI.P(42);
        list.IntegralHeight = false;
        list.DrawItem += DrawRow;
        list.HandleCreated += delegate { SetWindowTheme(list.Handle, "DarkMode_Explorer", null); };
        list.DoubleClick += delegate { Open(list.SelectedIndex); };
        list.KeyDown += delegate(object s, KeyEventArgs e) { if (e.KeyCode == Keys.Enter) Open(list.SelectedIndex); };
        list.MouseUp += delegate(object s, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Right) return;
            int i = list.IndexFromPoint(e.Location);
            if (i < 0) return;
            list.SelectedIndex = i;
            RowMenu(rows[i]).Show(list, e.Location);
        };
        Controls.Add(list);
        progress.Tick += delegate { Invalidate(new Rectangle(0, UI.P(140), ClientSize.Width, UI.P(400))); };

        string arg = Environment.GetCommandLineArgs().Skip(1).FirstOrDefault(a => !a.StartsWith("--"));
        if (arg != null && Directory.Exists(arg)) Shown += delegate { StartScan(arg); };
        UpdateUi();
    }

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); UI.Dark(this); }

    protected override bool ProcessCmdKey(ref Message msg, Keys k)
    {
        if (k == Keys.Back) { GoUp(); return true; }
        if (k == Keys.Escape) { if (scanning) scanner.Cancel = true; else Close(); return true; }
        return base.ProcessCmdKey(ref msg, k);
    }

    public static string Fmt(long b)
    {
        if (b >= 1L << 40) return (b / (double)(1L << 40)).ToString("0.0") + " TB";
        if (b >= 1L << 30) return (b / (double)(1L << 30)).ToString("0.0") + " GB";
        if (b >= 1L << 20) return (b / (double)(1L << 20)).ToString("0.0") + " MB";
        if (b >= 1024) return (b / 1024) + " KB";
        return b + " B";
    }

    void StartScan(string path)
    {
        if (scanning) return;
        scanning = true; error = null;
        root = current = null; rows.Clear(); list.Items.Clear();
        scanner = new Scanner();
        Scanner sc = scanner;
        UpdateUi();
        progress.Start();
        Thread t = new Thread(() =>
        {
            DirNode r = null;
            try { r = sc.Scan(path); } catch (Exception ex) { error = ex.Message; }
            BeginInvoke((Action)(() =>
            {
                scanning = false; progress.Stop();
                root = current = r;
                showFiles = false;
                Fill();
            }));
        }) { IsBackground = true };
        t.Start();
    }

    void Fill()
    {
        rows.Clear();
        if (current != null)
        {
            if (showFiles) rows.AddRange(scanner.Biggest.Where(b => b.Path.StartsWith(current.Path, StringComparison.OrdinalIgnoreCase)).Take(100));
            else
            {
                foreach (DirNode k in current.Kids) rows.Add(new Row { Name = k.Name, Path = k.Path, Size = k.Size, Dir = true, Node = k, Denied = k.Denied, Files = k.AllFiles });
                try
                {
                    foreach (FileInfo f in new DirectoryInfo(current.Path).EnumerateFiles())
                        if ((f.Attributes & FileAttributes.ReparsePoint) == 0) rows.Add(new Row { Name = f.Name, Path = f.FullName, Size = f.Length });
                }
                catch { }
                rows.Sort((a, b) => b.Size.CompareTo(a.Size));
                if (rows.Count > 400) rows.RemoveRange(400, rows.Count - 400);
            }
        }
        maxRow = rows.Count > 0 ? Math.Max(1, rows.Max(r => r.Size)) : 1;
        list.BeginUpdate();
        list.Items.Clear();
        foreach (Row r in rows) list.Items.Add(r.Name);
        list.EndUpdate();
        UpdateUi();
    }

    void Open(int i)
    {
        if (i < 0 || i >= rows.Count) return;
        Row r = rows[i];
        if (r.Dir && r.Node != null) { current = r.Node; showFiles = false; Fill(); }
        else Reveal(r.Path);
    }

    void GoUp()
    {
        if (current != null && current.Parent != null) { current = current.Parent; Fill(); }
    }

    static void Reveal(string path) { try { Process.Start("explorer.exe", "/select,\"" + path + "\""); } catch { } }

    ContextMenuStrip RowMenu(Row r)
    {
        ContextMenuStrip m = new ContextMenuStrip { Font = UI.F(10, false), ShowImageMargin = false };
        if (r.Dir && r.Node != null) m.Items.Add("Öffnen", null, delegate { current = r.Node; showFiles = false; Fill(); });
        m.Items.Add("Im Explorer zeigen", null, delegate { Reveal(r.Path); });
        m.Items.Add("Pfad kopieren", null, delegate { try { Clipboard.SetText(r.Path); } catch { } });
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add("In den Papierkorb ...", null, delegate { Recycle(r); });
        return m;
    }

    void Recycle(Row r)
    {
        string what = r.Dir ? "den Ordner" : "die Datei";
        if (MessageBox.Show(this, "Soll " + what + " „" + r.Name + "“ (" + Fmt(r.Size) + ") in den Papierkorb?\n\n" + r.Path + "\n\nDu kannst sie dort jederzeit wiederherstellen.", "In den Papierkorb", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        try
        {
            if (r.Dir) FileSystem.DeleteDirectory(r.Path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
            else FileSystem.DeleteFile(r.Path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
        }
        catch (Exception ex) { MessageBox.Show(this, "Das ging nicht: " + ex.Message, "Platzfresser"); return; }
        // Größen nach oben hin anpassen
        DirNode owner = r.Node != null ? r.Node.Parent : Find(Path.GetDirectoryName(r.Path));
        for (DirNode n = owner; n != null; n = n.Parent) { n.Size -= r.Size; n.AllFiles -= r.Dir ? r.Files : 1; }
        if (owner != null) { if (r.Node != null) owner.Kids.Remove(r.Node); else { owner.FilesSize -= r.Size; owner.Files--; } }
        scanner.Biggest.RemoveAll(b => b.Path.StartsWith(r.Path, StringComparison.OrdinalIgnoreCase));
        Fill();
    }

    DirNode Find(string dir)
    {
        DirNode n = root;
        while (n != null && !string.Equals(n.Path.TrimEnd('\\'), dir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            n = n.Kids.FirstOrDefault(k => dir.StartsWith(k.Path + "\\", StringComparison.OrdinalIgnoreCase) || string.Equals(k.Path, dir, StringComparison.OrdinalIgnoreCase));
        return n;
    }

    void UpdateUi()
    {
        bool has = current != null && !scanning;
        list.Visible = has;
        back.Visible = tabDirs.Visible = tabFiles.Visible = has;
        back.Enabled = has && current.Parent != null && !showFiles;
        stop.Visible = scanning;
        foreach (Btn d in drives) d.Enabled = !scanning;
        folder.Enabled = !scanning;
        tabDirs.Accent = !showFiles ? Color.FromArgb(255, 112, 67) : Color.Empty;
        tabFiles.Accent = showFiles ? Color.FromArgb(255, 112, 67) : Color.Empty;
        Invalidate();
    }

    void DrawRow(object sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= rows.Count) return;
        Row r = rows[e.Index];
        Graphics g = e.Graphics; UI.Hq(g);
        float u = UI.S;
        Rectangle b = e.Bounds;
        bool sel = (e.State & DrawItemState.Selected) != 0;
        using (SolidBrush bg = new SolidBrush(sel ? UI.Card2 : UI.Card)) g.FillRectangle(bg, b);

        // Balken im Hintergrund
        long parent = current != null && !showFiles ? Math.Max(1, current.Size) : maxRow;
        float frac = (float)r.Size / parent;
        RectangleF bar = new RectangleF(b.X + 8 * u, b.Bottom - 8 * u, (b.Width - 16 * u) * Math.Min(1, (float)r.Size / maxRow), 3 * u);
        Color c = r.Dir ? Color.FromArgb(255, 160, 80) : Color.FromArgb(100, 170, 255);
        using (SolidBrush bb = new SolidBrush(Color.FromArgb(200, c))) g.FillRectangle(bb, bar);

        using (Font icon = new Font("Segoe MDL2 Assets", 13))
        using (SolidBrush ib = new SolidBrush(c))
            g.DrawString(r.Dir ? "\uF12B" : "\uE7C3", icon, ib, b.X + 12 * u, b.Y + 9 * u);
        using (StringFormat sf = new StringFormat { LineAlignment = StringAlignment.Center, Trimming = showFiles ? StringTrimming.EllipsisPath : StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
        {
            string name = showFiles ? r.Path : r.Name;
            using (Font f = UI.F(10, r.Dir)) using (SolidBrush tb = new SolidBrush(UI.Text))
                g.DrawString(name, f, tb, new RectangleF(b.X + 42 * u, b.Y, b.Width * 0.58f, b.Height - 4 * u), sf);
            string extra = r.Dir ? (r.Denied ? "kein Zugriff" : r.Files.ToString("N0") + " Dateien") : "";
            sf.Alignment = StringAlignment.Far;
            using (Font f = UI.F(9, false)) using (SolidBrush tb = new SolidBrush(UI.Dim))
                g.DrawString(extra, f, tb, new RectangleF(b.X, b.Y, b.Width - 190 * u, b.Height - 4 * u), sf);
            using (Font f = UI.F(10, true)) using (SolidBrush tb = new SolidBrush(UI.Text))
                g.DrawString(Fmt(r.Size), f, tb, new RectangleF(b.X, b.Y, b.Width - 74 * u, b.Height - 4 * u), sf);
            if (!showFiles)
                using (Font f = UI.F(9, false)) using (SolidBrush tb = new SolidBrush(UI.Dim))
                    g.DrawString((frac * 100).ToString(frac < 0.1f ? "0.0" : "0") + " %", f, tb, new RectangleF(b.X, b.Y, b.Width - 14 * u, b.Height - 4 * u), sf);
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; UI.Hq(g);
        float u = UI.S;
        int w = ClientSize.Width;
        using (LinearGradientBrush bg = new LinearGradientBrush(ClientRectangle, Color.FromArgb(40, 28, 24), UI.Bg, 90f)) g.FillRectangle(bg, ClientRectangle);
        using (Font f = UI.F(18, true)) using (SolidBrush b = new SolidBrush(UI.Text)) g.DrawString("Platzfresser", f, b, 20 * u, 16 * u);
        using (Font f = UI.F(9.5f, false)) using (SolidBrush b = new SolidBrush(UI.Dim)) g.DrawString("Wähl ein Laufwerk oder einen Ordner. Doppelklick geht tiefer rein, Rücktaste wieder raus.", f, b, 23 * u, 52 * u);

        if (scanning && scanner != null)
        {
            float cx = w / 2f, cy = 300 * u, t = Environment.TickCount / 1000f;
            for (int i = 0; i < 12; i++)
            {
                double a = i * Math.PI / 6 + t * 3;
                using (SolidBrush b = new SolidBrush(Color.FromArgb(40 + (int)(200 * ((i + (int)(t * 12)) % 12) / 12f), 255, 140, 80)))
                    g.FillEllipse(b, cx + (float)Math.Cos(a) * 30 * u - 5 * u, cy + (float)Math.Sin(a) * 30 * u - 5 * u, 10 * u, 10 * u);
            }
            using (Font f = UI.F(14, true)) UI.Centered(g, scanner.Files.ToString("N0") + " Dateien in " + scanner.Dirs.ToString("N0") + " Ordnern", f, UI.Text, new RectangleF(0, 350 * u, w, 30 * u));
            using (Font f = UI.F(9, false))
            using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisPath, FormatFlags = StringFormatFlags.NoWrap })
            using (SolidBrush b = new SolidBrush(UI.Dim))
                g.DrawString(scanner.Current, f, b, new RectangleF(40 * u, 384 * u, w - 80 * u, 20 * u), sf);
            return;
        }
        if (current == null)
        {
            string msg = error != null ? "Fehler: " + error : "Noch nichts durchsucht.";
            using (Font f = UI.F(12, false)) UI.Centered(g, msg, f, UI.Dim, new RectangleF(0, 300 * u, w, 40 * u));
            return;
        }
        // Kopfzeile mit Pfad und Größe
        using (Font f = UI.F(9.5f, false))
        using (StringFormat sf = new StringFormat { Trimming = StringTrimming.EllipsisPath, FormatFlags = StringFormatFlags.NoWrap })
        using (SolidBrush b = new SolidBrush(UI.Dim))
            g.DrawString(showFiles ? "Die 100 größten Dateien in " + current.Path : current.Path, f, b, new RectangleF(134 * u, 158 * u, 326 * u, 22 * u), sf);
        float sizeW;
        using (Font f = UI.F(20, true)) using (SolidBrush b = new SolidBrush(UI.Text)) { g.DrawString(Fmt(current.Size), f, b, 20 * u, 194 * u); sizeW = g.MeasureString(Fmt(current.Size), f).Width; }
        using (Font f = UI.F(9.5f, false)) using (SolidBrush b = new SolidBrush(UI.Dim))
            g.DrawString(current.AllFiles.ToString("N0") + " Dateien" + (scanner.Cancel ? "  (abgebrochen, nicht vollständig)" : ""), f, b, 26 * u + sizeW, 206 * u);
    }
}
