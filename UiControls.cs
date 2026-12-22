using System.Drawing.Drawing2D;
using System.Globalization;

namespace CrosshairTrailOverlay;

/// <summary>
/// Exact design tokens from DESIGN.md (Raycast dark-canvas design system).
/// Surface ladder: Canvas (#07080a) -> Surface (#0d0d0d) -> SurfaceElevated (#101111) -> SurfaceCard (#121212).
/// Zero drop shadows; depth via surface ladder and 1px hairline borders (#242728).
/// </summary>
internal static class UiTheme
{
    // Brand & primary CTA
    public static readonly Color Primary = Color.FromArgb(255, 255, 255);          // #ffffff
    public static readonly Color PrimaryPressed = Color.FromArgb(232, 232, 232);   // #e8e8e8
    public static readonly Color OnPrimary = Color.FromArgb(0, 0, 0);              // #000000

    // Text hierarchy
    public static readonly Color Ink = Color.FromArgb(244, 244, 246);              // #f4f4f6
    public static readonly Color Charcoal = Color.FromArgb(211, 211, 212);         // #d3d3d4
    public static readonly Color Body = Color.FromArgb(205, 205, 205);             // #cdcdcd
    public static readonly Color Mute = Color.FromArgb(156, 156, 157);             // #9c9c9d
    public static readonly Color Ash = Color.FromArgb(106, 107, 108);              // #6a6b6c
    public static readonly Color Stone = Color.FromArgb(67, 67, 69);               // #434345
    public static readonly Color OnDark = Color.FromArgb(255, 255, 255);           // #ffffff
    public static readonly Color OnDarkMute = Color.FromArgb(184, 255, 255, 255);  // rgba(255,255,255,0.72)

    // 4-step dark surface ladder
    public static readonly Color Canvas = Color.FromArgb(7, 8, 10);                // #07080a
    public static readonly Color Surface = Color.FromArgb(13, 13, 13);             // #0d0d0d
    public static readonly Color SurfaceElevated = Color.FromArgb(16, 17, 17);     // #101111
    public static readonly Color SurfaceCard = Color.FromArgb(18, 18, 18);         // #121212
    public static readonly Color ButtonFg = Color.FromArgb(24, 25, 26);            // #18191a

    // Hairline borders
    public static readonly Color Hairline = Color.FromArgb(36, 39, 40);            // #242728
    public static readonly Color HairlineSoft = Color.FromArgb(20, 255, 255, 255); // rgba(255,255,255,0.08)
    public static readonly Color HairlineStrong = Color.FromArgb(41, 255, 255, 255);// rgba(255,255,255,0.16)
    public static readonly Color HairlineFocus = Color.FromArgb(72, 255, 255, 255);// crisp focus brightening

    // Semantic category accents (reserved strictly for category icon tiles, status dots & soft info badges)
    public static readonly Color AccentBlue = Color.FromArgb(87, 193, 255);        // #57c1ff
    public static readonly Color AccentBlueSoft = Color.FromArgb(38, 87, 193, 255);// rgba(87,193,255,0.15)
    public static readonly Color AccentRed = Color.FromArgb(255, 97, 97);          // #ff6161
    public static readonly Color AccentRedSoft = Color.FromArgb(38, 255, 97, 97);  // rgba(255,97,97,0.15)
    public static readonly Color AccentGreen = Color.FromArgb(89, 212, 153);       // #59d499
    public static readonly Color AccentGreenSoft = Color.FromArgb(38, 89, 212, 153);// rgba(89,212,153,0.15)
    public static readonly Color AccentYellow = Color.FromArgb(255, 197, 51);      // #ffc533
    public static readonly Color AccentYellowSoft = Color.FromArgb(38, 255, 197, 51);// rgba(255,197,51,0.15)

    // Signature gradients (Hero 3-stripe red band + keycap physical top-to-bottom fill)
    public static readonly Color HeroStripeStart = Color.FromArgb(255, 87, 87);    // #ff5757
    public static readonly Color HeroStripeEnd = Color.FromArgb(161, 19, 26);      // #a1131a
    public static readonly Color KeyBgStart = Color.FromArgb(18, 18, 18);          // #121212
    public static readonly Color KeyBgEnd = Color.FromArgb(13, 13, 13);            // #0d0d0d

    // Border radius scale from DESIGN.md
    public const float RadiusXs = 4f;
    public const float RadiusSm = 6f;
    public const float RadiusMd = 8f;
    public const float RadiusLg = 10f;

    // Typography (Inter if installed, else ClearType-hinted static Segoe UI + Segoe UI Semibold; JetBrains Mono -> Consolas)
    private static readonly string UiFamily = ResolveFontFamily("Inter", "Segoe UI");
    private static readonly string UiSemiFamily = ResolveFontFamily("Inter SemiBold", "Segoe UI Semibold", "Inter", "Segoe UI");
    private static readonly string MonoFamily = ResolveFontFamily("JetBrains Mono", "Consolas");

    public static readonly Font FontBody = new(UiFamily, 9f, FontStyle.Regular);
    public static readonly Font FontBodyStrong = new(UiSemiFamily, 9f, FontStyle.Regular);
    public static readonly Font FontSmall = new(UiFamily, 8.25f, FontStyle.Regular);
    public static readonly Font FontCaption = new(UiSemiFamily, 7.5f, FontStyle.Regular);
    public static readonly Font FontHeading = new(UiSemiFamily, 13.5f, FontStyle.Regular);
    public static readonly Font FontBrand = new(UiSemiFamily, 9.75f, FontStyle.Regular);
    public static readonly Font FontMono = new(MonoFamily, 8.75f, FontStyle.Regular);
    public static readonly Font FontMonoSmall = new(MonoFamily, 7.75f, FontStyle.Regular);

    private static string ResolveFontFamily(params string[] candidates)
    {
        try
        {
            using var installed = new System.Drawing.Text.InstalledFontCollection();
            foreach (string candidate in candidates)
            {
                foreach (var fam in installed.Families)
                {
                    if (fam.Name.Equals(candidate, StringComparison.OrdinalIgnoreCase))
                        return fam.Name;
                }
            }
        }
        catch { }
        return "Segoe UI";
    }

