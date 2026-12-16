using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Velopack;
using Velopack.Windows;

internal static class FiliLog
{
    private static readonly object Gate = new object();
    public static void Write(string message)
    {
        try
        {
            lock (Gate)
            {
                string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") +
                    " " + message + Environment.NewLine;
                string file = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "FILIDESK.log");
                try
                {
                    if (File.Exists(file) && new FileInfo(file).Length > 1048576)
                    {
                        string old = file + ".old";
                        if (File.Exists(old)) File.Delete(old);
                        File.Move(file, old);
                    }
                    File.AppendAllText(file, line);
                }
                catch (Exception) { }
                try
                {
                    string persistentDir = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FiliDesk");
                    Directory.CreateDirectory(persistentDir);
                    File.AppendAllText(Path.Combine(persistentDir, "FILIDESK.log"), line);
                }
                catch (Exception) { }
            }
        }
        catch (Exception) { }
    }
}

internal static class Program
{
    [DllImport("user32.dll")]
    private static extern bool SetProcessDpiAwarenessContext(IntPtr value);
    [DllImport("user32.dll")]
    private static extern bool SetProcessDPIAware();

    [STAThread]
    private static void Main(string[] args)
    {
        VelopackApp.Build()
            .OnAfterInstallFastCallback(v => CreateDesktopShortcut())
            .OnAfterUpdateFastCallback(v => CreateDesktopShortcut())
            .Run();

        bool created;
        using (Mutex mutex = new Mutex(true, "FiliDeskApp", out created))
        {
            FiliLog.Write("[APP] Avvio FILIDESK");
            if (!created)
            {
                FiliLog.Write("[APP] Seconda copia bloccata: FILIDESK e gia aperta");
                return;
            }
            try
            {
                if (!SetProcessDpiAwarenessContext(new IntPtr(-4))) SetProcessDPIAware();
            }
            catch (Exception) { try { SetProcessDPIAware(); } catch (Exception) { } }
            try
            {
                System.Diagnostics.Process.GetCurrentProcess().PriorityClass =
                    System.Diagnostics.ProcessPriorityClass.AboveNormal;
            }
            catch (Exception) { }
            try { System.Runtime.GCSettings.LatencyMode = System.Runtime.GCLatencyMode.SustainedLowLatency; }
            catch (Exception) { }
            UpdateService.BeginCheck();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Run();
        }
    }

    private static void CreateDesktopShortcut()
    {
        try
        {
            new Shortcuts().CreateShortcutForThisExe(
                ShortcutLocation.Desktop | ShortcutLocation.StartMenuRoot);
        }
        catch (Exception) { }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Run()
    {
        Application.Run(new MainForm());
    }
}

internal sealed class MainForm : Form
{
    private readonly WebView2 web = new WebView2();
    private CoreWebView2 core;
    private readonly DiscordExcludedAudioCapture audio;
    private int pendingPcmPosts;
    private int inputMessages;
    private Rectangle savedBounds;
    private FormWindowState savedState;
    private bool fullscreen;

    public MainForm()
    {
        Text = "FILIDESK";
        Width = 1180;
        Height = 760;
        MinimumSize = new Size(900, 600);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(244, 246, 248);
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (Exception) { }
        audio = new DiscordExcludedAudioCapture(PostToJs);
        web.Dock = DockStyle.Fill;
        Controls.Add(web);
        Load += delegate { Init(); };
        Shown += async delegate
        {
            await UpdateService.CheckOnStartupAsync(this, delegate
            {
                audio.Stop();
                NativeInput.Reset();
            });
        };
        FormClosing += delegate
        {
            audio.Stop();
            NativeInput.Reset();
        };
    }

