using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

static class Program
{
    [DllImport("user32.dll")]
    static extern bool SetProcessDPIAware();

    [STAThread]
    static void Main(string[] args)
    {
        try { SetProcessDPIAware(); } catch { }
        bool created;
        Mutex mtx = new Mutex(true, "SnapFast_LiXiaoBai_SingleInstance", out created);
        if (!created) return;

        Config.Load();
        Config.ApplyAutoStart();
        Config.CleanTemp();

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        if (args.Length > 0 && (args[0] == "/settings" || args[0] == "-settings"))
        {
            Application.Run(new SettingsForm());
            GC.KeepAlive(mtx);
            return;
        }

        TrayApp app = new TrayApp();
        Application.Run(app);
        GC.KeepAlive(mtx);
    }
}

static class Config
{
    public static bool SaveToFolder = false;
    public static string SaveDir = @"D:\截图";
    public static int Scale = 1;
    public static bool AutoStart = true;

    public static string IniPath
    {
        get { return Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "config.ini"); }
    }

    public static string TempDir
    {
        get
        {
            string t = Path.Combine(Path.GetTempPath(), "SnapFast");
            try { if (!Directory.Exists(t)) Directory.CreateDirectory(t); } catch { }
            return t;
        }
    }

    public static string TargetDir
    {
        get
        {
            if (SaveToFolder)
            {
                try
                {
                    if (!Directory.Exists(SaveDir)) Directory.CreateDirectory(SaveDir);
                    return SaveDir;
                }
                catch { }
            }
            return TempDir;
        }
    }

    public static bool IsTemp { get { return !SaveToFolder; } }

    public static void Load()
    {
        try
        {
            if (!File.Exists(IniPath)) return;
            foreach (string raw in File.ReadAllLines(IniPath))
            {
                string line = raw.Trim();
                int i = line.IndexOf('=');
                if (i <= 0) continue;
                string k = line.Substring(0, i).Trim();
                string v = line.Substring(i + 1).Trim();
                if (k == "SaveToFolder") SaveToFolder = (v == "1");
                else if (k == "SaveDir" && v.Length > 0) SaveDir = v;
                else if (k == "Scale")
                {
                    int s;
                    if (int.TryParse(v, out s) && s >= 1 && s <= 3) Scale = s;
                }
                else if (k == "AutoStart") AutoStart = (v == "1");
            }
        }
        catch { }
    }

    public static void Save()
    {
        try
        {
            string[] lines = new string[]
            {
                "SaveToFolder=" + (SaveToFolder ? "1" : "0"),
                "SaveDir=" + SaveDir,
                "Scale=" + Scale,
                "AutoStart=" + (AutoStart ? "1" : "0")
            };
            File.WriteAllLines(IniPath, lines);
        }
        catch { }
    }

    public static void ApplyAutoStart()
    {
        try
        {
            RegistryKey rk = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true);
            if (rk == null) return;
            if (AutoStart) rk.SetValue("SnapFast", "\"" + Application.ExecutablePath + "\"");
            else rk.DeleteValue("SnapFast", false);
            rk.Close();
        }
        catch { }
    }

    // 启动时清掉上次遗留的临时截图
    public static void CleanTemp()
    {
        try
        {
            if (!Directory.Exists(TempDir)) return;
            foreach (string f in Directory.GetFiles(TempDir, "Snap_*.png"))
            {
                try { File.Delete(f); } catch { }
            }
        }
        catch { }
    }

    public static int CountSaved()
    {
        try
        {
            if (!Directory.Exists(SaveDir)) return 0;
            return Directory.GetFiles(SaveDir, "Snap_*.png").Length;
        }
        catch { return 0; }
    }
}

class TrayApp : Form
{
    private static NotifyIcon ni;
    private const int WM_HOTKEY = 0x0312;
    private const int HOTKEY_ID = 0xA001;

    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    public TrayApp()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Bounds = new Rectangle(-30000, -30000, 10, 10);
        WindowState = FormWindowState.Minimized;

        ni = new NotifyIcon();
        ni.Icon = SystemIcons.Application;
        ni.Text = "极速截图  F1";
        ni.Visible = true;

