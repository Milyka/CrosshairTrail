using System.Globalization;

namespace CrosshairTrailOverlay;

internal static class Program
{
    private const string ShowMenuMessageName = "CrosshairTrailOverlay_ShowMenu_v1";

    [STAThread]
    private static void Main(string[] args)
    {
        uint showMenuMsg = NativeMethods.RegisterWindowMessageW(ShowMenuMessageName);

        using var mutex = new Mutex(false, @"Local\CS2CrosshairTrailOverlay_SingleInstance", out _);
        bool hasHandle = false;

        try
        {
            try
            {
                hasHandle = mutex.WaitOne(0, false);
            }
            catch (AbandonedMutexException)
            {
                hasHandle = true;
            }

            if (!hasHandle)
            {
                if (showMenuMsg != 0)
                {
                    NativeMethods.PostMessageW(NativeMethods.HWND_BROADCAST, showMenuMsg, IntPtr.Zero, IntPtr.Zero);
                }
                return;
            }

            ApplicationConfiguration.Initialize();

            var settings = AppSettings.Load();
            int initialTab = ApplyCliArgs(args, settings);

            var engine = new TrailEngine();
            var rawInput = new RawInputListener();
            rawInput.MouseDeltaReceived += engine.AddRawDelta;

            var overlay = new OverlayForm(settings, engine);
            overlay.Show();

            using var mainForm = new MainForm(settings, engine, overlay, rawInput, showMenuMsg);
            if (initialTab > 0)
            {
                mainForm.SelectPage(initialTab);
            }

            try
            {
                Application.Run(mainForm);
            }
            finally
            {
                rawInput.MouseDeltaReceived -= engine.AddRawDelta;
                overlay.StopRenderThread(250);
                if (!overlay.IsDisposed)
                    overlay.Dispose();
                rawInput.Dispose();
            }
        }
        finally
        {
            if (hasHandle)
                mutex.ReleaseMutex();
        }
    }

    private static int ApplyCliArgs(string[] args, AppSettings s)
    {
        int initialTab = 0;
        for (int i = 0; i < args.Length - 1; i++)
        {
            string key = args[i].TrimStart('-').ToLowerInvariant();
            string val = args[i + 1];
            switch (key)
            {
                case "dur" when float.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out float d) && float.IsFinite(d):
                    s.TrailDurationMs = d; i++; break;
                case "scale" when float.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out float sc) && float.IsFinite(sc):
                    s.TrailScaleMultiplier = sc; i++; break;
                case "radius" when int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out int r):
                    s.MaxTrailRadiusPx = r; i++; break;
                case "sens" when float.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out float sn) && float.IsFinite(sn):
                    s.Cs2Sensitivity = sn; i++; break;
                case "fps" when int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out int f):
                    s.TargetFps = f; i++; break;
                case "color" when TryParseColor(val, out Color c):
                    s.TrailColor = c; s.CrosshairColor = c; i++; break;
                case "tab" when int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out int t):
                    initialTab = Math.Clamp(t, 0, 3); i++; break;
            }
        }
        s.Clamp();
        return initialTab;
    }

    private static bool TryParseColor(string input, out Color color)
    {
        color = Color.White;
        string s = input.Trim().ToLowerInvariant();
        switch (s)
        {
            case "cyan": color = Color.FromArgb(0, 255, 240); return true;
            case "green": color = Color.FromArgb(0, 255, 100); return true;
            case "orange": color = Color.FromArgb(255, 145, 0); return true;
            case "pink": color = Color.FromArgb(255, 45, 150); return true;
            case "white": color = Color.White; return true;
            case "red": color = Color.FromArgb(255, 50, 50); return true;
            case "yellow": color = Color.FromArgb(255, 235, 0); return true;
        }

        if (s.StartsWith('#') && s.Length == 7
            && int.TryParse(s.AsSpan(1, 2), NumberStyles.HexNumber, null, out int r)
            && int.TryParse(s.AsSpan(3, 2), NumberStyles.HexNumber, null, out int g)
            && int.TryParse(s.AsSpan(5, 2), NumberStyles.HexNumber, null, out int b))
        {
            color = Color.FromArgb(255, r, g, b);
            return true;
        }

        return false;
    }
}
