// RightSnap: hold Ctrl, drag, release -> the area is on the clipboard.
// Ctrl+Shift+drag adds to the group, so one paste gives every picture.
// C# 5 only, so it builds with the compiler that ships with Windows (build.cmd).
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

static class Native
{
    public delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    public struct MSLLHOOKSTRUCT { public POINT pt; public uint mouseData, flags, time; public UIntPtr extra; }

    [StructLayout(LayoutKind.Sequential)]
    public struct MOUSEINPUT { public int dx, dy; public uint mouseData, flags, time; public UIntPtr extra; }

    [StructLayout(LayoutKind.Sequential)]
    public struct INPUT { public uint type; public MOUSEINPUT mi; }

    [DllImport("user32.dll", SetLastError = true)] public static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr module, uint thread);
    [DllImport("user32.dll")] public static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", SetLastError = true)] public static extern uint SendInput(uint count, INPUT[] inputs, int size);
    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr wnd, int id, uint mods, uint key);
    [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr value);
    [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] public static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr wnd);
    [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr wnd, IntPtr dc);
    [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int w, int h);
    [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] public static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, uint rop);
    [DllImport("gdi32.dll")] public static extern bool PatBlt(IntPtr dc, int x, int y, int w, int h, uint rop);
    [DllImport("gdi32.dll")] public static extern int SaveDC(IntPtr dc);
    [DllImport("gdi32.dll")] public static extern bool RestoreDC(IntPtr dc, int saved);
    [DllImport("gdi32.dll")] public static extern int ExcludeClipRect(IntPtr dc, int l, int t, int r, int b);
    // blend is a packed BLENDFUNCTION: opacity in bits 16-23
    [DllImport("msimg32.dll")] public static extern bool AlphaBlend(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, int sw, int sh, uint blend);
    [DllImport("dwmapi.dll")] public static extern int DwmFlush();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr GetModuleHandle(string name);
}

// Runs on its own thread so slow screen capture can never delay the mouse.
static class MouseHook
{
    const int Idle = 0, Pending = 1, Dragging = 2, Armed = 3, Swallow = 4;
    const int DragThreshold = 8;
    static readonly UIntPtr Ours = new UIntPtr(0x52534E50); // marks clicks we replay ourselves

    static volatile int state = Idle;
    public static volatile bool Paused;
    static Point start, latest;
    static bool moveQueued, fromCtrl, withShift, eatRightUp;
    static readonly object gate = new object();
    static Native.HookProc proc; // static: must not be garbage collected
    static App app;

    public static void Start(App target)
    {
        app = target;
        Thread t = new Thread(delegate()
        {
            proc = Callback;
            IntPtr hook = Native.SetWindowsHookEx(14, proc, Native.GetModuleHandle(null), 0);
            if (hook == IntPtr.Zero) { app.Post(app.HookFailed); return; }
            Application.Run();
        });
        t.IsBackground = true;
        t.Priority = ThreadPriority.Highest;
        t.Start();
    }

    // Hotkey / tray click: next left-drag selects.
    public static bool Arm()
    {
        if (state != Idle) return false;
        state = Armed;
        return true;
    }

    public static void Cancel()
    {
        if (state == Dragging) state = Swallow;
        else if (state == Armed) state = Idle;
    }

    // It was a Ctrl+click, not a drag: hand it to the app underneath.
    public static void ReplayCtrlClick(bool shift)
    {
        bool held = Down(0x11), pressShift = shift && !Down(0x10);
        if (!held) Native.keybd_event(0x11, 0, 0, Ours);
        if (pressShift) Native.keybd_event(0x10, 0, 0, Ours);
        Native.INPUT[] i = new Native.INPUT[2];
        i[0].mi.flags = 0x0002; i[0].mi.extra = Ours;
        i[1].mi.flags = 0x0004; i[1].mi.extra = Ours;
        Native.SendInput(2, i, Marshal.SizeOf(typeof(Native.INPUT)));
        if (pressShift) Native.keybd_event(0x10, 0, 2, Ours);
        if (!held) Native.keybd_event(0x11, 0, 2, Ours);
    }

    static bool Down(int key) { return (Native.GetAsyncKeyState(key) & 0x8000) != 0; }