        RebuildMenu();
        ni.MouseClick += delegate(object s, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) Shot();
        };
    }

    private void RebuildMenu()
    {
        ContextMenuStrip cm = new ContextMenuStrip();

        ToolStripMenuItem mShot = new ToolStripMenuItem("截图  (F1)");
        mShot.Click += delegate { Shot(); };

        ToolStripMenuItem mSet = new ToolStripMenuItem("设置…");
        mSet.Click += delegate { OpenSettings(); };

        ToolStripMenuItem mOpen = new ToolStripMenuItem("打开截图文件夹");
        mOpen.Click += delegate
        {
            try
            {
                Directory.CreateDirectory(Config.SaveDir);
                System.Diagnostics.Process.Start("explorer.exe", "\"" + Config.SaveDir + "\"");
            }
            catch { }
        };

        ToolStripMenuItem mExit = new ToolStripMenuItem("退出");
        mExit.Click += delegate { ExitApp(); };

        cm.Items.Add(mShot);
        cm.Items.Add(mSet);
        cm.Items.Add(mOpen);
        cm.Items.Add(new ToolStripSeparator());
        cm.Items.Add(mExit);
        ni.ContextMenuStrip = cm;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (!RegisterHotKey(Handle, HOTKEY_ID, 0, 0x70))
        {
            if (ni != null)
            {
                ni.BalloonTipTitle = "F1 注册失败";
                ni.BalloonTipText = "F1 已被别的程序占用，点托盘图标也能截图。";
                ni.ShowBalloonTip(3000);
            }
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_HOTKEY && m.WParam.ToInt32() == HOTKEY_ID)
        {
            Shot();
            return;
        }
        base.WndProc(ref m);
    }

    private void OpenSettings()
    {
        using (SettingsForm f = new SettingsForm())
        {
            f.ShowDialog();
        }
        RebuildMenu();
    }

    private void ExitApp()
    {
        try { UnregisterHotKey(Handle, HOTKEY_ID); } catch { }
        Config.CleanTemp();
        ni.Visible = false;
        ni.Dispose();
        Application.Exit();
    }

    private void Shot()
    {
        CaptureForm cf = new CaptureForm();
        cf.Show();
        cf.Activate();
        cf.TopMost = true;
    }

    public static void Notify(string text)
    {
        if (ni == null) return;
        ni.BalloonTipTitle = "已截图";
        ni.BalloonTipText = text;
        ni.ShowBalloonTip(700);
    }
}

class CaptureForm : Form
{
    private Point p1 = Point.Empty;
    private Point p2 = Point.Empty;
    private bool dragging;
    private Rectangle vs;
    private Bitmap screen;
    private Bitmap dimmed;

    public CaptureForm()
    {
        vs = SystemInformation.VirtualScreen;

        screen = new Bitmap(vs.Width, vs.Height, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(screen))
        {
            g.CopyFromScreen(vs.X, vs.Y, 0, 0, new Size(vs.Width, vs.Height), CopyPixelOperation.SourceCopy);
        }
        dimmed = new Bitmap(vs.Width, vs.Height, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(dimmed))
        {
            g.DrawImage(screen, 0, 0);
            using (SolidBrush b = new SolidBrush(Color.FromArgb(115, 0, 0, 0)))
            {
                g.FillRectangle(b, 0, 0, dimmed.Width, dimmed.Height);
            }
        }

        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = vs;
        TopMost = true;
        ShowInTaskbar = false;
        BackColor = Color.Black;
        Cursor = Cursors.Cross;
        KeyPreview = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
    }

