using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

// Cattura l'audio di sistema escludendo l'intero albero dei processi
// Discord (process loopback di Windows, build 20348+). Voci, clip e
// suoni Discord non entrano quindi nella sessione FILIDESK; tutto il
// resto dell'audio del PC continua a passare in stereo 48 kHz.
internal sealed class DiscordExcludedAudioCapture
{
    private readonly Action<string> postToJs;
    private readonly object gate = new object();
    private Thread thread;
    private volatile bool running;
    private AutoResetEvent wake;

    public DiscordExcludedAudioCapture(Action<string> postToJs)
    {
        this.postToJs = postToJs;
    }

    public void Start()
    {
        lock (gate)
        {
            if (thread != null && thread.IsAlive) return;
            running = true;
            wake = new AutoResetEvent(false);
            thread = new Thread(CaptureLoop);
            thread.IsBackground = true;
            thread.Name = "FiliDeskAudio";
            thread.SetApartmentState(ApartmentState.MTA);
            thread.Start();
        }
    }

    public void Stop()
    {
        Thread t;
        lock (gate)
        {
            running = false;
            t = thread;
            thread = null;
            if (wake != null) wake.Set();
        }
        if (t != null && t.IsAlive && t != Thread.CurrentThread)
            t.Join(1200);
    }

    private void CaptureLoop()
    {
        bool announced = false;
        while (running)
        {
            uint excludePid = FindDiscordRootPid();
            if (excludePid == 0)
                excludePid = (uint)Process.GetCurrentProcess().Id;

            IntPtr client = IntPtr.Zero;
            IntPtr capture = IntPtr.Zero;
            IntPtr sampleEvent = IntPtr.Zero;
            try
            {
                client = Activate(excludePid);
                if (client == IntPtr.Zero) throw new InvalidOperationException("activation");
                capture = Initialize(client, out sampleEvent);
                if (capture == IntPtr.Zero) throw new InvalidOperationException("initialize");
                if (AudioClientStart(client) < 0) throw new InvalidOperationException("start");

                if (!announced)
                {
                    announced = true;
                    postToJs("AUDIO_OK");
                }
                DrainLoop(client, capture, sampleEvent, excludePid);
            }
            catch (Exception)
            {
                if (!announced)
                {
                    announced = true;
                    postToJs("AUDIO_ERR");
                    return;
                }
                // Errore transitorio (dispositivo cambiato, Discord
                // riavviato): riprova finche' la sessione e' attiva.
                if (running) Thread.Sleep(600);
            }
            finally
            {
                if (client != IntPtr.Zero)
                {
                    try { AudioClientStop(client); } catch (Exception) { }
                }
                if (capture != IntPtr.Zero) Marshal.Release(capture);
                if (client != IntPtr.Zero) Marshal.Release(client);
                if (sampleEvent != IntPtr.Zero) CloseHandle(sampleEvent);
            }
        }
    }

    private void DrainLoop(IntPtr client, IntPtr capture, IntPtr sampleEvent, uint excludePid)
    {
        byte[] accum = new byte[960 * 4]; // 20 ms stereo 16 bit a 48 kHz
        int accumBytes = 0;
        DateTime lastPidCheck = DateTime.UtcNow;
        IntPtr[] handles = new IntPtr[] { sampleEvent };

        while (running)
        {
            uint wait = WaitForMultipleObjects(1, handles, false, 100);
            if (!running) return;
            if (wait != 0 && wait != 258) return; // errore: riattiva

            uint packet;
            while (CaptureGetNextPacketSize(capture, out packet) >= 0 && packet > 0)
            {
                IntPtr data;
                uint frames;
                uint flags;
                ulong devPos, qpc;
                int hr = CaptureGetBuffer(capture, out data, out frames, out flags, out devPos, out qpc);
                if (hr < 0) return;
                try
                {
                    int bytes = (int)frames * 4;
                    int offset = 0;
                    while (offset < bytes)
                    {
                        int take = Math.Min(accum.Length - accumBytes, bytes - offset);
                        if ((flags & 2) != 0) // AUDCLNT_BUFFERFLAGS_SILENT
                            Array.Clear(accum, accumBytes, take);
                        else
                            Marshal.Copy(new IntPtr(data.ToInt64() + offset), accum, accumBytes, take);
                        accumBytes += take;
                        offset += take;
                        if (accumBytes == accum.Length)
                        {
                            postToJs("PCM:" + Convert.ToBase64String(accum));
                            accumBytes = 0;
                        }
                    }
                }
                finally
                {
                    CaptureReleaseBuffer(capture, frames);
                }
            }

            if ((DateTime.UtcNow - lastPidCheck).TotalSeconds >= 2)
            {
                lastPidCheck = DateTime.UtcNow;
                uint nowPid = FindDiscordRootPid();
                if (nowPid == 0) nowPid = (uint)Process.GetCurrentProcess().Id;
                if (nowPid != excludePid) return; // riattiva escludendo il nuovo albero
            }
        }
    }

