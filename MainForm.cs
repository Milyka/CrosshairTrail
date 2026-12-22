using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Globalization;
using Microsoft.Win32;

namespace CrosshairTrailOverlay;

public sealed class MainForm : Form
{
    private readonly AppSettings _settings;
    private readonly TrailEngine _engine;
    private readonly OverlayForm _overlay;
    private readonly RawInputListener _rawInput;
    private readonly uint _showMenuMessageId;
    private readonly Icon _appIcon;
    private readonly NotifyIcon _trayIcon;
    private readonly ToolStripMenuItem _trayToggleItem;
    private readonly System.Windows.Forms.Timer _saveDebounceTimer;
    private readonly System.Windows.Forms.Timer _resetConfirmTimer;

    private bool _isExiting;
    private bool _cleanedUp;
    private bool _syncingUi;
    private bool _resetArmed;

    // Navigation & pages
    private readonly NavRailButton[] _navButtons = new NavRailButton[4];
    private readonly Panel[] _pages = new Panel[4];

    // Sidebar & Raycast bottom action bar
    private Panel _statusDot = null!;
    private FlatToggle _masterOverlayToggle = null!;
    private Panel _actionBar = null!;

    // Page 1: Trail
    private FlatToggle _trailEnabledToggle = null!;
    private ColorPickerRow _trailColorRow = null!;
    private FlatSlider _durationSlider = null!;
    private FlatSlider _scaleSlider = null!;
    private FlatSlider _radiusSlider = null!;
    private FlatSlider _thicknessSlider = null!;
    private FlatSlider _glowSlider = null!;

    // Page 2: Crosshair
    private CrosshairPreviewBox _crosshairPreview = null!;
    private FlatToggle _showCrosshairToggle = null!;
    private FlatToggle _crosshairDotToggle = null!;
    private FlatToggle _crosshairOutlineToggle = null!;
    private ColorPickerRow _crosshairColorRow = null!;
    private FlatSlider _crossLenSlider = null!;
    private FlatSlider _crossThickSlider = null!;
    private FlatSlider _crossGapSlider = null!;

    // Page 3: CS2 & Display
    private FlatToggle _onlyCs2Toggle = null!;
    private FlatToggle _stretched43Toggle = null!;
    private FlatSlider _sensSlider = null!;
    private FlatSlider _myawSlider = null!;
    private FlatSlider _vertScaleSlider = null!;
    private FlatSlider _fpsSlider = null!;
    private readonly List<(int Fps, RaycastButton Btn)> _fpsPresetButtons = [];
    private DarkComboBox _monitorCombo = null!;

    // Page 4: Hotkeys & General
    private HotkeyRecorder _hkOverlay = null!;
    private HotkeyRecorder _hkTrail = null!;
    private HotkeyRecorder _hkCrosshair = null!;
    private HotkeyRecorder _hkMenu = null!;
    private FlatToggle _minToTrayToggle = null!;
    private RaycastButton _resetButton = null!;