    private static Rectangle Norm(Point a, Point b)
    {
        int x = Math.Min(a.X, b.X);
        int y = Math.Min(a.Y, b.Y);
        return new Rectangle(x, y, Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Right) { Close(); return; }
        dragging = true;
        p1 = e.Location;
        p2 = e.Location;
        Invalidate();
        base.OnMouseDown(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (dragging)
        {
            p2 = e.Location;
            Invalidate();
        }
        base.OnMouseMove(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (!dragging) return;
        dragging = false;
        p2 = e.Location;
        Finish();
        base.OnMouseUp(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape) Close();
        base.OnKeyDown(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        e.Graphics.DrawImage(dimmed, 0, 0, Width, Height);

        Rectangle r = Norm(p1, p2);
        if (r.Width > 1 && r.Height > 1)
        {
            e.Graphics.DrawImage(screen, r, r, GraphicsUnit.Pixel);

            using (Pen pen = new Pen(Color.Red, 1.6f))
            {
                pen.DashStyle = DashStyle.Custom;
                pen.DashPattern = new float[] { 6f, 4f };
                e.Graphics.DrawRectangle(pen, r.X, r.Y, r.Width - 1, r.Height - 1);
            }

            using (SolidBrush b = new SolidBrush(Color.Red))
            {
                int s = 3;
                e.Graphics.FillRectangle(b, r.X - s / 2, r.Y - s / 2, s, s);
                e.Graphics.FillRectangle(b, r.Right - s / 2, r.Y - s / 2, s, s);
                e.Graphics.FillRectangle(b, r.X - s / 2, r.Bottom - s / 2, s, s);
                e.Graphics.FillRectangle(b, r.Right - s / 2, r.Bottom - s / 2, s, s);
            }

            string t = r.Width + " x " + r.Height;
            if (Config.Scale > 1) t += "  →  " + (r.Width * Config.Scale) + " x " + (r.Height * Config.Scale);
            using (Font f = new Font("Microsoft YaHei", 9f))
            {
                SizeF sz = e.Graphics.MeasureString(t, f);
                float tx = r.X + 4;
                float ty = r.Y - sz.Height - 8;
                if (ty < 0) ty = r.Y + 8;
                using (SolidBrush bg = new SolidBrush(Color.FromArgb(225, 200, 0, 0)))
                {
                    e.Graphics.FillRectangle(bg, tx - 4, ty - 2, sz.Width + 8, sz.Height + 3);
                }
                e.Graphics.DrawString(t, f, Brushes.White, tx, ty);
            }
        }
    }

    private void Finish()
    {
        Rectangle r = Norm(p1, p2);
        if (r.Width < 4 || r.Height < 4) { Close(); return; }
        try
        {
            Bitmap raw = screen.Clone(r, PixelFormat.Format32bppArgb);
            Bitmap outBmp = Upscale(raw, Config.Scale);

            string dir = Config.TargetDir;
            string file = Path.Combine(dir, "Snap_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".png");
            try { outBmp.Save(file, ImageFormat.Png); } catch { file = ""; }

            Clipboard.SetDataObject(BuildData(outBmp), true);

            PinForm.ShowPin(outBmp, file, new Point(vs.X + r.Right, vs.Y + r.Bottom), Config.IsTemp);

            if (!object.ReferenceEquals(outBmp, raw)) outBmp.Dispose();
            raw.Dispose();

            string msg = Config.IsTemp ? "按住小块图拖进剪映即可（不另外存档）" : "已存到 " + Config.SaveDir;
            TrayApp.Notify(msg);
        }
        catch (Exception ex)
        {
            MessageBox.Show("截图失败：" + ex.Message, "极速截图");
        }
        Close();
    }

    // 高清放大：高质量双三次插值，小图在大画面里少一些马赛克
    private static Bitmap Upscale(Bitmap src, int factor)
    {
        if (factor <= 1) return src;
        int w = src.Width * factor;
        int h = src.Height * factor;
        Bitmap dst = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(dst))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.CompositingQuality = CompositingQuality.HighQuality;
            g.SmoothingMode = SmoothingMode.HighQuality;
            g.DrawImage(src, new Rectangle(0, 0, w, h));
        }
        return dst;
    }

    private static DataObject BuildData(Bitmap bmp)
    {
        DataObject d = new DataObject();
        try
        {
            MemoryStream ms = new MemoryStream();
            bmp.Save(ms, ImageFormat.Png);
            ms.Position = 0;
            d.SetData("PNG", false, ms);
        }
        catch { }
        try { d.SetData(DataFormats.Bitmap, true, bmp); } catch { }
        try { d.SetImage(bmp); } catch { }
        return d;
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        if (screen != null) { screen.Dispose(); screen = null; }
        if (dimmed != null) { dimmed.Dispose(); dimmed = null; }
        base.OnFormClosed(e);
    }
}

class PinForm : Form
{
    private static PinForm current;
    private string filePath;
    private bool isTemp;
    private Bitmap thumb;
    private bool down;
    private Point downPt;
    private bool dndStarted;
    private ToolTip tip;

    public static void ShowPin(Bitmap src, string path, Point anchor, bool temp)
    {
        try
        {
            if (current != null)
            {
                try { current.Close(); } catch { }
                current = null;
            }

            int maxW = 260;
            int maxH = 170;
            int w = src.Width;
            int h = src.Height;
            if (w > maxW || h > maxH)
            {
                double k = Math.Min((double)maxW / w, (double)maxH / h);
                w = Math.Max(1, (int)(w * k));
                h = Math.Max(1, (int)(h * k));
            }

            Bitmap t = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(t))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(src, 0, 0, w, h);
            }

            PinForm p = new PinForm(t, path, anchor, temp);
            current = p;
            p.Show();
        }
        catch { }
    }

