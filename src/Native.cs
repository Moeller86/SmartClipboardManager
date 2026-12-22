using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;

namespace SmartClipboard
{
    /// <summary>Alt der taler direkte med Win32: udklipsholder, genvejstast, fokus og DPI.</summary>
    public static class Native
    {
        public const int WM_HOTKEY = 0x0312, WM_CLIPBOARDUPDATE = 0x031D;
        public const uint MOD_ALT = 1, MOD_CONTROL = 2, MOD_SHIFT = 4, MOD_WIN = 8, MOD_NOREPEAT = 0x4000;
        const uint CF_UNICODETEXT = 13, GMEM_MOVEABLE = 2;

        [DllImport("user32.dll", SetLastError = true)] public static extern bool AddClipboardFormatListener(IntPtr h);
        [DllImport("user32.dll")] public static extern bool RemoveClipboardFormatListener(IntPtr h);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
        [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr h, int id);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint type);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern short VkKeyScan(char c);

        [DllImport("user32.dll", SetLastError = true)] static extern bool OpenClipboard(IntPtr h);
        [DllImport("user32.dll")] static extern bool CloseClipboard();
        [DllImport("user32.dll")] static extern bool EmptyClipboard();
        [DllImport("user32.dll")] static extern bool IsClipboardFormatAvailable(uint f);
        [DllImport("user32.dll")] static extern IntPtr GetClipboardData(uint f);
        [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetClipboardData(uint f, IntPtr mem);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterClipboardFormat(string name);
        [DllImport("kernel32.dll")] static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);
        [DllImport("kernel32.dll")] static extern IntPtr GlobalFree(IntPtr m);
        [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr m);
        [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr m);
        [DllImport("kernel32.dll")] static extern UIntPtr GlobalSize(IntPtr m);

        // De mærker password managers og Windows selv bruger til "gem ikke dette".
        static readonly uint FmtExclude = RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing");
        static readonly uint FmtIgnore = RegisterClipboardFormat("Clipboard Viewer Ignore");
        static readonly uint FmtHistory = RegisterClipboardFormat("CanIncludeInClipboardHistory");
        static readonly uint FmtCloud = RegisterClipboardFormat("CanUploadToCloudClipboard");

        static bool Open(IntPtr owner)
        {
            for (int i = 0; i < 10; i++) { if (OpenClipboard(owner)) return true; Thread.Sleep(15); }
            return false;
        }

        /// <summary>Læser tekst. Returnerer null hvis der ikke er tekst, eller kilden har bedt om ikke at blive gemt.</summary>
        /// <param name="any">Læs også det, der er mærket som privat. Må kun bruges til at sammenligne, ikke til at gemme.</param>
        public static string ReadClipboard(IntPtr owner, bool any = false)
        {
            if (!Open(owner)) return null;
            try
            {
                if (!any && (IsClipboardFormatAvailable(FmtExclude) || IsClipboardFormatAvailable(FmtIgnore))) return null;
                if (!any && IsClipboardFormatAvailable(FmtHistory))
                {
                    IntPtr d = GetClipboardData(FmtHistory), dp = d == IntPtr.Zero ? IntPtr.Zero : GlobalLock(d);
                    if (dp != IntPtr.Zero)
                    {
                        int allowed = (long)GlobalSize(d) >= 4 ? Marshal.ReadInt32(dp) : 1;
                        GlobalUnlock(d);
                        if (allowed == 0) return null;
                    }
                }
                IntPtr h = GetClipboardData(CF_UNICODETEXT);
                if (h == IntPtr.Zero) return null;
                long chars = (long)GlobalSize(h) / 2;
                if (chars > Store.MaxChars + 16) return null;
                IntPtr p = GlobalLock(h);
                if (p == IntPtr.Zero) return null;
                try
                {
                    string s = Marshal.PtrToStringUni(p, (int)chars);
                    int end = s.IndexOf('\0');
                    return end >= 0 ? s.Substring(0, end) : s;
                }
                finally { GlobalUnlock(h); }
            }
            finally { CloseClipboard(); }
        }

