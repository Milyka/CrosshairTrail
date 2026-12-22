using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CrosshairTrailOverlay;

public sealed class AppSettings
{
    // Overlay state
    public bool OverlayEnabled { get; set; } = true;
    public bool OnlyInCs2 { get; set; } = false;
    public int TargetFps { get; set; } = 60;
    public int MonitorIndex { get; set; } = 0;

    // Crosshair settings
    public bool ShowCrosshair { get; set; } = false;
    public int CrosshairLength { get; set; } = 4;
    public int CrosshairThickness { get; set; } = 2;
    public int CrosshairGap { get; set; } = 2;
    public bool CrosshairDot { get; set; } = false;
    public bool CrosshairOutline { get; set; } = false;
    public int CrosshairColorArgb { get; set; } = unchecked((int)0xFFFFFFFF); // White

    // Trail settings
    public bool TrailEnabled { get; set; } = true;
    public int TrailColorArgb { get; set; } = unchecked((int)0xFFFFFFFF); // White
    public float TrailThickness { get; set; } = 2.0f;
    public float TrailDurationMs { get; set; } = 1000f;
    public float TrailGlowIntensity { get; set; } = 0.65f;
    public int MaxTrailRadiusPx { get; set; } = 1600;

    // CS2 Calibration
    public float Cs2Sensitivity { get; set; } = 1.0f;
    public float MYaw { get; set; } = 0.022f;
    public float TrailScaleMultiplier { get; set; } = 8.0f;
    public bool Stretched4By3 { get; set; } = false;
    public float VerticalScale { get; set; } = 1.0f;

    // Hotkeys (0 = unbound)
    public int ToggleHotkeyVk { get; set; } = (int)Keys.F8;
    public uint ToggleHotkeyModifiers { get; set; } = 0;
    public int TrailHotkeyVk { get; set; } = 0;
    public uint TrailHotkeyModifiers { get; set; } = 0;
    public int CrosshairHotkeyVk { get; set; } = 0;
    public uint CrosshairHotkeyModifiers { get; set; } = 0;
    public int MenuHotkeyVk { get; set; } = 0;
    public uint MenuHotkeyModifiers { get; set; } = 0;

    // App behavior
    public bool MinimizeToTrayOnClose { get; set; } = false;

    [JsonIgnore]
    public Color CrosshairColor
    {
        get => Color.FromArgb(CrosshairColorArgb);
        set => CrosshairColorArgb = value.ToArgb();
    }

    [JsonIgnore]
    public Color TrailColor
    {
        get => Color.FromArgb(TrailColorArgb);
        set => TrailColorArgb = value.ToArgb();
    }