    private static uint FindDiscordRootPid()
    {
        string[] names = new string[] { "Discord", "DiscordPTB", "DiscordCanary", "DiscordDevelopment" };
        foreach (string name in names)
        {
            Process[] procs = null;
            try
            {
                procs = Process.GetProcessesByName(name);
                Process best = null;
                DateTime bestStart = DateTime.MaxValue;
                foreach (Process p in procs)
                {
                    try
                    {
                        DateTime start = p.StartTime;
                        if (start < bestStart)
                        {
                            bestStart = start;
                            best = p;
                        }
                    }
                    catch (Exception)
                    {
                        if (best == null) best = p;
                    }
                }
                if (best != null) return (uint)best.Id;
            }
            catch (Exception) { }
            finally
            {
                if (procs != null)
                    foreach (Process p in procs) p.Dispose();
            }
        }
        return 0;
    }

    private IntPtr Activate(uint excludePid)
    {
        ActivationParams ap = new ActivationParams();
        ap.ActivationType = 1; // PROCESS_LOOPBACK
        ap.TargetProcessId = excludePid;
        ap.ProcessLoopbackMode = 1; // EXCLUDE_TARGET_PROCESS_TREE

        IntPtr apPtr = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(ActivationParams)));
        IntPtr pvPtr = Marshal.AllocHGlobal(24);
        CompletionHandler handler = new CompletionHandler();
        IntPtr operation = IntPtr.Zero;
        try
        {
            Marshal.StructureToPtr(ap, apPtr, false);
            for (int i = 0; i < 24; i++) Marshal.WriteByte(pvPtr, i, 0);
            Marshal.WriteInt16(pvPtr, 0, 65); // VT_BLOB
            Marshal.WriteInt32(pvPtr, 8, Marshal.SizeOf(typeof(ActivationParams)));
            Marshal.WriteIntPtr(pvPtr, 16, apPtr);

            Guid iid = new Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"); // IAudioClient
            int hr = ActivateAudioInterfaceAsync(
                "VAD\\Process_Loopback", ref iid, pvPtr, handler, out operation);
            if (hr < 0) return IntPtr.Zero;
            if (!handler.Done.Wait(3000)) return IntPtr.Zero;
            if (handler.Operation == IntPtr.Zero) return IntPtr.Zero;

            int activateHr;
            IntPtr client;
            hr = GetActivateResult(handler.Operation, out activateHr, out client);
            if (hr < 0 || activateHr < 0) return IntPtr.Zero;
            return client;
        }
        finally
        {
            if (handler.Operation != IntPtr.Zero) Marshal.Release(handler.Operation);
            if (operation != IntPtr.Zero) Marshal.Release(operation);
            Marshal.FreeHGlobal(pvPtr);
            Marshal.FreeHGlobal(apPtr);
            GC.KeepAlive(handler);
        }
    }

    private IntPtr Initialize(IntPtr client, out IntPtr sampleEvent)
    {
        sampleEvent = CreateEvent(IntPtr.Zero, false, false, null);
        if (sampleEvent == IntPtr.Zero) return IntPtr.Zero;

        WaveFormatEx fmt = new WaveFormatEx();
        fmt.FormatTag = 1; // PCM
        fmt.Channels = 2;
        fmt.SamplesPerSec = 48000;
        fmt.AvgBytesPerSec = 48000 * 4;
        fmt.BlockAlign = 4;
        fmt.BitsPerSample = 16;
        fmt.CbSize = 0;
        IntPtr fmtPtr = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(WaveFormatEx)));
        try
        {
            Marshal.StructureToPtr(fmt, fmtPtr, false);
            uint flags = 0x00020000u      // LOOPBACK
                       | 0x00040000u      // EVENTCALLBACK
                       | 0x80000000u      // AUTOCONVERTPCM
                       | 0x08000000u;     // SRC_DEFAULT_QUALITY
            int hr = AudioClientInitialize(client, 0, flags, 200000, 0, fmtPtr, IntPtr.Zero);
            if (hr < 0) return IntPtr.Zero;
        }
        finally
        {
            Marshal.FreeHGlobal(fmtPtr);
        }

        if (AudioClientSetEventHandle(client, sampleEvent) < 0) return IntPtr.Zero;
        Guid captureIid = new Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317");
        IntPtr capture;
        if (AudioClientGetService(client, ref captureIid, out capture) < 0) return IntPtr.Zero;
        return capture;
    }

    // --- COM via vtable: evita i problemi di QueryInterface degli
    // oggetti restituiti dall'attivazione process-loopback in .NET ---
    private delegate int GetActivateResultDelegate(IntPtr self, out int hr, out IntPtr client);
    private delegate int InitializeDelegate(IntPtr self, int shareMode, uint flags,
        long bufferDuration, long periodicity, IntPtr format, IntPtr sessionGuid);
    private delegate int SimpleDelegate(IntPtr self);
    private delegate int SetEventHandleDelegate(IntPtr self, IntPtr handle);
    private delegate int GetServiceDelegate(IntPtr self, ref Guid iid, out IntPtr service);
    private delegate int GetBufferDelegate(IntPtr self, out IntPtr data, out uint frames,
        out uint flags, out ulong devicePosition, out ulong qpcPosition);
    private delegate int ReleaseBufferDelegate(IntPtr self, uint frames);
    private delegate int GetNextPacketSizeDelegate(IntPtr self, out uint frames);

    private static T Vtable<T>(IntPtr obj, int slot) where T : class
    {
        IntPtr vtable = Marshal.ReadIntPtr(obj);
        IntPtr fn = Marshal.ReadIntPtr(vtable, slot * IntPtr.Size);
        return Marshal.GetDelegateForFunctionPointer(fn, typeof(T)) as T;
    }

    private static int GetActivateResult(IntPtr op, out int hr, out IntPtr client)
    {
        return Vtable<GetActivateResultDelegate>(op, 3)(op, out hr, out client);
    }
    private static int AudioClientInitialize(IntPtr c, int mode, uint flags, long buf, long per, IntPtr fmt, IntPtr guid)
    {
        return Vtable<InitializeDelegate>(c, 3)(c, mode, flags, buf, per, fmt, guid);
    }
    private static int AudioClientStart(IntPtr c) { return Vtable<SimpleDelegate>(c, 10)(c); }
    private static int AudioClientStop(IntPtr c) { return Vtable<SimpleDelegate>(c, 11)(c); }
    private static int AudioClientSetEventHandle(IntPtr c, IntPtr h)
    {
        return Vtable<SetEventHandleDelegate>(c, 13)(c, h);
    }
    private static int AudioClientGetService(IntPtr c, ref Guid iid, out IntPtr service)
    {
        return Vtable<GetServiceDelegate>(c, 14)(c, ref iid, out service);
    }
    private static int CaptureGetBuffer(IntPtr c, out IntPtr data, out uint frames,
        out uint flags, out ulong devPos, out ulong qpc)
    {
        return Vtable<GetBufferDelegate>(c, 3)(c, out data, out frames, out flags, out devPos, out qpc);
    }
    private static int CaptureReleaseBuffer(IntPtr c, uint frames)
    {
        return Vtable<ReleaseBufferDelegate>(c, 4)(c, frames);
    }
    private static int CaptureGetNextPacketSize(IntPtr c, out uint frames)
    {
        return Vtable<GetNextPacketSizeDelegate>(c, 5)(c, out frames);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ActivationParams
    {
        public int ActivationType;
        public uint TargetProcessId;
        public int ProcessLoopbackMode;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct WaveFormatEx
    {
        public ushort FormatTag;
        public ushort Channels;
        public uint SamplesPerSec;
        public uint AvgBytesPerSec;
        public ushort BlockAlign;
        public ushort BitsPerSample;
        public ushort CbSize;
    }

    [ComImport]
    [Guid("41D949AB-9862-444A-80F6-C261334DA5EB")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IActivateAudioInterfaceCompletionHandler
    {
        void ActivateCompleted(IntPtr operation);
    }

    [ComImport]
    [Guid("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAgileObject
    {
    }

    private sealed class CompletionHandler : IActivateAudioInterfaceCompletionHandler, IAgileObject
    {
        public readonly ManualResetEventSlim Done = new ManualResetEventSlim(false);
        public IntPtr Operation;

        public void ActivateCompleted(IntPtr operation)
        {
            Operation = operation;
            if (operation != IntPtr.Zero) Marshal.AddRef(operation);
            Done.Set();
        }
    }

    [DllImport("mmdevapi.dll", CharSet = CharSet.Unicode)]
    private static extern int ActivateAudioInterfaceAsync(
        string deviceInterfacePath,
        ref Guid riid,
        IntPtr activationParams,
        [MarshalAs(UnmanagedType.Interface)] IActivateAudioInterfaceCompletionHandler completionHandler,
        out IntPtr activationOperation);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateEvent(IntPtr attributes, bool manualReset, bool initialState, string name);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForMultipleObjects(uint count, IntPtr[] handles, bool waitAll, uint milliseconds);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);
}
