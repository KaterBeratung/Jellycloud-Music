using JellycloudMusic.Core;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;

namespace JellycloudMusic;

// Die Knöpfe unter der Fenstervorschau in der Taskleiste: Favorit, Zurück, Play/Pause, Weiter.
public sealed partial class MainWindow
{
    private Taskbar? taskbar;

    private void InitTaskbar()
    {
        taskbar = new Taskbar(WinRT.Interop.WindowNative.GetWindowHandle(this), button => DispatcherQueue.TryEnqueue(() =>
        {
            if (closed) return;
            switch (button)
            {
                case TaskbarButton.Like: LikeCurrent(this, new RoutedEventArgs()); break;
                case TaskbarButton.Previous: BarSkip(-1); break;
                case TaskbarButton.Play: BarToggle(this, new RoutedEventArgs()); break;
                case TaskbarButton.Next: BarSkip(1); break;
            }
        }));
    }

    private void ShowTaskbar() => taskbar?.Show(new TaskbarState(
        Playing: mirror is { } there ? !there.Paused : media != null && Playing, Ready: mirror != null || queue.Current != null,
        Skip: mirror != null || queue.Items.Count > 0, Liked: CurrentHeart.IsActive, Likeable: Shown is { } shown && HasHeart(shown)));
}

internal enum TaskbarButton { Like = 1, Previous, Play, Next }

internal readonly record struct TaskbarState(bool Playing, bool Ready, bool Skip, bool Liked, bool Likeable);

// Windows zeichnet die Knöpfe selbst, die App liefert Symbole und bekommt die Klicks als Fensternachricht.
internal sealed class Taskbar : IDisposable
{
    private const uint Command = 0x0111, Destroyed = 0x0082;
    private const int Clicked = 0x1800;

    private readonly IntPtr window;
    private readonly Action<TaskbarButton> pressed;
    private readonly SubclassProc proc;
    private readonly uint created = RegisterWindowMessage("TaskbarButtonCreated");
    private readonly Dictionary<string, IntPtr> icons = [];
    private ITaskbarList3? list;
    private TaskbarState state;

    public bool Added { get; private set; }

    public Taskbar(IntPtr window, Action<TaskbarButton> pressed)
    {
        this.window = window;
        this.pressed = pressed;
        proc = Handle;
        SetWindowSubclass(window, proc, 1, 0);
    }

    public void Show(TaskbarState next)
    {
        if (Added && next == state) return;
        state = next;
        if (Added) Apply(false);
        else if (IsWindowVisible(window)) Apply(true);
    }

    private IntPtr Handle(IntPtr hwnd, uint message, nuint wParam, nint lParam, nuint id, nuint data)
    {
        if (message == created)
        {
            // Auch nach einem Neustart des Explorers: die Knöpfe neu anlegen.
            Added = false;
            Apply(true);
        }
        else if (message == Command && (int)((wParam >> 16) & 0xffff) == Clicked)
        {
            pressed((TaskbarButton)(int)(wParam & 0xffff));
            return 0;
        }
        else if (message == Destroyed) RemoveWindowSubclass(hwnd, proc, 1);
        return DefSubclassProc(hwnd, message, wParam, lParam);
    }

    private void Apply(bool add)
    {
        try
        {
            if (list == null)
            {
                list = (ITaskbarList3)new TaskbarList();
                list.HrInit();
            }
            var buttons = new[]
            {
                Button(TaskbarButton.Like, state.Liked ? "liked" : "like", state.Liked ? Lang.T("Aus Favoriten entfernen") : Lang.T("Zu Favoriten hinzufügen"), state.Likeable),
                Button(TaskbarButton.Previous, "previous", Lang.T("Zurück"), state.Skip),
                Button(TaskbarButton.Play, state.Playing ? "pause" : "play", state.Playing ? "Pause" : Lang.T("Abspielen"), state.Ready),
                Button(TaskbarButton.Next, "next", Lang.T("Weiter"), state.Skip)
            };
            var result = add ? list.ThumbBarAddButtons(window, (uint)buttons.Length, buttons) : list.ThumbBarUpdateButtons(window, (uint)buttons.Length, buttons);
            // Schon angelegt: dann nur auffrischen.
            if (add && result < 0) result = list.ThumbBarUpdateButtons(window, (uint)buttons.Length, buttons);
            Added = result >= 0;
        }
        // Ohne Taskleistenknöpfe bleibt die App voll nutzbar.
        catch (Exception ex) when (ex is COMException or InvalidCastException or NotSupportedException) { Added = false; }
    }

    private ThumbButton Button(TaskbarButton id, string icon, string tip, bool enabled) => new()
    {
        Mask = 2 | 4 | 8, Id = (uint)id, Icon = Icon(icon), Tip = tip, Flags = enabled ? 0u : 1u
    };

    // ---------- Symbole ----------

    private IntPtr Icon(string name)
    {
        var dpi = GetDpiForWindow(window);
        var size = GetSystemMetricsForDpi(49, dpi);
        if (size <= 0) size = 16;
        var dark = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\SOFTWARE\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme", 0) is not 1;
        var key = name + size + dark;
        if (!icons.TryGetValue(key, out var icon)) icons[key] = icon = Create(size, Draw(name, size, dark ? (byte)255 : (byte)32));
        return icon;
    }