    public MainForm(
        AppSettings settings,
        TrailEngine engine,
        OverlayForm overlay,
        RawInputListener rawInput,
        uint showMenuMessageId)
    {
        _settings = settings;
        _engine = engine;
        _overlay = overlay;
        _rawInput = rawInput;
        _showMenuMessageId = showMenuMessageId;
        _appIcon = AppIconFactory.CreateAppIcon();

        Text = "Crosshair Trail";
        Icon = _appIcon;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(808, 568);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = UiTheme.Canvas;
        ForeColor = UiTheme.Ink;
        Font = UiTheme.FontBody;
        DoubleBuffered = true;

        _saveDebounceTimer = new System.Windows.Forms.Timer { Interval = 250 };
        _saveDebounceTimer.Tick += (_, _) =>
        {
            _saveDebounceTimer.Stop();
            _settings.Save();
        };

        _resetConfirmTimer = new System.Windows.Forms.Timer { Interval = 3000 };
        _resetConfirmTimer.Tick += (_, _) => DisarmResetButton();

        // System Tray with dark Raycast surface renderer
        var trayMenu = new ContextMenuStrip
        {
            Renderer = new RaycastMenuRenderer(),
            ShowImageMargin = false,
            BackColor = UiTheme.Surface,
            ForeColor = UiTheme.OnDark,
            Font = UiTheme.FontBody
        };

        var openItem = new ToolStripMenuItem("Открыть меню") { Font = UiTheme.FontBodyStrong };
        openItem.Click += (_, _) => ShowAndFocus();

        _trayToggleItem = new ToolStripMenuItem();
        _trayToggleItem.Click += (_, _) => ToggleOverlayFromHotkey();

        var exitItem = new ToolStripMenuItem("Выход");
        exitItem.Click += (_, _) => ExitApplication();

        trayMenu.Items.Add(openItem);
        trayMenu.Items.Add(_trayToggleItem);
        trayMenu.Items.Add(new ToolStripSeparator());
        trayMenu.Items.Add(exitItem);

        _trayIcon = new NotifyIcon
        {
            Icon = _appIcon,
            Text = "Crosshair Trail",
            ContextMenuStrip = trayMenu,
            Visible = true
        };
        _trayIcon.DoubleClick += (_, _) => ShowAndFocus();

        BuildLayout();
        RegisterAllHotkeys();
        SyncControlsFromSettings();
        SelectPage(0);

        _rawInput.HotkeyPressed += OnGlobalHotkeyPressed;
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        UiTheme.ApplyDarkTitleBar(Handle);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        // Keyboard-first tab navigation (Ctrl+1..4) unless recording a hotkey or typing in a TextBox
        if ((keyData & Keys.Control) != 0 && (keyData & (Keys.Alt | Keys.Shift)) == 0
            && ActiveControl is not TextBox
            && !(ActiveControl is HotkeyRecorder rec && rec.IsRecording))
        {
            var code = keyData & Keys.KeyCode;
            if (code is >= Keys.D1 and <= Keys.D4)
            {
                SelectPage((int)(code - Keys.D1));
                return true;
            }
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void WndProc(ref Message m)
    {
        if (_showMenuMessageId != 0 && m.Msg == (int)_showMenuMessageId)
        {
            ShowAndFocus();
            return;
        }
        base.WndProc(ref m);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_isExiting && e.CloseReason == CloseReason.UserClosing && _settings.MinimizeToTrayOnClose)
        {
            e.Cancel = true;
            Hide();
            return;
        }

        PerformCleanShutdown();
        base.OnFormClosing(e);
    }

    public void ShowAndFocus()
    {
        if (!Visible) Show();
        if (WindowState == FormWindowState.Minimized)
            WindowState = FormWindowState.Normal;
        Activate();
        BringToFront();
    }

    private void ExitApplication()
    {
        _isExiting = true;
        Close();
    }

    private void PerformCleanShutdown()
    {
        if (_cleanedUp) return;
        _cleanedUp = true;
        _isExiting = true;
        _saveDebounceTimer.Stop();
        _resetConfirmTimer.Stop();
        _settings.Save();

        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        _rawInput.HotkeyPressed -= OnGlobalHotkeyPressed;

        _overlay.StopRenderThread(250);
        if (!_overlay.IsDisposed)
            _overlay.Dispose();

        _rawInput.Dispose();

        _trayIcon.Visible = false;
        _trayIcon.Dispose();
    }

    private void BuildLayout()
    {
        // Left Sidebar on pure Raycast Canvas (#07080a) with 1px Hairline (#242728)
        var sidebar = new Panel
        {
            Dock = DockStyle.Left,
            Width = 212,
            BackColor = UiTheme.Canvas
        };
        sidebar.Paint += (_, e) =>
        {
            using var pen = new Pen(UiTheme.Hairline, 1f);
            e.Graphics.DrawLine(pen, sidebar.Width - 1, 0, sidebar.Width - 1, sidebar.Height);
        };

        // Signature Raycast Hero Stripe Band — three diagonal red stripes ONCE at the top brand header
        var brandPanel = new Panel
        {
            Location = new Point(0, 0),
            Size = new Size(211, 74),
            BackColor = UiTheme.Canvas
        };
        brandPanel.Paint += (_, e) =>
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(UiTheme.Canvas);

            // Signature 3 diagonal red stripes (#ff5757 -> #a1131a), restrained & fading cleanly into canvas
            using (var stripeBrush = new LinearGradientBrush(
                new PointF(50, -2), new PointF(212, 76),
                Color.FromArgb(46, UiTheme.HeroStripeStart),
                Color.FromArgb(0, UiTheme.HeroStripeEnd)) { WrapMode = WrapMode.TileFlipXY })
            {
                g.FillPolygon(stripeBrush, [new PointF(108, 0), new PointF(132, 0), new PointF(84, 73), new PointF(60, 73)]);
                g.FillPolygon(stripeBrush, [new PointF(146, 0), new PointF(170, 0), new PointF(122, 73), new PointF(98, 73)]);
                g.FillPolygon(stripeBrush, [new PointF(184, 0), new PointF(208, 0), new PointF(160, 73), new PointF(136, 73)]);
            }

            using (var linePen = new Pen(UiTheme.Hairline, 1f))
                g.DrawLine(linePen, 0, 73, 211, 73);

            // 28x28 app-icon-tile ({colors.surface-card}, {rounded.sm} 6px)
            var iconRect = new RectangleF(16, 22, 28, 28);
            using (var iconPath = UiTheme.CreateRoundedRect(iconRect, UiTheme.RadiusSm))
            using (var iconFill = new SolidBrush(UiTheme.SurfaceCard))
            using (var iconBorder = new Pen(UiTheme.Hairline, 1f))
            {
                g.FillPath(iconFill, iconPath);
                g.DrawPath(iconBorder, iconPath);
            }
            using (var crossPen = new Pen(UiTheme.Primary, 1.45f))
            {
                float cx = 30f, cy = 36f;
                g.DrawLine(crossPen, cx, cy - 6.5f, cx, cy - 2.5f);
                g.DrawLine(crossPen, cx, cy + 2.5f, cx, cy + 6.5f);
                g.DrawLine(crossPen, cx - 6.5f, cy, cx - 2.5f, cy);
                g.DrawLine(crossPen, cx + 2.5f, cy, cx + 6.5f, cy);
            }
            using (var trailPen = new Pen(UiTheme.AccentRed, 1.35f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                g.DrawBezier(trailPen, 23f, 43f, 26f, 41f, 28f, 38f, 30f, 36f);
            }

            TextRenderer.DrawText(g, "Crosshair Trail", UiTheme.FontBrand, new Point(52, 19), UiTheme.Ink);

            // Raycast badge-pro chip ({colors.surface-elevated}, {rounded.xs} 4px)
            var badgeRect = new RectangleF(53, 40, 42, 17);
            using (var bPath = UiTheme.CreateRoundedRect(badgeRect, UiTheme.RadiusXs))
            using (var bFill = new SolidBrush(UiTheme.SurfaceElevated))
            using (var bBorder = new Pen(UiTheme.Hairline, 1f))
            {
                g.FillPath(bFill, bPath);
                g.DrawPath(bBorder, bPath);
            }
            TextRenderer.DrawText(g, "v1.3.1", UiTheme.FontMonoSmall, Rectangle.Round(badgeRect), UiTheme.Mute,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            TextRenderer.DrawText(g, "CS2", UiTheme.FontCaption, new Point(101, 42), UiTheme.Ash);
        };
        sidebar.Controls.Add(brandPanel);

        var navSectionLabel = new Label
        {
            Text = "РАЗДЕЛЫ",
            Location = new Point(16, 86),
            AutoSize = true,
            Font = UiTheme.FontCaption,
            ForeColor = UiTheme.Ash,
            BackColor = Color.Transparent
        };
        sidebar.Controls.Add(navSectionLabel);

        // 4 Command-Palette navigation rows
        (string Title, NavIconKind Icon, string Shortcut)[] navItems =
        [
            ("Шлейф", NavIconKind.Trail, "1"),
            ("Прицел", NavIconKind.Crosshair, "2"),
            ("CS2 и экран", NavIconKind.Display, "3"),
            ("Клавиши", NavIconKind.Hotkeys, "4")
        ];

        for (int i = 0; i < navItems.Length; i++)
        {
            int idx = i;
            var btn = new NavRailButton
            {
                Text = navItems[i].Title,
                IconKind = navItems[i].Icon,
                ShortcutKey = navItems[i].Shortcut,
                Location = new Point(12, 108 + i * 42),
                Size = new Size(187, 38)
            };
            btn.Click += (_, _) => SelectPage(idx);
            sidebar.Controls.Add(btn);
            _navButtons[i] = btn;
        }

        // Sidebar footer: master overlay toggle + scarce primary white CTA ("Свернуть в трей") + quiet exit
        var footer = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 128,
            BackColor = UiTheme.Canvas
        };
        footer.Paint += (_, e) =>
        {
            using var pen = new Pen(UiTheme.Hairline, 1f);
            e.Graphics.DrawLine(pen, 0, 0, footer.Width - 1, 0);
            e.Graphics.DrawLine(pen, footer.Width - 1, 0, footer.Width - 1, footer.Height);
        };

        _statusDot = new Panel
        {
            Location = new Point(16, 22),
            Size = new Size(8, 8),
            BackColor = UiTheme.Canvas
        };
        _statusDot.Paint += (_, e) =>
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var brush = new SolidBrush(_settings.OverlayEnabled ? UiTheme.AccentGreen : UiTheme.Stone);
            e.Graphics.FillEllipse(brush, 0, 0, 7, 7);
        };
        footer.Controls.Add(_statusDot);

        var overlayLbl = new Label
        {
            Text = "Оверлей",
            Location = new Point(30, 16),
            AutoSize = true,
            Font = UiTheme.FontBodyStrong,
            ForeColor = UiTheme.Ink,
            BackColor = Color.Transparent
        };
        footer.Controls.Add(overlayLbl);

        _masterOverlayToggle = new FlatToggle
        {
            Location = new Point(158, 16)
        };
        _masterOverlayToggle.CheckedChanged += (_, _) =>
        {
            if (_syncingUi) return;
            _settings.OverlayEnabled = _masterOverlayToggle.Checked;
            if (!_settings.OverlayEnabled) _engine.Clear();
            ApplyLive(saveImmediate: true);
            UpdateStatusVisuals();
        };
        footer.Controls.Add(_masterOverlayToggle);

        // The ONE primary white CTA pill in the viewport ({component.button-primary})
        var trayBtn = new RaycastButton
        {
            Text = "Свернуть в трей",
            Variant = RaycastButtonVariant.Primary,
            Location = new Point(14, 48),
            Size = new Size(182, 34)
        };
        trayBtn.Click += (_, _) => Hide();
        footer.Controls.Add(trayBtn);

        var exitBtn = new RaycastButton
        {
            Text = "Выход",
            Variant = RaycastButtonVariant.Tertiary,
            Location = new Point(14, 88),
            Size = new Size(182, 28),
            Font = UiTheme.FontSmall
        };
        exitBtn.Click += (_, _) => ExitApplication();
        footer.Controls.Add(exitBtn);

        sidebar.Controls.Add(footer);

        // Right column: page content + Raycast command-palette bottom action bar
        var rightHost = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = UiTheme.Canvas
        };