    public static GraphicsPath CreateRoundedRect(RectangleF rect, float radius)
    {
        var path = new GraphicsPath();
        float d = Math.Min(radius * 2f, Math.Min(rect.Width, rect.Height));
        if (d <= 0.5f)
        {
            path.AddRectangle(rect);
            return path;
        }
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    /// <summary>
    /// Draws a Raycast keycap glyph: {colors.key-bg-start} -> {colors.key-bg-end} linear gradient,
    /// {rounded.xs} (4px) radius, 1px {colors.hairline} border, subtle top key edge.
    /// </summary>
    public static void DrawKeycap(Graphics g, string text, RectangleF rect, bool highlighted = false)
    {
        using var path = CreateRoundedRect(rect, RadiusXs);
        using var grad = new LinearGradientBrush(
            new PointF(rect.X, rect.Y),
            new PointF(rect.X, rect.Bottom),
            highlighted ? ButtonFg : KeyBgStart,
            KeyBgEnd);
        g.FillPath(grad, path);

        using var borderPen = new Pen(highlighted ? HairlineStrong : Hairline, 1f);
        g.DrawPath(borderPen, path);

        // Subtle 1px top key highlight
        using var topPen = new Pen(Color.FromArgb(16, 255, 255, 255), 1f);
        g.DrawLine(topPen, rect.X + 4f, rect.Y + 1f, rect.Right - 4f, rect.Y + 1f);

        TextRenderer.DrawText(
            g, text, FontMonoSmall,
            Rectangle.Round(rect),
            highlighted ? OnDark : Body,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
    }

    public static void ApplyDarkTitleBar(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        int dark = 1;
        if (NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int)) != 0)
        {
            NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1, ref dark, sizeof(int));
        }
    }
}

internal static class AppIconFactory
{
    public static Icon CreateAppIcon()
    {
        using var bmp = new Bitmap(32, 32, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            using var bgPath = UiTheme.CreateRoundedRect(new RectangleF(1, 1, 30, 30), 7f);
            using var bgBrush = new SolidBrush(UiTheme.Surface);
            g.FillPath(bgBrush, bgPath);

            // Signature diagonal red stripe hint clipped inside tile
            var state = g.Save();
            g.SetClip(bgPath);
            using (var stripeBrush = new LinearGradientBrush(new PointF(4, 4), new PointF(28, 28),
                Color.FromArgb(95, UiTheme.HeroStripeStart), Color.FromArgb(20, UiTheme.HeroStripeEnd)))
            {
                g.FillPolygon(stripeBrush, [new PointF(0, 22), new PointF(22, 0), new PointF(29, 0), new PointF(0, 29)]);
            }
            g.Restore(state);

            using var borderPen = new Pen(UiTheme.Hairline, 1.2f);
            g.DrawPath(borderPen, bgPath);

            using var trailPen = new Pen(Color.FromArgb(180, 244, 244, 246), 1.8f)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round
            };
            g.DrawBezier(trailPen, 7f, 24f, 11f, 21f, 13f, 18f, 16f, 16f);

            using var crossPen = new Pen(UiTheme.Primary, 1.9f);
            g.DrawLine(crossPen, 16, 7, 16, 12);
            g.DrawLine(crossPen, 16, 20, 16, 25);
            g.DrawLine(crossPen, 7, 16, 12, 16);
            g.DrawLine(crossPen, 20, 16, 25, 16);
        }

        IntPtr hIcon = bmp.GetHicon();
        try
        {
            using var temp = Icon.FromHandle(hIcon);
            return (Icon)temp.Clone();
        }
        finally
        {
            NativeMethods.DestroyIcon(hIcon);
        }
    }
}

/// <summary>
/// Raycast feature-card-dark: {colors.surface} (#0d0d0d), 1px {colors.hairline} (#242728), {rounded.lg} (10px), zero shadow.
/// </summary>
internal sealed class SurfacePanel : Panel
{
    public bool Elevated { get; set; }

    public SurfacePanel()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = UiTheme.Surface;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? UiTheme.Canvas);

        var rect = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
        using var path = UiTheme.CreateRoundedRect(rect, UiTheme.RadiusLg);
        using var fill = new SolidBrush(Elevated ? UiTheme.SurfaceElevated : UiTheme.Surface);
        using var border = new Pen(UiTheme.Hairline, 1f);
        g.FillPath(fill, path);
        g.DrawPath(border, path);
    }
}

internal sealed class FlatToggle : Control
{
    private bool _checked;
    private bool _hover;

    public bool Checked
    {
        get => _checked;
        set
        {
            if (_checked == value) return;
            _checked = value;
            Invalidate();
            CheckedChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public event EventHandler? CheckedChanged;

    public FlatToggle()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.Selectable, true);
        Size = new Size(36, 20);
        Cursor = Cursors.Hand;
        TabStop = true;
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnClick(EventArgs e)
    {
        Checked = !Checked;
        base.OnClick(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Space or Keys.Enter)
        {
            Checked = !Checked;
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? UiTheme.Surface);

        var trackRect = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
        using var trackPath = UiTheme.CreateRoundedRect(trackRect, (Height - 1f) / 2f);

        Color trackFill = _checked
            ? (_hover ? UiTheme.PrimaryPressed : UiTheme.Primary)
            : (_hover ? UiTheme.ButtonFg : UiTheme.SurfaceElevated);
        Color borderCol = _checked ? trackFill : (_hover ? UiTheme.HairlineStrong : UiTheme.Hairline);

        using var fillBrush = new SolidBrush(trackFill);
        using var borderPen = new Pen(borderCol, 1f);
        g.FillPath(fillBrush, trackPath);
        g.DrawPath(borderPen, trackPath);

        float thumbSize = Height - 6f;
        float thumbX = _checked ? Width - thumbSize - 3f : 3f;
        float thumbY = 3f;
        Color thumbColor = _checked ? UiTheme.OnPrimary : UiTheme.Mute;
        using var thumbBrush = new SolidBrush(thumbColor);
        g.FillEllipse(thumbBrush, thumbX, thumbY, thumbSize, thumbSize);
    }
}

internal enum RaycastButtonVariant
{
    Primary,    // button-primary: #ffffff bg, #000000 text (scarce CTA)
    Tertiary,   // button-tertiary: #101111 bg, #ffffff text, 1px hairline
    Outline,    // install-button: transparent bg, 1px hairline-strong, #ffffff text
    PillTab     // pill-tab / pill-tab-active: full radius
}

internal sealed class RaycastButton : Control
{
    private bool _hover;
    private bool _pressed;
    private bool _active;
    private Color? _indicatorDot;