    private PinForm(Bitmap t, string path, Point anchor, bool temp)
    {
        thumb = t;
        filePath = path;
        isTemp = temp;

        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        BackColor = Color.FromArgb(38, 38, 38);
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
        Size = new Size(thumb.Width + 2, thumb.Height + 21);

        PictureBox pb = new PictureBox();
        pb.Image = thumb;
        pb.SizeMode = PictureBoxSizeMode.StretchImage;
        pb.BackColor = Color.Black;
        pb.Bounds = new Rectangle(1, 1, thumb.Width, thumb.Height);
        pb.Enabled = false;
        Controls.Add(pb);

        Rectangle wa = Screen.PrimaryScreen.WorkingArea;
        int x = anchor.X + 14;
        int y = anchor.Y + 14;
        if (x + Width > wa.Right) x = anchor.X - Width - 14;
        if (y + Height > wa.Bottom) y = anchor.Y - Height - 14;
        x = Math.Max(wa.Left + 4, Math.Min(x, wa.Right - Width - 4));
        y = Math.Max(wa.Top + 4, Math.Min(y, wa.Bottom - Height - 4));
        Location = new Point(x, y);

        tip = new ToolTip();
        tip.SetToolTip(this, "按住拖进剪映即可导入\n双击：打开所在文件夹\n右键：关闭");
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);

        Rectangle bar = new Rectangle(1, thumb.Height + 1, thumb.Width, 19);
        using (SolidBrush b = new SolidBrush(Color.FromArgb(38, 38, 38)))
        {
            e.Graphics.FillRectangle(b, bar);
        }
        using (Font f = new Font("Microsoft YaHei", 8f))
        using (SolidBrush w = new SolidBrush(Color.FromArgb(240, 240, 240)))
        {
            e.Graphics.DrawString("按住我拖进剪映 · 右键关闭", f, w, 5, thumb.Height + 3);
        }

        using (Pen p = new Pen(Color.FromArgb(0, 174, 255), 1))
        {
            e.Graphics.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Right)
        {
            Close();
            return;
        }
        if (e.Button == MouseButtons.Left)
        {
            down = true;
            dndStarted = false;
            downPt = e.Location;
        }
        base.OnMouseDown(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (down && !dndStarted)
        {
            if (Math.Abs(e.X - downPt.X) > 4 || Math.Abs(e.Y - downPt.Y) > 4)
            {
                dndStarted = true;
                down = false;
                if (!string.IsNullOrEmpty(filePath) && File.Exists(filePath))
                {
                    DataObject d = new DataObject();
                    d.SetData(DataFormats.FileDrop, true, new string[] { filePath });
                    DragDropEffects eff = DoDragDrop(d, DragDropEffects.Copy | DragDropEffects.Link);
                    if (eff != DragDropEffects.None)
                    {
                        Close();
                    }
                }
                else
                {
                    MessageBox.Show("这张图没存到磁盘，只能从剪贴板粘贴。", "极速截图");
                }
            }
        }
        base.OnMouseMove(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        down = false;
        base.OnMouseUp(e);
    }

    protected override void OnDoubleClick(EventArgs e)
    {
        try
        {
            if (!string.IsNullOrEmpty(filePath) && File.Exists(filePath))
                System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + filePath + "\"");
            else
                System.Diagnostics.Process.Start("explorer.exe", "\"" + Config.TempDir + "\"");
        }
        catch { }
        base.OnDoubleClick(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape) Close();
        base.OnKeyDown(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        if (thumb != null) { thumb.Dispose(); thumb = null; }
        if (tip != null) { tip.Dispose(); tip = null; }
        if (current == this) current = null;
        base.OnFormClosed(e);
    }
}

class SettingsForm : Form
{
    private CheckBox cbSave;
    private TextBox tbDir;
    private Button btnBrowse;
    private Button btnClear;
    private Label lbCount;
    private ComboBox cbScale;
    private CheckBox cbAuto;
    private Button btnOk;
    private Button btnCancel;