        _actionBar = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 38,
            BackColor = UiTheme.Surface
        };
        _actionBar.Paint += PaintActionBar;

        var pageHost = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = UiTheme.Canvas
        };

        _pages[0] = BuildTrailPage();
        _pages[1] = BuildCrosshairPage();
        _pages[2] = BuildCs2Page();
        _pages[3] = BuildHotkeysPage();

        foreach (var page in _pages)
        {
            page.Dock = DockStyle.Fill;
            page.Visible = false;
            pageHost.Controls.Add(page);
        }

        rightHost.Controls.Add(pageHost);
        rightHost.Controls.Add(_actionBar);

        Controls.Add(rightHost);
        Controls.Add(sidebar);
    }

    private void PaintActionBar(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(UiTheme.Surface);

        using (var topLine = new Pen(UiTheme.Hairline, 1f))
            g.DrawLine(topLine, 0, 0, _actionBar.Width, 0);

        // Left: Live status + active mode badges
        using (var dotBrush = new SolidBrush(_settings.OverlayEnabled ? UiTheme.AccentGreen : UiTheme.Stone))
            g.FillEllipse(dotBrush, 20f, 15.5f, 7f, 7f);

        string statusText = _settings.OverlayEnabled ? "Оверлей активен" : "Оверлей выключен";
        var statusRect = new Rectangle(34, 0, 128, _actionBar.Height);
        TextRenderer.DrawText(g, statusText, UiTheme.FontSmall, statusRect,
            _settings.OverlayEnabled ? UiTheme.Charcoal : UiTheme.Ash,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter);

        int badgeX = 160;
        // Neutral FPS badge-pro chip
        string fpsTag = $"{_settings.TargetFps} FPS";
        var fpsSz = TextRenderer.MeasureText(g, fpsTag, UiTheme.FontMonoSmall, Size.Empty, TextFormatFlags.NoPadding);
        var fpsRect = new RectangleF(badgeX, 10f, fpsSz.Width + 12f, 18f);
        using (var fp = UiTheme.CreateRoundedRect(fpsRect, UiTheme.RadiusXs))
        using (var ff = new SolidBrush(UiTheme.SurfaceElevated))
        using (var fb = new Pen(UiTheme.Hairline, 1f))
        {
            g.FillPath(ff, fp);
            g.DrawPath(fb, fp);
        }
        TextRenderer.DrawText(g, fpsTag, UiTheme.FontMonoSmall, Rectangle.Round(fpsRect), UiTheme.Mute,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        badgeX += (int)fpsRect.Width + 8;

        // Soft info badge when OnlyInCs2 is active ({component.badge-info-soft})
        if (_settings.OnlyInCs2)
        {
            const string cs2Tag = "Только CS2";
            var cSz = TextRenderer.MeasureText(g, cs2Tag, UiTheme.FontCaption, Size.Empty, TextFormatFlags.NoPadding);
            var cRect = new RectangleF(badgeX, 10f, cSz.Width + 14f, 18f);
            using var cp = UiTheme.CreateRoundedRect(cRect, UiTheme.RadiusXs);
            using var cf = new SolidBrush(UiTheme.AccentBlueSoft);
            g.FillPath(cf, cp);
            TextRenderer.DrawText(g, cs2Tag, UiTheme.FontCaption, Rectangle.Round(cRect), UiTheme.AccentBlue,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }

        // Right: Raycast physical keycap hint cluster
        float rx = _actionBar.Width - 20f;
        var tabKeys = new[] { "1–4", "Ctrl" };
        foreach (string tk in tabKeys)
        {
            var sz = TextRenderer.MeasureText(g, tk, UiTheme.FontMonoSmall, Size.Empty, TextFormatFlags.NoPadding);
            float w = Math.Max(22f, sz.Width + 10f);
            rx -= w;
            UiTheme.DrawKeycap(g, tk, new RectangleF(rx, 9f, w, 20f));
            rx -= 4f;
        }
        var tabsLblSz = TextRenderer.MeasureText(g, "Вкладки", UiTheme.FontCaption, Size.Empty, TextFormatFlags.NoPadding);
        rx -= tabsLblSz.Width + 4f;
        TextRenderer.DrawText(g, "Вкладки", UiTheme.FontCaption, new Rectangle((int)rx, 0, tabsLblSz.Width + 2, _actionBar.Height),
            UiTheme.Ash, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);

        rx -= 14f;
        using (var sepPen = new Pen(UiTheme.Hairline, 1f))
            g.DrawLine(sepPen, rx, 11f, rx, 27f);
        rx -= 14f;

        var ovTokens = HotkeyRecorder.GetHotkeyTokens(_settings.ToggleHotkeyModifiers, _settings.ToggleHotkeyVk);
        if (ovTokens.Count > 0)
        {
            for (int i = ovTokens.Count - 1; i >= 0; i--)
            {
                var sz = TextRenderer.MeasureText(g, ovTokens[i], UiTheme.FontMonoSmall, Size.Empty, TextFormatFlags.NoPadding);
                float w = Math.Max(22f, sz.Width + 10f);
                rx -= w;
                UiTheme.DrawKeycap(g, ovTokens[i], new RectangleF(rx, 9f, w, 20f));
                rx -= 4f;
            }
            var ovLblSz = TextRenderer.MeasureText(g, "Оверлей", UiTheme.FontCaption, Size.Empty, TextFormatFlags.NoPadding);
            rx -= ovLblSz.Width + 4f;
            TextRenderer.DrawText(g, "Оверлей", UiTheme.FontCaption, new Rectangle((int)rx, 0, ovLblSz.Width + 2, _actionBar.Height),
                UiTheme.Ash, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
        }
    }

    private Panel CreatePageShell(string title, string subtitle)
    {
        var page = new Panel { BackColor = UiTheme.Canvas };

        var titleLbl = new Label
        {
            Text = title,
            Location = new Point(24, 18),
            AutoSize = true,
            Font = UiTheme.FontHeading,
            ForeColor = UiTheme.Ink
        };
        var subLbl = new Label
        {
            Text = subtitle,
            Location = new Point(25, 46),
            AutoSize = true,
            MaximumSize = new Size(548, 0),
            Font = UiTheme.FontSmall,
            ForeColor = UiTheme.Mute
        };
        page.Controls.Add(titleLbl);
        page.Controls.Add(subLbl);

        return page;
    }

    private static Label CreateRowLabel(string text, int x, int y)
    {
        return new Label
        {
            Text = text,
            Location = new Point(x, y),
            AutoSize = true,
            Font = UiTheme.FontBody,
            ForeColor = UiTheme.Charcoal,
            BackColor = Color.Transparent
        };
    }

    private static Panel CreateSoftDivider(int y, int width)
    {
        return new Panel
        {
            Location = new Point(16, y),
            Size = new Size(width - 32, 1),
            BackColor = Color.FromArgb(26, 28, 29) // crisp hairline-soft blend over #0d0d0d
        };
    }

    private Panel BuildTrailPage()
    {
        var page = CreatePageShell("Шлейф мыши", "Траектория движения прицела в реальном времени поверх CS2");
        const int cardX = 24;
        const int cardW = 548;

        // Card 1: Toggle & Color
        var card1 = new SurfacePanel { Location = new Point(cardX, 80), Size = new Size(cardW, 98) };
        card1.Controls.Add(CreateRowLabel("Включить шлейф", 16, 15));
        _trailEnabledToggle = new FlatToggle { Location = new Point(cardW - 52, 14) };
        _trailEnabledToggle.CheckedChanged += (_, _) =>
        {
            if (_syncingUi) return;
            _settings.TrailEnabled = _trailEnabledToggle.Checked;
            if (!_settings.TrailEnabled) _engine.Clear();
            ApplyLive(saveImmediate: true);
        };
        card1.Controls.Add(_trailEnabledToggle);

        card1.Controls.Add(CreateSoftDivider(48, cardW));

        card1.Controls.Add(CreateRowLabel("Цвет линии", 16, 61));
        _trailColorRow = new ColorPickerRow { Location = new Point(cardW - 370, 57) };
        _trailColorRow.ColorChanged += (_, _) =>
        {
            if (_syncingUi) return;
            _settings.TrailColor = _trailColorRow.SelectedColor;
            ApplyLive(saveImmediate: false);
        };
        card1.Controls.Add(_trailColorRow);
        page.Controls.Add(card1);

        // Card 2: Sliders
        var card2 = new SurfacePanel { Location = new Point(cardX, 192), Size = new Size(cardW, 242) };

        _durationSlider = AddSliderRow(card2, "Длительность", 14, cardW, 30, 3000, 10,
            v => $"{v:0} мс",
            v => { _settings.TrailDurationMs = (float)v; ApplyLive(false); });

        _scaleSlider = AddSliderRow(card2, "Масштаб длины", 59, cardW, 0.1, 8.0, 0.05,
            v => $"{v.ToString("0.00", CultureInfo.InvariantCulture)}×",
            v => { _settings.TrailScaleMultiplier = (float)v; ApplyLive(false); });

        _radiusSlider = AddSliderRow(card2, "Макс. радиус", 104, cardW, 50, 3000, 10,
            v => $"{v:0} px",
            v => { _settings.MaxTrailRadiusPx = (int)Math.Round(v); ApplyLive(false); });

        _thicknessSlider = AddSliderRow(card2, "Толщина линии", 149, cardW, 0.5, 12.0, 0.1,
            v => $"{v.ToString("0.0", CultureInfo.InvariantCulture)} px",
            v => { _settings.TrailThickness = (float)v; ApplyLive(false); });

        _glowSlider = AddSliderRow(card2, "Свечение", 194, cardW, 0, 100, 1,
            v => $"{v:0}%",
            v => { _settings.TrailGlowIntensity = (float)(v / 100.0); ApplyLive(false); });

        page.Controls.Add(card2);

        var tip = new Label
        {
            Text = "Клик по числу справа от ползунка — ввод точного значения с клавиатуры.",
            Location = new Point(cardX + 2, 448),
            AutoSize = true,
            MaximumSize = new Size(cardW, 0),
            Font = UiTheme.FontSmall,
            ForeColor = UiTheme.Ash
        };
        page.Controls.Add(tip);

        return page;
    }

    private Panel BuildCrosshairPage()
    {
        var page = CreatePageShell("Прицел оверлея", "Отдельный прицел поверх игры — можно выключить и оставить только шлейф");
        const int cardX = 24;
        const int cardW = 548;

        // Card 1: Live 1:1 preview + toggles
        var card1 = new SurfacePanel { Location = new Point(cardX, 80), Size = new Size(cardW, 154) };

        _crosshairPreview = new CrosshairPreviewBox { Location = new Point(16, 14) };
        card1.Controls.Add(_crosshairPreview);

        card1.Controls.Add(CreateRowLabel("Показывать прицел", 160, 17));
        _showCrosshairToggle = new FlatToggle { Location = new Point(cardW - 52, 15) };
        _showCrosshairToggle.CheckedChanged += (_, _) =>
        {
            if (_syncingUi) return;
            _settings.ShowCrosshair = _showCrosshairToggle.Checked;
            ApplyLive(saveImmediate: true);
        };
        card1.Controls.Add(_showCrosshairToggle);

        card1.Controls.Add(CreateRowLabel("Точка в центре", 160, 51));
        _crosshairDotToggle = new FlatToggle { Location = new Point(cardW - 52, 49) };
        _crosshairDotToggle.CheckedChanged += (_, _) =>
        {
            if (_syncingUi) return;
            _settings.CrosshairDot = _crosshairDotToggle.Checked;
            ApplyLive(saveImmediate: true);
        };
        card1.Controls.Add(_crosshairDotToggle);

        card1.Controls.Add(CreateRowLabel("Тёмная обводка (1 px)", 160, 85));
        _crosshairOutlineToggle = new FlatToggle { Location = new Point(cardW - 52, 83) };
        _crosshairOutlineToggle.CheckedChanged += (_, _) =>
        {
            if (_syncingUi) return;
            _settings.CrosshairOutline = _crosshairOutlineToggle.Checked;
            ApplyLive(saveImmediate: true);
        };
        card1.Controls.Add(_crosshairOutlineToggle);

        var syncColorBtn = new RaycastButton
        {
            Text = "Взять цвет шлейфа",
            Variant = RaycastButtonVariant.Tertiary,
            Location = new Point(cardW - 150, 114),
            Size = new Size(134, 26),
            Font = UiTheme.FontSmall
        };
        syncColorBtn.Click += (_, _) =>
        {
            _settings.CrosshairColor = _settings.TrailColor;
            _crosshairColorRow.SetColorSilent(_settings.CrosshairColor);
            ApplyLive(saveImmediate: true);
        };
        card1.Controls.Add(syncColorBtn);

        var previewHint = new Label
        {
            Text = "Клик по превью меняет фон",
            Location = new Point(160, 119),
            AutoSize = true,
            Font = UiTheme.FontSmall,
            ForeColor = UiTheme.Ash
        };
        card1.Controls.Add(previewHint);
        page.Controls.Add(card1);

        // Card 2: Crosshair color
        var card2 = new SurfacePanel { Location = new Point(cardX, 248), Size = new Size(cardW, 56) };
        card2.Controls.Add(CreateRowLabel("Цвет прицела", 16, 19));
        _crosshairColorRow = new ColorPickerRow { Location = new Point(cardW - 370, 14) };
        _crosshairColorRow.ColorChanged += (_, _) =>
        {
            if (_syncingUi) return;
            _settings.CrosshairColor = _crosshairColorRow.SelectedColor;
            ApplyLive(saveImmediate: false);
        };
        card2.Controls.Add(_crosshairColorRow);
        page.Controls.Add(card2);

        // Card 3: Crosshair geometry sliders
        var card3 = new SurfacePanel { Location = new Point(cardX, 318), Size = new Size(cardW, 152) };

        _crossLenSlider = AddSliderRow(card3, "Длина лучей", 14, cardW, 0, 40, 1,
            v => $"{v:0} px",
            v => { _settings.CrosshairLength = (int)Math.Round(v); ApplyLive(false); });

        _crossThickSlider = AddSliderRow(card3, "Толщина", 59, cardW, 1, 10, 1,
            v => $"{v:0} px",
            v => { _settings.CrosshairThickness = (int)Math.Round(v); ApplyLive(false); });

        _crossGapSlider = AddSliderRow(card3, "Зазор от центра", 104, cardW, -10, 30, 1,
            v => $"{v:0} px",
            v => { _settings.CrosshairGap = (int)Math.Round(v); ApplyLive(false); });

        page.Controls.Add(card3);
        return page;
    }

    private Panel BuildCs2Page()
    {
        var page = CreatePageShell("CS2 и экран", "Калибровка чувствительности, частота кадров и выбор монитора");
        const int cardX = 24;
        const int cardW = 548;

        // Card 1: CS2 visibility & 4:3
        var card1 = new SurfacePanel { Location = new Point(cardX, 80), Size = new Size(cardW, 94) };
        card1.Controls.Add(CreateRowLabel("Показывать только когда активна CS2 (cs2.exe)", 16, 15));
        _onlyCs2Toggle = new FlatToggle { Location = new Point(cardW - 52, 13) };
        _onlyCs2Toggle.CheckedChanged += (_, _) =>
        {
            if (_syncingUi) return;
            _settings.OnlyInCs2 = _onlyCs2Toggle.Checked;
            ApplyLive(saveImmediate: true);
            UpdateStatusVisuals();
        };
        card1.Controls.Add(_onlyCs2Toggle);

        card1.Controls.Add(CreateSoftDivider(47, cardW));

        card1.Controls.Add(CreateRowLabel("Режим 4:3 растянутое (Stretched)", 16, 59));
        _stretched43Toggle = new FlatToggle { Location = new Point(cardW - 52, 57) };
        _stretched43Toggle.CheckedChanged += (_, _) =>
        {
            if (_syncingUi) return;
            _settings.Stretched4By3 = _stretched43Toggle.Checked;
            ApplyLive(saveImmediate: true);
        };
        card1.Controls.Add(_stretched43Toggle);
        page.Controls.Add(card1);

        // Card 2: CS2 sensitivity sliders
        var card2 = new SurfacePanel { Location = new Point(cardX, 188), Size = new Size(cardW, 152) };

        _sensSlider = AddSliderRow(card2, "Сенса в CS2", 14, cardW, 0.05, 20.0, 0.05,
            v => v.ToString("0.00", CultureInfo.InvariantCulture),
            v => { _settings.Cs2Sensitivity = (float)v; ApplyLive(false); });

        _myawSlider = AddSliderRow(card2, "Параметр m_yaw", 59, cardW, 0.005, 0.100, 0.0005,
            v => v.ToString("0.0000", CultureInfo.InvariantCulture),
            v => { _settings.MYaw = (float)v; ApplyLive(false); });

        _vertScaleSlider = AddSliderRow(card2, "Вертикальный масштаб", 104, cardW, 0.2, 2.0, 0.05,
            v => $"{v.ToString("0.00", CultureInfo.InvariantCulture)}×",
            v => { _settings.VerticalScale = (float)v; ApplyLive(false); });

        page.Controls.Add(card2);

        // Card 3: FPS (with Raycast pill-tab chips) & Monitor
        var card3 = new SurfacePanel { Location = new Point(cardX, 354), Size = new Size(cardW, 144) };

        _fpsSlider = AddSliderRow(card3, "Частота оверлея", 14, cardW, 30, 360, 1,
            v => $"{v:0} FPS",
            v =>
            {
                _settings.TargetFps = (int)Math.Round(v);
                SyncFpsPresetPills();
                ApplyLive(false);
                UpdateStatusVisuals();
            });

        int[] fpsPresets = [60, 120, 144, 240, 360];
        int fx = 220;
        foreach (int preset in fpsPresets)
        {
            int target = preset;
            var btn = new RaycastButton
            {
                Text = target.ToString(CultureInfo.InvariantCulture),
                Variant = RaycastButtonVariant.PillTab,
                Location = new Point(fx, 49),
                Size = new Size(50, 24),
                Font = UiTheme.FontMonoSmall
            };
            btn.Click += (_, _) =>
            {
                _settings.TargetFps = target;
                _fpsSlider.SetValueSilent(target);
                SyncFpsPresetPills();
                ApplyLive(saveImmediate: true);
                UpdateStatusVisuals();
            };
            card3.Controls.Add(btn);
            _fpsPresetButtons.Add((target, btn));
            fx += 56;
        }

        card3.Controls.Add(CreateSoftDivider(86, cardW));

        card3.Controls.Add(CreateRowLabel("Монитор", 16, 102));
        _monitorCombo = new DarkComboBox
        {
            Location = new Point(220, 98),
            Size = new Size(cardW - 236, 26)
        };
        _monitorCombo.SelectedIndexChanged += (_, _) =>
        {
            if (_syncingUi || _monitorCombo.SelectedIndex < 0) return;
            _settings.MonitorIndex = _monitorCombo.SelectedIndex;
            ApplyLive(saveImmediate: true);
        };
        PopulateMonitors();
        card3.Controls.Add(_monitorCombo);

        page.Controls.Add(card3);
        return page;
    }

    private Panel BuildHotkeysPage()
    {
        var page = CreatePageShell("Клавиши и общие", "Глобальные горячие клавиши работают поверх полноэкранного режима в окне");
        const int cardX = 24;
        const int cardW = 548;

        // Card 1: Hotkeys
        var card1 = new SurfacePanel { Location = new Point(cardX, 80), Size = new Size(cardW, 218) };

        _hkOverlay = AddHotkeyRow(card1, "Вкл / выкл весь оверлей", 14, cardW, HotkeySlot.ToggleOverlay);
        _hkTrail = AddHotkeyRow(card1, "Вкл / выкл только шлейф", 58, cardW, HotkeySlot.ToggleTrail);
        _hkCrosshair = AddHotkeyRow(card1, "Вкл / выкл только прицел", 102, cardW, HotkeySlot.ToggleCrosshair);
        _hkMenu = AddHotkeyRow(card1, "Показать / скрыть меню", 146, cardW, HotkeySlot.ToggleMenu);

        var hint = new Label
        {
            Text = "Клик по полю + клавиша (Ctrl/Alt/Shift). Esc — отмена, × — очистить.",
            Location = new Point(16, 187),
            AutoSize = true,
            MaximumSize = new Size(cardW - 32, 0),
            Font = UiTheme.FontSmall,
            ForeColor = UiTheme.Ash
        };
        card1.Controls.Add(hint);
        page.Controls.Add(card1);

        // Card 2: App behavior & Reset
        var card2 = new SurfacePanel { Location = new Point(cardX, 312), Size = new Size(cardW, 108) };

        card2.Controls.Add(CreateRowLabel("Сворачивать в трей при нажатии на крестик (×)", 16, 15));
        _minToTrayToggle = new FlatToggle { Location = new Point(cardW - 52, 13) };
        _minToTrayToggle.CheckedChanged += (_, _) =>
        {
            if (_syncingUi) return;
            _settings.MinimizeToTrayOnClose = _minToTrayToggle.Checked;
            ApplyLive(saveImmediate: true);
        };
        card2.Controls.Add(_minToTrayToggle);

        card2.Controls.Add(CreateSoftDivider(48, cardW));

        var openFolderBtn = new RaycastButton
        {
            Text = "Папка настроек",
            Variant = RaycastButtonVariant.Tertiary,
            Location = new Point(16, 61),
            Size = new Size(140, 32)
        };
        openFolderBtn.Click += (_, _) => OpenConfigFolder();
        card2.Controls.Add(openFolderBtn);

        _resetButton = new RaycastButton
        {
            Text = "Сбросить настройки",
            Variant = RaycastButtonVariant.Outline,
            Location = new Point(cardW - 186, 61),
            Size = new Size(170, 32)
        };
        _resetButton.Click += (_, _) => HandleResetClick();
        card2.Controls.Add(_resetButton);

        page.Controls.Add(card2);

        var cs2Note = new Label
        {
            Text = "В CS2 используйте режим отображения «На весь экран в окне» (Borderless Windowed).",
            Location = new Point(cardX + 2, 434),
            AutoSize = true,
            MaximumSize = new Size(cardW, 0),
            Font = UiTheme.FontSmall,
            ForeColor = UiTheme.Ash
        };
        page.Controls.Add(cs2Note);

        return page;
    }

    private FlatSlider AddSliderRow(
        Control parent,
        string label,
        int y,
        int cardWidth,
        double min,
        double max,
        double step,
        Func<double, string> formatter,
        Action<double> onChanged)
    {
        parent.Controls.Add(CreateRowLabel(label, 16, y + 5));
        var slider = new FlatSlider
        {
            Location = new Point(220, y),
            Size = new Size(cardWidth - 236, 28),
            Minimum = min,
            Maximum = max,
            Step = step,
            ValueFormatter = formatter
        };
        slider.ValueChanged += (_, _) =>
        {
            if (_syncingUi) return;
            onChanged(slider.Value);
        };
        parent.Controls.Add(slider);
        return slider;
    }

    private HotkeyRecorder AddHotkeyRow(Control parent, string label, int y, int cardWidth, HotkeySlot slot)
    {
        parent.Controls.Add(CreateRowLabel(label, 16, y + 6));
        var recorder = new HotkeyRecorder
        {
            Location = new Point(cardWidth - 232, y),
            Size = new Size(216, 30)
        };
        recorder.RecordingStateChanged += isRecording =>
        {
            if (isRecording)
            {
                foreach (var other in new[] { _hkOverlay, _hkTrail, _hkCrosshair, _hkMenu })
                {
                    if (other is not null && other != recorder)
                        other.CancelRecording();
                }
            }
            _rawInput.SuppressHotkeys = isRecording;
        };
        recorder.HotkeyChanged += (_, _) => ApplyHotkeyChange(slot, recorder);
        parent.Controls.Add(recorder);
        return recorder;
    }

    private void ApplyHotkeyChange(HotkeySlot slot, HotkeyRecorder recorder)
    {
        uint mods = recorder.Modifiers;
        int vk = recorder.VirtualKey;

        if (vk > 0)
        {
            void ClearIfDuplicate(HotkeySlot otherSlot, HotkeyRecorder otherRec, ref uint otherMods, ref int otherVk)
            {
                if (otherSlot != slot && otherVk == vk && otherMods == mods)
                {
                    otherMods = 0;
                    otherVk = 0;
                    _rawInput.UpdateHotkey(otherSlot, 0, 0);
                    otherRec.SetHotkeySilent(0, 0);
                }
            }

            uint om = _settings.ToggleHotkeyModifiers; int ov = _settings.ToggleHotkeyVk;
            ClearIfDuplicate(HotkeySlot.ToggleOverlay, _hkOverlay, ref om, ref ov);
            _settings.ToggleHotkeyModifiers = om; _settings.ToggleHotkeyVk = ov;

            uint tm = _settings.TrailHotkeyModifiers; int tv = _settings.TrailHotkeyVk;
            ClearIfDuplicate(HotkeySlot.ToggleTrail, _hkTrail, ref tm, ref tv);
            _settings.TrailHotkeyModifiers = tm; _settings.TrailHotkeyVk = tv;

            uint cm = _settings.CrosshairHotkeyModifiers; int cv = _settings.CrosshairHotkeyVk;
            ClearIfDuplicate(HotkeySlot.ToggleCrosshair, _hkCrosshair, ref cm, ref cv);
            _settings.CrosshairHotkeyModifiers = cm; _settings.CrosshairHotkeyVk = cv;

            uint mm = _settings.MenuHotkeyModifiers; int mv = _settings.MenuHotkeyVk;
            ClearIfDuplicate(HotkeySlot.ToggleMenu, _hkMenu, ref mm, ref mv);
            _settings.MenuHotkeyModifiers = mm; _settings.MenuHotkeyVk = mv;
        }

        bool ok = _rawInput.UpdateHotkey(slot, mods, vk);
        if (!ok && vk > 0)
        {
            recorder.SetErrorHint("Клавиша занята");
            (uint prevM, int prevV) = GetHotkeyForSlot(slot);
            _rawInput.UpdateHotkey(slot, prevM, prevV);
            return;
        }

        SetHotkeyForSlot(slot, mods, vk);
        recorder.SetErrorHint(null);
        _settings.Save();
        UpdateStatusVisuals();
    }

    private (uint Mods, int Vk) GetHotkeyForSlot(HotkeySlot slot) => slot switch
    {
        HotkeySlot.ToggleOverlay => (_settings.ToggleHotkeyModifiers, _settings.ToggleHotkeyVk),
        HotkeySlot.ToggleTrail => (_settings.TrailHotkeyModifiers, _settings.TrailHotkeyVk),
        HotkeySlot.ToggleCrosshair => (_settings.CrosshairHotkeyModifiers, _settings.CrosshairHotkeyVk),
        HotkeySlot.ToggleMenu => (_settings.MenuHotkeyModifiers, _settings.MenuHotkeyVk),
        _ => (0, 0)
    };

    private void SetHotkeyForSlot(HotkeySlot slot, uint mods, int vk)
    {
        switch (slot)
        {
            case HotkeySlot.ToggleOverlay:
                _settings.ToggleHotkeyModifiers = mods;
                _settings.ToggleHotkeyVk = vk;
                break;
            case HotkeySlot.ToggleTrail:
                _settings.TrailHotkeyModifiers = mods;
                _settings.TrailHotkeyVk = vk;
                break;
            case HotkeySlot.ToggleCrosshair:
                _settings.CrosshairHotkeyModifiers = mods;
                _settings.CrosshairHotkeyVk = vk;
                break;
            case HotkeySlot.ToggleMenu:
                _settings.MenuHotkeyModifiers = mods;
                _settings.MenuHotkeyVk = vk;
                break;
        }
    }

    private void RegisterAllHotkeys()
    {
        bool okOverlay = _rawInput.UpdateHotkey(HotkeySlot.ToggleOverlay, _settings.ToggleHotkeyModifiers, _settings.ToggleHotkeyVk);
        bool okTrail = _rawInput.UpdateHotkey(HotkeySlot.ToggleTrail, _settings.TrailHotkeyModifiers, _settings.TrailHotkeyVk);
        bool okCross = _rawInput.UpdateHotkey(HotkeySlot.ToggleCrosshair, _settings.CrosshairHotkeyModifiers, _settings.CrosshairHotkeyVk);
        bool okMenu = _rawInput.UpdateHotkey(HotkeySlot.ToggleMenu, _settings.MenuHotkeyModifiers, _settings.MenuHotkeyVk);

        _hkOverlay.SetHotkeySilent(_settings.ToggleHotkeyModifiers, _settings.ToggleHotkeyVk,
            !okOverlay && _settings.ToggleHotkeyVk > 0 ? "Занята системой" : null);
        _hkTrail.SetHotkeySilent(_settings.TrailHotkeyModifiers, _settings.TrailHotkeyVk,
            !okTrail && _settings.TrailHotkeyVk > 0 ? "Занята системой" : null);
        _hkCrosshair.SetHotkeySilent(_settings.CrosshairHotkeyModifiers, _settings.CrosshairHotkeyVk,
            !okCross && _settings.CrosshairHotkeyVk > 0 ? "Занята системой" : null);
        _hkMenu.SetHotkeySilent(_settings.MenuHotkeyModifiers, _settings.MenuHotkeyVk,
            !okMenu && _settings.MenuHotkeyVk > 0 ? "Занята системой" : null);
    }

    private void OnGlobalHotkeyPressed(HotkeySlot slot)
    {
        switch (slot)
        {
            case HotkeySlot.ToggleOverlay:
                ToggleOverlayFromHotkey();
                break;

            case HotkeySlot.ToggleTrail:
                _settings.TrailEnabled = !_settings.TrailEnabled;
                if (!_settings.TrailEnabled) _engine.Clear();
                SyncControlsFromSettings();
                ApplyLive(saveImmediate: true);
                break;

            case HotkeySlot.ToggleCrosshair:
                _settings.ShowCrosshair = !_settings.ShowCrosshair;
                SyncControlsFromSettings();
                ApplyLive(saveImmediate: true);
                break;

            case HotkeySlot.ToggleMenu:
                if (Visible && WindowState != FormWindowState.Minimized)
                    Hide();
                else
                    ShowAndFocus();
                break;
        }
    }

    private void ToggleOverlayFromHotkey()
    {
        _settings.OverlayEnabled = !_settings.OverlayEnabled;
        if (!_settings.OverlayEnabled) _engine.Clear();
        SyncControlsFromSettings();
        ApplyLive(saveImmediate: true);
    }

    public void SelectPage(int index)
    {
        index = Math.Clamp(index, 0, _pages.Length - 1);
        for (int i = 0; i < _pages.Length; i++)
        {
            _pages[i].Visible = i == index;
            _navButtons[i].Active = i == index;
        }
        DisarmResetButton();
    }

    private void SyncFpsPresetPills()
    {
        foreach (var (fps, btn) in _fpsPresetButtons)
        {
            btn.Active = _settings.TargetFps == fps;
        }
    }

    private void PopulateMonitors()
    {
        var screens = Screen.AllScreens;
        _monitorCombo.Items.Clear();
        for (int i = 0; i < screens.Length; i++)
        {
            var s = screens[i];
            string primaryTag = s.Primary ? " (основной)" : string.Empty;
            _monitorCombo.Items.Add($"Монитор {i + 1} — {s.Bounds.Width}×{s.Bounds.Height}{primaryTag}");
        }
        if (_monitorCombo.Items.Count > 0)
        {
            _monitorCombo.SelectedIndex = Math.Clamp(_settings.MonitorIndex, 0, _monitorCombo.Items.Count - 1);
        }
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        if (IsDisposed || Disposing || !IsHandleCreated) return;
        try
        {
            BeginInvoke(() =>
            {
                if (IsDisposed || Disposing) return;
                _syncingUi = true;
                PopulateMonitors();
                _syncingUi = false;
            });
        }
        catch (ObjectDisposedException) { }
        catch (InvalidOperationException) { }
    }

    private void SyncControlsFromSettings()
    {
        _syncingUi = true;
        try
        {
            _masterOverlayToggle.Checked = _settings.OverlayEnabled;

            // Trail
            _trailEnabledToggle.Checked = _settings.TrailEnabled;
            _trailColorRow.SetColorSilent(_settings.TrailColor);
            _durationSlider.SetValueSilent(_settings.TrailDurationMs);
            _scaleSlider.SetValueSilent(_settings.TrailScaleMultiplier);
            _radiusSlider.SetValueSilent(_settings.MaxTrailRadiusPx);
            _thicknessSlider.SetValueSilent(_settings.TrailThickness);
            _glowSlider.SetValueSilent(Math.Round(_settings.TrailGlowIntensity * 100.0));

            // Crosshair
            _showCrosshairToggle.Checked = _settings.ShowCrosshair;
            _crosshairDotToggle.Checked = _settings.CrosshairDot;
            _crosshairOutlineToggle.Checked = _settings.CrosshairOutline;
            _crosshairColorRow.SetColorSilent(_settings.CrosshairColor);
            _crossLenSlider.SetValueSilent(_settings.CrosshairLength);
            _crossThickSlider.SetValueSilent(_settings.CrosshairThickness);
            _crossGapSlider.SetValueSilent(_settings.CrosshairGap);
            _crosshairPreview.UpdateSettings(_settings);

            // CS2 & Display
            _onlyCs2Toggle.Checked = _settings.OnlyInCs2;
            _stretched43Toggle.Checked = _settings.Stretched4By3;
            _sensSlider.SetValueSilent(_settings.Cs2Sensitivity);
            _myawSlider.SetValueSilent(_settings.MYaw);
            _vertScaleSlider.SetValueSilent(_settings.VerticalScale);
            _fpsSlider.SetValueSilent(_settings.TargetFps);
            SyncFpsPresetPills();
            if (_monitorCombo.Items.Count > 0)
            {
                _monitorCombo.SelectedIndex = Math.Clamp(_settings.MonitorIndex, 0, _monitorCombo.Items.Count - 1);
            }

            // General
            _minToTrayToggle.Checked = _settings.MinimizeToTrayOnClose;
            UpdateStatusVisuals();
        }
        finally
        {
            _syncingUi = false;
        }
    }

    private void UpdateStatusVisuals()
    {
        _statusDot.Invalidate();
        _actionBar.Invalidate();
        string hk = HotkeyRecorder.FormatHotkey(_settings.ToggleHotkeyModifiers, _settings.ToggleHotkeyVk);
        _trayToggleItem.Text = _settings.OverlayEnabled ? "Оверлей: ВКЛ" : "Оверлей: ВЫКЛ";
        string trayText = _settings.OverlayEnabled
            ? $"Crosshair Trail — ВКЛ ({hk})"
            : $"Crosshair Trail — ВЫКЛ ({hk})";
        _trayIcon.Text = trayText.Length <= 63 ? trayText : trayText[..63];
    }

    private void ApplyLive(bool saveImmediate)
    {
        _overlay.ApplySettings(_settings);
        _crosshairPreview.UpdateSettings(_settings);

        if (saveImmediate)
        {
            _saveDebounceTimer.Stop();
            _settings.Save();
        }
        else
        {
            _saveDebounceTimer.Stop();
            _saveDebounceTimer.Start();
        }
    }

    private void HandleResetClick()
    {
        if (!_resetArmed)
        {
            _resetArmed = true;
            _resetButton.Text = "Подтвердить сброс";
            _resetButton.IndicatorDot = UiTheme.AccentRed;
            _resetConfirmTimer.Stop();
            _resetConfirmTimer.Start();
            return;
        }

        DisarmResetButton();
        _settings.CopyFrom(new AppSettings());
        _engine.Clear();
        RegisterAllHotkeys();
        SyncControlsFromSettings();
        ApplyLive(saveImmediate: true);
    }

    private void DisarmResetButton()
    {
        _resetConfirmTimer.Stop();
        _resetArmed = false;
        if (_resetButton is not null)
        {
            _resetButton.Text = "Сбросить настройки";
            _resetButton.IndicatorDot = null;
        }
    }

    private static void OpenConfigFolder()
    {
        try
        {
            Directory.CreateDirectory(AppSettings.ConfigDir);
            Process.Start(new ProcessStartInfo
            {
                FileName = AppSettings.ConfigDir,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[MainForm] Failed to open config dir: {ex.Message}");
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _saveDebounceTimer.Dispose();
            _resetConfirmTimer.Dispose();
            _appIcon.Dispose();
        }
        base.Dispose(disposing);
    }

    private sealed class RaycastMenuRenderer : ToolStripProfessionalRenderer
    {
        public RaycastMenuRenderer() : base(new RaycastColorTable()) { }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? UiTheme.OnDark : UiTheme.Ash;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            using var pen = new Pen(UiTheme.Hairline, 1f);
            int y = e.Item.Height / 2;
            e.Graphics.DrawLine(pen, 8, y, e.Item.Width - 8, y);
        }
    }

    private sealed class RaycastColorTable : ProfessionalColorTable
    {
        public override Color MenuBorder => UiTheme.Hairline;
        public override Color MenuItemBorder => Color.Transparent;
        public override Color MenuItemSelected => UiTheme.SurfaceCard;
        public override Color ToolStripDropDownBackground => UiTheme.Surface;
        public override Color ImageMarginGradientBegin => UiTheme.Surface;
        public override Color ImageMarginGradientMiddle => UiTheme.Surface;
        public override Color ImageMarginGradientEnd => UiTheme.Surface;
    }
}
