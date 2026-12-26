using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace RemoteDesk
{
    // ------------------------------------------------------------------ Win32
    static class Native
    {
        public const int INPUT_MOUSE = 0;
        public const int INPUT_KEYBOARD = 1;

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT { public int X; public int Y; }

        [StructLayout(LayoutKind.Sequential)]
        public struct MOUSEINPUT
        {
            public int dx;
            public int dy;
            public uint mouseData;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Explicit)]
        public struct INPUTUNION
        {
            [FieldOffset(0)] public MOUSEINPUT mi;
            [FieldOffset(0)] public KEYBDINPUT ki;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct INPUT
        {
            public uint type;
            public INPUTUNION U;
        }

        [DllImport("user32.dll", SetLastError = true)]
        public static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();

        [DllImport("user32.dll")]
        public static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("user32.dll")]
        public static extern uint MapVirtualKey(uint uCode, uint uMapType);

        [DllImport("user32.dll")]
        public static extern short GetAsyncKeyState(int vKey);
    }

    // ------------------------------------------------------------------ Ввод на удалённом ПК
    static class InputSender
    {
        const uint MOUSEEVENTF_MOVE = 0x0001;
        const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
        const uint MOUSEEVENTF_LEFTUP = 0x0004;
        const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
        const uint MOUSEEVENTF_RIGHTUP = 0x0010;
        const uint MOUSEEVENTF_MIDDLEDOWN = 0x0020;
        const uint MOUSEEVENTF_MIDDLEUP = 0x0040;
        const uint MOUSEEVENTF_WHEEL = 0x0800;
        const uint MOUSEEVENTF_ABSOLUTE = 0x8000;

        const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
        const uint KEYEVENTF_KEYUP = 0x0002;
        const uint KEYEVENTF_UNICODE = 0x0004;

        static void Send(Native.INPUT inp)
        {
            Native.INPUT[] arr = new Native.INPUT[] { inp };
            Native.SendInput(1, arr, Marshal.SizeOf(typeof(Native.INPUT)));
        }

        public static void MouseMoveAbs(int x, int y, int screenW, int screenH)
        {
            if (screenW <= 1 || screenH <= 1) return;
            int dx = (int)Math.Round(x * 65535.0 / (screenW - 1));
            int dy = (int)Math.Round(y * 65535.0 / (screenH - 1));
            Native.INPUT inp = new Native.INPUT();
            inp.type = Native.INPUT_MOUSE;
            inp.U.mi.dx = dx;
            inp.U.mi.dy = dy;
            inp.U.mi.dwFlags = MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE;
            Send(inp);
        }

        public static void MouseButton(int button, bool down)
        {
            uint flag;
            if (button == 2) flag = down ? MOUSEEVENTF_RIGHTDOWN : MOUSEEVENTF_RIGHTUP;
            else if (button == 3) flag = down ? MOUSEEVENTF_MIDDLEDOWN : MOUSEEVENTF_MIDDLEUP;
            else flag = down ? MOUSEEVENTF_LEFTDOWN : MOUSEEVENTF_LEFTUP;
            Native.INPUT inp = new Native.INPUT();
            inp.type = Native.INPUT_MOUSE;
            inp.U.mi.dwFlags = flag;
            Send(inp);
        }

        public static void MouseWheel(int delta)
        {
            Native.INPUT inp = new Native.INPUT();
            inp.type = Native.INPUT_MOUSE;
            inp.U.mi.mouseData = unchecked((uint)delta);
            inp.U.mi.dwFlags = MOUSEEVENTF_WHEEL;
            Send(inp);
        }

        static bool IsExtended(int vk)
        {
            switch (vk)
            {
                case 0x21: case 0x22: case 0x23: case 0x24:
                case 0x25: case 0x26: case 0x27: case 0x28:
                case 0x2D: case 0x2E: case 0x5B: case 0x5C:
                case 0x5D: case 0x90: case 0xA3: case 0xA5:
                    return true;
                default:
                    return false;
            }
        }

        public static void Key(int vk, bool down)
        {
            Native.INPUT inp = new Native.INPUT();
            inp.type = Native.INPUT_KEYBOARD;
            inp.U.ki.wVk = (ushort)vk;
            inp.U.ki.wScan = (ushort)Native.MapVirtualKey((uint)vk, 0);
            uint flags = down ? 0u : KEYEVENTF_KEYUP;
            if (IsExtended(vk)) flags |= KEYEVENTF_EXTENDEDKEY;
            inp.U.ki.dwFlags = flags;
            Send(inp);
        }

        public static void UnicodeChar(char ch)
        {
            Native.INPUT[] arr = new Native.INPUT[2];
            for (int i = 0; i < 2; i++)
            {
                arr[i] = new Native.INPUT();
                arr[i].type = Native.INPUT_KEYBOARD;
                arr[i].U.ki.wVk = 0;
                arr[i].U.ki.wScan = (ushort)ch;
                arr[i].U.ki.dwFlags = KEYEVENTF_UNICODE | (i == 1 ? KEYEVENTF_KEYUP : 0u);
            }
            Native.SendInput(2, arr, Marshal.SizeOf(typeof(Native.INPUT)));
        }
    }

    // ------------------------------------------------------------------ Захват экрана
    static class ScreenCapture
    {
        public static byte[] CaptureJpeg(out int outW, out int outH)
        {
            return CaptureJpeg(out outW, out outH, false);
        }

        // hd = false: обычный поток (ширина до 1280 px, JPEG 50),
        // hd = true : HD-режим при увеличении на телефоне (полное разрешение
        //             экрана до 2560 px, JPEG 80).
        public static byte[] CaptureJpeg(out int outW, out int outH, bool hd)
        {
            Rectangle bounds = Screen.PrimaryScreen.Bounds;
            int sw = bounds.Width;
            int sh = bounds.Height;
            int maxWidth = hd ? 2560 : 1280;
            long jpegQuality = hd ? 80L : 50L;
            int w = sw;
            int h = sh;
            if (sw > maxWidth)
            {
                w = maxWidth;
                h = (int)Math.Round(sh * (double)maxWidth / sw);
            }
            outW = w;
            outH = h;

            using (Bitmap full = new Bitmap(sw, sh, PixelFormat.Format24bppRgb))
            {
                using (Graphics g = Graphics.FromImage(full))
                {
                    g.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, bounds.Size, CopyPixelOperation.SourceCopy);
                }
                Bitmap scaled = null;
                try
                {
                    Bitmap target = full;
                    if (w != sw || h != sh)
                    {
                        scaled = new Bitmap(w, h, PixelFormat.Format24bppRgb);
                        using (Graphics g2 = Graphics.FromImage(scaled))
                        {
                            g2.InterpolationMode = InterpolationMode.HighQualityBilinear;
                            g2.PixelOffsetMode = PixelOffsetMode.HighQuality;
                            g2.SmoothingMode = SmoothingMode.HighSpeed;
                            g2.DrawImage(full, new Rectangle(0, 0, w, h), new Rectangle(0, 0, sw, sh), GraphicsUnit.Pixel);
                        }
                        target = scaled;
                    }
                    ImageCodecInfo jpegCodec = null;
                    foreach (ImageCodecInfo c in ImageCodecInfo.GetImageEncoders())
                    {
                        if (c.FormatID == ImageFormat.Jpeg.Guid) { jpegCodec = c; break; }
                    }
                    using (MemoryStream ms = new MemoryStream())
                    {
                        EncoderParameters ep = new EncoderParameters(1);
                        ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, jpegQuality);
                        target.Save(ms, jpegCodec, ep);
                        return ms.ToArray();
                    }
                }
                finally
                {
                    if (scaled != null) scaled.Dispose();
                }
            }
        }
    }

    // ------------------------------------------------------------------ Протокол
    static class Msg
    {
        public const byte Auth = 1;
        public const byte AuthResult = 2;
        public const byte ScreenFrame = 10;
        public const byte MouseMove = 20;
        public const byte MouseButton = 21;
        public const byte MouseWheel = 22;
        public const byte Key = 23;
        public const byte Unicode = 24;
        public const byte Chat = 30;
        public const byte Permissions = 40;
        public const byte Quality = 41;   // клиент -> сервер: 1 = HD (при увеличении), 0 = обычный
    }

    class FrameMsg
    {
        public byte Type;
        public byte[] Data;
    }

    static class Protocol
    {
        public static void WriteInt(byte[] b, int off, int v)
        {
            b[off] = (byte)(v & 0xFF);
            b[off + 1] = (byte)((v >> 8) & 0xFF);
            b[off + 2] = (byte)((v >> 16) & 0xFF);
            b[off + 3] = (byte)((v >> 24) & 0xFF);
        }

        public static int ReadInt(byte[] b, int off)
        {
            return b[off] | (b[off + 1] << 8) | (b[off + 2] << 16) | (b[off + 3] << 24);
        }

        public static void WriteU16(byte[] b, int off, int v)
        {
            b[off] = (byte)(v & 0xFF);
            b[off + 1] = (byte)((v >> 8) & 0xFF);
        }

        public static int ReadU16(byte[] b, int off)
        {
            return b[off] | (b[off + 1] << 8);
        }

        public static void WriteFrame(Stream s, byte type, byte[] data)
        {
            if (data == null) data = new byte[0];
            byte[] header = new byte[5];
            WriteInt(header, 0, data.Length);
            header[4] = type;
            s.Write(header, 0, 5);
            if (data.Length > 0) s.Write(data, 0, data.Length);
            s.Flush();
        }

        public static FrameMsg ReadFrame(Stream s)
        {
            byte[] h = ReadExact(s, 5);
            if (h == null) return null;
            int len = ReadInt(h, 0);
            if (len < 0 || len > 50 * 1024 * 1024) throw new IOException("Некорректный размер кадра");
            byte[] data = new byte[0];
            if (len > 0)
            {
                data = ReadExact(s, len);
                if (data == null) return null;
            }
            FrameMsg f = new FrameMsg();
            f.Type = h[4];
            f.Data = data;
            return f;
        }

        static byte[] ReadExact(Stream s, int n)
        {
            byte[] buf = new byte[n];
            int off = 0;
            while (off < n)
            {
                int r = s.Read(buf, off, n - off);
                if (r <= 0) return null;
                off += r;
            }
            return buf;
        }
    }

    // ------------------------------------------------------------------ Настройки
    static class AppSettings
    {
        public static string Dir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RemoteDesk"); }
        }

        public static string FilePath
        {
            get { return Path.Combine(Dir, "settings.ini"); }
        }

        public static Dictionary<string, string> Load()
        {
            Dictionary<string, string> d = new Dictionary<string, string>();
            try
            {
                if (File.Exists(FilePath))
                {
                    foreach (string line in File.ReadAllLines(FilePath, Encoding.UTF8))
                    {
                        int i = line.IndexOf('=');
                        if (i > 0) d[line.Substring(0, i).Trim()] = line.Substring(i + 1).Trim();
                    }
                }
            }
            catch { }
            return d;
        }

        public static void Save(Dictionary<string, string> d)
        {
            try
            {
                Directory.CreateDirectory(Dir);
                List<string> lines = new List<string>();
                foreach (KeyValuePair<string, string> kv in d) lines.Add(kv.Key + "=" + kv.Value);
                File.WriteAllLines(FilePath, lines.ToArray(), Encoding.UTF8);
            }
            catch { }
        }
    }

    // ------------------------------------------------------------------ TLS-сертификат
    static class CertStore
    {
        const string PfxPassword = "RemoteDeskLocalKey";

        public static X509Certificate2 GetOrCreateCert()
        {
            string dir = AppSettings.Dir;
            Directory.CreateDirectory(dir);
            string pfxPath = Path.Combine(dir, "server.pfx");
            if (File.Exists(pfxPath))
            {
                try
                {
                    X509Certificate2 loaded = new X509Certificate2(pfxPath, PfxPassword, X509KeyStorageFlags.Exportable | X509KeyStorageFlags.UserKeySet);
                    if (loaded.HasPrivateKey) return loaded;
                }
                catch { }
            }
            using (RSA rsa = RSA.Create(2048))
            {
                CertificateRequest req = new CertificateRequest("CN=RemoteDesk", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                X509Certificate2 cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(10));
                if (!cert.HasPrivateKey) cert = cert.CopyWithPrivateKey(rsa);
                byte[] pfx = cert.Export(X509ContentType.Pfx, PfxPassword);
                File.WriteAllBytes(pfxPath, pfx);
                return new X509Certificate2(pfx, PfxPassword, X509KeyStorageFlags.Exportable | X509KeyStorageFlags.UserKeySet);
            }
        }
    }

    // ------------------------------------------------------------------ Брандмауэр Windows
    static class FirewallHelper
    {
        public const string ProgramRuleName = "RemoteDesk Inbound";
        public const string PortRulePrefix = "RemoteDesk Port ";

        // true — есть разрешающее входящее правило для нашего exe или порта в активном профиле сети;
        // false — нет; null — не удалось проверить.
        public static bool? HasAllowRule(string exePath, int port)
        {
            try
            {
                Type t = Type.GetTypeFromProgID("HNetCfg.FwPolicy2");
                if (t == null) return null;
                object policy = Activator.CreateInstance(t);
                int currentProfiles = Convert.ToInt32(t.InvokeMember("CurrentProfileTypes", BindingFlags.GetProperty, null, policy, null));
                object rulesObj = t.InvokeMember("Rules", BindingFlags.GetProperty, null, policy, null);
                IEnumerable rules = rulesObj as IEnumerable;
                if (rules == null) return null;
                string portStr = port.ToString();
                foreach (object rule in rules)
                {
                    try
                    {
                        Type rt = rule.GetType();
                        bool enabled = Convert.ToBoolean(rt.InvokeMember("Enabled", BindingFlags.GetProperty, null, rule, null));
                        if (!enabled) continue;
                        int direction = Convert.ToInt32(rt.InvokeMember("Direction", BindingFlags.GetProperty, null, rule, null));
                        if (direction != 1) continue;          // 1 = входящее
                        int action = Convert.ToInt32(rt.InvokeMember("Action", BindingFlags.GetProperty, null, rule, null));
                        if (action != 1) continue;             // 1 = разрешить
                        int profiles = Convert.ToInt32(rt.InvokeMember("Profiles", BindingFlags.GetProperty, null, rule, null));
                        if ((profiles & currentProfiles) == 0) continue;
                        string app = Convert.ToString(rt.InvokeMember("ApplicationName", BindingFlags.GetProperty, null, rule, null)) ?? "";
                        if (app.Length > 0)
                        {
                            if (string.Equals(app, exePath, StringComparison.OrdinalIgnoreCase)) return true;
                            continue;
                        }
                        // Правило по порту (без привязки к программе)
                        int proto = Convert.ToInt32(rt.InvokeMember("Protocol", BindingFlags.GetProperty, null, rule, null));
                        if (proto != 6 && proto != 256) continue;  // 6 = TCP, 256 = любой
                        string localPorts = Convert.ToString(rt.InvokeMember("LocalPorts", BindingFlags.GetProperty, null, rule, null)) ?? "";
                        if (PortListContains(localPorts, portStr)) return true;
                    }
                    catch { }
                }
                return false;
            }
            catch { return null; }
        }

        static bool PortListContains(string list, string port)
        {
            if (string.IsNullOrEmpty(list)) return false;
            string[] parts = list.Split(',');
            for (int i = 0; i < parts.Length; i++)
            {
                string p = parts[i].Trim();
                if (p == "*" || p == port) return true;
                int dash = p.IndexOf('-');
                if (dash > 0)
                {
                    int a, b, v;
                    if (int.TryParse(p.Substring(0, dash), out a) && int.TryParse(p.Substring(dash + 1), out b) && int.TryParse(port, out v) && v >= a && v <= b) return true;
                }
            }
            return false;
        }

        // PowerShell-скрипт: удаляет старые правила RemoteDesk и добавляет входящие только из локальной сети (Wi-Fi/LAN).
        public static string BuildSetupScript(string exePath, int port)
        {
            string exe = (exePath ?? "").Replace("'", "''");
            string p = port.ToString();
            StringBuilder sb = new StringBuilder();
            sb.Append("$ErrorActionPreference='Stop'; ");
            sb.Append("Get-NetFirewallRule -DisplayName '" + ProgramRuleName + "' -ErrorAction SilentlyContinue | Remove-NetFirewallRule; ");
            sb.Append("New-NetFirewallRule -DisplayName '" + ProgramRuleName + "' -Direction Inbound -Program '" + exe + "' -Action Allow -Profile Any -RemoteAddress LocalSubnet | Out-Null; ");
            sb.Append("Get-NetFirewallRule -DisplayName '" + PortRulePrefix + p + "' -ErrorAction SilentlyContinue | Remove-NetFirewallRule; ");
            sb.Append("New-NetFirewallRule -DisplayName '" + PortRulePrefix + p + "' -Direction Inbound -Protocol TCP -LocalPort " + p + " -Action Allow -Profile Any -RemoteAddress LocalSubnet | Out-Null; ");
            sb.Append("exit 0");
            return sb.ToString();
        }
    }

    // ------------------------------------------------------------------ Сервер
    class RemoteServer
    {
        TcpListener listener;
        Thread acceptThread;
        Thread clientThread;
        volatile bool running;
        volatile bool clientConnected;
        public volatile bool AllowMouse = true;
        public volatile bool AllowKeyboard = true;
        public volatile bool AllowChat = true;
        volatile int frameW;
        volatile int frameH;
        volatile bool hdQuality;   // HD-режим: запрошен клиентом при увеличении экрана
        int busy;
        string password = "";
        X509Certificate2 cert;
        TcpClient currentClient;
        SslStream currentStream;
        readonly object sendLock = new object();
        Thread screenThread;

        public event Action<string> OnLog;
        public event Action OnClientConnected;
        public event Action<string> OnClientDisconnected;
        public event Action<string> OnChat;

        public bool IsRunning { get { return running; } }
        public bool HasClient { get { return clientConnected; } }

        void Log(string m)
        {
            Action<string> h = OnLog;
            if (h != null) h(m);
        }

        public void Start(int port, string pwd)
        {
            if (running) return;
            password = pwd ?? "";
            cert = CertStore.GetOrCreateCert();
            listener = new TcpListener(IPAddress.Any, port);
            listener.Start();
            running = true;
            acceptThread = new Thread(AcceptLoop);
            acceptThread.IsBackground = true;
            acceptThread.Start();
            Log("Приём включён, порт " + port);
        }

        public void Stop()
        {
            if (!running) return;
            running = false;
            try { listener.Stop(); } catch { }
            CloseCurrent();
            Thread th = clientThread;
            if (th != null) { try { th.Join(1500); } catch { } }
            Log("Приём остановлен");
        }

        void CloseCurrent()
        {
            lock (sendLock)
            {
                try { if (currentStream != null) currentStream.Close(); } catch { }
                try { if (currentClient != null) currentClient.Close(); } catch { }
                currentStream = null;
                currentClient = null;
            }
        }

        void AcceptLoop()
        {
            while (running)
            {
                TcpClient tcp;
                try { tcp = listener.AcceptTcpClient(); }
                catch { break; }
                if (!running) { try { tcp.Close(); } catch { } break; }
                if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
                {
                    TcpClient c = tcp;
                    ThreadPool.QueueUserWorkItem(delegate(object state) { RejectBusy(c); });
                }
                else
                {
                    TcpClient c = tcp;
                    Thread th = new Thread(delegate(object state) { HandleClient(c); });
                    th.IsBackground = true;
                    clientThread = th;
                    th.Start();
                }
            }
        }

        void RejectBusy(TcpClient tcp)
        {
            try
            {
                tcp.NoDelay = true;
                using (SslStream ssl = new SslStream(tcp.GetStream(), false))
                {
                    ssl.AuthenticateAsServer(cert, false, SslProtocols.Tls12, false);
                    Protocol.ReadFrame(ssl);
                    byte[] text = Encoding.UTF8.GetBytes("К этому компьютеру уже подключён другой пользователь");
                    byte[] data = new byte[1 + text.Length];
                    data[0] = 0;
                    Buffer.BlockCopy(text, 0, data, 1, text.Length);
                    Protocol.WriteFrame(ssl, Msg.AuthResult, data);
                    Thread.Sleep(120);
                }
            }
            catch { }
            try { tcp.Close(); } catch { }
        }

        void HandleClient(TcpClient tcp)
        {
            bool wasConnected = false;
            SslStream ssl = null;
            try
            {
                tcp.NoDelay = true;
                ssl = new SslStream(tcp.GetStream(), false);
                ssl.AuthenticateAsServer(cert, false, SslProtocols.Tls12, false);
                FrameMsg f = Protocol.ReadFrame(ssl);
                if (f == null || f.Type != Msg.Auth) return;
                string given = Encoding.UTF8.GetString(f.Data);
                if (!string.Equals(given, password, StringComparison.Ordinal))
                {
                    byte[] text = Encoding.UTF8.GetBytes("Неверный пароль");
                    byte[] data = new byte[1 + text.Length];
                    data[0] = 0;
                    Buffer.BlockCopy(text, 0, data, 1, text.Length);
                    Protocol.WriteFrame(ssl, Msg.AuthResult, data);
                    Thread.Sleep(120);
                    return;
                }
                Protocol.WriteFrame(ssl, Msg.AuthResult, new byte[] { 1 });
                lock (sendLock)
                {
                    currentStream = ssl;
                    currentClient = tcp;
                }
                clientConnected = true;
                wasConnected = true;
                hdQuality = false;
                SendPermissions();
                Log("Клиент подключён: " + SafeRemote(tcp));
                Action hc = OnClientConnected;
                if (hc != null) hc();
                screenThread = new Thread(ScreenLoop);
                screenThread.IsBackground = true;
                screenThread.Start();
                ReadLoop(ssl);
            }
            catch (Exception ex)
            {
                if (running) Log("Ошибка соединения: " + ex.Message);
            }
            finally
            {
                if (wasConnected)
                {
                    clientConnected = false;
                    hdQuality = false;
                    CloseCurrent();
                    Log("Клиент отключён");
                    Action<string> hd = OnClientDisconnected;
                    if (hd != null) hd("Соединение закрыто");
                }
                else
                {
                    try { if (ssl != null) ssl.Close(); } catch { }
                    try { tcp.Close(); } catch { }
                }
                Interlocked.Exchange(ref busy, 0);
            }
        }

        static string SafeRemote(TcpClient tcp)
        {
            try
            {
                IPEndPoint ep = tcp.Client.RemoteEndPoint as IPEndPoint;
                if (ep != null) return ep.Address.ToString();
            }
            catch { }
            return "неизвестный адрес";
        }

        void ScreenLoop()
        {
            while (clientConnected && running)
            {
                try
                {
                    int w;
                    int h;
                    byte[] jpeg = ScreenCapture.CaptureJpeg(out w, out h, hdQuality);
                    frameW = w;
                    frameH = h;
                    byte[] payload = new byte[8 + jpeg.Length];
                    Protocol.WriteInt(payload, 0, w);
                    Protocol.WriteInt(payload, 4, h);
                    Buffer.BlockCopy(jpeg, 0, payload, 8, jpeg.Length);
                    lock (sendLock)
                    {
                        if (!clientConnected || currentStream == null) break;
                        Protocol.WriteFrame(currentStream, Msg.ScreenFrame, payload);
                    }
                }
                catch
                {
                    try { CloseCurrent(); } catch { }
                    break;
                }
                Thread.Sleep(100);
            }
        }

        void ReadLoop(SslStream ssl)
        {
            while (clientConnected && running)
            {
                FrameMsg f = Protocol.ReadFrame(ssl);
                if (f == null) break;
                // Проверка разрешений: сервер сам отбрасывает запрещённые действия.
                if ((f.Type == Msg.MouseMove || f.Type == Msg.MouseButton || f.Type == Msg.MouseWheel) && !AllowMouse) continue;
                if ((f.Type == Msg.Key || f.Type == Msg.Unicode) && !AllowKeyboard) continue;
                if (f.Type == Msg.Chat && !AllowChat)
                {
                    Log("Сообщение чата не доставлено: чат запрещён в разрешениях.");
                    continue;
                }
                switch (f.Type)
                {
                    case Msg.Quality:
                        if (f.Data.Length >= 1)
                        {
                            bool hd = f.Data[0] != 0;
                            if (hd != hdQuality) Log(hd ? "Клиент включил HD-качество (увеличение экрана)" : "Клиент вернул обычное качество");
                            hdQuality = hd;
                        }
                        break;
                    case Msg.MouseMove:
                        if (f.Data.Length >= 4) MoveMouse(Protocol.ReadU16(f.Data, 0), Protocol.ReadU16(f.Data, 2));
                        break;
                    case Msg.MouseButton:
                        if (f.Data.Length >= 2) InputSender.MouseButton(f.Data[0], f.Data[1] != 0);
                        break;
                    case Msg.MouseWheel:
                        if (f.Data.Length >= 4) InputSender.MouseWheel(Protocol.ReadInt(f.Data, 0));
                        break;
                    case Msg.Key:
                        if (f.Data.Length >= 5) InputSender.Key(Protocol.ReadInt(f.Data, 0), f.Data[4] != 0);
                        break;
                    case Msg.Unicode:
                        if (f.Data.Length >= 2) InputSender.UnicodeChar((char)Protocol.ReadU16(f.Data, 0));
                        break;
                    case Msg.Chat:
                        string text = Encoding.UTF8.GetString(f.Data);
                        Action<string> hchat = OnChat;
                        if (hchat != null) hchat(text);
                        break;
                }
            }
        }

        void MoveMouse(int fx, int fy)
        {
            int fw = frameW;
            int fh = frameH;
            if (fw <= 1 || fh <= 1) return;
            int sw = Screen.PrimaryScreen.Bounds.Width;
            int sh = Screen.PrimaryScreen.Bounds.Height;
            int rx = (int)Math.Round(fx * (sw - 1) / (double)(fw - 1));
            int ry = (int)Math.Round(fy * (sh - 1) / (double)(fh - 1));
            if (rx < 0) rx = 0;
            if (rx > sw - 1) rx = sw - 1;
            if (ry < 0) ry = 0;
            if (ry > sh - 1) ry = sh - 1;
            InputSender.MouseMoveAbs(rx, ry, sw, sh);
        }

        public bool SendPermissions()
        {
            if (!clientConnected) return false;
            byte mask = (byte)((AllowMouse ? 1 : 0) | (AllowKeyboard ? 2 : 0) | (AllowChat ? 4 : 0));
            try
            {
                lock (sendLock)
                {
                    if (currentStream == null) return false;
                    Protocol.WriteFrame(currentStream, Msg.Permissions, new byte[] { mask });
                }
                return true;
            }
            catch
            {
                try { CloseCurrent(); } catch { }
                return false;
            }
        }

        public bool SendChat(string text)
        {
            if (!AllowChat) return false;
            if (!clientConnected || string.IsNullOrEmpty(text)) return false;
            try
            {
                lock (sendLock)
                {
                    if (currentStream == null) return false;
                    Protocol.WriteFrame(currentStream, Msg.Chat, Encoding.UTF8.GetBytes(text));
                }
                return true;
            }
            catch
            {
                try { CloseCurrent(); } catch { }
                return false;
            }
        }
    }

    // ------------------------------------------------------------------ Клиент
    class RemoteClient
    {
        TcpClient tcp;
        SslStream ssl;
        Thread readThread;
        volatile bool connected;
        int disconnectNotified;
        readonly object sendLock = new object();

        public event Action<byte[], int, int> OnFrame;
        public event Action<string> OnChat;
        public event Action<string> OnDisconnected;
        public event Action<bool, bool, bool> OnPermissions;

        public volatile bool AllowMouse = true;
        public volatile bool AllowKeyboard = true;
        public volatile bool AllowChat = true;

        public bool IsConnected { get { return connected; } }

        public bool Connect(string host, int port, string password, out string error)
        {
            error = null;
            connected = false;
            Interlocked.Exchange(ref disconnectNotified, 0);
            try
            {
                tcp = new TcpClient();
                IAsyncResult ar = tcp.BeginConnect(host, port, null, null);
                if (!ar.AsyncWaitHandle.WaitOne(5000, false))
                {
                    error = "Сервер не отвечает (таймаут 5 с)";
                    CloseQuiet();
                    return false;
                }
                tcp.EndConnect(ar);
                tcp.NoDelay = true;
                ssl = new SslStream(tcp.GetStream(), false, ValidateServerCertificate);
                ssl.AuthenticateAsClient(host, null, SslProtocols.Tls12, false);
                Protocol.WriteFrame(ssl, Msg.Auth, Encoding.UTF8.GetBytes(password ?? ""));
                FrameMsg f = Protocol.ReadFrame(ssl);
                if (f == null)
                {
                    error = "Сервер закрыл соединение";
                    CloseQuiet();
                    return false;
                }
                if (f.Type != Msg.AuthResult || f.Data.Length < 1 || f.Data[0] != 1)
                {
                    error = (f.Data != null && f.Data.Length > 1) ? Encoding.UTF8.GetString(f.Data, 1, f.Data.Length - 1) : "Доступ запрещён";
                    CloseQuiet();
                    return false;
                }
                connected = true;
                readThread = new Thread(ReadLoop);
                readThread.IsBackground = true;
                readThread.Start();
                return true;
            }
            catch (Exception ex)
            {
                error = FriendlyError(ex);
                CloseQuiet();
                return false;
            }
        }

        static bool ValidateServerCertificate(object sender, X509Certificate certificate, X509Chain chain, SslPolicyErrors sslPolicyErrors)
        {
            return true;
        }

        static string FriendlyError(Exception ex)
        {
            SocketException se = ex as SocketException;
            if (se != null)
            {
                if (se.SocketErrorCode == SocketError.ConnectionRefused) return "Сервер не запущен или порт закрыт (в соединении отказано)";
                if (se.SocketErrorCode == SocketError.HostNotFound) return "Адрес не найден";
                if (se.SocketErrorCode == SocketError.TimedOut) return "Таймаут подключения";
            }
            return ex.Message;
        }

        void ReadLoop()
        {
            try
            {
                while (connected)
                {
                    FrameMsg f = Protocol.ReadFrame(ssl);
                    if (f == null) break;
                    if (f.Type == Msg.ScreenFrame)
                    {
                        if (f.Data.Length >= 8)
                        {
                            int w = Protocol.ReadInt(f.Data, 0);
                            int h = Protocol.ReadInt(f.Data, 4);
                            byte[] jpeg = new byte[f.Data.Length - 8];
                            Buffer.BlockCopy(f.Data, 8, jpeg, 0, jpeg.Length);
                            Action<byte[], int, int> hf = OnFrame;
                            if (hf != null) hf(jpeg, w, h);
                        }
                    }
                    else if (f.Type == Msg.Chat)
                    {
                        Action<string> hc = OnChat;
                        if (hc != null) hc(Encoding.UTF8.GetString(f.Data));
                    }
                    else if (f.Type == Msg.Permissions)
                    {
                        if (f.Data.Length >= 1)
                        {
                            byte mask = f.Data[0];
                            AllowMouse = (mask & 1) != 0;
                            AllowKeyboard = (mask & 2) != 0;
                            AllowChat = (mask & 4) != 0;
                            Action<bool, bool, bool> hp = OnPermissions;
                            if (hp != null) hp(AllowMouse, AllowKeyboard, AllowChat);
                        }
                    }
                }
            }
            catch { }
            connected = false;
            NotifyDisconnected("Соединение закрыто");
        }

        void NotifyDisconnected(string reason)
        {
            if (Interlocked.Exchange(ref disconnectNotified, 1) == 0)
            {
                Action<string> h = OnDisconnected;
                if (h != null) h(reason);
            }
        }

        public void Close()
        {
            bool was = connected;
            connected = false;
            CloseQuiet();
            if (was) NotifyDisconnected("Отключено");
        }

        void CloseQuiet()
        {
            lock (sendLock)
            {
                try { if (ssl != null) ssl.Close(); } catch { }
                try { if (tcp != null) tcp.Close(); } catch { }
                ssl = null;
                tcp = null;
            }
        }

        bool Send(byte type, byte[] data)
        {
            if (!connected || ssl == null) return false;
            try
            {
                lock (sendLock)
                {
                    Protocol.WriteFrame(ssl, type, data);
                }
                return true;
            }
            catch
            {
                connected = false;
                CloseQuiet();
                NotifyDisconnected("Соединение потеряно");
                return false;
            }
        }

        public void SendMouseMove(int fx, int fy)
        {
            byte[] d = new byte[4];
            Protocol.WriteU16(d, 0, fx);
            Protocol.WriteU16(d, 2, fy);
            Send(Msg.MouseMove, d);
        }

        public void SendMouseButton(int button, bool down)
        {
            Send(Msg.MouseButton, new byte[] { (byte)button, (byte)(down ? 1 : 0) });
        }

        public void SendMouseWheel(int delta)
        {
            byte[] d = new byte[4];
            Protocol.WriteInt(d, 0, delta);
            Send(Msg.MouseWheel, d);
        }

        public void SendKey(int vk, bool down)
        {
            byte[] d = new byte[5];
            Protocol.WriteInt(d, 0, vk);
            d[4] = (byte)(down ? 1 : 0);
            Send(Msg.Key, d);
        }

        public void SendUnicode(char ch)
        {
            byte[] d = new byte[2];
            Protocol.WriteU16(d, 0, ch);
            Send(Msg.Unicode, d);
        }

        public void SendChat(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            Send(Msg.Chat, Encoding.UTF8.GetBytes(text));
        }
    }

    // ------------------------------------------------------------------ Область просмотра экрана
    class ScreenView : PictureBox
    {
        public int FrameW;
        public int FrameH;

        public ScreenView()
        {
            BackColor = Color.Black;
            SizeMode = PictureBoxSizeMode.Zoom;
            TabStop = true;
        }

        public bool HasFrame
        {
            get { return FrameW > 0 && FrameH > 0; }
        }

        protected override bool IsInputKey(Keys keyData)
        {
            return true;
        }

        public void SetFrame(Image img, int w, int h)
        {
            System.Drawing.Image old = this.Image;
            this.Image = img;
            FrameW = w;
            FrameH = h;
            if (old != null) old.Dispose();
        }

        public void ClearFrame()
        {
            System.Drawing.Image old = this.Image;
            this.Image = null;
            FrameW = 0;
            FrameH = 0;
            if (old != null) old.Dispose();
        }

        public bool TryMapPoint(int x, int y, out int fx, out int fy)
        {
            fx = 0;
            fy = 0;
            if (!HasFrame || Width <= 0 || Height <= 0) return false;
            double scale = Math.Min(Width / (double)FrameW, Height / (double)FrameH);
            if (scale <= 0) return false;
            double dw = FrameW * scale;
            double dh = FrameH * scale;
            double ox = (Width - dw) / 2.0;
            double oy = (Height - dh) / 2.0;
            double gx = (x - ox) / scale;
            double gy = (y - oy) / scale;
            fx = (int)Math.Round(gx);
            fy = (int)Math.Round(gy);
            if (fx < 0) fx = 0;
            if (fx > FrameW - 1) fx = FrameW - 1;
            if (fy < 0) fy = 0;
            if (fy > FrameH - 1) fy = FrameH - 1;
            return true;
        }
    }

    // ------------------------------------------------------------------ Автотест
    static class SelfTest
    {
        public static int Run(string resultPath)
        {
            StringBuilder sb = new StringBuilder();
            bool failed = false;
            RemoteServer server = null;
            RemoteClient client = null;

            Action<bool, string> check = delegate(bool cond, string msg)
            {
                sb.AppendLine((cond ? "PASS: " : "FAIL: ") + msg);
                if (!cond) failed = true;
            };

            try
            {
                X509Certificate2 cert = CertStore.GetOrCreateCert();
                check(cert != null && cert.HasPrivateKey, "TLS-сертификат создан/загружен (с приватным ключом)");

                int port = GetFreePort();
                server = new RemoteServer();
                List<string> serverChat = new List<string>();
                AutoResetEvent serverChatEvent = new AutoResetEvent(false);
                AutoResetEvent connectedEvent = new AutoResetEvent(false);
                AutoResetEvent disconnectedEvent = new AutoResetEvent(false);
                server.OnChat += delegate(string text)
                {
                    lock (serverChat) { serverChat.Add(text); }
                    serverChatEvent.Set();
                };
                server.OnClientConnected += delegate { connectedEvent.Set(); };
                server.OnClientDisconnected += delegate(string reason) { disconnectedEvent.Set(); };
                server.Start(port, "test-pass-1234");
                check(server.IsRunning, "Сервер запущен на порту " + port);

                RemoteClient bad = new RemoteClient();
                string badErr;
                bool badOk = bad.Connect("127.0.0.1", port, "wrong-password", out badErr);
                check(!badOk, "Неверный пароль отклонён: " + (badErr ?? "нет сообщения"));
                bad.Close();
                Thread.Sleep(600);

                client = new RemoteClient();
                AutoResetEvent frameEvent = new AutoResetEvent(false);
                AutoResetEvent clientChatEvent = new AutoResetEvent(false);
                string clientChatText = null;
                byte[] firstJpeg = null;
                int fw = 0;
                int fh = 0;
                client.OnFrame += delegate(byte[] jpeg, int w, int h)
                {
                    if (firstJpeg == null) { firstJpeg = jpeg; fw = w; fh = h; }
                    frameEvent.Set();
                };
                client.OnChat += delegate(string text) { clientChatText = text; clientChatEvent.Set(); };
                string connErr;
                bool connected = client.Connect("127.0.0.1", port, "test-pass-1234", out connErr);
                check(connected, "Клиент подключился с верным паролем" + (connected ? "" : ": " + connErr));
                check(connectedEvent.WaitOne(3000), "Сервер зафиксировал подключение");
                check(frameEvent.WaitOne(6000), "Получен кадр экрана от сервера");
                if (firstJpeg != null)
                {
                    check(fw > 0 && fh > 0, "Размер кадра " + fw + "x" + fh);
                    try
                    {
                        using (MemoryStream ms = new MemoryStream(firstJpeg))
                        using (Image img = Image.FromStream(ms))
                        {
                            check(img.Width == fw && img.Height == fh, "JPEG декодируется, размеры совпадают (" + img.Width + "x" + img.Height + ", " + firstJpeg.Length + " байт)");
                        }
                    }
                    catch (Exception ex)
                    {
                        check(false, "JPEG не декодируется: " + ex.Message);
                    }
                }

                // Разрешения: сервер транслирует их клиенту и сам отбрасывает запрещённые действия
                AutoResetEvent permEvent = new AutoResetEvent(false);
                bool pm = true, pk = true, pc = true;
                client.OnPermissions += delegate(bool m, bool k, bool c)
                {
                    pm = m; pk = k; pc = c;
                    permEvent.Set();
                };
                permEvent.Reset();
                server.SendPermissions();
                bool permInit = permEvent.WaitOne(3000);
                check(permInit && pm && pk && pc, "Разрешения по умолчанию: мышь, клавиатура, чат — разрешены");
                server.AllowChat = false;
                permEvent.Reset();
                server.SendPermissions();
                bool permOff = permEvent.WaitOne(3000);
                check(permOff && !pc, "Сервер сообщил клиенту: чат запрещён");
                client.SendChat("запрещённый-чат");
                bool forbiddenEvent = serverChatEvent.WaitOne(700);
                bool containsForbidden = false;
                lock (serverChat) { containsForbidden = serverChat.Contains("запрещённый-чат"); }
                check(!forbiddenEvent && !containsForbidden, "Чат клиента отброшен сервером, когда чат запрещён");
                bool serverSendBlocked = server.SendChat("ответ-при-запрете");
                check(!serverSendBlocked, "Отправка чата с сервера заблокирована, когда чат запрещён");
                server.AllowChat = true;
                permEvent.Reset();
                server.SendPermissions();
                bool permOn = permEvent.WaitOne(3000);
                check(permOn && pc, "Сервер вернул разрешение чата");
                serverChatEvent.Reset();

                client.SendChat("тест-чат-клиент");
                bool chatToServer = serverChatEvent.WaitOne(3000);
                bool serverGot = false;
                lock (serverChat) { serverGot = serverChat.Contains("тест-чат-клиент"); }
                check(chatToServer && serverGot, "Чат: клиент → сервер доставлен");

                server.SendChat("тест-чат-сервер");
                check(clientChatEvent.WaitOne(3000) && clientChatText == "тест-чат-сервер", "Чат: сервер → клиент доставлен");

                Thread.Sleep(300);
                int sw = Screen.PrimaryScreen.Bounds.Width;
                int sh = Screen.PrimaryScreen.Bounds.Height;
                if (fw > 1 && fh > 1 && sw > 1 && sh > 1)
                {
                    bool mouseOk = false;
                    string mouseDetails = "";
                    for (int attempt = 0; attempt < 3 && !mouseOk; attempt++)
                    {
                        Native.POINT a;
                        Native.GetCursorPos(out a);
                        // Курсор может быть на другом мониторе: приводим к основному экрану,
                        // чтобы координата кадра всегда попадала в 0..fw-1 (16-битное поле).
                        int ax = Math.Max(0, Math.Min(sw - 1, a.X));
                        int ay = Math.Max(0, Math.Min(sh - 1, a.Y));
                        int fx = (int)Math.Round(ax * (fw - 1) / (double)(sw - 1));
                        int fy = (int)Math.Round(ay * (fh - 1) / (double)(sh - 1));
                        client.SendMouseMove(fx, fy);
                        Thread.Sleep(350);
                        Native.POINT b;
                        Native.GetCursorPos(out b);
                        int expX = (int)Math.Round(fx * (sw - 1) / (double)(fw - 1));
                        int expY = (int)Math.Round(fy * (sh - 1) / (double)(fh - 1));
                        mouseOk = Math.Abs(b.X - expX) <= 4 && Math.Abs(b.Y - expY) <= 4;
                        mouseDetails = "цель (" + expX + "," + expY + "), курсор (" + b.X + "," + b.Y + "), было (" + a.X + "," + a.Y + ")";
                        if (!mouseOk)
                        {
                            Thread.Sleep(200);
                            Native.POINT c;
                            Native.GetCursorPos(out c);
                            if (Math.Abs(c.X - b.X) > 4 || Math.Abs(c.Y - b.Y) > 4) mouseDetails += " — курсор двигался посторонним вводом";
                        }
                    }
                    check(mouseOk, "Мышь: команда перемещения принята, курсор в заданной точке; " + mouseDetails);
                }

                client.SendKey(0xA0, true);
                Thread.Sleep(60);
                client.SendKey(0xA0, false);
                Thread.Sleep(250);
                check(client.IsConnected, "Клавиатура: событие Shift отправлено без разрыва соединения");

                client.Close();
                check(disconnectedEvent.WaitOne(4000), "Сервер зафиксировал отключение клиента");
                check(!server.HasClient, "Активных клиентов нет");
                server.Stop();
                check(!server.IsRunning, "Сервер остановлен");
                Thread.Sleep(400);
                server.Start(port, "test-pass-1234");
                check(server.IsRunning, "Повторный запуск сервера на том же порту");
                server.Stop();
                check(!server.IsRunning, "Повторная остановка");
            }
            catch (Exception ex)
            {
                check(false, "Исключение: " + ex.ToString());
            }
            finally
            {
                try { if (client != null) client.Close(); } catch { }
                try { if (server != null) server.Stop(); } catch { }
            }

            sb.AppendLine(failed ? "RESULT: FAILED" : "RESULT: ALL PASSED");
            try { File.WriteAllText(resultPath, sb.ToString(), Encoding.UTF8); }
            catch { }
            return failed ? 1 : 0;
        }

        static int GetFreePort()
        {
            TcpListener l = new TcpListener(IPAddress.Loopback, 0);
            l.Start();
            int port = ((IPEndPoint)l.LocalEndpoint).Port;
            l.Stop();
            return port;
        }
    }

    // ------------------------------------------------------------------ Точка входа
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            try { Native.SetProcessDPIAware(); } catch { }

            bool selftest = false;
            bool selftestGui = false;
            bool showServerPage = false;
            bool startServerForTest = false;
            int testPort = 0;
            string resultPath = Path.Combine(Path.GetTempPath(), "RemoteDesk-selftest.txt");
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--selftest") selftest = true;
                if (args[i] == "--selftest-gui") selftestGui = true;
                if (args[i] == "--page-server") showServerPage = true;
                if (args[i] == "--start-server") startServerForTest = true;
                if (args[i] == "--test-port" && i + 1 < args.Length)
                {
                    int tp;
                    if (int.TryParse(args[i + 1], out tp) && tp >= 1024 && tp <= 65535) testPort = tp;
                }
                if (args[i] == "--selftest" || args[i] == "--selftest-gui")
                {
                    if (i + 1 < args.Length && !args[i + 1].StartsWith("--")) resultPath = args[i + 1];
                }
            }

            if (selftest)
            {
                return SelfTest.Run(resultPath);
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            MainForm form = new MainForm(selftestGui);
            if (showServerPage) form.ShowServerPageForTest();
            if (startServerForTest) form.EnableServerForTest();
            if (testPort > 0) form.SetPortForTest(testPort);
            if (selftestGui)
            {
                System.Windows.Forms.Timer t = new System.Windows.Forms.Timer();
                t.Interval = 2500;
                t.Tick += delegate
                {
                    t.Stop();
                    form.ExitProgram();
                };
                form.Shown += delegate { t.Start(); };
            }
            Application.Run(form);
            if (selftestGui)
            {
                try { File.WriteAllText(resultPath, "SELFTEST-GUI OK", Encoding.UTF8); } catch { }
            }
            return 0;
        }
    }
}