    public RaycastButtonVariant Variant { get; set; } = RaycastButtonVariant.Tertiary;

    public bool Active
    {
        get => _active;
        set { if (_active != value) { _active = value; Invalidate(); } }
    }

    public Color? IndicatorDot
    {
        get => _indicatorDot;
        set { _indicatorDot = value; Invalidate(); }
    }

    public RaycastButton()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.Selectable, true);
        Size = new Size(100, 32);
        Font = UiTheme.FontBody;
        ForeColor = UiTheme.OnDark;
        Cursor = Cursors.Hand;
        TabStop = true;
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; _pressed = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { _pressed = true; Invalidate(); } base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _pressed = false; Invalidate(); base.OnMouseUp(e); }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Space or Keys.Enter)
        {
            OnClick(EventArgs.Empty);
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? UiTheme.Surface);

        float radius = Variant == RaycastButtonVariant.PillTab ? (Height - 1f) / 2f : UiTheme.RadiusMd;
        Color fill, border, text;

        switch (Variant)
        {
            case RaycastButtonVariant.Primary:
                fill = _pressed ? UiTheme.PrimaryPressed : (_hover ? Color.FromArgb(242, 242, 242) : UiTheme.Primary);
                border = fill;
                text = UiTheme.OnPrimary;
                break;

            case RaycastButtonVariant.Outline:
                fill = _pressed ? UiTheme.SurfaceCard : (_hover ? UiTheme.SurfaceElevated : Color.Transparent);
                border = _hover ? UiTheme.HairlineFocus : UiTheme.HairlineStrong;
                text = _hover ? UiTheme.OnDark : UiTheme.Charcoal;
                break;

            case RaycastButtonVariant.PillTab:
                fill = _active
                    ? UiTheme.SurfaceCard
                    : (_hover ? UiTheme.SurfaceElevated : Color.Transparent);
                border = _active
                    ? UiTheme.HairlineStrong
                    : (_hover ? UiTheme.Hairline : Color.Transparent);
                text = _active ? UiTheme.OnDark : (_hover ? UiTheme.Ink : UiTheme.Mute);
                break;

            default: // Tertiary
                fill = _pressed ? UiTheme.Surface : (_hover ? UiTheme.ButtonFg : UiTheme.SurfaceElevated);
                border = _hover ? UiTheme.HairlineStrong : UiTheme.Hairline;
                text = Enabled ? UiTheme.OnDark : UiTheme.Ash;
                break;
        }

        var rect = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
        using var path = UiTheme.CreateRoundedRect(rect, radius);
        if (fill.A > 0)
        {
            using var fillBrush = new SolidBrush(fill);
            g.FillPath(fillBrush, path);
        }
        if (border.A > 0)
        {
            using var borderPen = new Pen(border, 1f);
            g.DrawPath(borderPen, path);
        }

        var textRect = ClientRectangle;
        if (_indicatorDot.HasValue)
        {
            using var dotBrush = new SolidBrush(_indicatorDot.Value);
            g.FillEllipse(dotBrush, 12f, (Height - 6f) / 2f, 6f, 6f);
            textRect = new Rectangle(14, 0, Width - 16, Height);
        }

        Font useFont = Variant == RaycastButtonVariant.Primary ? UiTheme.FontBodyStrong : Font;
        TextRenderer.DrawText(
            g, Text, useFont, textRect, text,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }
}

internal enum NavIconKind
{
    Trail,
    Crosshair,
    Display,
    Hotkeys
}

/// <summary>
/// Raycast command-palette-row: transparent default, {colors.surface-card} (#121212) active,
/// {rounded.sm} (6px), category app-icon tile on left + physical keycap shortcut on right.
/// </summary>
internal sealed class NavRailButton : Control
{
    private bool _active;
    private bool _hover;

    public NavIconKind IconKind { get; set; }
    public string ShortcutKey { get; set; } = string.Empty;

    public bool Active
    {
        get => _active;
        set { if (_active != value) { _active = value; Invalidate(); } }
    }