    static IntPtr Callback(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0)
        {
            Native.MSLLHOOKSTRUCT m = (Native.MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(Native.MSLLHOOKSTRUCT));
            if (m.extra != Ours && Handle((int)wParam, new Point(m.pt.X, m.pt.Y))) return new IntPtr(1);
        }
        return Native.CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
    }

    // Only the newest position is ever drawn, so redraws cannot pile up behind the mouse.
    static void QueueMove(Point p)
    {
        lock (gate)
        {
            latest = p;
            if (moveQueued) return;
            moveQueued = true;
        }
        app.Post(delegate
        {
            Point a, b;
            lock (gate) { moveQueued = false; a = start; b = latest; }
            app.Select(a, b);
        });
    }

    // Returns true when the event must not reach other apps.
    static bool Handle(int msg, Point p)
    {
        Point from = start;
        bool ctrl = fromCtrl, shift = withShift;
        switch (msg)
        {
            case 0x0200: // move
                if (state == Pending && (Math.Abs(p.X - from.X) > DragThreshold || Math.Abs(p.Y - from.Y) > DragThreshold))
                {
                    state = Dragging;
                    app.Post(app.Begin);
                }
                if (state == Dragging) QueueMove(p);
                return false;

            case 0x0201: // left down
                if (state == Armed) { lock (gate) start = p; fromCtrl = withShift = false; state = Dragging; return true; }
                // Ctrl or Ctrl+Shift; Ctrl+Alt goes straight to the app.
                if (Paused || !Down(0x11) || Down(0x12)) { state = Idle; return false; }
                lock (gate) start = p;
                fromCtrl = true;
                withShift = Down(0x10);
                state = Pending;
                return true;

            case 0x0202: // left up
                if (state == Pending) { state = Idle; app.Post(delegate { ReplayCtrlClick(shift); }); return true; }
                if (state == Dragging) { state = Idle; app.Post(delegate { app.Finish(from, p, ctrl, shift); }); return true; }
                if (state == Swallow) { state = Idle; return true; }
                return false;

            case 0x0204: // right click cancels a selection
                if (state != Armed && state != Dragging) return false;
                Cancel();
                eatRightUp = true;
                app.Post(app.End);
                return true;

            case 0x0205:
                if (!eatRightUp) return false;
                eatRightUp = false;
                return true;
        }
        return false;
    }
}

// Never takes focus, so the app you were typing in is still ready for Ctrl+V.
class QuietForm : Form
{
    public QuietForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        DoubleBuffered = true;
    }
    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams
    {
        get { CreateParams c = base.CreateParams; c.ExStyle |= 0x08000000 | 0x80 | 0x8; return c; } // no-activate, tool window, topmost
    }
}

// Plain GDI copies between memory bitmaps: far faster than GDI+ DrawImage.
class Overlay : QuietForm
{
    const uint SrcCopy = 0x00CC0020, Black = 0x42, White = 0xFF0062;
    IntPtr shotDc, dimDc, shotBmp, dimBmp, shotOld, dimOld;
    Rectangle sel;