    private static string DeviceCode()
    {
        try
        {
            object guid = Microsoft.Win32.Registry.GetValue(
                @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Cryptography",
                "MachineGuid", null);
            if (guid != null)
            {
                using (System.Security.Cryptography.SHA256 sha =
                    System.Security.Cryptography.SHA256.Create())
                {
                    byte[] hash = sha.ComputeHash(
                        Encoding.UTF8.GetBytes("FILIDESK:" + guid.ToString()));
                    uint value = BitConverter.ToUInt32(hash, 0) % 1000000000u;
                    return value.ToString("D9");
                }
            }
        }
        catch (Exception) { }
        string dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "FiliDesk");
        Directory.CreateDirectory(dir);
        string file = Path.Combine(dir, "code.txt");
        try
        {
            if (File.Exists(file))
            {
                string saved = File.ReadAllText(file).Trim();
                if (saved.Length == 9) return saved;
            }
        }
        catch (Exception) { }
        string code = new Random().Next(0, 1000000000).ToString("D9");
        try { File.WriteAllText(file, code); } catch (Exception) { }
        return code;
    }

    private void PostToJs(string message)
    {
        if (message == "AUDIO_OK") FiliLog.Write("[AUDIO] Cattura senza Discord attiva");
        else if (message == "AUDIO_ERR") FiliLog.Write("[ERRORE] Cattura audio senza Discord non disponibile: sessione senza audio");
        try
        {
            if (IsDisposed || core == null) return;
            if (InvokeRequired)
            {
                bool isPcm = message.StartsWith("PCM:");
                if (isPcm && System.Threading.Interlocked.Increment(ref pendingPcmPosts) > 8)
                {
                    System.Threading.Interlocked.Decrement(ref pendingPcmPosts);
                    return;
                }
                BeginInvoke(new Action(delegate
                {
                    try { if (!IsDisposed && core != null) core.PostWebMessageAsString(message); }
                    catch (Exception) { }
                    finally
                    {
                        if (isPcm) System.Threading.Interlocked.Decrement(ref pendingPcmPosts);
                    }
                }));
            }
            else
            {
                core.PostWebMessageAsString(message);
            }
        }
        catch (Exception) { }
    }