    public NavRailButton()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
        Size = new Size(188, 38);
        Font = UiTheme.FontBody;
        Cursor = Cursors.Hand;
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? UiTheme.Canvas);

        if (_active || _hover)
        {
            var bgRect = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            using var path = UiTheme.CreateRoundedRect(bgRect, UiTheme.RadiusSm);
            using var brush = new SolidBrush(_active ? UiTheme.SurfaceCard : UiTheme.Surface);
            g.FillPath(brush, path);
            if (_active)
            {
                using var border = new Pen(UiTheme.Hairline, 1f);
                g.DrawPath(border, path);
            }
        }

        // Category icon tile (22x22, {rounded.sm} 6px) using Raycast's 4 semantic category accents
        (Color glyphColor, Color tileBg) = IconKind switch
        {
            NavIconKind.Trail => (UiTheme.AccentRed, UiTheme.AccentRedSoft),
            NavIconKind.Crosshair => (UiTheme.AccentBlue, UiTheme.AccentBlueSoft),
            NavIconKind.Display => (UiTheme.AccentGreen, UiTheme.AccentGreenSoft),
            _ => (UiTheme.AccentYellow, UiTheme.AccentYellowSoft)
        };

        var tileRect = new RectangleF(9f, (Height - 22f) / 2f, 22f, 22f);
        using (var tilePath = UiTheme.CreateRoundedRect(tileRect, UiTheme.RadiusSm))
        {
            using var tileFill = new SolidBrush(_active ? tileBg : UiTheme.SurfaceElevated);
            using var tileBorder = new Pen(_active ? Color.FromArgb(42, glyphColor) : UiTheme.Hairline, 1f);
            g.FillPath(tileFill, tilePath);
            g.DrawPath(tileBorder, tilePath);
        }

        DrawGlyph(g, _active ? glyphColor : Color.FromArgb(190, glyphColor), tileRect.X + 11f, tileRect.Y + 11f);

        Color fg = _active ? UiTheme.OnDark : (_hover ? UiTheme.Ink : UiTheme.Body);
        var textRect = new Rectangle(40, 0, Width - 74, Height);
        TextRenderer.DrawText(
            g, Text, _active ? UiTheme.FontBodyStrong : UiTheme.FontBody, textRect, fg,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

        if (!string.IsNullOrEmpty(ShortcutKey))
        {
            var kcRect = new RectangleF(Width - 29f, (Height - 20f) / 2f, 20f, 20f);
            UiTheme.DrawKeycap(g, ShortcutKey, kcRect, _active);
        }
    }

    private void DrawGlyph(Graphics g, Color color, float cx, float cy)
    {
        using var pen = new Pen(color, 1.35f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        switch (IconKind)
        {
            case NavIconKind.Trail:
                g.DrawBezier(pen, cx - 5f, cy + 4.5f, cx - 1.5f, cy + 3.5f, cx + 1f, cy - 2.5f, cx + 5f, cy - 4f);
                using (var dot = new SolidBrush(color))
                    g.FillEllipse(dot, cx + 3.3f, cy - 5.5f, 3.2f, 3.2f);
                break;

            case NavIconKind.Crosshair:
                g.DrawLine(pen, cx, cy - 5.5f, cx, cy - 2f);
                g.DrawLine(pen, cx, cy + 2f, cx, cy + 5.5f);
                g.DrawLine(pen, cx - 5.5f, cy, cx - 2f, cy);
                g.DrawLine(pen, cx + 2f, cy, cx + 5.5f, cy);
                break;

            case NavIconKind.Display:
                g.DrawRectangle(pen, cx - 5.5f, cy - 4.5f, 11f, 7.2f);
                g.DrawLine(pen, cx - 2.8f, cy + 5f, cx + 2.8f, cy + 5f);
                g.DrawLine(pen, cx, cy + 2.7f, cx, cy + 5f);
                break;

            case NavIconKind.Hotkeys:
                g.DrawRectangle(pen, cx - 5.5f, cy - 4.5f, 11f, 9f);
                g.DrawLine(pen, cx - 2.8f, cy - 1f, cx + 2.8f, cy - 1f);
                g.DrawLine(pen, cx - 1.8f, cy + 2f, cx + 1.8f, cy + 2f);
                break;
        }
    }
}

internal sealed class FlatSlider : Control
{
    private double _min;
    private double _max = 100;
    private double _step = 1;
    private double _value;
    private bool _dragging;
    private bool _hover;
    private readonly TextBox _editBox;
    private bool _editing;

    public double Minimum { get => _min; set { _min = value; Value = Math.Clamp(_value, _min, _max); } }
    public double Maximum { get => _max; set { _max = value; Value = Math.Clamp(_value, _min, _max); } }
    public double Step { get => _step; set => _step = Math.Max(0.0001, value); }
    public Func<double, string>? ValueFormatter { get; set; }

