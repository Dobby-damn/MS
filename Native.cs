using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace InterviewCorgi
{
    public static class Native
    {
        [DllImport("user32.dll", SetLastError = true)] static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);
        [DllImport("user32.dll", SetLastError = true)] static extern bool GetWindowDisplayAffinity(IntPtr hwnd, out uint affinity);
        [DllImport("dwmapi.dll")] static extern int DwmFlush();
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr value);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)] static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out WindowRect rect);
        [DllImport("user32.dll", SetLastError = true)] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);
        [StructLayout(LayoutKind.Sequential)] struct WindowRect { public int Left, Top, Right, Bottom; }
        static bool Overlaps(WindowRect a, WindowRect b) { return a.Left < b.Right && b.Left < a.Right && a.Top < b.Bottom && b.Top < a.Bottom; }
        // EnumWindows walks from the front of the desktop's Z-order to the back.
        // Only a visible, overlapping, external topmost window can cover this overlay pair.
        public static bool RestoreOverlayOrder(Window body, Window header)
        {
            if(body==null || header==null || !body.IsVisible || !header.IsVisible)return false;
            IntPtr bodyHandle=new WindowInteropHelper(body).Handle, headerHandle=new WindowInteropHelper(header).Handle;
            if(bodyHandle==IntPtr.Zero || headerHandle==IntPtr.Zero)return false;
            WindowRect bounds;
            if(!GetWindowRect(bodyHandle,out bounds))return false;
            bool covered=(GetWindowLongPtr(headerHandle,-20).ToInt64()&8L)==0 || (GetWindowLongPtr(bodyHandle,-20).ToInt64()&8L)==0;
            uint mine=(uint)Process.GetCurrentProcess().Id;
            EnumWindows(delegate(IntPtr hwnd,IntPtr ignored){
                if(hwnd==bodyHandle)return false;
                if(!IsWindowVisible(hwnd) || (GetWindowLongPtr(hwnd,-20).ToInt64()&8L)==0)return true;
                uint pid;GetWindowThreadProcessId(hwnd,out pid);if(pid==mine)return true;
                WindowRect other;if(GetWindowRect(hwnd,out other) && Overlaps(bounds,other)){covered=true;return false;}
                return true;
            },IntPtr.Zero);
            if(!covered)return false;
            const uint keepPositionAndFocus=0x0001u|0x0002u|0x0010u; // NOSIZE, NOMOVE, NOACTIVATE
            bool bodyRaised=SetWindowPos(bodyHandle,new IntPtr(-1),0,0,0,0,keepPositionAndFocus);
            bool headerRaised=SetWindowPos(headerHandle,new IntPtr(-1),0,0,0,0,keepPositionAndFocus);
            return bodyRaised && headerRaised;
        }
        public static void SetOverlayInput(Window window, bool passThrough)
        {
            IntPtr hwnd = new WindowInteropHelper(window).EnsureHandle();
            long style = GetWindowLongPtr(hwnd, -20).ToInt64() | 0x08000000L; // NOACTIVATE
            style = passThrough ? style | 0x20L : style & ~0x20L; // layered WS_EX_TRANSPARENT
            SetWindowLongPtr(hwnd, -20, new IntPtr(style));
            if (((GetWindowLongPtr(hwnd, -20).ToInt64() & 0x20L) != 0) != passThrough)
                throw new InvalidOperationException("悬浮窗鼠标穿透设置失败。");
        }
        delegate bool EnumWindowProc(IntPtr hwnd, IntPtr parameter);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowProc callback,IntPtr parameter);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint processId);
        public static void ProtectProcessWindows()
        {
            uint mine=(uint)Process.GetCurrentProcess().Id;
            EnumWindows(delegate(IntPtr hwnd,IntPtr data){uint pid;GetWindowThreadProcessId(hwnd,out pid);if(pid==mine)SetWindowDisplayAffinity(hwnd,0x11);return true;},IntPtr.Zero);
        }

        public static void EnableDpiAwareness()
        {
            try { if (SetProcessDpiAwarenessContext(new IntPtr(-4))) return; } catch (EntryPointNotFoundException) { }
            SetProcessDPIAware();
        }

        // A successful call is an OS setting, not proof of compatibility with a meeting application's capture path.
        public static bool ProtectWindow(Window window)
        {
            if (window == null) return false;
            IntPtr handle = new WindowInteropHelper(window).EnsureHandle();
            uint affinity;
            try { return SetWindowDisplayAffinity(handle, 0x11) && GetWindowDisplayAffinity(handle, out affinity) && affinity == 0x11; }
            catch (EntryPointNotFoundException) { return false; }
        }

        public static byte[] CaptureDesktopPng(IEnumerable<Window> ownWindows)
        {
            var hidden = new List<Window>();
            IntPtr foreground = GetForegroundWindow();
            try
            {
                foreach (Window window in ownWindows)
                {
                    if (window != null && window.IsVisible) { hidden.Add(window); window.Hide(); }
                }
                DwmFlush();
                Thread.Sleep(80);
                var bounds = System.Windows.Forms.Screen.PrimaryScreen.Bounds;
                using (var bitmap = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb))
                using (var graphics = Graphics.FromImage(bitmap))
                using (var stream = new MemoryStream())
                {
                    graphics.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, bounds.Size, CopyPixelOperation.SourceCopy);
                    bitmap.Save(stream, ImageFormat.Png);
                    return stream.ToArray();
                }
            }
            finally
            {
                foreach (Window window in hidden)
                {
                    bool activate = window.ShowActivated;
                    try { window.ShowActivated = false; window.Show(); }
                    finally { window.ShowActivated = activate; }
                }
                if (foreground != IntPtr.Zero) SetForegroundWindow(foreground);
            }
        }
    }

    // Only the default rendering endpoint is opened. No microphone/capture endpoint is requested.
    public sealed class LoopbackCapture : IDisposable
    {
        public event Action<byte[]> PcmAvailable;
        public event Action<string> Error;
        public bool IsRunning { get { return running; } }
        public string FormatDescription { get; private set; }
        volatile bool running;
        Thread thread;
        readonly object gate = new object();
        readonly ManualResetEvent stopEvent = new ManualResetEvent(false);
        readonly ManualResetEvent ready = new ManualResetEvent(false);
        Exception startError;
        bool disposed;

        public void Start()
        {
            lock (gate)
            {
                if (disposed) throw new ObjectDisposedException("LoopbackCapture");
                if (running) return;
                if (thread != null && thread.IsAlive) throw new InvalidOperationException("音频采集正在停止，请稍后重试。");
                stopEvent.Reset(); ready.Reset(); startError = null; running = true;
                thread = new Thread(Run) { IsBackground = true, Name = "WASAPI system output capture" };
                thread.SetApartmentState(ApartmentState.MTA);
                thread.Start();
            }
            if (!ready.WaitOne(5000)) { Stop(); throw new TimeoutException("打开系统声音设备超时。"); }
            if (startError != null) throw new InvalidOperationException("无法打开系统声音：" + startError.Message, startError);
        }

        public void Stop()
        {
            running = false;
            stopEvent.Set();
            Thread old = thread;
            if (old != null && old != Thread.CurrentThread) old.Join(3000);
        }

        void Run()
        {
            IMMDeviceEnumerator enumerator = null;
            IMMDevice device = null;
            IAudioClient client = null;
            IAudioCaptureClient capture = null;
            IntPtr formatPointer = IntPtr.Zero;
            bool started = false;
            try
            {
                enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
                Check(enumerator.GetDefaultAudioEndpoint(0, 1, out device)); // eRender, eMultimedia
                object audio;
                Guid audioId = typeof(IAudioClient).GUID;
                Check(device.Activate(ref audioId, 23, IntPtr.Zero, out audio));
                client = (IAudioClient)audio;
                Check(client.GetMixFormat(out formatPointer));
                var format = (WaveFormat)Marshal.PtrToStructure(formatPointer, typeof(WaveFormat));
                bool floating = format.FormatTag == 3;
                if (format.FormatTag == 0xfffe)
                {
                    if (format.ExtraSize < 22) throw new InvalidOperationException("声音设备返回了不完整的音频格式。");
                    Guid subFormat = (Guid)Marshal.PtrToStructure(IntPtr.Add(formatPointer, 24), typeof(Guid));
                    floating = subFormat == new Guid("00000003-0000-0010-8000-00aa00389b71");
                    if (!floating && subFormat != new Guid("00000001-0000-0010-8000-00aa00389b71"))
                        throw new NotSupportedException("声音设备的编码不受支持。");
                }
                else if (format.FormatTag != 1 && format.FormatTag != 3) throw new NotSupportedException("声音设备的编码不受支持。");
                if (format.Channels < 1 || format.SamplesPerSecond < 8000 || format.BlockAlign < format.Channels ||
                    (floating && format.BitsPerSample != 32 && format.BitsPerSample != 64) ||
                    (!floating && format.BitsPerSample != 8 && format.BitsPerSample != 16 && format.BitsPerSample != 24 && format.BitsPerSample != 32))
                    throw new NotSupportedException("声音设备的采样格式不受支持。");
                FormatDescription = format.SamplesPerSecond + " Hz / " + format.Channels + " 声道 → 16000 Hz 单声道 PCM16";
                Guid session = Guid.Empty;
                Check(client.Initialize(0, 0x00020000, 1000000, 0, formatPointer, ref session)); // shared + LOOPBACK
                Guid captureId = typeof(IAudioCaptureClient).GUID;
                object captureObject;
                Check(client.GetService(ref captureId, out captureObject));
                capture = (IAudioCaptureClient)captureObject;
                Check(client.Start());
                started = true;
                ready.Set();
                var converter = new PcmConverter(format, floating);
                var pending = new List<byte>(6400);
                var lastPacket = Stopwatch.StartNew();
                while (running && !stopEvent.WaitOne(10))
                {
                    uint packet;
                    Check(capture.GetNextPacketSize(out packet));
                    while (packet > 0 && running)
                    {
                        IntPtr data;
                        uint frames, flags;
                        ulong position, timestamp;
                        Check(capture.GetBuffer(out data, out frames, out flags, out position, out timestamp));
                        byte[] converted;
                        try { converted = converter.Convert(data, checked((int)frames), (flags & 2) != 0); }
                        finally { Check(capture.ReleaseBuffer(frames)); }
                        pending.AddRange(converted);
                        lastPacket.Restart();
                        EmitFrames(pending);
                        Check(capture.GetNextPacketSize(out packet));
                    }
                    // Idle render endpoints may stop producing packets. Supply real-time silence for VAD finalization.
                    if (lastPacket.ElapsedMilliseconds >= 100)
                    {
                        pending.AddRange(new byte[3200]);
                        lastPacket.Restart();
                        EmitFrames(pending);
                    }
                }
            }
            catch (Exception ex)
            {
                if (!started) startError = ex;
                else if (running) { var handler = Error; if (handler != null) handler("系统声音采集停止：" + ex.Message); }
            }
            finally
            {
                running = false;
                ready.Set();
                if (client != null && started) { try { client.Stop(); } catch { } }
                if (formatPointer != IntPtr.Zero) Marshal.FreeCoTaskMem(formatPointer);
                Release(capture); Release(client); Release(device); Release(enumerator);
            }
        }

        void EmitFrames(List<byte> pending)
        {
            while (pending.Count >= 3200)
            {
                byte[] block = pending.GetRange(0, 3200).ToArray();
                pending.RemoveRange(0, 3200);
                var handler = PcmAvailable;
                if (handler != null) handler(block);
            }
        }
        static void Check(int result) { if (result < 0) Marshal.ThrowExceptionForHR(result); }
        static void Release(object value) { if (value != null && Marshal.IsComObject(value)) Marshal.ReleaseComObject(value); }
        public void Dispose()
        {
            if (disposed) return;
            Stop(); disposed = true;
            if (thread == null || !thread.IsAlive) { stopEvent.Dispose(); ready.Dispose(); }
        }

        // Weighted box integration preserves timing across WASAPI packet boundaries and arbitrary device sample rates.
        sealed class PcmConverter
        {
            readonly WaveFormat format;
            readonly bool floating;
            readonly double interval;
            double weight, sum;
            public PcmConverter(WaveFormat f, bool isFloat) { format = f; floating = isFloat; interval = f.SamplesPerSecond / 16000.0; }
            public byte[] Convert(IntPtr pointer, int frames, bool silent)
            {
                byte[] source = new byte[checked(frames * format.BlockAlign)];
                if (!silent && pointer != IntPtr.Zero) Marshal.Copy(pointer, source, 0, source.Length);
                var result = new List<byte>(frames * 2);
                int bytes = format.BitsPerSample / 8;
                for (int frame = 0; frame < frames; frame++)
                {
                    double sample = 0;
                    if (!silent)
                    {
                        for (int ch = 0; ch < format.Channels; ch++)
                        {
                            int p = frame * format.BlockAlign + ch * bytes;
                            if (floating) sample += bytes == 4 ? BitConverter.ToSingle(source, p) : BitConverter.ToDouble(source, p);
                            else if (bytes == 1) sample += (source[p] - 128) / 128.0;
                            else if (bytes == 2) sample += BitConverter.ToInt16(source, p) / 32768.0;
                            else if (bytes == 3) { int v = source[p] | source[p + 1] << 8 | source[p + 2] << 16; sample += (v << 8 >> 8) / 8388608.0; }
                            else sample += BitConverter.ToInt32(source, p) / 2147483648.0;
                        }
                        sample /= format.Channels;
                        if (double.IsNaN(sample) || double.IsInfinity(sample)) sample = 0;
                    }
                    double remaining = 1;
                    while (remaining > 0.0000001)
                    {
                        double take = Math.Min(remaining, interval - weight);
                        sum += sample * take; weight += take; remaining -= take;
                        if (weight >= interval - 0.0000001)
                        {
                            short pcm = (short)Math.Max(short.MinValue, Math.Min(short.MaxValue, Math.Round(sum / interval * 32767)));
                            result.Add((byte)(pcm & 255)); result.Add((byte)((pcm >> 8) & 255));
                            weight = 0; sum = 0;
                        }
                    }
                }
                return result.ToArray();
            }
        }

        [StructLayout(LayoutKind.Sequential, Pack = 2)]
        struct WaveFormat
        {
            public ushort FormatTag, Channels;
            public uint SamplesPerSecond, AverageBytesPerSecond;
            public ushort BlockAlign, BitsPerSample, ExtraSize;
        }
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumerator { }
        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int dataFlow, uint stateMask, out IntPtr devices);
            [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice endpoint);
            [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
            [PreserveSig] int RegisterEndpointNotificationCallback(IntPtr client);
            [PreserveSig] int UnregisterEndpointNotificationCallback(IntPtr client);
        }
        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, uint context, IntPtr activation, [MarshalAs(UnmanagedType.IUnknown)] out object result);
            [PreserveSig] int OpenPropertyStore(int access, out IntPtr store);
            [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
            [PreserveSig] int GetState(out uint state);
        }
        [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioClient
        {
            [PreserveSig] int Initialize(int shareMode, uint flags, long duration, long periodicity, IntPtr format, ref Guid session);
            [PreserveSig] int GetBufferSize(out uint frames);
            [PreserveSig] int GetStreamLatency(out long latency);
            [PreserveSig] int GetCurrentPadding(out uint padding);
            [PreserveSig] int IsFormatSupported(int shareMode, IntPtr format, out IntPtr closest);
            [PreserveSig] int GetMixFormat(out IntPtr format);
            [PreserveSig] int GetDevicePeriod(out long period, out long minimum);
            [PreserveSig] int Start();
            [PreserveSig] int Stop();
            [PreserveSig] int Reset();
            [PreserveSig] int SetEventHandle(IntPtr handle);
            [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object result);
        }
        [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioCaptureClient
        {
            [PreserveSig] int GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong devicePosition, out ulong qpcPosition);
            [PreserveSig] int ReleaseBuffer(uint frames);
            [PreserveSig] int GetNextPacketSize(out uint frames);
        }
    }

    public sealed class GlobalInput : IDisposable
    {
        public event Action<bool?> CaptureRequested;
        public event Action ToggleInterview, TogglePractice, ToggleMain, ScrollUp, ScrollDown, PauseRequested;
        public event Action ServiceRequested, RetryRequested, CycleRequested, DoubleRequested, CopyRequested, HelpRequested;
        public event Action<int> RightDragScroll;
        public event Action<int> WheelScroll;
        public event Action<string> Error;
        public bool MouseTriggerEnabled { get; set; }
        public bool WheelInterview { get; set; }
        public bool WheelPractice { get; set; }
        public bool RightDragEnabled { get; set; }
        bool rightDown;
        int rightOriginY, rightY;
        long lastScrollAt;
        public bool IsStarted { get; private set; }
        public string RegistrationErrors { get; private set; }
        HwndSource source;
        IntPtr mouseHook;
        HookProc hookDelegate;
        IntPtr keyboardHook;
        HookProc keyboardDelegate;
        readonly PracticeGesture gesture = new PracticeGesture();
        readonly ShortcutEngine shortcuts = new ShortcutEngine();
        bool shortcutsSuspended;
        public bool ShortcutsSuspended { get { return shortcutsSuspended; } set { shortcutsSuspended=value;shortcuts.Reset(); } }
        bool ignoreMouse;
        DispatcherTimer timer;
        readonly Stopwatch clock = Stopwatch.StartNew();
        long mouseDownCount, mouseUpCount, keyboardDownCount, keyboardUpCount;
        long gestureCaptureCount, shortcutCaptureCount, captureRequestCount;
        long lastMouseAt, lastKeyboardAt, lastCaptureAt;

        public GlobalInput()
        {
            gesture.Triggered += thinking => { Interlocked.Increment(ref gestureCaptureCount); RequestCapture(thinking); };
            shortcuts.Triggered += DispatchShortcut;
            foreach(string action in ShortcutKeys.Actions)shortcuts.Set(action,ShortcutKeys.Default(action));
        }

        // Win32 modifier bits: Alt=1, Ctrl=2, Shift=4, Win=8; key is a virtual-key code, 0 disables the binding.
        public void SetHotkey(string action, int modifiers, int key)
        {
            SetHotkey(action,ShortcutKeys.FromLegacy(modifiers,key));
        }
        public void SetHotkey(string action,int[] keys){shortcuts.Set(action,keys);}

        public void Start()
        {
            if (IsStarted) return;
            var parameters = new HwndSourceParameters("InterviewCorgi hotkeys");
            parameters.ParentWindow = new IntPtr(-3); // message-only, never visible
            parameters.WindowStyle = 0;
            source = new HwndSource(parameters);
            RegistrationErrors = "";
            hookDelegate = MouseProc;
            mouseHook = SetWindowsHookEx(14, hookDelegate, GetModuleHandle(null), 0);
            if (mouseHook == IntPtr.Zero) Report("无法启用鼠标手势，错误码 " + Marshal.GetLastWin32Error());
            keyboardDelegate = KeyboardProc;
            keyboardHook = SetWindowsHookEx(13, keyboardDelegate, GetModuleHandle(null), 0);
            if (keyboardHook == IntPtr.Zero) Report("无法启用全局快捷键监听，错误码 " + Marshal.GetLastWin32Error());
            timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
            timer.Tick += TimerTick;
            timer.Start();
            IsStarted = true;
        }

        void Report(string message)
        {
            RegistrationErrors += message + Environment.NewLine;
            var handler = Error; if (handler != null) handler(message);
        }
        void DispatchShortcut(string action,bool? thinking)
        {
            if(action=="Capture")Interlocked.Increment(ref shortcutCaptureCount);
            switch (action)
            {
                case "Capture":RequestCapture(thinking);break;case "ToggleInterview":Raise(ToggleInterview);break;
                case "TogglePractice":Raise(TogglePractice);break;case "ToggleMain":Raise(ToggleMain);break;
                case "ScrollUp":Raise(ScrollUp);break;case "ScrollDown":Raise(ScrollDown);break;
                case "Pause":Raise(PauseRequested);break;case "Service":Raise(ServiceRequested);break;
                case "Retry":Raise(RetryRequested);break;case "Cycle":Raise(CycleRequested);break;
                case "Double":Raise(DoubleRequested);break;case "Copy":Raise(CopyRequested);break;case "Help":Raise(HelpRequested);break;
            }
        }
        void Raise(Action action)
        {
            // Queue all work outside low-level hook callbacks to avoid Windows removing a slow hook.
            if (action != null && source != null) source.Dispatcher.BeginInvoke(action);
        }
        void RequestCapture(bool? thinking)
        {
            Interlocked.Increment(ref captureRequestCount);
            Interlocked.Exchange(ref lastCaptureAt,clock.ElapsedMilliseconds);
            var handler = CaptureRequested;
            if (handler != null) Raise(delegate { handler(thinking); });
        }
        public void ResetDiagnosticCounts()
        {
            Interlocked.Exchange(ref mouseDownCount,0);Interlocked.Exchange(ref mouseUpCount,0);
            Interlocked.Exchange(ref keyboardDownCount,0);Interlocked.Exchange(ref keyboardUpCount,0);
            Interlocked.Exchange(ref gestureCaptureCount,0);Interlocked.Exchange(ref shortcutCaptureCount,0);
            Interlocked.Exchange(ref captureRequestCount,0);
            Interlocked.Exchange(ref lastMouseAt,0);Interlocked.Exchange(ref lastKeyboardAt,0);
            Interlocked.Exchange(ref lastCaptureAt,0);
        }
        public string DiagnosticSummary()
        {
            return "全局监听安装结果："+(mouseHook!=IntPtr.Zero?"鼠标成功":"鼠标失败")+"、"+(keyboardHook!=IntPtr.Zero?"键盘成功":"键盘失败")+"（安装成功不代表此刻仍收到事件）"+
                "\n鼠标按下 / 松开："+Interlocked.Read(ref mouseDownCount)+" / "+Interlocked.Read(ref mouseUpCount)+"；最近："+Ago(Interlocked.Read(ref lastMouseAt))+
                "\n键盘按下 / 松开："+Interlocked.Read(ref keyboardDownCount)+" / "+Interlocked.Read(ref keyboardUpCount)+"；最近："+Ago(Interlocked.Read(ref lastKeyboardAt))+
                "\n三击或长按触发："+Interlocked.Read(ref gestureCaptureCount)+"；自定义识题键触发："+Interlocked.Read(ref shortcutCaptureCount)+"；请求截图："+Interlocked.Read(ref captureRequestCount)+"；最近："+Ago(Interlocked.Read(ref lastCaptureAt));
        }
        string Ago(long at){return at==0?"尚无":"约 "+Math.Max(0,(clock.ElapsedMilliseconds-at)/1000)+" 秒前";}
        void TimerTick(object sender, EventArgs e)
        {
            if (MouseTriggerEnabled) gesture.Tick(clock.ElapsedMilliseconds); else gesture.Reset();
            if(RightDragEnabled&&rightDown&&Math.Abs(rightY-rightOriginY)>12&&clock.ElapsedMilliseconds-lastScrollAt>Math.Max(60,350-Math.Abs(rightY-rightOriginY)))
            {lastScrollAt=clock.ElapsedMilliseconds;int direction=rightY>rightOriginY?1:-1;var handler=RightDragScroll;if(handler!=null)Raise(delegate{handler(direction);});}
        }
        IntPtr MouseProc(int code, IntPtr message, IntPtr pointer)
        {
            if (code >= 0)
            {
                var data = (MouseData)Marshal.PtrToStructure(pointer, typeof(MouseData));
                int mouseMessage=message.ToInt32(),mouseKey=0;bool mousePressed=false;
                if(mouseMessage==0x201||mouseMessage==0x202){mouseKey=1;mousePressed=mouseMessage==0x201;}
                else if(mouseMessage==0x204||mouseMessage==0x205){mouseKey=2;mousePressed=mouseMessage==0x204;}
                else if(mouseMessage==0x207||mouseMessage==0x208){mouseKey=4;mousePressed=mouseMessage==0x207;}
                else if(mouseMessage==0x20B||mouseMessage==0x20C){mouseKey=(data.mouseData>>16)==1?5:6;mousePressed=mouseMessage==0x20B;}
                if(mouseKey!=0&&(data.flags&1)==0){if(mousePressed)Interlocked.Increment(ref mouseDownCount);else Interlocked.Increment(ref mouseUpCount);Interlocked.Exchange(ref lastMouseAt,clock.ElapsedMilliseconds);}
                if(IsEditingShortcut())shortcuts.Reset();
                else if(mouseKey!=0){if(!mousePressed||!OwnWindowAt(data.point))shortcuts.Key(mouseKey,mousePressed,clock.ElapsedMilliseconds);}
                else if(mouseMessage==0x20A){int wheel=(short)(data.mouseData>>16);if(wheel!=0){int key=wheel>0?ShortcutKeys.WheelUp:ShortcutKeys.WheelDown;shortcuts.Key(key,true,clock.ElapsedMilliseconds);shortcuts.Key(key,false,clock.ElapsedMilliseconds);}}
                // Wheel input is observed globally, including touchpads/remote input; never consumed.
                if(message.ToInt32()==0x020A&&(WheelInterview||WheelPractice)){
                    int delta=(short)(data.mouseData>>16);var handler=WheelScroll;
                    if(delta!=0&&handler!=null)Raise(delegate{handler(delta);});
                }
                if ((data.flags & 1) == 0) // ignore injected input
                {
                    int msg = message.ToInt32();
                    long now = clock.ElapsedMilliseconds;
                    if(msg==0x0204){rightDown=!shortcuts.Uses(2)&&!OwnWindowAt(data.point);rightOriginY=data.point.y;rightY=data.point.y;}
                    else if(msg==0x0205)rightDown=false;
                    else if(msg==0x0200&&rightDown)rightY=data.point.y;
                    if (msg == 0x0201)
                    {
                        ignoreMouse = OwnWindowAt(data.point) || !MouseTriggerEnabled || shortcuts.Uses(1);
                        if (ignoreMouse) gesture.Reset(); else gesture.Down(now,data.point.x,data.point.y);
                    }
                    else if (msg == 0x0200 && !ignoreMouse)
                    {
                        gesture.Move(data.point.x,data.point.y);
                    }
                    else if (msg == 0x0202)
                    {
                        if (MouseTriggerEnabled && !ignoreMouse) gesture.Up(now); else gesture.Reset();
                    }
                }
            }
            return CallNextHookEx(mouseHook, code, message, pointer);
        }
        bool OwnWindowAt(POINT point)
        {
            uint pid; GetWindowThreadProcessId(WindowFromPoint(point), out pid);
            return pid == (uint)Process.GetCurrentProcess().Id;
        }
        IntPtr KeyboardProc(int code, IntPtr message, IntPtr pointer)
        {
            if (code >= 0)
            {
                if(IsEditingShortcut()){shortcuts.Reset();return CallNextHookEx(keyboardHook,code,message,pointer);}
                var data = (KeyboardData)Marshal.PtrToStructure(pointer, typeof(KeyboardData));
                int msg=message.ToInt32();
                if(msg==0x100||msg==0x104){Interlocked.Increment(ref keyboardDownCount);Interlocked.Exchange(ref lastKeyboardAt,clock.ElapsedMilliseconds);}
                else if(msg==0x101||msg==0x105){Interlocked.Increment(ref keyboardUpCount);Interlocked.Exchange(ref lastKeyboardAt,clock.ElapsedMilliseconds);}
                if(msg==0x100||msg==0x104)shortcuts.Key((int)data.key,true,clock.ElapsedMilliseconds);
                else if(msg==0x101||msg==0x105)shortcuts.Key((int)data.key,false,clock.ElapsedMilliseconds);
            }
            // Always forward the original event. Do not reserve keys or synthesize replacement input.
            return CallNextHookEx(keyboardHook, code, message, pointer);
        }
        bool IsEditingShortcut(){if(!shortcutsSuspended)return false;uint pid;GetWindowThreadProcessId(GetForegroundWindow(),out pid);return pid==(uint)Process.GetCurrentProcess().Id;}
        public void Dispose()
        {
            if (timer != null) { timer.Stop(); timer.Tick -= TimerTick; timer = null; }
            if (mouseHook != IntPtr.Zero) { UnhookWindowsHookEx(mouseHook); mouseHook = IntPtr.Zero; }
            if (keyboardHook != IntPtr.Zero) { UnhookWindowsHookEx(keyboardHook); keyboardHook = IntPtr.Zero; }
            if (source != null)
            {
                source.Dispose(); source = null;
            }
            shortcuts.Reset();
            IsStarted = false;
        }
        delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int x, y; }
        [StructLayout(LayoutKind.Sequential)] struct MouseData { public POINT point; public uint mouseData, flags, time; public UIntPtr extraInfo; }
        [StructLayout(LayoutKind.Sequential)] struct KeyboardData { public uint key,scan,flags,time; public UIntPtr extraInfo; }
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT point);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint process);
        [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int type, HookProc callback, IntPtr module, uint threadId);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
    }

    public static class NativeSelfTest
    {
        public static string Run(string dir)
        {
            var lines = new List<string>();
            Check(lines, "重采样 48k / 44.1k / 8k → 16k", delegate
            {
                TestConverter(48000, 480); TestConverter(44100, 441); TestConverter(8000, 80);
            });
            Check(lines, "系统输出回环（播放测试音，不采集麦克风）", delegate
            {
                int blocks = 0;
                int peak = 0;
                string captureError = null;
                using (var capture = new LoopbackCapture())
                {
                    capture.PcmAvailable += delegate(byte[] block)
                    {
                        Interlocked.Increment(ref blocks);
                        for (int i = 0; i + 1 < block.Length; i += 2)
                        {
                            int level = Math.Abs((int)BitConverter.ToInt16(block, i));
                            if (level > peak) Interlocked.Exchange(ref peak, level);
                        }
                    };
                    capture.Error += delegate(string e) { captureError = e; };
                    capture.Start();
                    using (var stream = new MemoryStream(BuildTestTone()))
                    using (var player = new System.Media.SoundPlayer(stream))
                    {
                        Thread.Sleep(100);
                        player.PlaySync();
                        Thread.Sleep(250);
                    }
                    capture.Stop();
                }
                if (captureError != null) throw new Exception(captureError);
                if (blocks < 2) throw new Exception("未收到系统音频数据。");
                if (peak < 8) throw new Exception("收到静音数据；请检查系统音量、默认扬声器及应用音量。");
            });
            Check(lines, "主屏幕截图编码及尺寸", delegate
            {
                byte[] png = null;
                Action take = delegate
                {
                    var own = new List<Window>();
                    if (Application.Current != null) foreach (Window window in Application.Current.Windows) own.Add(window);
                    png = Native.CaptureDesktopPng(own);
                };
                if (Application.Current != null && !Application.Current.Dispatcher.CheckAccess()) Application.Current.Dispatcher.Invoke(take);
                else take();
                using (var stream = new MemoryStream(png))
                using (var image = Image.FromStream(stream))
                {
                    var screen = System.Windows.Forms.Screen.PrimaryScreen.Bounds;
                    if (image.Width != screen.Width || image.Height != screen.Height) throw new Exception("截图尺寸与主屏幕不同。");
                }
            });
            lines.Add("说明：截图仅在内存验证，未保存桌面图像；腾讯会议/飞书接收端的隐藏效果需另行实测。");
            string result = string.Join(Environment.NewLine, lines.ToArray());
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, "native-self-test.txt"), result, System.Text.Encoding.UTF8);
            }
            return result;
        }
        static void Check(List<string> lines, string name, Action test)
        {
            try { test(); lines.Add("PASS " + name); }
            catch (Exception ex) { lines.Add("FAIL " + name + "：" + ex.Message); }
        }
        static void TestConverter(uint rate, int frames)
        {
            var flags = System.Reflection.BindingFlags.NonPublic;
            var formatType = typeof(LoopbackCapture).GetNestedType("WaveFormat", flags);
            object format = Activator.CreateInstance(formatType);
            formatType.GetField("FormatTag").SetValue(format, (ushort)3);
            formatType.GetField("Channels").SetValue(format, (ushort)2);
            formatType.GetField("SamplesPerSecond").SetValue(format, rate);
            formatType.GetField("BlockAlign").SetValue(format, (ushort)8);
            formatType.GetField("BitsPerSample").SetValue(format, (ushort)32);
            var type = typeof(LoopbackCapture).GetNestedType("PcmConverter", flags);
            var converter = Activator.CreateInstance(type, format, true);
            var convert = type.GetMethod("Convert");
            byte[] source = new byte[frames * 8];
            for (int i = 0; i < frames * 2; i++) Array.Copy(BitConverter.GetBytes(0.5f), 0, source, i * 4, 4);
            IntPtr pointer = Marshal.AllocHGlobal(source.Length);
            try
            {
                Marshal.Copy(source, 0, pointer, source.Length);
                for (int packet = 0; packet < 20; packet++)
                {
                    byte[] pcm = (byte[])convert.Invoke(converter, new object[] { pointer, frames, false });
                    if (pcm.Length != 320) throw new Exception("转换后的采样数量错误。");
                    for (int i = 0; i < pcm.Length; i += 2)
                        if (Math.Abs(BitConverter.ToInt16(pcm, i) - 16384) > 1) throw new Exception("转换后的音量错误。");
                }
                byte[] silence = (byte[])convert.Invoke(converter, new object[] { IntPtr.Zero, frames, true });
                foreach (byte value in silence) if (value != 0) throw new Exception("静音标记处理错误。");
            }
            finally { Marshal.FreeHGlobal(pointer); }
        }
        public static byte[] BuildTestTone()
        {
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            {
                const int samples = 6400;
                writer.Write(System.Text.Encoding.ASCII.GetBytes("RIFF")); writer.Write(36 + samples * 2);
                writer.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt ")); writer.Write(16);
                writer.Write((short)1); writer.Write((short)1); writer.Write(16000); writer.Write(32000);
                writer.Write((short)2); writer.Write((short)16); writer.Write(System.Text.Encoding.ASCII.GetBytes("data")); writer.Write(samples * 2);
                for (int i = 0; i < samples; i++)
                {
                    double ramp = Math.Min(1, Math.Min(i / 400.0, (samples - i) / 400.0));
                    writer.Write((short)(Math.Sin(2 * Math.PI * 440 * i / 16000) * 5000 * ramp));
                }
                writer.Flush(); return stream.ToArray();
            }
        }
    }
}
