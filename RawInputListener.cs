using System.Runtime.InteropServices;

namespace CrosshairTrailOverlay;

public enum HotkeySlot
{
    ToggleOverlay = 0x5452,
    ToggleTrail = 0x5453,
    ToggleCrosshair = 0x5454,
    ToggleMenu = 0x5455
}

/// <summary>
/// Hidden message-only window that subscribes to Win32 Raw Input mouse deltas (RIDEV_INPUTSINK)
/// and global hotkeys without stealing focus from fullscreen games.
/// Uses a reusable native buffer to avoid per-packet heap allocations at 1000-8000 Hz polling.
/// </summary>
public sealed class RawInputListener : NativeWindow, IDisposable
{
    private static readonly uint HeaderSize = (uint)Marshal.SizeOf<NativeMethods.RAWINPUTHEADER>();
    private static readonly uint RawInputSize = (uint)Marshal.SizeOf<NativeMethods.RAWINPUT>();

    private readonly HashSet<HotkeySlot> _registeredHotkeys = [];
    private IntPtr _rawBuffer;
    private int _rawBufferCapacity;
    private bool _rawInputRegistered;
    private bool _disposed;

    public bool IsRawInputRegistered => _rawInputRegistered;
    public int LastWin32Error { get; private set; }
    public bool SuppressHotkeys { get; set; }

    public event Action<int, int>? MouseDeltaReceived;
    public event Action<HotkeySlot>? HotkeyPressed;

    public RawInputListener()
    {
        _rawBufferCapacity = Math.Max(64, (int)RawInputSize);
        _rawBuffer = Marshal.AllocHGlobal(_rawBufferCapacity);

        CreateHandle(new CreateParams
        {
            Caption = "CrosshairTrailRawInputSink",
            Parent = new IntPtr(-3) // HWND_MESSAGE
        });

        RegisterMouseRawInput();
    }

    private void RegisterMouseRawInput()
    {
        if (Handle == IntPtr.Zero)
            return;

        var devices = new[]
        {
            new NativeMethods.RAWINPUTDEVICE
            {
                usUsagePage = NativeMethods.HID_USAGE_PAGE_GENERIC,
                usUsage = NativeMethods.HID_USAGE_GENERIC_MOUSE,
                dwFlags = NativeMethods.RIDEV_INPUTSINK,
                hwndTarget = Handle
            }
        };

        _rawInputRegistered = NativeMethods.RegisterRawInputDevices(
            devices,
            (uint)devices.Length,
            (uint)Marshal.SizeOf<NativeMethods.RAWINPUTDEVICE>());

        if (!_rawInputRegistered)
        {
            LastWin32Error = Marshal.GetLastWin32Error();
        }
    }

    public bool UpdateHotkey(HotkeySlot slot, uint modifiers, int vk)
    {
        if (_disposed || Handle == IntPtr.Zero)
            return false;

        if (_registeredHotkeys.Remove(slot))
        {
            NativeMethods.UnregisterHotKey(Handle, (int)slot);
        }

        if (vk <= 0)
            return true;

        bool ok = NativeMethods.RegisterHotKey(
            Handle,
            (int)slot,
            modifiers | NativeMethods.MOD_NOREPEAT,
            (uint)vk);

        if (ok)
        {
            _registeredHotkeys.Add(slot);
        }
        else
        {
            LastWin32Error = Marshal.GetLastWin32Error();
        }

        return ok;
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == NativeMethods.WM_INPUT)
        {
            ProcessRawInput(m.LParam);
            // Win32 requires WM_INPUT to reach DefWindowProc for internal cleanup
            base.WndProc(ref m);
            return;
        }

        if (m.Msg == NativeMethods.WM_HOTKEY)
        {
            if (!SuppressHotkeys)
            {
                var slot = (HotkeySlot)m.WParam.ToInt32();
                if (_registeredHotkeys.Contains(slot))
                {
                    HotkeyPressed?.Invoke(slot);
                }
            }
            return;
        }

        base.WndProc(ref m);
    }

    private void ProcessRawInput(IntPtr hRawInput)
    {
        if (_disposed || _rawBuffer == IntPtr.Zero)
            return;

        // Fast 1-syscall path: reusable buffer already fits standard mouse RAWINPUT (48 bytes on x64).
        uint size = (uint)_rawBufferCapacity;
        uint written = NativeMethods.GetRawInputData(
            hRawInput, NativeMethods.RID_INPUT, _rawBuffer, ref size, HeaderSize);

        if (written == unchecked((uint)-1))
        {
            // Rare fallback if a device sends a larger HID packet
            size = 0;
            if (NativeMethods.GetRawInputData(hRawInput, NativeMethods.RID_INPUT, IntPtr.Zero, ref size, HeaderSize) != 0
                || size < RawInputSize)
            {
                return;
            }

            IntPtr newBuffer = Marshal.AllocHGlobal((int)size);
            Marshal.FreeHGlobal(_rawBuffer);
            _rawBuffer = newBuffer;
            _rawBufferCapacity = (int)size;

            written = NativeMethods.GetRawInputData(
                hRawInput, NativeMethods.RID_INPUT, _rawBuffer, ref size, HeaderSize);
        }

        if (written < RawInputSize || written == unchecked((uint)-1))
            return;

        // Direct unmanaged reads: zero Marshal.PtrToStructure overhead at 1000-8000 Hz polling.
        int dwType = Marshal.ReadInt32(_rawBuffer, 0);
        if (dwType != NativeMethods.RIM_TYPEMOUSE)
            return;

        int mouseOffset = (int)HeaderSize;
        ushort usFlags = unchecked((ushort)Marshal.ReadInt16(_rawBuffer, mouseOffset));
        // Ignore absolute positioning (e.g., RDP / drawing tablets)
        if ((usFlags & NativeMethods.MOUSE_MOVE_ABSOLUTE) != 0)
            return;

        int dx = Marshal.ReadInt32(_rawBuffer, mouseOffset + 12);
        int dy = Marshal.ReadInt32(_rawBuffer, mouseOffset + 16);
        if (dx != 0 || dy != 0)
        {
            MouseDeltaReceived?.Invoke(dx, dy);
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        if (Handle != IntPtr.Zero && _registeredHotkeys.Count > 0)
        {
            foreach (var slot in _registeredHotkeys)
            {
                NativeMethods.UnregisterHotKey(Handle, (int)slot);
            }
            _registeredHotkeys.Clear();
        }

        if (_rawInputRegistered)
        {
            var devices = new[]
            {
                new NativeMethods.RAWINPUTDEVICE
                {
                    usUsagePage = NativeMethods.HID_USAGE_PAGE_GENERIC,
                    usUsage = NativeMethods.HID_USAGE_GENERIC_MOUSE,
                    dwFlags = NativeMethods.RIDEV_REMOVE,
                    hwndTarget = IntPtr.Zero
                }
            };
            NativeMethods.RegisterRawInputDevices(
                devices,
                (uint)devices.Length,
                (uint)Marshal.SizeOf<NativeMethods.RAWINPUTDEVICE>());
            _rawInputRegistered = false;
        }

        if (Handle != IntPtr.Zero)
        {
            DestroyHandle();
        }

        if (_rawBuffer != IntPtr.Zero)
        {
            Marshal.FreeHGlobal(_rawBuffer);
            _rawBuffer = IntPtr.Zero;
        }
    }
}