    public double Value
    {
        get => _value;
        set
        {
            double clamped = Math.Clamp(value, _min, _max);
            double snapped = Math.Round((clamped - _min) / _step) * _step + _min;
            snapped = Math.Clamp(Math.Round(snapped, 6), _min, _max);
            if (Math.Abs(_value - snapped) < 1e-7) return;
            _value = snapped;
            Invalidate();
            ValueChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public event EventHandler? ValueChanged;

    private const int ReadoutWidth = 76;
    private const int TrackGap = 14;

    public FlatSlider()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        Size = new Size(300, 28);
        Cursor = Cursors.Hand;

        _editBox = new TextBox
        {
            BorderStyle = BorderStyle.None,
            BackColor = UiTheme.SurfaceElevated,
            ForeColor = UiTheme.OnDark,
            Font = UiTheme.FontMono,
            TextAlign = HorizontalAlignment.Right,
            Visible = false
        };
        _editBox.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                CommitInlineEdit();
                e.SuppressKeyPress = true;
            }
            else if (e.KeyCode == Keys.Escape)
            {
                CancelInlineEdit();
                e.SuppressKeyPress = true;
            }
        };
        _editBox.LostFocus += (_, _) => CommitInlineEdit();
        Controls.Add(_editBox);
    }

    public void SetValueSilent(double value)
    {
        _value = Math.Clamp(value, _min, _max);
        Invalidate();
    }

    private Rectangle TrackArea => new(7, 0, Math.Max(40, Width - ReadoutWidth - TrackGap - 7), Height);
    private Rectangle ReadoutArea => new(Width - ReadoutWidth, 1, ReadoutWidth, Height - 2);

    private void BeginInlineEdit()
    {
        _editing = true;
        var ro = ReadoutArea;
        _editBox.Bounds = new Rectangle(ro.X + 6, ro.Y + 5, ro.Width - 12, ro.Height - 8);
        _editBox.Text = _value.ToString("0.####", CultureInfo.InvariantCulture);
        _editBox.Visible = true;
        _editBox.Focus();
        _editBox.SelectAll();
        Invalidate();
    }

    private void CommitInlineEdit()
    {
        if (!_editing) return;
        _editing = false;
        _editBox.Visible = false;
        string raw = _editBox.Text.Trim().Replace(',', '.');
        if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) && double.IsFinite(parsed))
        {
            Value = parsed;
        }
        Invalidate();
    }

    private void CancelInlineEdit()
    {
        _editing = false;
        _editBox.Visible = false;
        Invalidate();
    }

    private void UpdateValueFromMouse(int mouseX)
    {
        var track = TrackArea;
        if (track.Width <= 0) return;
        double ratio = Math.Clamp((mouseX - track.Left) / (double)track.Width, 0.0, 1.0);
        Value = _min + ratio * (_max - _min);
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        if (ReadoutArea.Contains(e.Location))
        {
            BeginInlineEdit();
            return;
        }
        _dragging = true;
        Capture = true;
        UpdateValueFromMouse(e.X);
        base.OnMouseDown(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_dragging)
        {
            UpdateValueFromMouse(e.X);
        }
        Cursor = ReadoutArea.Contains(e.Location) ? Cursors.IBeam : Cursors.Hand;
        base.OnMouseMove(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (_dragging)
        {
            _dragging = false;
            Capture = false;
            Invalidate();
        }
        base.OnMouseUp(e);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        int dir = Math.Sign(e.Delta);
        if (dir != 0)
        {
            Value = _value + dir * _step;
        }
        base.OnMouseWheel(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? UiTheme.Surface);

        var track = TrackArea;
        float cy = Height / 2f;
        float trackH = 3f;
        float ratio = _max > _min ? (float)Math.Clamp((_value - _min) / (_max - _min), 0.0, 1.0) : 0f;
        float fillW = track.Width * ratio;

        using (var bgPath = UiTheme.CreateRoundedRect(new RectangleF(track.Left, cy - trackH / 2f, track.Width, trackH), 1.5f))
        using (var bgBrush = new SolidBrush(UiTheme.Hairline))
            g.FillPath(bgBrush, bgPath);

        if (fillW > 0.5f)
        {
            using var fillPath = UiTheme.CreateRoundedRect(new RectangleF(track.Left, cy - trackH / 2f, fillW, trackH), 1.5f);
            using var fillBrush = new SolidBrush(_dragging ? UiTheme.Primary : UiTheme.Charcoal);
            g.FillPath(fillBrush, fillPath);
        }

        float thumbR = (_dragging || _hover) ? 6f : 5f;
        float thumbX = track.Left + fillW;
        using (var ringBrush = new SolidBrush(UiTheme.Surface))
            g.FillEllipse(ringBrush, thumbX - thumbR - 1.5f, cy - thumbR - 1.5f, (thumbR + 1.5f) * 2f, (thumbR + 1.5f) * 2f);
        using (var thumbBrush = new SolidBrush(UiTheme.Primary))
            g.FillEllipse(thumbBrush, thumbX - thumbR, cy - thumbR, thumbR * 2f, thumbR * 2f);

        // Raycast text-input readout box: {colors.surface-elevated}, {rounded.md} (8px), hairline -> hairline-strong on focus
        var ro = ReadoutArea;
        using (var roPath = UiTheme.CreateRoundedRect(new RectangleF(ro.X + 0.5f, ro.Y + 0.5f, ro.Width - 1f, ro.Height - 1f), UiTheme.RadiusMd))
        {
            using var roFill = new SolidBrush(UiTheme.SurfaceElevated);
            using var roBorder = new Pen(_editing ? UiTheme.HairlineFocus : (_hover ? UiTheme.HairlineStrong : UiTheme.Hairline), 1f);
            g.FillPath(roFill, roPath);
            g.DrawPath(roBorder, roPath);
        }

        if (!_editing)
        {
            string text = ValueFormatter is not null
                ? ValueFormatter(_value)
                : _value.ToString("0.##", CultureInfo.InvariantCulture);

            TextRenderer.DrawText(
                g, text, UiTheme.FontMono, new Rectangle(ro.X + 4, ro.Y, ro.Width - 10, ro.Height),
                UiTheme.Ink, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
    }
}

internal sealed class ColorPickerRow : UserControl
{
    private static readonly Color[] Presets =
    [
        Color.White,
        Color.FromArgb(0, 255, 240),   // Cyan
        Color.FromArgb(0, 255, 100),   // Green
        Color.FromArgb(255, 235, 0),   // Yellow
        Color.FromArgb(255, 145, 0),   // Orange
        Color.FromArgb(255, 45, 150),  // Pink
        Color.FromArgb(255, 50, 50)    // Red
    ];

    private Color _color = Color.White;
    private readonly TextBox _hexBox;
    private readonly Panel _hexFrame;
    private readonly Panel _swatchPreview;
    private readonly RaycastButton _dialogBtn;
    private readonly List<Panel> _presetChips = [];
    private bool _updatingHex;
    private bool _hexFocused;

    public Color SelectedColor
    {
        get => _color;
        set
        {
            var normalized = Color.FromArgb(255, value.R, value.G, value.B);
            if (_color.ToArgb() == normalized.ToArgb()) return;
            _color = normalized;
            SyncVisuals();
            ColorChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public event EventHandler? ColorChanged;

    public ColorPickerRow()
    {
        Size = new Size(354, 28);
        BackColor = UiTheme.Surface;

        int x = 0;
        foreach (var preset in Presets)
        {
            var pColor = preset;
            var chip = new Panel
            {
                Size = new Size(18, 18),
                Location = new Point(x, 5),
                BackColor = UiTheme.Surface,
                Cursor = Cursors.Hand
            };
            chip.Paint += (s, e) =>
            {
                var p = (Panel)s!;
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                bool selected = _color.ToArgb() == pColor.ToArgb();
                using var path = UiTheme.CreateRoundedRect(new RectangleF(0.5f, 0.5f, p.Width - 1.5f, p.Height - 1.5f), UiTheme.RadiusXs);
                using var fill = new SolidBrush(pColor);
                using var border = new Pen(selected ? UiTheme.Primary : Color.FromArgb(65, 0, 0, 0), selected ? 1.8f : 1f);
                e.Graphics.FillPath(fill, path);
                e.Graphics.DrawPath(border, path);
            };
            chip.Click += (_, _) => SelectedColor = pColor;
            Controls.Add(chip);
            _presetChips.Add(chip);
            x += 23;
        }

        x += 6;
        _swatchPreview = new Panel
        {
            Size = new Size(24, 24),
            Location = new Point(x, 2),
            BackColor = UiTheme.Surface,
            Cursor = Cursors.Hand
        };
        _swatchPreview.Paint += (s, e) =>
        {
            var p = (Panel)s!;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var path = UiTheme.CreateRoundedRect(new RectangleF(0.5f, 0.5f, p.Width - 1.5f, p.Height - 1.5f), UiTheme.RadiusSm);
            using var fill = new SolidBrush(_color);
            using var border = new Pen(UiTheme.HairlineStrong, 1f);
            e.Graphics.FillPath(fill, path);
            e.Graphics.DrawPath(border, path);
        };
        _swatchPreview.Click += (_, _) => OpenColorDialog();
        Controls.Add(_swatchPreview);
        x += 30;

        _hexFrame = new Panel
        {
            Size = new Size(76, 26),
            Location = new Point(x, 1),
            BackColor = UiTheme.Surface
        };
        _hexFrame.Paint += (s, e) =>
        {
            var p = (Panel)s!;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var path = UiTheme.CreateRoundedRect(new RectangleF(0.5f, 0.5f, p.Width - 1f, p.Height - 1f), UiTheme.RadiusMd);
            using var fill = new SolidBrush(UiTheme.SurfaceElevated);
            using var border = new Pen(_hexFocused ? UiTheme.HairlineFocus : UiTheme.Hairline, 1f);
            e.Graphics.FillPath(fill, path);
            e.Graphics.DrawPath(border, path);
        };

        _hexBox = new TextBox
        {
            Size = new Size(64, 16),
            Location = new Point(6, 5),
            BorderStyle = BorderStyle.None,
            BackColor = UiTheme.SurfaceElevated,
            ForeColor = UiTheme.Ink,
            Font = UiTheme.FontMono,
            MaxLength = 7,
            Text = "#FFFFFF"
        };
        _hexBox.Enter += (_, _) => { _hexFocused = true; _hexFrame.Invalidate(); };
        _hexBox.Leave += (_, _) => { _hexFocused = false; _hexFrame.Invalidate(); TryApplyHex(); };
        _hexBox.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                TryApplyHex();
                e.SuppressKeyPress = true;
            }
        };
        _hexFrame.Controls.Add(_hexBox);
        Controls.Add(_hexFrame);
        x += 82;

        _dialogBtn = new RaycastButton
        {
            Text = "Палитра",
            Variant = RaycastButtonVariant.Tertiary,
            Size = new Size(74, 26),
            Location = new Point(x, 1),
            Font = UiTheme.FontSmall
        };
        _dialogBtn.Click += (_, _) => OpenColorDialog();
        Controls.Add(_dialogBtn);
    }

    public void SetColorSilent(Color color)
    {
        _color = Color.FromArgb(255, color.R, color.G, color.B);
        SyncVisuals();
    }

    private void SyncVisuals()
    {
        _swatchPreview.Invalidate();
        _updatingHex = true;
        _hexBox.Text = $"#{_color.R:X2}{_color.G:X2}{_color.B:X2}";
        _updatingHex = false;
        foreach (var chip in _presetChips)
            chip.Invalidate();
    }

    private void TryApplyHex()
    {
        if (_updatingHex) return;
        string s = _hexBox.Text.Trim();
        if (!s.StartsWith('#')) s = "#" + s;
        if (s.Length == 7
            && int.TryParse(s.AsSpan(1, 2), NumberStyles.HexNumber, null, out int r)
            && int.TryParse(s.AsSpan(3, 2), NumberStyles.HexNumber, null, out int g)
            && int.TryParse(s.AsSpan(5, 2), NumberStyles.HexNumber, null, out int b))
        {
            SelectedColor = Color.FromArgb(255, r, g, b);
        }
        else
        {
            SyncVisuals();
        }
    }

    private void OpenColorDialog()
    {
        using var dlg = new ColorDialog
        {
            Color = _color,
            FullOpen = true,
            AnyColor = true
        };
        if (dlg.ShowDialog(FindForm()) == DialogResult.OK)
        {
            SelectedColor = dlg.Color;
        }
    }
}

/// <summary>
/// Raycast hotkey field: renders individual physical keycaps ({colors.key-bg-start} -> {colors.key-bg-end}, 4px)
/// inside a {colors.surface-elevated} ({rounded.md} 8px) input container.
/// Focus/recording brightens hairline border to hairline-strong (no colored ring per DESIGN.md).
/// </summary>
internal sealed class HotkeyRecorder : Control
{
    private uint _modifiers;
    private int _vk;
    private bool _recording;
    private bool _hover;
    private bool _clearHover;
    private string? _errorHint;

    public uint Modifiers => _modifiers;
    public int VirtualKey => _vk;
    public bool IsRecording => _recording;

    public event EventHandler? HotkeyChanged;
    public event Action<bool>? RecordingStateChanged;

    private const int ClearWidth = 30;

    public HotkeyRecorder()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.Selectable, true);
        Size = new Size(216, 30);
        Cursor = Cursors.Hand;
        TabStop = true;
    }

    public void SetHotkeySilent(uint modifiers, int vk, string? errorHint = null)
    {
        _modifiers = modifiers;
        _vk = vk;
        _errorHint = errorHint;
        Invalidate();
    }

    public void SetErrorHint(string? errorHint)
    {
        _errorHint = errorHint;
        Invalidate();
    }

    public void CancelRecording()
    {
        if (!_recording) return;
        _recording = false;
        RecordingStateChanged?.Invoke(false);
        Invalidate();
    }

    private Rectangle MainRect => new(0, 0, Width - ClearWidth - 6, Height);
    private Rectangle ClearRect => new(Width - ClearWidth, 0, ClearWidth, Height);

    protected override void OnMouseMove(MouseEventArgs e)
    {
        bool m = MainRect.Contains(e.Location);
        bool c = ClearRect.Contains(e.Location);
        if (m != _hover || c != _clearHover)
        {
            _hover = m;
            _clearHover = c;
            Invalidate();
        }
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hover = false;
        _clearHover = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;

        if (ClearRect.Contains(e.Location))
        {
            CancelRecording();
            if (_vk != 0 || _modifiers != 0)
            {
                _vk = 0;
                _modifiers = 0;
                _errorHint = null;
                Invalidate();
                HotkeyChanged?.Invoke(this, EventArgs.Empty);
            }
            return;
        }

        Focus();
        if (!_recording)
        {
            _recording = true;
            _errorHint = null;
            RecordingStateChanged?.Invoke(true);
            Invalidate();
        }
        else
        {
            CancelRecording();
        }

        base.OnMouseDown(e);
    }

    protected override void OnLostFocus(EventArgs e)
    {
        CancelRecording();
        base.OnLostFocus(e);
    }

    protected override bool IsInputKey(Keys keyData) => _recording || base.IsInputKey(keyData);

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (_recording)
        {
            var key = keyData & Keys.KeyCode;
            if (IsBareModifier(key)) return true;

            HandleCapturedKey(
                key,
                (keyData & Keys.Control) != 0,
                (keyData & Keys.Alt) != 0,
                (keyData & Keys.Shift) != 0);
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (!_recording)
        {
            base.OnKeyDown(e);
            return;
        }

        e.Handled = true;
        e.SuppressKeyPress = true;
        HandleCapturedKey(e.KeyCode, e.Control, e.Alt, e.Shift);
    }

    private static bool IsBareModifier(Keys key) =>
        key is Keys.ControlKey or Keys.LControlKey or Keys.RControlKey
            or Keys.ShiftKey or Keys.LShiftKey or Keys.RShiftKey
            or Keys.Menu or Keys.LMenu or Keys.RMenu
            or Keys.LWin or Keys.RWin;

    private void HandleCapturedKey(Keys key, bool ctrl, bool alt, bool shift)
    {
        if (IsBareModifier(key)) return;

        if (key == Keys.Escape)
        {
            CancelRecording();
            return;
        }

        uint mods = 0;
        if (ctrl) mods |= NativeMethods.MOD_CONTROL;
        if (alt) mods |= NativeMethods.MOD_ALT;
        if (shift) mods |= NativeMethods.MOD_SHIFT;

        if ((key is Keys.Back or Keys.Delete) && mods == 0)
        {
            _modifiers = 0;
            _vk = 0;
            _errorHint = null;
            CancelRecording();
            HotkeyChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        _modifiers = mods;
        _vk = (int)key;
        _errorHint = null;
        CancelRecording();
        HotkeyChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? UiTheme.Surface);

        // Main text-input shell
        var mr = MainRect;
        using (var path = UiTheme.CreateRoundedRect(new RectangleF(mr.X + 0.5f, mr.Y + 0.5f, mr.Width - 1f, mr.Height - 1f), UiTheme.RadiusMd))
        {
            Color fill = _recording ? UiTheme.SurfaceCard : (_hover ? UiTheme.ButtonFg : UiTheme.SurfaceElevated);
            Color border = _recording ? UiTheme.HairlineFocus : (_hover ? UiTheme.HairlineStrong : UiTheme.Hairline);
            using var fillBrush = new SolidBrush(fill);
            using var borderPen = new Pen(border, 1f);
            g.FillPath(fillBrush, path);
            g.DrawPath(borderPen, path);
        }

        if (_recording)
        {
            TextRenderer.DrawText(
                g, "Нажмите клавишу...", UiTheme.FontSmall,
                new Rectangle(mr.X + 8, mr.Y, mr.Width - 16, mr.Height), UiTheme.OnDark,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
        else if (_errorHint is not null)
        {
            // Small semantic red dot + monochrome label (never saturated red text on chrome)
            using var dot = new SolidBrush(UiTheme.AccentRed);
            g.FillEllipse(dot, mr.X + 10f, mr.Y + (mr.Height - 6f) / 2f, 6f, 6f);
            TextRenderer.DrawText(
                g, _errorHint, UiTheme.FontSmall,
                new Rectangle(mr.X + 20, mr.Y, mr.Width - 26, mr.Height), UiTheme.Charcoal,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
        else if (_vk == 0)
        {
            TextRenderer.DrawText(
                g, "Не назначена", UiTheme.FontSmall,
                new Rectangle(mr.X + 8, mr.Y, mr.Width - 16, mr.Height), UiTheme.Ash,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
        else
        {
            // Render individual physical Raycast keycap glyphs centered inside the box
            var tokens = GetHotkeyTokens(_modifiers, _vk);
            var widths = new float[tokens.Count];
            float totalW = 0f;
            const float gap = 4f;
            for (int i = 0; i < tokens.Count; i++)
            {
                var sz = TextRenderer.MeasureText(g, tokens[i], UiTheme.FontMonoSmall, Size.Empty, TextFormatFlags.NoPadding);
                widths[i] = Math.Max(22f, sz.Width + 12f);
                totalW += widths[i] + (i > 0 ? gap : 0f);
            }

            float curX = mr.X + Math.Max(6f, (mr.Width - totalW) / 2f);
            float kcY = mr.Y + (mr.Height - 20f) / 2f;
            for (int i = 0; i < tokens.Count; i++)
            {
                UiTheme.DrawKeycap(g, tokens[i], new RectangleF(curX, kcY, widths[i], 20f), highlighted: false);
                curX += widths[i] + gap;
            }
        }

        // Clear button
        var cr = ClearRect;
        using (var cPath = UiTheme.CreateRoundedRect(new RectangleF(cr.X + 0.5f, cr.Y + 0.5f, cr.Width - 1f, cr.Height - 1f), UiTheme.RadiusMd))
        {
            Color cFill = _clearHover ? UiTheme.ButtonFg : UiTheme.SurfaceElevated;
            Color cBorder = _clearHover ? UiTheme.HairlineStrong : UiTheme.Hairline;
            using var cb = new SolidBrush(cFill);
            using var cp = new Pen(cBorder, 1f);
            g.FillPath(cb, cPath);
            g.DrawPath(cp, cPath);
        }

        Color xCol = _vk == 0 ? UiTheme.Stone : (_clearHover ? UiTheme.OnDark : UiTheme.Mute);
        using (var xPen = new Pen(xCol, 1.35f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            int cx = cr.X + cr.Width / 2;
            int cy = cr.Y + cr.Height / 2;
            g.DrawLine(xPen, cx - 3.5f, cy - 3.5f, cx + 3.5f, cy + 3.5f);
            g.DrawLine(xPen, cx + 3.5f, cy - 3.5f, cx - 3.5f, cy + 3.5f);
        }
    }

    public static List<string> GetHotkeyTokens(uint modifiers, int vk)
    {
        var parts = new List<string>(4);
        if (vk <= 0) return parts;

        if ((modifiers & NativeMethods.MOD_CONTROL) != 0) parts.Add("Ctrl");
        if ((modifiers & NativeMethods.MOD_ALT) != 0) parts.Add("Alt");
        if ((modifiers & NativeMethods.MOD_SHIFT) != 0) parts.Add("Shift");

        var key = (Keys)vk;
        string keyName = key switch
        {
            >= Keys.D0 and <= Keys.D9 => ((char)('0' + (key - Keys.D0))).ToString(),
            >= Keys.NumPad0 and <= Keys.NumPad9 => "Num" + (key - Keys.NumPad0),
            Keys.Oemtilde => "`",
            Keys.OemMinus => "-",
            Keys.Oemplus => "=",
            Keys.OemOpenBrackets => "[",
            Keys.OemCloseBrackets => "]",
            Keys.OemPipe => "\\",
            Keys.OemSemicolon => ";",
            Keys.OemQuotes => "'",
            Keys.Oemcomma => ",",
            Keys.OemPeriod => ".",
            Keys.OemQuestion => "/",
            Keys.PageUp => "PgUp",
            Keys.PageDown => "PgDn",
            Keys.Insert => "Ins",
            Keys.Capital => "Caps",
            Keys.Scroll => "ScrLk",
            Keys.Back => "Bksp",
            Keys.Return => "Enter",
            _ => key.ToString()
        };

        parts.Add(keyName);
        return parts;
    }

    public static string FormatHotkey(uint modifiers, int vk)
    {
        var tokens = GetHotkeyTokens(modifiers, vk);
        return tokens.Count == 0 ? "Не назначена" : string.Join(" + ", tokens);
    }
}

internal sealed class CrosshairPreviewBox : Control
{
    private static readonly Color[] BgModes =
    [
        Color.FromArgb(7, 8, 10),       // Canvas dark
        Color.FromArgb(132, 118, 96),   // Mirage / Dust2 wall tone
        Color.FromArgb(196, 203, 212)   // Bright sky
    ];

    private AppSettings _settings = new();
    private int _bgIndex;

    public CrosshairPreviewBox()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
        Size = new Size(126, 126);
        Cursor = Cursors.Hand;
    }

    public void UpdateSettings(AppSettings settings)
    {
        _settings = settings.Clone();
        Invalidate();
    }

    protected override void OnClick(EventArgs e)
    {
        _bgIndex = (_bgIndex + 1) % BgModes.Length;
        Invalidate();
        base.OnClick(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? UiTheme.Surface);

        var rect = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
        using (var path = UiTheme.CreateRoundedRect(rect, UiTheme.RadiusMd))
        using (var bgBrush = new SolidBrush(BgModes[_bgIndex]))
        using (var borderPen = new Pen(UiTheme.Hairline, 1f))
        {
            g.FillPath(bgBrush, path);
            g.DrawPath(borderPen, path);
        }

        using (var guidePen = new Pen(Color.FromArgb(_bgIndex == 0 ? 18 : 26, _bgIndex == 0 ? Color.White : Color.Black), 1f))
        {
            g.DrawLine(guidePen, Width / 2, 8, Width / 2, Height - 8);
            g.DrawLine(guidePen, 8, Height / 2, Width - 8, Height / 2);
        }

        g.SmoothingMode = SmoothingMode.None;
        g.PixelOffsetMode = PixelOffsetMode.None;

        int icx = Width / 2;
        int icy = Height / 2;

        if (_settings.ShowCrosshair)
        {
            int len = _settings.CrosshairLength;
            int thick = _settings.CrosshairThickness;
            int gap = _settings.CrosshairGap;
            int halfThick = thick / 2;

            using var crossBrush = new SolidBrush(_settings.CrosshairColor);
            using var outlineBrush = new SolidBrush(Color.FromArgb(220, 0, 0, 0));

            void DrawRect(int x, int y, int w, int h)
            {
                if (_settings.CrosshairOutline)
                    g.FillRectangle(outlineBrush, x - 1, y - 1, w + 2, h + 2);
                g.FillRectangle(crossBrush, x, y, w, h);
            }

            if (len > 0)
            {
                DrawRect(icx - gap - len, icy - halfThick, len, thick);
                DrawRect(icx + gap, icy - halfThick, len, thick);
                DrawRect(icx - halfThick, icy - gap - len, thick, len);
                DrawRect(icx - halfThick, icy + gap, thick, len);
            }

            if (_settings.CrosshairDot)
            {
                DrawRect(icx - halfThick, icy - halfThick, thick, thick);
            }
        }
        else
        {
            TextRenderer.DrawText(
                g, "СКРЫТ", UiTheme.FontSmall, ClientRectangle,
                _bgIndex == 0 ? UiTheme.Ash : Color.FromArgb(65, 65, 65),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }

        string bgLabel = _bgIndex switch { 0 => "тёмный", 1 => "карта", _ => "светлый" };
        TextRenderer.DrawText(
            g, bgLabel, UiTheme.FontMonoSmall, new Rectangle(4, Height - 19, Width - 10, 15),
            _bgIndex == 0 ? UiTheme.Ash : Color.FromArgb(40, 44, 52),
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
    }
}

internal sealed class DarkComboBox : ComboBox
{
    public DarkComboBox()
    {
        DrawMode = DrawMode.OwnerDrawFixed;
        DropDownStyle = ComboBoxStyle.DropDownList;
        FlatStyle = FlatStyle.Flat;
        BackColor = UiTheme.SurfaceElevated;
        ForeColor = UiTheme.OnDark;
        Font = UiTheme.FontBody;
        ItemHeight = 22;
    }

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        if (e.Index < 0) return;

        bool selected = (e.State & DrawItemState.Selected) != 0;
        Color bg = selected ? UiTheme.ButtonFg : UiTheme.SurfaceElevated;
        using var bgBrush = new SolidBrush(bg);
        e.Graphics.FillRectangle(bgBrush, e.Bounds);

        string text = GetItemText(Items[e.Index]) ?? string.Empty;
        TextRenderer.DrawText(
            e.Graphics, text, Font,
            new Rectangle(e.Bounds.X + 8, e.Bounds.Y, e.Bounds.Width - 14, e.Bounds.Height),
            UiTheme.OnDark,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        const int WM_PAINT = 0x000F;
        if (m.Msg == WM_PAINT)
        {
            using var g = Graphics.FromHwnd(Handle);
            using var borderPen = new Pen(Focused ? UiTheme.HairlineFocus : UiTheme.Hairline, 1f);
            g.DrawRectangle(borderPen, 0, 0, Width - 1, Height - 1);

            var arrowRect = new Rectangle(Width - 24, 1, 23, Height - 2);
            using var arrowBg = new SolidBrush(UiTheme.SurfaceElevated);
            g.FillRectangle(arrowBg, arrowRect);

            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var arrowPen = new Pen(UiTheme.Mute, 1.35f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            int ax = Width - 12;
            int ay = Height / 2;
            g.DrawLine(arrowPen, ax - 3.5f, ay - 1.5f, ax, ay + 2f);
            g.DrawLine(arrowPen, ax, ay + 2f, ax + 3.5f, ay - 1.5f);
        }
    }
}