    private async void Init()
    {
        try
        {
            string dataDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "FiliDesk", "WebView2");
            Directory.CreateDirectory(dataDir);
            CoreWebView2EnvironmentOptions options = new CoreWebView2EnvironmentOptions(
                "--disable-extensions --disable-background-networking --disable-sync " +
                "--disable-features=Translate,MediaRouter,OptimizationHints,AutofillServerCommunication " +
                "--disable-backgrounding-occluded-windows --disable-renderer-backgrounding " +
                "--autoplay-policy=no-user-gesture-required",
                "it-IT", null, false);
            options.AreBrowserExtensionsEnabled = false;
            options.IsCustomCrashReportingEnabled = false;
            options.EnableTrackingPrevention = false;
            CoreWebView2Environment env =
                await CoreWebView2Environment.CreateAsync(null, dataDir, options);
            await web.EnsureCoreWebView2Async(env);

            core = web.CoreWebView2;
            core.Settings.IsScriptEnabled = true;
            core.Settings.IsWebMessageEnabled = true;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
            core.Settings.IsGeneralAutofillEnabled = false;
            core.Settings.IsPasswordAutosaveEnabled = false;
            core.Settings.IsPinchZoomEnabled = false;
            core.Settings.IsSwipeNavigationEnabled = false;

            core.WebMessageReceived += delegate(object sender, CoreWebView2WebMessageReceivedEventArgs e)
            {
                try
                {
                    string message = e.TryGetWebMessageAsString();
                    if (message == null) return;
                    if (message.StartsWith("LOG:"))
                        FiliLog.Write(message.Substring(4));
                    else if (message == "CODE_REQUEST")
                    {
                        string code = DeviceCode();
                        FiliLog.Write("[APP] Codice PC calcolato, finale " + code.Substring(6));
                        PostToJs("CODE:" + code);
                    }
                    else if (message == "AUDIO_START")
                    {
                        FiliLog.Write("[AUDIO] Avvio cattura senza Discord");
                        audio.Start();
                    }
                    else if (message == "AUDIO_STOP")
                    {
                        FiliLog.Write("[AUDIO] Stop cattura");
                        audio.Stop();
                    }
                    else
                    {
                        if (message.StartsWith("M,") || message.StartsWith("K,") || message.StartsWith("P,"))
                        {
                            inputMessages++;
                            if (inputMessages == 1 || inputMessages % 500 == 0)
                                FiliLog.Write("[INPUT] Messaggi input ricevuti dall interfaccia: " + inputMessages);
                        }
                        NativeInput.Handle(message);
                    }
                }
                catch (Exception ex)
                {
                    FiliLog.Write("[ERRORE] Messaggio interfaccia: " + ex.GetType().Name + " " + ex.Message);
                }
            };
            core.ScreenCaptureStarting += delegate(object sender, CoreWebView2ScreenCaptureStartingEventArgs e)
            {
                e.Cancel = false;
                e.Handled = true;
            };
            core.PermissionRequested += delegate(object sender, CoreWebView2PermissionRequestedEventArgs e)
            {
                bool allow =
                    e.PermissionKind == CoreWebView2PermissionKind.Autoplay ||
                    e.PermissionKind == CoreWebView2PermissionKind.ClipboardRead;
                e.State = allow
                    ? CoreWebView2PermissionState.Allow
                    : CoreWebView2PermissionState.Deny;
                e.Handled = true;
            };
            core.NavigationStarting += delegate(object sender, CoreWebView2NavigationStartingEventArgs e)
            {
                if (e.Uri != null &&
                    !e.Uri.StartsWith("https://filidesk.local/") &&
                    e.Uri != "about:blank" && !e.Uri.StartsWith("data:"))
                    e.Cancel = true;
            };
            core.NewWindowRequested += delegate(object sender, CoreWebView2NewWindowRequestedEventArgs e)
            {
                e.Handled = true;
            };
            core.ContainsFullScreenElementChanged += delegate { ToggleFullscreen(core.ContainsFullScreenElement); };
            core.ProcessFailed += delegate(object sender, CoreWebView2ProcessFailedEventArgs e)
            {
                FiliLog.Write("[ERRORE] Processo WebView2 interrotto: " + e.ProcessFailedKind);
                MessageBox.Show(this,
                    "Il motore di rendering si e' interrotto. Chiudi e riapri FILIDESK.",
                    "FILIDESK", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            };

            string appDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "FiliDesk", "app");
            Directory.CreateDirectory(appDir);
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("FiliDesk.app.html"))
            using (FileStream fs = new FileStream(
                Path.Combine(appDir, "app.html"), FileMode.Create, FileAccess.Write, FileShare.Read))
                s.CopyTo(fs);
            core.SetVirtualHostNameToFolderMapping(
                "filidesk.local", appDir, CoreWebView2HostResourceAccessKind.Allow);
            FiliLog.Write("[APP] Interfaccia caricata");
            core.Navigate("https://filidesk.local/app.html");
        }
        catch (Exception ex)
        {
            FiliLog.Write("[ERRORE] Avvio interfaccia: " + ex.GetType().Name + " " + ex.Message);
            MessageBox.Show(this,
                "Impossibile avviare FILIDESK.\n\n" +
                "Serve il runtime Microsoft Edge WebView2, gia' presente su Windows 10/11 aggiornati con Edge.\n\n" +
                "Dettaglio: " + ex.Message,
                "FILIDESK", MessageBoxButtons.OK, MessageBoxIcon.Error);
            Close();
        }
    }

    private void ToggleFullscreen(bool on)
    {
        if (on == fullscreen) return;
        fullscreen = on;
        if (on)
        {
            savedBounds = Bounds;
            savedState = WindowState;
            FormBorderStyle = FormBorderStyle.None;
            WindowState = FormWindowState.Normal;
            Bounds = Screen.FromControl(this).Bounds;
            TopMost = true;
        }
        else
        {
            TopMost = false;
            FormBorderStyle = FormBorderStyle.Sizable;
            WindowState = savedState;
            if (savedState == FormWindowState.Normal) Bounds = savedBounds;
        }
    }
}