    public SettingsForm()
    {
        Text = "极速截图 · 设置";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(480, 348);
        Font = new Font("Microsoft YaHei", 9f);

        Label l1 = new Label();
        l1.Text = "截图保存";
        l1.Font = new Font("Microsoft YaHei", 10f, FontStyle.Bold);
        l1.Bounds = new Rectangle(20, 16, 200, 22);
        Controls.Add(l1);

        cbSave = new CheckBox();
        cbSave.Text = "保存到指定文件夹（不勾选就只临时存一份，不留档）";
        cbSave.Bounds = new Rectangle(20, 44, 440, 22);
        cbSave.Checked = Config.SaveToFolder;
        cbSave.CheckedChanged += delegate { UpdateEnable(); };
        Controls.Add(cbSave);

        tbDir = new TextBox();
        tbDir.Bounds = new Rectangle(20, 72, 320, 24);
        tbDir.Text = Config.SaveDir;
        Controls.Add(tbDir);

        btnBrowse = new Button();
        btnBrowse.Text = "选择文件夹";
        btnBrowse.Bounds = new Rectangle(350, 71, 110, 26);
        btnBrowse.Click += delegate
        {
            FolderBrowserDialog fb = new FolderBrowserDialog();
            fb.SelectedPath = tbDir.Text;
            if (fb.ShowDialog() == DialogResult.OK) tbDir.Text = fb.SelectedPath;
        };
        Controls.Add(btnBrowse);

        btnClear = new Button();
        btnClear.Text = "清空已存截图";
        btnClear.Bounds = new Rectangle(20, 104, 120, 26);
        btnClear.Click += delegate
        {
            string dir = tbDir.Text.Trim();
            if (dir.Length == 0) dir = @"D:\截图";
            int n = 0;
            try
            {
                if (Directory.Exists(dir)) n = Directory.GetFiles(dir, "Snap_*.png").Length;
            }
            catch { }
            if (n == 0)
            {
                MessageBox.Show("这个文件夹里没有截图文件。", "极速截图");
                return;
            }
            if (MessageBox.Show("要删掉 " + dir + " 里的 " + n + " 张截图吗？", "确认删除",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
            {
                int ok = 0;
                foreach (string f in Directory.GetFiles(dir, "Snap_*.png"))
                {
                    try { File.Delete(f); ok++; } catch { }
                }
                MessageBox.Show("已删除 " + ok + " 张。", "极速截图");
                UpdateEnable();
            }
        };
        Controls.Add(btnClear);

        lbCount = new Label();
        lbCount.Bounds = new Rectangle(150, 108, 310, 20);
        lbCount.ForeColor = Color.DimGray;
        Controls.Add(lbCount);

        Label l2 = new Label();
        l2.Text = "画质";
        l2.Font = new Font("Microsoft YaHei", 10f, FontStyle.Bold);
        l2.Bounds = new Rectangle(20, 150, 200, 22);
        Controls.Add(l2);

        cbScale = new ComboBox();
        cbScale.DropDownStyle = ComboBoxStyle.DropDownList;
        cbScale.Bounds = new Rectangle(20, 176, 140, 24);
        cbScale.Items.Add("1x 原始像素");
        cbScale.Items.Add("2x 高清放大");
        cbScale.Items.Add("3x 超清放大");
        cbScale.SelectedIndex = Math.Max(0, Math.Min(2, Config.Scale - 1));
        Controls.Add(cbScale);

        Label lbHint = new Label();
        lbHint.Bounds = new Rectangle(176, 170, 290, 60);
        lbHint.ForeColor = Color.DimGray;
        lbHint.Text = "屏幕只有 1920×1080 个像素点。2x/3x 是插值放大，边缘更顺，但不会凭空多出细节。";
        Controls.Add(lbHint);

        cbAuto = new CheckBox();
        cbAuto.Text = "开机自动启动";
        cbAuto.Bounds = new Rectangle(20, 240, 200, 22);
        cbAuto.Checked = Config.AutoStart;
        Controls.Add(cbAuto);

        btnOk = new Button();
        btnOk.Text = "保存";
        btnOk.Bounds = new Rectangle(296, 296, 80, 30);
        btnOk.Click += delegate { Apply(); };
        Controls.Add(btnOk);

        btnCancel = new Button();
        btnCancel.Text = "取消";
        btnCancel.Bounds = new Rectangle(386, 296, 80, 30);
        btnCancel.Click += delegate { Close(); };
        Controls.Add(btnCancel);

        UpdateEnable();
    }

    private void UpdateEnable()
    {
        bool on = cbSave.Checked;
        tbDir.Enabled = on;
        btnBrowse.Enabled = on;
        btnClear.Enabled = on;

        string dir = tbDir.Text.Trim();
        if (dir.Length == 0) dir = @"D:\截图";
        int n = 0;
        try
        {
            if (Directory.Exists(dir)) n = Directory.GetFiles(dir, "Snap_*.png").Length;
        }
        catch { }
        lbCount.Text = "该文件夹现有 " + n + " 张";
    }

    private void Apply()
    {
        Config.SaveToFolder = cbSave.Checked;
        string d = tbDir.Text.Trim();
        if (d.Length == 0) d = @"D:\截图";
        Config.SaveDir = d;
        Config.Scale = cbScale.SelectedIndex + 1;
        Config.AutoStart = cbAuto.Checked;
        Config.Save();
        Config.ApplyAutoStart();
        Close();
    }
}