    public static string ConfigDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "CrosshairTrailOverlay");

    public static string ConfigPath => Path.Combine(ConfigDir, "settings.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(ConfigPath))
            {
                string json = File.ReadAllText(ConfigPath);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (loaded is not null)
                {
                    loaded.Clamp();
                    return loaded;
                }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[AppSettings] Failed to load settings: {ex.Message}");
        }

        return new AppSettings();
    }

    public bool Save()
    {
        try
        {
            Clamp();
            Directory.CreateDirectory(ConfigDir);
            string json = JsonSerializer.Serialize(this, JsonOptions);

            // Atomic write: write to temp file, flush to disk, then replace target
            string tempPath = ConfigPath + ".tmp";
            using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var sw = new StreamWriter(fs))
            {
                sw.Write(json);
                sw.Flush();
                fs.Flush(true);
            }

            File.Move(tempPath, ConfigPath, overwrite: true);
            return true;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[AppSettings] Failed to save settings: {ex.Message}");
            return false;
        }
    }

    public void Clamp()
    {
        static float Sanitize(float v, float fallback) => float.IsFinite(v) ? v : fallback;

        TargetFps = Math.Clamp(TargetFps, 30, 360);
        MonitorIndex = Math.Max(0, MonitorIndex);
        CrosshairLength = Math.Clamp(CrosshairLength, 0, 40);
        CrosshairThickness = Math.Clamp(CrosshairThickness, 1, 10);
        CrosshairGap = Math.Clamp(CrosshairGap, -10, 30);
        TrailThickness = Math.Clamp(Sanitize(TrailThickness, 2.0f), 0.5f, 12f);
        TrailDurationMs = Math.Clamp(Sanitize(TrailDurationMs, 1000f), 30f, 3000f);
        TrailGlowIntensity = Math.Clamp(Sanitize(TrailGlowIntensity, 0.65f), 0f, 1f);
        MaxTrailRadiusPx = Math.Clamp(MaxTrailRadiusPx, 50, 3000);
        Cs2Sensitivity = Math.Clamp(Sanitize(Cs2Sensitivity, 1.0f), 0.05f, 20f);
        MYaw = Math.Clamp(Sanitize(MYaw, 0.022f), 0.005f, 0.1f);
        TrailScaleMultiplier = Math.Clamp(Sanitize(TrailScaleMultiplier, 8.0f), 0.1f, 8f);
        VerticalScale = Math.Clamp(Sanitize(VerticalScale, 1.0f), 0.2f, 2f);

        static int SanitizeVk(int vk, int fallback) =>
            vk == 0 ? 0 : (vk >= 0x01 && vk <= 0xFE ? vk : fallback);

        const uint ValidMods = NativeMethods.MOD_ALT | NativeMethods.MOD_CONTROL | NativeMethods.MOD_SHIFT;

        ToggleHotkeyVk = SanitizeVk(ToggleHotkeyVk, (int)Keys.F8);
        ToggleHotkeyModifiers &= ValidMods;
        TrailHotkeyVk = SanitizeVk(TrailHotkeyVk, 0);
        TrailHotkeyModifiers &= ValidMods;
        CrosshairHotkeyVk = SanitizeVk(CrosshairHotkeyVk, 0);
        CrosshairHotkeyModifiers &= ValidMods;
        MenuHotkeyVk = SanitizeVk(MenuHotkeyVk, 0);
        MenuHotkeyModifiers &= ValidMods;
    }

    public void CopyFrom(AppSettings source)
    {
        OverlayEnabled = source.OverlayEnabled;
        OnlyInCs2 = source.OnlyInCs2;
        TargetFps = source.TargetFps;
        MonitorIndex = source.MonitorIndex;
        ShowCrosshair = source.ShowCrosshair;
        CrosshairLength = source.CrosshairLength;
        CrosshairThickness = source.CrosshairThickness;
        CrosshairGap = source.CrosshairGap;
        CrosshairDot = source.CrosshairDot;
        CrosshairOutline = source.CrosshairOutline;
        CrosshairColorArgb = source.CrosshairColorArgb;
        TrailEnabled = source.TrailEnabled;
        TrailColorArgb = source.TrailColorArgb;
        TrailThickness = source.TrailThickness;
        TrailDurationMs = source.TrailDurationMs;
        TrailGlowIntensity = source.TrailGlowIntensity;
        MaxTrailRadiusPx = source.MaxTrailRadiusPx;
        Cs2Sensitivity = source.Cs2Sensitivity;
        MYaw = source.MYaw;
        TrailScaleMultiplier = source.TrailScaleMultiplier;
        Stretched4By3 = source.Stretched4By3;
        VerticalScale = source.VerticalScale;
        ToggleHotkeyVk = source.ToggleHotkeyVk;
        ToggleHotkeyModifiers = source.ToggleHotkeyModifiers;
        TrailHotkeyVk = source.TrailHotkeyVk;
        TrailHotkeyModifiers = source.TrailHotkeyModifiers;
        CrosshairHotkeyVk = source.CrosshairHotkeyVk;
        CrosshairHotkeyModifiers = source.CrosshairHotkeyModifiers;
        MenuHotkeyVk = source.MenuHotkeyVk;
        MenuHotkeyModifiers = source.MenuHotkeyModifiers;
        MinimizeToTrayOnClose = source.MinimizeToTrayOnClose;
        Clamp();
    }

    public AppSettings Clone()
    {
        return (AppSettings)MemberwiseClone();
    }
}
