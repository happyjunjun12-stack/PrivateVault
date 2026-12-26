using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace PrivateVault;

internal static class VaultTheme
{
    internal static readonly Color Background = ColorTranslator.FromHtml("#F4F7FB");
    internal static readonly Color Navy = ColorTranslator.FromHtml("#173D70");
    internal static readonly Color Blue = ColorTranslator.FromHtml("#3478C9");
    internal static readonly Color Ink = ColorTranslator.FromHtml("#192F49");
    internal static readonly Color Muted = ColorTranslator.FromHtml("#50647D");
    internal static readonly Color Border = ColorTranslator.FromHtml("#DEE7F0");

    internal static GraphicsPath Round(RectangleF rect, float radius)
    {
        var path = new GraphicsPath();
        path.AddRoundedRectangle(rect, new SizeF(radius * 2, radius * 2));
        return path;
    }

    internal static void Glyph(Graphics g, string glyph, Rectangle area, Color color, float pixels)
    {
        using var font = new Font("Segoe MDL2 Assets", pixels, GraphicsUnit.Pixel);
        TextRenderer.DrawText(g, glyph, font, area, color, TextFormatFlags.HorizontalCenter |
            TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
    }

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr handle);

    internal static Icon TrayIcon(string glyph, Color color)
    {
        using var bitmap = new Bitmap(32, 32);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var circle = new SolidBrush(color);
        graphics.FillEllipse(circle, 1, 1, 30, 30);
        Glyph(graphics, glyph, new Rectangle(4, 3, 24, 25), Color.White, 17);
        var handle = bitmap.GetHicon();
        try { using var icon = Icon.FromHandle(handle); return (Icon)icon.Clone(); }
        finally { DestroyIcon(handle); }
    }
}

internal sealed class VaultCard : Panel
{
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Color Surface { get; set; } = Color.White;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Color Outline { get; set; } = VaultTheme.Border;

    internal VaultCard()
    {
        DoubleBuffered = true;
        BackColor = VaultTheme.Background;
        SetStyle(ControlStyles.ResizeRedraw, true);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        base.OnPaintBackground(e);
        if (Width < 5 || Height < 5) return;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        float scale = DeviceDpi / 96f;
        using var border = new Pen(Outline, scale);
        using var fill = new SolidBrush(Surface);
        using var path = VaultTheme.Round(new RectangleF(1, 1, Width - 3, Height - 3), 16 * scale);
        e.Graphics.FillPath(fill, path);
        e.Graphics.DrawPath(border, path);
    }
}

internal sealed class SymbolBadge : Control
{
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal string Glyph { get; set; } = "";
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Color Accent { get; set; } = VaultTheme.Navy;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Color Tint { get; set; } = ColorTranslator.FromHtml("#E9F1FB");
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal bool Busy { get; set; }
    private float phase;

    internal SymbolBadge()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.SupportsTransparentBackColor | ControlStyles.ResizeRedraw, true);
        BackColor = Color.Transparent;
        TabStop = false;
    }

    internal void Advance()
    {
        phase = (phase + 16) % 360;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (Width < 5 || Height < 5) return;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var fill = new SolidBrush(Tint);
        using var round = VaultTheme.Round(new RectangleF(1, 1, Width - 2, Height - 2), Width * .24f);
        e.Graphics.FillPath(fill, round);
        if (Busy)
        {
            using var line = new Pen(Accent, Math.Max(2, Width * .05f))
                { StartCap = LineCap.Round, EndCap = LineCap.Round };
            e.Graphics.DrawArc(line, Width * .18f, Height * .18f, Width * .64f, Height * .64f, phase, 260);
            VaultTheme.Glyph(e.Graphics, Glyph, ClientRectangle, Accent, Width * .26f);
        }
        else
            VaultTheme.Glyph(e.Graphics, Glyph, ClientRectangle, Accent, Width * .46f);
    }
}

internal sealed class VaultButton : Button
{
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal string Glyph { get; set; } = "";
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal bool Primary { get; init; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal bool Caption { get; init; }
    private bool hovered, pressed;

    internal VaultButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Cursor = Cursors.Hand;
        FlatStyle = FlatStyle.Flat;
    }

    protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hovered = false; pressed = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { pressed = e.Button == MouseButtons.Left; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (Width < 4 || Height < 4) return;
        e.Graphics.Clear(BackColor);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        float scale = DeviceDpi / 96f;
        var background = !Enabled ? ColorTranslator.FromHtml("#ECF1F6") :
            Primary ? pressed ? ColorTranslator.FromHtml("#102F57") : hovered ? ColorTranslator.FromHtml("#24518A") : VaultTheme.Navy :
            pressed ? ColorTranslator.FromHtml("#DDEAF8") : hovered ? ColorTranslator.FromHtml("#EBF2FB") : BackColor;
        var foreground = !Enabled ? ColorTranslator.FromHtml("#5B6D82") : Primary ? Color.White : VaultTheme.Navy;
        using var path = VaultTheme.Round(new RectangleF(1, 1, Width - 3, Height - 3), 9 * scale);
        using var fill = new SolidBrush(background);
        e.Graphics.FillPath(fill, path);
        if (!Primary && !Caption)
        {
            using var outline = new Pen(VaultTheme.Border, scale);
            e.Graphics.DrawPath(outline, path);
        }
        var bounds = ClientRectangle;
        if (Caption)
            VaultTheme.Glyph(e.Graphics, Glyph, bounds, foreground, 15 * scale);
        else
        {
            var size = TextRenderer.MeasureText(e.Graphics, Text, Font, Size.Empty, TextFormatFlags.NoPadding);
            int iconSpace = string.IsNullOrEmpty(Glyph) ? 0 : (int)(25 * scale);
            int x = Math.Max(6, (Width - size.Width - iconSpace) / 2);
            if (iconSpace != 0)
                VaultTheme.Glyph(e.Graphics, Glyph, new Rectangle(x, 0, iconSpace - 5, Height), foreground, 15 * scale);
            TextRenderer.DrawText(e.Graphics, Text, Font, new Rectangle(x + iconSpace, 0, Width - x - iconSpace - 3, Height),
                foreground, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding |
                TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        }
        if (Focused && ShowFocusCues)
        {
            var focus = Rectangle.Inflate(bounds, -(int)(4 * scale), -(int)(4 * scale));
            ControlPaint.DrawFocusRectangle(e.Graphics, focus, foreground, background);
        }
    }
}


