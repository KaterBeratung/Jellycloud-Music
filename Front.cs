namespace JellycloudMusic;

public sealed partial class MainWindow
{
    // Ein zweiter Start will dieses Fenster sehen, auch wenn es minimiert oder verdeckt ist.
    internal void ComeForward()
    {
        if (closed) return;
        var window = WinRT.Interop.WindowNative.GetWindowHandle(this);
        const int Show = 5, Restore = 9;
        // Restore holt auch ein vorher maximiertes Fenster wieder maximiert zurück.
        ShowWindow(window, IsIconic(window) ? Restore : Show);
        Activate();
        // Lässt Windows den Vordergrund nicht wechseln, liegt das Fenster so wenigstens zuoberst.
        // Die App selbst hält sich nie dauerhaft im Vordergrund, deshalb wird das gleich zurückgenommen.
        const int Topmost = -1, NotTopmost = -2, KeepPlace = 0x1 | 0x2 | 0x10;
        SetWindowPos(window, Topmost, 0, 0, 0, 0, KeepPlace);
        SetWindowPos(window, NotTopmost, 0, 0, 0, 0, KeepPlace);
        // Steht darüber noch ein Fenster der App, etwa die Dateiauswahl, bekommt dieses die Eingabe.
        SetForegroundWindow(GetLastActivePopup(window));
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, int flags);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr window, int command);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr window);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr window);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr GetLastActivePopup(IntPtr window);
}
