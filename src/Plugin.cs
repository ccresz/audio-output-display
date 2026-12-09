// Audio Output Display - Stream Deck key plugin
// Shows the Windows default output device name, volume and mute state on a key.
// Plain C# 5 / .NET Framework 4.x so it builds with the csc.exe that ships with Windows.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

[assembly: System.Reflection.AssemblyTitle("Audio Output Display")]
[assembly: System.Reflection.AssemblyProduct("Audio Output Display")]
[assembly: System.Reflection.AssemblyCompany("Ccresz")]
[assembly: System.Reflection.AssemblyCopyright("Copyright (c) 2026 Ccresz. MIT License.")]
[assembly: System.Reflection.AssemblyVersion("1.0.2.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.0.2.0")]
[assembly: System.Reflection.AssemblyInformationalVersion("1.0.2")]

namespace AudioOutputDisplay
{
    // ------------------------------------------------------------------ plugin / websocket

    public class KeySettings
    {
        public string NameMode = "full";     // full | device | interface
        public string PressAction = "mute";  // mute | none
    }

    public static class Program
    {
        static ClientWebSocket ws;
        static readonly object sendLock = new object();
        static readonly object logLock = new object();
        static readonly JavaScriptSerializer json = new JavaScriptSerializer();
        static readonly Dictionary<string, KeySettings> keys = new Dictionary<string, KeySettings>();
        static AudioMonitor audio;
        static string logPath;

        [MTAThread]
        public static int Main(string[] args)
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            logPath = Path.Combine(baseDir, "plugin.log");

            if (args.Length >= 2 && args[0] == "--gen-icons") { IconGen.Generate(args[1]); return 0; }
            if (args.Length >= 2 && args[0] == "--test") { return RunTest(args[1]); }
            if (args.Length >= 2 && args[0] == "--samples") { return RunSamples(args[1]); }
            if (args.Length >= 2 && args[0] == "--preview") { return RunPreview(args[1]); }
            if (args.Length >= 2 && args[0] == "--gallery") { return RunGallery(args[1]); }
            if (args.Length >= 2 && args[0] == "--icon-options") { return RunIconOptions(args[1]); }

            try { File.WriteAllText(logPath, ""); } catch { }

            string port = null, uuid = null, reg = null;
            for (int i = 0; i + 1 < args.Length; i++)
            {
                if (args[i] == "-port") port = args[i + 1];
                else if (args[i] == "-pluginUUID") uuid = args[i + 1];
                else if (args[i] == "-registerEvent") reg = args[i + 1];
            }
            if (port == null || uuid == null || reg == null) { Log("missing launch arguments"); return 1; }

            audio = new AudioMonitor();
            audio.Changed += OnAudioChanged;
            audio.Start();

            try
            {
                ws = new ClientWebSocket();
                ws.ConnectAsync(new Uri("ws://127.0.0.1:" + port), CancellationToken.None).Wait();
                var regMsg = new Dictionary<string, object>();
                regMsg["event"] = reg;
                regMsg["uuid"] = uuid;
                Send(regMsg);
                Log("registered");
                ReceiveLoop();
            }
            catch (Exception ex) { Log("fatal: " + ex); }
            Log("exiting");
            Environment.Exit(0);
            return 0;
        }

        static int RunTest(string outDir)
        {
            Directory.CreateDirectory(outDir);
            var mon = new AudioMonitor();
            AudioState s = mon.ReadOnce();
            var sb = new StringBuilder();
            sb.AppendLine("ok=" + s.Ok);
            sb.AppendLine("device=" + s.DeviceName);
            sb.AppendLine("full=" + s.FullName);
            sb.AppendLine("interface=" + s.InterfaceName);
            sb.AppendLine("volume=" + s.Volume);
            sb.AppendLine("muted=" + s.Muted);
            File.WriteAllText(Path.Combine(outDir, "test.txt"), sb.ToString());
            var ks = new KeySettings();
            File.WriteAllBytes(Path.Combine(outDir, "test.png"), KeyRenderer.Render(s, ks, 144));
            var muted = s.Clone(); muted.Muted = true;
            File.WriteAllBytes(Path.Combine(outDir, "test_muted.png"), KeyRenderer.Render(muted, ks, 144));
            File.WriteAllBytes(Path.Combine(outDir, "test_none.png"), KeyRenderer.Render(new AudioState(), ks, 144));
            return 0;
        }

        // Renders a strip of sample keys (no audio access) for visual checks.
        static int RunSamples(string outDir)
        {
            Directory.CreateDirectory(outDir);
            var names = new[] { "\U0001F3A7Fractal Scape", "\U0001F508Logitech", "Surface Omnisonic Speakers", "MDS-156F18 -2", "\U0001F50A Some Very Long Device Name Here" };
            var drivers = new[] { "Fractal Scape Dongle", "KT USB Audio", "2- SoundWire Audio", "HD Audio Driver for Display Audio", "Some Driver" };
            var vols = new[] { 28, 60, 30, 41, 100 };
            using (var strip = new Bitmap(names.Length * 156, 144))
            using (var g = Graphics.FromImage(strip))
            {
                g.Clear(Color.Black);
                for (int i = 0; i < names.Length; i++)
                {
                    var s = new AudioState { Ok = true, Id = "x", DeviceName = names[i], FullName = names[i], InterfaceName = drivers[i], Volume = vols[i], Muted = i == 4 };
                    using (var ms = new MemoryStream(KeyRenderer.Render(s, new KeySettings(), 144)))
                    using (var img = Image.FromStream(ms))
                        g.DrawImage(img, i * 156, 0, 144, 144);
                }
                strip.Save(Path.Combine(outDir, "samples.png"), ImageFormat.Png);
            }
            return 0;
        }