        static readonly uint FmtRtf = RegisterClipboardFormat("Rich Text Format");
        public static bool WriteClipboard(IntPtr owner, string text, bool secret, byte[] rtf = null)
        {
            if (!Open(owner)) return false;
            try
            {
                EmptyClipboard();
                if (rtf != null) Put(FmtRtf, rtf); // først, for programmer vælger det første de kender
                if (!Put(CF_UNICODETEXT, System.Text.Encoding.Unicode.GetBytes(text + "\0"))) return false;
                if (secret)
                {
                    Put(FmtExclude, new byte[4]); Put(FmtHistory, new byte[4]); Put(FmtCloud, new byte[4]);
                }
                return true;
            }
            finally { CloseClipboard(); }
        }

        static bool Put(uint fmt, byte[] data)
        {
            IntPtr h = GlobalAlloc(GMEM_MOVEABLE, (UIntPtr)(uint)data.Length);
            if (h == IntPtr.Zero) return false;
            IntPtr p = GlobalLock(h);
            if (p == IntPtr.Zero) { GlobalFree(h); return false; }
            Marshal.Copy(data, 0, p, data.Length);
            GlobalUnlock(h);
            if (SetClipboardData(fmt, h) != IntPtr.Zero) return true; // Windows ejer nu hukommelsen
            GlobalFree(h);
            return false;
        }

        // ---------- Tastatur ----------

        [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort vk, scan; public uint flags, time; public IntPtr extra; }
        [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int dx, dy; public uint data, flags, time; public IntPtr extra; }
        [StructLayout(LayoutKind.Explicit)] struct UNION { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
        [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public UNION u; }
        [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint n, INPUT[] inp, int size);

        static INPUT Key(ushort vk, bool up) { var i = new INPUT { type = 1 }; i.u.ki = new KEYBDINPUT { vk = vk, flags = up ? 2u : 0u }; return i; }
        public static void SendCtrlV()
        {
            var a = new[] { Key(0x11, false), Key(0x56, false), Key(0x56, true), Key(0x11, true) };
            SendInput((uint)a.Length, a, Marshal.SizeOf(typeof(INPUT)));
        }
        /// <summary>Sandt mens Shift, Ctrl, Alt, Enter eller Win holdes nede.</summary>
        public static bool ModifiersDown()
        {
            foreach (int vk in new[] { 0x10, 0x11, 0x12, 0x0D, 0x5B, 0x5C }) if ((GetAsyncKeyState(vk) & 0x8000) != 0) return true;
            return false;
        }

        // ---------- Skriv som tastetryk ----------

        [DllImport("user32.dll")] static extern IntPtr GetKeyboardLayout(uint thread);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern short VkKeyScanEx(char c, IntPtr hkl);
        [DllImport("user32.dll")] static extern uint MapVirtualKeyEx(uint code, uint type, IntPtr hkl);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ToUnicodeEx(uint vk, uint scan, byte[] state, [Out] char[] buf, int size, uint flags, IntPtr hkl);
        [DllImport("user32.dll")] static extern short GetKeyState(int vk);
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT p);
        [DllImport("user32.dll", EntryPoint = "GetWindowLong")] static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll", EntryPoint = "SetWindowLong")] static extern int SetWindowLong(IntPtr h, int i, int v);
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
        [DllImport("advapi32.dll", SetLastError = true)] static extern bool OpenProcessToken(IntPtr p, uint access, out IntPtr token);
        [DllImport("advapi32.dll", SetLastError = true)] static extern bool GetTokenInformation(IntPtr token, int cls, out int info, int size, out int used);