    public Overlay()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer, false);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.Opaque, true);
        Rectangle v = SystemInformation.VirtualScreen;
        IntPtr screen = Native.GetDC(IntPtr.Zero);
        try
        {
            shotDc = NewSurface(screen, v.Size, out shotBmp, out shotOld);
            dimDc = NewSurface(screen, v.Size, out dimBmp, out dimOld);
            if (!Native.BitBlt(shotDc, 0, 0, v.Width, v.Height, screen, v.X, v.Y, SrcCopy)) throw new InvalidOperationException();
            Native.PatBlt(dimDc, 0, 0, v.Width, v.Height, Black);
            Native.AlphaBlend(dimDc, 0, 0, v.Width, v.Height, shotDc, 0, 0, v.Width, v.Height, 165u << 16);
        }
        finally { Native.ReleaseDC(IntPtr.Zero, screen); }
        Bounds = v;
        Cursor = Cursors.Cross;
    }

    static IntPtr NewSurface(IntPtr screen, Size size, out IntPtr bmp, out IntPtr old)
    {
        IntPtr dc = Native.CreateCompatibleDC(screen);
        bmp = Native.CreateCompatibleBitmap(screen, size.Width, size.Height);
        old = Native.SelectObject(dc, bmp);
        return dc;
    }

    static Rectangle Outer(Rectangle r) { return r.IsEmpty ? r : Rectangle.Inflate(r, 1, 1); }

    // Repaints only what changed: the area gained or lost, plus the old and new outlines.
    public void SetSelection(Rectangle screen)
    {
        screen.Offset(-Left, -Top);
        if (screen.Width < 1 || screen.Height < 1) screen = Rectangle.Empty;
        if (screen == sel) return;
        using (Region changed = new Region(Outer(sel)))
        using (Region oldEdge = new Region(Outer(sel)))
        using (Region newEdge = new Region(Outer(screen)))
        {
            changed.Xor(Outer(screen));
            oldEdge.Exclude(sel);
            newEdge.Exclude(screen);
            changed.Union(oldEdge);
            changed.Union(newEdge);
            sel = screen;
            Invalidate(changed);
        }
        Update();
    }

    public Bitmap Crop(Rectangle screen)
    {
        screen.Offset(-Left, -Top);
        screen.Intersect(new Rectangle(Point.Empty, Size));
        Bitmap b = new Bitmap(screen.Width, screen.Height, PixelFormat.Format24bppRgb);
        using (Graphics g = Graphics.FromImage(b))
        {
            IntPtr dc = g.GetHdc();
            Native.BitBlt(dc, 0, 0, b.Width, b.Height, shotDc, screen.X, screen.Y, SrcCopy);
            g.ReleaseHdc(dc);
        }
        return b;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Rectangle c = e.ClipRectangle, o = Outer(sel);
        IntPtr dc = e.Graphics.GetHdc();
        int saved = Native.SaveDC(dc);
        if (!o.IsEmpty) Native.ExcludeClipRect(dc, o.Left, o.Top, o.Right, o.Bottom);
        Native.BitBlt(dc, c.X, c.Y, c.Width, c.Height, dimDc, c.X, c.Y, SrcCopy);
        Native.RestoreDC(dc, saved);
        if (!o.IsEmpty)
        {
            Rectangle s = Rectangle.Intersect(sel, c);
            Native.BitBlt(dc, s.X, s.Y, s.Width, s.Height, shotDc, s.X, s.Y, SrcCopy);
            Native.PatBlt(dc, o.Left, o.Top, o.Width, 1, White);
            Native.PatBlt(dc, o.Left, o.Bottom - 1, o.Width, 1, White);
            Native.PatBlt(dc, o.Left, o.Top, 1, o.Height, White);
            Native.PatBlt(dc, o.Right - 1, o.Top, 1, o.Height, White);
        }
        e.Graphics.ReleaseHdc(dc);
    }

    protected override void Dispose(bool disposing)
    {
        Free(ref shotDc, ref shotBmp, shotOld);
        Free(ref dimDc, ref dimBmp, dimOld);
        base.Dispose(disposing);
    }

    static void Free(ref IntPtr dc, ref IntPtr bmp, IntPtr old)
    {
        if (dc == IntPtr.Zero) return;
        Native.SelectObject(dc, old);
        Native.DeleteObject(bmp);
        Native.DeleteDC(dc);
        dc = bmp = IntPtr.Zero;
    }
}

class Toast : QuietForm
{
    readonly string text;
    readonly bool done;
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();

    public Toast(string message, Point near, int ms, bool success)
    {
        done = success;
        text = message;
        Font = new Font("Segoe UI Semibold", success ? 14f : 10f);
        BackColor = Color.FromArgb(28, 28, 28);
        Size t = TextRenderer.MeasureText(text, Font);
        Size = new Size(t.Width + 32 + (done ? 30 : 0), t.Height + 22);
        Rectangle area = Screen.FromPoint(near).WorkingArea;
        Location = new Point(Math.Max(area.Left, Math.Min(near.X + 14, area.Right - Width)),
                             Math.Max(area.Top, Math.Min(near.Y + 14, area.Bottom - Height)));
        timer.Interval = ms;
        timer.Tick += delegate { timer.Stop(); Close(); };
        timer.Start();
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        Rectangle area = ClientRectangle;
        if (done)
        {
            float y = Height / 2f;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (Pen p = new Pen(Color.FromArgb(74, 222, 128), 3.5f))
                e.Graphics.DrawLines(p, new PointF[] { new PointF(18, y), new PointF(25, y + 7), new PointF(39, y - 8) });
            area = new Rectangle(40, 0, Width - 48, Height);
        }
        TextRenderer.DrawText(e.Graphics, text, Font, area, Color.White,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing) timer.Dispose();
        base.Dispose(disposing);
    }
}

