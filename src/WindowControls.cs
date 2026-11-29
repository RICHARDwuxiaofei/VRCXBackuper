using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal static class Palette
{
    public static readonly Color Canvas = Color.FromArgb(241, 245, 249);
    public static readonly Color White = Color.FromArgb(255, 255, 255);
    public static readonly Color Ink = Color.FromArgb(24, 39, 56);
    public static readonly Color Muted = Color.FromArgb(81, 100, 120);
    public static readonly Color Hairline = Color.FromArgb(215, 226, 235);
    public static readonly Color Accent = Color.FromArgb(17, 96, 88);
    public static readonly Color AccentHover = Color.FromArgb(12, 78, 70);
    public static readonly Color AccentWash = Color.FromArgb(232, 246, 243);
    public static readonly Color DropEdge = Color.FromArgb(149, 194, 188);
    public static readonly Color Warning = Color.FromArgb(145, 75, 22);
    public static readonly Color WarningWash = Color.FromArgb(254, 242, 226);

    public static GraphicsPath Round(Rectangle bounds, int radius)
    {
        var path = new GraphicsPath();
        int diameter = radius * 2;
        path.AddArc(bounds.X, bounds.Y, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Y, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }
}

internal sealed class Surface : Panel
{
    private Color fill;

    public Surface(Color fill, Color edge, int radius, bool dashed = false)
    {
        this.fill = fill;
        Edge = edge;
        Radius = radius;
        Dashed = dashed;
        SetStyle(ControlStyles.ResizeRedraw | ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
    }

    public Color Fill
    {
        get { return fill; }
        set { fill = value; Invalidate(true); }
    }

    private Color Edge { get; set; }
    private int Radius { get; set; }
    private bool Dashed { get; set; }

    protected override void OnPaintBackground(PaintEventArgs args)
    {
        base.OnPaintBackground(args);
        if (Width <= Radius * 2 + 2 || Height <= Radius * 2 + 2)
            return;

        args.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = Palette.Round(new Rectangle(1, 1, Width - 3, Height - 3), Radius))
        using (var brush = new SolidBrush(Fill))
        using (var edge = new Pen(Edge))
        {
            if (Dashed)
                edge.DashPattern = new[] { 4F, 3F };
            args.Graphics.FillPath(brush, path);
            if (Edge.A != 0)
                args.Graphics.DrawPath(edge, path);
        }
    }
}

internal sealed class PaletteButton : Button
{
    private readonly bool primary;
    private bool hovered;
    private bool pressed;

    public PaletteButton(string text, bool primary)
    {
        this.primary = primary;
        Text = text;
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        UseVisualStyleBackColor = false;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        Cursor = Cursors.Hand;
        Margin = Padding.Empty;
        Dock = DockStyle.Fill;
    }

    protected override void OnPaint(PaintEventArgs args)
    {
        if (ClientSize.Width < 18 || ClientSize.Height < 18)
            return;
        Color fill = primary ? Palette.Accent : Palette.White;
        Color ink = primary ? Palette.White : Palette.Ink;
        if (!Enabled)
        {
            fill = Palette.Canvas;
            ink = Palette.Muted;
        }
        else if (hovered || pressed)
        {
            fill = primary ? Palette.AccentHover : Palette.AccentWash;
        }

        var rect = new Rectangle(1, 1, ClientSize.Width - 3, ClientSize.Height - 3);
        args.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = Palette.Round(rect, 7))
        using (var brush = new SolidBrush(fill))
        using (var edge = new Pen(Focused && ShowFocusCues ? Palette.DropEdge : Palette.Hairline,
            Focused && ShowFocusCues ? 2 : 1))
        {
            args.Graphics.FillPath(brush, path);
            if (!primary || !Enabled || (Focused && ShowFocusCues))
                args.Graphics.DrawPath(edge, path);
        }
        TextRenderer.DrawText(args.Graphics, Text, Font, rect, ink,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
    }

    protected override void OnMouseEnter(System.EventArgs args)
    {
        hovered = true;
        Invalidate();
        base.OnMouseEnter(args);
    }

    protected override void OnMouseLeave(System.EventArgs args)
    {
        hovered = pressed = false;
        Invalidate();
        base.OnMouseLeave(args);
    }

    protected override void OnMouseDown(MouseEventArgs args)
    {
        pressed = args.Button == MouseButtons.Left;
        Invalidate();
        base.OnMouseDown(args);
    }

    protected override void OnMouseUp(MouseEventArgs args)
    {
        pressed = false;
        Invalidate();
        base.OnMouseUp(args);
    }
}

internal sealed class TransferGlyph : Control
{
    private readonly bool roundTrip;

    public TransferGlyph(bool roundTrip)
    {
        this.roundTrip = roundTrip;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor |
            ControlStyles.ResizeRedraw, true);
        BackColor = Color.Transparent;
        TabStop = false;
        Dock = DockStyle.Fill;
        Margin = Padding.Empty;
    }

    protected override void OnPaint(PaintEventArgs args)
    {
        Graphics graphics = args.Graphics;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.TranslateTransform(Width / 2F, Height / 2F);
        float scale = System.Math.Min(Width, Height) / (roundTrip ? 48F : 36F);
        graphics.ScaleTransform(scale, scale);
        using (var pen = new Pen(ForeColor, 2F) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
        {
            if (roundTrip)
            {
                graphics.DrawLines(pen, new[] { new Point(-11, -4), new Point(10, -4), new Point(5, -9) });
                graphics.DrawLines(pen, new[] { new Point(11, 4), new Point(-10, 4), new Point(-5, 9) });
            }
            else
            {
                graphics.DrawLine(pen, 0, -10, 0, 3);
                graphics.DrawLines(pen, new[] { new Point(-5, -2), new Point(0, 3), new Point(5, -2) });
                graphics.DrawLines(pen, new[] { new Point(-9, 4), new Point(-9, 9), new Point(9, 9), new Point(9, 4) });
            }
        }
    }
}

internal static class InputHint
{
    public static void Set(TextBox input, string hint)
    {
        SendMessage(input.Handle, 0x1501, IntPtr.Zero, hint);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr parameter, string text);
}

internal sealed class RestoreConfirmation : Form
{
    public RestoreConfirmation(string message, string target)
    {
        Text = "确认还原";
        ClientSize = new Size(606, 408);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = MinimizeBox = ShowInTaskbar = ShowIcon = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = Palette.Canvas;
        Font = new Font("Microsoft YaHei UI", 10F);

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(19, 13, 19, 15), Margin = Padding.Empty
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 43));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        layout.Controls.Add(new Label
        {
            Text = "确认还原这份备份", Font = new Font(Font.FontFamily, 16F, FontStyle.Bold),
            ForeColor = Palette.Ink, TextAlign = ContentAlignment.MiddleLeft, Dock = DockStyle.Fill, Margin = Padding.Empty
        }, 0, 0);

        var panel = new Surface(Palette.White, Palette.Hairline, 11)
        {
            Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 7), Padding = new Padding(11, 9, 11, 8)
        };
        panel.Controls.Add(new TextBox
        {
            Text = "还原到  " + target + Environment.NewLine + Environment.NewLine + message,
            Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.None,
            BackColor = Palette.White, ForeColor = Palette.Ink, Dock = DockStyle.Fill
        });
        layout.Controls.Add(panel, 0, 1);

        var actions = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 3, Margin = new Padding(0, 6, 0, 0)
        };
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 98));
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 126));
        var cancel = new PaletteButton("取消", false) { DialogResult = DialogResult.Cancel, Margin = new Padding(0, 0, 7, 0) };
        var restore = new PaletteButton("仍然还原", true) { DialogResult = DialogResult.Yes };
        AcceptButton = CancelButton = cancel;
        actions.Controls.Add(cancel, 1, 0);
        actions.Controls.Add(restore, 2, 0);
        layout.Controls.Add(actions, 0, 2);
        Controls.Add(layout);
        Shown += (sender, args) => cancel.Focus();
    }
}