        public static bool KeyDown(int vk) { return (GetAsyncKeyState(vk) & 0x8000) != 0; }
        public static bool CapsLock() { return (GetKeyState(0x14) & 1) != 0; }
        public static IntPtr LayoutOf(IntPtr window) { uint pid; return GetKeyboardLayout(window == IntPtr.Zero ? 0 : GetWindowThreadProcessId(window, out pid)); }
        static uint Pid(IntPtr h) { uint pid; GetWindowThreadProcessId(h, out pid); return pid; }
        public static bool IsOwn(IntPtr h) { return Pid(h) == (uint)System.Diagnostics.Process.GetCurrentProcess().Id; }
        public static bool CursorOnOwnWindow() { POINT p; return GetCursorPos(out p) && IsOwn(WindowFromPoint(p)); }

        /// <summary>Hvilken tast giver tegnet på dette tastatur? dead betyder, at tasten venter på næste tegn.</summary>
        public static bool KeyFor(char c, IntPtr hkl, out Stroke s, out bool dead)
        {
            s = new Stroke { Char = c }; dead = false;
            short k = VkKeyScanEx(c, hkl);
            int mods = (k >> 8) & 0xFF;
            if (k == -1 || mods != 0 && mods != 1 && mods != 6 && mods != 7) return false;
            uint vk = (uint)(k & 0xFF);
            s.Scan = (ushort)MapVirtualKeyEx(vk, 0, hkl);
            s.Shift = (mods & 1) != 0; s.AltGr = mods >= 6;
            if (s.Scan == 0) return false;
            var state = new byte[256];
            if (s.Shift) state[0x10] = 0x80;
            if (s.AltGr) state[0x11] = state[0x12] = 0x80;
            // Flag 4: ændr ikke tastaturets egen tilstand.
            dead = ToUnicodeEx(vk, s.Scan, state, new char[8], 8, 4, hkl) < 0;
            return true;
        }

        static bool Send(ushort vk, ushort scan, uint flags)
        {
            var i = new INPUT { type = 1 };
            i.u.ki = new KEYBDINPUT { vk = vk, scan = scan, flags = flags };
            return SendInput(1, new[] { i }, Marshal.SizeOf(typeof(INPUT))) == 1;
        }
        /// <summary>Trykker én tast. Falsk hvis Windows afviser trykket.</summary>
        public static bool Press(Stroke s, bool unicode, int hold, IntPtr hkl)
        {
            const uint Ext = 1, Up = 2, Uni = 4, Scan = 8;
            if (unicode) return Send(0, s.Char, Uni) & Send(0, s.Char, Uni | Up);
            // Windows bruger kun tastekoden her; vk er med for miljøer, der også læser den.
            ushort vk = (ushort)MapVirtualKeyEx(s.Scan, 1, hkl);
            bool ok = true;
            if (s.Shift) ok &= Send(0x10, 0x2A, Scan);
            if (s.AltGr) ok &= Send(0xA5, 0x38, Scan | Ext);
            ok &= Send(vk, s.Scan, Scan);
            Thread.Sleep(hold);
            ok &= Send(vk, s.Scan, Scan | Up);
            if (s.AltGr) ok &= Send(0xA5, 0x38, Scan | Ext | Up);
            if (s.Shift) ok &= Send(0x10, 0x2A, Scan | Up);
            return ok;
        }

        /// <summary>Windows smider tastetryk til administrator-vinduer væk uden at sige noget, så det tjekkes først.</summary>
        public static bool BlockedByElevation(IntPtr window)
        {
            bool? me = Elevated(GetCurrentProcess());
            if (me == true) return false;
            IntPtr p = OpenProcess(0x1000, false, Pid(window));
            if (p == IntPtr.Zero) return Marshal.GetLastWin32Error() == 5;
            try { return Elevated(p) != false; } finally { CloseHandle(p); }
        }
        static bool? Elevated(IntPtr process)
        {
            IntPtr t;
            if (!OpenProcessToken(process, 8, out t)) return Marshal.GetLastWin32Error() == 5 ? (bool?)null : false;
            try { int on, used; return GetTokenInformation(t, 20, out on, 4, out used) && on != 0; } finally { CloseHandle(t); }
        }

