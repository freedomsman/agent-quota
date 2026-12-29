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
        public static readonly Color FrameEdge = Color.FromArgb(61, 73, 103);
        public static readonly Color FrameHighlight = Color.FromArgb(52, 63, 95);
        public static readonly Color FrameShade = Color.FromArgb(26, 34, 55);
        public static readonly Color FrameSeam = Color.FromArgb(68, 120, 141, 189);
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
            SetStyle(ControlStyles.Opaque, false);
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
        private const float DesignSize = 110;
        private readonly Color accent;
        private readonly GraphicsPath valueOutline = new GraphicsPath();
        private readonly GraphicsPath captionOutline = new GraphicsPath();
        private readonly FontFamily typeface;
        private string valueText;
        private string captionText;
        private QuotaWindow[] windows = new QuotaWindow[0];

        public Gauge(Color accent)
        {
            this.accent = accent;
            SetStyle(ControlStyles.SupportsTransparentBackColor | ControlStyles.OptimizedDoubleBuffer, true);
            BackColor = Color.Transparent;
            ResizeRedraw = true;
            AccessibleRole = AccessibleRole.Graphic;
            Location = new Point(40, 72);
            Size = new Size(110, 110);
            using (var font = new Font("Microsoft YaHei UI", 10f))
                typeface = font.FontFamily;
            SetReadings("—", QuotaText.GaugeCaption(null));
        }

        private bool SetReadings(string value, string caption)
        {
            if (value == valueText && caption == captionText) return false;
            valueText = value;
            captionText = caption;
            SetOutline(valueOutline, value, FontStyle.Bold, 25, 47, 74);
            SetOutline(captionOutline, caption, FontStyle.Regular, 11.5f, 65, 68);
            AccessibleName = value + " · " + caption;
            return true;
        }

        private void SetOutline(GraphicsPath path, string text, FontStyle style, float size, float centerY, float maxWidth)
        {
            path.Reset();
            path.AddString(text, typeface, (int)style, size, PointF.Empty, StringFormat.GenericTypographic);
            if (path.PointCount == 0) return;
            var bounds = path.GetBounds();
            var fit = bounds.Width > maxWidth ? maxWidth / bounds.Width : 1;
            using (var alignment = new Matrix(fit, 0, 0, fit,
                DesignSize / 2 - (bounds.Left + bounds.Width / 2) * fit,
                centerY - (bounds.Top + bounds.Height / 2) * fit))
                path.Transform(alignment);
        }

        public void UpdateReadings(QuotaWindow[] next)
        {
            var first = next.FirstOrDefault(window => !window.disabled &&
                (window.remainingPercent.HasValue || window.remainingAmount.HasValue));
            var textChanged = SetReadings(first == null ? "—" : QuotaText.Value(first), QuotaText.GaugeCaption(first));
            var ringChanged = RingPercent(windows, false) != RingPercent(next, false)
                || RingPercent(windows, true) != RingPercent(next, true);
            windows = next;
            if (textChanged || ringChanged) Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var unit = Math.Min(ClientSize.Width, ClientSize.Height) / DesignSize;
            if (unit <= 0) return;
            var state = e.Graphics.Save();
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.TranslateTransform((ClientSize.Width - DesignSize * unit) / 2,
                (ClientSize.Height - DesignSize * unit) / 2);
            e.Graphics.ScaleTransform(unit, unit);
            DrawRing(e.Graphics, new RectangleF(5, 5, 100, 100), 5, RingPercent(windows, false), accent);
            DrawRing(e.Graphics, new RectangleF(15, 15, 80, 80), 4, RingPercent(windows, true), Color.FromArgb(143, accent));
            using (var valueBrush = new SolidBrush(TrayTheme.Light))
            using (var captionBrush = new SolidBrush(TrayTheme.Muted))
            {
                if (valueOutline.PointCount > 0) e.Graphics.FillPath(valueBrush, valueOutline);
                if (captionOutline.PointCount > 0) e.Graphics.FillPath(captionBrush, captionOutline);
            }
            e.Graphics.Restore(state);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                valueOutline.Dispose();
                captionOutline.Dispose();
                typeface.Dispose();
            }
            base.Dispose(disposing);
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
