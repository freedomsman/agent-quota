using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace AgentQuota
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            bool first;
            using (var instance = new Mutex(true, @"Local\AgentQuota.Tray.Instance", out first))
            using (var showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\AgentQuota.Tray.Show"))
            {
                if (!first)
                {
                    showSignal.Set();
                    return;
                }
                WindowsDesktop.RegisterApplication(Application.ExecutablePath);
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                using (var tray = new QuotaTray(showSignal))
                    Application.Run(tray);
            }
        }
    }

    internal sealed class QuotaTray : ApplicationContext
    {
        private readonly QuotaBackend backend = new QuotaBackend();
        private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 1000 };
        private readonly Icon image = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        private readonly NotifyIcon icon;
        private readonly ContextMenuStrip menu = new ContextMenuStrip();
        private readonly ToolStripMenuItem showItem, dashboardItem, refreshItem, languageItem, exitItem;
        private readonly QuotaFlyout flyout = new QuotaFlyout();
        private readonly EventWaitHandle showSignal;
        private QuotaSnapshot previous;
        private DateTime nextRead = DateTime.MinValue;
        private bool busy;
        private bool refreshQueued;
        private string languageQueued;
        private bool languageSaveFailed;
        private bool stopping;
        private string connectionError;

        public QuotaTray(EventWaitHandle showSignal)
        {
            this.showSignal = showSignal;
            showItem = new ToolStripMenuItem("", null, delegate { showSignal.Set(); });
            dashboardItem = new ToolStripMenuItem("", null, async delegate { await OpenDashboardAsync(); });
            refreshItem = new ToolStripMenuItem("", null, delegate { RequestRefresh(); });
            languageItem = new ToolStripMenuItem("", null, delegate { RequestLanguage(); });
            exitItem = new ToolStripMenuItem("", null, delegate { ExitThread(); });
            menu.Items.AddRange(new ToolStripItem[] { showItem, dashboardItem, refreshItem, languageItem });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(exitItem);
            ApplyLanguage();
            icon = new NotifyIcon { Icon = image, Text = "Agent Quota", ContextMenuStrip = menu, Visible = true };
            flyout.Icon = image;
            icon.MouseClick += delegate(object sender, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) ShowFlyout();
            };
            flyout.RefreshRequested += delegate { RequestRefresh(); };
            flyout.LanguageRequested += delegate { RequestLanguage(); };
            flyout.DashboardRequested += async delegate { await OpenDashboardAsync(); };
            var work = Screen.PrimaryScreen.WorkingArea;
            flyout.ShowNear(new Point(work.Right - 1, work.Bottom - 1));
            timer.Tick += async delegate
            {
                if (showSignal.WaitOne(0)) ShowFlyout();
                if (refreshQueued || languageQueued != null || DateTime.UtcNow >= nextRead) await PollAsync();
                else if (flyout.Visible) Render();
            };
            timer.Start();
        }

        private void ShowFlyout()
        {
            flyout.ShowNear(Cursor.Position);
            nextRead = DateTime.MinValue;
        }

        private void ApplyLanguage()
        {
            showItem.Text = TrayLanguage.Text("Show quota", "显示额度");
            dashboardItem.Text = TrayLanguage.Text("Open dashboard", "打开完整面板");
            refreshItem.Text = TrayLanguage.Text("Refresh quotas", "刷新额度");
            languageItem.Text = TrayLanguage.Text("切换到简体中文", "Switch to English");
            exitItem.Text = TrayLanguage.Text("Exit", "退出");
            flyout.ApplyLanguage();
        }

        private void RequestRefresh()
        {
            refreshQueued = true;
            if (!busy) Render();
        }

        private void RequestLanguage()
        {
            languageQueued = TrayLanguage.Alternate;
            if (!busy) Render();
        }

        private async Task PollAsync()
        {
            if (busy || stopping) return;
            busy = true;
            var language = languageQueued;
            languageQueued = null;
            var force = language == null && refreshQueued;
            if (force) refreshQueued = false;
            Render();
            try
            {
                previous = await backend.ReadAsync(force, language);
                if (TrayLanguage.Apply(previous.language)) ApplyLanguage();
                if (language != null) languageSaveFailed = false;
                connectionError = null;
                var delay = previous.providers.Any(item => item.busy) ? 1 : flyout.Visible ? 5 : 15;
                nextRead = DateTime.UtcNow.AddSeconds(delay);
            }
            catch (Exception error)
            {
                if (language != null) languageSaveFailed = true;
                else connectionError = error is System.IO.FileNotFoundException
                    ? TrayLanguage.Text("Install Node.js 22 or newer.", "请安装 Node.js 22 或更高版本。")
                    : TrayLanguage.Text("Local service unavailable.", "本地服务暂不可用，请重试。");
                nextRead = DateTime.UtcNow.AddSeconds(15);
            }
            finally
            {
                busy = false;
                if (!stopping) Render();
            }
        }

        private async Task OpenDashboardAsync()
        {
            if (backend.Address == null && !busy) await PollAsync();
            if (stopping) return;
            var url = backend.Address;
            if (url == null)
            {
                ShowFlyout();
                return;
            }
            try
            {
                Process.Start(new ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true });
            }
            catch (System.ComponentModel.Win32Exception)
            {
                flyout.SetStatus(TrayLanguage.Text("Could not open the browser.", "无法打开默认浏览器。"), true);
            }
        }

        private void Render()
        {
            var providers = previous == null ? new QuotaProvider[0] : previous.providers;
            var codex = providers.FirstOrDefault(item => item.id == "codex");
            var antigravity = providers.FirstOrDefault(item => item.id == "antigravity");
            var reading = busy || refreshQueued || languageQueued != null || providers.Any(item => item.busy);
            var stale = connectionError != null || providers.Any(item => item.error != null);
            flyout.UpdateReadings(codex, antigravity, reading, connectionError);
            var tooltip = TrayLanguage.Text("Agent Quota", "Agent 额度");
            if (providers.Length > 0)
                tooltip += "\nCodex " + flyout.Codex.Summary + "  ·  Antigravity " + flyout.Antigravity.Summary;
            if (stale) tooltip += "  *";
            if (tooltip.Length > 63) tooltip = tooltip.Substring(0, 63);
            if (icon.Text != tooltip) icon.Text = tooltip;
            if (connectionError != null) flyout.SetStatus(connectionError, true);
            else if (languageSaveFailed) flyout.SetStatus(TrayLanguage.Text("Could not save language.", "无法保存语言设置。"), true);
            else if (reading) flyout.SetStatus(TrayLanguage.Text("Refreshing quotas…", "正在刷新额度…"), false);
            else if (stale) flyout.SetStatus(TrayLanguage.Text("Some readings are out of date.", "部分读数未更新。"), true);
            else
            {
                var latest = providers.Select(item => QuotaText.Date(item.updatedAt)).Max();
                flyout.SetStatus(latest.HasValue
                    ? TrayLanguage.Text("Updated ", "更新于 ") + latest.Value.ToLocalTime().ToString("HH:mm")
                    : TrayLanguage.Text("Waiting for readings", "等待读取"), false);
            }
        }

        protected override void ExitThreadCore()
        {
            stopping = true;
            timer.Stop();
            icon.Visible = false;
            flyout.HideToTray();
            base.ExitThreadCore();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                stopping = true;
                timer.Dispose();
                icon.Dispose();
                menu.Dispose();
                flyout.Dispose();
                if (image != null) image.Dispose();
                backend.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    internal sealed class QuotaFlyout : Form
    {
        private const int WindowPositionChanged = 0x0047;
        private const int NonClientCalcSize = 0x0083;
        private const int NonClientHitTest = 0x0084;
        private const int NonClientPaint = 0x0085;
        private const int NonClientActivate = 0x0086;
        private const int ExitSizeMove = 0x0232;
        private const int Client = 1;
        private const int Caption = 2;
        private const int DwmCornerPreference = 33;
        private const int DwmBorderColor = 34;
        private const int DwmRoundCorners = 2;
        private readonly Label title, status;
        private readonly RoundedButton refresh, minimize, maximize, close, full, languageButton;
        private readonly ToolTip statusTip = new ToolTip();
        private Rectangle? savedBounds = WindowsDesktop.ReadBounds();
        private bool sizingClient;
        private bool nativeCorners;

        public readonly ProviderCard Codex;
        public readonly ProviderCard Antigravity;
        public event EventHandler RefreshRequested;
        public event EventHandler DashboardRequested;
        public event EventHandler LanguageRequested;

        public QuotaFlyout()
        {
            Text = "Agent Quota";
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(420, 438);
            MinimumSize = new Size(356, 360);
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = TrayTheme.Surface;
            ForeColor = TrayTheme.Light;
            Font = new Font("Microsoft YaHei UI", 9f);
            Padding = new Padding(15);
            DoubleBuffered = true;
            ResizeRedraw = true;
            KeyPreview = true;
            KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Escape) HideToTray();
            };
            FormClosing += delegate(object sender, FormClosingEventArgs e)
            {
                if (e.CloseReason != CloseReason.UserClosing) return;
                e.Cancel = true;
                HideToTray();
            };
            title = new CaptionLabel
            {
                Location = new Point(16, 13), Size = new Size(204, 34),
                Font = new Font("Microsoft YaHei UI", 15f, FontStyle.Bold),
                ForeColor = TrayTheme.Light, BackColor = Color.Transparent, TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true
            };
            refresh = new RoundedButton("", 209, 15, 76, 33);
            refresh.Click += delegate { if (RefreshRequested != null) RefreshRequested(this, EventArgs.Empty); };
            minimize = new RoundedButton("−", 291, 15, 33, 33)
                { Font = new Font("Segoe UI", 12f) };
            minimize.Click += delegate { WindowState = FormWindowState.Minimized; };
            maximize = new RoundedButton("□", 331, 15, 33, 33)
                { Font = new Font("Segoe UI Symbol", 11f) };
            maximize.Click += delegate
            {
                RememberBounds();
                WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized;
            };
            close = new RoundedButton("×", 371, 15, 33, 33)
                { Font = new Font("Segoe UI", 12f) };
            close.Click += delegate { HideToTray(); };
            Controls.AddRange(new Control[] { title, refresh, minimize, maximize, close });
            Codex = new ProviderCard("Codex", TrayTheme.Mint) { Location = new Point(15, 59) };
            Antigravity = new ProviderCard("Antigravity", TrayTheme.Iris) { Location = new Point(214, 59) };
            Controls.Add(Codex);
            Controls.Add(Antigravity);
            status = MakeLabel("", 16, 387, 235, 34, 8.5f, TrayTheme.Muted);
            Controls.Add(status);
            full = new RoundedButton("", 266, 387, 138, 34);
            full.Click += delegate { if (DashboardRequested != null) DashboardRequested(this, EventArgs.Empty); };
            languageButton = new RoundedButton("", 194, 387, 66, 34);
            languageButton.Click += delegate { if (LanguageRequested != null) LanguageRequested(this, EventArgs.Empty); };
            Controls.AddRange(new Control[] { languageButton, full });
            Resize += delegate { ArrangeWindow(); };
            ApplyLanguage();
            ArrangeWindow();
        }

        public void ApplyLanguage()
        {
            Text = title.Text = TrayLanguage.Text("Agent Quota", "Agent 额度");
            refresh.Text = TrayLanguage.Text("↻ Refresh", "↻ 刷新");
            refresh.AccessibleName = TrayLanguage.Text("Refresh quotas", "刷新额度");
            minimize.AccessibleName = TrayLanguage.Text("Minimize to taskbar", "最小化到任务栏");
            close.AccessibleName = TrayLanguage.Text("Close window to tray", "关闭窗口，保留托盘");
            full.Text = TrayLanguage.Text("Open dashboard ›", "打开完整面板 ›");
            full.AccessibleName = TrayLanguage.Text("Open dashboard", "打开完整面板");
            languageButton.Text = TrayLanguage.Text("中文", "English");
            languageButton.AccessibleName = TrayLanguage.Text("Switch to Simplified Chinese", "切换到英文");
            UpdateMaximizeButton();
        }

        public void HideToTray()
        {
            RememberBounds();
            Hide();
        }

        public void ShowNear(Point anchor)
        {
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            if (!Visible)
            {
                var normal = WindowState == FormWindowState.Normal;
                var opening = normal ? OpeningBounds(anchor) : Rectangle.Empty;
                if (normal)
                {
                    if (!IsHandleCreated) CreateHandle();
                    Bounds = opening;
                }
                Show();
                if (normal && Bounds != opening) Bounds = opening;
            }
            Activate();
        }

        private Rectangle OpeningBounds(Point anchor)
        {
            var saved = savedBounds.GetValueOrDefault();
            var savedDisplay = savedBounds.HasValue
                ? Screen.AllScreens.FirstOrDefault(screen => screen.WorkingArea.Contains(saved.Location))
                : null;
            var display = savedDisplay ?? Screen.FromPoint(anchor);
            var area = display.WorkingArea;
            var width = Math.Min(area.Width, Math.Max(MinimumSize.Width, saved.Width > 0 ? saved.Width : Px(420)));
            var height = Math.Min(area.Height, Math.Max(MinimumSize.Height, saved.Height > 0 ? saved.Height : Px(438)));
            if (savedDisplay != null)
            {
                var x = Math.Max(area.Left, Math.Min(saved.X, area.Right - width));
                var y = Math.Max(area.Top, Math.Min(saved.Y, area.Bottom - height));
                return new Rectangle(x, y, width, height);
            }
            var right = Math.Min(area.Right - 10, Math.Max(area.Left + width + 10, anchor.X + 8));
            var top = anchor.Y < area.Top ? area.Top + 10 : Math.Max(area.Top, area.Bottom - height - 10);
            return new Rectangle(Math.Max(area.Left, right - width), top, width, height);
        }

        private void RememberBounds()
        {
            if (!Visible) return;
            var normal = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            if (normal.Width <= 0 || normal.Height <= 0 || savedBounds == normal) return;
            savedBounds = normal;
            WindowsDesktop.SaveBounds(normal);
        }

        private int Px(int pixels) { return TrayTheme.Pixels(this, pixels); }

        private void ArrangeWindow()
        {
            if (WindowState == FormWindowState.Minimized || ClientSize.Width <= 0 || ClientSize.Height <= 0) return;
            var margin = Px(15);
            var width = ClientSize.Width;
            var height = ClientSize.Height;
            var narrow = width < Px(390);
            var button = Px(narrow ? 30 : 33);
            var gap = Px(narrow ? 5 : 7);
            var refreshWidth = Px(narrow ? 68 : 76);
            var right = width - Px(16);
            close.SetBounds(right - button, margin, button, button);
            maximize.SetBounds(close.Left - gap - button, margin, button, button);
            minimize.SetBounds(maximize.Left - gap - button, margin, button, button);
            refresh.SetBounds(minimize.Left - gap - refreshWidth, margin, refreshWidth, button);
            title.SetBounds(Px(16), Px(13), Math.Max(0, refresh.Left - Px(25)), Px(34));
            UpdateMaximizeButton();

            var span = Math.Min(width - 2 * margin, Px(840));
            var left = (width - span) / 2;
            var space = Px(9);
            var cardWidth = (span - space) / 2;
            var available = height - Px(124);
            var cardHeight = Math.Min(available, Px(650));
            var top = Px(59) + (available - cardHeight) / 2;
            Codex.SetBounds(left, top, cardWidth, cardHeight);
            Antigravity.SetBounds(Codex.Right + space, top, span - space - cardWidth, cardHeight);
            full.SetBounds(right - Px(138), height - Px(51), Px(138), Px(34));
            languageButton.SetBounds(full.Left - gap - Px(66), full.Top, Px(66), full.Height);
            status.SetBounds(Px(16), full.Top, Math.Max(0, languageButton.Left - Px(23)), full.Height);
        }

        private void UpdateMaximizeButton()
        {
            var maximized = WindowState == FormWindowState.Maximized;
            maximize.Text = maximized ? "❐" : "□";
            maximize.AccessibleName = maximized ? TrayLanguage.Text("Restore window", "还原窗口")
                : TrayLanguage.Text("Maximize window", "最大化窗口");
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var parameters = base.CreateParams;
                // Keep native move, size, minimize and maximize commands with a client-drawn frame.
                const int frame = 0x00040000; // WS_THICKFRAME
                parameters.Style |= 0x00080000 | 0x00020000 | 0x00010000;
                if (sizingClient) parameters.Style &= ~frame;
                else parameters.Style |= frame;
                return parameters;
            }
        }

        protected override void SetClientSizeCore(int width, int height)
        {
            var previous = sizingClient;
            sizingClient = true;
            try { base.SetClientSizeCore(width, height); }
            finally { sizingClient = previous; }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            var preference = DwmRoundCorners;
            nativeCorners = DwmSetWindowAttribute(Handle, DwmCornerPreference, ref preference, sizeof(int)) >= 0;
            if (nativeCorners)
            {
                var color = ColorTranslator.ToWin32(TrayTheme.FrameEdge);
                DwmSetWindowAttribute(Handle, DwmBorderColor, ref color, sizeof(int));
                // A thin frame extension keeps DWM decoration with a client-drawn title bar.
                var frame = new FrameMargins { Bottom = 1 };
                DwmExtendFrameIntoClientArea(Handle, ref frame);
            }
            UpdateWindowRegion();
            const uint frameChanged = 0x0020, noActivate = 0x0010, noZOrder = 0x0004, noMove = 0x0002, noSize = 0x0001;
            SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0, frameChanged | noActivate | noZOrder | noMove | noSize);
        }

        protected override void WndProc(ref Message message)
        {
            if (message.Msg == NonClientCalcSize)
            {
                if (message.LParam != IntPtr.Zero && IsZoomed(message.HWnd))
                    FitMaximizedClient(message.LParam);
                message.Result = IntPtr.Zero;
                return;
            }
            if (message.Msg == NonClientPaint && WindowState != FormWindowState.Minimized)
            {
                message.Result = IntPtr.Zero;
                return;
            }
            if (message.Msg == NonClientActivate && WindowState != FormWindowState.Minimized)
            {
                message.Result = new IntPtr(1);
                return;
            }
            // WinForms converts saved client bounds during restore. Our custom frame adds no inset.
            var previous = sizingClient;
            sizingClient |= message.Msg == WindowPositionChanged;
            try { base.WndProc(ref message); }
            finally { sizingClient = previous; }
            if (message.Msg == ExitSizeMove) RememberBounds();
            else if (message.Msg == NonClientHitTest && Codex != null)
            {
                var packed = message.LParam.ToInt64();
                var point = PointToClient(new Point(unchecked((short)packed), unchecked((short)(packed >> 16))));
                if (ClientRectangle.Contains(point)) message.Result = new IntPtr(HitArea(point));
            }
        }

        private int HitArea(Point point)
        {
            if (WindowState == FormWindowState.Normal)
            {
                var edge = Px(8);
                var corner = Px(23);
                var fromRight = ClientSize.Width - 1 - point.X;
                var fromBottom = ClientSize.Height - 1 - point.Y;
                var left = point.X < edge;
                var right = fromRight < edge;
                var top = point.Y < edge;
                var bottom = fromBottom < edge;
                if ((left && point.Y < corner) || (top && point.X < corner)) return 13;
                if ((right && point.Y < corner) || (top && fromRight < corner)) return 14;
                if ((left && fromBottom < corner) || (bottom && point.X < corner)) return 16;
                if ((right && fromBottom < corner) || (bottom && fromRight < corner)) return 17;
                if (left) return 10;
                if (right) return 11;
                if (top) return 12;
                if (bottom) return 15;
            }
            return point.Y >= 0 && point.Y < Px(53) && !(GetChildAtPoint(point) is Button) ? Caption : Client;
        }

        private static void FitMaximizedClient(IntPtr data)
        {
            var edges = (WindowEdges)Marshal.PtrToStructure(data, typeof(WindowEdges));
            var bounds = Rectangle.FromLTRB(edges.Left, edges.Top, edges.Right, edges.Bottom);
            var area = Rectangle.Intersect(bounds, Screen.FromRectangle(bounds).WorkingArea);
            if (area.IsEmpty) return;
            edges.Left = area.Left;
            edges.Top = area.Top;
            edges.Right = area.Right;
            edges.Bottom = area.Bottom;
            Marshal.StructureToPtr(edges, data, false);
        }

        [DllImport("user32.dll")]
        private static extern bool IsZoomed(IntPtr window);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

        [DllImport("dwmapi.dll")]
        private static extern int DwmExtendFrameIntoClientArea(IntPtr window, ref FrameMargins margins);

        [StructLayout(LayoutKind.Sequential)]
        private struct FrameMargins
        {
            public int Left, Right, Top, Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WindowEdges
        {
            public int Left, Top, Right, Bottom;
        }

        public void UpdateReadings(QuotaProvider codex, QuotaProvider antigravity, bool reading, string error)
        {
            Codex.UpdateSource(codex, reading, error != null);
            Antigravity.UpdateSource(antigravity, reading, error != null);
        }

        public void SetStatus(string text, bool warning)
        {
            if (status.Text != text) statusTip.SetToolTip(status, text);
            status.Text = text;
            status.ForeColor = warning ? TrayTheme.Warning : TrayTheme.Muted;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) statusTip.Dispose();
            base.Dispose(disposing);
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            UpdateWindowRegion();
        }

        private void UpdateWindowRegion()
        {
            if (!IsHandleCreated || WindowState == FormWindowState.Minimized || ClientSize.Width <= 0 || ClientSize.Height <= 0) return;
            if (nativeCorners || WindowState == FormWindowState.Maximized)
            {
                if (Region != null) Region = null;
            }
            else
            {
                using (var shape = TrayTheme.Rounded(ClientRectangle, Px(13)))
                    Region = new Region(shape);
            }
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            if (ClientSize.Width <= 0 || ClientSize.Height <= 0) return;
            var inset = Px(3);
            using (var surface = new LinearGradientBrush(ClientRectangle, TrayTheme.SurfaceHighlight, TrayTheme.Surface, 115))
            {
                if (WindowState == FormWindowState.Maximized || ClientSize.Width <= 2 * inset || ClientSize.Height <= 2 * inset)
                {
                    e.Graphics.FillRectangle(surface, ClientRectangle);
                    return;
                }

                using (var frame = new LinearGradientBrush(ClientRectangle, TrayTheme.FrameHighlight, TrayTheme.FrameShade, 115))
                    e.Graphics.FillRectangle(frame, ClientRectangle);
                var panel = Rectangle.Inflate(ClientRectangle, -inset, -inset);
                var smoothing = e.Graphics.SmoothingMode;
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (var shape = TrayTheme.Rounded(panel, Px(nativeCorners ? 7 : 11)))
                using (var seam = new Pen(TrayTheme.FrameSeam))
                {
                    e.Graphics.FillPath(surface, shape);
                    e.Graphics.DrawPath(seam, shape);
                }
                e.Graphics.SmoothingMode = smoothing;
            }
        }

        internal static Label MakeLabel(string text, int x, int y, int width, int height, float size, Color color, bool bold = false)
        {
            return new Label
            {
                Text = text, Location = new Point(x, y), Size = new Size(width, height), AutoEllipsis = true,
                ForeColor = color, BackColor = Color.Transparent, TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font("Microsoft YaHei UI", size, bold ? FontStyle.Bold : FontStyle.Regular)
            };
        }

        private sealed class CaptionLabel : Label
        {
            protected override void WndProc(ref Message message)
            {
                if (message.Msg == NonClientHitTest) message.Result = new IntPtr(-1); // HTTRANSPARENT
                else base.WndProc(ref message);
            }
        }
    }

    internal sealed class ProviderCard : RoundedPanel
    {
        private readonly string name;
        private readonly Color accent;
        private readonly RoundedButton selector;
        private readonly ContextMenuStrip groupMenu;
        private readonly Gauge gauge;
        private readonly Label heading, empty;
        private readonly MeterRow[] rows;
        private QuotaGroup[] groups = new QuotaGroup[0];
        private string selectedGroupId;

        public string Summary { get; private set; }

        public ProviderCard(string name, Color accent) : base(TrayTheme.Card, 17)
        {
            this.name = name;
            this.accent = accent;
            Summary = "—";
            Size = new Size(190, 314);
            heading = QuotaFlyout.MakeLabel(name, 26, 10, 155, 26, 11f, TrayTheme.Light, true);
            Controls.Add(heading);
            groupMenu = new ContextMenuStrip
            {
                ShowImageMargin = false,
                ForeColor = TrayTheme.Light,
                Renderer = new ToolStripProfessionalRenderer(new TrayMenuColors())
            };
            selector = new RoundedButton("", 10, 39, 170, 26, dropdown: true) { Visible = false };
            selector.Click += delegate
            {
                groupMenu.Show(selector, new Point(0, selector.Height + 3));
            };
            Controls.Add(selector);
            gauge = new Gauge(accent);
            Controls.Add(gauge);
            empty = QuotaFlyout.MakeLabel("", 14, 114, 162, 80, 9f, TrayTheme.Muted);
            empty.TextAlign = ContentAlignment.MiddleCenter;
            Controls.Add(empty);
            rows = new[] { new MeterRow(accent, 197), new MeterRow(accent, 249) };
            Controls.AddRange(rows);
            Resize += delegate { ArrangeCard(); };
            ArrangeCard();
        }

        private int Px(int pixels) { return TrayTheme.Pixels(this, pixels); }

        private void ArrangeCard()
        {
            if (Width <= Px(35) || Height <= Px(160)) return;
            var compact = Height < Px(285);
            var inset = Px(10);
            heading.SetBounds(Px(26), Px(compact ? 7 : 10), Width - Px(35), Px(compact ? 23 : 26));
            selector.SetBounds(inset, Px(compact ? 32 : 39), Width - 2 * inset, Px(compact ? 23 : 26));

            var rowHeight = Px(compact ? 39 : 46);
            var rowGap = Px(compact ? 5 : 6);
            var firstRow = Height - Px(compact ? 11 : 19) - 2 * rowHeight - rowGap;
            rows[0].SetBounds(inset, firstRow, Width - 2 * inset, rowHeight);
            rows[1].SetBounds(inset, firstRow + rowHeight + rowGap, Width - 2 * inset, rowHeight);

            var gaugeTop = Px(compact ? 60 : 72);
            var gaugeArea = firstRow - gaugeTop - Px(compact ? 7 : 15);
            var size = Math.Max(1, Math.Min(Px(240), Math.Min(Width - Px(25), gaugeArea)));
            gauge.SetBounds((Width - size) / 2, gaugeTop + (gaugeArea - size) / 2, size, size);
            empty.SetBounds(Px(14), gaugeTop, Width - Px(28), Math.Max(size, Px(58)));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var dot = new SolidBrush(accent))
                e.Graphics.FillEllipse(dot, Px(12), heading.Top + (heading.Height - Px(8)) / 2, Px(8), Px(8));
        }

        public void UpdateSource(QuotaProvider provider, bool reading, bool offline)
        {
            var next = provider == null || provider.groups == null ? new QuotaGroup[0] : provider.groups;
            var optionListChanged = !groups.Select(group => group.id + "\n" + group.name)
                .SequenceEqual(next.Select(group => group.id + "\n" + group.name));
            groups = next;
            if (optionListChanged) RebuildMenu();
            selector.Visible = groups.Length > 1;
            empty.Text = offline ? TrayLanguage.Text("Waiting for the local service", "等待本地服务连接")
                : reading ? TrayLanguage.Text("Reading quota…", "正在读取额度…")
                : provider != null && provider.error != null ? provider.error.message
                : TrayLanguage.Text("No quota reported", "暂无额度读数");
            RenderRows();
        }

        private QuotaGroup SelectedGroup()
        {
            return groups.FirstOrDefault(group => group.id == selectedGroupId) ?? groups.FirstOrDefault();
        }

        private void RebuildMenu()
        {
            foreach (var old in groupMenu.Items.Cast<ToolStripItem>().ToArray()) old.Dispose();
            groupMenu.Items.Clear();
            foreach (var group in groups)
            {
                var item = new ToolStripMenuItem(group.name) { Tag = group.id, ForeColor = TrayTheme.Light };
                item.Click += delegate(object sender, EventArgs args)
                {
                    selectedGroupId = (string)((ToolStripMenuItem)sender).Tag;
                    RenderRows();
                };
                groupMenu.Items.Add(item);
            }
        }

        private void RenderRows()
        {
            var group = SelectedGroup();
            if (group != null)
            {
                selector.Text = group.name;
                selector.AccessibleName = name + TrayLanguage.Text(" quota group, ", " 额度组，") + group.name;
            }
            var available = group == null || group.windows == null ? new QuotaWindow[0] : group.windows;
            var windows = available.OrderBy(window => window.weekly).Take(2).ToArray();
            empty.Visible = windows.Length == 0;
            gauge.Visible = windows.Length > 0;
            gauge.UpdateReadings(windows);
            for (var index = 0; index < rows.Length; index++)
            {
                rows[index].Visible = index < windows.Length;
                if (index < windows.Length) rows[index].UpdateReading(windows[index]);
            }
            var first = windows.FirstOrDefault(window => window.remainingPercent.HasValue && !window.disabled);
            Summary = first == null ? "—" : QuotaText.Value(first);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) groupMenu.Dispose();
            base.Dispose(disposing);
        }
    }

    internal sealed class MeterRow : RoundedPanel
    {
        private readonly Label period, value, reset;
        private readonly Color accent;

        public MeterRow(Color accent, int y) : base(TrayTheme.Well, 9)
        {
            this.accent = accent;
            Location = new Point(10, y);
            Size = new Size(170, 46);
            Visible = false;
            period = QuotaFlyout.MakeLabel("", 7, 4, 67, 19, 9f, TrayTheme.Light);
            value = QuotaFlyout.MakeLabel("", 75, 4, 87, 19, 10f, accent, true);
            value.TextAlign = ContentAlignment.MiddleRight;
            reset = QuotaFlyout.MakeLabel("", 6, 23, 156, 17, 8.25f, TrayTheme.Muted);
            reset.TextAlign = ContentAlignment.MiddleRight;
            Controls.AddRange(new Control[] { period, value, reset });
            Resize += delegate { ArrangeRow(); };
        }

        private void ArrangeRow()
        {
            var dpi = DeviceDpi / 96.0;
            var inset = (int)Math.Round(7 * dpi);
            var line = (int)Math.Round(19 * dpi);
            var inner = Math.Max(0, Width - 2 * inset);
            period.SetBounds(inset, 3, inner / 2, line);
            value.SetBounds(period.Right, period.Top, inner - period.Width, line);
            reset.SetBounds(inset, period.Bottom, inner, Math.Max(0, Height - period.Bottom - 3));
        }

        public void UpdateReading(QuotaWindow window)
        {
            period.Text = window.label;
            value.Text = QuotaText.Value(window);
            reset.Text = window.disabled ? "" : QuotaText.Countdown(window.resetAt);
            var color = window.remainingPercent.HasValue && window.remainingPercent.Value < 15
                && !window.disabled ? TrayTheme.Warning : accent;
            value.ForeColor = color;
        }
    }

    internal static class QuotaText
    {
        public static DateTimeOffset? Date(string text)
        {
            DateTimeOffset date;
            return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out date)
                ? (DateTimeOffset?)date : null;
        }

        public static string Value(QuotaWindow window)
        {
            if (window.disabled) return TrayLanguage.Text("Disabled", "已停用");
            if (window.remainingPercent.HasValue)
            {
                var value = window.remainingPercent.Value;
                return value > 0 && value < 0.1 ? "<0.1%" : value.ToString("0.#", CultureInfo.InvariantCulture) + "%";
            }
            return window.remainingAmount.HasValue ? window.remainingAmount.Value.ToString("0.#", CultureInfo.InvariantCulture) : "—";
        }

        public static string GaugeCaption(QuotaWindow window)
        {
            if (window == null) return TrayLanguage.Text("Quota left", "剩余额度");
            var label = window.label;
            var minutes = window.minutes.GetValueOrDefault();
            if (TrayLanguage.Current == "en" && minutes > 0)
            {
                if (minutes % 1440 == 0) label = (minutes / 1440) + "d";
                else if (minutes % 60 == 0) label = (minutes / 60) + "h";
            }
            return label + TrayLanguage.Text(" left", "剩余");
        }

        public static string Countdown(string resetAt)
        {
            var reset = Date(resetAt);
            if (!reset.HasValue) return TrayLanguage.Text("No reset time", "暂无重置时间");
            var left = reset.Value - DateTimeOffset.UtcNow;
            if (left <= TimeSpan.Zero) return TrayLanguage.Text("Reset time reached", "已到重置时间");
            if (left.Days > 0) return string.Format(TrayLanguage.Text("Resets in {0}d {1}h", "{0} 天 {1} 小时后重置"), left.Days, left.Hours);
            if (left.Hours > 0) return string.Format(TrayLanguage.Text("Resets in {0}h {1}m", "{0} 小时 {1} 分后重置"), left.Hours, left.Minutes);
            if (left.Minutes > 0) return string.Format(TrayLanguage.Text("Resets in {0}m", "{0} 分后重置"), left.Minutes);
            return string.Format(TrayLanguage.Text("Resets in {0}s", "{0} 秒后重置"), Math.Ceiling(left.TotalSeconds));
        }
    }
}