internal static class NativeInput
{
    private static int prevButtons;
    private static DateTime lastPadAt = DateTime.MinValue;
    private static bool padNeutralSent = true;
    private static readonly System.Threading.Timer watchdog = new System.Threading.Timer(delegate
    {
        if (!padNeutralSent && (DateTime.UtcNow - lastPadAt).TotalSeconds > 3) NeutralPad();
    }, null, 1000, 1000);

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int Dx; public int Dy; public uint MouseData;
        public uint Flags; public uint Time; public IntPtr Extra;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort Vk; public ushort Scan; public uint Flags;
        public uint Time; public IntPtr Extra;
    }
    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MouseInput Mouse;
        [FieldOffset(0)] public KeyboardInput Keyboard;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type; public InputUnion Union;
    }
    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, Input[] inputs, int size);

    [StructLayout(LayoutKind.Sequential)]
    private struct XusbReport
    {
        public ushort Buttons; public byte LeftTrigger; public byte RightTrigger;
        public short ThumbLX; public short ThumbLY; public short ThumbRX; public short ThumbRY;
    }
    [DllImport("ViGEmClient.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr vigem_alloc();
    [DllImport("ViGEmClient.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern uint vigem_connect(IntPtr client);
    [DllImport("ViGEmClient.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr vigem_target_x360_alloc();
    [DllImport("ViGEmClient.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern uint vigem_target_add(IntPtr client, IntPtr target);
    [DllImport("ViGEmClient.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern uint vigem_target_x360_update(IntPtr client, IntPtr target, XusbReport report);
    [DllImport("ViGEmClient.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern void vigem_target_remove(IntPtr client, IntPtr target);
    [DllImport("ViGEmClient.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern void vigem_target_free(IntPtr target);
    [DllImport("ViGEmClient.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern void vigem_disconnect(IntPtr client);
    [DllImport("ViGEmClient.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern void vigem_free(IntPtr client);

    private static IntPtr vigemClient = IntPtr.Zero;
    private static IntPtr vigemTarget = IntPtr.Zero;
    private static bool vigemTried;
    private static bool vigemOk;
    private static DateTime vigemLastTry = DateTime.MinValue;

    private static int Parse(string s) { int v; return int.TryParse(s, out v) ? v : 0; }
    private static int Clamp(int v, int lo, int hi) { return v < lo ? lo : (v > hi ? hi : v); }

    public static void Handle(string line)
    {
        GC.KeepAlive(watchdog);
        if (string.IsNullOrEmpty(line)) return;
        if (line == "R") { Reset(); return; }
        string[] p = line.Split(',');
        if (p.Length == 0) return;
        if (p[0] == "M") SendMouse(p);
        else if (p[0] == "K") SendKey(p);
        else if (p[0] == "P") SendPad(p);
    }

    public static void Reset()
    {
        NeutralPad();
        if (prevButtons != 0)
        {
            uint[] up = { 0x0004u, 0x0010u, 0x0040u };
            for (int i = 0; i < 3; i++)
            {
                if ((prevButtons & (1 << i)) == 0) continue;
                Input b = new Input();
                b.Type = 0;
                b.Union.Mouse.Flags = up[i];
                SendInput(1, new Input[] { b }, Marshal.SizeOf(typeof(Input)));
            }
            prevButtons = 0;
        }
    }

    private static void SendMouse(string[] p)
    {
        if (p.Length < 5) return;
        Input[] inputs = new Input[5];
        int count = 0;

        Input move = new Input();
        move.Type = 0;
        move.Union.Mouse.Dx = Clamp(Parse(p[1]), 0, 10000) * 65535 / 10000;
        move.Union.Mouse.Dy = Clamp(Parse(p[2]), 0, 10000) * 65535 / 10000;
        move.Union.Mouse.Flags = 0x0001u | 0x8000u | 0x4000u;
        inputs[count++] = move;

        int buttons = Parse(p[3]);
        int changed = buttons ^ prevButtons;
        uint[] down = { 0x0002u, 0x0008u, 0x0020u };
        uint[] up = { 0x0004u, 0x0010u, 0x0040u };
        for (int i = 0; i < 3; i++)
        {
            if ((changed & (1 << i)) == 0) continue;
            Input b = new Input();
            b.Type = 0;
            b.Union.Mouse.Flags = (buttons & (1 << i)) != 0 ? down[i] : up[i];
            inputs[count++] = b;
        }
        prevButtons = buttons;

        int wheel = Clamp(Parse(p[4]), -480, 480);
        if (wheel != 0)
        {
            Input w = new Input();
            w.Type = 0;
            w.Union.Mouse.Flags = 0x0800u;
            w.Union.Mouse.MouseData = unchecked((uint)wheel);
            inputs[count++] = w;
        }
        SendInput((uint)count, inputs, Marshal.SizeOf(typeof(Input)));
    }

    private static void SendKey(string[] p)
    {
        if (p.Length < 3) return;
        int vk = Parse(p[1]);
        if (vk <= 0 || vk > 255) return;
        bool down = Parse(p[2]) != 0;
        bool extended = vk == 0x21 || vk == 0x22 || vk == 0x23 || vk == 0x24 ||
                        vk == 0x25 || vk == 0x26 || vk == 0x27 || vk == 0x28 ||
                        vk == 0x2D || vk == 0x2E || vk == 0xA3 || vk == 0xA5;
        Input k = new Input();
        k.Type = 1;
        k.Union.Keyboard.Vk = (ushort)vk;
        k.Union.Keyboard.Flags = (down ? 0u : 0x0002u) | (extended ? 0x0001u : 0u);
        SendInput(1, new Input[] { k }, Marshal.SizeOf(typeof(Input)));
    }

    private static bool EnsurePad()
    {
        if (vigemOk) return true;
        if (vigemTried && (DateTime.UtcNow - vigemLastTry).TotalSeconds < 5) return false;
        vigemTried = true;
        vigemLastTry = DateTime.UtcNow;
        try
        {
            vigemClient = vigem_alloc();
            if (vigemClient == IntPtr.Zero) return false;
            if (vigem_connect(vigemClient) != 0x20000000u) return false;
            vigemTarget = vigem_target_x360_alloc();
            if (vigemTarget == IntPtr.Zero) return false;
            if (vigem_target_add(vigemClient, vigemTarget) != 0x20000000u) return false;
            vigemOk = true;
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static void SendPad(string[] p)
    {
        if (p.Length < 8 || !EnsurePad()) return;
        XusbReport r = new XusbReport();
        r.Buttons = (ushort)Parse(p[1]);
        r.LeftTrigger = (byte)Clamp(Parse(p[2]), 0, 255);
        r.RightTrigger = (byte)Clamp(Parse(p[3]), 0, 255);
        r.ThumbLX = (short)Clamp(Parse(p[4]), -32768, 32767);
        r.ThumbLY = (short)Clamp(Parse(p[5]), -32768, 32767);
        r.ThumbRX = (short)Clamp(Parse(p[6]), -32768, 32767);
        r.ThumbRY = (short)Clamp(Parse(p[7]), -32768, 32767);
        try { vigem_target_x360_update(vigemClient, vigemTarget, r); } catch (Exception) { }
        lastPadAt = DateTime.UtcNow;
        padNeutralSent = false;
    }

    private static void NeutralPad()
    {
        if (!vigemOk || padNeutralSent) return;
        try { vigem_target_x360_update(vigemClient, vigemTarget, new XusbReport()); } catch (Exception) { }
        padNeutralSent = true;
    }
}