    // Die Symbole werden selbst gezeichnet, mit weichen Kanten durch mehrfaches Abtasten.
    internal static byte[] Draw(string name, int size, byte shade)
    {
        const int Samples = 4;
        var pixels = new byte[size * size * 4];
        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
        {
            var hit = 0;
            for (var sy = 0; sy < Samples; sy++)
            for (var sx = 0; sx < Samples; sx++)
                if (Inside(name, (x + (sx + .5) / Samples) / size, (y + (sy + .5) / Samples) / size)) hit++;
            var at = (y * size + x) * 4;
            pixels[at] = pixels[at + 1] = pixels[at + 2] = shade;
            pixels[at + 3] = (byte)(hit * 255 / (Samples * Samples));
        }
        return pixels;
    }

    private static bool Inside(string name, double x, double y)
    {
        static bool Box(double x, double y, double left, double right) => x >= left && x <= right && y >= .18 && y <= .82;
        // Dreieck mit senkrechter Kante bei "back" und der Spitze bei "tip".
        static bool Arrow(double x, double y, double back, double tip, double half)
        {
            var along = (x - back) / (tip - back);
            return along >= 0 && along <= 1 && Math.Abs(y - .5) <= half * (1 - along);
        }
        static bool Heart(double x, double y, double scale)
        {
            var u = (x - .5) / (.37 * scale);
            var v = (.53 - y) / (.37 * scale);
            var round = u * u + v * v - 1;
            return round * round * round - u * u * v * v * v <= 0;
        }
        return name switch
        {
            "play" => Arrow(x, y, .24, .86, .38),
            "pause" => Box(x, y, .24, .41) || Box(x, y, .59, .76),
            "previous" => Box(x, y, .17, .29) || Arrow(x, y, .84, .31, .32),
            "next" => Arrow(x, y, .16, .69, .32) || Box(x, y, .71, .83),
            "liked" => Heart(x, y, 1),
            "like" => Heart(x, y, 1) && !Heart(x, y, .74),
            _ => false
        };
    }

    private static IntPtr Create(int size, byte[] pixels)
    {
        var header = new BitmapHeader { Size = 40, Width = size, Height = -size, Planes = 1, Bits = 32 };
        var color = CreateDIBSection(IntPtr.Zero, ref header, 0, out var bits, IntPtr.Zero, 0);
        if (color == IntPtr.Zero) return IntPtr.Zero;
        Marshal.Copy(pixels, 0, bits, pixels.Length);
        var mask = CreateBitmap(size, size, 1, 1, new byte[(size + 15) / 16 * 2 * size]);
        var info = new IconInfo { Icon = true, Mask = mask, Color = color };
        var icon = CreateIconIndirect(ref info);
        DeleteObject(mask);
        DeleteObject(color);
        return icon;
    }

    public void Dispose()
    {
        RemoveWindowSubclass(window, proc, 1);
        foreach (var icon in icons.Values) DestroyIcon(icon);
        icons.Clear();
        if (list != null) Marshal.ReleaseComObject(list);
        list = null;
    }

    // ---------- Windows ----------

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ThumbButton
    {
        public uint Mask;
        public uint Id;
        public uint Bitmap;
        public IntPtr Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Tip;
        public uint Flags;
    }

    [ComImport, Guid("ea1afb91-9e28-4b86-90e9-9e9f8a5eefaf"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITaskbarList3
    {
        void HrInit();
        void AddTab(IntPtr window);
        void DeleteTab(IntPtr window);
        void ActivateTab(IntPtr window);
        void SetActiveAlt(IntPtr window);
        void MarkFullscreenWindow(IntPtr window, [MarshalAs(UnmanagedType.Bool)] bool full);
        void SetProgressValue(IntPtr window, ulong completed, ulong total);
        void SetProgressState(IntPtr window, int flags);
        void RegisterTab(IntPtr tab, IntPtr window);
        void UnregisterTab(IntPtr tab);
        void SetTabOrder(IntPtr tab, IntPtr before);
        void SetTabActive(IntPtr tab, IntPtr window, uint reserved);
        [PreserveSig] int ThumbBarAddButtons(IntPtr window, uint count, [MarshalAs(UnmanagedType.LPArray)] ThumbButton[] buttons);
        [PreserveSig] int ThumbBarUpdateButtons(IntPtr window, uint count, [MarshalAs(UnmanagedType.LPArray)] ThumbButton[] buttons);
    }

    [ComImport, Guid("56fdf344-fd6d-11d0-958a-006097c9a090"), ClassInterface(ClassInterfaceType.None)]
    private class TaskbarList { }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapHeader
    {
        public int Size, Width, Height;
        public short Planes, Bits;
        public int Compression, ImageSize, XPerMeter, YPerMeter, Used, Important;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo
    {
        [MarshalAs(UnmanagedType.Bool)] public bool Icon;
        public int X, Y;
        public IntPtr Mask, Color;
    }

    private delegate IntPtr SubclassProc(IntPtr window, uint message, nuint wParam, nint lParam, nuint id, nuint data);

    [DllImport("comctl32.dll")] private static extern bool SetWindowSubclass(IntPtr window, SubclassProc proc, nuint id, nuint data);
    [DllImport("comctl32.dll")] private static extern bool RemoveWindowSubclass(IntPtr window, SubclassProc proc, nuint id);
    [DllImport("comctl32.dll")] private static extern IntPtr DefSubclassProc(IntPtr window, uint message, nuint wParam, nint lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern int GetSystemMetricsForDpi(int index, uint dpi);
    [DllImport("user32.dll")] private static extern IntPtr CreateIconIndirect(ref IconInfo info);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr context, ref BitmapHeader header, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateBitmap(int width, int height, uint planes, uint bits, byte[] data);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr handle);
}