        /// <summary>Vinduet kan klikkes på uden at tage fokus fra det program, der skal skrives i.</summary>
        public static void NeverActivate(Window w)
        {
            IntPtr h = new WindowInteropHelper(w).EnsureHandle();
            SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x08000000);
        }

        public static void DefaultHotkey(Settings s)
        {
            short k = VkKeyScan('½');
            if (k != -1 && (k >> 8) == 0) { s.HotMods = MOD_CONTROL; s.HotVk = (uint)(k & 0xFF); }   // Ctrl + ½ på dansk tastatur
            else { s.HotMods = MOD_CONTROL | MOD_SHIFT; s.HotVk = 0x20; }                            // ellers Ctrl + Shift + Mellemrum
        }

        public static string HotkeyName(uint mods, uint vk)
        {
            var p = new List<string>();
            if ((mods & MOD_WIN) != 0) p.Add("Win");
            if ((mods & MOD_CONTROL) != 0) p.Add("Ctrl");
            if ((mods & MOD_ALT) != 0) p.Add("Alt");
            if ((mods & MOD_SHIFT) != 0) p.Add("Shift");
            uint c = MapVirtualKey(vk, 2) & 0x7FFF;
            p.Add(vk == 0x20 ? "Mellemrum" : c > 32 ? char.ToUpper((char)c).ToString() : System.Windows.Input.KeyInterop.KeyFromVirtualKey((int)vk).ToString());
            return string.Join(" + ", p);
        }

        // ---------- Vinduer ----------

        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int size; public RECT mon, work; public uint flags; }
        [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(POINT p, uint flags);
        [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr m, ref MONITORINFO i);
        [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr m, int type, out uint x, out uint y);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int val, int size);

        /// <summary>Nederst til højre på den skærm, musen er på.</summary>
        public static void PlaceCorner(Window w) { Place(w, true); }

        /// <summary>Placerer vinduet ved musen, men altid helt inde på den skærm musen er på.</summary>
        public static void PlaceAtCursor(Window w) { Place(w, false); }
        static void Place(Window w, bool corner)
        {
            IntPtr h = new WindowInteropHelper(w).EnsureHandle();
            POINT p; GetCursorPos(out p);
            IntPtr mon = MonitorFromPoint(p, 2);
            var mi = new MONITORINFO { size = Marshal.SizeOf(typeof(MONITORINFO)) };
            if (!GetMonitorInfo(mon, ref mi)) return;
            double scale = 1;
            try { uint dx, dy; if (GetDpiForMonitor(mon, 0, out dx, out dy) == 0) scale = dx / 96.0; }
            catch (EntryPointNotFoundException) { } catch (DllNotFoundException) { }
            int cx = (int)(w.Width * scale), cy = (int)(w.Height * scale);
            int x = Math.Max(mi.work.L + 8, Math.Min(p.X - 40, mi.work.R - cx - 8));
            int y = Math.Max(mi.work.T + 8, Math.Min(p.Y + 12, mi.work.B - cy - 8));
            if (corner) { x = mi.work.R - cx - 24; y = mi.work.B - cy - 24; }
            SetWindowPos(h, IntPtr.Zero, x, y, 0, 0, 0x0001 | 0x0004 | 0x0010);
        }

        /// <summary>Mørk titellinje og runde hjørner i Windows 11. Ignoreres på ældre Windows.</summary>
        public static void DarkFrame(Window w, bool round)
        {
            IntPtr h = new WindowInteropHelper(w).EnsureHandle();
            try
            {
                int on = 1; DwmSetWindowAttribute(h, 20, ref on, 4);
                int caption = 0x002A1A0F; DwmSetWindowAttribute(h, 35, ref caption, 4);
                if (round) { int r = 2; DwmSetWindowAttribute(h, 33, ref r, 4); int edge = 0x006B4A33; DwmSetWindowAttribute(h, 34, ref edge, 4); }
            }
            catch (DllNotFoundException) { } catch (EntryPointNotFoundException) { }
        }
    }
}