        // Marketplace preview image (1920x960) built from the real key renderer.
        static int RunPreview(string path)
        {
            var names = new[] { "\U0001F3A7Fractal Scape", "\U0001F508Logitech", "Surface Omnisonic Speakers", "MDS-156F18 -2" };
            var drivers = new[] { "Fractal Scape Dongle", "KT USB Audio", "2- SoundWire Audio", "HD Audio Driver for Display Audio" };
            var vols = new[] { 28, 60, 30, 41 };
            var mutes = new[] { false, false, true, false };
            const int W = 1920, H = 960, K = 330, Gap = 56;
            using (var bmp = new Bitmap(W, H, PixelFormat.Format32bppArgb))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                using (var bg = new LinearGradientBrush(new Rectangle(0, 0, W, H), Color.FromArgb(30, 32, 40), Color.FromArgb(10, 10, 13), 90f))
                    g.FillRectangle(bg, 0, 0, W, H);

                using (var center = new StringFormat { Alignment = StringAlignment.Center })
                {
                    using (var f = new Font("Segoe UI Semibold", 84f, FontStyle.Regular, GraphicsUnit.Pixel))
                        g.DrawString("Audio Output Display", f, Brushes.White, new RectangleF(0, 90, W, 120), center);
                    using (var f = new Font("Segoe UI", 38f, FontStyle.Regular, GraphicsUnit.Pixel))
                    using (var b = new SolidBrush(Color.FromArgb(180, 180, 190)))
                        g.DrawString("Your Windows output device, volume and mute state on any key", f, b, new RectangleF(0, 210, W, 60), center);
                }

                int total = names.Length * K + (names.Length - 1) * Gap;
                int x0 = (W - total) / 2, y0 = 330;
                for (int i = 0; i < names.Length; i++)
                {
                    var s = new AudioState { Ok = true, Id = "x", DeviceName = names[i], FullName = names[i], InterfaceName = drivers[i], Volume = vols[i], Muted = mutes[i] };
                    int x = x0 + i * (K + Gap);
                    // key bezel
                    using (var p = KeyRenderer.Rounded(new RectangleF(x - 10, y0 - 10, K + 20, K + 20), 46))
                    using (var b = new SolidBrush(Color.FromArgb(4, 4, 6)))
                        g.FillPath(b, p);
                    using (var ms = new MemoryStream(KeyRenderer.Render(s, new KeySettings(), K)))
                    using (var img = Image.FromStream(ms))
                    using (var clip = KeyRenderer.Rounded(new RectangleF(x, y0, K, K), 38))
                    {
                        g.SetClip(clip);
                        g.DrawImage(img, x, y0, K, K);
                        g.ResetClip();
                    }
                }

                using (var center = new StringFormat { Alignment = StringAlignment.Center })
                using (var f = new Font("Segoe UI Semibold", 34f, FontStyle.Regular, GraphicsUnit.Pixel))
                using (var b = new SolidBrush(Color.FromArgb(205, 205, 215)))
                    g.DrawString("Instant updates   •   Press to mute   •   No dials needed", f, b, new RectangleF(0, 760, W, 60), center);

                bmp.Save(path, ImageFormat.Png);
            }
            return 0;
        }

        static int RunIconOptions(string dir)
        {
            Directory.CreateDirectory(dir);
            string[] labels = { "A", "B", "C" };
            using (var sheet = new Bitmap(1200, 460, PixelFormat.Format32bppArgb))
            using (var g = Graphics.FromImage(sheet))
            using (var f = new Font("Segoe UI Semibold", 40f, FontStyle.Regular, GraphicsUnit.Pixel))
            using (var center = new StringFormat { Alignment = StringAlignment.Center })
            {
                g.Clear(Color.FromArgb(22, 22, 24));
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                for (int v = 0; v < 3; v++)
                {
                    using (var big = IconGen.BrandIcon(288, v)) big.Save(Path.Combine(dir, "icon-option-" + labels[v] + ".png"), ImageFormat.Png);
                    using (var icon = IconGen.BrandIcon(560, v))
                    {
                        int x = 60 + v * 390;
                        g.DrawImage(icon, x, 40, 220, 220);
                        g.DrawImage(icon, x + 240, 40, 90, 90);
                        g.DrawImage(icon, x + 240, 150, 48, 48);
                        g.DrawString(labels[v], f, Brushes.White, new RectangleF(x, 300, 220, 60), center);
                    }
                }
                sheet.Save(Path.Combine(dir, "icon-options.png"), ImageFormat.Png);
            }
            return 0;
        }

        // Marketplace gallery images (1920x960) and the 288px listing icon.
        static int RunGallery(string dir)
        {
            Directory.CreateDirectory(dir);
            using (var icon = IconGen.BrandIcon(288, 0)) icon.Save(Path.Combine(dir, "icon-288.png"), ImageFormat.Png);

            var head = new AudioState { Ok = true, Id = "x", DeviceName = "\U0001F3A7Headset", FullName = "\U0001F3A7Headset", InterfaceName = "USB Audio", Volume = 64, Muted = false };
            var headMuted = head.Clone(); headMuted.Muted = true;
            var low = head.Clone(); low.Volume = 12;
            var full = head.Clone(); full.Volume = 100;
            DrawShowcase(Path.Combine(dir, "gallery-2-volume-mute.png"),
                "Volume and mute at a glance",
                "Speaker waves and level bar follow the volume; muted turns the key red",
                "Press the key to mute or unmute",
                new[] { low, head, full, headMuted },
                new[] { new KeySettings(), new KeySettings(), new KeySettings(), new KeySettings() },
                new[] { "12%", "64%", "100%", "Muted" });

            var spk = new AudioState { Ok = true, Id = "x", DeviceName = "\U0001F508Logitech", FullName = "\U0001F508Logitech", InterfaceName = "KT USB Audio", Volume = 45, Muted = false };
            DrawShowcase(Path.Combine(dir, "gallery-3-name-modes.png"),
                "Show the name your way",
                "Device name exactly as Windows shows it, emoji included",
                "Choose it per key in the action settings",
                new[] { spk, spk, spk },
                new[] { new KeySettings { NameMode = "full" }, new KeySettings { NameMode = "device" }, new KeySettings { NameMode = "interface" } },
                new[] { "Name + driver", "Device name", "Driver name" });

            var a = new AudioState { Ok = true, Id = "x", DeviceName = "\U0001F50ASpeakers", FullName = "\U0001F50ASpeakers", InterfaceName = "Realtek Audio", Volume = 35, Muted = false };
            var b2 = new AudioState { Ok = true, Id = "x", DeviceName = "\U0001F3A7Headset", FullName = "\U0001F3A7Headset", InterfaceName = "USB Audio", Volume = 64, Muted = false };
            var c = new AudioState { Ok = true, Id = "x", DeviceName = "\U0001F3B5Earbuds", FullName = "\U0001F3B5Earbuds", InterfaceName = "Bluetooth", Volume = 80, Muted = false };
            DrawShowcase(Path.Combine(dir, "gallery-4-switching.png"),
                "Follows your default device",
                "Plug in, unplug or switch in Windows and the key updates instantly",
                "Works through USB hubs, docks and Bluetooth",
                new[] { a, b2, c },
                new[] { new KeySettings(), new KeySettings(), new KeySettings() },
                new[] { "Desk speakers", "Headset plugged in", "Earbuds connected" });
            return 0;
        }

        static void DrawShowcase(string path, string title, string subtitle, string footer, AudioState[] states, KeySettings[] settings, string[] captions)
        {
            const int W = 1920, H = 960, K = 330, Gap = 70;
            using (var bmp = new Bitmap(W, H, PixelFormat.Format32bppArgb))
            using (var g = Graphics.FromImage(bmp))
            using (var center = new StringFormat { Alignment = StringAlignment.Center })
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                using (var bg = new LinearGradientBrush(new Rectangle(0, 0, W, H), Color.FromArgb(30, 32, 40), Color.FromArgb(10, 10, 13), 90f))
                    g.FillRectangle(bg, 0, 0, W, H);
                using (var f = new Font("Segoe UI Semibold", 80f, FontStyle.Regular, GraphicsUnit.Pixel))
                    g.DrawString(title, f, Brushes.White, new RectangleF(0, 80, W, 120), center);
                using (var f = new Font("Segoe UI", 38f, FontStyle.Regular, GraphicsUnit.Pixel))
                using (var b = new SolidBrush(Color.FromArgb(180, 180, 190)))
                    g.DrawString(subtitle, f, b, new RectangleF(0, 196, W, 60), center);

                int n = states.Length, total = n * K + (n - 1) * Gap;
                int x0 = (W - total) / 2, y0 = 310;
                using (var capFont = new Font("Segoe UI Semibold", 34f, FontStyle.Regular, GraphicsUnit.Pixel))
                using (var capBrush = new SolidBrush(Color.FromArgb(205, 205, 215)))
                    for (int i = 0; i < n; i++)
                    {
                        int x = x0 + i * (K + Gap);
                        using (var p = KeyRenderer.Rounded(new RectangleF(x - 10, y0 - 10, K + 20, K + 20), 46))
                        using (var b = new SolidBrush(Color.FromArgb(4, 4, 6)))
                            g.FillPath(b, p);
                        using (var ms = new MemoryStream(KeyRenderer.Render(states[i], settings[i], K)))
                        using (var img = Image.FromStream(ms))
                        using (var clip = KeyRenderer.Rounded(new RectangleF(x, y0, K, K), 38))
                        {
                            g.SetClip(clip);
                            g.DrawImage(img, x, y0, K, K);
                            g.ResetClip();
                        }
                        g.DrawString(captions[i], capFont, capBrush, new RectangleF(x - 30, y0 + K + 28, K + 60, 50), center);
                    }

                using (var f = new Font("Segoe UI", 36f, FontStyle.Regular, GraphicsUnit.Pixel))
                using (var b = new SolidBrush(Color.FromArgb(160, 160, 172)))
                    g.DrawString(footer, f, b, new RectangleF(0, 820, W, 60), center);
                bmp.Save(path, ImageFormat.Png);
            }
        }

        public static void Log(string msg)
        {
            lock (logLock)
            {
                try
                {
                    var fi = new FileInfo(logPath);
                    if (fi.Exists && fi.Length > 512 * 1024) File.WriteAllText(logPath, "");
                    File.AppendAllText(logPath, DateTime.Now.ToString("HH:mm:ss.fff") + " " + msg + Environment.NewLine);
                }
                catch { }
            }
        }

        static void ReceiveLoop()
        {
            var buf = new byte[64 * 1024];
            var ms = new MemoryStream();
            while (ws.State == WebSocketState.Open)
            {
                WebSocketReceiveResult r;
                try { r = ws.ReceiveAsync(new ArraySegment<byte>(buf), CancellationToken.None).Result; }
                catch (Exception ex) { Log("receive: " + ex.Message); break; }
                if (r.MessageType == WebSocketMessageType.Close) break;
                ms.Write(buf, 0, r.Count);
                if (!r.EndOfMessage) continue;
                string text = Encoding.UTF8.GetString(ms.ToArray());
                ms.SetLength(0);
                try { Handle(text); }
                catch (Exception ex) { Log("handle: " + ex); }
            }
        }

        static object Get(Dictionary<string, object> d, string key)
        {
            object v;
            return d != null && d.TryGetValue(key, out v) ? v : null;
        }

        static KeySettings ParseSettings(Dictionary<string, object> payload)
        {
            var ks = new KeySettings();
            var st = Get(payload, "settings") as Dictionary<string, object>;
            if (st != null)
            {
                var n = Get(st, "nameMode") as string;
                if (!string.IsNullOrEmpty(n)) ks.NameMode = n;
                var p = Get(st, "pressAction") as string;
                if (!string.IsNullOrEmpty(p)) ks.PressAction = p;
            }
            return ks;
        }

        static void Handle(string text)
        {
            var msg = json.DeserializeObject(text) as Dictionary<string, object>;
            if (msg == null) return;
            string ev = Get(msg, "event") as string;
            string ctx = Get(msg, "context") as string;
            var payload = Get(msg, "payload") as Dictionary<string, object>;

            switch (ev)
            {
                case "willAppear":
                case "didReceiveSettings":
                    {
                        var ks = ParseSettings(payload);
                        lock (keys) keys[ctx] = ks;
                        AudioState s = audio.Current;
                        if (s != null) RenderKey(ctx, ks, s);
                        break;
                    }
                case "willDisappear":
                    lock (keys) keys.Remove(ctx);
                    break;
                case "keyDown":
                    {
                        KeySettings ks;
                        lock (keys) { if (!keys.TryGetValue(ctx, out ks)) ks = ParseSettings(payload); }
                        if (ks.PressAction == "mute")
                        {
                            AudioState s = audio.Current;
                            if (s == null || !s.Ok) ShowAlert(ctx);
                            else audio.RequestToggleMute();
                        }
                        break;
                    }
            }
        }

        static void OnAudioChanged(AudioState s)
        {
            List<KeyValuePair<string, KeySettings>> list;
            lock (keys) list = new List<KeyValuePair<string, KeySettings>>(keys);
            foreach (var kv in list) RenderKey(kv.Key, kv.Value, s);
        }

        static void RenderKey(string ctx, KeySettings ks, AudioState s)
        {
            byte[] png = KeyRenderer.Render(s, ks, 144);
            var payload = new Dictionary<string, object>();
            payload["image"] = "data:image/png;base64," + Convert.ToBase64String(png);
            payload["target"] = 0;
            var m = new Dictionary<string, object>();
            m["event"] = "setImage";
            m["context"] = ctx;
            m["payload"] = payload;
            Send(m);
        }

        static void ShowAlert(string ctx)
        {
            var m = new Dictionary<string, object>();
            m["event"] = "showAlert";
            m["context"] = ctx;
            Send(m);
        }

        static void Send(Dictionary<string, object> obj)
        {
            byte[] data = Encoding.UTF8.GetBytes(json.Serialize(obj));
            lock (sendLock)
            {
                try
                {
                    if (ws == null || ws.State != WebSocketState.Open) return;
                    ws.SendAsync(new ArraySegment<byte>(data), WebSocketMessageType.Text, true, CancellationToken.None).Wait();
                }
                catch (Exception ex) { Log("send: " + ex.Message); }
            }
        }
    }

    // ------------------------------------------------------------------ audio state

    public class AudioState
    {
        public bool Ok;
        public string Id = "";
        public string DeviceName = "";
        public string FullName = "";
        public string InterfaceName = "";
        public int Volume;
        public bool Muted;

        public bool SameAs(AudioState o)
        {
            return o != null && Ok == o.Ok && Id == o.Id && DeviceName == o.DeviceName && FullName == o.FullName
                && InterfaceName == o.InterfaceName && Volume == o.Volume && Muted == o.Muted;
        }

        public AudioState Clone() { return (AudioState)MemberwiseClone(); }
    }

    public class AudioMonitor : IMMNotificationClient, IAudioEndpointVolumeCallback
    {
        const int eRender = 0, eMultimedia = 1, CLSCTX_ALL = 23, STGM_READ = 0, VT_LPWSTR = 31;
        static readonly Guid DeviceProps = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0");
        static readonly Guid InterfaceProps = new Guid("026e516e-b814-414b-83cd-856d6fef4822");

        readonly AutoResetEvent signal = new AutoResetEvent(true);
        IMMDeviceEnumerator enumerator;
        IMMDevice device;
        IAudioEndpointVolume volume;
        volatile string deviceId;
        volatile bool namesDirty;
        volatile bool toggleRequested;
        string devName = "", fullName = "", ifName = "";
        volatile AudioState current;

        public event Action<AudioState> Changed;
        public AudioState Current { get { return current; } }

        public void Start()
        {
            var t = new Thread(Loop);
            t.IsBackground = true;
            t.SetApartmentState(ApartmentState.MTA);
            t.Start();
        }

        public void RequestToggleMute() { toggleRequested = true; signal.Set(); }

        public AudioState ReadOnce()
        {
            enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
            Refresh();
            return current ?? new AudioState();
        }

        void Loop()
        {
            while (true)
            {
                try
                {
                    if (enumerator == null)
                    {
                        enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
                        enumerator.RegisterEndpointNotificationCallback(this);
                    }
                    Refresh();
                    if (toggleRequested)
                    {
                        toggleRequested = false;
                        if (volume != null)
                        {
                            bool m;
                            volume.GetMute(out m);
                            Guid ctx = Guid.Empty;
                            volume.SetMute(!m, ref ctx);
                            Refresh();
                        }
                    }
                }
                catch (Exception ex)
                {
                    Program.Log("audio: " + ex.Message);
                    DropDevice();
                }
                // Change notifications wake us instantly; the timeout is only a safety net.
                signal.WaitOne(1500);
            }
        }

        void Refresh()
        {
            IMMDevice dev;
            int hr = enumerator.GetDefaultAudioEndpoint(eRender, eMultimedia, out dev);
            if (hr != 0 || dev == null)
            {
                DropDevice();
                Publish(new AudioState());
                return;
            }
            string id;
            dev.GetId(out id);
            if (id != deviceId || volume == null)
            {
                DropDevice();
                device = dev;
                Guid iid = typeof(IAudioEndpointVolume).GUID;
                object o;
                Marshal.ThrowExceptionForHR(device.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out o));
                volume = (IAudioEndpointVolume)o;
                try { volume.RegisterControlChangeNotify(this); } catch { }
                deviceId = id;
                namesDirty = true;
            }
            else
            {
                Marshal.ReleaseComObject(dev);
            }

            if (namesDirty)
            {
                namesDirty = false;
                ReadNames();
            }

            float level;
            bool muted;
            volume.GetMasterVolumeLevelScalar(out level);
            volume.GetMute(out muted);

            var s = new AudioState();
            s.Ok = true;
            s.Id = id;
            s.DeviceName = devName;
            s.FullName = fullName;
            s.InterfaceName = ifName;
            s.Volume = (int)Math.Round(level * 100f);
            s.Muted = muted;
            Publish(s);
        }

        void ReadNames()
        {
            IPropertyStore store;
            if (device.OpenPropertyStore(STGM_READ, out store) != 0 || store == null) return;
            try
            {
                devName = ReadString(store, DeviceProps, 2) ?? "";
                fullName = ReadString(store, DeviceProps, 14) ?? devName;
                ifName = ReadString(store, InterfaceProps, 2) ?? "";
                if (devName == "") devName = fullName;
            }
            finally { Marshal.ReleaseComObject(store); }
        }

        static string ReadString(IPropertyStore store, Guid fmt, int pid)
        {
            var key = new PROPERTYKEY { fmtid = fmt, pid = pid };
            PROPVARIANT pv;
            if (store.GetValue(ref key, out pv) != 0) return null;
            try { return pv.vt == VT_LPWSTR ? Marshal.PtrToStringUni(pv.p) : null; }
            finally { PropVariantClear(ref pv); }
        }

        void Publish(AudioState s)
        {
            var prev = current;
            if (s.SameAs(prev)) return;
            current = s;
            var h = Changed;
            if (h != null) h(s);
        }

        void DropDevice()
        {
            if (volume != null)
            {
                try { volume.UnregisterControlChangeNotify(this); } catch { }
                try { Marshal.ReleaseComObject(volume); } catch { }
                volume = null;
            }
            if (device != null)
            {
                try { Marshal.ReleaseComObject(device); } catch { }
                device = null;
            }
            deviceId = null;
        }

        // ---- COM callbacks (called on system threads: just wake the worker)
        public void OnDeviceStateChanged(string id, int newState) { signal.Set(); }
        public void OnDeviceAdded(string id) { signal.Set(); }
        public void OnDeviceRemoved(string id) { signal.Set(); }
        public void OnDefaultDeviceChanged(int flow, int role, string id) { if (flow == eRender) signal.Set(); }
        public void OnPropertyValueChanged(string id, PROPERTYKEY key)
        {
            if (id == deviceId && (key.fmtid == DeviceProps || key.fmtid == InterfaceProps)) { namesDirty = true; signal.Set(); }
        }
        public int OnNotify(IntPtr data) { signal.Set(); return 0; }

        [DllImport("ole32.dll")]
        static extern int PropVariantClear(ref PROPVARIANT pvar);
    }

    // ------------------------------------------------------------------ rendering

    public static class KeyRenderer
    {
        static readonly Color Red = Color.FromArgb(240, 82, 82);
        static readonly Color Dim = Color.FromArgb(140, 140, 146);

        public static byte[] Render(AudioState s, KeySettings ks, int size)
        {
            using (var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.ScaleTransform(size / 144f, size / 144f);

                using (var bg = new LinearGradientBrush(new RectangleF(0, 0, 144, 144), Color.FromArgb(46, 46, 52), Color.FromArgb(14, 14, 17), 90f))
                    g.FillRectangle(bg, 0, 0, 144, 144);

                if (!s.Ok)
                {
                    DrawSpeaker(g, 48, 22, 48, Dim, 0, true, Dim);
                    DrawFitText(g, "No output device", new RectangleF(8, 82, 128, 56), Dim, 24, 16, true);
                    return Png(bmp);
                }

                var nameRect = new RectangleF(9, 4, 128, 62);
                var driverColor = Color.FromArgb(175, 175, 184);
                if (ks.NameMode == "interface" && s.InterfaceName != "")
                    DrawRich(g, nameRect, new TextSeg(s.InterfaceName, 23f, Color.White));
                else if (ks.NameMode == "device" || s.InterfaceName == "")
                    DrawRich(g, nameRect, new TextSeg(s.DeviceName, 23f, Color.White));
                else
                    DrawRich(g, nameRect, new TextSeg(s.DeviceName, 23f, Color.White), new TextSeg(s.InterfaceName, 16f, driverColor));

                int waves = s.Volume <= 0 ? 0 : s.Volume < 34 ? 1 : s.Volume < 67 ? 2 : 3;
                DrawSpeaker(g, 8, 66, 46, s.Muted ? Red : Color.White, s.Muted ? 0 : waves, s.Muted, Red);

                using (var f = new Font("Segoe UI", s.Volume >= 100 ? 27f : 32f, FontStyle.Bold, GraphicsUnit.Pixel))
                using (var b = new SolidBrush(s.Muted ? Dim : Color.White))
                using (var sf = new StringFormat())
                {
                    sf.Alignment = StringAlignment.Far;
                    sf.LineAlignment = StringAlignment.Center;
                    sf.FormatFlags = StringFormatFlags.NoWrap;
                    g.DrawString(s.Volume + "%", f, b, new RectangleF(48, 64, 92, 50), sf);
                }

                var track = new RectangleF(12, 120, 120, 11);
                FillRounded(g, track, Color.FromArgb(78, 78, 86), track.Height / 2);
                float w = Math.Max(0f, Math.Min(1f, s.Volume / 100f)) * track.Width;
                if (s.Volume > 0)
                    FillRounded(g, new RectangleF(track.X, track.Y, Math.Max(w, track.Height), track.Height),
                        s.Muted ? Dim : Color.White, track.Height / 2);

                if (s.Muted)
                    using (var p = new Pen(Red, 5f))
                        g.DrawPath(p, Rounded(new RectangleF(2.5f, 2.5f, 139f, 139f), 16));

                return Png(bmp);
            }
        }

        public class TextSeg
        {
            public string Text; public float Size; public Color Color;
            public TextSeg(string text, float size, Color color) { Text = text; Size = size; Color = color; }
        }

        class NameGlyph { public string Text; public bool Emoji; public float W; public int Seg; }

        static bool IsEmoji(int cp)
        {
            return cp >= 0x1F000 || (cp >= 0x2600 && cp <= 0x27BF) || (cp >= 0x2300 && cp <= 0x23FF)
                || (cp >= 0x2B00 && cp <= 0x2BFF) || cp == 0x00A9 || cp == 0x00AE || cp == 0x2122;
        }

        const float EmojiScale = 0.85f;

        // Lays out text segments of different sizes as one flowing, word-wrapped paragraph inside r.
        // Each line's height comes from the segment it starts with, so smaller text packs in more lines.
        // Whatever doesn't fit is cut off (no ellipsis). Emoji use Segoe UI Emoji (monochrome, like the Stream Deck+).
        public static void DrawRich(Graphics g, RectangleF r, params TextSeg[] segs)
        {
            var fonts = new Font[segs.Length];
            var efonts = new Font[segs.Length];
            var brushes = new SolidBrush[segs.Length];
            var lh = new float[segs.Length];
            var ascent = new float[segs.Length];
            var sf = (StringFormat)StringFormat.GenericTypographic.Clone();
            sf.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoWrap;
            try
            {
                var glyphs = new List<NameGlyph>();
                for (int si = 0; si < segs.Length; si++)
                {
                    var sg = segs[si];
                    fonts[si] = new Font("Segoe UI Semibold", sg.Size, FontStyle.Regular, GraphicsUnit.Pixel);
                    efonts[si] = new Font("Segoe UI Emoji", sg.Size * EmojiScale, FontStyle.Regular, GraphicsUnit.Pixel);
                    brushes[si] = new SolidBrush(sg.Color);
                    lh[si] = fonts[si].GetHeight(g);
                    var fam = fonts[si].FontFamily;
                    ascent[si] = sg.Size * fam.GetCellAscent(FontStyle.Regular) / fam.GetEmHeight(FontStyle.Regular);

                    string text = (sg.Text ?? "").Replace("️", "").Replace("︎", "").Replace("‍", "").Trim();
                    if (text == "") continue;
                    if (glyphs.Count > 0)
                        glyphs.Add(new NameGlyph { Text = " ", W = g.MeasureString(" ", fonts[si], PointF.Empty, sf).Width, Seg = si });
                    var en = System.Globalization.StringInfo.GetTextElementEnumerator(text);
                    while (en.MoveNext())
                    {
                        string t = en.GetTextElement();
                        int cp;
                        try { cp = char.ConvertToUtf32(t, 0); } catch { cp = t[0]; }
                        bool em = IsEmoji(cp);
                        float w = g.MeasureString(t, em ? efonts[si] : fonts[si], PointF.Empty, sf).Width;
                        if (em) w += sg.Size * 0.12f;
                        glyphs.Add(new NameGlyph { Text = t, Emoji = em, W = w, Seg = si });
                    }
                }

                float y = r.Y;
                int i = 0;
                while (i < glyphs.Count)
                {
                    while (i < glyphs.Count && glyphs[i].Text == " ") i++;
                    if (i >= glyphs.Count) break;
                    float lineH = lh[glyphs[i].Seg];
                    if (y + lineH > r.Bottom + 0.5f) break;

                    var cur = new List<NameGlyph>();
                    float w = 0;
                    while (i < glyphs.Count)
                    {
                        int j = i; float ww = 0;
                        while (j < glyphs.Count && glyphs[j].Text != " ") { ww += glyphs[j].W; j++; }
                        if (w + ww <= r.Width)
                        {
                            for (int k = i; k < j; k++) cur.Add(glyphs[k]);
                            w += ww; i = j;
                            if (i < glyphs.Count)
                            {
                                if (w + glyphs[i].W > r.Width) { i++; break; }
                                cur.Add(glyphs[i]); w += glyphs[i].W; i++;
                            }
                            continue;
                        }
                        bool nextLineFits = y + lineH + lh[glyphs[i].Seg] <= r.Bottom + 0.5f;
                        if (cur.Count > 0 && nextLineFits) break;   // move the word to the next line
                        // no room for another line, or a word wider than a whole line: fill by character and cut
                        while (i < glyphs.Count && w + glyphs[i].W <= r.Width) { cur.Add(glyphs[i]); w += glyphs[i].W; i++; }
                        if (!nextLineFits) i = glyphs.Count;
                        break;
                    }
                    while (cur.Count > 0 && cur[cur.Count - 1].Text == " ") cur.RemoveAt(cur.Count - 1);

                    // all glyphs on a line share the baseline of the segment the line starts with
                    float baseline = y + ascent[cur.Count > 0 ? cur[0].Seg : 0];
                    float x = r.X;
                    foreach (var gl in cur)
                    {
                        int si = gl.Seg;
                        float top = baseline - ascent[si];
                        if (gl.Emoji) g.DrawString(gl.Text, efonts[si], brushes[si], x, top + segs[si].Size * (1 - EmojiScale) * 0.55f, sf);
                        else g.DrawString(gl.Text, fonts[si], brushes[si], x, top, sf);
                        x += gl.W;
                    }
                    y += lineH;
                }
            }
            finally
            {
                for (int si = 0; si < segs.Length; si++)
                {
                    if (fonts[si] != null) fonts[si].Dispose();
                    if (efonts[si] != null) efonts[si].Dispose();
                    if (brushes[si] != null) brushes[si].Dispose();
                }
                sf.Dispose();
            }
        }

        // Picks the largest font size (max..min) at which the text fits; otherwise ellipsizes at min.
        public static void DrawFitText(Graphics g, string text, RectangleF r, Color c, int max, int min, bool center)
        {
            if (string.IsNullOrEmpty(text)) return;
            using (var sf = new StringFormat())
            using (var b = new SolidBrush(c))
            {
                sf.Trimming = StringTrimming.EllipsisCharacter;
                sf.FormatFlags = StringFormatFlags.LineLimit;
                if (center) { sf.Alignment = StringAlignment.Center; sf.LineAlignment = StringAlignment.Center; }
                for (int size = max; size >= min; size--)
                {
                    using (var f = new Font("Segoe UI Semibold", size, FontStyle.Regular, GraphicsUnit.Pixel))
                    {
                        int chars, lines;
                        g.MeasureString(text, f, r.Size, sf, out chars, out lines);
                        if (size == min || chars >= text.Length)
                        {
                            g.DrawString(text, f, b, r, sf);
                            return;
                        }
                    }
                }
            }
        }

        public static void DrawSpeaker(Graphics g, float x, float y, float s, Color c, int waves, bool muted, Color muteColor)
        {
            using (var br = new SolidBrush(c))
            {
                var body = Rounded(new RectangleF(x + 0.02f * s, y + 0.35f * s, 0.24f * s, 0.30f * s), 0.05f * s);
                g.FillPath(br, body);
                g.FillPolygon(br, new[] {
                    new PointF(x + 0.20f * s, y + 0.35f * s),
                    new PointF(x + 0.50f * s, y + 0.10f * s),
                    new PointF(x + 0.50f * s, y + 0.90f * s),
                    new PointF(x + 0.20f * s, y + 0.65f * s) });
            }
            float cx = x + 0.50f * s, cy = y + 0.50f * s;
            using (var p = new Pen(c, 0.075f * s))
            {
                p.StartCap = LineCap.Round; p.EndCap = LineCap.Round;
                for (int i = 1; i <= waves; i++)
                {
                    float rad = 0.15f * s * i;
                    g.DrawArc(p, cx - rad, cy - rad, rad * 2, rad * 2, -45, 90);
                }
            }
            if (muted)
            {
                using (var p = new Pen(muteColor, 0.085f * s))
                {
                    p.StartCap = LineCap.Round; p.EndCap = LineCap.Round;
                    float mx = x + 0.80f * s, h = 0.14f * s;
                    g.DrawLine(p, mx - h, cy - h, mx + h, cy + h);
                    g.DrawLine(p, mx - h, cy + h, mx + h, cy - h);
                }
            }
        }

        public static GraphicsPath Rounded(RectangleF r, float rad)
        {
            float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
            var p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        static void FillRounded(Graphics g, RectangleF r, Color c, float rad)
        {
            using (var b = new SolidBrush(c))
            using (var p = Rounded(r, rad))
                g.FillPath(b, p);
        }

        public static byte[] Png(Bitmap bmp)
        {
            using (var ms = new MemoryStream())
            {
                bmp.Save(ms, ImageFormat.Png);
                return ms.ToArray();
            }
        }
    }

    public static class IconGen
    {
        public static void Generate(string dir)
        {
            Directory.CreateDirectory(dir);
            Glyph(Path.Combine(dir, "action.png"), 20);
            Glyph(Path.Combine(dir, "action@2x.png"), 40);
            Glyph(Path.Combine(dir, "category.png"), 28);
            Glyph(Path.Combine(dir, "category@2x.png"), 56);
            PluginIcon(Path.Combine(dir, "plugin.png"), 256);
            PluginIcon(Path.Combine(dir, "plugin@2x.png"), 512);
            var sample = new AudioState { Ok = true, DeviceName = "Output device", FullName = "Output device", Volume = 50 };
            File.WriteAllBytes(Path.Combine(dir, "key.png"), KeyRenderer.Render(sample, new KeySettings(), 72));
            File.WriteAllBytes(Path.Combine(dir, "key@2x.png"), KeyRenderer.Render(sample, new KeySettings(), 144));
        }

        static void Glyph(string path, int size)
        {
            using (var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                KeyRenderer.DrawSpeaker(g, size * 0.04f, size * 0.04f, size * 0.92f, Color.White, 2, false, Color.White);
                bmp.Save(path, ImageFormat.Png);
            }
        }

        // Listing icon candidates: a mini replica of the key (name line, speaker, level bar).
        public static Bitmap BrandIcon(int size, int variant)
        {
            var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                float s = size;
                Color c1, c2, accent;
                if (variant == 0) { c1 = Color.FromArgb(255, 138, 61); c2 = Color.FromArgb(214, 40, 118); accent = Color.FromArgb(255, 150, 70); }
                else if (variant == 1) { c1 = Color.FromArgb(24, 200, 190); c2 = Color.FromArgb(70, 60, 220); accent = Color.FromArgb(40, 215, 200); }
                else { c1 = Color.FromArgb(38, 38, 46); c2 = Color.FromArgb(14, 14, 18); accent = Color.FromArgb(120, 230, 90); }

                using (var p = KeyRenderer.Rounded(new RectangleF(0, 0, s, s), s * 0.22f))
                using (var bg = new LinearGradientBrush(new RectangleF(0, 0, s, s), c1, c2, 45f))
                    g.FillPath(bg, p);

                RectangleF tile;
                if (variant == 2) tile = new RectangleF(s * 0.12f, s * 0.12f, s * 0.76f, s * 0.76f);
                else
                {
                    tile = new RectangleF(s * 0.17f, s * 0.17f, s * 0.66f, s * 0.66f);
                    using (var sh = new SolidBrush(Color.FromArgb(70, 0, 0, 0)))
                    using (var p = KeyRenderer.Rounded(new RectangleF(tile.X, tile.Y + s * 0.025f, tile.Width, tile.Height), s * 0.12f))
                        g.FillPath(sh, p);
                    using (var tb = new SolidBrush(Color.FromArgb(24, 24, 30)))
                    using (var p = KeyRenderer.Rounded(tile, s * 0.12f))
                        g.FillPath(tb, p);
                }
                float u = tile.Width / 100f, x = tile.X, y = tile.Y;
                Color line = variant == 2 ? accent : Color.White;
                // device name line + thinner driver line
                using (var b = new SolidBrush(line))
                using (var p = KeyRenderer.Rounded(new RectangleF(x + 14 * u, y + 15 * u, 58 * u, 9 * u), 4.5f * u))
                    g.FillPath(b, p);
                using (var b = new SolidBrush(Color.FromArgb(150, 160, 160, 170)))
                using (var p = KeyRenderer.Rounded(new RectangleF(x + 14 * u, y + 30 * u, 40 * u, 6 * u), 3 * u))
                    g.FillPath(b, p);
                // speaker with waves
                KeyRenderer.DrawSpeaker(g, x + 12 * u, y + 41 * u, 40 * u, line, 3, false, line);
                // level bar
                var bar = new RectangleF(x + 14 * u, y + 82 * u, 72 * u, 8 * u);
                using (var b = new SolidBrush(Color.FromArgb(80, 80, 90)))
                using (var p = KeyRenderer.Rounded(bar, 4 * u))
                    g.FillPath(b, p);
                using (var b = new SolidBrush(accent))
                using (var p = KeyRenderer.Rounded(new RectangleF(bar.X, bar.Y, bar.Width * 0.62f, bar.Height), 4 * u))
                    g.FillPath(b, p);
                // percent-ish dots on the right of the speaker: three ascending bars
                for (int i = 0; i < 3; i++)
                {
                    float h = (10 + i * 7) * u;
                    using (var b = new SolidBrush(i < 2 ? accent : Color.FromArgb(80, 80, 90)))
                    using (var p = KeyRenderer.Rounded(new RectangleF(x + (62 + i * 9) * u, y + 72 * u - h, 6 * u, h), 3 * u))
                        g.FillPath(b, p);
                }
            }
            return bmp;
        }

        public static void PluginIcon(string path, int size)
        {
            using (var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var b = new SolidBrush(Color.FromArgb(32, 32, 38)))
                using (var p = KeyRenderer.Rounded(new RectangleF(0, 0, size, size), size * 0.18f))
                    g.FillPath(b, p);
                KeyRenderer.DrawSpeaker(g, size * 0.18f, size * 0.18f, size * 0.64f, Color.White, 3, false, Color.White);
                bmp.Save(path, ImageFormat.Png);
            }
        }
    }

    // ------------------------------------------------------------------ Core Audio COM interop

    [StructLayout(LayoutKind.Sequential)]
    public struct PROPERTYKEY { public Guid fmtid; public int pid; }

    [StructLayout(LayoutKind.Sequential)]
    public struct PROPVARIANT
    {
        public ushort vt;
        public ushort r1, r2, r3;
        public IntPtr p;
        public IntPtr p2;
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    class MMDeviceEnumeratorCom { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice endpoint);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
        [PreserveSig] int RegisterEndpointNotificationCallback(IMMNotificationClient client);
        [PreserveSig] int UnregisterEndpointNotificationCallback(IMMNotificationClient client);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
        [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore properties);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetState(out int state);
    }

    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IPropertyStore
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetAt(int index, out PROPERTYKEY key);
        [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT value);
        [PreserveSig] int SetValue(ref PROPERTYKEY key, ref PROPVARIANT value);
        [PreserveSig] int Commit();
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IAudioEndpointVolumeCallback notify);
        [PreserveSig] int UnregisterControlChangeNotify(IAudioEndpointVolumeCallback notify);
        [PreserveSig] int GetChannelCount(out uint count);
        [PreserveSig] int SetMasterVolumeLevel(float levelDb, ref Guid ctx);
        [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid ctx);
        [PreserveSig] int GetMasterVolumeLevel(out float levelDb);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
        [PreserveSig] int SetChannelVolumeLevel(uint channel, float levelDb, ref Guid ctx);
        [PreserveSig] int SetChannelVolumeLevelScalar(uint channel, float level, ref Guid ctx);
        [PreserveSig] int GetChannelVolumeLevel(uint channel, out float levelDb);
        [PreserveSig] int GetChannelVolumeLevelScalar(uint channel, out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid ctx);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
        [PreserveSig] int GetVolumeStepInfo(out uint step, out uint stepCount);
        [PreserveSig] int VolumeStepUp(ref Guid ctx);
        [PreserveSig] int VolumeStepDown(ref Guid ctx);
        [PreserveSig] int QueryHardwareSupport(out uint mask);
        [PreserveSig] int GetVolumeRange(out float min, out float max, out float inc);
    }

    [ComImport, Guid("657804FA-D6AD-4496-8A60-352752AF4F89"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IAudioEndpointVolumeCallback
    {
        [PreserveSig] int OnNotify(IntPtr notifyData);
    }

    [ComImport, Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IMMNotificationClient
    {
        void OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string id, int newState);
        void OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string id);
        void OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string id);
        void OnDefaultDeviceChanged(int flow, int role, [MarshalAs(UnmanagedType.LPWStr)] string id);
        void OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string id, PROPERTYKEY key);
    }
}
