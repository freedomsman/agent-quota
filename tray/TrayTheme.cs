using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace AgentQuota
{
    internal static class TrayTheme
    {
        public static readonly Color Surface = Color.FromArgb(23, 30, 49);
        public static readonly Color SurfaceHighlight = Color.FromArgb(38, 48, 82);
        public static readonly Color Card = Color.FromArgb(33, 41, 67);
        public static readonly Color Well = Color.FromArgb(22, 31, 52);
        public static readonly Color Control = Color.FromArgb(48, 57, 88);
        public static readonly Color ControlHover = Color.FromArgb(63, 74, 111);
        public static readonly Color Outline = Color.FromArgb(73, 84, 119);
        public static readonly Color Light = Color.FromArgb(240, 244, 252);
        public static readonly Color Muted = Color.FromArgb(173, 185, 210);
        public static readonly Color Mint = Color.FromArgb(134, 229, 198);
        public static readonly Color Iris = Color.FromArgb(187, 194, 255);
        public static readonly Color Warning = Color.FromArgb(255, 181, 155);

        public static int Pixels(Control control, int logical)
        {
            return (int)Math.Round(logical * control.DeviceDpi / 96.0);
        }

        public static GraphicsPath Rounded(RectangleF bounds, float radius)
        {
            var path = new GraphicsPath();
            var diameter = Math.Min(2 * radius, Math.Min(bounds.Width, bounds.Height));
            if (diameter <= 0) return path;
            path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
            path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
            path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
            path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    internal class RoundedPanel : Panel
    {
        private readonly Color color;
        private readonly int radius;

        public RoundedPanel(Color color, int radius)
        {
            this.color = color;
            this.radius = radius;
            SetStyle(ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            DoubleBuffered = true;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            base.OnPaintBackground(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var shape = TrayTheme.Rounded(ClientRectangle, radius))
            using (var brush = new SolidBrush(color))
                e.Graphics.FillPath(brush, shape);
        }
    }

    internal sealed class RoundedButton : Button
    {
        private readonly bool dropdown;
        private bool hovered;

        public RoundedButton(string text, int x, int y, int width, int height, bool dropdown = false)
        {
            this.dropdown = dropdown;
            Text = text;
            Location = new Point(x, y);
            Size = new Size(width, height);
            Font = new Font("Microsoft YaHei UI", dropdown ? 8.5f : 9f);
            SetStyle(ControlStyles.SupportsTransparentBackColor | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            BackColor = Color.Transparent;
            ForeColor = TrayTheme.Light;
            FlatStyle = FlatStyle.Flat;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var bounds = new Rectangle(0, 0, Width - 1, Height - 1);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var shape = TrayTheme.Rounded(bounds, Height * .31f))
            using (var fill = new SolidBrush(hovered ? TrayTheme.ControlHover : TrayTheme.Control))
            using (var stroke = new Pen(Focused && ShowFocusCues ? TrayTheme.Iris : TrayTheme.Outline))
            {
                e.Graphics.FillPath(fill, shape);
                e.Graphics.DrawPath(stroke, shape);
            }
            var align = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine
                | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
            if (!dropdown)
            {
                TextRenderer.DrawText(e.Graphics, Text, Font, bounds, ForeColor, align | TextFormatFlags.HorizontalCenter);
                return;
            }
            TextRenderer.DrawText(e.Graphics, Text, Font, new Rectangle(9, 0, Width - 25, Height),
                ForeColor, align | TextFormatFlags.NoPadding);
            var x = Width - 13;
            var y = Height / 2;
            using (var caret = new Pen(TrayTheme.Muted, 1.5f))
                e.Graphics.DrawLines(caret, new[] { new Point(x - 3, y - 1), new Point(x, y + 2), new Point(x + 3, y - 1) });
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            hovered = true;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            hovered = false;
            Invalidate();
        }
    }

    internal sealed class Gauge : Control
    {
        private readonly Color accent;
        private readonly Label value;
        private readonly Label caption;
        private QuotaWindow[] windows = new QuotaWindow[0];

        public Gauge(Color accent)
        {
            this.accent = accent;
            SetStyle(ControlStyles.SupportsTransparentBackColor | ControlStyles.OptimizedDoubleBuffer, true);
            BackColor = Color.Transparent;
            Location = new Point(40, 72);
            Size = new Size(110, 110);
            value = QuotaFlyout.MakeLabel("—", 8, 32, 94, 28, 17f, TrayTheme.Light, true);
            caption = QuotaFlyout.MakeLabel("剩余额度", 8, 60, 94, 17, 8f, TrayTheme.Muted);
            value.TextAlign = ContentAlignment.MiddleCenter;
            caption.TextAlign = ContentAlignment.MiddleCenter;
            Controls.AddRange(new Control[] { value, caption });
            Resize += delegate { LayoutReadings(); };
        }

        private void LayoutReadings()
        {
            var diameter = Math.Min(Width, Height);
            if (diameter <= 0) return;
            var scale = diameter / 110.0;
            var textScale = Math.Min(1.65, Math.Max(.67, scale));
            var inset = (int)Math.Round(8 * scale);
            var valueHeight = (int)Math.Round(28 * textScale);
            var captionScale = Math.Max(.875, textScale);
            var captionHeight = (int)Math.Round(17 * captionScale);
            var y = (Height - valueHeight - captionHeight) / 2;
            ResizeFont(value, (float)(17 * textScale), FontStyle.Bold);
            ResizeFont(caption, (float)(8 * captionScale), FontStyle.Regular);
            value.SetBounds(inset, y, Width - 2 * inset, valueHeight);
            caption.SetBounds(inset, y + valueHeight, Width - 2 * inset, captionHeight);
        }

        private static void ResizeFont(Label label, float points, FontStyle style)
        {
            var old = label.Font;
            if (Math.Abs(old.SizeInPoints - points) < .25f) return;
            label.Font = new Font("Microsoft YaHei UI", points, style);
            old.Dispose();
        }

        public void UpdateReadings(QuotaWindow[] next)
        {
            var first = next.FirstOrDefault(window => !window.disabled &&
                (window.remainingPercent.HasValue || window.remainingAmount.HasValue));
            value.Text = first == null ? "—" : QuotaText.Value(first);
            caption.Text = first == null ? "剩余额度" : first.label + "剩余";
            if (RingPercent(windows, false) != RingPercent(next, false)
                || RingPercent(windows, true) != RingPercent(next, true))
            {
                windows = next;
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var unit = Math.Min(ClientSize.Width, ClientSize.Height) / 110f;
            var outer = RectangleF.Inflate(ClientRectangle, -5 * unit, -5 * unit);
            DrawRing(e.Graphics, outer, 5 * unit, RingPercent(windows, false), accent);
            var inner = RectangleF.Inflate(outer, -10 * unit, -10 * unit);
            DrawRing(e.Graphics, inner, 4 * unit, RingPercent(windows, true), Color.FromArgb(143, accent));
        }

        private static double? RingPercent(QuotaWindow[] values, bool weekly)
        {
            var window = values.FirstOrDefault(value => value.weekly == weekly && !value.disabled);
            return window == null ? null : window.remainingPercent;
        }

        private static void DrawRing(Graphics graphics, RectangleF bounds, float width, double? amount, Color color)
        {
            using (var track = new Pen(TrayTheme.Outline, width))
                graphics.DrawEllipse(track, bounds);
            if (!amount.HasValue || amount.Value <= 0) return;
            using (var progress = new Pen(amount.Value < 15 ? TrayTheme.Warning : color, width))
            {
                progress.StartCap = LineCap.Round;
                progress.EndCap = LineCap.Round;
                if (amount.Value >= 100) graphics.DrawEllipse(progress, bounds);
                else graphics.DrawArc(progress, bounds, -90, (float)(amount.Value * 3.6));
            }
        }
    }

    internal sealed class TrayMenuColors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground { get { return TrayTheme.Control; } }
        public override Color MenuBorder { get { return TrayTheme.Outline; } }
        public override Color MenuItemBorder { get { return TrayTheme.Outline; } }
        public override Color MenuItemSelected { get { return TrayTheme.ControlHover; } }
        public override Color MenuItemSelectedGradientBegin { get { return TrayTheme.ControlHover; } }
        public override Color MenuItemSelectedGradientEnd { get { return TrayTheme.ControlHover; } }
    }
}