class App : Form
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const int HotkeySnap = 1;
    static Native.HookProc escProc; // static: must not be garbage collected
    IntPtr escHook;
    readonly NotifyIcon tray = new NotifyIcon();
    Overlay overlay;
    Toast toast;

    public App()
    {
        IntPtr force = Handle; // hidden window that receives hotkeys and hook messages

        bool hotkey = Native.RegisterHotKey(Handle, HotkeySnap, 0x4000 | 0x1 | 0x2, (uint)Keys.S);

        ContextMenuStrip menu = new ContextMenuStrip();
        ToolStripMenuItem pause = new ToolStripMenuItem("Pause");
        pause.CheckOnClick = true;
        pause.CheckedChanged += delegate { MouseHook.Paused = pause.Checked; };
        ToolStripMenuItem auto = new ToolStripMenuItem("Start with Windows");
        auto.CheckOnClick = true;
        auto.Checked = AutoStart;
        auto.CheckedChanged += delegate { AutoStart = auto.Checked; };
        ToolStripMenuItem snap = new ToolStripMenuItem("Take screenshot" + (hotkey ? "  (Ctrl+Alt+S)" : ""));
        snap.Click += delegate { SnapSoon(); };
        ToolStripMenuItem exit = new ToolStripMenuItem("Exit");
        exit.Click += delegate { tray.Visible = false; Application.Exit(); };
        menu.Items.AddRange(new ToolStripItem[] { snap, pause, auto, new ToolStripSeparator(), exit });

        tray.Icon = MakeIcon();
        tray.Text = "RightSnap: hold Ctrl and drag";
        tray.ContextMenuStrip = menu;
        tray.MouseClick += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) SnapSoon(); };
        tray.Visible = true;

        DeleteOldGroups();
        MouseHook.Start(this);
    }

    protected override void SetVisibleCore(bool value) { base.SetVisibleCore(false); }

    public void Post(MethodInvoker action)
    {
        try { BeginInvoke(action); } catch (InvalidOperationException) { } // shutting down
    }

    public void HookFailed() { Say("RightSnap could not watch the mouse. Use Ctrl+Alt+S.", 5000); }

    static bool AutoStart
    {
        get { using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue("RightSnap") != null; }
        set
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
                if (value) k.SetValue("RightSnap", "\"" + Application.ExecutablePath + "\"");
                else k.DeleteValue("RightSnap", false);
        }
    }

    // Lets the tray menu finish closing so it is not in the picture.
    void SnapSoon()
    {
        System.Windows.Forms.Timer t = new System.Windows.Forms.Timer();
        t.Interval = 250;
        t.Tick += delegate { t.Dispose(); ArmSnap(); };
        t.Start();
    }

    void ArmSnap() { if (overlay == null && MouseHook.Arm()) Begin(); }

    public void Begin()
    {
        if (toast != null) { toast.Close(); toast = null; Native.DwmFlush(); } // keep the label out of the next picture
        End();
        try
        {
            overlay = new Overlay();
            overlay.Show();
            overlay.Update();
            // A hook, not a hotkey: Esc must also work while Ctrl is held (Ctrl+Esc opens Start).
            escProc = OnKey;
            escHook = Native.SetWindowsHookEx(13, escProc, Native.GetModuleHandle(null), 0);
        }
        catch (Exception)
        {
            MouseHook.Cancel();
            End();
            Say("Could not capture the screen", 2500);
        }
    }

    IntPtr OnKey(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0 && ((int)wParam == 0x100 || (int)wParam == 0x104) && Marshal.ReadInt32(lParam) == (int)Keys.Escape)
        {
            MouseHook.Cancel();
            Post(End);
            return new IntPtr(1);
        }
        return Native.CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
    }

    public void End()
    {
        if (escHook != IntPtr.Zero) { Native.UnhookWindowsHookEx(escHook); escHook = IntPtr.Zero; }
        if (overlay != null) { overlay.Close(); overlay.Dispose(); overlay = null; }
    }

    static readonly TimeSpan GroupLife = TimeSpan.FromMinutes(10);
    static readonly string Folder = Path.Combine(Path.GetTempPath(), "RightSnap");
    readonly List<byte[]> group = new List<byte[]>();
    DateTime lastShot;

    // The clipboard holds only one picture, so a group goes on it as files.
    // Terminals take text, not files, so the paths are there as text too.
    void AddFiles(DataObject d)
    {
        string dir = Path.Combine(Folder, DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
        Directory.CreateDirectory(dir);
        StringCollection files = new StringCollection();
        List<string> text = new List<string>();
        for (int i = 0; i < group.Count; i++)
        {
            string f = Path.Combine(dir, "screenshot-" + (i + 1) + ".png");
            File.WriteAllBytes(f, group[i]);
            files.Add(f);
            text.Add(f.Contains(" ") ? "\"" + f + "\"" : f);
        }
        d.SetFileDropList(files);
        d.SetText(string.Join(" ", text.ToArray()), TextDataFormat.UnicodeText);
    }

    static void DeleteOldGroups()
    {
        try
        {
            if (!Directory.Exists(Folder)) return;
            foreach (string dir in Directory.GetDirectories(Folder))
                if (Directory.GetCreationTimeUtc(dir) < DateTime.UtcNow.AddDays(-1)) Directory.Delete(dir, true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    static Rectangle Area(Point a, Point b)
    {
        return Rectangle.FromLTRB(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));
    }

    public void Select(Point a, Point b) { if (overlay != null) overlay.SetSelection(Area(a, b)); }

    public void Finish(Point a, Point b, bool ctrlClick, bool shift)
    {
        if (overlay == null) return;
        Rectangle r = Area(a, b);
        if (r.Width < 12 && r.Height < 12) // a wobbly click, not a drag
        {
            End();
            if (ctrlClick) MouseHook.ReplayCtrlClick(shift);
            return;
        }
        if (r.Width < 3 || r.Height < 3) { End(); return; }
        try
        {
            using (Bitmap shot = overlay.Crop(r))
            using (MemoryStream png = new MemoryStream())
            {
                End();
                shot.Save(png, ImageFormat.Png);
                if (!shift || DateTime.UtcNow - lastShot > GroupLife) group.Clear();
                group.Add(png.ToArray());
                lastShot = DateTime.UtcNow;
                DataObject d = new DataObject();
                if (group.Count == 1)
                {
                    d.SetData(DataFormats.Bitmap, true, shot);
                    d.SetData("PNG", false, png);
                }
                else AddFiles(d);
                Clipboard.SetDataObject(d, true, 10, 50);
            }
            Say(group.Count == 1 ? "Copied" : group.Count + " copied", 1500, true);
        }
        catch (Exception)
        {
            End();
            Say("Copy failed, try again", 2500);
        }
    }

    void Say(string message, int ms) { Say(message, ms, false); }

    void Say(string message, int ms, bool success)
    {
        if (toast != null) toast.Close();
        toast = new Toast(message, Cursor.Position, ms, success);
        toast.Show();
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0312)
        {
            if ((int)m.WParam == HotkeySnap) ArmSnap();
        }
        base.WndProc(ref m);
    }

    static Icon MakeIcon()
    {
        using (Bitmap b = new Bitmap(32, 32))
        {
            using (Graphics g = Graphics.FromImage(b))
            using (Brush back = new SolidBrush(Color.FromArgb(28, 28, 28)))
            using (Pen p = new Pen(Color.White, 3))
            {
                g.FillRectangle(back, 0, 0, 32, 32);
                p.DashStyle = DashStyle.Dash;
                g.DrawRectangle(p, 7, 7, 18, 18);
            }
            IntPtr h = b.GetHicon();
            using (Icon i = Icon.FromHandle(h)) { Icon copy = (Icon)i.Clone(); return copy; }
        }
    }
}

static class Program
{
    [STAThread]
    static void Main()
    {
        bool first;
        using (Mutex one = new Mutex(true, "RightSnap.SingleInstance", out first))
        {
            if (!first) return;
            try { Native.SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch (EntryPointNotFoundException) { }
            Application.EnableVisualStyles();
            App app = new App();
            Application.Run();
            GC.KeepAlive(app);
        }
    }
}
