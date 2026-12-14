using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Shapes;
using System.Windows.Threading;
using System.Xml;

[assembly: AssemblyTitle("Project Geo-Fortress")]
[assembly: AssemblyProduct("Project Geo-Fortress")]
[assembly: AssemblyDescription("Native Windows launcher for Project Geo-Fortress (Shining Force EXA Recompiled)")]
[assembly: AssemblyCompany("Project Geo-Fortress")]
[assembly: AssemblyCopyright("Copyright (c) 2026 Project Geo-Fortress")]
[assembly: ComVisible(false)]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]
[assembly: AssemblyVersion("0.9.1.1")]
[assembly: AssemblyFileVersion("0.9.1.1")]

namespace GeoFortress
{
    internal static class NativeMethods
    {
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        public static extern int SetCurrentProcessExplicitAppUserModelID(string appID);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr LoadImage(IntPtr instance, string name, uint type, int width, int height, uint flags);

        [DllImport("user32.dll")]
        public static extern IntPtr SendMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern bool DestroyIcon(IntPtr icon);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern uint GetShortPathNameW(string longPath, StringBuilder shortPath, uint bufferLength);

        [DllImport("kernel32.dll")]
        public static extern bool IsProcessorFeaturePresent(int processorFeature);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr LoadLibraryW(string lpLibFileName);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool FreeLibrary(IntPtr hModule);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        public struct MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        public static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

        [DllImport("dwmapi.dll", PreserveSig = true)]
        public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [StructLayout(LayoutKind.Sequential)]
        public struct MSG
        {
            public IntPtr hwnd;
            public uint message;
            public IntPtr wParam;
            public IntPtr lParam;
            public uint time;
            public int ptX;
            public int ptY;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern bool PeekMessageW(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax, uint wRemoveMsg);

        [DllImport("user32.dll")]
        public static extern uint GetMessageTime();

        [DllImport("user32.dll")]
        public static extern short GetKeyState(int nVirtKey);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr FindWindowW(string lpClassName, string lpWindowName);

        public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetWindowTextW(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

        [DllImport("user32.dll")]
        public static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        public static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool IsIconic(IntPtr hWnd);

        public static IntPtr FindExistingLauncherWindow()
        {
            int currentPid = Process.GetCurrentProcess().Id;
            IntPtr foundVisible = IntPtr.Zero;
            IntPtr foundAny = IntPtr.Zero;
            var titleBuf = new StringBuilder(128);
            EnumWindows((hWnd, lParam) =>
            {
                titleBuf.Length = 0;
                int len = GetWindowTextW(hWnd, titleBuf, titleBuf.Capacity);
                if (len <= 0 || !string.Equals(titleBuf.ToString(), "Project Geo-Fortress", StringComparison.Ordinal))
                    return true;
                uint pid;
                GetWindowThreadProcessId(hWnd, out pid);
                if (pid == 0 || (int)pid == currentPid)
                    return true;
                try
                {
                    using (var p = Process.GetProcessById((int)pid))
                    {
                        if (!string.Equals(p.ProcessName, "GeoFortress", StringComparison.OrdinalIgnoreCase))
                            return true;
                    }
                }
                catch { return true; }
                if (IsWindowVisible(hWnd) || IsIconic(hWnd))
                {
                    foundVisible = hWnd;
                    return false;
                }
                if (foundAny == IntPtr.Zero) foundAny = hWnd;
                return true;
            }, IntPtr.Zero);
            return foundVisible != IntPtr.Zero ? foundVisible : foundAny;
        }

        [ComImport, Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")]
        private class FileOpenDialogCom { }

        [ComImport, Guid("42F85136-DB7E-439C-85F1-E4075D135FC8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IFileDialogCom
        {
            [PreserveSig] int Show(IntPtr hwndOwner);
            void SetFileTypes(uint cFileTypes, IntPtr rgFilterSpec);
            void SetFileTypeIndex(uint iFileType);
            void GetFileTypeIndex(out uint piFileType);
            void Advise(IntPtr pfde, out uint pdwCookie);
            void Unadvise(uint dwCookie);
            void SetOptions(uint fos);
            void GetOptions(out uint pfos);
            void SetDefaultFolder(IShellItemCom psi);
            void SetFolder(IShellItemCom psi);
            void GetFolder(out IShellItemCom ppsi);
            void GetCurrentSelection(out IShellItemCom ppsi);
            void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string pszName);
            void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string pszName);
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string pszTitle);
            void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string pszText);
            void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string pszLabel);
            void GetResult(out IShellItemCom ppsi);
            void AddPlace(IShellItemCom psi, int fdap);
            void SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string pszDefaultExtension);
            void Close(int hr);
            void SetClientGuid(ref Guid guid);
            void ClearClientData();
            void SetFilter(IntPtr pFilter);
        }

        [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellItemCom
        {
            void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
            void GetParent(out IShellItemCom ppsi);
            void GetDisplayName(uint sigdnName, [MarshalAs(UnmanagedType.LPWStr)] out string ppszName);
            void GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
            void Compare(IShellItemCom psi, uint hint, out int piOrder);
        }

        public static bool TryPickFolderVista(IntPtr ownerHwnd, string title, out string selectedPath)
        {
            selectedPath = null;
            object comObj = null;
            IShellItemCom item = null;
            try
            {
                comObj = new FileOpenDialogCom();
                var dlg = (IFileDialogCom)comObj;
                uint options;
                dlg.GetOptions(out options);
                const uint fosPickFolders = 0x00000020;
                const uint fosForceFileSystem = 0x00000040;
                const uint fosPathMustExist = 0x00000800;
                dlg.SetOptions(options | fosPickFolders | fosForceFileSystem | fosPathMustExist);
                if (!string.IsNullOrEmpty(title)) dlg.SetTitle(title);
                int hr = dlg.Show(ownerHwnd);
                if (hr == 0)
                {
                    dlg.GetResult(out item);
                    if (item != null)
                    {
                        const uint sigdnFileSysPath = 0x80058000;
                        item.GetDisplayName(sigdnFileSysPath, out selectedPath);
                        return !string.IsNullOrEmpty(selectedPath);
                    }
                }
                else if (hr == unchecked((int)0x800704C7)) // ERROR_CANCELLED
                {
                    selectedPath = "";
                    return true;
                }
            }
            catch
            {
                return false;
            }
            finally
            {
                if (item != null) { try { Marshal.ReleaseComObject(item); } catch { } }
                if (comObj != null) { try { Marshal.ReleaseComObject(comObj); } catch { } }
            }
            return false;
        }

        public static string ToShortPathIfNonAscii(string path)
        {
            if (string.IsNullOrEmpty(path)) return path;
            bool ascii = true;
            for (int i = 0; i < path.Length; i++)
            {
                if (path[i] > 127) { ascii = false; break; }
            }
            if (ascii) return path;
            var sb = new StringBuilder(1024);
            uint len = GetShortPathNameW(path, sb, (uint)sb.Capacity);
            return len > 0 && len < sb.Capacity ? sb.ToString() : path;
        }
    }

    internal sealed class OptionSpec
    {
        public string Tab;     // Display, Graphics, RtUpscaling, AudioQol, Debug
        public string Section; // Optional visual section title before this row
        public string Key;
        public string Label;
        public string Description;
        public string[] Values;
        public string[] Shown;
        public string Default;
        public bool NativeOnly;
        public bool VirtualKey;
    }

    internal sealed class ReleaseInfo
    {
        public bool Ok;
        public int Status;
        public string Tag = "";
        public string Name = "";
        public string Url = "";
        public string Notes = "";
        public string Error = "";
    }

    internal enum BindingKind
    {
        None = 0,
        Key = 1,
        MouseButton = 2,
        WheelUp = 3,
        WheelDown = 4
    }

    internal sealed class ControlsBinding
    {
        public const int ModNone = 0;
        public const int ModAlt = 1;
        public const int ModCtrl = 2;
        public const int ModShift = 4;

        public BindingKind Kind;
        public string Token = ""; // Canonical SDL scancode name (with Comma / Keypad Comma escaped) or Mouse1..Mouse5
        public int Modifiers;

        public bool IsNone { get { return Kind == BindingKind.None; } }

        public static ControlsBinding None() { return new ControlsBinding { Kind = BindingKind.None, Token = "", Modifiers = 0 }; }
        public static ControlsBinding Key(string sdlName, int mods = 0)
        {
            if (string.IsNullOrEmpty(sdlName)) return None();
            return new ControlsBinding { Kind = BindingKind.Key, Token = sdlName, Modifiers = mods & (ModAlt | ModCtrl | ModShift) };
        }
        public static ControlsBinding Mouse(string mouseToken)
        {
            return new ControlsBinding { Kind = BindingKind.MouseButton, Token = mouseToken ?? "", Modifiers = 0 };
        }
        public static ControlsBinding WheelUp() { return new ControlsBinding { Kind = BindingKind.WheelUp, Token = "WheelUp", Modifiers = 0 }; }
        public static ControlsBinding WheelDown() { return new ControlsBinding { Kind = BindingKind.WheelDown, Token = "WheelDown", Modifiers = 0 }; }

        public ControlsBinding Clone()
        {
            return new ControlsBinding { Kind = Kind, Token = Token, Modifiers = Modifiers };
        }

        public bool SameAs(ControlsBinding other)
        {
            if (other == null) return IsNone;
            if (Kind != other.Kind) return false;
            if (Kind == BindingKind.None || Kind == BindingKind.WheelUp || Kind == BindingKind.WheelDown) return true;
            return Modifiers == other.Modifiers &&
                   string.Equals(Token ?? "", other.Token ?? "", StringComparison.OrdinalIgnoreCase);
        }

        public string FormatIni()
        {
            switch (Kind)
            {
                case BindingKind.Key:
                    if (string.IsNullOrEmpty(Token)) return "";
                    var sb = new StringBuilder();
                    if ((Modifiers & ModCtrl) != 0) sb.Append("Ctrl+");
                    if ((Modifiers & ModAlt) != 0) sb.Append("Alt+");
                    if ((Modifiers & ModShift) != 0) sb.Append("Shift+");
                    sb.Append(Token);
                    return sb.ToString();
                case BindingKind.MouseButton:
                    return Token ?? "";
                case BindingKind.WheelUp:
                    return "WheelUp";
                case BindingKind.WheelDown:
                    return "WheelDown";
                default:
                    return "";
            }
        }

        public string FormatDisplay()
        {
            switch (Kind)
            {
                case BindingKind.Key:
                    if (string.IsNullOrEmpty(Token)) return "";
                    var sb = new StringBuilder();
                    if ((Modifiers & ModCtrl) != 0) sb.Append("Ctrl+");
                    if ((Modifiers & ModAlt) != 0) sb.Append("Alt+");
                    if ((Modifiers & ModShift) != 0) sb.Append("Shift+");
                    string t = Token;
                    if (string.Equals(t, "Escape", StringComparison.OrdinalIgnoreCase)) sb.Append("Esc");
                    else if (string.Equals(t, "Return", StringComparison.OrdinalIgnoreCase)) sb.Append("Enter");
                    else if (string.Equals(t, "Keypad Enter", StringComparison.OrdinalIgnoreCase)) sb.Append("Num Enter");
                    else if (string.Equals(t, "Comma", StringComparison.OrdinalIgnoreCase)) sb.Append(",");
                    else if (string.Equals(t, "Keypad Comma", StringComparison.OrdinalIgnoreCase)) sb.Append("Num ,");
                    else if (string.Equals(t, "Left Shift", StringComparison.OrdinalIgnoreCase)) sb.Append("LShift");
                    else if (string.Equals(t, "Right Shift", StringComparison.OrdinalIgnoreCase)) sb.Append("RShift");
                    else if (string.Equals(t, "Left Ctrl", StringComparison.OrdinalIgnoreCase)) sb.Append("LCtrl");
                    else if (string.Equals(t, "Right Ctrl", StringComparison.OrdinalIgnoreCase)) sb.Append("RCtrl");
                    else if (string.Equals(t, "Left Alt", StringComparison.OrdinalIgnoreCase)) sb.Append("LAlt");
                    else if (string.Equals(t, "Right Alt", StringComparison.OrdinalIgnoreCase)) sb.Append("RAlt");
                    else sb.Append(t);
                    return sb.ToString();
                case BindingKind.MouseButton:
                    if (string.Equals(Token, "Mouse1", StringComparison.OrdinalIgnoreCase)) return "LMB";
                    if (string.Equals(Token, "Mouse2", StringComparison.OrdinalIgnoreCase)) return "MMB";
                    if (string.Equals(Token, "Mouse3", StringComparison.OrdinalIgnoreCase)) return "RMB";
                    if (string.Equals(Token, "Mouse4", StringComparison.OrdinalIgnoreCase)) return "Mouse4";
                    if (string.Equals(Token, "Mouse5", StringComparison.OrdinalIgnoreCase)) return "Mouse5";
                    return Token ?? "";
                case BindingKind.WheelUp:
                    return "Wheel Up";
                case BindingKind.WheelDown:
                    return "Wheel Down";
                default:
                    return "";
            }
        }

        private static readonly Dictionary<string, string> CanonicalSdlKeys = BuildCanonicalSdlKeys();

        private static Dictionary<string, string> BuildCanonicalSdlKeys()
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (char c = 'A'; c <= 'Z'; c++) d[c.ToString()] = c.ToString();
            for (char c = '0'; c <= '9'; c++) d[c.ToString()] = c.ToString();
            for (int f = 1; f <= 24; f++) d["F" + f] = "F" + f;
            for (int k = 0; k <= 9; k++) d["Keypad " + k] = "Keypad " + k;
            for (int n = 1; n <= 9; n++)
            {
                d["International " + n] = "International " + n;
                d["Language " + n] = "Language " + n;
            }
            for (char c = 'A'; c <= 'F'; c++) d["Keypad " + c] = "Keypad " + c;
            // Full SDL3 SDL_scancode_names table (with Comma / Keypad Comma INI aliases).
            string[] extras = new[]
            {
                "Return", "Escape", "Backspace", "Tab", "Space",
                "-", "=", "[", "]", "\\", "#", ";", "'", "`", ".", "/",
                "Comma", "Keypad Comma",
                "CapsLock", "PrintScreen", "ScrollLock", "Pause",
                "Insert", "Home", "PageUp", "Delete", "End", "PageDown",
                "Right", "Left", "Down", "Up", "Numlock",
                "Keypad /", "Keypad *", "Keypad -", "Keypad +", "Keypad Enter", "Keypad .", "Keypad =",
                "NonUSBackslash", "Application", "Power",
                "Execute", "Help", "Menu", "Select", "Stop", "Again", "Undo", "Cut", "Copy", "Paste", "Find",
                "Mute", "VolumeUp", "VolumeDown", "Keypad = (AS400)",
                "AltErase", "SysReq", "Cancel", "Clear", "Prior", "Separator", "Out", "Oper", "Clear / Again", "CrSel", "ExSel",
                "Keypad 00", "Keypad 000", "ThousandsSeparator", "DecimalSeparator", "CurrencyUnit", "CurrencySubUnit",
                "Keypad (", "Keypad )", "Keypad {", "Keypad }", "Keypad Tab", "Keypad Backspace",
                "Keypad XOR", "Keypad ^", "Keypad %", "Keypad <", "Keypad >", "Keypad &", "Keypad &&",
                "Keypad |", "Keypad ||", "Keypad :", "Keypad #", "Keypad Space", "Keypad @", "Keypad !",
                "Keypad MemStore", "Keypad MemRecall", "Keypad MemClear", "Keypad MemAdd", "Keypad MemSubtract",
                "Keypad MemMultiply", "Keypad MemDivide", "Keypad +/-", "Keypad Clear", "Keypad ClearEntry",
                "Keypad Binary", "Keypad Octal", "Keypad Decimal", "Keypad Hexadecimal",
                "Left Ctrl", "Left Shift", "Left Alt", "Left GUI",
                "Right Ctrl", "Right Shift", "Right Alt", "Right GUI",
                "ModeSwitch", "Sleep", "Wake", "ChannelUp", "ChannelDown",
                "MediaPlay", "MediaPause", "MediaRecord", "MediaFastForward", "MediaRewind",
                "MediaTrackNext", "MediaTrackPrevious", "MediaStop", "Eject", "MediaPlayPause", "MediaSelect",
                "AC New", "AC Open", "AC Close", "AC Exit", "AC Save", "AC Print", "AC Properties",
                "AC Search", "AC Home", "AC Back", "AC Forward", "AC Stop", "AC Refresh", "AC Bookmarks",
                "SoftLeft", "SoftRight", "Call", "EndCall"
            };
            foreach (string s in extras) d[s] = s;
            return d;
        }

        public static bool TryParse(string rawToken, out ControlsBinding result)
        {
            result = None();
            if (string.IsNullOrWhiteSpace(rawToken)) return false;
            string t = rawToken.Trim();
            if (string.Equals(t, "WheelUp", StringComparison.OrdinalIgnoreCase)) { result = WheelUp(); return true; }
            if (string.Equals(t, "WheelDown", StringComparison.OrdinalIgnoreCase)) { result = WheelDown(); return true; }
            if (string.Equals(t, "Mouse1", StringComparison.OrdinalIgnoreCase) || string.Equals(t, "LMB", StringComparison.OrdinalIgnoreCase)) { result = Mouse("Mouse1"); return true; }
            if (string.Equals(t, "Mouse2", StringComparison.OrdinalIgnoreCase) || string.Equals(t, "MMB", StringComparison.OrdinalIgnoreCase)) { result = Mouse("Mouse2"); return true; }
            if (string.Equals(t, "Mouse3", StringComparison.OrdinalIgnoreCase) || string.Equals(t, "RMB", StringComparison.OrdinalIgnoreCase)) { result = Mouse("Mouse3"); return true; }
            if (string.Equals(t, "Mouse4", StringComparison.OrdinalIgnoreCase) || string.Equals(t, "XButton1", StringComparison.OrdinalIgnoreCase)) { result = Mouse("Mouse4"); return true; }
            if (string.Equals(t, "Mouse5", StringComparison.OrdinalIgnoreCase) || string.Equals(t, "XButton2", StringComparison.OrdinalIgnoreCase)) { result = Mouse("Mouse5"); return true; }

            int mods = ModNone;
            while (true)
            {
                int plus = t.IndexOf('+');
                if (plus <= 0 || plus + 1 >= t.Length) break;
                string prefix = t.Substring(0, plus).Trim();
                if (string.Equals(prefix, "Alt", StringComparison.OrdinalIgnoreCase)) mods |= ModAlt;
                else if (string.Equals(prefix, "Ctrl", StringComparison.OrdinalIgnoreCase)) mods |= ModCtrl;
                else if (string.Equals(prefix, "Shift", StringComparison.OrdinalIgnoreCase)) mods |= ModShift;
                else break;
                t = t.Substring(plus + 1).Trim();
            }

            if (t == "," || string.Equals(t, "Comma", StringComparison.OrdinalIgnoreCase))
            {
                result = Key("Comma", mods);
                return true;
            }
            if (string.Equals(t, "Keypad ,", StringComparison.OrdinalIgnoreCase) || string.Equals(t, "Keypad Comma", StringComparison.OrdinalIgnoreCase))
            {
                result = Key("Keypad Comma", mods);
                return true;
            }

            string canon;
            if (CanonicalSdlKeys.TryGetValue(t, out canon))
            {
                result = Key(canon, mods);
                return true;
            }
            return false;
        }

        public static bool IsWpfModifierKey(Key key)
        {
            return key == System.Windows.Input.Key.LeftShift || key == System.Windows.Input.Key.RightShift ||
                   key == System.Windows.Input.Key.LeftCtrl || key == System.Windows.Input.Key.RightCtrl ||
                   key == System.Windows.Input.Key.LeftAlt || key == System.Windows.Input.Key.RightAlt ||
                   key == System.Windows.Input.Key.LWin || key == System.Windows.Input.Key.RWin;
        }

        public static bool IsSdlModifierName(string sdlName)
        {
            if (string.IsNullOrEmpty(sdlName)) return false;
            return string.Equals(sdlName, "Left Shift", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(sdlName, "Right Shift", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(sdlName, "Left Ctrl", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(sdlName, "Right Ctrl", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(sdlName, "Left Alt", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(sdlName, "Right Alt", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(sdlName, "Left GUI", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(sdlName, "Right GUI", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsSdlGuiName(string sdlName)
        {
            if (string.IsNullOrEmpty(sdlName)) return false;
            return string.Equals(sdlName, "Left GUI", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(sdlName, "Right GUI", StringComparison.OrdinalIgnoreCase);
        }

        public static int GetCurrentWin32Modifiers()
        {
            // Match ps2_input_bindings.cpp::currentModifiers() including Windows AltGr normalization.
            const int vkLShift = 0xA0, vkRShift = 0xA1;
            const int vkLCtrl = 0xA2, vkRCtrl = 0xA3;
            const int vkLAlt = 0xA4, vkRAlt = 0xA5;
            bool lShift = (NativeMethods.GetKeyState(vkLShift) & 0x8000) != 0;
            bool rShift = (NativeMethods.GetKeyState(vkRShift) & 0x8000) != 0;
            bool lCtrl = (NativeMethods.GetKeyState(vkLCtrl) & 0x8000) != 0;
            bool rCtrl = (NativeMethods.GetKeyState(vkRCtrl) & 0x8000) != 0;
            bool lAlt = (NativeMethods.GetKeyState(vkLAlt) & 0x8000) != 0;
            bool rAlt = (NativeMethods.GetKeyState(vkRAlt) & 0x8000) != 0;
            int mods = ModNone;
            if (lAlt || rAlt) mods |= ModAlt;
            bool altGrSyntheticCtrl = rAlt && lCtrl && !rCtrl;
            if ((lCtrl && !altGrSyntheticCtrl) || rCtrl) mods |= ModCtrl;
            if (lShift || rShift) mods |= ModShift;
            return mods;
        }

        // Exact 1:1 mapping with SDL3 scancodes_windows.h + SDL_windowsevents.c::WindowsScanCodeToSDLScanCode.
        public static string MapWin32ScanCodeToSdlName(int scanCode, bool extended, int vk = 0)
        {
            const int vkSnapshot = 0x2C;
            if (vk == vkSnapshot) return "PrintScreen";

            int sc = scanCode & 0x7F;
            if (sc == 0) return null;

            // Pause sends non-extended 0x45 in WM_KEYDOWN; NumLock sends extended 0xE045.
            if (!extended && sc == 0x45) return "Pause";

            if (extended)
            {
                switch (sc)
                {
                    case 0x0A: return "Paste";
                    case 0x10: return "MediaTrackPrevious";
                    case 0x17: return "Cut";
                    case 0x18: return "Copy";
                    case 0x19: return "MediaTrackNext";
                    case 0x1C: return "Keypad Enter";
                    case 0x1D: return "Right Ctrl";
                    case 0x20: return "Mute";
                    case 0x22: return "MediaPlayPause";
                    case 0x24: return "MediaStop";
                    case 0x2C: return "Eject";
                    case 0x2E: return "VolumeDown";
                    case 0x30: return "VolumeUp";
                    case 0x32: return "AC Home";
                    case 0x35: return "Keypad /";
                    case 0x37: return "PrintScreen";
                    case 0x38: return "Right Alt";
                    case 0x3B: return "Help";
                    case 0x45: return "Numlock";
                    case 0x46: return "Pause";
                    case 0x47: return "Home";
                    case 0x48: return "Up";
                    case 0x49: return "PageUp";
                    case 0x4B: return "Left";
                    case 0x4D: return "Right";
                    case 0x4F: return "End";
                    case 0x50: return "Down";
                    case 0x51: return "PageDown";
                    case 0x52: return "Insert";
                    case 0x53: return "Delete";
                    case 0x5B: return "Left GUI";
                    case 0x5C: return "Right GUI";
                    case 0x5D: return "Application";
                    case 0x5E: return "Power";
                    case 0x5F: return "Sleep";
                    case 0x65: return "AC Search";
                    case 0x66: return "AC Bookmarks";
                    case 0x67: return "AC Refresh";
                    case 0x68: return "AC Stop";
                    case 0x69: return "AC Forward";
                    case 0x6A: return "AC Back";
                    case 0x6D: return "MediaSelect";
                    default: return null;
                }
            }

            switch (sc)
            {
                case 0x01: return "Escape";
                case 0x02: return "1";
                case 0x03: return "2";
                case 0x04: return "3";
                case 0x05: return "4";
                case 0x06: return "5";
                case 0x07: return "6";
                case 0x08: return "7";
                case 0x09: return "8";
                case 0x0A: return "9";
                case 0x0B: return "0";
                case 0x0C: return "-";
                case 0x0D: return "=";
                case 0x0E: return "Backspace";
                case 0x0F: return "Tab";
                case 0x10: return "Q";
                case 0x11: return "W";
                case 0x12: return "E";
                case 0x13: return "R";
                case 0x14: return "T";
                case 0x15: return "Y";
                case 0x16: return "U";
                case 0x17: return "I";
                case 0x18: return "O";
                case 0x19: return "P";
                case 0x1A: return "[";
                case 0x1B: return "]";
                case 0x1C: return "Return";
                case 0x1D: return "Left Ctrl";
                case 0x1E: return "A";
                case 0x1F: return "S";
                case 0x20: return "D";
                case 0x21: return "F";
                case 0x22: return "G";
                case 0x23: return "H";
                case 0x24: return "J";
                case 0x25: return "K";
                case 0x26: return "L";
                case 0x27: return ";";
                case 0x28: return "'";
                case 0x29: return "`";
                case 0x2A: return "Left Shift";
                case 0x2B: return "\\";
                case 0x2C: return "Z";
                case 0x2D: return "X";
                case 0x2E: return "C";
                case 0x2F: return "V";
                case 0x30: return "B";
                case 0x31: return "N";
                case 0x32: return "M";
                case 0x33: return "Comma";
                case 0x34: return ".";
                case 0x35: return "/";
                case 0x36: return "Right Shift";
                case 0x37: return "Keypad *";
                case 0x38: return "Left Alt";
                case 0x39: return "Space";
                case 0x3A: return "CapsLock";
                case 0x3B: return "F1";
                case 0x3C: return "F2";
                case 0x3D: return "F3";
                case 0x3E: return "F4";
                case 0x3F: return "F5";
                case 0x40: return "F6";
                case 0x41: return "F7";
                case 0x42: return "F8";
                case 0x43: return "F9";
                case 0x44: return "F10";
                case 0x46: return "ScrollLock";
                case 0x47: return "Keypad 7";
                case 0x48: return "Keypad 8";
                case 0x49: return "Keypad 9";
                case 0x4A: return "Keypad -";
                case 0x4B: return "Keypad 4";
                case 0x4C: return "Keypad 5";
                case 0x4D: return "Keypad 6";
                case 0x4E: return "Keypad +";
                case 0x4F: return "Keypad 1";
                case 0x50: return "Keypad 2";
                case 0x51: return "Keypad 3";
                case 0x52: return "Keypad 0";
                case 0x53: return "Keypad .";
                case 0x56: return "NonUSBackslash";
                case 0x57: return "F11";
                case 0x58: return "F12";
                case 0x59: return "Keypad =";
                case 0x5C: return "International 6";
                case 0x64: return "F13";
                case 0x65: return "F14";
                case 0x66: return "F15";
                case 0x67: return "F16";
                case 0x68: return "F17";
                case 0x69: return "F18";
                case 0x6A: return "F19";
                case 0x6B: return "F20";
                case 0x6C: return "F21";
                case 0x6D: return "F22";
                case 0x6E: return "F23";
                case 0x70: return "International 2";
                case 0x71: return "Language 2";
                case 0x72: return "Language 1";
                case 0x73: return "International 1";
                case 0x76: return "F24";
                case 0x77: return "Language 4";
                case 0x78: return "Language 3";
                case 0x79: return "International 4";
                case 0x7B: return "International 5";
                case 0x7D: return "International 3";
                case 0x7E: return "Keypad Comma";
                default: return null;
            }
        }

        // Pure Win32 capture evaluator shared by HwndSourceHook and unit tests.
        // Returns true if the message is consumed/handled, false to allow WPF PreviewKeyDown fallback.
        public static bool EvaluateWin32CaptureKey(
            int msg, int vk, int scanCode, bool extended, bool isRepeat,
            bool isHotkey, int activeMods, bool isSyntheticAltGrCtrl,
            out ControlsBinding captured, out bool cancelCapture)
        {
            const int wmKeyDown = 0x0100;
            const int wmKeyUp = 0x0101;
            const int wmSysKeyDown = 0x0104;
            const int wmSysKeyUp = 0x0105;
            const int vkSnapshot = 0x2C;

            captured = null;
            cancelCapture = false;

            if (msg == wmKeyUp || msg == wmSysKeyUp)
            {
                if (vk != vkSnapshot) return false;
                captured = Key("PrintScreen", isHotkey ? activeMods : ModNone);
                return true;
            }
            if (msg != wmKeyDown && msg != wmSysKeyDown)
                return false;

            if (isRepeat || isSyntheticAltGrCtrl)
                return true;

            string sdlName = MapWin32ScanCodeToSdlName(scanCode, extended, vk);
            if (string.IsNullOrEmpty(sdlName))
                return false;

            if (string.Equals(sdlName, "Escape", StringComparison.OrdinalIgnoreCase))
            {
                cancelCapture = true;
                return true;
            }
            if (string.Equals(sdlName, "Backspace", StringComparison.OrdinalIgnoreCase))
            {
                captured = None();
                return true;
            }
            if (IsSdlGuiName(sdlName))
                return true;

            if (isHotkey)
            {
                if (IsSdlModifierName(sdlName))
                    return true;
                if (string.Equals(sdlName, "F4", StringComparison.OrdinalIgnoreCase) && (activeMods & ModAlt) != 0)
                    return true;
                captured = Key(sdlName, activeMods);
                return true;
            }

            captured = Key(sdlName, ModNone);
            return true;
        }

        public static string MapWpfKeyToSdlName(Key key)
        {
            if (key >= System.Windows.Input.Key.A && key <= System.Windows.Input.Key.Z)
                return ((char)('A' + (key - System.Windows.Input.Key.A))).ToString();
            if (key >= System.Windows.Input.Key.D0 && key <= System.Windows.Input.Key.D9)
                return ((char)('0' + (key - System.Windows.Input.Key.D0))).ToString();
            if (key >= System.Windows.Input.Key.F1 && key <= System.Windows.Input.Key.F24)
                return "F" + (1 + (key - System.Windows.Input.Key.F1));
            if (key >= System.Windows.Input.Key.NumPad0 && key <= System.Windows.Input.Key.NumPad9)
                return "Keypad " + (key - System.Windows.Input.Key.NumPad0);

            switch (key)
            {
                case System.Windows.Input.Key.Return: return "Return";
                case System.Windows.Input.Key.Escape: return "Escape";
                case System.Windows.Input.Key.Back: return "Backspace";
                case System.Windows.Input.Key.Tab: return "Tab";
                case System.Windows.Input.Key.Space: return "Space";
                case System.Windows.Input.Key.OemMinus: return "-";
                case System.Windows.Input.Key.OemPlus: return "=";
                case System.Windows.Input.Key.OemOpenBrackets: return "[";
                case System.Windows.Input.Key.OemCloseBrackets: return "]";
                case System.Windows.Input.Key.OemPipe: return "\\";
                case System.Windows.Input.Key.OemSemicolon: return ";";
                case System.Windows.Input.Key.OemQuotes: return "'";
                case System.Windows.Input.Key.OemTilde: return "`";
                case System.Windows.Input.Key.Oem8: return "`";
                case System.Windows.Input.Key.OemComma: return "Comma";
                case System.Windows.Input.Key.OemPeriod: return ".";
                case System.Windows.Input.Key.OemQuestion: return "/";
                case System.Windows.Input.Key.Oem102: return "NonUSBackslash";
                case System.Windows.Input.Key.CapsLock: return "CapsLock";
                case System.Windows.Input.Key.PrintScreen: return "PrintScreen";
                case System.Windows.Input.Key.Scroll: return "ScrollLock";
                case System.Windows.Input.Key.Pause: return "Pause";
                case System.Windows.Input.Key.Insert: return "Insert";
                case System.Windows.Input.Key.Home: return "Home";
                case System.Windows.Input.Key.PageUp: return "PageUp";
                case System.Windows.Input.Key.Delete: return "Delete";
                case System.Windows.Input.Key.End: return "End";
                case System.Windows.Input.Key.PageDown: return "PageDown";
                case System.Windows.Input.Key.Right: return "Right";
                case System.Windows.Input.Key.Left: return "Left";
                case System.Windows.Input.Key.Down: return "Down";
                case System.Windows.Input.Key.Up: return "Up";
                case System.Windows.Input.Key.NumLock: return "Numlock";
                case System.Windows.Input.Key.Divide: return "Keypad /";
                case System.Windows.Input.Key.Multiply: return "Keypad *";
                case System.Windows.Input.Key.Subtract: return "Keypad -";
                case System.Windows.Input.Key.Add: return "Keypad +";
                case System.Windows.Input.Key.Decimal: return "Keypad .";
                case System.Windows.Input.Key.Apps: return "Application";
                case System.Windows.Input.Key.LeftCtrl: return "Left Ctrl";
                case System.Windows.Input.Key.LeftShift: return "Left Shift";
                case System.Windows.Input.Key.LeftAlt: return "Left Alt";
                case System.Windows.Input.Key.RightCtrl: return "Right Ctrl";
                case System.Windows.Input.Key.RightShift: return "Right Shift";
                case System.Windows.Input.Key.RightAlt: return "Right Alt";
                case System.Windows.Input.Key.LWin: return "Left GUI";
                case System.Windows.Input.Key.RWin: return "Right GUI";
                default: return null;
            }
        }
    }

    internal sealed class ControlsConflict
    {
        public bool FirstIsHotkey;
        public string FirstKey;
        public int FirstSlot;
        public bool SecondIsHotkey;
        public string SecondKey;
        public int SecondSlot;
        public ControlsBinding Input;
    }

    internal sealed class GamepadConflict
    {
        public string FirstKey;
        public int FirstSlot;
        public string SecondKey;
        public int SecondSlot;
        public string Token;
    }

    internal sealed class GamepadTokenDef
    {
        public string Token;
        public string Label;
    }

    internal sealed class ControlsRowDef
    {
        public string Section;
        public bool IsHotkey;
        public string Key;
        public string Label;
        public string Description;
    }

    internal sealed class ControlsConfig
    {
        public const int SchemaVersion = 1;
        public const int DefaultTriggerThreshold = 8192;
        public const int MaxTriggerThreshold = 32767;

        public static readonly int[] TriggerThresholdValues = new[] { 3277, 4915, 6553, 8192, 11468, 16384, 21299, 26214 };
        public static readonly string[] TriggerThresholdLabels = new[] { "10%", "15%", "20%", "25% (Default)", "35%", "50%", "65%", "80%" };

        // Exact 1:1 parity with SDL3 SDL_GetGamepadStringForButton() + lefttrigger/righttrigger in ps2_input_bindings.cpp.
        public static readonly GamepadTokenDef[] GamepadTokens = new[]
        {
            new GamepadTokenDef { Token = "",              Label = "\u2014" },
            new GamepadTokenDef { Token = "a",             Label = "Cross / A" },
            new GamepadTokenDef { Token = "b",             Label = "Circle / B" },
            new GamepadTokenDef { Token = "x",             Label = "Square / X" },
            new GamepadTokenDef { Token = "y",             Label = "Triangle / Y" },
            new GamepadTokenDef { Token = "leftshoulder",  Label = "L1 / LB" },
            new GamepadTokenDef { Token = "rightshoulder", Label = "R1 / RB" },
            new GamepadTokenDef { Token = "lefttrigger",   Label = "L2 / LT" },
            new GamepadTokenDef { Token = "righttrigger",  Label = "R2 / RT" },
            new GamepadTokenDef { Token = "leftstick",     Label = "L3 / LS" },
            new GamepadTokenDef { Token = "rightstick",    Label = "R3 / RS" },
            new GamepadTokenDef { Token = "back",          Label = "Select / View" },
            new GamepadTokenDef { Token = "start",         Label = "Start / Menu" },
            new GamepadTokenDef { Token = "dpup",          Label = "D-Pad Up" },
            new GamepadTokenDef { Token = "dpdown",        Label = "D-Pad Down" },
            new GamepadTokenDef { Token = "dpleft",        Label = "D-Pad Left" },
            new GamepadTokenDef { Token = "dpright",       Label = "D-Pad Right" },
            new GamepadTokenDef { Token = "touchpad",      Label = "Touchpad" },
            new GamepadTokenDef { Token = "paddle2",       Label = "Paddle L4" },
            new GamepadTokenDef { Token = "paddle1",       Label = "Paddle R4" },
            new GamepadTokenDef { Token = "paddle4",       Label = "Paddle L5" },
            new GamepadTokenDef { Token = "paddle3",       Label = "Paddle R5" },
            new GamepadTokenDef { Token = "misc1",         Label = "Misc" },
        };

        // All 16 PS2 digital buttons in clean Gamepad UI order (matching F1 menu).
        public static readonly ControlsRowDef[] GamepadUiRows = new[]
        {
            new ControlsRowDef { Section = "GAMEPAD BUTTONS", Key = "cross",      Label = "Attack (\u00D7)",                    Description = "Weapon attack and combo; hold for Charge & Special Attack." },
            new ControlsRowDef { Key = "circle",      Label = "Act. Button (\u25CB)",                Description = "Talk, open doors and chests, and interact." },
            new ControlsRowDef { Key = "triangle",    Label = "Magic / Cannon (\u25B3)",             Description = "Cast selected magic or fire Cannon; hold to aim in place (Map: highlight walking route)." },
            new ControlsRowDef { Key = "square",      Label = "Items (\u25A1)",                      Description = "Use selected quick item (Map: recenter on player)." },
            new ControlsRowDef { Key = "l1",          Label = "Radar (L1)",                          Description = "Hold to display Radar Map overlay (Map: zoom out)." },
            new ControlsRowDef { Key = "r1",          Label = "Fix Position (R1)",                   Description = "Hold to turn and aim in place without moving (Map: zoom in)." },
            new ControlsRowDef { Key = "l2",          Label = "Map (L2)",                            Description = "Open or close the Map Screen." },
            new ControlsRowDef { Key = "r2",          Label = "Wait / Compare (R2)",                 Description = "Hold to command allies to wait (Equipment menu: compare gear)." },
            new ControlsRowDef { Key = "l3",          Label = "Left Stick (L3)",                     Description = "Unused in original game; available for custom mapping." },
            new ControlsRowDef { Key = "r3",          Label = "Return (R3)",                         Description = "Activate Return System to teleport to Geo-Fortress." },
            new ControlsRowDef { Key = "start",       Label = "Menu (Start)",                        Description = "Open Camp Menu (Cutscenes/FMV: skip)." },
            new ControlsRowDef { Key = "select",      Label = "Enemy Info. (Select)",                Description = "Open Creature Data for attacked enemies." },
            new ControlsRowDef { Key = "dpad_up",     Label = "Select Magic Up (D-Pad \u2191)",      Description = "Cycle equipped magic shortcut slot upward." },
            new ControlsRowDef { Key = "dpad_down",   Label = "Select Magic Down (D-Pad \u2193)",    Description = "Cycle equipped magic shortcut slot downward." },
            new ControlsRowDef { Key = "dpad_left",   Label = "Select Item Left (D-Pad \u2190)",     Description = "Cycle quick item shortcut slot left." },
            new ControlsRowDef { Key = "dpad_right",  Label = "Select Item Right (D-Pad \u2192)",    Description = "Cycle quick item shortcut slot right." },
        };

        public static string NormalizeGamepadToken(string raw)
        {
            string s = (raw ?? "").Trim().ToLowerInvariant();
            if (s.Length == 0) return "";
            if (s == "rightpaddle1") s = "paddle1";
            else if (s == "leftpaddle1") s = "paddle2";
            else if (s == "rightpaddle2") s = "paddle3";
            else if (s == "leftpaddle2") s = "paddle4";
            for (int i = 1; i < GamepadTokens.Length; i++)
            {
                if (string.Equals(GamepadTokens[i].Token, s, StringComparison.OrdinalIgnoreCase))
                    return GamepadTokens[i].Token;
            }
            return null;
        }

        public static int GamepadTokenIndex(string token)
        {
            string norm = NormalizeGamepadToken(token) ?? "";
            for (int i = 0; i < GamepadTokens.Length; i++)
            {
                if (string.Equals(GamepadTokens[i].Token, norm, StringComparison.OrdinalIgnoreCase))
                    return i;
            }
            return 0;
        }

        public static string FormatGamepadTokenLabel(string token)
        {
            int idx = GamepadTokenIndex(token);
            return GamepadTokens[idx].Label;
        }

        public static int NearestTriggerThresholdIndex(int threshold)
        {
            int bestIdx = 3; // 25% (Default) == 8192
            int bestDist = int.MaxValue;
            for (int i = 0; i < TriggerThresholdValues.Length; i++)
            {
                int dist = Math.Abs(TriggerThresholdValues[i] - threshold);
                if (dist < bestDist)
                {
                    bestDist = dist;
                    bestIdx = i;
                }
            }
            return bestIdx;
        }

        public static readonly string[] PresetIds = new[] { "classic", "pc_mouse", "keyboard_arrows", "left_hand", "custom" };
        public static readonly string[] PresetLabels = new[] { "Classic", "PC Mouse + WASD", "Keyboard Arrows", "Left-Hand Mouse", "Custom" };
        public static readonly string[] MouseAimIds = new[] { "off", "aim_and_cast", "aim_only" };
        public static readonly string[] MouseAimLabels = new[] { "Off", "Aim & Cast", "Aim Only" };
        public static readonly string[] WalkModeIds = new[] { "hold", "toggle" };
        public static readonly string[] WalkModeLabels = new[] { "Hold", "Toggle" };

        // Exact order from ps2_input_bindings.cpp::kActionNames
        public static readonly string[] AllActionKeys = new[]
        {
            "cross", "circle", "square", "triangle", "l1", "r1", "l2", "r2", "r3", "l3",
            "start", "select", "dpad_up", "dpad_down", "dpad_left", "dpad_right",
            "move_up", "move_down", "move_left", "move_right", "walk"
        };

        // First 16 entries are PS2 digital buttons for [gamepad]
        public static readonly int Ps2ButtonCount = 16;

        // Exact order from ps2_input_bindings.cpp::kHotkeyNames
        public static readonly string[] AllHotkeyKeys = new[]
        {
            "host_menu", "hide_hud", "perf_overlay", "mute", "save_state",
            "load_state", "slot_prev", "slot_next", "screenshot", "fullscreen"
        };

        // Visible rows (20 gameplay actions + 10 hotkeys; L3 hidden in UI, preserved in controls.ini)
        public static readonly ControlsRowDef[] UiRows = new[]
        {
            // MOVEMENT & AIM
            new ControlsRowDef { Section="MOVEMENT & AIM", Key="move_up", Label="Move Up", Description="Move character and aim upward (Map: pan view up)." },
            new ControlsRowDef { Key="move_down", Label="Move Down", Description="Move character and aim downward (Map: pan view down)." },
            new ControlsRowDef { Key="move_left", Label="Move Left", Description="Move character and aim left (Map: pan view left)." },
            new ControlsRowDef { Key="move_right", Label="Move Right", Description="Move character and aim right (Map: pan view right)." },
            new ControlsRowDef { Key="walk", Label="Walk", Description="Hold or toggle to walk instead of running in the field." },

            // COMBAT
            new ControlsRowDef { Section="COMBAT", Key="cross", Label="Attack (\u00D7)", Description="Weapon attack and combo; hold for Charge & Special Attack." },
            new ControlsRowDef { Key="triangle", Label="Magic / Cannon (\u25B3)", Description="Cast selected magic or fire Cannon; hold to aim in place (Map: highlight walking route)." },
            new ControlsRowDef { Key="circle", Label="Act. Button (\u25CB)", Description="Talk, open doors and chests, and interact." },
            new ControlsRowDef { Key="square", Label="Items (\u25A1)", Description="Use selected quick item (Map: recenter on player)." },
            new ControlsRowDef { Key="r1", Label="Fix Position (R1)", Description="Hold to turn and aim in place without moving (Map: zoom in)." },
            new ControlsRowDef { Key="r2", Label="Wait / Compare (R2)", Description="Hold to command allies to wait (Equipment menu: compare gear)." },

            // QUICK SLOTS
            new ControlsRowDef { Section="QUICK SLOTS", Key="dpad_up", Label="Select Magic Up (D-Pad \u2191)", Description="Cycle equipped magic shortcut slot upward." },
            new ControlsRowDef { Key="dpad_down", Label="Select Magic Down (D-Pad \u2193)", Description="Cycle equipped magic shortcut slot downward." },
            new ControlsRowDef { Key="dpad_left", Label="Select Item Left (D-Pad \u2190)", Description="Cycle quick item shortcut slot left." },
            new ControlsRowDef { Key="dpad_right", Label="Select Item Right (D-Pad \u2192)", Description="Cycle quick item shortcut slot right." },

            // MENU & MAP
            new ControlsRowDef { Section="MENU & MAP", Key="start", Label="Menu (Start)", Description="Open Camp Menu (Cutscenes/FMV: skip)." },
            new ControlsRowDef { Key="l2", Label="Map (L2)", Description="Open or close the Map Screen." },
            new ControlsRowDef { Key="l1", Label="Radar (L1)", Description="Hold to display Radar Map overlay (Map: zoom out)." },
            new ControlsRowDef { Key="select", Label="Enemy Info. (Select)", Description="Open Creature Data for attacked enemies." },
            new ControlsRowDef { Key="r3", Label="Return (R3)", Description="Activate Return System to teleport to Geo-Fortress." },

            // HOTKEYS
            new ControlsRowDef { Section="HOTKEYS", IsHotkey=true, Key="host_menu", Label="Host Menu", Description="Open or close the in-game settings menu." },
            new ControlsRowDef { IsHotkey=true, Key="hide_hud", Label="Hide HUD", Description="Toggle gameplay HUD visibility (keeps dialogs and menus visible)." },
            new ControlsRowDef { IsHotkey=true, Key="perf_overlay", Label="Performance Overlay", Description="Cycle FPS, frame time, and hardware overlay modes." },
            new ControlsRowDef { IsHotkey=true, Key="mute", Label="Mute Audio", Description="Toggle game audio mute." },
            new ControlsRowDef { IsHotkey=true, Key="save_state", Label="Quick Save", Description="Save the current game state to the active slot." },
            new ControlsRowDef { IsHotkey=true, Key="load_state", Label="Quick Load", Description="Load the saved game state from the active slot." },
            new ControlsRowDef { IsHotkey=true, Key="slot_prev", Label="Previous Slot", Description="Select the previous quick savestate slot." },
            new ControlsRowDef { IsHotkey=true, Key="slot_next", Label="Next Slot", Description="Select the next quick savestate slot." },
            new ControlsRowDef { IsHotkey=true, Key="screenshot", Label="Screenshot", Description="Save a clean PNG screenshot to the screenshots folder." },
            new ControlsRowDef { IsHotkey=true, Key="fullscreen", Label="Fullscreen", Description="Toggle borderless fullscreen mode." },
        };

        public string Preset = "classic";
        public string WalkMode = "hold";
        public string MouseAimMode = "off"; // off | aim_and_cast | aim_only
        public bool MenuMouse = true;
        public bool CursorAutoHide = true;
        public int GamepadTriggerThreshold = DefaultTriggerThreshold;
        public readonly Dictionary<string, ControlsBinding[]> Actions = new Dictionary<string, ControlsBinding[]>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, ControlsBinding[]> Hotkeys = new Dictionary<string, ControlsBinding[]>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, string[]> GamepadButtons = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        public readonly List<string> ExtraGamepadLines = new List<string>();

        public ControlsConfig()
        {
            foreach (string k in AllActionKeys) Actions[k] = new[] { ControlsBinding.None(), ControlsBinding.None() };
            foreach (string k in AllHotkeyKeys) Hotkeys[k] = new[] { ControlsBinding.None(), ControlsBinding.None() };
            PopulateDefaultGamepad();
        }

        private void PopulateDefaultGamepad()
        {
            GamepadTriggerThreshold = DefaultTriggerThreshold;
            ExtraGamepadLines.Clear();
            // Exact 1:1 parity with SDL3 SDL_GetGamepadStringForButton() in ps2_input_bindings.cpp.
            GamepadButtons["cross"] = new[] { "a", "" };
            GamepadButtons["circle"] = new[] { "b", "" };
            GamepadButtons["square"] = new[] { "x", "" };
            GamepadButtons["triangle"] = new[] { "y", "" };
            GamepadButtons["l1"] = new[] { "leftshoulder", "" };
            GamepadButtons["r1"] = new[] { "rightshoulder", "" };
            GamepadButtons["l2"] = new[] { "lefttrigger", "" };
            GamepadButtons["r2"] = new[] { "righttrigger", "" };
            GamepadButtons["r3"] = new[] { "rightstick", "" };
            GamepadButtons["l3"] = new[] { "leftstick", "" };
            GamepadButtons["start"] = new[] { "start", "" };
            GamepadButtons["select"] = new[] { "back", "touchpad" };
            GamepadButtons["dpad_up"] = new[] { "dpup", "" };
            GamepadButtons["dpad_down"] = new[] { "dpdown", "" };
            GamepadButtons["dpad_left"] = new[] { "dpleft", "" };
            GamepadButtons["dpad_right"] = new[] { "dpright", "" };
        }

        public void ResetGamepadDefaults()
        {
            PopulateDefaultGamepad();
        }

        public bool SetGamepadBinding(string key, int slot, string token)
        {
            if (slot < 0 || slot > 1) return false;
            string[] pair;
            if (!GamepadButtons.TryGetValue(key, out pair) || pair == null || pair.Length < 2) return false;
            string norm = NormalizeGamepadToken(token);
            if (norm == null) return false;
            int otherSlot = 1 - slot;
            bool changed = false;
            if (norm.Length > 0 && string.Equals(pair[otherSlot] ?? "", norm, StringComparison.OrdinalIgnoreCase))
            {
                pair[otherSlot] = "";
                changed = true;
            }
            if (!string.Equals(pair[slot] ?? "", norm, StringComparison.OrdinalIgnoreCase))
            {
                pair[slot] = norm;
                changed = true;
            }
            return changed;
        }

        private static string FormatGamepadPairIni(string[] pair)
        {
            if (pair == null) return "";
            var parts = new List<string>(2);
            for (int i = 0; i < pair.Length; i++)
            {
                string tok = NormalizeGamepadToken(pair[i]);
                if (!string.IsNullOrEmpty(tok)) parts.Add(tok);
            }
            return string.Join(",", parts.ToArray());
        }

        private static bool TryParseGamepadPairIni(string value, out string[] result)
        {
            result = new[] { "", "" };
            string trimmed = (value ?? "").Trim();
            if (trimmed.Length == 0) return true;
            string[] parts = trimmed.Split(',');
            int slot = 0;
            bool hadInvalid = false;
            foreach (string raw in parts)
            {
                string norm = NormalizeGamepadToken(raw);
                if (!string.IsNullOrEmpty(norm) && slot < 2)
                    result[slot++] = norm;
                else
                    hadInvalid = true;
            }
            return slot > 0 || !hadInvalid;
        }

        public ControlsConfig Clone()
        {
            var c = new ControlsConfig
            {
                Preset = Preset,
                WalkMode = WalkMode,
                MouseAimMode = MouseAimMode,
                MenuMouse = MenuMouse,
                CursorAutoHide = CursorAutoHide,
                GamepadTriggerThreshold = GamepadTriggerThreshold
            };
            foreach (string k in AllActionKeys)
                c.Actions[k] = new[] { Actions[k][0].Clone(), Actions[k][1].Clone() };
            foreach (string k in AllHotkeyKeys)
                c.Hotkeys[k] = new[] { Hotkeys[k][0].Clone(), Hotkeys[k][1].Clone() };
            foreach (var kv in GamepadButtons)
                c.GamepadButtons[kv.Key] = new[] { kv.Value[0] ?? "", kv.Value[1] ?? "" };
            c.ExtraGamepadLines.AddRange(ExtraGamepadLines);
            return c;
        }

        public void CopyGamepadFrom(ControlsConfig other)
        {
            if (other == null) return;
            GamepadTriggerThreshold = other.GamepadTriggerThreshold;
            GamepadButtons.Clear();
            foreach (var kv in other.GamepadButtons)
                GamepadButtons[kv.Key] = new[] { kv.Value[0] ?? "", kv.Value[1] ?? "" };
            ExtraGamepadLines.Clear();
            ExtraGamepadLines.AddRange(other.ExtraGamepadLines);
        }

        public static bool TryNormalizePreset(string raw, out string preset)
        {
            string s = (raw ?? "").Trim().ToLowerInvariant();
            if (Array.IndexOf(PresetIds, s) >= 0) { preset = s; return true; }
            preset = "classic";
            return false;
        }

        public static string NormalizePreset(string raw)
        {
            string p;
            return TryNormalizePreset(raw, out p) ? p : "classic";
        }

        public static bool TryNormalizeMouseAim(string raw, out string aimMode)
        {
            string s = (raw ?? "").Trim().ToLowerInvariant();
            if (s == "off") { aimMode = "off"; return true; }
            if (s == "aim_and_cast" || s == "aim_cast") { aimMode = "aim_and_cast"; return true; }
            if (s == "aim_only") { aimMode = "aim_only"; return true; }
            aimMode = "off";
            return false;
        }

        public static string NormalizeMouseAim(string raw)
        {
            string a;
            return TryNormalizeMouseAim(raw, out a) ? a : "off";
        }

        public static bool TryParseBoolStrict(string raw, out bool value)
        {
            string s = (raw ?? "").Trim();
            if (s == "1" || string.Equals(s, "true", StringComparison.OrdinalIgnoreCase)) { value = true; return true; }
            if (s == "0" || string.Equals(s, "false", StringComparison.OrdinalIgnoreCase)) { value = false; return true; }
            value = false;
            return false;
        }

        public bool ContentEquals(ControlsConfig other)
        {
            if (other == null) return false;
            if (!string.Equals(NormalizePreset(Preset), NormalizePreset(other.Preset), StringComparison.OrdinalIgnoreCase)) return false;
            if (!string.Equals(WalkMode ?? "hold", other.WalkMode ?? "hold", StringComparison.OrdinalIgnoreCase)) return false;
            if (!string.Equals(NormalizeMouseAim(MouseAimMode), NormalizeMouseAim(other.MouseAimMode), StringComparison.OrdinalIgnoreCase)) return false;
            if (MenuMouse != other.MenuMouse || CursorAutoHide != other.CursorAutoHide) return false;
            if (GamepadTriggerThreshold != other.GamepadTriggerThreshold) return false;
            foreach (string k in AllActionKeys)
            {
                if (!Actions[k][0].SameAs(other.Actions[k][0]) || !Actions[k][1].SameAs(other.Actions[k][1]))
                    return false;
            }
            foreach (string k in AllHotkeyKeys)
            {
                if (!Hotkeys[k][0].SameAs(other.Hotkeys[k][0]) || !Hotkeys[k][1].SameAs(other.Hotkeys[k][1]))
                    return false;
            }
            for (int i = 0; i < Ps2ButtonCount; i++)
            {
                string k = AllActionKeys[i];
                string[] a, b;
                GamepadButtons.TryGetValue(k, out a);
                other.GamepadButtons.TryGetValue(k, out b);
                string a0 = (a != null && a.Length > 0) ? (a[0] ?? "") : "";
                string a1 = (a != null && a.Length > 1) ? (a[1] ?? "") : "";
                string b0 = (b != null && b.Length > 0) ? (b[0] ?? "") : "";
                string b1 = (b != null && b.Length > 1) ? (b[1] ?? "") : "";
                if (!string.Equals(a0, b0, StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(a1, b1, StringComparison.OrdinalIgnoreCase))
                    return false;
            }
            return true;
        }

        public string ToSettingsIniAimMode()
        {
            if (string.Equals(MouseAimMode, "aim_and_cast", StringComparison.OrdinalIgnoreCase)) return "aim_cast";
            if (string.Equals(MouseAimMode, "aim_only", StringComparison.OrdinalIgnoreCase)) return "aim_only";
            return "off";
        }

        private void SetA(string key, ControlsBinding a, ControlsBinding b = null)
        {
            Actions[key] = new[] { a ?? ControlsBinding.None(), b ?? ControlsBinding.None() };
        }

        private void SetH(string key, ControlsBinding a, ControlsBinding b = null)
        {
            Hotkeys[key] = new[] { a ?? ControlsBinding.None(), b ?? ControlsBinding.None() };
        }

        private void PopulateCommonHotkeys(string muteKey)
        {
            SetH("host_menu", ControlsBinding.Key("F1"), ControlsBinding.Key("Escape"));
            SetH("hide_hud", ControlsBinding.Key("F2"));
            SetH("perf_overlay", ControlsBinding.Key("F3"));
            SetH("mute", ControlsBinding.Key(muteKey));
            SetH("save_state", ControlsBinding.Key("F5"));
            SetH("load_state", ControlsBinding.Key("F9"));
            SetH("slot_prev", ControlsBinding.Key("F6"));
            SetH("slot_next", ControlsBinding.Key("F7"));
            SetH("screenshot", ControlsBinding.Key("F12"));
            SetH("fullscreen", ControlsBinding.Key("Return", ControlsBinding.ModAlt));
        }

        public static ControlsConfig MakePreset(string presetName, ControlsConfig preserveGamepadFrom = null)
        {
            string p = NormalizePreset(presetName);
            var cfg = new ControlsConfig();
            cfg.WalkMode = "hold";
            cfg.CursorAutoHide = true;

            if (p == "pc_mouse")
            {
                cfg.Preset = "pc_mouse";
                cfg.MouseAimMode = "aim_and_cast";
                cfg.MenuMouse = true;
                cfg.SetA("move_up", ControlsBinding.Key("W"));
                cfg.SetA("move_down", ControlsBinding.Key("S"));
                cfg.SetA("move_left", ControlsBinding.Key("A"));
                cfg.SetA("move_right", ControlsBinding.Key("D"));
                cfg.SetA("walk", ControlsBinding.Key("Left Shift"));
                cfg.SetA("cross", ControlsBinding.Mouse("Mouse1"));
                cfg.SetA("triangle", ControlsBinding.Mouse("Mouse3"));
                cfg.SetA("circle", ControlsBinding.Key("E"));
                cfg.SetA("square", ControlsBinding.Key("Q"));
                cfg.SetA("r1", ControlsBinding.Key("Space"), ControlsBinding.Mouse("Mouse2"));
                cfg.SetA("l1", ControlsBinding.Key("Tab"));
                cfg.SetA("l2", ControlsBinding.Key("M"));
                cfg.SetA("r2", ControlsBinding.Key("F"));
                cfg.SetA("r3", ControlsBinding.Key("T"));
                cfg.SetA("l3", ControlsBinding.None());
                cfg.SetA("start", ControlsBinding.Key("Return"), ControlsBinding.Key("I"));
                cfg.SetA("select", ControlsBinding.Key("C"));
                cfg.SetA("dpad_up", ControlsBinding.WheelUp(), ControlsBinding.Key("3"));
                cfg.SetA("dpad_down", ControlsBinding.WheelDown(), ControlsBinding.Key("4"));
                cfg.SetA("dpad_left", ControlsBinding.Key("1"), ControlsBinding.Mouse("Mouse4"));
                cfg.SetA("dpad_right", ControlsBinding.Key("2"), ControlsBinding.Mouse("Mouse5"));
                cfg.PopulateCommonHotkeys("F10");
            }
            else if (p == "keyboard_arrows")
            {
                cfg.Preset = "keyboard_arrows";
                cfg.MouseAimMode = "off";
                cfg.MenuMouse = false;
                cfg.SetA("move_up", ControlsBinding.Key("Up"));
                cfg.SetA("move_down", ControlsBinding.Key("Down"));
                cfg.SetA("move_left", ControlsBinding.Key("Left"));
                cfg.SetA("move_right", ControlsBinding.Key("Right"));
                cfg.SetA("walk", ControlsBinding.Key("Left Shift"));
                cfg.SetA("cross", ControlsBinding.Key("Z"));
                cfg.SetA("triangle", ControlsBinding.Key("V"));
                cfg.SetA("circle", ControlsBinding.Key("X"));
                cfg.SetA("square", ControlsBinding.Key("C"));
                cfg.SetA("r1", ControlsBinding.Key("D"));
                cfg.SetA("l1", ControlsBinding.Key("A"));
                cfg.SetA("l2", ControlsBinding.Key("S"));
                cfg.SetA("r2", ControlsBinding.Key("F"));
                cfg.SetA("r3", ControlsBinding.Key("R"));
                cfg.SetA("l3", ControlsBinding.None());
                cfg.SetA("start", ControlsBinding.Key("Return"));
                cfg.SetA("select", ControlsBinding.Key("Tab"));
                cfg.SetA("dpad_up", ControlsBinding.Key("1"));
                cfg.SetA("dpad_down", ControlsBinding.Key("2"));
                cfg.SetA("dpad_left", ControlsBinding.Key("Q"));
                cfg.SetA("dpad_right", ControlsBinding.Key("E"));
                cfg.PopulateCommonHotkeys("M");
            }
            else if (p == "left_hand")
            {
                cfg.Preset = "left_hand";
                cfg.MouseAimMode = "aim_and_cast";
                cfg.MenuMouse = true;
                cfg.SetA("move_up", ControlsBinding.Key("I"), ControlsBinding.Key("Up"));
                cfg.SetA("move_down", ControlsBinding.Key("K"), ControlsBinding.Key("Down"));
                cfg.SetA("move_left", ControlsBinding.Key("J"), ControlsBinding.Key("Left"));
                cfg.SetA("move_right", ControlsBinding.Key("L"), ControlsBinding.Key("Right"));
                cfg.SetA("walk", ControlsBinding.Key("Right Shift"));
                cfg.SetA("cross", ControlsBinding.Mouse("Mouse1"));
                cfg.SetA("triangle", ControlsBinding.Mouse("Mouse3"));
                cfg.SetA("circle", ControlsBinding.Key("O"));
                cfg.SetA("square", ControlsBinding.Key("U"));
                cfg.SetA("r1", ControlsBinding.Key("Space"), ControlsBinding.Mouse("Mouse2"));
                cfg.SetA("l1", ControlsBinding.Key("N"));
                cfg.SetA("l2", ControlsBinding.Key("M"));
                cfg.SetA("r2", ControlsBinding.Key("H"));
                cfg.SetA("r3", ControlsBinding.Key("P"));
                cfg.SetA("l3", ControlsBinding.None());
                cfg.SetA("start", ControlsBinding.Key("Return"));
                cfg.SetA("select", ControlsBinding.Key("Backspace"));
                cfg.SetA("dpad_up", ControlsBinding.WheelUp());
                cfg.SetA("dpad_down", ControlsBinding.WheelDown());
                cfg.SetA("dpad_left", ControlsBinding.Key("["));
                cfg.SetA("dpad_right", ControlsBinding.Key("]"));
                cfg.PopulateCommonHotkeys("F10");
            }
            else
            {
                cfg.Preset = (p == "custom") ? "custom" : "classic";
                cfg.MouseAimMode = "off";
                cfg.MenuMouse = true;
                cfg.SetA("move_up", ControlsBinding.Key("W"), ControlsBinding.Key("Up"));
                cfg.SetA("move_down", ControlsBinding.Key("S"), ControlsBinding.Key("Down"));
                cfg.SetA("move_left", ControlsBinding.Key("A"), ControlsBinding.Key("Left"));
                cfg.SetA("move_right", ControlsBinding.Key("D"), ControlsBinding.Key("Right"));
                cfg.SetA("walk", ControlsBinding.Key("Left Alt"));
                cfg.SetA("cross", ControlsBinding.Key("X"), ControlsBinding.Key("Space"));
                cfg.SetA("circle", ControlsBinding.Key("C"));
                cfg.SetA("square", ControlsBinding.Key("Z"), ControlsBinding.Key("Keypad 0"));
                cfg.SetA("triangle", ControlsBinding.Key("V"), ControlsBinding.Key("Keypad 1"));
                cfg.SetA("l1", ControlsBinding.Key("Q"));
                cfg.SetA("r1", ControlsBinding.Key("E"));
                cfg.SetA("l2", ControlsBinding.Key("Left Shift"));
                cfg.SetA("r2", ControlsBinding.Key("Right Shift"));
                cfg.SetA("r3", ControlsBinding.Key("R"));
                cfg.SetA("l3", ControlsBinding.None());
                cfg.SetA("start", ControlsBinding.Key("Return"));
                cfg.SetA("select", ControlsBinding.Key("Tab"));
                cfg.SetA("dpad_up", ControlsBinding.Key("3"));
                cfg.SetA("dpad_down", ControlsBinding.Key("4"));
                cfg.SetA("dpad_left", ControlsBinding.Key("1"));
                cfg.SetA("dpad_right", ControlsBinding.Key("2"));
                cfg.PopulateCommonHotkeys("M");
            }

            if (preserveGamepadFrom != null)
                cfg.CopyGamepadFrom(preserveGamepadFrom);
            return cfg;
        }

        public bool SetBinding(bool isHotkey, string key, int slot, ControlsBinding binding)
        {
            if (slot < 0 || slot > 1) return false;
            var map = isHotkey ? Hotkeys : Actions;
            ControlsBinding[] pair;
            if (!map.TryGetValue(key, out pair)) return false;
            var next = binding ?? ControlsBinding.None();
            int otherSlot = 1 - slot;
            bool changed = false;
            if (!next.IsNone && pair[otherSlot].SameAs(next))
            {
                pair[otherSlot] = ControlsBinding.None();
                changed = true;
            }
            if (!pair[slot].SameAs(next))
            {
                pair[slot] = next.Clone();
                changed = true;
            }
            if (changed)
            {
                Preset = "custom";
                return true;
            }
            return false;
        }

        private static string FormatPairIni(ControlsBinding[] pair)
        {
            if (pair == null) return "";
            var parts = new List<string>(2);
            for (int i = 0; i < pair.Length; i++)
            {
                if (pair[i] == null || pair[i].IsNone) continue;
                string tok = pair[i].FormatIni();
                if (!string.IsNullOrEmpty(tok)) parts.Add(tok);
            }
            return string.Join(",", parts.ToArray());
        }

        // Mirrors ps2_input_bindings.cpp::parseBindingPairValue:
        // empty value explicitly clears both slots; if all non-empty tokens are invalid, returns false
        // so the caller preserves the preset default instead of wiping the binding.
        private static bool TryParsePairIni(string value, out ControlsBinding[] result)
        {
            result = new[] { ControlsBinding.None(), ControlsBinding.None() };
            string trimmed = (value ?? "").Trim();
            if (trimmed.Length == 0) return true;
            if (trimmed == ",") { result[0] = ControlsBinding.Key("Comma"); return true; }
            string[] parts = trimmed.Split(',');
            int slot = 0;
            bool hadInvalid = false;
            foreach (string raw in parts)
            {
                string tok = (raw ?? "").Trim();
                if (tok.Length == 0) { hadInvalid = true; continue; }
                if (slot >= 2) { hadInvalid = true; continue; }
                ControlsBinding parsed;
                if (ControlsBinding.TryParse(tok, out parsed))
                    result[slot++] = parsed;
                else
                    hadInvalid = true;
            }
            return slot > 0 || !hadInvalid;
        }

        public string SerializeIni()
        {
            var sb = new StringBuilder(2048);
            sb.Append("[meta]\n");
            sb.Append("schema=").Append(SchemaVersion).Append("\n");
            sb.Append("preset=").Append(NormalizePreset(Preset)).Append("\n\n");

            sb.Append("[keyboard]\n");
            sb.Append("walk_mode=").Append(string.Equals(WalkMode, "toggle", StringComparison.OrdinalIgnoreCase) ? "toggle" : "hold").Append("\n");
            foreach (string k in AllActionKeys)
                sb.Append(k).Append("=").Append(FormatPairIni(Actions[k])).Append("\n");
            sb.Append("\n");

            sb.Append("[mouse]\n");
            sb.Append("aim_mode=").Append(NormalizeMouseAim(MouseAimMode)).Append("\n");
            sb.Append("menu_mouse=").Append(MenuMouse ? "1" : "0").Append("\n");
            sb.Append("cursor_autohide=").Append(CursorAutoHide ? "1" : "0").Append("\n\n");

            sb.Append("[gamepad]\n");
            int thresh = Math.Max(0, Math.Min(MaxTriggerThreshold, GamepadTriggerThreshold));
            sb.Append("trigger_threshold=").Append(thresh).Append("\n");
            for (int i = 0; i < Ps2ButtonCount; i++)
            {
                string k = AllActionKeys[i];
                string[] gv;
                GamepadButtons.TryGetValue(k, out gv);
                sb.Append(k).Append("=").Append(FormatGamepadPairIni(gv)).Append("\n");
            }
            foreach (string extra in ExtraGamepadLines)
                sb.Append(extra).Append("\n");
            sb.Append("\n");

            sb.Append("[hotkeys]\n");
            foreach (string k in AllHotkeyKeys)
                sb.Append(k).Append("=").Append(FormatPairIni(Hotkeys[k])).Append("\n");

            return sb.ToString();
        }

        public static ControlsConfig DeserializeIni(string text)
        {
            if (string.IsNullOrEmpty(text) || text.IndexOf('\0') >= 0)
                return MakePreset("classic");
            if (text.Length > 0 && text[0] == '\uFEFF')
                text = text.Substring(1);

            string[] lines = text.Split(new[] { '\n' });
            bool sawMeta = false;
            bool sawSchema = false;
            int schema = 0;
            string basePreset = "classic";
            string sec = "";

            // Pass 1: [meta]
            foreach (string raw in lines)
            {
                string line = raw.Trim();
                if (line.Length == 0 || line[0] == '#' || line[0] == ';') continue;
                if (line[0] == '[' && line[line.Length - 1] == ']')
                {
                    sec = line.Substring(1, line.Length - 2).Trim().ToLowerInvariant();
                    if (sec == "meta") sawMeta = true;
                    continue;
                }
                if (sec != "meta") continue;
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string k = line.Substring(0, eq).Trim().ToLowerInvariant();
                string v = line.Substring(eq + 1).Trim();
                if (k == "schema") sawSchema = int.TryParse(v, out schema);
                else if (k == "preset")
                {
                    string parsedPreset;
                    if (TryNormalizePreset(v, out parsedPreset)) basePreset = parsedPreset;
                }
            }

            if (!sawMeta || !sawSchema || schema != SchemaVersion)
                return MakePreset("classic");

            var cfg = MakePreset(basePreset);
            sec = "";
            foreach (string raw in lines)
            {
                string line = raw.Trim();
                if (line.Length == 0 || line[0] == '#' || line[0] == ';') continue;
                if (line[0] == '[' && line[line.Length - 1] == ']')
                {
                    sec = line.Substring(1, line.Length - 2).Trim().ToLowerInvariant();
                    continue;
                }
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string k = line.Substring(0, eq).Trim().ToLowerInvariant();
                string v = line.Substring(eq + 1).Trim();

                if (sec == "keyboard")
                {
                    if (k == "walk_mode")
                    {
                        if (string.Equals(v, "toggle", StringComparison.OrdinalIgnoreCase)) cfg.WalkMode = "toggle";
                        else if (string.Equals(v, "hold", StringComparison.OrdinalIgnoreCase)) cfg.WalkMode = "hold";
                    }
                    else if (cfg.Actions.ContainsKey(k))
                    {
                        ControlsBinding[] parsedPair;
                        if (TryParsePairIni(v, out parsedPair))
                            cfg.Actions[k] = parsedPair;
                    }
                }
                else if (sec == "mouse")
                {
                    if (k == "aim_mode")
                    {
                        string aim;
                        if (TryNormalizeMouseAim(v, out aim)) cfg.MouseAimMode = aim;
                    }
                    else if (k == "menu_mouse")
                    {
                        bool b;
                        if (TryParseBoolStrict(v, out b)) cfg.MenuMouse = b;
                    }
                    else if (k == "cursor_autohide")
                    {
                        bool b;
                        if (TryParseBoolStrict(v, out b)) cfg.CursorAutoHide = b;
                    }
                }
                else if (sec == "gamepad")
                {
                    if (k == "trigger_threshold")
                    {
                        int t;
                        if (int.TryParse(v, out t) && t >= 0 && t <= MaxTriggerThreshold) cfg.GamepadTriggerThreshold = t;
                    }
                    else if (cfg.GamepadButtons.ContainsKey(k))
                    {
                        string[] parsedPair;
                        if (TryParseGamepadPairIni(v, out parsedPair))
                            cfg.GamepadButtons[k] = parsedPair;
                    }
                    else
                    {
                        cfg.ExtraGamepadLines.Add(k + "=" + v);
                    }
                }
                else if (sec == "hotkeys")
                {
                    if (cfg.Hotkeys.ContainsKey(k))
                    {
                        ControlsBinding[] parsedPair;
                        if (TryParsePairIni(v, out parsedPair))
                            cfg.Hotkeys[k] = parsedPair;
                    }
                }
            }
            return cfg;
        }

        public static ControlsConfig ResolveStartup(string controlsPath, Dictionary<string, string> settingsIni, bool iniNewerThanControls = false)
        {
            if (!string.IsNullOrEmpty(controlsPath) && File.Exists(controlsPath))
            {
                ControlsConfig cfg;
                try
                {
                    string text = File.ReadAllText(controlsPath, Encoding.UTF8);
                    cfg = DeserializeIni(text);
                }
                catch { cfg = MakePreset("classic"); }

                // Parity with C++ ps2_input_bindings::resolveStartupConfig:
                // when .settings.ini is newer than controls.ini (or under RecompLauncher), apply synced keys on top.
                if (iniNewerThanControls && settingsIni != null)
                {
                    string presetVal;
                    if (settingsIni.TryGetValue("PS2X_INPUT_PRESET", out presetVal))
                    {
                        string norm;
                        if (TryNormalizePreset(presetVal, out norm) && norm != "custom" &&
                            !string.Equals(norm, cfg.Preset, StringComparison.OrdinalIgnoreCase))
                        {
                            cfg = MakePreset(norm, cfg);
                        }
                    }
                    string aimVal;
                    if (settingsIni.TryGetValue("PS2X_MOUSE_AIM", out aimVal))
                    {
                        string normAim;
                        if (TryNormalizeMouseAim(aimVal, out normAim))
                            cfg.MouseAimMode = normAim;
                    }
                    string hideVal;
                    if (settingsIni.TryGetValue("PS2X_CURSOR_AUTOHIDE", out hideVal))
                    {
                        bool autoHide;
                        if (TryParseBoolStrict(hideVal, out autoHide))
                            cfg.CursorAutoHide = autoHide;
                    }
                }
                return cfg;
            }

            var fallback = MakePreset("classic");
            if (settingsIni != null)
            {
                string presetVal;
                if (settingsIni.TryGetValue("PS2X_INPUT_PRESET", out presetVal))
                {
                    string norm;
                    if (TryNormalizePreset(presetVal, out norm) && norm != "custom")
                        fallback = MakePreset(norm);
                }
                string aimVal;
                if (settingsIni.TryGetValue("PS2X_MOUSE_AIM", out aimVal))
                {
                    string normAim;
                    if (TryNormalizeMouseAim(aimVal, out normAim))
                        fallback.MouseAimMode = normAim;
                }
                string hideVal;
                if (settingsIni.TryGetValue("PS2X_CURSOR_AUTOHIDE", out hideVal))
                {
                    bool autoHide;
                    if (TryParseBoolStrict(hideVal, out autoHide))
                        fallback.CursorAutoHide = autoHide;
                }
            }
            return fallback;
        }

        public List<ControlsConflict> FindConflicts()
        {
            var entries = new List<Tuple<bool, string, int, ControlsBinding>>();
            foreach (string k in AllActionKeys)
            {
                var pair = Actions[k];
                for (int s = 0; s < 2; s++)
                    if (pair[s] != null && !pair[s].IsNone)
                        entries.Add(Tuple.Create(false, k, s, pair[s]));
            }
            foreach (string k in AllHotkeyKeys)
            {
                var pair = Hotkeys[k];
                for (int s = 0; s < 2; s++)
                    if (pair[s] != null && !pair[s].IsNone)
                        entries.Add(Tuple.Create(true, k, s, pair[s]));
            }

            var conflicts = new List<ControlsConflict>();
            for (int i = 0; i < entries.Count; i++)
            {
                for (int j = i + 1; j < entries.Count; j++)
                {
                    if (entries[i].Item1 == entries[j].Item1 &&
                        string.Equals(entries[i].Item2, entries[j].Item2, StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (entries[i].Item4.SameAs(entries[j].Item4))
                    {
                        conflicts.Add(new ControlsConflict
                        {
                            FirstIsHotkey = entries[i].Item1,
                            FirstKey = entries[i].Item2,
                            FirstSlot = entries[i].Item3,
                            SecondIsHotkey = entries[j].Item1,
                            SecondKey = entries[j].Item2,
                            SecondSlot = entries[j].Item3,
                            Input = entries[i].Item4
                        });
                    }
                }
            }
            return conflicts;
        }

        public List<GamepadConflict> FindGamepadConflicts()
        {
            var entries = new List<Tuple<string, int, string>>();
            for (int i = 0; i < Ps2ButtonCount; i++)
            {
                string k = AllActionKeys[i];
                string[] pair;
                if (!GamepadButtons.TryGetValue(k, out pair) || pair == null) continue;
                for (int s = 0; s < 2 && s < pair.Length; s++)
                {
                    if (!string.IsNullOrEmpty(pair[s]))
                        entries.Add(Tuple.Create(k, s, pair[s]));
                }
            }
            var conflicts = new List<GamepadConflict>();
            for (int i = 0; i < entries.Count; i++)
            {
                for (int j = i + 1; j < entries.Count; j++)
                {
                    if (string.Equals(entries[i].Item1, entries[j].Item1, StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (string.Equals(entries[i].Item3, entries[j].Item3, StringComparison.OrdinalIgnoreCase))
                    {
                        conflicts.Add(new GamepadConflict
                        {
                            FirstKey = entries[i].Item1,
                            FirstSlot = entries[i].Item2,
                            SecondKey = entries[j].Item1,
                            SecondSlot = entries[j].Item2,
                            Token = entries[i].Item3
                        });
                    }
                }
            }
            return conflicts;
        }

        public bool HasGamepadR1SelectConflict()
        {
            string[] gpR1, gpSel;
            GamepadButtons.TryGetValue("r1", out gpR1);
            GamepadButtons.TryGetValue("select", out gpSel);
            bool hasR1 = gpR1 != null && ((!string.IsNullOrEmpty(gpR1[0])) || (gpR1.Length > 1 && !string.IsNullOrEmpty(gpR1[1])));
            bool hasSel = gpSel != null && ((!string.IsNullOrEmpty(gpSel[0])) || (gpSel.Length > 1 && !string.IsNullOrEmpty(gpSel[1])));
            return !hasR1 || !hasSel;
        }

        public bool HasR1SelectMenuComboConflict()
        {
            var hm = Hotkeys["host_menu"];
            var r1 = Actions["r1"];
            var sel = Actions["select"];
            for (int i = 0; i < 2; i++)
            {
                if (hm[i] == null || hm[i].IsNone) continue;
                for (int j = 0; j < 2; j++)
                {
                    if (r1[j] != null && !r1[j].IsNone && hm[i].SameAs(r1[j])) return true;
                    if (sel[j] != null && !sel[j].IsNone && hm[i].SameAs(sel[j])) return true;
                }
            }
            return HasGamepadR1SelectConflict();
        }

        public static string GetRowLabel(bool isHotkey, string key)
        {
            foreach (var r in UiRows)
            {
                if (r.IsHotkey == isHotkey && string.Equals(r.Key, key, StringComparison.OrdinalIgnoreCase))
                    return r.Label;
            }
            if (!isHotkey)
            {
                foreach (var r in GamepadUiRows)
                {
                    if (string.Equals(r.Key, key, StringComparison.OrdinalIgnoreCase))
                        return r.Label;
                }
            }
            return isHotkey ? "Host Menu" : "Left Stick (L3)";
        }

        public string FormatHotkeyPrimary(string hotkeyKey, string fallback = "\u2014")
        {
            ControlsBinding[] pair;
            if (!Hotkeys.TryGetValue(hotkeyKey, out pair)) return fallback;
            for (int i = 0; i < pair.Length; i++)
            {
                if (pair[i] != null && !pair[i].IsNone)
                {
                    string d = pair[i].FormatDisplay();
                    if (!string.IsNullOrEmpty(d)) return d;
                }
            }
            return fallback;
        }
    }

    internal sealed class LauncherApp
    {
        private const string ExpectedElfSha256 = "82E4A390A0865699DB094BE1518BDB5B70994BA3E8C9D001C5CD626BFF3AFEE3";
        private const string ExpectedJpElfSha256 = "BC5EE157FA4E61E34895652EC623754EC2BF5787B28B30AC8E060F2257882548";
        private const string ReleasesApiUrl = "https://api.github.com/repos/coasterpop/Project-GeoFortress/releases/latest";
        private const int CurrentConfigVersion = 2;
        private const string ConfigSchemaMarkerName = ".config_schema_v090";
        private const string CacheSchemaMarkerName = ".cache_schema_v090";

        private static readonly OptionSpec[] OptionSpecs = new[]
        {
            // Display
            new OptionSpec { Tab="Display", Section="OUTPUT & WINDOW", Key="PS2X_GS_BACKEND", Label="Renderer", Description="Native Vulkan Geo renderer or software-accurate paraLLEl-GS.", Values=new[]{"engine","parallel"}, Shown=new[]{"Geo renderer","paraLLEl-GS"}, Default="engine" },
            new OptionSpec { Tab="Display", Key="windowMode", Label="Display mode", Description="Borderless fullscreen or resizable desktop window.", Values=new[]{"windowed","borderless"}, Shown=new[]{"Windowed","Fullscreen"}, Default="borderless" },
            new OptionSpec { Tab="Display", Key="PS2X_ASPECT", Label="Aspect ratio", Description="Native widescreen & ultrawide camera expansion (no stretching).", Values=new[]{"4:3","16:10","16:9","21:9","32:9"}, Shown=new[]{"4:3","16:10","16:9","21:9 (Ultrawide)","32:9 (Super Ultrawide)"}, Default="16:9" },
            new OptionSpec { Tab="Display", Key="PS2X_PRESENT_FILTER", Label="Output filter", Description="Output scaling filter: Sharp (nearest), Smooth (area), Anti-Ringing Lanczos, or FSR 1.0 EASU.", Values=new[]{"0","1","lanczos","fsr1"}, Shown=new[]{"Sharp","Smooth","Lanczos (AR)","FSR 1.0 (EASU)"}, Default="1" },
            new OptionSpec { Tab="Display", Key="PS2X_SHARPEN", Label="Sharpening", Description="Adaptive Hybrid RCAS contrast sharpening without outline halos or noise amplification.", Values=new[]{"0","10","20","30","40","50","60","70","80","90","100"}, Shown=new[]{"Off","10%","20%","30%","40%","50%","60%","70%","80%","90%","100%"}, Default="0" },
            new OptionSpec { Tab="Display", Section="FRAME PACING", Key="PS2X_UNIFIED_FPS", Label="Frame rate", Description="30 FPS original, native 60 FPS, or >60 FPS 3D interpolation (Geo renderer).", Values=new[]{"30","60","120","144","240","auto"}, Shown=new[]{"30 FPS","60 FPS","120 FPS","144 FPS","240 FPS","Match Hz"}, Default="60", VirtualKey=true },
            new OptionSpec { Tab="Display", Key="PS2X_PRESENT_PACING", Label="VSync", Description="FIFO sync, low-latency Mailbox (no tearing), or Off (timer / VRR).", Values=new[]{"vsync","mailbox","0"}, Shown=new[]{"On","Mailbox (fast)","Off (timer / VRR)"}, Default="mailbox" },
            new OptionSpec { Tab="Display", Key="PS2X_DYNAMIC_FPS", Label="Dynamic FPS", Description="Decouples 60 Hz game logic from GPU frame rate to prevent slow-motion below 60 FPS.", Values=new[]{"0","1"}, Shown=new[]{"Off","On"}, Default="0", NativeOnly=true },

            // Graphics
            new OptionSpec { Tab="Graphics", Section="RESOLUTION & AA", Key="PS2X_GSN_SCALE", Label="Internal resolution", Description="3D render target scale multiplier (Geo renderer).", Values=new[]{"1","2","3","4","5","6","7","8","9","10"}, Shown=new[]{"1x (~480p)","2x (~720p)","3x (~1080p)","4x (~1440p)","5x (~4K)","6x (~4K+)","7x (~5K)","8x (~6K)","9x (~7K)","10x (~8K)"}, Default="1", NativeOnly=true },
            new OptionSpec { Tab="Graphics", Key="PS2X_GSN_MSAA", Label="MSAA", Description="Hardware multisampling (available up to 4x resolution when RT/Upscaler/FG are off).", Values=new[]{"1","2","4","8"}, Shown=new[]{"Off","2x","4x","8x"}, Default="1", NativeOnly=true },
            new OptionSpec { Tab="Graphics", Key="PS2X_POST_AA", Label="Post-process AA", Description="Post-process edge anti-aliasing pass.", Values=new[]{"off","fxaa","smaa"}, Shown=new[]{"Off","FXAA","SMAA"}, Default="off" },
            new OptionSpec { Tab="Graphics", Section="TEXTURES & ART STYLE", Key="PS2X_GSN_ANISO", Label="Anisotropic filtering", Description="Improves 3D texture sharpness at oblique angles.", Values=new[]{"1","4","8","16"}, Shown=new[]{"Off","4x","8x","16x"}, Default="1", NativeOnly=true },
            new OptionSpec { Tab="Graphics", Key="PS2X_OUTLINES", Label="Model outlines", Description="Black cel-shading contour around characters and 3D objects.", Values=new[]{"0","thin","1"}, Shown=new[]{"Off","Thin (HD)","Original (PS2)"}, Default="1" },
            new OptionSpec { Tab="Graphics", Key="PS2X_GSN_SPRITE_FILTER", Label="Sprite filtering", Description="Sharp unfiltered (Off) or bilinear (On) for portraits, HUD & 2D sprites.", Values=new[]{"0","1"}, Shown=new[]{"Off (Sharp)","On (Bilinear)"}, Default="0", NativeOnly=true },
            new OptionSpec { Tab="Graphics", Key="PS2X_NATIVE_BLUR", Label="Dialog & DoF blur", Description="Matches native 1x blur softness for dialog backgrounds and depth-of-field at high resolutions.", Values=new[]{"0","1"}, Shown=new[]{"Off","On"}, Default="1", NativeOnly=true },
            new OptionSpec { Tab="Graphics", Key="PS2X_ANTI_BLUR", Label="PS2 anti-blur", Description="Removes PS2 interlace / half-pixel anti-flicker softening.", Values=new[]{"0","1"}, Shown=new[]{"Off","On"}, Default="1" },
            new OptionSpec { Tab="Graphics", Section="WORLD & VISIBILITY", Key="PS2X_DRAW_DISTANCE", Label="Draw distance", Description="Extends character & object visibility without changing AI or aggro.", Values=new[]{"1","1.5","2","3"}, Shown=new[]{"1x (PS2)","1.5x","2x","3x"}, Default="1" },
            new OptionSpec { Tab="Graphics", Key="PS2X_DISTANCE_CULLING", Label="Distance culling", Description="Adjusts how far and how strongly distant scenery fades into background haze.", Values=new[]{"original","match","light","off"}, Shown=new[]{"Original (PS2)","Match draw dist.","Light haze","Off"}, Default="original" },

            // RT & Upscaling
            new OptionSpec { Tab="RtUpscaling", Section="RAY TRACING", Key="PS2X_PT_MODE", Label="Geo RT", Description="Real-time hardware ray-traced soft shadows, reflections & GI (requires RT GPU).", Values=new[]{"0","2"}, Shown=new[]{"Off","On"}, Default="0", NativeOnly=true },
            new OptionSpec { Tab="RtUpscaling", Key="PS2X_RT_QUALITY", Label="RT quality", Description="Normal: soft shadows, reflections, GI & refraction. High: adds deep RTAO, RT-lit reflections & volumetric lighting.", Values=new[]{"normal","high"}, Shown=new[]{"Normal","High"}, Default="high", NativeOnly=true },
            new OptionSpec { Tab="RtUpscaling", Key="PS2X_PT_DENOISER", Label="RT denoiser", Description="Cross-vendor ReBLUR, NVIDIA DLSS Ray Reconstruction, or fast SVGF.", Values=new[]{"reblur","dlss_rr","svgf"}, Shown=new[]{"ReBLUR (Cross-Vendor)","NVIDIA DLSS RR (4/4.5)","SVGF (Fast)"}, Default="reblur", NativeOnly=true },
            new OptionSpec { Tab="RtUpscaling", Key="PS2X_DLSS_RR_PRESET", Label="DLSS RR preset", Description="Ray Reconstruction Transformer preset: D / E (DLSS 4.0) or F (DLSS 4.5).", Values=new[]{"auto","d","e","f"}, Shown=new[]{"Auto (DLSS 4.5 F)","Preset D (DLSS 4 RR)","Preset E (DLSS 4 RR)","Preset F (DLSS 4.5 RR)"}, Default="auto", NativeOnly=true },
            new OptionSpec { Tab="RtUpscaling", Section="TEMPORAL UPSCALING & FG", Key="PS2X_UPSCALER", Label="Upscaler", Description="Temporal upscaling for Geo renderer & Geo RT: AMD FSR 3.1/4 or NVIDIA DLSS 3/4/4.5.", Values=new[]{"off","fsr","dlss"}, Shown=new[]{"Off","AMD FSR 3.1/4","NVIDIA DLSS 3/4/4.5"}, Default="off", NativeOnly=true },
            new OptionSpec { Tab="RtUpscaling", Key="PS2X_UPSCALER_QUALITY", Label="Upscaler quality", Description="Internal render scale for FSR / DLSS (from Native AA / DLAA to Ultra Performance).", Values=new[]{"native","quality","balanced","performance","ultra_performance"}, Shown=new[]{"Native AA / DLAA (1.0x)","Quality (0.67x)","Balanced (0.58x)","Performance (0.50x)","Ultra Performance (0.33x)"}, Default="quality", NativeOnly=true },
            new OptionSpec { Tab="RtUpscaling", Key="PS2X_DLSS_PRESET", Label="DLSS SR preset", Description="DLSS Transformer (K/L/M/J) or fast DLSS 3 CNN (E/F, recommended for RTX 20/30).", Values=new[]{"auto","k","l","m","j","e","f"}, Shown=new[]{"Auto (DLSS 4.5)","Preset K (DLSS 4)","Preset L (DLSS 4.5)","Preset M (DLSS 4.5)","Preset J (DLSS 4)","Preset E (DLSS 3 CNN)","Preset F (DLSS 3 CNN)"}, Default="auto", NativeOnly=true },
            new OptionSpec { Tab="RtUpscaling", Key="PS2X_FRAME_GEN", Label="Frame generation", Description="NVIDIA DLSS Frame Generation (2x on RTX 40+, MFG 3x/4x on RTX 50+).", Values=new[]{"off","dlss_fg","dlss_mfg_3x","dlss_mfg_4x"}, Shown=new[]{"Off","DLSS FG (2x)","DLSS MFG (3x)","DLSS MFG (4x)"}, Default="off", NativeOnly=true },

            // Audio & QoL
            new OptionSpec { Tab="AudioQol", Section="AUDIO", Key="PS2X_AUDIO_VOLUME", Label="Master volume", Description="Overall game audio output volume (0% to 100%).", Values=new[]{"0","5","10","15","20","25","30","35","40","45","50","55","60","65","70","75","80","85","90","95","100"}, Shown=new[]{"0%","5%","10%","15%","20%","25%","30%","35%","40%","45%","50%","55%","60%","65%","70%","75%","80%","85%","90%","95%","100%"}, Default="100" },
            new OptionSpec { Tab="AudioQol", Key="PS2X_AUDIO_MUTE", Label="Mute audio (M)", Description="Mute all game audio output.", Values=new[]{"0","1"}, Shown=new[]{"Off","On"}, Default="0" },
            new OptionSpec { Tab="AudioQol", Key="PS2X_MUTE_BG", Label="Mute in background", Description="Automatically mute game audio when the window loses focus.", Values=new[]{"0","1"}, Shown=new[]{"Off","On"}, Default="1" },
            new OptionSpec { Tab="AudioQol", Key="PS2X_PAUSE_MENU", Label="Pause in menu", Description="Pause gameplay and audio while the menu is open (Auto keeps Display, Graphics & RT tabs live).", Values=new[]{"auto","on","off"}, Shown=new[]{"Auto","On","Off"}, Default="auto" },
            new OptionSpec { Tab="AudioQol", Key="PS2X_AUDIO_INTERP", Label="Audio interpolation", Description="SPU2 voice resampling filter: PS2 Gaussian, Cubic Hermite, or 8-tap Windowed Sinc.", Values=new[]{"gaussian","cubic","sinc"}, Shown=new[]{"Gaussian (PS2)","Cubic","Sinc (8-tap)"}, Default="sinc" },
            new OptionSpec { Tab="AudioQol", Section="INTERFACE & LANGUAGE", Key="PS2X_LANG", Label="Language", Description="Interface language for the launcher and in-game menu (Auto detects OS language).", Values=LauncherI18n.LangCodes, Shown=LauncherI18n.LangDisplayNames, Default="auto" },
            new OptionSpec { Tab="AudioQol", Key="PS2X_THEME", Label="Theme", Description="Interface theme for the launcher and all in-game overlays (Light default, Auto follows OS).", Values=new[]{"auto","light","dark"}, Shown=new[]{"Auto (System)","Light","Dark"}, Default="light" },
            new OptionSpec { Tab="AudioQol", Key="PS2X_SHOW_FPS", Label="Performance overlay (F3)", Description="On-screen FPS, frame time, and hardware telemetry mode.", Values=new[]{"0","1","bar","2"}, Shown=new[]{"Off","Compact","Top Bar","Detailed"}, Default="1" },
            new OptionSpec { Tab="AudioQol", Key="PS2X_FPS_POS", Label="Overlay position", Description="Screen corner for the Compact and Detailed performance overlay.", Values=new[]{"top_right","top_left","bottom_left","bottom_right"}, Shown=new[]{"Top right","Top left","Bottom left","Bottom right"}, Default="top_right" },
            new OptionSpec { Tab="AudioQol", Key="PS2X_PAD_PROMPTS", Label="Button prompts", Description="Button icon style for in-game prompts (Geo renderer) and the F1 menu (Auto switches live between gamepad and KB/M).", Values=new[]{"auto","ps","xbox","kbm"}, Shown=new[]{"Auto","PlayStation (×/○)","Xbox / Deck (A/B)","Keyboard & Mouse"}, Default="auto" },
            new OptionSpec { Tab="AudioQol", Key="PS2X_HIDE_HUD", Label="Hide gameplay HUD (F2)", Description="Hide gameplay HUD while keeping dialogs and menus visible.", Values=new[]{"0","1"}, Shown=new[]{"Off","On"}, Default="0" },
            new OptionSpec { Tab="AudioQol", Key="PS2X_SKIP_INTRO", Label="Skip intro", Description="Automatically skip boot logos, opening movie, or both on startup.", Values=new[]{"off","logos","movie","all"}, Shown=new[]{"Off","Logos only","Intro movie only","Logos & intro"}, Default="off" },
            new OptionSpec { Tab="AudioQol", Key="PS2X_STATE_LOAD", Label="Auto-load savestate", Description="Load a savestate slot immediately on game boot.", Values=new[]{"","1","2","3","4","5","6","7","8","9"}, Shown=new[]{"Off","Slot 1","Slot 2","Slot 3","Slot 4","Slot 5","Slot 6","Slot 7","Slot 8","Slot 9"}, Default="" },

            // Debug (inside collapsible Advanced section of Data & Saves)
            new OptionSpec { Tab="Debug", Key="PS2X_EE_CYCLE_SCALE", Label="EE cycle scale", Description="CPU timing throttle: 0 = unlimited host speed, 1 = native EE.", Values=new[]{"0","1"}, Shown=new[]{"0 - Unlimited","1 - Native EE"}, Default="0" },
            new OptionSpec { Tab="Debug", Key="PS2X_DRAWSTATS", Label="Draw statistics", Description="Log per-frame draw call statistics to stderr.", Values=new[]{"0","1"}, Shown=new[]{"Off","On"}, Default="0" },
            new OptionSpec { Tab="Debug", Key="PS2X_DIALOG_TRACE", Label="Dialog trace", Description="Log 60 FPS dialog & camera script trace to stderr.", Values=new[]{"0","1"}, Shown=new[]{"Off","On"}, Default="0" },
        };

        private readonly string _root;
        private readonly string _launcherDir;
        private readonly string _assetsDir;
        private readonly string _dataDir;
        private readonly string _settingsJsonPath;
        private readonly bool _portable;
        private readonly bool _underRecompLauncher;
        private readonly string _recompDataDir;
        private readonly string _externalSettingsFile;
        private readonly string _externalControlsFile;
        private readonly string _runnerSource;
        private readonly string _runnerDirectory;
        private readonly string _runnerCopy;
        private readonly string _runtimeSettingsFile;
        private readonly string _runtimeControlsFile;

        private readonly Dictionary<string, string> _settings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private ControlsConfig _controlsConfig = ControlsConfig.MakePreset("classic");
        private ControlsConfig _editingControls = ControlsConfig.MakePreset("classic");
        private bool _controlsDirty = false;
        private bool _syncingControlsUi = false;
        private bool _captureActive = false;
        private bool _captureIsHotkey = false;
        private string _captureKey = "";
        private int _captureSlot = 0;
        private DateTime _captureArmedAtUtc = DateTime.MinValue;
        private bool _hideWhilePlaying = true;
        private string _debugEnvText = "";
        private string _selectedRegion = "auto";
        private string _repoUrl = "https://github.com/coasterpop/Project-GeoFortress";
        private string _localVersion = "0.9.1.1 Beta";
        private string _localCommit = "";

        private Window _window;
        private Grid _rootGrid;
        private IntPtr _shellSmallIcon = IntPtr.Zero;
        private IntPtr _shellLargeIcon = IntPtr.Zero;
        private readonly Dictionary<string, ComboBox> _optionControls = new Dictionary<string, ComboBox>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, CheckBox> _optionToggles = new Dictionary<string, CheckBox>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, TextBlock> _optionToggleLabels = new Dictionary<string, TextBlock>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Border> _optionRowBorders = new Dictionary<string, Border>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, TextBlock> _optionLabelBlocks = new Dictionary<string, TextBlock>(StringComparer.OrdinalIgnoreCase);
        private readonly List<Tuple<TextBlock, string>> _i18nBlocks = new List<Tuple<TextBlock, string>>();
        private readonly List<Tuple<FrameworkElement, string>> _i18nToolTips = new List<Tuple<FrameworkElement, string>>();
        private TextBlock _hidePlayingLabel, _hidePlayingState;
        private HwndSource _hwndSource;
        private bool _settingsSessionOpen = false;
        private string _regionAtSettingsOpen = "";

        private Button _play, _settingsBtn, _dataSavesBtn, _minimize, _maximize, _close;
        private Button _installGame, _installFolder, _importSaves, _backupSavesBtn, _openConfigBtn, _logsBtn, _savesBtn, _screenshotsBtn, _clearCacheBtn, _runCompatFromDataBtn;
        private Button _cancelSettings, _saveSettings, _resetDefaults, _pickDiscImage, _pickDiscFolder, _cancelInstallSource;
        private Button _pickSaveFile, _pickSaveFolder, _cancelImportSave, _updateBanner;
        private Button _copyCompatReport, _compatOpenLogsBtn, _rerunCompatBtn, _closeCompat;
        private Button _tabDisplay, _tabGraphics, _tabRtUpscaling, _tabAudioQol, _tabControls, _tabData;
        private Button _presetPs2, _presetHd, _presetHandheld, _presetGeoRt;
        private Button _homePresetPs2, _homePresetHd, _homePresetHandheld, _homePresetGeoRt, _homePresetUndoBtn;
        private Button _regionSwitchBtn, _homeThemeBtn;
        private Button _downloadFsrBtn, _downloadDlssBtn, _openUpscalersFolderBtn, _removeUpscalersBtn, _cancelUpscalerDownloadBtn;
        private Button _captureClearBtn, _captureCancelBtn, _cancelInstallBtn, _crashOpenLogsBtn, _crashCloseBtn;
        private Button _controlsSearchClearBtn, _jumpMovement, _jumpCombat, _jumpQuickSlots, _jumpMenu, _jumpHotkeys;
        private Button _controlsModeKbmBtn, _controlsModeGamepadBtn, _ctrlGpResetBtn;
        private Border _controlsGeneralCard, _controlsGamepadCard;
        private Grid _controlsFilterRow;
        private StackPanel _controlsGamepadHost, _controlsGamepadBindingsHost;
        private ComboBox _ctrlGpTriggerCombo;
        private int _controlsMode = 0; // 0 = Keyboard & Mouse, 1 = Gamepad
        private bool _firstConflictIsGamepad = false;
        private readonly Dictionary<string, ComboBox[]> _ctrlGpSlotCombos = new Dictionary<string, ComboBox[]>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Border> _ctrlGpRowBorders = new Dictionary<string, Border>(StringComparer.OrdinalIgnoreCase);
        private ComboBox _homeLangCombo, _regionCombo, _importTargetCombo;
        private bool _syncingThemeCombo, _isDarkTheme, _pendingResetDefaults;
        private TextBlock _upscalerStatusText, _upscalerProgressDetail, _homeGpuText, _regionTag, _settingsHeaderTitle, _settingsHeaderHotkeys, _homeHotkeysFooter, _playBtnText, _homePresetLabel, _homePresetToastText;
        private TextBlock _settingsRailTitle, _presetsRailTitle, _dataInstallHeader, _dataInstallDesc, _regionSelectLabel, _regionStatusText, _dataSavesHeader, _dataSavesDesc;
        private TextBlock _upscalerLibsTitle, _customEnvHeader, _installKicker, _installTitle, _installDesc, _importKicker, _importTitle, _importDesc, _importTargetLabel;
        private TextBlock _crashKicker, _crashTitle, _crashExitText, _dropOverlayTitle, _dropOverlayText, _controlsSearchPlaceholder;
        private Run _installSupportedRun;
        private TextBlock _compatKicker, _compatTitle, _compatVerdict, _compatSummary;
        private TextBlock _cardSysTitle, _cardSysBody, _cardGpuTitle, _cardGpuBody, _cardRenTitle, _cardRenBody, _cardRtTitle, _cardRtBody;
        private Expander _advancedExpander;
        private volatile bool _upscalerDownloading;
        private CancellationTokenSource _upscalerDownloadCts;
        private CancellationTokenSource _installCts;
        private Border _dragBar, _compatBadge, _controlsConflictBanner, _homePresetToast, _crashLogBox;
        private Grid _settingsPanel, _installSourcePanel, _importSavePanel, _compatPanel, _bindingCapturePanel, _busyPanel, _crashPanel, _dropOverlay, _controlsTabView;
        private StackPanel _displayOptionsHost, _graphicsOptionsHost, _rtUpscalingOptionsHost, _audioQolOptionsHost, _controlsGeneralHost, _controlsBindingsHost, _debugOptionsHost, _upscalerProgressPanel;
        private ScrollViewer _displayTabView, _graphicsTabView, _rtUpscalingTabView, _audioQolTabView, _controlsBindingsScroll, _dataTabView;
        private TextBlock _controlsConflictText, _captureKicker, _captureTitle, _capturePrompt, _captureHint;
        private ComboBox _ctrlPresetCombo, _ctrlMouseAimCombo, _ctrlWalkModeCombo;
        private CheckBox _ctrlMenuMouseToggle, _ctrlAutoHideToggle;
        private TextBlock _ctrlMenuMouseState, _ctrlAutoHideState;
        private Button _ctrlResetPresetBtn;
        private readonly Dictionary<string, Button[]> _ctrlSlotButtons = new Dictionary<string, Button[]>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Border> _ctrlRowBorders = new Dictionary<string, Border>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, FrameworkElement> _ctrlSectionHeaders = new Dictionary<string, FrameworkElement>(StringComparer.OrdinalIgnoreCase);
        private readonly List<Tuple<ControlsRowDef, Border, string>> _ctrlFilterRows = new List<Tuple<ControlsRowDef, Border, string>>();
        private string _firstConflictMapKey = null;
        private DispatcherTimer _conflictHighlightTimer;
        private Border _highlightedConflictBorder;
        private DispatcherTimer _homePresetToastTimer;
        private DispatcherTimer _copiedResetTimer;
        private Dictionary<string, string> _homePresetUndoSnapshot;
        private Dictionary<string, string> _homePresetUndoGeoBackup;
        private TextBox _debugEnvBox, _compatReport, _controlsSearchBox, _crashErrTail;
        private TextBlock _optionsHint, _sessionText, _progressHint, _statusText, _configSummary;
        private CheckBox _hidePlaying;
        private ProgressBar _installProgress, _upscalerProgressBar;
        private Ellipse _statusDot;
        private Run _versionLabel, _systemCheckLinkText;
        private Hyperlink _repoLink, _checkUpdatesLink, _systemCheckLink;

        private int _currentSettingsTab = 0;
        private bool _syncingLangCombo = false;
        private DispatcherTimer _timer;
        private DateTime _nextReadyCheck = DateTime.MinValue;
        private volatile bool _busy = false;
        private string _activeInstallStatusFile = null;
        private ReleaseInfo _latestRelease = null;
        private volatile bool _checkingUpdates = false;

        private readonly bool _skipConfigMigration;

        public LauncherApp(string root, string launcherDir, bool skipConfigMigration = false)
        {
            _root = root;
            _launcherDir = launcherDir;
            _assetsDir = System.IO.Path.Combine(launcherDir, "assets");
            _skipConfigMigration = skipConfigMigration ||
                string.Equals(Environment.GetEnvironmentVariable("PS2X_SKIP_CONFIG_MIGRATION"), "1", StringComparison.Ordinal);
            _underRecompLauncher = string.Equals(Environment.GetEnvironmentVariable("RECOMPLAUNCHER"), "1", StringComparison.Ordinal);
            _recompDataDir = (Environment.GetEnvironmentVariable("RECOMPLAUNCHER_DATA") ?? "").Trim();

            _portable = File.Exists(System.IO.Path.Combine(root, "release.json"));
            bool migratedPortableConfig = false;
            if (!string.IsNullOrEmpty(_recompDataDir))
            {
                Directory.CreateDirectory(_recompDataDir);
                _dataDir = System.IO.Path.Combine(_recompDataDir, "logs");
                Directory.CreateDirectory(_dataDir);
                _settingsJsonPath = System.IO.Path.Combine(_recompDataDir, "launcher-settings.json");
                _externalSettingsFile = System.IO.Path.Combine(_recompDataDir, "ps2EntryRunner.settings.ini");
                _externalControlsFile = GetControlsPathForSettingsIni(_externalSettingsFile);
            }
            else if (_portable)
            {
                // Keep standalone portable launcher settings in a dedicated config\ folder so updates
                // (via RecompLauncher or extracting a newer release archive) preserve user settings.
                _dataDir = System.IO.Path.Combine(root, "generated", "launcher");
                Directory.CreateDirectory(_dataDir);
                string configDir = System.IO.Path.Combine(root, "config");
                Directory.CreateDirectory(configDir);
                _settingsJsonPath = System.IO.Path.Combine(configDir, "settings.json");
                _externalSettingsFile = System.IO.Path.Combine(configDir, "ps2EntryRunner.settings.ini");
                _externalControlsFile = GetControlsPathForSettingsIni(_externalSettingsFile);

                string legacyJson = System.IO.Path.Combine(_dataDir, "settings.json");
                if (!File.Exists(_settingsJsonPath) && File.Exists(legacyJson))
                {
                    try { File.Copy(legacyJson, _settingsJsonPath, false); migratedPortableConfig = true; } catch { }
                }
                string newMarker = System.IO.Path.Combine(configDir, ConfigSchemaMarkerName);
                if (!File.Exists(newMarker))
                {
                    string legacyDataMarker = System.IO.Path.Combine(_dataDir, ConfigSchemaMarkerName);
                    string legacyRuntimeMarker = System.IO.Path.Combine(root, "runtime", ConfigSchemaMarkerName);
                    if (File.Exists(legacyDataMarker)) { try { File.Copy(legacyDataMarker, newMarker, false); } catch { } }
                    else if (File.Exists(legacyRuntimeMarker)) { try { File.Copy(legacyRuntimeMarker, newMarker, false); } catch { } }
                }
                string newMarkerJp = System.IO.Path.Combine(configDir, ConfigSchemaMarkerName + "_jp");
                if (!File.Exists(newMarkerJp))
                {
                    string legacyRuntimeMarkerJp = System.IO.Path.Combine(root, "runtime", ConfigSchemaMarkerName + "_jp");
                    if (File.Exists(legacyRuntimeMarkerJp)) { try { File.Copy(legacyRuntimeMarkerJp, newMarkerJp, false); } catch { } }
                }
            }
            else
            {
                _dataDir = System.IO.Path.Combine(root, "generated", "launcher");
                Directory.CreateDirectory(_dataDir);
                _settingsJsonPath = System.IO.Path.Combine(_dataDir, "settings.json");
                _externalSettingsFile = null;
                _externalControlsFile = null;
            }

            if (_portable)
            {
                _runnerDirectory = System.IO.Path.Combine(root, "runtime");
                _runnerSource = System.IO.Path.Combine(_runnerDirectory, "ps2EntryRunner.exe");
                _runnerCopy = _runnerSource;
                _runtimeSettingsFile = !string.IsNullOrEmpty(_externalSettingsFile)
                    ? _externalSettingsFile
                    : System.IO.Path.Combine(_runnerDirectory, "ps2EntryRunner.settings.ini");
            }
            else
            {
                _runnerSource = @"C:\sfexa\PS2Recomp\out\build-clang\ps2xRuntime\ps2EntryRunner.exe";
                _runnerDirectory = System.IO.Path.Combine(_dataDir, "runtime");
                _runnerCopy = System.IO.Path.Combine(_runnerDirectory, "ps2EntryRunner.exe");
                _runtimeSettingsFile = !string.IsNullOrEmpty(_externalSettingsFile)
                    ? _externalSettingsFile
                    : System.IO.Path.Combine(_runnerDirectory, "ps2EntryRunner.settings.ini");
            }
            _runtimeControlsFile = GetControlsPathForSettingsIni(_runtimeSettingsFile);
            bool iniMissingWithExistingJson = !migratedPortableConfig &&
                File.Exists(_settingsJsonPath) &&
                !File.Exists(_runtimeSettingsFile) &&
                (string.IsNullOrEmpty(_externalSettingsFile) || !File.Exists(_externalSettingsFile));
            if (!iniMissingWithExistingJson && !string.IsNullOrEmpty(_externalSettingsFile) && !File.Exists(_externalSettingsFile))
            {
                try
                {
                    string legacyIni = System.IO.Path.Combine(_runnerDirectory, "ps2EntryRunner.settings.ini");
                    if (!File.Exists(legacyIni))
                        legacyIni = System.IO.Path.Combine(_runnerDirectory, "ps2EntryRunner_jp.settings.ini");
                    if (File.Exists(legacyIni))
                    {
                        bool copyLegacyIni = !migratedPortableConfig;
                        if (migratedPortableConfig)
                        {
                            // Release zips no longer ship runtime\*.settings.ini, so an existing v2 INI
                            // newer than legacy generated\launcher\settings.json holds real F1 in-game edits.
                            string legacyJsonPath = System.IO.Path.Combine(_dataDir, "settings.json");
                            var legacyKv = ReadIniFile(legacyIni);
                            int legacyVer = 0;
                            string verStr;
                            if (legacyKv.TryGetValue("PS2X_CONFIG_VERSION", out verStr))
                                int.TryParse(verStr, out legacyVer);
                            if (legacyVer >= CurrentConfigVersion &&
                                (!File.Exists(legacyJsonPath) ||
                                 File.GetLastWriteTimeUtc(legacyIni) > File.GetLastWriteTimeUtc(legacyJsonPath).AddSeconds(1)))
                            {
                                copyLegacyIni = true;
                            }
                        }
                        if (copyLegacyIni)
                            File.Copy(legacyIni, _externalSettingsFile, false);
                    }
                }
                catch { }
            }
            if (!iniMissingWithExistingJson && !string.IsNullOrEmpty(_externalControlsFile) && !File.Exists(_externalControlsFile))
            {
                try
                {
                    string defaultCtrl = System.IO.Path.Combine(_runnerDirectory, "ps2EntryRunner.controls.ini");
                    if (!File.Exists(defaultCtrl))
                        defaultCtrl = System.IO.Path.Combine(_runnerDirectory, "ps2EntryRunner_jp.controls.ini");
                    if (File.Exists(defaultCtrl)) File.Copy(defaultCtrl, _externalControlsFile, false);
                }
                catch { }
            }

            if (!_skipConfigMigration)
                EnsureShaderCacheSchema();
            LoadManifest();
            LoadPreferences(iniMissingWithExistingJson, migratedPortableConfig);
        }

        private string GetGameDataDir()
        {
            if (!string.IsNullOrEmpty(_recompDataDir))
                return System.IO.Path.Combine(_recompDataDir, "game");
            return System.IO.Path.Combine(_root, "data", "game");
        }

        private string GetShaderCacheDir()
        {
            return !string.IsNullOrEmpty(_recompDataDir)
                ? System.IO.Path.Combine(_recompDataDir, "cache")
                : System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ProjectGeoFortress", "ShaderCache");
        }

        private string GetScreenshotsDir()
        {
            if (!string.IsNullOrEmpty(_recompDataDir))
                return System.IO.Path.Combine(_recompDataDir, "screenshots");
            string dir = System.IO.Path.Combine(_portable ? _root : _dataDir, "screenshots");
            if (!Directory.Exists(dir))
            {
                string alt = System.IO.Path.Combine(_dataDir, "screenshots");
                if (Directory.Exists(alt)) return alt;
            }
            return dir;
        }

        internal static string GetControlsPathForSettingsIni(string settingsIniPath)
        {
            if (string.IsNullOrEmpty(settingsIniPath)) return null;
            const string suffix = ".settings.ini";
            if (settingsIniPath.Length > suffix.Length &&
                settingsIniPath.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                return settingsIniPath.Substring(0, settingsIniPath.Length - suffix.Length) + ".controls.ini";
            return System.IO.Path.ChangeExtension(settingsIniPath, ".controls.ini");
        }

        private void SyncExternalSettingsToRuntime()
        {
            if (!string.IsNullOrEmpty(_externalSettingsFile) && File.Exists(_externalSettingsFile) &&
                !string.Equals(_externalSettingsFile, _runtimeSettingsFile, StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    Directory.CreateDirectory(_runnerDirectory);
                    File.Copy(_externalSettingsFile, _runtimeSettingsFile, true);
                }
                catch { }
            }
            if (!string.IsNullOrEmpty(_externalControlsFile) && File.Exists(_externalControlsFile) &&
                !string.Equals(_externalControlsFile, _runtimeControlsFile, StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    Directory.CreateDirectory(_runnerDirectory);
                    File.Copy(_externalControlsFile, _runtimeControlsFile, true);
                }
                catch { }
            }
        }

        private void SyncRuntimeSettingsToExternal()
        {
            if (!string.IsNullOrEmpty(_externalSettingsFile) && File.Exists(_runtimeSettingsFile) &&
                !string.Equals(_externalSettingsFile, _runtimeSettingsFile, StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    Directory.CreateDirectory(System.IO.Path.GetDirectoryName(_externalSettingsFile));
                    File.Copy(_runtimeSettingsFile, _externalSettingsFile, true);
                }
                catch { }
            }
            if (!string.IsNullOrEmpty(_externalControlsFile) && File.Exists(_runtimeControlsFile) &&
                !string.Equals(_externalControlsFile, _runtimeControlsFile, StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    Directory.CreateDirectory(System.IO.Path.GetDirectoryName(_externalControlsFile));
                    File.Copy(_runtimeControlsFile, _externalControlsFile, true);
                }
                catch { }
            }
        }

        private void SyncRunnerIniToRuntime(string runnerExe)
        {
            if (string.IsNullOrEmpty(runnerExe) || !string.IsNullOrEmpty(_externalSettingsFile)) return;
            string runnerIni = System.IO.Path.ChangeExtension(runnerExe, ".settings.ini");
            if (!string.Equals(runnerIni, _runtimeSettingsFile, StringComparison.OrdinalIgnoreCase) && File.Exists(runnerIni))
            {
                try { File.Copy(runnerIni, _runtimeSettingsFile, true); } catch { }
            }
            string runnerCtrl = System.IO.Path.ChangeExtension(runnerExe, ".controls.ini");
            if (!string.Equals(runnerCtrl, _runtimeControlsFile, StringComparison.OrdinalIgnoreCase))
            {
                if (File.Exists(runnerCtrl))
                {
                    try { File.Copy(runnerCtrl, _runtimeControlsFile, true); } catch { }
                }
                else if (File.Exists(_runtimeControlsFile))
                {
                    try { File.Delete(_runtimeControlsFile); } catch { }
                }
            }
        }

        private void LoadControlsConfig(bool preferControlsFile = false)
        {
            string ctrlPath = _runtimeControlsFile;
            if (!File.Exists(ctrlPath) && !string.IsNullOrEmpty(_runnerSource))
            {
                string srcCtrl = System.IO.Path.ChangeExtension(_runnerSource, ".controls.ini");
                if (File.Exists(srcCtrl)) ctrlPath = srcCtrl;
                else if (!string.IsNullOrEmpty(_runnerDirectory))
                {
                    string jpCtrl = System.IO.Path.Combine(_runnerDirectory, "ps2EntryRunner_jp.controls.ini");
                    if (File.Exists(jpCtrl)) ctrlPath = jpCtrl;
                }
            }
            string iniPath = _runtimeSettingsFile;
            if (!preferControlsFile && !File.Exists(iniPath) && !string.IsNullOrEmpty(_runnerSource))
                iniPath = System.IO.Path.ChangeExtension(_runnerSource, ".settings.ini");

            bool iniNewer = !preferControlsFile && _underRecompLauncher;
            if (!preferControlsFile && !iniNewer && !string.IsNullOrEmpty(iniPath) && File.Exists(iniPath) &&
                !string.IsNullOrEmpty(ctrlPath) && File.Exists(ctrlPath))
            {
                try
                {
                    if (File.GetLastWriteTimeUtc(iniPath) > File.GetLastWriteTimeUtc(ctrlPath))
                        iniNewer = true;
                }
                catch { }
            }
            var ini = preferControlsFile
                ? (File.Exists(_runtimeSettingsFile) ? ReadIniFile(_runtimeSettingsFile) : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase))
                : ReadRunnerSettings();
            _controlsConfig = ControlsConfig.ResolveStartup(ctrlPath, ini, iniNewer);
        }

        private void DeleteControlsFilesForReset()
        {
            var candidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrEmpty(_runtimeControlsFile)) candidates.Add(_runtimeControlsFile);
            if (!string.IsNullOrEmpty(_externalControlsFile)) candidates.Add(_externalControlsFile);
            if (!string.IsNullOrEmpty(_runnerDirectory))
            {
                candidates.Add(System.IO.Path.Combine(_runnerDirectory, "ps2EntryRunner.controls.ini"));
                candidates.Add(System.IO.Path.Combine(_runnerDirectory, "ps2EntryRunner_jp.controls.ini"));
            }
            if (!string.IsNullOrEmpty(_runnerSource))
                candidates.Add(System.IO.Path.ChangeExtension(_runnerSource, ".controls.ini"));
            string jpSrc = GetRunnerSourceForRegion(true);
            if (!string.IsNullOrEmpty(jpSrc))
                candidates.Add(System.IO.Path.ChangeExtension(jpSrc, ".controls.ini"));

            foreach (string p in candidates)
            {
                try { if (File.Exists(p)) File.Delete(p); } catch { }
            }
        }

        private void WriteControlsFile(ControlsConfig cfg)
        {
            if (cfg == null || string.IsNullOrEmpty(_runtimeControlsFile)) return;
            string dir = System.IO.Path.GetDirectoryName(_runtimeControlsFile);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string tmp = _runtimeControlsFile + ".tmp";
            File.WriteAllText(tmp, cfg.SerializeIni(), new UTF8Encoding(false));
            ReplaceFile(tmp, _runtimeControlsFile);
            SyncRuntimeSettingsToExternal();
        }

        private void LoadManifest()
        {
            string manifestPath = System.IO.Path.Combine(_root, "release.json");
            if (!File.Exists(manifestPath)) return;
            try
            {
                var ser = new JavaScriptSerializer();
                var map = ser.Deserialize<Dictionary<string, object>>(File.ReadAllText(manifestPath, Encoding.UTF8));
                if (map == null) return;
                if (map.ContainsKey("version") && map["version"] != null) _localVersion = Convert.ToString(map["version"]);
                if (map.ContainsKey("commit") && map["commit"] != null) _localCommit = Convert.ToString(map["commit"]);
                if (map.ContainsKey("repository") && map["repository"] != null) _repoUrl = Convert.ToString(map["repository"]);
            }
            catch { }
        }

        private static string ComputeUnifiedFps(string fps60, string targetFps)
        {
            if (fps60 != "1") return "30";
            if (string.IsNullOrEmpty(targetFps) || targetFps == "60") return "60";
            if (targetFps == "auto" || targetFps == "match" || targetFps == "refresh") return "auto";
            int n;
            if (int.TryParse(targetFps, out n))
            {
                if (n <= 60) return "60";
                if (n <= 130) return "120";
                if (n <= 180) return "144";
                return "240";
            }
            return "60";
        }

        private static void SplitUnifiedFps(string unified, out string fps60, out string targetFps)
        {
            if (unified == "30") { fps60 = "0"; targetFps = "60"; return; }
            fps60 = "1";
            if (unified == "120" || unified == "144" || unified == "240" || unified == "auto")
                targetFps = unified;
            else
                targetFps = "60";
        }

        private static string NormalizePresentFilter(string val)
        {
            string s = (val ?? "").Trim().ToLowerInvariant();
            if (s == "0" || s == "sharp" || s == "nearest") return "0";
            if (s == "1" || s == "smooth" || s == "area") return "1";
            if (s == "2" || s == "lanczos") return "lanczos";
            if (s == "3" || s == "fsr1" || s == "easu") return "fsr1";
            return "1";
        }

        private static string NormalizeSharpen(string val)
        {
            string s = (val ?? "").Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(s) || s == "off") return "0";
            int n;
            if (!int.TryParse(s, out n)) return "0";
            if (n < 0) n = 0;
            if (n > 100) n = 100;
            return (((n + 5) / 10) * 10).ToString();
        }

        private void EnsureShaderCacheSchema()
        {
            try
            {
                string cacheDir = GetShaderCacheDir();
                string marker = System.IO.Path.Combine(cacheDir, CacheSchemaMarkerName);
                if (File.Exists(marker)) return;

                if (Directory.Exists(cacheDir))
                {
                    foreach (var fi in new DirectoryInfo(cacheDir).GetFiles("*", SearchOption.AllDirectories))
                    {
                        try { fi.Delete(); } catch { }
                    }
                }
                foreach (string stray in new[] { "sfexa_geo_pipeline.cache", "pipeline_cache.bin" })
                {
                    string p = System.IO.Path.Combine(_runnerDirectory, stray);
                    if (File.Exists(p))
                    {
                        try { File.Delete(p); } catch { }
                    }
                }
                Directory.CreateDirectory(cacheDir);
                File.WriteAllText(marker, "v0.9.0\n", new UTF8Encoding(false));
            }
            catch { }
        }

        private static bool IsValidLangCode(string val)
        {
            if (string.IsNullOrWhiteSpace(val)) return false;
            switch (val.Trim().ToLowerInvariant())
            {
                case "auto":
                case "en":
                case "ru":
                case "ja":
                case "es":
                case "fr":
                case "pt":
                case "zh":
                    return true;
                default:
                    return false;
            }
        }

        private static void TryBackupPre090File(string srcPath)
        {
            if (string.IsNullOrEmpty(srcPath) || !File.Exists(srcPath)) return;
            try
            {
                string bakPath = System.IO.Path.ChangeExtension(srcPath, ".v08.bak");
                if (!File.Exists(bakPath))
                    File.Copy(srcPath, bakPath, false);
            }
            catch { }
        }

        private string GetConfigSchemaMarkerPath()
        {
            string dir = !string.IsNullOrEmpty(_recompDataDir)
                ? _recompDataDir
                : System.IO.Path.GetDirectoryName(_settingsJsonPath);
            return System.IO.Path.Combine(dir, ConfigSchemaMarkerName);
        }

        private void StampConfigSchemaMarkers()
        {
            try
            {
                string primary = GetConfigSchemaMarkerPath();
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(primary));
                if (!File.Exists(primary))
                    File.WriteAllText(primary, "v0.9.0\n", new UTF8Encoding(false));
                string iniDir = System.IO.Path.GetDirectoryName(_runtimeSettingsFile);
                if (!string.IsNullOrEmpty(iniDir) && Directory.Exists(iniDir))
                {
                    string iniMarker = System.IO.Path.Combine(iniDir, ConfigSchemaMarkerName);
                    if (!File.Exists(iniMarker))
                        File.WriteAllText(iniMarker, "v0.9.0\n", new UTF8Encoding(false));
                }
            }
            catch { }
        }

        private static string NormalizeAudioVolume(string val)
        {
            string s = (val ?? "").Trim();
            int n;
            if (!int.TryParse(s, out n)) return "100";
            if (n < 0) n = 0;
            if (n > 100) n = 100;
            return (((n + 2) / 5) * 5).ToString();
        }

        private static string NormalizeMuteBg(string val)
        {
            string s = (val ?? "").Trim().ToLowerInvariant();
            if (s == "0" || s == "false" || s == "off") return "0";
            return "1";
        }

        private static string NormalizePauseMenu(string val)
        {
            string s = (val ?? "").Trim().ToLowerInvariant();
            if (s == "on" || s == "1" || s == "true") return "on";
            if (s == "off" || s == "0" || s == "false") return "off";
            return "auto";
        }

        private static string NormalizeFpsPos(string val)
        {
            string s = (val ?? "").Trim().ToLowerInvariant();
            if (s == "top_left" || s == "1") return "top_left";
            if (s == "bottom_left" || s == "2") return "bottom_left";
            if (s == "bottom_right" || s == "3") return "bottom_right";
            return "top_right";
        }

        private void LoadPreferences(bool iniMissingWithExistingJson = false, bool migratedPortableConfig = false)
        {
            foreach (var spec in OptionSpecs)
                _settings[spec.Key] = spec.Default;
            _settings["PS2X_60FPS"] = "1";
            _settings["PS2X_TARGET_FPS"] = "60";

            Dictionary<string, object> jsonMap = null;
            int jsonConfigVersion = 0;
            bool jsonExists = File.Exists(_settingsJsonPath);
            if (jsonExists)
            {
                try
                {
                    var ser = new JavaScriptSerializer();
                    jsonMap = ser.Deserialize<Dictionary<string, object>>(File.ReadAllText(_settingsJsonPath, Encoding.UTF8));
                    if (jsonMap != null && jsonMap.ContainsKey("configVersion") && jsonMap["configVersion"] != null)
                        int.TryParse(Convert.ToString(jsonMap["configVersion"]), out jsonConfigVersion);
                }
                catch { jsonMap = null; }
            }

            bool activeIniExists = File.Exists(_runtimeSettingsFile);
            var activeIni = activeIniExists ? ReadIniFile(_runtimeSettingsFile) : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            int iniConfigVersion = 0;
            if (activeIni.ContainsKey("PS2X_CONFIG_VERSION"))
                int.TryParse(activeIni["PS2X_CONFIG_VERSION"], out iniConfigVersion);

            string primaryMarker = GetConfigSchemaMarkerPath();
            string iniDirPath = System.IO.Path.GetDirectoryName(_runtimeSettingsFile);
            string iniMarker = !string.IsNullOrEmpty(iniDirPath) ? System.IO.Path.Combine(iniDirPath, ConfigSchemaMarkerName) : "";
            bool alreadyMigrated = File.Exists(primaryMarker) || (!string.IsNullOrEmpty(iniMarker) && File.Exists(iniMarker));

            // One-time v0.9.0 upgrade migration NEVER re-triggers once the dedicated .config_schema_v090 sentinel exists
            // (even if RecompLauncher or the user edits ps2EntryRunner.settings.ini without PS2X_CONFIG_VERSION).
            bool jsonLegacy = !alreadyMigrated && jsonExists && jsonConfigVersion < CurrentConfigVersion;
            bool iniLegacy = !alreadyMigrated && activeIniExists && activeIni.Count > 0 && iniConfigVersion < CurrentConfigVersion;

            if (!_skipConfigMigration && (jsonLegacy || iniLegacy || iniMissingWithExistingJson))
            {
                // Preserve user identity / install choices across one-time 0.9.0 reset or manual INI deletion.
                if (jsonMap != null)
                {
                    if (jsonMap.ContainsKey("hideWhilePlaying") && jsonMap["hideWhilePlaying"] is bool)
                        _hideWhilePlaying = (bool)jsonMap["hideWhilePlaying"];
                    if (jsonMap.ContainsKey("region") && jsonMap["region"] != null)
                    {
                        string r = Convert.ToString(jsonMap["region"]).Trim().ToLowerInvariant();
                        if (r == "us" || r == "jp" || r == "auto") _selectedRegion = r;
                    }
                }
                string preservedLang = "auto";
                if (activeIni.ContainsKey("PS2X_LANG") && IsValidLangCode(activeIni["PS2X_LANG"]))
                    preservedLang = activeIni["PS2X_LANG"].Trim().ToLowerInvariant();
                else if (jsonMap != null && jsonMap.ContainsKey("PS2X_LANG") && jsonMap["PS2X_LANG"] != null && IsValidLangCode(Convert.ToString(jsonMap["PS2X_LANG"])))
                    preservedLang = Convert.ToString(jsonMap["PS2X_LANG"]).Trim().ToLowerInvariant();

                if (jsonLegacy) TryBackupPre090File(_settingsJsonPath);
                if (iniLegacy) TryBackupPre090File(_runtimeSettingsFile);

                _settings["PS2X_LANG"] = preservedLang;
                _settings["PS2X_UNIFIED_FPS"] = ComputeUnifiedFps(_settings["PS2X_60FPS"], _settings["PS2X_TARGET_FPS"]);
                _debugEnvText = "";
                _selectedGpu = "auto";
                _geoBackup.Clear();

                bool preserveExistingControls = iniMissingWithExistingJson && !jsonLegacy && !iniLegacy &&
                    !string.IsNullOrEmpty(_runtimeControlsFile) && File.Exists(_runtimeControlsFile);
                if (preserveExistingControls)
                    LoadControlsConfig(true);

                try
                {
                    SavePreferences(true, preserveExistingControls);
                    if (preserveExistingControls)
                    {
                        try { File.SetLastWriteTimeUtc(_runtimeControlsFile, DateTime.UtcNow); } catch { }
                    }
                    if (string.IsNullOrEmpty(_externalSettingsFile))
                    {
                        string jpIniPath = System.IO.Path.Combine(_runnerDirectory, "ps2EntryRunner_jp.settings.ini");
                        if (File.Exists(jpIniPath) && !string.Equals(jpIniPath, _runtimeSettingsFile, StringComparison.OrdinalIgnoreCase))
                        {
                            var jpIni = ReadIniFile(jpIniPath);
                            int jpVer = 0;
                            if (jpIni.ContainsKey("PS2X_CONFIG_VERSION"))
                                int.TryParse(jpIni["PS2X_CONFIG_VERSION"], out jpVer);
                            if (jpVer < CurrentConfigVersion || iniMissingWithExistingJson)
                            {
                                if (jpVer < CurrentConfigVersion) TryBackupPre090File(jpIniPath);
                                File.Copy(_runtimeSettingsFile, jpIniPath, true);
                            }
                        }
                    }
                    StampConfigSchemaMarkers();
                }
                catch { }
                LauncherI18n.SetLangSetting(_settings["PS2X_LANG"]);
                if (!preserveExistingControls)
                    LoadControlsConfig(true);
                return;
            }

            if (!_skipConfigMigration && !alreadyMigrated)
                StampConfigSchemaMarkers();

            if (jsonMap != null)
            {
                if (jsonMap.ContainsKey("hideWhilePlaying") && jsonMap["hideWhilePlaying"] is bool)
                    _hideWhilePlaying = (bool)jsonMap["hideWhilePlaying"];
                if (jsonMap.ContainsKey("debugEnv") && jsonMap["debugEnv"] != null)
                    _debugEnvText = Convert.ToString(jsonMap["debugEnv"]);
                if (jsonMap.ContainsKey("region") && jsonMap["region"] != null)
                {
                    string r = Convert.ToString(jsonMap["region"]).Trim().ToLowerInvariant();
                    if (r == "us" || r == "jp" || r == "auto") _selectedRegion = r;
                }
                if (jsonMap.ContainsKey("PS2X_VK_GPU") && jsonMap["PS2X_VK_GPU"] != null)
                {
                    string gv = Convert.ToString(jsonMap["PS2X_VK_GPU"]).Trim();
                    _selectedGpu = string.IsNullOrEmpty(gv) ? "auto" : gv;
                }
                if (jsonMap.ContainsKey("PS2X_60FPS") && jsonMap["PS2X_60FPS"] != null)
                    _settings["PS2X_60FPS"] = Convert.ToString(jsonMap["PS2X_60FPS"]);
                if (jsonMap.ContainsKey("PS2X_TARGET_FPS") && jsonMap["PS2X_TARGET_FPS"] != null)
                    _settings["PS2X_TARGET_FPS"] = Convert.ToString(jsonMap["PS2X_TARGET_FPS"]);
                foreach (var spec in OptionSpecs)
                {
                    if (spec.VirtualKey || !jsonMap.ContainsKey(spec.Key) || jsonMap[spec.Key] == null) continue;
                    string val = Convert.ToString(jsonMap[spec.Key]);
                    if (spec.Key == "PS2X_GS_BACKEND" && val == "native") val = "engine";
                    if (spec.Key == "PS2X_POST_AA" && val == "smaa_extreme") val = "smaa";
                    if (spec.Key == "PS2X_RT_QUALITY")
                    {
                        string rq = val.Trim().ToLowerInvariant();
                        val = (rq == "0" || rq == "normal") ? "normal" : "high";
                    }
                    if (spec.Key == "PS2X_PRESENT_FILTER") val = NormalizePresentFilter(val);
                    if (spec.Key == "PS2X_SHARPEN") val = NormalizeSharpen(val);
                    if (spec.Key == "PS2X_AUDIO_VOLUME") val = NormalizeAudioVolume(val);
                    if (spec.Key == "PS2X_MUTE_BG") val = NormalizeMuteBg(val);
                    if (spec.Key == "PS2X_PAUSE_MENU") val = NormalizePauseMenu(val);
                    if (spec.Key == "PS2X_FPS_POS") val = NormalizeFpsPos(val);
                    if (Array.IndexOf(spec.Values, val) >= 0) _settings[spec.Key] = val;
                }
            }

            _settings["PS2X_UNIFIED_FPS"] = ComputeUnifiedFps(_settings["PS2X_60FPS"], _settings["PS2X_TARGET_FPS"]);
            if (migratedPortableConfig && !File.Exists(_runtimeSettingsFile))
            {
                // Synthesize config\ps2EntryRunner.settings.ini directly from the migrated config\settings.json
                // instead of falling back to factory-default runtime\ps2EntryRunner.settings.ini.
                LoadControlsConfig(true);
                try
                {
                    SavePreferences(true, true);
                    if (!string.IsNullOrEmpty(_runtimeControlsFile) && File.Exists(_runtimeControlsFile))
                        File.SetLastWriteTimeUtc(_runtimeControlsFile, DateTime.UtcNow);
                }
                catch { }
                LauncherI18n.SetLangSetting(_settings["PS2X_LANG"]);
            }
            else
            {
                SyncFromRunnerIni();
                LauncherI18n.SetLangSetting(_settings["PS2X_LANG"]);
            }
        }

        private static Dictionary<string, string> ReadIniFile(string path)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return result;

            var rx = new Regex(@"^\s*(PS2X_[A-Z0-9_]+)\s*=\s*(.*?)\s*$");
            foreach (string line in File.ReadAllLines(path))
            {
                var m = rx.Match(line);
                if (!m.Success) continue;
                string key = m.Groups[1].Value;
                string val = m.Groups[2].Value;
                if (key == "PS2X_GS_BACKEND" && val == "native") val = "engine";
                if (key == "PS2X_POST_AA" && val == "smaa_extreme") val = "smaa";
                if (key == "PS2X_RT_QUALITY")
                {
                    string rq = val.Trim().ToLowerInvariant();
                    val = (rq == "0" || rq == "normal") ? "normal" : "high";
                }
                if (key == "PS2X_PRESENT_FILTER") val = NormalizePresentFilter(val);
                if (key == "PS2X_SHARPEN") val = NormalizeSharpen(val);
                if (key == "PS2X_AUDIO_VOLUME") val = NormalizeAudioVolume(val);
                if (key == "PS2X_MUTE_BG") val = NormalizeMuteBg(val);
                if (key == "PS2X_PAUSE_MENU") val = NormalizePauseMenu(val);
                if (key == "PS2X_FPS_POS") val = NormalizeFpsPos(val);
                if (key == "PS2X_PAD_PROMPTS")
                {
                    string pp = val.Trim().ToLowerInvariant();
                    if (pp == "playstation" || pp == "dualshock" || pp == "dualsense") val = "ps";
                    else if (pp == "deck" || pp == "steamdeck") val = "xbox";
                    else if (pp == "keyboard" || pp == "kbm" || pp == "kb" || pp == "mouse") val = "kbm";
                    else val = pp;
                }
                if (key == "PS2X_SHOW_FPS")
                {
                    string sf = val.Trim().ToLowerInvariant();
                    if (sf == "off" || sf == "false" || sf == "none") val = "0";
                    else if (sf == "on" || sf == "true" || sf == "compact") val = "1";
                    else if (sf == "topbar" || sf == "top_bar") val = "bar";
                    else if (sf == "detailed" || sf == "full") val = "2";
                    else val = sf;
                }
                if (key == "PS2X_PRESENT_PACING")
                {
                    string pc = val.Trim().ToLowerInvariant();
                    if (pc == "off" || pc == "false" || pc == "none") val = "0";
                    else if (pc == "on" || pc == "true" || pc == "1") val = "vsync";
                    else val = pc;
                }
                result[key] = val;
            }
            return result;
        }

        private Dictionary<string, string> ReadRunnerSettings()
        {
            string path = _runtimeSettingsFile;
            if (!File.Exists(path)) path = System.IO.Path.ChangeExtension(_runnerSource, ".settings.ini");
            return ReadIniFile(path);
        }

        private static readonly string[] GeoBackupKeys = new[]
        {
            "PS2X_ASPECT", "PS2X_PT_MODE", "PS2X_RT_QUALITY", "PS2X_PT_DENOISER",
            "PS2X_UPSCALER", "PS2X_UPSCALER_HUD", "PS2X_FRAME_GEN", "PS2X_GSN_MSAA",
            "PS2X_TARGET_FPS", "PS2X_DYNAMIC_FPS"
        };
        private const string GeoBackupPrefix = "PS2X_GEOBACKUP_";
        private readonly object _settingsSync = new object();
        private readonly Dictionary<string, string> _geoBackup = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private Dictionary<string, string> _geoBackupSnapshot = null;
        private ComboBox _gpuCombo;
        private readonly List<string> _gpuValues = new List<string> { "auto" };
        private string _selectedGpu = "auto";
        private string _detectedPrimaryGpu = "";
        private string _lastProbedGpu = null;
        private bool _gpuProbeDone = false;
        private bool _syncingGpuCombo = false;
        private int _detectedMaxFgMult = 1;
        private bool _gpuCapsKnown = false;
        private bool _gpuHasRayTracing = false;
        private bool _gpuIsNvidia = false;
        private bool _gpuIsNvidiaRtx = false;
        private bool _gpuHasExtStorage = true;

        private static bool IsNvidiaRtxGpuName(string gpuName)
        {
            if (string.IsNullOrWhiteSpace(gpuName)) return false;
            return gpuName.IndexOf("RTX", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   Regex.IsMatch(gpuName, @"\b(A10G?|A40|A[2456]\d{3}|L40S?|L4|T4)\b", RegexOptions.IgnoreCase);
        }
        private int _gpuProbeGeneration = 0;
        private TextBlock _fgHardwareNote;
        private TextBlock _rtHardwareNote;
        private TextBlock _upscalerHardwareNote;

        private static int ParseMaxFgMult(Dictionary<string, string> kv)
        {
            if (kv == null) return 1;
            string vkOk;
            if (!kv.TryGetValue("VK_OK", out vkOk) || vkOk != "1") return 1;
            string rawFg;
            int parsedFg;
            if (kv.TryGetValue("MAX_FG_MULT", out rawFg) && int.TryParse(rawFg, out parsedFg))
                return Math.Max(1, Math.Min(4, parsedFg));

            // Conservative fallback for older runner binaries that do not emit MAX_FG_MULT.
            bool hasExtStorage = !kv.ContainsKey("STORAGE_EXT_FORMATS") || kv["STORAGE_EXT_FORMATS"] == "1";
            bool dualSrc = kv.ContainsKey("DUAL_SRC_BLEND") && kv["DUAL_SRC_BLEND"] == "1";
            string gpu = kv.ContainsKey("GPU_NAME") ? kv["GPU_NAME"] : "";
            string devType = kv.ContainsKey("DEVICE_TYPE") ? kv["DEVICE_TYPE"] : "";
            bool isSoftwareCpu = string.Equals(devType, "CPU", StringComparison.OrdinalIgnoreCase) ||
                                 gpu.IndexOf("llvmpipe", StringComparison.OrdinalIgnoreCase) >= 0;
            if (!dualSrc || !hasExtStorage || isSoftwareCpu) return 1;
            string vendorId = kv.ContainsKey("VENDOR_ID") ? kv["VENDOR_ID"] : "";
            bool isNvidia = string.Equals(vendorId, "0x10DE", StringComparison.OrdinalIgnoreCase) ||
                            gpu.IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) >= 0;
            bool isRtx50 = isNvidia && (Regex.IsMatch(gpu, @"RTX\s*50\d{2}", RegexOptions.IgnoreCase) ||
                                        gpu.IndexOf("Blackwell", StringComparison.OrdinalIgnoreCase) >= 0);
            bool isRtx40 = isNvidia && (Regex.IsMatch(gpu, @"RTX\s*40\d{2}", RegexOptions.IgnoreCase) ||
                                        Regex.IsMatch(gpu, @"RTX\s*\d{4}\s*Ada", RegexOptions.IgnoreCase));
            return isRtx50 ? 4 : (isRtx40 ? 2 : 1);
        }

        private void SyncGpuComboSelection()
        {
            if (_gpuCombo == null) return;
            _syncingGpuCombo = true;
            try
            {
                string want = string.IsNullOrWhiteSpace(_selectedGpu) ? "auto" : _selectedGpu.Trim();
                int found = -1;
                for (int i = 0; i < _gpuValues.Count; i++)
                {
                    if (string.Equals(_gpuValues[i], want, StringComparison.OrdinalIgnoreCase))
                    {
                        found = i;
                        break;
                    }
                }
                if (found < 0 && !string.Equals(want, "auto", StringComparison.OrdinalIgnoreCase))
                {
                    _gpuValues.Add(want);
                    _gpuCombo.Items.Add(new ComboBoxItem { Content = want + (_gpuProbeDone ? (" (" + LauncherI18n.Tr("not detected") + ")") : ""), Tag = "missing_gpu" });
                    found = _gpuValues.Count - 1;
                }
                _gpuCombo.SelectedIndex = found >= 0 ? found : 0;
            }
            finally
            {
                _syncingGpuCombo = false;
            }
        }

        private void ApplyDetectedGpusToCombo(List<string> detectedGpus, string primaryGpuName)
        {
            if (!string.IsNullOrWhiteSpace(primaryGpuName))
            {
                _detectedPrimaryGpu = primaryGpuName.Trim();
                if (_homeGpuText != null) _homeGpuText.Text = _detectedPrimaryGpu;
            }
            if (_gpuCombo == null || detectedGpus == null) return;
            _syncingGpuCombo = true;
            try
            {
                string current = _selectedGpu;
                if (_gpuCombo.SelectedIndex >= 0 && _gpuCombo.SelectedIndex < _gpuValues.Count)
                    current = _gpuValues[_gpuCombo.SelectedIndex];
                _gpuValues.Clear();
                _gpuCombo.Items.Clear();
                _gpuValues.Add("auto");
                _gpuCombo.Items.Add(new ComboBoxItem { Content = LauncherI18n.Tr("Auto (Recommended)") });
                foreach (string entry in detectedGpus)
                {
                    string[] parts = entry.Split('|');
                    string name = parts.Length > 0 ? parts[0].Trim() : "";
                    string dtype = parts.Length > 1 ? parts[1].Trim() : "";
                    if (string.IsNullOrEmpty(name)) continue;
                    bool dup = false;
                    for (int i = 1; i < _gpuValues.Count; i++)
                        if (string.Equals(_gpuValues[i], name, StringComparison.OrdinalIgnoreCase)) { dup = true; break; }
                    if (dup) continue;
                    _gpuValues.Add(name);
                    string label = string.IsNullOrEmpty(dtype) ? name : (name + " (" + dtype + ")");
                    _gpuCombo.Items.Add(new ComboBoxItem { Content = label });
                }
                _gpuProbeDone = true;
                string want = string.IsNullOrWhiteSpace(current) ? "auto" : current.Trim();
                int found = -1;
                for (int i = 0; i < _gpuValues.Count; i++)
                {
                    if (string.Equals(_gpuValues[i], want, StringComparison.OrdinalIgnoreCase))
                    {
                        found = i;
                        break;
                    }
                }
                if (found < 0 && !string.Equals(want, "auto", StringComparison.OrdinalIgnoreCase))
                {
                    _gpuValues.Add(want);
                    _gpuCombo.Items.Add(new ComboBoxItem { Content = want + " (" + LauncherI18n.Tr("not detected") + ")", Tag = "missing_gpu" });
                    found = _gpuValues.Count - 1;
                }
                _gpuCombo.SelectedIndex = found >= 0 ? found : 0;
            }
            finally
            {
                _syncingGpuCombo = false;
            }
        }

        private string ResolveGpuProbeExe()
        {
            if (File.Exists(_runnerSource)) return _runnerSource;
            if (File.Exists(_runnerCopy)) return _runnerCopy;
            string jpPackaged = System.IO.Path.Combine(_runnerDirectory, "ps2EntryRunner_jp.exe");
            if (File.Exists(jpPackaged)) return jpPackaged;
            string jpDev = @"C:\sfexa\PS2Recomp\out\build-clang-jp\ps2xRuntime\ps2EntryRunner_jp.exe";
            if (File.Exists(jpDev)) return jpDev;
            return null;
        }

        private static Dictionary<string, string> RunGpuCheckProcess(string probeExe, string selectedGpu, int timeoutMs)
        {
            var psi = new ProcessStartInfo(probeExe, "--check-gpu")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                WorkingDirectory = System.IO.Path.GetDirectoryName(probeExe)
            };
            if (!string.IsNullOrWhiteSpace(selectedGpu) && !string.Equals(selectedGpu, "auto", StringComparison.OrdinalIgnoreCase))
                psi.EnvironmentVariables["PS2X_VK_GPU"] = selectedGpu.Trim();
            else
                psi.EnvironmentVariables.Remove("PS2X_VK_GPU");

            var kv = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            using (var p = Process.Start(psi))
            {
                // Drain stderr asynchronously so >4 KB Vulkan layer/driver messages never deadlock the pipe.
                p.ErrorDataReceived += (s, e) => { };
                p.BeginErrorReadLine();
                var outTask = p.StandardOutput.ReadToEndAsync();
                if (!p.WaitForExit(timeoutMs))
                {
                    try { p.Kill(); } catch { }
                    return kv;
                }
                string stdout = outTask.Wait(1000) ? outTask.Result : "";
                foreach (string raw in stdout.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    int eq = raw.IndexOf('=');
                    if (eq > 0) kv[raw.Substring(0, eq).Trim()] = raw.Substring(eq + 1).Trim();
                }
            }
            return kv;
        }

        private void ProbeAvailableGpusAsync(string targetGpu = null)
        {
            string probeExe = ResolveGpuProbeExe();
            if (string.IsNullOrEmpty(probeExe)) return;
            string gpuToProbe = string.IsNullOrWhiteSpace(targetGpu) ? _selectedGpu : targetGpu.Trim();
            int gen = Interlocked.Increment(ref _gpuProbeGeneration);
            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    var kv = RunGpuCheckProcess(probeExe, gpuToProbe, 6000);
                    var detected = new List<string>();
                    int gpuCount = 0;
                    if (kv.ContainsKey("GPU_COUNT")) int.TryParse(kv["GPU_COUNT"], out gpuCount);
                    for (int gi = 0; gi < gpuCount; gi++)
                    {
                        string gVal;
                        if (kv.TryGetValue("GPU_" + gi, out gVal) && !string.IsNullOrWhiteSpace(gVal))
                            detected.Add(gVal);
                    }
                    string primaryGpu = kv.ContainsKey("GPU_NAME") ? kv["GPU_NAME"] : "";
                    bool capsValid = kv.ContainsKey("VK_OK");
                    bool vkOk = kv.ContainsKey("VK_OK") && kv["VK_OK"] == "1";
                    int maxFg = ParseMaxFgMult(kv);
                    string vendorId = kv.ContainsKey("VENDOR_ID") ? kv["VENDOR_ID"] : "";
                    bool isNvidia = vkOk && (string.Equals(vendorId, "0x10DE", StringComparison.OrdinalIgnoreCase) ||
                                             primaryGpu.IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) >= 0);
                    bool isNvidiaRtx = isNvidia && IsNvidiaRtxGpuName(primaryGpu);
                    bool hasExtStorage = !kv.ContainsKey("STORAGE_EXT_FORMATS") || kv["STORAGE_EXT_FORMATS"] == "1";
                    bool hasRt = vkOk && hasExtStorage &&
                                 kv.ContainsKey("RAY_TRACING") && kv["RAY_TRACING"] == "1" &&
                                 kv.ContainsKey("BINDLESS") && kv["BINDLESS"] == "1";
                    if ((detected.Count > 0 || !string.IsNullOrEmpty(primaryGpu) || capsValid) && _window != null)
                    {
                        _window.Dispatcher.BeginInvoke(new Action(() =>
                        {
                            if (gen != _gpuProbeGeneration) return;
                            _lastProbedGpu = string.IsNullOrWhiteSpace(gpuToProbe) ? "auto" : gpuToProbe;
                            if (capsValid)
                            {
                                _detectedMaxFgMult = maxFg;
                                _gpuHasRayTracing = hasRt;
                                _gpuIsNvidia = isNvidia;
                                _gpuIsNvidiaRtx = isNvidiaRtx;
                                _gpuHasExtStorage = hasExtStorage;
                                _gpuCapsKnown = true;
                            }
                            if (detected.Count > 0 || !string.IsNullOrEmpty(primaryGpu))
                                ApplyDetectedGpusToCombo(detected, primaryGpu);
                            if (_optionControls.ContainsKey("PS2X_GS_BACKEND"))
                                UpdateOptionAvailability();
                        }));
                    }
                }
                catch { }
            });
        }

        private void SyncFromRunnerIni()
        {
            var ini = ReadRunnerSettings();
            _geoBackup.Clear();
            foreach (var kv in ini)
            {
                if (kv.Key.StartsWith(GeoBackupPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    _geoBackup[kv.Key.Substring(GeoBackupPrefix.Length)] = kv.Value;
                    continue;
                }
                if (kv.Key == "PS2X_WINDOW_MODE" && (kv.Value == "windowed" || kv.Value == "borderless"))
                {
                    _settings["windowMode"] = kv.Value;
                    continue;
                }
                if (string.Equals(kv.Key, "PS2X_VK_GPU", StringComparison.OrdinalIgnoreCase))
                {
                    _selectedGpu = string.IsNullOrWhiteSpace(kv.Value) ? "auto" : kv.Value.Trim();
                    continue;
                }
                if (string.Equals(kv.Key, "PS2X_60FPS", StringComparison.OrdinalIgnoreCase))
                {
                    _settings["PS2X_60FPS"] = kv.Value;
                    continue;
                }
                if (string.Equals(kv.Key, "PS2X_TARGET_FPS", StringComparison.OrdinalIgnoreCase))
                {
                    _settings["PS2X_TARGET_FPS"] = kv.Value;
                    continue;
                }
                foreach (var spec in OptionSpecs)
                {
                    if (!spec.VirtualKey && string.Equals(spec.Key, kv.Key, StringComparison.OrdinalIgnoreCase) && Array.IndexOf(spec.Values, kv.Value) >= 0)
                    {
                        _settings[spec.Key] = kv.Value;
                        break;
                    }
                }
            }
            _settings["PS2X_UNIFIED_FPS"] = ComputeUnifiedFps(_settings["PS2X_60FPS"], _settings["PS2X_TARGET_FPS"]);
            LauncherI18n.SetLangSetting(_settings["PS2X_LANG"]);
            LoadControlsConfig();
        }

        private void SavePreferences(bool resetIniClean = false, bool syncControlsKeys = false)
        {
            string fps60, targetFps;
            SplitUnifiedFps(_settings["PS2X_UNIFIED_FPS"], out fps60, out targetFps);
            _settings["PS2X_60FPS"] = fps60;
            _settings["PS2X_TARGET_FPS"] = targetFps;

            Directory.CreateDirectory(_dataDir);
            string jsonDir = System.IO.Path.GetDirectoryName(_settingsJsonPath);
            if (!string.IsNullOrEmpty(jsonDir)) Directory.CreateDirectory(jsonDir);
            var jsonMap = new Dictionary<string, object>();
            jsonMap["configVersion"] = CurrentConfigVersion;
            jsonMap["frameRate"] = fps60 == "1" ? 60 : 30;
            jsonMap["hideWhilePlaying"] = _hideWhilePlaying;
            jsonMap["debugEnv"] = _debugEnvText ?? "";
            jsonMap["region"] = _selectedRegion ?? "auto";
            jsonMap["PS2X_VK_GPU"] = string.IsNullOrWhiteSpace(_selectedGpu) ? "auto" : _selectedGpu.Trim();
            jsonMap["PS2X_60FPS"] = fps60;
            jsonMap["PS2X_TARGET_FPS"] = targetFps;
            foreach (var spec in OptionSpecs)
            {
                if (!spec.VirtualKey)
                    jsonMap[spec.Key] = _settings[spec.Key];
            }

            var ser = new JavaScriptSerializer();
            string tmpJson = _settingsJsonPath + ".tmp";
            File.WriteAllText(tmpJson, ser.Serialize(jsonMap), Encoding.UTF8);
            ReplaceFile(tmpJson, _settingsJsonPath);

            Directory.CreateDirectory(_runnerDirectory);
            string iniDir = System.IO.Path.GetDirectoryName(_runtimeSettingsFile);
            if (!string.IsNullOrEmpty(iniDir)) Directory.CreateDirectory(iniDir);
            var ini = resetIniClean ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) : ReadRunnerSettings();
            ini["PS2X_CONFIG_VERSION"] = CurrentConfigVersion.ToString();
            ini["PS2X_60FPS"] = fps60;
            ini["PS2X_TARGET_FPS"] = targetFps;
            foreach (var spec in OptionSpecs)
            {
                if (!spec.VirtualKey && spec.Tab != "Debug" && spec.Key != "PS2X_STATE_LOAD" &&
                    spec.Key.StartsWith("PS2X_", StringComparison.OrdinalIgnoreCase))
                    ini[spec.Key] = _settings[spec.Key];
            }
            if (resetIniClean && !ini.ContainsKey("PS2X_UPSCALER_HUD"))
                ini["PS2X_UPSCALER_HUD"] = "0";
            if (_controlsConfig != null && (!resetIniClean || syncControlsKeys))
            {
                ini["PS2X_INPUT_PRESET"] = ControlsConfig.NormalizePreset(_controlsConfig.Preset);
                ini["PS2X_MOUSE_AIM"] = _controlsConfig.ToSettingsIniAimMode();
                ini["PS2X_CURSOR_AUTOHIDE"] = _controlsConfig.CursorAutoHide ? "1" : "0";
            }
            else if (resetIniClean)
            {
                ini["PS2X_INPUT_PRESET"] = "classic";
                ini["PS2X_MOUSE_AIM"] = "off";
                ini["PS2X_CURSOR_AUTOHIDE"] = "1";
            }
            if (_settings.ContainsKey("windowMode"))
                ini["PS2X_WINDOW_MODE"] = _settings["windowMode"];
            ini["PS2X_VK_GPU"] = string.IsNullOrWhiteSpace(_selectedGpu) ? "auto" : _selectedGpu.Trim();

            foreach (string k in GeoBackupKeys)
                ini.Remove(GeoBackupPrefix + k);
            foreach (var kv in _geoBackup)
                ini[GeoBackupPrefix + kv.Key] = kv.Value;

            var keys = new List<string>(ini.Keys);
            keys.Sort(StringComparer.Ordinal);
            var lines = new List<string> { "# Shared launcher / in-game menu settings. R1+SELECT / F1 remains available." };
            foreach (string k in keys) lines.Add(k + "=" + ini[k]);

            string tmpIni = _runtimeSettingsFile + ".tmp";
            File.WriteAllLines(tmpIni, lines.ToArray(), new UTF8Encoding(false));
            ReplaceFile(tmpIni, _runtimeSettingsFile);
            SyncRuntimeSettingsToExternal();
        }

        private static void ReplaceFile(string tempPath, string destPath)
        {
            if (File.Exists(destPath))
            {
                try
                {
                    File.Replace(tempPath, destPath, null, true);
                    return;
                }
                catch (IOException) { }
                catch (PlatformNotSupportedException) { }
                catch (UnauthorizedAccessException) { }
                File.Delete(destPath);
            }
            File.Move(tempPath, destPath);
        }

        private sealed class ElfHashCacheEntry
        {
            public long Length;
            public DateTime LastWriteTimeUtc;
            public string Sha256;
        }

        private static readonly object _elfHashCacheLock = new object();
        private static readonly Dictionary<string, ElfHashCacheEntry> _elfHashCache =
            new Dictionary<string, ElfHashCacheEntry>(StringComparer.OrdinalIgnoreCase);

        private static string ComputeSha256HexCached(string path)
        {
            string full = System.IO.Path.GetFullPath(path);
            var fi = new FileInfo(full);
            if (!fi.Exists) return "";
            long len = fi.Length;
            DateTime mtime = fi.LastWriteTimeUtc;
            lock (_elfHashCacheLock)
            {
                ElfHashCacheEntry entry;
                if (_elfHashCache.TryGetValue(full, out entry) &&
                    entry.Length == len && entry.LastWriteTimeUtc == mtime)
                    return entry.Sha256;
            }
            string hex = ComputeSha256Hex(full);
            lock (_elfHashCacheLock)
            {
                _elfHashCache[full] = new ElfHashCacheEntry
                {
                    Length = len,
                    LastWriteTimeUtc = mtime,
                    Sha256 = hex
                };
            }
            return hex;
        }

        private bool IsValidInstalledDirForRegion(string gameRoot, bool expectJp)
        {
            if (string.IsNullOrEmpty(gameRoot) || !Directory.Exists(gameRoot)) return false;
            string installJson = System.IO.Path.Combine(gameRoot, "install.json");
            if (!File.Exists(installJson)) return false;
            try
            {
                var ser = new JavaScriptSerializer();
                var map = ser.Deserialize<Dictionary<string, object>>(File.ReadAllText(installJson, Encoding.UTF8));
                if (map == null) return false;
                if (Convert.ToInt32(map["schema"]) != 1) return false;
                string gameSerial = Convert.ToString(map["game"]);
                string gameRegion = Convert.ToString(map["region"]);
                bool isUs = gameSerial == "SLUS-21567" && gameRegion == "NTSC-U";
                bool isJp = gameSerial == "SLPM-66646" && gameRegion == "NTSC-J";
                if (expectJp ? !isJp : !isUs) return false;
                var files = map["files"] as ArrayList;
                if (files == null || files.Count == 0) return false;

                string canonical = System.IO.Path.GetFullPath(gameRoot) + System.IO.Path.DirectorySeparatorChar;
                foreach (object item in files)
                {
                    var fm = item as Dictionary<string, object>;
                    if (fm == null) return false;
                    string rel = Convert.ToString(fm["path"]);
                    long expectedSize = Convert.ToInt64(fm["size"]);
                    string full = System.IO.Path.GetFullPath(System.IO.Path.Combine(gameRoot, rel));
                    if (!full.StartsWith(canonical, StringComparison.OrdinalIgnoreCase)) return false;
                    var fi = new FileInfo(full);
                    if (!fi.Exists || fi.Length != expectedSize) return false;
                }
                string elfPath = System.IO.Path.Combine(gameRoot, expectJp ? "SLPM_666.46" : "SLUS_215.67");
                string expectedHash = expectJp ? ExpectedJpElfSha256 : ExpectedElfSha256;
                return string.Equals(ComputeSha256HexCached(elfPath), expectedHash, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        private string FindInstalledRegionDir(bool isJp)
        {
            if (_portable)
            {
                string primary = GetGameDataDir();
                if (IsValidInstalledDirForRegion(primary, isJp)) return primary;
                string parent = System.IO.Path.GetDirectoryName(primary) ?? _root;
                string alt = System.IO.Path.Combine(parent, isJp ? "game_jp" : "game_us");
                if (IsValidInstalledDirForRegion(alt, isJp)) return alt;
                string legacyAlt = System.IO.Path.Combine(_dataDir, isJp ? "game_jp" : "game_us");
                if (IsValidInstalledDirForRegion(legacyAlt, isJp)) return legacyAlt;
                return null;
            }
            string parentDir = System.IO.Path.GetDirectoryName(_root);
            string devDir = System.IO.Path.Combine(parentDir, isJp ? "disc_jp" : "disc");
            string devElf = System.IO.Path.Combine(devDir, isJp ? "SLPM_666.46" : "SLUS_215.67");
            return File.Exists(devElf) ? devDir : null;
        }

        private bool IsRegionInstalled(bool isJp)
        {
            return FindInstalledRegionDir(isJp) != null;
        }

        private bool IsGameInstalled()
        {
            return IsRegionInstalled(false) || IsRegionInstalled(true);
        }

        private bool ResolveActiveIsJp()
        {
            string envRegion = Environment.GetEnvironmentVariable("SFEXA_REGION");
            if (string.Equals(envRegion, "JP", StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(envRegion, "US", StringComparison.OrdinalIgnoreCase)) return false;

            bool hasUs = IsRegionInstalled(false);
            bool hasJp = IsRegionInstalled(true);
            if (_selectedRegion == "jp" && hasJp) return true;
            if (_selectedRegion == "us" && hasUs) return false;
            if (hasJp && !hasUs) return true;
            return false;
        }

        private string GetRunnerSourceForRegion(bool isJp)
        {
            if (!isJp) return _runnerSource;
            return _portable
                ? System.IO.Path.Combine(_runnerDirectory, "ps2EntryRunner_jp.exe")
                : @"C:\sfexa\PS2Recomp\out\build-clang-jp\ps2xRuntime\ps2EntryRunner_jp.exe";
        }

        private string ResolveInstallTargetDir(string detectedRegion, out bool willReplaceExisting)
        {
            bool wantJp = string.Equals(detectedRegion, "jp", StringComparison.OrdinalIgnoreCase);
            string existing = _portable ? FindInstalledRegionDir(wantJp) : null;
            if (existing != null)
            {
                willReplaceExisting = true;
                return existing;
            }
            string defDir = GetGameDataDir();
            if (!Directory.Exists(defDir))
            {
                willReplaceExisting = false;
                return defDir;
            }
            // If data\game holds the OTHER region, place this region cleanly alongside it in game_jp / game_us.
            if (IsValidInstalledDirForRegion(defDir, !wantJp))
            {
                string parent = System.IO.Path.GetDirectoryName(defDir) ?? _root;
                string sideDir = System.IO.Path.Combine(parent, wantJp ? "game_jp" : "game_us");
                willReplaceExisting = Directory.Exists(sideDir);
                return sideDir;
            }
            // Incomplete or corrupted existing folder at data\game: offer replacement.
            willReplaceExisting = true;
            return defDir;
        }

        private static string ComputeSha256Hex(string path)
        {
            using (var sha = SHA256.Create())
            using (var fs = File.OpenRead(path))
            {
                byte[] hash = sha.ComputeHash(fs);
                var sb = new StringBuilder(hash.Length * 2);
                foreach (byte b in hash) sb.Append(b.ToString("X2"));
                return sb.ToString();
            }
        }

        private bool CheckReadiness(out string message)
        {
            bool activeJp = ResolveActiveIsJp();
            string activeRunner = GetRunnerSourceForRegion(activeJp);
            if (!File.Exists(activeRunner))
            {
                message = LauncherI18n.Tr(activeJp ? "Japanese runner (ps2EntryRunner_jp.exe) is missing" : "Runner is missing");
                return false;
            }
            if (_portable)
            {
                string sums = System.IO.Path.Combine(_root, "SHA256SUMS.txt");
                if (File.Exists(sums))
                {
                    var rx = new Regex(@"^[0-9a-fA-F]{64}\s+runtime/([^/]+\.dll)$");
                    foreach (string line in File.ReadAllLines(sums))
                    {
                        var m = rx.Match(line);
                        if (m.Success && !File.Exists(System.IO.Path.Combine(_root, "runtime", m.Groups[1].Value)))
                        {
                            message = LauncherI18n.Tr("Runtime dependency is missing");
                            return false;
                        }
                    }
                }
                if (!IsGameInstalled()) { message = LauncherI18n.Tr("Game not installed or incomplete"); return false; }
            }
            else
            {
                if (!IsGameInstalled()) { message = LauncherI18n.Tr("Game data is missing"); return false; }
            }
            message = LauncherI18n.Tr("Ready to play");
            return true;
        }

        private static SolidColorBrush BrushFromHex(string hex)
        {
            var b = (SolidColorBrush)new BrushConverter().ConvertFromString(hex);
            if (b != null && b.CanFreeze) b.Freeze();
            return b;
        }

        private static bool DetectSystemDarkTheme()
        {
            try
            {
                object v = Microsoft.Win32.Registry.GetValue(
                    @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                    "AppsUseLightTheme", 1);
                if (v is int) return ((int)v) == 0;
            }
            catch { }
            return false;
        }

        private bool ResolveDarkTheme(string overrideMode = null)
        {
            string mode = !string.IsNullOrEmpty(overrideMode)
                ? overrideMode
                : (_settings.ContainsKey("PS2X_THEME") ? (_settings["PS2X_THEME"] ?? "light") : "light");
            if (string.Equals(mode, "dark", StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(mode, "light", StringComparison.OrdinalIgnoreCase)) return false;
            return DetectSystemDarkTheme();
        }

        private void ApplyDwmWindowChrome(bool dark)
        {
            try
            {
                IntPtr hwnd = new WindowInteropHelper(_window).Handle;
                if (hwnd == IntPtr.Zero) return;
                int darkMode = dark ? 1 : 0;
                NativeMethods.DwmSetWindowAttribute(hwnd, 20, ref darkMode, 4); // DWMWA_USE_IMMERSIVE_DARK_MODE
                // COLORREF is 0x00BBGGRR: Light=#D4C9B8 -> 0x00B8C9D4; Dark=#2A3444 -> 0x0044342A
                int borderColor = dark ? 0x0044342A : 0x00B8C9D4;
                NativeMethods.DwmSetWindowAttribute(hwnd, 34, ref borderColor, 4); // DWMWA_BORDER_COLOR
            }
            catch { }
        }

        private void UpdateThemeButtonText(string overrideMode = null)
        {
            if (_homeThemeBtn == null) return;
            string mode = !string.IsNullOrEmpty(overrideMode)
                ? overrideMode
                : (_settings.ContainsKey("PS2X_THEME") ? (_settings["PS2X_THEME"] ?? "light") : "light");
            if (mode == "dark")
                _homeThemeBtn.Content = "\u263E " + LauncherI18n.Tr("Dark");
            else if (mode == "light")
                _homeThemeBtn.Content = "\u2600 " + LauncherI18n.Tr("Light");
            else
                _homeThemeBtn.Content = (_isDarkTheme ? "\u263E " : "\u2600 ") + LauncherI18n.Tr("Auto");
        }

        private void ApplyTheme(string overrideMode = null)
        {
            if (_window == null) return;
            bool dark = ResolveDarkTheme(overrideMode);
            _isDarkTheme = dark;
            var res = _window.Resources;
            Action<string, string> setSolid = (key, hex) => res[key] = BrushFromHex(hex);

            if (dark)
            {
                setSolid("ThWinBg", "#10151D");
                setSolid("ThWinBorder", "#2A3444");
                var rootGrad = new RadialGradientBrush
                {
                    Center = new Point(0.78, 0.28),
                    GradientOrigin = new Point(0.78, 0.28),
                    RadiusX = 0.88,
                    RadiusY = 0.95
                };
                rootGrad.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#1D2636"), 0.0));
                rootGrad.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#131924"), 0.50));
                rootGrad.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#0D1119"), 1.0));
                rootGrad.Freeze();
                res["ThRootBg"] = rootGrad;

                setSolid("ThBottomBg", "#0B0F17");
                setSolid("ThBottomBorder", "#222C3B");
                setSolid("ThText", "#EFEAE0");
                setSolid("ThTitle", "#FAF6EE");
                setSolid("ThSub", "#9BA7B8");
                setSolid("ThMuted", "#8491A3");
                setSolid("ThMutedStrong", "#A4B0C0");
                setSolid("ThSep", "#3D495C");
                setSolid("ThAccentGold", "#CFA963");
                setSolid("ThAccentCrimson", "#C93D3F");
                setSolid("ThLinkBlue", "#7CC2F4");
                setSolid("ThLinkGold", "#CFA963");
                setSolid("ThChromeFg", "#9AA6B7");
                setSolid("ThChromeHov", "#242F40");
                setSolid("ThChromePress", "#2E3B50");

                var playBg = new LinearGradientBrush(
                    (Color)ColorConverter.ConvertFromString("#FBF8F1"),
                    (Color)ColorConverter.ConvertFromString("#EAE2D3"), 90.0);
                playBg.Freeze();
                var playHov = new LinearGradientBrush(
                    (Color)ColorConverter.ConvertFromString("#FFFFFF"),
                    (Color)ColorConverter.ConvertFromString("#F3ECE0"), 90.0);
                playHov.Freeze();
                res["ThPlayBg"] = playBg;
                res["ThPlayBgHov"] = playHov;
                setSolid("ThPlayBgPress", "#DDD4C2");
                setSolid("ThPlayBorder", "#FFFDF9");
                setSolid("ThPlayFg", "#121822");
                setSolid("ThPlayTri", "#B83234");

                setSolid("ThSecBg", "#1B2330");
                setSolid("ThSecBgHov", "#232D3D");
                setSolid("ThSecBgPress", "#151C27");
                setSolid("ThSecBorder", "#313D50");
                setSolid("ThSecBorderHov", "#4D5D78");
                setSolid("ThSecFg", "#EFEAE0");

                setSolid("ThModalPrimBg", "#FAF6EE");
                setSolid("ThModalPrimBgHov", "#FFFFFF");
                setSolid("ThModalPrimBgPress", "#E6DEC9");
                setSolid("ThModalPrimBorder", "#FFFDF9");
                setSolid("ThModalPrimFg", "#121822");

                setSolid("ThModalActBg", "#1B2330");
                setSolid("ThModalActBgHov", "#242F40");
                setSolid("ThModalActBgPress", "#141A24");

                setSolid("ThPresetBarBg", "#161D29");
                setSolid("ThPresetBarBorder", "#293446");
                setSolid("ThPresetBg", "#1C2432");
                setSolid("ThPresetBgHov", "#263143");
                setSolid("ThPresetBorder", "#2C374A");
                setSolid("ThPresetBorderHov", "#8E7342");
                setSolid("ThPresetFg", "#B4BFCE");
                setSolid("ThPresetFgHov", "#FAF6EE");

                setSolid("ThAstroRing", "#5A4D36");
                setSolid("ThAstroDash", "#4B4232");
                setSolid("ThAstroDiamond", "#4A515E");
                setSolid("ThAstroLine", "#2E3542");
                setSolid("ThAstroCenter", "#FAF6EE");
                setSolid("ThJpFg", "#A68C58");

                setSolid("ThBackdrop", "#9906090E");
                setSolid("ThModalBg", "#141A24");
                setSolid("ThModalBorder", "#2E394B");
                setSolid("ThRailBg", "#10151E");
                setSolid("ThRailBorder", "#252F3E");
                setSolid("ThCardBg", "#1A222E");
                setSolid("ThCardBorder", "#2A3546");
                setSolid("ThHairline", "#232C3B");
                setSolid("ThLogBg", "#0F141D");
                setSolid("ThInputBg", "#1B2330");
                setSolid("ThInputBgHov", "#232D3E");
                setSolid("ThInputBorder", "#323F52");
                setSolid("ThInputArrow", "#A4B0C0");
                setSolid("ThPopupBg", "#18202C");
                setSolid("ThPopupBorder", "#364459");
                setSolid("ThPopupHov", "#242F40");
                setSolid("ThPopupSelBg", "#FAF6EE");
                setSolid("ThPopupSelFg", "#121822");
                setSolid("ThToggleOffBg", "#2C3646");
                setSolid("ThToggleOffBgHov", "#364357");
                setSolid("ThToggleOffBorder", "#3F4C63");
                setSolid("ThToggleOnBg", "#CFA963");
                setSolid("ThToggleOnBgHov", "#DFBA76");
                setSolid("ThToggleOnBorder", "#E2BE78");
                setSolid("ThToggleOffKnob", "#D5DCE6");
                setSolid("ThToggleOnKnob", "#121822");
                setSolid("ThRegionHovBg", "#222C3C");
                setSolid("ThRegionHovBorder", "#5A4D36");
                setSolid("ThScrollTrack", "#111721");
                setSolid("ThScrollThumb", "#303D52");
                setSolid("ThScrollThumbHov", "#495B77");
            }
            else
            {
                setSolid("ThWinBg", "#F6F1E7");
                setSolid("ThWinBorder", "#D4C9B8");
                var rootGrad = new RadialGradientBrush
                {
                    Center = new Point(0.80, 0.28),
                    GradientOrigin = new Point(0.80, 0.28),
                    RadiusX = 0.88,
                    RadiusY = 0.95
                };
                rootGrad.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#FCF9F2"), 0.0));
                rootGrad.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#F6F1E6"), 0.52));
                rootGrad.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#ECE4D5"), 1.0));
                rootGrad.Freeze();
                res["ThRootBg"] = rootGrad;

                setSolid("ThBottomBg", "#EDE6D8");
                setSolid("ThBottomBorder", "#D8CEBC");
                setSolid("ThText", "#182230");
                setSolid("ThTitle", "#131B26");
                setSolid("ThSub", "#4C5868");
                setSolid("ThMuted", "#6B6357");
                setSolid("ThMutedStrong", "#5A5247");
                setSolid("ThSep", "#B8AC99");
                setSolid("ThAccentGold", "#8C6930");
                setSolid("ThAccentCrimson", "#A62E30");
                setSolid("ThLinkBlue", "#245B8A");
                setSolid("ThLinkGold", "#8A652A");
                setSolid("ThChromeFg", "#48505C");
                setSolid("ThChromeHov", "#E2DAC9");
                setSolid("ThChromePress", "#D4C9B6");

                var playBg = new LinearGradientBrush(
                    (Color)ColorConverter.ConvertFromString("#1F2530"),
                    (Color)ColorConverter.ConvertFromString("#11151D"), 90.0);
                playBg.Freeze();
                var playHov = new LinearGradientBrush(
                    (Color)ColorConverter.ConvertFromString("#2A3242"),
                    (Color)ColorConverter.ConvertFromString("#181E29"), 90.0);
                playHov.Freeze();
                res["ThPlayBg"] = playBg;
                res["ThPlayBgHov"] = playHov;
                setSolid("ThPlayBgPress", "#0C1017");
                setSolid("ThPlayBorder", "#0B0E14");
                setSolid("ThPlayFg", "#FAF7F0");
                setSolid("ThPlayTri", "#D4494B");

                setSolid("ThSecBg", "#FAF6EE");
                setSolid("ThSecBgHov", "#FFFFFF");
                setSolid("ThSecBgPress", "#ECE4D5");
                setSolid("ThSecBorder", "#CFC4B0");
                setSolid("ThSecBorderHov", "#9E927E");
                setSolid("ThSecFg", "#1C2C40");

                setSolid("ThModalPrimBg", "#1D2F45");
                setSolid("ThModalPrimBgHov", "#28405E");
                setSolid("ThModalPrimBgPress", "#142233");
                setSolid("ThModalPrimBorder", "#152436");
                setSolid("ThModalPrimFg", "#FAF7F0");

                setSolid("ThModalActBg", "#F4EFE4");
                setSolid("ThModalActBgHov", "#FFFFFF");
                setSolid("ThModalActBgPress", "#E7DEC9");

                setSolid("ThPresetBarBg", "#EFE8DB");
                setSolid("ThPresetBarBorder", "#D6CBB7");
                setSolid("ThPresetBg", "#E7DFCF");
                setSolid("ThPresetBgHov", "#FAF7F0");
                setSolid("ThPresetBorder", "#D6CBB8");
                setSolid("ThPresetBorderHov", "#B89960");
                setSolid("ThPresetFg", "#5C5449");
                setSolid("ThPresetFgHov", "#141C27");

                setSolid("ThAstroRing", "#CFC3AC");
                setSolid("ThAstroDash", "#C7B89C");
                setSolid("ThAstroDiamond", "#BFB096");
                setSolid("ThAstroLine", "#D6CAB5");
                setSolid("ThAstroCenter", "#1B2330");
                setSolid("ThJpFg", "#9B8C74");

                setSolid("ThBackdrop", "#66141D29");
                setSolid("ThModalBg", "#FAF6EE");
                setSolid("ThModalBorder", "#C8B9A2");
                setSolid("ThRailBg", "#F2ECE0");
                setSolid("ThRailBorder", "#DFD5C4");
                setSolid("ThCardBg", "#F3EDE1");
                setSolid("ThCardBorder", "#DDD2BF");
                setSolid("ThHairline", "#E4DCCE");
                setSolid("ThLogBg", "#F2ECE0");
                setSolid("ThInputBg", "#FAF6EE");
                setSolid("ThInputBgHov", "#FFFFFF");
                setSolid("ThInputBorder", "#CFC4B0");
                setSolid("ThInputArrow", "#556070");
                setSolid("ThPopupBg", "#FAF6EE");
                setSolid("ThPopupBorder", "#BEB19B");
                setSolid("ThPopupHov", "#EAE2D3");
                setSolid("ThPopupSelBg", "#1D2F45");
                setSolid("ThPopupSelFg", "#FAF7F0");
                setSolid("ThToggleOffBg", "#CFC5B4");
                setSolid("ThToggleOffBgHov", "#C2B7A4");
                setSolid("ThToggleOffBorder", "#B8AC99");
                setSolid("ThToggleOnBg", "#182332");
                setSolid("ThToggleOnBgHov", "#24354B");
                setSolid("ThToggleOnBorder", "#101824");
                setSolid("ThToggleOffKnob", "#FAF7F0");
                setSolid("ThToggleOnKnob", "#FAF7F0");
                setSolid("ThRegionHovBg", "#EAE2D2");
                setSolid("ThRegionHovBorder", "#C8B99D");
                setSolid("ThScrollTrack", "#EFE8DB");
                setSolid("ThScrollThumb", "#C6B9A3");
                setSolid("ThScrollThumbHov", "#A79982");
            }

            ApplyDwmWindowChrome(dark);
            UpdateThemeButtonText(overrideMode);
            SelectSettingsTab(_currentSettingsTab);
            UpdateHomePresetHighlights();
            foreach (var kv in _optionToggleLabels)
            {
                bool on = _optionControls.ContainsKey(kv.Key) && _optionControls[kv.Key].SelectedIndex == 1;
                kv.Value.Foreground = BrushFromHex(dark ? (on ? "#F5DFB0" : "#8491A3") : (on ? "#182230" : "#7B7265"));
            }
            if (_ctrlMenuMouseState != null && _ctrlMenuMouseToggle != null)
            {
                bool on = _ctrlMenuMouseToggle.IsChecked == true;
                _ctrlMenuMouseState.Foreground = BrushFromHex(dark ? (on ? "#F5DFB0" : "#8491A3") : (on ? "#182230" : "#7B7265"));
            }
            if (_ctrlAutoHideState != null && _ctrlAutoHideToggle != null)
            {
                bool on = _ctrlAutoHideToggle.IsChecked == true;
                _ctrlAutoHideState.Foreground = BrushFromHex(dark ? (on ? "#F5DFB0" : "#8491A3") : (on ? "#182230" : "#7B7265"));
            }
            UpdateHidePlayingStateLabel();
            RefreshControlsUi();
            UpdateReadyStatus();
        }

        private void UpdateHidePlayingStateLabel()
        {
            if (_hidePlayingState == null || _hidePlaying == null) return;
            bool on = _hidePlaying.IsChecked == true;
            _hidePlayingState.Text = LauncherI18n.Tr(on ? "On" : "Off");
            _hidePlayingState.Foreground = BrushFromHex(_isDarkTheme
                ? (on ? "#F5DFB0" : "#8491A3")
                : (on ? "#182230" : "#7B7265"));
        }

        private void ApplyShellIcon()
        {
            ApplyDwmWindowChrome(_isDarkTheme);
            string icoPath = System.IO.Path.Combine(_assetsDir, "project-sword.ico");
            if (!File.Exists(icoPath)) return;
            if (_shellSmallIcon == IntPtr.Zero) _shellSmallIcon = NativeMethods.LoadImage(IntPtr.Zero, icoPath, 1, 16, 16, 0x10);
            if (_shellLargeIcon == IntPtr.Zero) _shellLargeIcon = NativeMethods.LoadImage(IntPtr.Zero, icoPath, 1, 32, 32, 0x10);
            IntPtr hwnd = new WindowInteropHelper(_window).Handle;
            if (_shellSmallIcon != IntPtr.Zero) NativeMethods.SendMessage(hwnd, 0x80, IntPtr.Zero, _shellSmallIcon);
            if (_shellLargeIcon != IntPtr.Zero) NativeMethods.SendMessage(hwnd, 0x80, new IntPtr(1), _shellLargeIcon);
        }

        private void ShowError(string message)
        {
            MessageBox.Show(_window, message, "Project Geo-Fortress", MessageBoxButton.OK, MessageBoxImage.Error);
        }

        private void ApplyLocalization()
        {
            if (_playBtnText != null) _playBtnText.Text = LauncherI18n.Tr((_portable && !IsGameInstalled()) ? "Install Disc" : "Play");
            if (_settingsBtn != null) _settingsBtn.Content = LauncherI18n.Tr("Settings");
            if (_dataSavesBtn != null) _dataSavesBtn.Content = LauncherI18n.Tr("Data & Saves");
            if (_systemCheckLinkText != null) _systemCheckLinkText.Text = LauncherI18n.Tr("System Check");
            if (_homePresetLabel != null) _homePresetLabel.Text = LauncherI18n.Tr("PROFILE");
            if (_homePresetPs2 != null)
            {
                _homePresetPs2.Content = LauncherI18n.Tr("PS2 Authentic");
                _homePresetPs2.ToolTip = LauncherI18n.Tr("4:3 · 1x (480p) · 30 FPS · Original PS2 look");
            }
            if (_homePresetHd != null)
            {
                _homePresetHd.Content = LauncherI18n.Tr("HD Classic");
                _homePresetHd.ToolTip = LauncherI18n.Tr("16:9 · 4x (1440p) · 60 FPS · SMAA · 16x AF · 3x Draw Distance");
            }
            if (_homePresetHandheld != null)
            {
                _homePresetHandheld.Content = LauncherI18n.Tr("Handheld");
                _homePresetHandheld.ToolTip = LauncherI18n.Tr("16:10 · 2x (720p) · 60 FPS · 8x AF · Top Bar stats");
            }
            if (_homePresetGeoRt != null)
            {
                _homePresetGeoRt.Content = "Geo RT";
                _homePresetGeoRt.ToolTip = LauncherI18n.Tr("16:9 · 4x · 60 FPS · Geo RT High + Upscaler (requires RT GPU)");
            }
            if (_homePresetUndoBtn != null) _homePresetUndoBtn.Content = LauncherI18n.Tr("Undo");
            if (_checkUpdatesLink != null)
            {
                if (_underRecompLauncher)
                {
                    _checkUpdatesLink.Inlines.Clear();
                    _checkUpdatesLink.Inlines.Add(LauncherI18n.Tr("Managed by RecompLauncher"));
                }
                else if (!_checkingUpdates)
                {
                    _checkUpdatesLink.Inlines.Clear();
                    _checkUpdatesLink.Inlines.Add(LauncherI18n.Tr("Updates"));
                }
            }
            if (_latestRelease != null && _updateBanner != null && _updateBanner.Visibility == Visibility.Visible)
            {
                _updateBanner.ApplyTemplate();
                var tb = _updateBanner.Template.FindName("UpdateBannerText", _updateBanner) as TextBlock;
                if (tb != null) tb.Text = string.Format(LauncherI18n.Tr("Update available: {0}  ·  Click to download"), _latestRelease.Tag);
            }
            if (_homeGpuText != null && string.IsNullOrEmpty(_detectedPrimaryGpu))
                _homeGpuText.Text = LauncherI18n.Tr("Checking GPU...");
            UpdateThemeButtonText();

            // Settings rail & buttons
            if (_settingsRailTitle != null) _settingsRailTitle.Text = LauncherI18n.Tr("Settings").ToUpperInvariant();
            if (_presetsRailTitle != null) _presetsRailTitle.Text = LauncherI18n.Tr("QUICK PRESETS");
            if (_tabDisplay != null) _tabDisplay.Content = LauncherI18n.Tr("Display");
            if (_tabGraphics != null) _tabGraphics.Content = LauncherI18n.Tr("Graphics");
            if (_tabRtUpscaling != null) _tabRtUpscaling.Content = LauncherI18n.Tr("RT & Upscaling");
            if (_tabAudioQol != null) _tabAudioQol.Content = LauncherI18n.Tr("Audio & QoL");
            if (_tabControls != null) _tabControls.Content = LauncherI18n.Tr("Controls");
            if (_tabData != null) _tabData.Content = LauncherI18n.Tr("Data & Saves");
            if (_presetPs2 != null) _presetPs2.Content = LauncherI18n.Tr("PS2 Authentic");
            if (_presetHd != null) _presetHd.Content = LauncherI18n.Tr("HD Classic");
            if (_presetHandheld != null) _presetHandheld.Content = LauncherI18n.Tr("Handheld");
            if (_resetDefaults != null) _resetDefaults.Content = LauncherI18n.Tr("Reset to Defaults");
            if (_cancelSettings != null) _cancelSettings.Content = LauncherI18n.Tr("Cancel");
            UpdateSaveButtonDirtyState();
            if (_hidePlayingLabel != null) _hidePlayingLabel.Text = LauncherI18n.Tr("Hide launcher window while playing");

            // Data & Saves
            if (_dataInstallHeader != null) _dataInstallHeader.Text = LauncherI18n.Tr("GAME INSTALLATION");
            if (_dataInstallDesc != null) _dataInstallDesc.Text = LauncherI18n.Tr("Install or switch between Shining Force EXA USA (NTSC-U / Undub) and Japan (NTSC-J). Both regions can be installed side by side without affecting saves.");
            if (_regionSelectLabel != null) _regionSelectLabel.Text = LauncherI18n.Tr("Active game region");
            if (_dataSavesHeader != null) _dataSavesHeader.Text = LauncherI18n.Tr("SAVES, MEDIA & CACHE");
            if (_dataSavesDesc != null) _dataSavesDesc.Text = LauncherI18n.Tr("Import existing PS2 / PCSX2 saves (with automatic backup), access local folders, clear Vulkan shader cache, or run diagnostics.");
            if (_upscalerLibsTitle != null) _upscalerLibsTitle.Text = LauncherI18n.Tr("Upscaler & Ray Reconstruction Libraries (Official AMD / NVIDIA Releases)");
            if (_downloadFsrBtn != null) _downloadFsrBtn.Content = LauncherI18n.Tr("Download AMD FSR 3.1/4");
            if (_downloadDlssBtn != null) _downloadDlssBtn.Content = LauncherI18n.Tr("Download NVIDIA DLSS 4/4.5 + RR + FG");
            if (_openUpscalersFolderBtn != null) _openUpscalersFolderBtn.Content = LauncherI18n.Tr("Open Folder");
            if (_removeUpscalersBtn != null) _removeUpscalersBtn.Content = LauncherI18n.Tr("Remove");
            if (_cancelUpscalerDownloadBtn != null) _cancelUpscalerDownloadBtn.Content = LauncherI18n.Tr("Cancel");
            if (_customEnvHeader != null) _customEnvHeader.Text = LauncherI18n.Tr("CUSTOM ENVIRONMENT VARIABLES (KEY=VALUE, ONE PER LINE)");
            if (_installGame != null) _installGame.Content = LauncherI18n.Tr("Install Image (.iso/.chd/.bin/.cue)");
            if (_installFolder != null) _installFolder.Content = LauncherI18n.Tr("Install Folder");
            if (_importSaves != null) _importSaves.Content = LauncherI18n.Tr("Import PS2 / PCSX2 Saves");
            if (_backupSavesBtn != null) _backupSavesBtn.Content = LauncherI18n.Tr("Backup Saves (.zip)");
            if (_savesBtn != null) _savesBtn.Content = LauncherI18n.Tr("Open Save Folder");
            if (_openConfigBtn != null) _openConfigBtn.Content = LauncherI18n.Tr("Open Config Folder");
            if (_screenshotsBtn != null) _screenshotsBtn.Content = LauncherI18n.Tr("Open Screenshots Folder");
            if (_clearCacheBtn != null) _clearCacheBtn.Content = LauncherI18n.Tr("Clear Shader Cache");
            if (_logsBtn != null) _logsBtn.Content = LauncherI18n.Tr("Open Logs Folder");
            if (_runCompatFromDataBtn != null) _runCompatFromDataBtn.Content = LauncherI18n.Tr("Run System Check");
            if (_advancedExpander != null) _advancedExpander.Header = LauncherI18n.Tr("Advanced / Developer Environment");

            // Controls filter, jump pills, mode switch & capture buttons
            if (_controlsModeKbmBtn != null) _controlsModeKbmBtn.Content = LauncherI18n.Tr("Keyboard & Mouse");
            if (_controlsModeGamepadBtn != null) _controlsModeGamepadBtn.Content = LauncherI18n.Tr("Gamepad");
            if (_controlsSearchPlaceholder != null) _controlsSearchPlaceholder.Text = LauncherI18n.Tr("Filter bindings...");
            if (_jumpMovement != null) _jumpMovement.Content = LauncherI18n.Tr("Movement");
            if (_jumpCombat != null) _jumpCombat.Content = LauncherI18n.Tr("Combat");
            if (_jumpQuickSlots != null) _jumpQuickSlots.Content = LauncherI18n.Tr("Quick Slots");
            if (_jumpMenu != null) _jumpMenu.Content = LauncherI18n.Tr("Menu");
            if (_jumpHotkeys != null) _jumpHotkeys.Content = LauncherI18n.Tr("Hotkeys");
            if (_captureClearBtn != null) _captureClearBtn.Content = LauncherI18n.Tr("Clear");
            if (_captureCancelBtn != null) _captureCancelBtn.Content = LauncherI18n.Tr("Cancel");

            // Install & Import & Busy & Crash & Drop modals
            if (_installKicker != null) _installKicker.Text = LauncherI18n.Tr("GAME DATA REQUIRED");
            if (_installTitle != null) _installTitle.Text = LauncherI18n.Tr("Install Shining Force EXA");
            if (_installDesc != null) _installDesc.Text = LauncherI18n.Tr("Select a disc backup image or a folder with extracted disc files. Your original files are never modified.");
            if (_installSupportedRun != null) _installSupportedRun.Text = LauncherI18n.Tr("Supported: ");
            if (_pickDiscImage != null) _pickDiscImage.Content = LauncherI18n.Tr("Select Disc Image (.iso, .chd, .bin, .cue)");
            if (_pickDiscFolder != null) _pickDiscFolder.Content = LauncherI18n.Tr("Select Extracted Game Folder");
            if (_cancelInstallSource != null) _cancelInstallSource.Content = LauncherI18n.Tr("Cancel");
            if (_importKicker != null) _importKicker.Text = LauncherI18n.Tr("SAVE DATA IMPORT");
            if (_importTitle != null) _importTitle.Text = LauncherI18n.Tr("Import PS2 / PCSX2 Saves");
            if (_importDesc != null) _importDesc.Text = LauncherI18n.Tr("Import Shining Force EXA (SLUS-21567 / SLPM-66646) saves from a memory card image (.ps2, .mcd), a save archive (.psu), or a folder memory card. Existing saves are backed up automatically.");
            if (_importTargetLabel != null) _importTargetLabel.Text = LauncherI18n.Tr("Target memory card");
            if (_importTargetCombo != null && _importTargetCombo.Items.Count >= 2)
            {
                var mc0Item = _importTargetCombo.Items[0] as ComboBoxItem;
                var mc1Item = _importTargetCombo.Items[1] as ComboBoxItem;
                if (mc0Item != null) mc0Item.Content = LauncherI18n.Tr("Memory Card 1 (mc0)");
                if (mc1Item != null) mc1Item.Content = LauncherI18n.Tr("Memory Card 2 (mc1)");
            }
            if (_pickSaveFile != null) _pickSaveFile.Content = LauncherI18n.Tr("Select Memory Card / Save File (.ps2, .psu, .mcd)");
            if (_pickSaveFolder != null) _pickSaveFolder.Content = LauncherI18n.Tr("Select PCSX2 / PS2 Save Folder");
            if (_cancelImportSave != null) _cancelImportSave.Content = LauncherI18n.Tr("Cancel");
            if (_cancelInstallBtn != null) _cancelInstallBtn.Content = LauncherI18n.Tr("Cancel");
            if (!_busy && _sessionText != null) _sessionText.Text = LauncherI18n.Tr("Starting game...");
            if (!_busy && _progressHint != null) _progressHint.Text = LauncherI18n.Tr("Close the game window to return to the launcher.");
            if (_crashKicker != null) _crashKicker.Text = LauncherI18n.Tr("SESSION ENDED UNEXPECTEDLY");
            if (_crashTitle != null) _crashTitle.Text = LauncherI18n.Tr("The game exited unexpectedly");
            if (_crashOpenLogsBtn != null) _crashOpenLogsBtn.Content = LauncherI18n.Tr("Open Logs Folder");
            if (_crashCloseBtn != null) _crashCloseBtn.Content = LauncherI18n.Tr("Close");
            if (_dropOverlayTitle != null) _dropOverlayTitle.Text = LauncherI18n.Tr("Drop to Install or Import");
            if (_dropOverlayText != null) _dropOverlayText.Text = LauncherI18n.Tr("Drop disc image / folder to install, or .ps2/.psu save to import");

            // System Check
            if (_compatKicker != null) _compatKicker.Text = LauncherI18n.Tr("PRE-LAUNCH DIAGNOSTICS");
            if (_compatTitle != null) _compatTitle.Text = LauncherI18n.Tr("System Compatibility Check");
            if (_cardSysTitle != null) _cardSysTitle.Text = LauncherI18n.Tr("SYSTEM & CPU");
            if (_cardGpuTitle != null) _cardGpuTitle.Text = LauncherI18n.Tr("ACTIVE VULKAN GPU");
            if (_cardRenTitle != null) _cardRenTitle.Text = LauncherI18n.Tr("RENDERERS");
            if (_cardRtTitle != null) _cardRtTitle.Text = LauncherI18n.Tr("GEO RT, UPSCALING & FG");
            if (_copyCompatReport != null) _copyCompatReport.Content = LauncherI18n.Tr("Copy Full Report");
            if (_compatOpenLogsBtn != null) _compatOpenLogsBtn.Content = LauncherI18n.Tr("Open Logs Folder");
            if (_rerunCompatBtn != null) _rerunCompatBtn.Content = LauncherI18n.Tr("Re-run Check");
            if (_closeCompat != null) _closeCompat.Content = LauncherI18n.Tr("Close");

            foreach (var pair in _i18nBlocks)
                pair.Item1.Text = LauncherI18n.Tr(pair.Item2);
            foreach (var pair in _i18nToolTips)
                pair.Item1.ToolTip = LauncherI18n.Tr(pair.Item2);
            foreach (var kv in _optionLabelBlocks)
                kv.Value.Text = LauncherI18n.Tr(kv.Key);

            // Refresh translated ComboBox item labels without triggering selection churn
            if (_homeLangCombo != null && _homeLangCombo.Items.Count > 0)
            {
                var firstItem = _homeLangCombo.Items[0] as ComboBoxItem;
                if (firstItem != null) firstItem.Content = LauncherI18n.Tr("Auto (System)");
            }
            if (_gpuCombo != null && _gpuCombo.Items.Count > 0)
            {
                var firstGpu = _gpuCombo.Items[0] as ComboBoxItem;
                if (firstGpu != null) firstGpu.Content = LauncherI18n.Tr("Auto (Recommended)");
                for (int gi = 1; gi < _gpuCombo.Items.Count && gi < _gpuValues.Count; gi++)
                {
                    var item = _gpuCombo.Items[gi] as ComboBoxItem;
                    if (item != null && string.Equals(Convert.ToString(item.Tag), "missing_gpu", StringComparison.Ordinal))
                        item.Content = _gpuValues[gi] + (_gpuProbeDone ? (" (" + LauncherI18n.Tr("not detected") + ")") : "");
                }
            }
            foreach (var spec in OptionSpecs)
            {
                if (!_optionControls.ContainsKey(spec.Key)) continue;
                var cb = _optionControls[spec.Key];
                for (int i = 0; i < spec.Shown.Length && i < cb.Items.Count; i++)
                {
                    var ci = cb.Items[i] as ComboBoxItem;
                    if (ci != null) ci.Content = LauncherI18n.Tr(spec.Shown[i]);
                }
                if (_optionToggleLabels.ContainsKey(spec.Key))
                {
                    int curIdx = cb.SelectedIndex >= 0 && cb.SelectedIndex < spec.Shown.Length ? cb.SelectedIndex : 0;
                    if (spec.Key == "PS2X_DYNAMIC_FPS" && _optionControls.ContainsKey("PS2X_GS_BACKEND") &&
                        _optionControls["PS2X_GS_BACKEND"].SelectedIndex == 0 &&
                        _optionControls.ContainsKey("PS2X_UNIFIED_FPS") && _optionControls["PS2X_UNIFIED_FPS"].SelectedIndex >= 2 &&
                        (!_optionControls.ContainsKey("PS2X_FRAME_GEN") || _optionControls["PS2X_FRAME_GEN"].SelectedIndex == 0))
                        _optionToggleLabels[spec.Key].Text = LauncherI18n.Tr("Auto (>60)");
                    else
                        _optionToggleLabels[spec.Key].Text = LauncherI18n.Tr(spec.Shown[curIdx]);
                }
            }

            if (_ctrlPresetCombo != null)
            {
                for (int i = 0; i < ControlsConfig.PresetLabels.Length && i < _ctrlPresetCombo.Items.Count; i++)
                {
                    var ci = _ctrlPresetCombo.Items[i] as ComboBoxItem;
                    if (ci != null) ci.Content = LauncherI18n.Tr(ControlsConfig.PresetLabels[i]);
                }
            }
            if (_ctrlMouseAimCombo != null)
            {
                for (int i = 0; i < ControlsConfig.MouseAimLabels.Length && i < _ctrlMouseAimCombo.Items.Count; i++)
                {
                    var ci = _ctrlMouseAimCombo.Items[i] as ComboBoxItem;
                    if (ci != null) ci.Content = LauncherI18n.Tr(ControlsConfig.MouseAimLabels[i]);
                }
            }
            if (_ctrlWalkModeCombo != null)
            {
                for (int i = 0; i < ControlsConfig.WalkModeLabels.Length && i < _ctrlWalkModeCombo.Items.Count; i++)
                {
                    var ci = _ctrlWalkModeCombo.Items[i] as ComboBoxItem;
                    if (ci != null) ci.Content = LauncherI18n.Tr(ControlsConfig.WalkModeLabels[i]);
                }
            }
            if (_ctrlResetPresetBtn != null) _ctrlResetPresetBtn.Content = LauncherI18n.Tr("Reset to preset");
            if (_ctrlGpResetBtn != null) _ctrlGpResetBtn.Content = LauncherI18n.Tr("Reset gamepad");
            if (_ctrlGpTriggerCombo != null && _ctrlGpTriggerCombo.Items.Count > 3)
            {
                var defItem = _ctrlGpTriggerCombo.Items[3] as ComboBoxItem;
                if (defItem != null) defItem.Content = LauncherI18n.Tr("25% (Default)");
            }
            if (_captureHint != null) _captureHint.Text = LauncherI18n.Tr("Esc \u2014 cancel   \u00B7   Backspace \u2014 clear");

            UpdateHidePlayingStateLabel();
            RefreshControlsUi();
            UpdateDynamicHotkeysUi();
            SelectSettingsTab(_currentSettingsTab);
            if (_optionControls.ContainsKey("PS2X_GS_BACKEND")) UpdateOptionAvailability();
            if (_settingsPanel != null && _settingsPanel.Visibility == Visibility.Visible)
                SyncRegionCombo(true);
            if (_upscalerStatusText != null && !_upscalerDownloading)
                UpdateUpscalerStatus();
            UpdateReadyStatus();
        }

        private void UpdateReadyStatus()
        {
            if (_busy) return;
            string msg;
            bool ready = CheckReadiness(out msg);
            if (ready)
            {
                _statusDot.Fill = BrushFromHex("#2E7D4F");
                _statusText.Text = msg;
            }
            else if (_portable && !IsGameInstalled())
            {
                _statusDot.Fill = BrushFromHex("#B57B28");
                _statusText.Text = LauncherI18n.Tr("Select your disc backup to install");
            }
            else
            {
                _statusDot.Fill = BrushFromHex("#B53835");
                _statusText.Text = msg;
            }

            bool hasUs = IsRegionInstalled(false);
            bool hasJp = IsRegionInstalled(true);
            bool hasAnyDisc = hasUs || hasJp;
            bool isJp = ResolveActiveIsJp();
            bool canToggleRegion = hasUs && hasJp;
            if (_playBtnText != null)
                _playBtnText.Text = LauncherI18n.Tr((_portable && !hasAnyDisc) ? "Install Disc" : "Play");
            if (_regionTag != null)
            {
                if (_portable && !hasAnyDisc)
                {
                    _regionTag.Text = LauncherI18n.Tr("NO DISC");
                    _regionTag.Foreground = BrushFromHex(_isDarkTheme ? "#8491A3" : "#7B7265");
                }
                else
                {
                    _regionTag.Text = canToggleRegion
                        ? (isJp ? "NTSC-J  \u21C4" : "NTSC-U  \u21C4")
                        : (isJp ? "NTSC-J" : "NTSC-U");
                    _regionTag.Foreground = BrushFromHex(_isDarkTheme
                        ? (canToggleRegion ? "#CFA963" : "#9BA7B8")
                        : (canToggleRegion ? "#8C6930" : "#5E5549"));
                }
            }
            if (_regionSwitchBtn != null)
            {
                _regionSwitchBtn.IsEnabled = canToggleRegion;
                _regionSwitchBtn.Cursor = canToggleRegion ? Cursors.Hand : Cursors.Arrow;
                ToolTipService.SetShowOnDisabled(_regionSwitchBtn, true);
                if (canToggleRegion)
                    _regionSwitchBtn.ToolTip = LauncherI18n.Tr("Click to switch between NTSC-U (USA) and NTSC-J (Japan)");
                else if (hasUs)
                    _regionSwitchBtn.ToolTip = LauncherI18n.Tr("NTSC-U installed. Install a Japan disc in Data & Saves to switch regions.");
                else if (hasJp)
                    _regionSwitchBtn.ToolTip = LauncherI18n.Tr("NTSC-J installed. Install a USA disc in Data & Saves to switch regions.");
                else
                    _regionSwitchBtn.ToolTip = LauncherI18n.Tr("No game disc installed yet");
            }
            if (_settingsPanel == null || _settingsPanel.Visibility != Visibility.Visible)
                SyncRegionCombo();

            string renderer = _settings["PS2X_GS_BACKEND"] == "parallel" ? "paraLLEl-GS" : "Geo";
            string scaleStr = _settings["PS2X_GS_BACKEND"] == "parallel" ? "1x" : (_settings["PS2X_GSN_SCALE"] + "x");
            string ufps = _settings["PS2X_UNIFIED_FPS"];
            string fps = ufps == "auto" ? LauncherI18n.Tr("Match Hz") : (ufps + " FPS");
            string aspect = _settings["PS2X_ASPECT"];
            string rtTag = "";
            if (_settings["PS2X_GS_BACKEND"] != "parallel" && _settings["PS2X_PT_MODE"] != "0")
            {
                bool rtNorm = _settings.ContainsKey("PS2X_RT_QUALITY") &&
                              string.Equals(_settings["PS2X_RT_QUALITY"], "normal", StringComparison.OrdinalIgnoreCase);
                rtTag = "  ·  " + LauncherI18n.Tr(rtNorm ? "RT Normal" : "RT High");
            }
            _configSummary.Text = string.Format("{0} {1}{2}  ·  {3}  ·  {4}", renderer, scaleStr, rtTag, fps, aspect);
            _play.IsEnabled = ready || (_portable && !IsGameInstalled());
            UpdateHomePresetHighlights();
        }

        private string DetectActivePreset()
        {
            bool isEngine = string.Equals(_settings["PS2X_GS_BACKEND"], "engine", StringComparison.OrdinalIgnoreCase);
            string aspect = _settings["PS2X_ASPECT"];
            string scale = _settings["PS2X_GSN_SCALE"];
            string msaa = _settings["PS2X_GSN_MSAA"];
            string postAa = _settings["PS2X_POST_AA"];
            string aniso = _settings["PS2X_GSN_ANISO"];
            string outlines = _settings["PS2X_OUTLINES"];
            string drawDist = _settings["PS2X_DRAW_DISTANCE"];
            string rt = _settings["PS2X_PT_MODE"];
            string rtQual = _settings.ContainsKey("PS2X_RT_QUALITY") ? _settings["PS2X_RT_QUALITY"] : "high";
            string up = _settings["PS2X_UPSCALER"];
            string fg = _settings.ContainsKey("PS2X_FRAME_GEN") ? _settings["PS2X_FRAME_GEN"] : "off";
            bool fgOff = string.Equals(fg, "off", StringComparison.OrdinalIgnoreCase);
            string fps = _settings["PS2X_UNIFIED_FPS"];
            if (!isEngine)
                return (aspect == "4:3" && postAa == "off" && outlines == "1" && drawDist == "1" && fps == "30") ? "ps2" : "";
            if (aspect == "4:3" && scale == "1" && msaa == "1" && postAa == "off" && aniso == "1" && outlines == "1" && drawDist == "1" && rt == "0" && up == "off" && fgOff && fps == "30")
                return "ps2";
            if (aspect == "16:9" && scale == "4" && msaa == "1" && postAa == "smaa" && aniso == "16" && outlines == "thin" && drawDist == "3" && rt == "0" && up == "off" && fgOff && fps == "60")
                return "hd";
            if (aspect == "16:10" && scale == "2" && msaa == "1" && postAa == "off" && aniso == "8" && outlines == "thin" && drawDist == "1.5" && rt == "0" && up == "off" && fgOff && fps == "60")
                return "handheld";
            if (aspect == "16:9" && scale == "4" && msaa == "1" && postAa == "off" && aniso == "16" && outlines == "thin" && drawDist == "3" && rt == "2" && string.Equals(rtQual, "high", StringComparison.OrdinalIgnoreCase) && fgOff && fps == "60")
                return "geort";
            return "";
        }

        private void UpdateHomePresetHighlights()
        {
            string active = DetectActivePreset();
            var pairs = new[]
            {
                Tuple.Create(_homePresetPs2, "ps2"),
                Tuple.Create(_homePresetHd, "hd"),
                Tuple.Create(_homePresetHandheld, "handheld"),
                Tuple.Create(_homePresetGeoRt, "geort"),
            };
            foreach (var p in pairs)
            {
                if (p.Item1 == null) continue;
                bool on = p.Item2 == active;
                if (_isDarkTheme)
                {
                    p.Item1.Background = on ? BrushFromHex("#2E281E") : BrushFromHex("#1C2432");
                    p.Item1.BorderBrush = on ? BrushFromHex("#CFA963") : BrushFromHex("#2C374A");
                    p.Item1.Foreground = on ? BrushFromHex("#F5DFB0") : BrushFromHex("#B4BFCE");
                }
                else
                {
                    p.Item1.Background = on ? BrushFromHex("#18212E") : BrushFromHex("#E8E0D1");
                    p.Item1.BorderBrush = on ? BrushFromHex("#111722") : BrushFromHex("#D6CBB8");
                    p.Item1.Foreground = on ? BrushFromHex("#FAF7F0") : BrushFromHex("#4B453C");
                }
            }
        }

        private bool ConfirmGeoRtPresetIfNeeded()
        {
            if (_gpuCapsKnown && !_gpuHasRayTracing)
            {
                MessageBox.Show(_window,
                    LauncherI18n.Tr("Your detected GPU does not report Vulkan Ray Tracing support. Geo RT requires a Vulkan Ray Tracing GPU (NVIDIA RTX, AMD RX 6000+, or Intel Arc)."),
                    "Project Geo-Fortress", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            else
            {
                bool hasFsr = HasUpscalerFile("amd_fidelityfx_loader_vk.dll") && HasUpscalerFile("amd_fidelityfx_upscaler_vk.dll");
                bool hasDlss = HasUpscalerFile("sl.interposer.dll") && HasUpscalerFile("nvngx_dlss.dll");
                bool canUseDlss = !_gpuCapsKnown || _gpuIsNvidiaRtx;
                bool hasCompatUpscaler = hasFsr || (canUseDlss && hasDlss);
                if (!hasCompatUpscaler)
                {
                    if (MessageBox.Show(_window,
                        LauncherI18n.Tr("Geo RT works best with an upscaler (AMD FSR or NVIDIA DLSS), which is not downloaded yet. You can download it in Settings > RT & Upscaling.\r\n\r\nApply Geo RT preset anyway?"),
                        "Project Geo-Fortress", MessageBoxButton.YesNo, MessageBoxImage.Information) != MessageBoxResult.Yes)
                        return false;
                }
            }
            return true;
        }

        private string GetPresetDisplayName(string preset)
        {
            if (preset == "ps2") return LauncherI18n.Tr("PS2 Authentic");
            if (preset == "hd") return LauncherI18n.Tr("HD Classic");
            if (preset == "handheld") return LauncherI18n.Tr("Handheld");
            return "Geo RT";
        }

        private void ShowHomePresetToast(string presetName)
        {
            if (_homePresetToast == null || _homePresetToastText == null) return;
            _homePresetToastText.Text = string.Format(LauncherI18n.Tr("Applied {0}"), presetName);
            _homePresetToast.Visibility = Visibility.Visible;
            if (_homePresetToastTimer == null)
            {
                _homePresetToastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
                _homePresetToastTimer.Tick += (s, e) =>
                {
                    _homePresetToastTimer.Stop();
                    if (_homePresetToast != null) _homePresetToast.Visibility = Visibility.Collapsed;
                };
            }
            _homePresetToastTimer.Stop();
            _homePresetToastTimer.Start();
        }

        private void UndoHomePreset()
        {
            if (_homePresetUndoSnapshot == null) return;
            try
            {
                _settings.Clear();
                foreach (var kv in _homePresetUndoSnapshot) _settings[kv.Key] = kv.Value;
                _geoBackup.Clear();
                if (_homePresetUndoGeoBackup != null)
                {
                    foreach (var kv in _homePresetUndoGeoBackup) _geoBackup[kv.Key] = kv.Value;
                }
                _homePresetUndoSnapshot = null;
                _homePresetUndoGeoBackup = null;
                if (_homePresetToastTimer != null) _homePresetToastTimer.Stop();
                if (_homePresetToast != null) _homePresetToast.Visibility = Visibility.Collapsed;
                SavePreferences();
                UpdateReadyStatus();
            }
            catch (Exception ex) { ShowError(ex.Message); }
        }

        private void ApplyHomePreset(string preset)
        {
            try
            {
                if (preset == "geort" && !ConfirmGeoRtPresetIfNeeded()) return;
                SyncFromRunnerIni();
                _homePresetUndoSnapshot = new Dictionary<string, string>(_settings, StringComparer.OrdinalIgnoreCase);
                _homePresetUndoGeoBackup = new Dictionary<string, string>(_geoBackup, StringComparer.OrdinalIgnoreCase);
                _updatingAvailability = true;
                _syncingLangCombo = true;
                _syncingThemeCombo = true;
                try
                {
                    if (_pendingResetDefaults)
                    {
                        _geoBackup.Clear();
                        _pendingResetDefaults = false;
                    }
                    foreach (var spec in OptionSpecs)
                    {
                        if (!_optionControls.ContainsKey(spec.Key)) continue;
                        int idx = Array.IndexOf(spec.Values, _settings[spec.Key]);
                        _optionControls[spec.Key].SelectedIndex = idx >= 0 ? idx : 0;
                    }
                }
                finally
                {
                    _updatingAvailability = false;
                    _syncingLangCombo = false;
                    _syncingThemeCombo = false;
                }
                _lastNativeRenderer = _optionControls["PS2X_GS_BACKEND"].SelectedIndex == 0;
                ApplyPresetToControls(preset);
                foreach (var spec in OptionSpecs)
                    _settings[spec.Key] = spec.Values[_optionControls[spec.Key].SelectedIndex];
                SavePreferences();
                UpdateReadyStatus();
                ShowHomePresetToast(GetPresetDisplayName(preset));
            }
            catch (Exception ex) { ShowError(ex.Message); }
        }

        private bool _updatingAvailability = false;
        private bool _lastNativeRenderer = true;
        private void UpdateOptionAvailability()
        {
            if (_updatingAvailability) return;
            _updatingAvailability = true;
            try
            {
                bool native = _optionControls["PS2X_GS_BACKEND"].SelectedIndex == 0;
                if (!native && _lastNativeRenderer)
                {
                    foreach (string k in GeoBackupKeys)
                    {
                        if (_geoBackup.ContainsKey(k)) continue;
                        if (k == "PS2X_TARGET_FPS" && _optionControls.ContainsKey("PS2X_UNIFIED_FPS"))
                        {
                            var uspec = Array.Find(OptionSpecs, s => s.Key == "PS2X_UNIFIED_FPS");
                            int uidx = _optionControls["PS2X_UNIFIED_FPS"].SelectedIndex;
                            string f60, tf;
                            SplitUnifiedFps(uspec.Values[Math.Max(0, uidx)], out f60, out tf);
                            _geoBackup[k] = tf;
                            continue;
                        }
                        if (!_optionControls.ContainsKey(k)) continue;
                        var spec = Array.Find(OptionSpecs, s => s.Key == k);
                        int idx = _optionControls[k].SelectedIndex;
                        if (spec != null && idx >= 0 && idx < spec.Values.Length)
                            _geoBackup[k] = spec.Values[idx];
                    }
                }
                else if (native && !_lastNativeRenderer && _geoBackup.Count > 0)
                {
                    foreach (string k in GeoBackupKeys)
                    {
                        if (!_geoBackup.ContainsKey(k)) continue;
                        if (k == "PS2X_TARGET_FPS" && _optionControls.ContainsKey("PS2X_UNIFIED_FPS"))
                        {
                            var uspec = Array.Find(OptionSpecs, s => s.Key == "PS2X_UNIFIED_FPS");
                            bool is60 = _optionControls["PS2X_UNIFIED_FPS"].SelectedIndex >= 1;
                            string restored = ComputeUnifiedFps(is60 ? "1" : "0", _geoBackup[k]);
                            int uidx = Array.IndexOf(uspec.Values, restored);
                            if (uidx >= 0) _optionControls["PS2X_UNIFIED_FPS"].SelectedIndex = uidx;
                            continue;
                        }
                        if (!_optionControls.ContainsKey(k)) continue;
                        var spec = Array.Find(OptionSpecs, s => s.Key == k);
                        if (spec == null) continue;
                        int idx = Array.IndexOf(spec.Values, _geoBackup[k]);
                        if (idx >= 0) _optionControls[k].SelectedIndex = idx;
                    }
                    _geoBackup.Clear();
                }
                _lastNativeRenderer = native;

                if (!native)
                {
                    if (_optionControls.ContainsKey("PS2X_ASPECT") && _optionControls["PS2X_ASPECT"].SelectedIndex > 2)
                        _optionControls["PS2X_ASPECT"].SelectedIndex = 2;
                    if (_optionControls.ContainsKey("PS2X_PT_MODE")) _optionControls["PS2X_PT_MODE"].SelectedIndex = 0;
                    if (_optionControls.ContainsKey("PS2X_RT_QUALITY")) _optionControls["PS2X_RT_QUALITY"].SelectedIndex = 1;
                    if (_optionControls.ContainsKey("PS2X_PT_DENOISER")) _optionControls["PS2X_PT_DENOISER"].SelectedIndex = 0;
                    if (_optionControls.ContainsKey("PS2X_UPSCALER")) _optionControls["PS2X_UPSCALER"].SelectedIndex = 0;
                    if (_optionControls.ContainsKey("PS2X_FRAME_GEN")) _optionControls["PS2X_FRAME_GEN"].SelectedIndex = 0;
                    if (_optionControls.ContainsKey("PS2X_GSN_MSAA")) _optionControls["PS2X_GSN_MSAA"].SelectedIndex = 0;
                    if (_optionControls.ContainsKey("PS2X_UNIFIED_FPS") && _optionControls["PS2X_UNIFIED_FPS"].SelectedIndex > 1)
                        _optionControls["PS2X_UNIFIED_FPS"].SelectedIndex = 1;
                    if (_optionControls.ContainsKey("PS2X_DYNAMIC_FPS")) _optionControls["PS2X_DYNAMIC_FPS"].SelectedIndex = 0;
                }

                if (_optionControls.ContainsKey("PS2X_ASPECT"))
                {
                    var aspectCombo = _optionControls["PS2X_ASPECT"];
                    for (int i = 3; i < aspectCombo.Items.Count; i++)
                    {
                        var item = aspectCombo.Items[i] as ComboBoxItem;
                        if (item != null) item.IsEnabled = native;
                    }
                }
                if (_optionControls.ContainsKey("PS2X_UNIFIED_FPS"))
                {
                    var fpsCombo = _optionControls["PS2X_UNIFIED_FPS"];
                    for (int i = 2; i < fpsCombo.Items.Count; i++)
                    {
                        var item = fpsCombo.Items[i] as ComboBoxItem;
                        if (item != null) item.IsEnabled = native;
                    }
                }

                foreach (var spec in OptionSpecs)
                {
                    if (spec.NativeOnly && _optionControls.ContainsKey(spec.Key))
                    {
                        _optionControls[spec.Key].IsEnabled = native;
                        _optionControls[spec.Key].Opacity = native ? 1.0 : 0.45;
                    }
                }

                int maxFgIdx = _gpuCapsKnown
                    ? (_detectedMaxFgMult >= 4 ? 3 : (_detectedMaxFgMult == 3 ? 2 : (_detectedMaxFgMult == 2 ? 1 : 0)))
                    : 3;
                if (_optionControls.ContainsKey("PS2X_FRAME_GEN"))
                {
                    var fgCombo = _optionControls["PS2X_FRAME_GEN"];
                    for (int i = 0; i < fgCombo.Items.Count; i++)
                    {
                        var item = fgCombo.Items[i] as ComboBoxItem;
                        if (item != null) item.IsEnabled = !_gpuCapsKnown || i <= maxFgIdx;
                    }
                    if (_gpuCapsKnown && fgCombo.SelectedIndex > maxFgIdx)
                        fgCombo.SelectedIndex = maxFgIdx;
                    ToolTipService.SetShowOnDisabled(fgCombo, true);
                    fgCombo.ToolTip = (_gpuCapsKnown && maxFgIdx == 0)
                        ? LauncherI18n.Tr("Requires NVIDIA RTX 40+ on Windows.")
                        : null;
                }
                if (_fgHardwareNote != null)
                {
                    _fgHardwareNote.Text = LauncherI18n.Tr("Requires NVIDIA RTX 40+ on Windows.");
                    _fgHardwareNote.Visibility = (_gpuCapsKnown && maxFgIdx == 0) ? Visibility.Visible : Visibility.Collapsed;
                }

                bool rtHwSupported = !_gpuCapsKnown || _gpuHasRayTracing;
                if (native && !rtHwSupported && _optionControls.ContainsKey("PS2X_PT_MODE") && _optionControls["PS2X_PT_MODE"].SelectedIndex != 0)
                    _optionControls["PS2X_PT_MODE"].SelectedIndex = 0;

                bool upscalerHwSupported = !_gpuCapsKnown || _gpuHasExtStorage;
                bool dlssHwSupported = !_gpuCapsKnown || (_gpuIsNvidiaRtx && _gpuHasExtStorage);
                if (_optionControls.ContainsKey("PS2X_UPSCALER"))
                {
                    var upCombo = _optionControls["PS2X_UPSCALER"];
                    if (!upscalerHwSupported && upCombo.SelectedIndex != 0)
                        upCombo.SelectedIndex = 0;
                    else if (!dlssHwSupported && upCombo.SelectedIndex == 2)
                        upCombo.SelectedIndex = 0;
                    if (upCombo.Items.Count > 2)
                    {
                        var dlssItem = upCombo.Items[2] as ComboBoxItem;
                        if (dlssItem != null)
                        {
                            dlssItem.IsEnabled = dlssHwSupported;
                            ToolTipService.SetShowOnDisabled(dlssItem, true);
                            dlssItem.ToolTip = dlssHwSupported
                                ? null
                                : LauncherI18n.Tr(!upscalerHwSupported
                                    ? "GPU lacks extended storage image formats (required for FSR / DLSS)."
                                    : "NVIDIA DLSS requires an NVIDIA RTX GPU (AMD FSR works on all GPUs).");
                        }
                    }
                }

                bool rtOn = native && rtHwSupported && _optionControls.ContainsKey("PS2X_PT_MODE") && _optionControls["PS2X_PT_MODE"].SelectedIndex != 0;
                int upIdx = _optionControls.ContainsKey("PS2X_UPSCALER") ? _optionControls["PS2X_UPSCALER"].SelectedIndex : 0;
                bool fgOn = native && _optionControls.ContainsKey("PS2X_FRAME_GEN") && _optionControls["PS2X_FRAME_GEN"].SelectedIndex != 0;
                bool dlssSrAllowed = native && upIdx == 2 && dlssHwSupported;
                bool hasDlssRrDlls = HasUpscalerFile("sl.interposer.dll") && HasUpscalerFile("nvngx_dlss.dll") &&
                                     HasUpscalerFile("sl.dlss_d.dll") && HasUpscalerFile("nvngx_dlssd.dll");
                bool dlssRrAllowed = rtOn && upIdx == 2 && dlssHwSupported && hasDlssRrDlls;

                if (_optionControls.ContainsKey("PS2X_PT_DENOISER"))
                {
                    var dnCombo = _optionControls["PS2X_PT_DENOISER"];
                    if (!dlssRrAllowed && dnCombo.SelectedIndex == 1)
                        dnCombo.SelectedIndex = 0;
                    if (dnCombo.Items.Count > 1)
                    {
                        var rrItem = dnCombo.Items[1] as ComboBoxItem;
                        if (rrItem != null)
                        {
                            rrItem.IsEnabled = dlssRrAllowed;
                            ToolTipService.SetShowOnDisabled(rrItem, true);
                            rrItem.ToolTip = dlssRrAllowed
                                ? null
                                : LauncherI18n.Tr(upIdx != 2
                                    ? "DLSS Ray Reconstruction requires Upscaler set to NVIDIA DLSS."
                                    : (!dlssHwSupported
                                        ? "NVIDIA DLSS requires an NVIDIA RTX GPU (AMD FSR works on all GPUs)."
                                        : "Download NVIDIA DLSS libraries below to enable Ray Reconstruction."));
                        }
                    }
                }

                int dnIdx = _optionControls.ContainsKey("PS2X_PT_DENOISER") ? _optionControls["PS2X_PT_DENOISER"].SelectedIndex : 0;
                bool rrOn = dlssRrAllowed && dnIdx == 1;
                bool anyUp = native && upIdx != 0;
                int scaleIdx = _optionControls.ContainsKey("PS2X_GSN_SCALE") ? _optionControls["PS2X_GSN_SCALE"].SelectedIndex : 0;

                if (anyUp || rtOn || fgOn || scaleIdx >= 4)
                {
                    if (_optionControls.ContainsKey("PS2X_GSN_MSAA") && _optionControls["PS2X_GSN_MSAA"].SelectedIndex != 0)
                        _optionControls["PS2X_GSN_MSAA"].SelectedIndex = 0;
                }
                if ((anyUp || fgOn) && _optionControls.ContainsKey("PS2X_POST_AA") && _optionControls["PS2X_POST_AA"].SelectedIndex != 0)
                    _optionControls["PS2X_POST_AA"].SelectedIndex = 0;

                bool is30Fps = _optionControls.ContainsKey("PS2X_UNIFIED_FPS") && _optionControls["PS2X_UNIFIED_FPS"].SelectedIndex == 0;
                bool interpOn = native && _optionControls.ContainsKey("PS2X_UNIFIED_FPS") && _optionControls["PS2X_UNIFIED_FPS"].SelectedIndex >= 2;
                if (fgOn && is30Fps)
                {
                    // Frame rate choice wins: DLSS FG needs the 60 FPS game mode (any 60+ output target is fine).
                    _optionControls["PS2X_FRAME_GEN"].SelectedIndex = 0;
                    fgOn = false;
                }

                Action<string, bool, string> setEnTip = delegate(string k, bool en, string disabledReasonKey)
                {
                    string tip = (!en && !string.IsNullOrEmpty(disabledReasonKey)) ? LauncherI18n.Tr(disabledReasonKey) : null;
                    if (_optionControls.ContainsKey(k))
                    {
                        var ctrl = _optionControls[k];
                        ctrl.IsEnabled = en;
                        ctrl.Opacity = en ? 1.0 : 0.45;
                        ToolTipService.SetShowOnDisabled(ctrl, true);
                        ctrl.ToolTip = tip;
                    }
                    if (_optionToggles.ContainsKey(k))
                    {
                        var tog = _optionToggles[k];
                        ToolTipService.SetShowOnDisabled(tog, true);
                        tog.ToolTip = tip;
                    }
                    if (_optionRowBorders.ContainsKey(k))
                    {
                        _optionRowBorders[k].ToolTip = tip;
                    }
                };

                string msaaReason = !native ? "Requires Geo renderer." :
                                    rtOn ? "Disabled while Geo RT is enabled." :
                                    anyUp ? "Disabled while FSR / DLSS upscaling is active." :
                                    fgOn ? "Disabled while DLSS Frame Generation is active." :
                                    scaleIdx >= 4 ? "Disabled above 4x internal resolution." : null;
                string postAaReason = anyUp ? "Disabled while FSR / DLSS upscaling is active." :
                                      fgOn ? "Disabled while DLSS Frame Generation is active." : null;
                string rtSubReason = !native ? "Requires Geo renderer." : (!rtOn ? "Enable Geo RT first." : null);
                string dlssSrReason = !native ? "Requires Geo renderer." :
                                      !dlssSrAllowed ? "Requires Upscaler set to NVIDIA DLSS." :
                                      rrOn ? "Controlled by DLSS RR preset while Ray Reconstruction is active." : null;
                string dlssRrReason = !native ? "Requires Geo renderer." :
                                      !rtOn ? "Enable Geo RT first." :
                                      (upIdx != 2 || (_gpuCapsKnown && !_gpuIsNvidiaRtx)) ? "Requires Upscaler set to NVIDIA DLSS." :
                                      !hasDlssRrDlls ? "Download NVIDIA DLSS libraries below to enable Ray Reconstruction." :
                                      !rrOn ? "Select NVIDIA DLSS RR as RT denoiser first." : null;
                string fgReason = !native ? "Requires Geo renderer." :
                                  is30Fps ? "Requires 60 FPS or higher frame rate." :
                                  (_gpuCapsKnown && maxFgIdx == 0) ? "Requires NVIDIA RTX 40+ on Windows." : null;

                string rtModeReason = !native ? "Requires Geo renderer." :
                                      !rtHwSupported ? "Active GPU does not report Vulkan Ray Tracing support." : null;
                string upscalerReason = !native ? "Requires Geo renderer." :
                                        !upscalerHwSupported ? "GPU lacks extended storage image formats (required for FSR / DLSS)." : null;

                setEnTip("PS2X_GS_BACKEND", true, null);
                setEnTip("PS2X_GSN_MSAA", native && !rtOn && !anyUp && !fgOn && scaleIdx < 4, msaaReason);
                setEnTip("PS2X_POST_AA", !anyUp && !fgOn, postAaReason);
                setEnTip("PS2X_PT_MODE", native && rtHwSupported, rtModeReason);
                setEnTip("PS2X_RT_QUALITY", rtOn, rtSubReason);
                setEnTip("PS2X_PT_DENOISER", rtOn, rtSubReason);
                setEnTip("PS2X_UPSCALER", native && upscalerHwSupported, upscalerReason);
                setEnTip("PS2X_UPSCALER_QUALITY", anyUp && upscalerHwSupported, !native ? "Requires Geo renderer." : (!upscalerHwSupported ? "GPU lacks extended storage image formats (required for FSR / DLSS)." : "Select AMD FSR or NVIDIA DLSS first."));
                setEnTip("PS2X_DLSS_PRESET", dlssSrAllowed && !rrOn, dlssSrReason);
                setEnTip("PS2X_DLSS_RR_PRESET", dlssRrAllowed && rrOn, dlssRrReason);
                setEnTip("PS2X_FRAME_GEN", native && maxFgIdx > 0 && !is30Fps, fgReason);

                if (_rtHardwareNote != null)
                {
                    _rtHardwareNote.Text = LauncherI18n.Tr("Active GPU does not report Vulkan Ray Tracing support.");
                    _rtHardwareNote.Visibility = (_gpuCapsKnown && !_gpuHasRayTracing) ? Visibility.Visible : Visibility.Collapsed;
                }
                if (_upscalerHardwareNote != null)
                {
                    if (_gpuCapsKnown && !_gpuHasExtStorage)
                    {
                        _upscalerHardwareNote.Text = LauncherI18n.Tr("GPU lacks extended storage image formats (required for FSR / DLSS).");
                        _upscalerHardwareNote.Visibility = Visibility.Visible;
                    }
                    else if (_gpuCapsKnown && !_gpuIsNvidiaRtx)
                    {
                        _upscalerHardwareNote.Text = LauncherI18n.Tr("NVIDIA DLSS requires an NVIDIA RTX GPU (AMD FSR works on all GPUs).");
                        _upscalerHardwareNote.Visibility = Visibility.Visible;
                    }
                    else
                    {
                        _upscalerHardwareNote.Visibility = Visibility.Collapsed;
                    }
                }

                bool fpsPosEnabled = _optionControls.ContainsKey("PS2X_SHOW_FPS") &&
                    (_optionControls["PS2X_SHOW_FPS"].SelectedIndex == 1 || _optionControls["PS2X_SHOW_FPS"].SelectedIndex == 3);
                setEnTip("PS2X_FPS_POS", fpsPosEnabled, "Available when Performance overlay is set to Compact or Detailed.");

                if (is30Fps && _optionControls.ContainsKey("PS2X_DYNAMIC_FPS") && _optionControls["PS2X_DYNAMIC_FPS"].SelectedIndex != 0)
                    _optionControls["PS2X_DYNAMIC_FPS"].SelectedIndex = 0;
                bool dynAutoFg = native && fgOn && !is30Fps;
                bool dynAuto = native && (interpOn || dynAutoFg);
                string dynReason = !native ? "Requires Geo renderer." :
                                   is30Fps ? "Requires 60 FPS or higher frame rate." :
                                   dynAutoFg ? "Managed automatically while DLSS Frame Generation is active." :
                                   dynAuto ? "Managed automatically above 60 FPS." : null;
                setEnTip("PS2X_DYNAMIC_FPS", native && !dynAuto && !is30Fps, dynReason);
                if (_optionToggleLabels.ContainsKey("PS2X_DYNAMIC_FPS"))
                {
                    if (dynAutoFg)
                        _optionToggleLabels["PS2X_DYNAMIC_FPS"].Text = LauncherI18n.Tr("Auto (FG)");
                    else if (dynAuto)
                        _optionToggleLabels["PS2X_DYNAMIC_FPS"].Text = LauncherI18n.Tr("Auto (>60)");
                    else
                    {
                        bool dynOn = _optionControls.ContainsKey("PS2X_DYNAMIC_FPS") && _optionControls["PS2X_DYNAMIC_FPS"].SelectedIndex == 1;
                        _optionToggleLabels["PS2X_DYNAMIC_FPS"].Text = LauncherI18n.Tr(dynOn ? "On" : "Off");
                    }
                }

                if (_optionsHint != null)
                {
                    _optionsHint.Text = LauncherI18n.Tr(native
                        ? "Internal resolution scales 3D targets; Sprite filtering controls 2D portraits, HUD & sprites."
                        : "paraLLEl-GS uses safe 4:3–16:9 settings (Geo RT, upscaling, MSAA and ultrawide require Geo renderer).");
                }
            }
            finally
            {
                _updatingAvailability = false;
            }
            UpdateSaveButtonDirtyState();
        }

        private void ApplyPresetToControls(string preset)
        {
            Action<string, string> pick = (key, val) =>
            {
                var spec = Array.Find(OptionSpecs, s => s.Key == key);
                if (spec == null || !_optionControls.ContainsKey(key)) return;
                int idx = Array.IndexOf(spec.Values, val);
                if (idx >= 0) _optionControls[key].SelectedIndex = idx;
            };
            _updatingAvailability = true;
            try
            {
                if (preset != "ps2")
                {
                    _geoBackup.Clear();
                    pick("PS2X_GS_BACKEND", "engine");
                    _lastNativeRenderer = true;
                }
                if (preset == "ps2")
                {
                    pick("PS2X_PT_MODE", "0");
                    pick("PS2X_UPSCALER", "off");
                    pick("PS2X_FRAME_GEN", "off");
                    pick("PS2X_ASPECT", "4:3");
                    pick("PS2X_GSN_SCALE", "1");
                    pick("PS2X_GSN_MSAA", "1");
                    pick("PS2X_POST_AA", "off");
                    pick("PS2X_GSN_ANISO", "1");
                    pick("PS2X_OUTLINES", "1");
                    pick("PS2X_GSN_SPRITE_FILTER", "0");
                    pick("PS2X_NATIVE_BLUR", "1");
                    pick("PS2X_ANTI_BLUR", "0");
                    pick("PS2X_DRAW_DISTANCE", "1");
                    pick("PS2X_DISTANCE_CULLING", "original");
                    pick("PS2X_UNIFIED_FPS", "30");
                    pick("PS2X_DYNAMIC_FPS", "0");
                }
                else if (preset == "hd")
                {
                    pick("PS2X_PT_MODE", "0");
                    pick("PS2X_UPSCALER", "off");
                    pick("PS2X_FRAME_GEN", "off");
                    pick("PS2X_ASPECT", "16:9");
                    pick("PS2X_GSN_SCALE", "4");
                    pick("PS2X_GSN_MSAA", "1");
                    pick("PS2X_POST_AA", "smaa");
                    pick("PS2X_GSN_ANISO", "16");
                    pick("PS2X_OUTLINES", "thin");
                    pick("PS2X_GSN_SPRITE_FILTER", "0");
                    pick("PS2X_NATIVE_BLUR", "1");
                    pick("PS2X_ANTI_BLUR", "1");
                    pick("PS2X_DRAW_DISTANCE", "3");
                    pick("PS2X_DISTANCE_CULLING", "match");
                    pick("PS2X_UNIFIED_FPS", "60");
                }
                else if (preset == "handheld")
                {
                    pick("PS2X_PT_MODE", "0");
                    pick("PS2X_UPSCALER", "off");
                    pick("PS2X_FRAME_GEN", "off");
                    pick("PS2X_ASPECT", "16:10");
                    pick("PS2X_GSN_SCALE", "2");
                    pick("PS2X_GSN_MSAA", "1");
                    pick("PS2X_POST_AA", "off");
                    pick("PS2X_GSN_ANISO", "8");
                    pick("PS2X_OUTLINES", "thin");
                    pick("PS2X_GSN_SPRITE_FILTER", "0");
                    pick("PS2X_NATIVE_BLUR", "1");
                    pick("PS2X_ANTI_BLUR", "1");
                    pick("PS2X_DRAW_DISTANCE", "1.5");
                    pick("PS2X_DISTANCE_CULLING", "match");
                    pick("PS2X_UNIFIED_FPS", "60");
                    pick("PS2X_SHOW_FPS", "bar");
                }
                else if (preset == "geort")
                {
                    pick("PS2X_ASPECT", "16:9");
                    pick("PS2X_GSN_SCALE", "4");
                    pick("PS2X_GSN_MSAA", "1");
                    pick("PS2X_POST_AA", "off");
                    pick("PS2X_GSN_ANISO", "16");
                    pick("PS2X_OUTLINES", "thin");
                    pick("PS2X_GSN_SPRITE_FILTER", "0");
                    pick("PS2X_NATIVE_BLUR", "1");
                    pick("PS2X_ANTI_BLUR", "1");
                    pick("PS2X_DRAW_DISTANCE", "3");
                    pick("PS2X_DISTANCE_CULLING", "match");
                    pick("PS2X_PT_MODE", "2");
                    pick("PS2X_RT_QUALITY", "high");
                    bool isNvidia = _gpuCapsKnown
                        ? _gpuIsNvidiaRtx
                        : (_detectedPrimaryGpu.IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) >= 0 && IsNvidiaRtxGpuName(_detectedPrimaryGpu));
                    bool hasFsr = HasUpscalerFile("amd_fidelityfx_loader_vk.dll") &&
                                  HasUpscalerFile("amd_fidelityfx_upscaler_vk.dll");
                    bool hasDlss = HasUpscalerFile("sl.interposer.dll") &&
                                   HasUpscalerFile("nvngx_dlss.dll");
                    bool hasRr = HasUpscalerFile("sl.dlss_d.dll") &&
                                 HasUpscalerFile("nvngx_dlssd.dll");
                    string geoUp = (isNvidia && hasDlss) ? "dlss" : (hasFsr ? "fsr" : "off");
                    pick("PS2X_UPSCALER", geoUp);
                    pick("PS2X_UPSCALER_QUALITY", "quality");
                    pick("PS2X_PT_DENOISER", (isNvidia && hasDlss && hasRr && geoUp == "dlss") ? "dlss_rr" : "reblur");
                    pick("PS2X_FRAME_GEN", "off");
                    pick("PS2X_UNIFIED_FPS", "60");
                }
            }
            finally
            {
                _updatingAvailability = false;
            }
            UpdateOptionAvailability();
        }

        private string UpscalerDir()
        {
            if (!string.IsNullOrEmpty(_recompDataDir))
                return System.IO.Path.Combine(_recompDataDir, "upscalers");
            return System.IO.Path.Combine(_runnerDirectory, "upscalers");
        }

        private string FindUpscalerFilePath(string fileName)
        {
            string primary = System.IO.Path.Combine(UpscalerDir(), fileName);
            if (File.Exists(primary)) return primary;
            string fallback = System.IO.Path.Combine(_runnerDirectory, "upscalers", fileName);
            if (File.Exists(fallback)) return fallback;
            return null;
        }

        private bool HasUpscalerFile(string fileName)
        {
            return FindUpscalerFilePath(fileName) != null;
        }

        private string GetUpscalerDllVersion(string fileName)
        {
            string path = FindUpscalerFilePath(fileName);
            if (string.IsNullOrEmpty(path)) return "";
            try
            {
                var fvi = FileVersionInfo.GetVersionInfo(path);
                if (fvi.FileMajorPart > 0 || fvi.FileMinorPart > 0 || fvi.FileBuildPart > 0)
                {
                    return fvi.FileBuildPart > 0
                        ? string.Format("{0}.{1}.{2}", fvi.FileMajorPart, fvi.FileMinorPart, fvi.FileBuildPart)
                        : string.Format("{0}.{1}", fvi.FileMajorPart, fvi.FileMinorPart);
                }
                if (!string.IsNullOrWhiteSpace(fvi.FileVersion))
                    return fvi.FileVersion.Trim().Replace(',', '.').Replace(" ", "");
            }
            catch { }
            return "";
        }

        private void UpdateUpscalerStatus(string customStatus = null)
        {
            if (_upscalerStatusText == null) return;
            bool hasFsr = HasUpscalerFile("amd_fidelityfx_loader_vk.dll") &&
                          HasUpscalerFile("amd_fidelityfx_upscaler_vk.dll");
            bool hasDlss = HasUpscalerFile("sl.interposer.dll") &&
                           HasUpscalerFile("nvngx_dlss.dll");
            bool hasRr = HasUpscalerFile("sl.dlss_d.dll") &&
                         HasUpscalerFile("nvngx_dlssd.dll");
            bool hasFg = HasUpscalerFile("sl.dlss_g.dll") &&
                         HasUpscalerFile("nvngx_dlssg.dll");
            if (_removeUpscalersBtn != null)
                _removeUpscalersBtn.IsEnabled = !_upscalerDownloading && (hasFsr || hasDlss || hasRr || hasFg);
            if (!string.IsNullOrEmpty(customStatus))
            {
                _upscalerStatusText.Text = customStatus;
                return;
            }
            string sYes = LauncherI18n.Tr("Installed");
            string sNo = LauncherI18n.Tr("Not installed");
            string fsrVer = hasFsr ? GetUpscalerDllVersion("amd_fidelityfx_upscaler_vk.dll") : "";
            string dlssVer = hasDlss ? GetUpscalerDllVersion("nvngx_dlss.dll") : "";
            string slVer = hasDlss ? GetUpscalerDllVersion("sl.interposer.dll") : "";
            string fsrTag = hasFsr ? (string.IsNullOrEmpty(fsrVer) ? sYes : (sYes + " (v" + fsrVer + ")")) : sNo;
            string dlssTag = sNo;
            if (hasDlss)
            {
                if (!string.IsNullOrEmpty(dlssVer) && !string.IsNullOrEmpty(slVer))
                    dlssTag = sYes + " (v" + dlssVer + " / SL v" + slVer + ")";
                else if (!string.IsNullOrEmpty(dlssVer))
                    dlssTag = sYes + " (v" + dlssVer + ")";
                else if (!string.IsNullOrEmpty(slVer))
                    dlssTag = sYes + " (SL v" + slVer + ")";
                else
                    dlssTag = sYes;
            }
            _upscalerStatusText.Text = string.Format(
                "AMD FSR 3.1/4: {0}  |  DLSS 4/4.5: {1}  |  DLSS RR: {2}  |  DLSS FG: {3}",
                fsrTag,
                dlssTag,
                hasRr ? sYes : sNo,
                hasFg ? sYes : sNo);
        }

        private void OpenUpscalersFolder()
        {
            try
            {
                string dir = UpscalerDir();
                Directory.CreateDirectory(dir);
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + dir + "\"") { UseShellExecute = true });
            }
            catch (Exception ex) { ShowError(ex.Message); }
        }

        private void RemoveInstalledUpscalers()
        {
            if (_upscalerDownloading) return;
            if (Process.GetProcessesByName("ps2EntryRunner").Length > 0 || Process.GetProcessesByName("ps2EntryRunner_jp").Length > 0)
            {
                ShowError(LauncherI18n.Tr("Close the game before downloading or updating upscaler libraries."));
                return;
            }
            if (MessageBox.Show(_window,
                LauncherI18n.Tr("Remove all downloaded AMD FSR and NVIDIA DLSS libraries from the upscalers folder?"),
                "Project Geo-Fortress", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;
            try
            {
                string[] patterns = new[] { "amd_fidelityfx_*.dll", "sl.*.dll", "nvngx_*.dll" };
                var dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { UpscalerDir() };
                if (!string.IsNullOrEmpty(_runnerDirectory))
                    dirs.Add(System.IO.Path.Combine(_runnerDirectory, "upscalers"));
                foreach (string d in dirs)
                {
                    if (!Directory.Exists(d)) continue;
                    foreach (string pat in patterns)
                    {
                        foreach (string file in Directory.GetFiles(d, pat))
                        {
                            try { File.Delete(file); } catch { }
                        }
                    }
                }
                UpdateUpscalerStatus();
                if (_optionControls.ContainsKey("PS2X_GS_BACKEND"))
                    UpdateOptionAvailability();
            }
            catch (Exception ex) { ShowError(ex.Message); }
        }

        private static string HttpGetStringAsync(string url, CancellationToken ct)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "GET";
            req.UserAgent = "Project-GeoFortress-Launcher";
            req.Timeout = 10000;
            req.ReadWriteTimeout = 10000;
            using (ct.Register(() => { try { req.Abort(); } catch { } }))
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
            {
                ct.ThrowIfCancellationRequested();
                return sr.ReadToEnd();
            }
        }

        private void SafeDispatch(Action action)
        {
            if (action == null || _window == null) return;
            var disp = _window.Dispatcher;
            if (disp == null || disp.HasShutdownStarted || disp.HasShutdownFinished) return;
            try
            {
                disp.BeginInvoke(action);
            }
            catch (System.Threading.Tasks.TaskCanceledException) { }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        private static bool IsValidPeBinary(string path)
        {
            try
            {
                using (var fs = File.OpenRead(path))
                {
                    if (fs.Length < 64) return false;
                    byte[] magic = new byte[2];
                    return fs.Read(magic, 0, 2) == 2 && magic[0] == (byte)'M' && magic[1] == (byte)'Z';
                }
            }
            catch { return false; }
        }

        private void DownloadFileStreaming(string url, string destPath, CancellationToken ct)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "GET";
            req.UserAgent = "Project-GeoFortress-Launcher";
            req.Timeout = 15000;
            req.ReadWriteTimeout = 20000;
            using (ct.Register(() => { try { req.Abort(); } catch { } }))
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var src = resp.GetResponseStream())
            using (var dst = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536))
            {
                long total = resp.ContentLength;
                long received = 0;
                var buf = new byte[65536];
                var sw = Stopwatch.StartNew();
                long lastUiMs = -200;
                int n;
                while ((n = src.Read(buf, 0, buf.Length)) > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    dst.Write(buf, 0, n);
                    received += n;
                    long nowMs = sw.ElapsedMilliseconds;
                    if (nowMs - lastUiMs >= 100 || (total > 0 && received >= total))
                    {
                        lastUiMs = nowMs;
                        double recMb = received / (1024.0 * 1024.0);
                        double totMb = total > 0 ? (total / (1024.0 * 1024.0)) : 0;
                        double sec = Math.Max(0.1, sw.Elapsed.TotalSeconds);
                        double mbps = recMb / sec;
                        int pct = total > 0 ? (int)Math.Min(100, (received * 100L) / total) : 0;
                        bool indet = total <= 0;
                        string detail = total > 0
                            ? string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0.1} / {1:0.1} MB  \u00B7  {2:0.1} MB/s", recMb, totMb, mbps)
                            : string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0.1} MB  \u00B7  {1:0.1} MB/s", recMb, mbps);
                        SafeDispatch(new Action(() =>
                        {
                            if (_upscalerProgressBar != null)
                            {
                                _upscalerProgressBar.IsIndeterminate = indet;
                                if (!indet) _upscalerProgressBar.Value = pct;
                            }
                            if (_upscalerProgressDetail != null) _upscalerProgressDetail.Text = detail;
                        }));
                    }
                }
                if (total > 0 && received != total)
                    throw new IOException(string.Format("Incomplete download ({0} of {1} bytes).", received, total));
            }
        }

        private void CancelUpscalerDownload()
        {
            var cts = _upscalerDownloadCts;
            if (cts != null)
            {
                try { cts.Cancel(); } catch { }
            }
        }

        private void StartUpscalerDownload(bool isDlss)
        {
            if (_upscalerDownloading) return;
            if (Process.GetProcessesByName("ps2EntryRunner").Length > 0 || Process.GetProcessesByName("ps2EntryRunner_jp").Length > 0)
            {
                ShowError(LauncherI18n.Tr("Close the game before downloading or updating upscaler libraries."));
                return;
            }
            if (isDlss && _gpuCapsKnown && !_gpuIsNvidiaRtx)
            {
                if (MessageBox.Show(_window,
                    LauncherI18n.Tr("Your detected GPU is not an NVIDIA RTX GPU. NVIDIA DLSS requires an NVIDIA RTX GPU (AMD FSR works on all GPUs).\r\n\r\nDownload NVIDIA DLSS libraries anyway?"),
                    "Project Geo-Fortress", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                    return;
            }
            _upscalerDownloading = true;
            _upscalerDownloadCts = new CancellationTokenSource();
            var ct = _upscalerDownloadCts.Token;
            if (_downloadFsrBtn != null) _downloadFsrBtn.IsEnabled = false;
            if (_downloadDlssBtn != null) _downloadDlssBtn.IsEnabled = false;
            if (_removeUpscalersBtn != null) _removeUpscalersBtn.IsEnabled = false;
            if (_upscalerProgressPanel != null) _upscalerProgressPanel.Visibility = Visibility.Visible;
            if (_upscalerProgressBar != null) { _upscalerProgressBar.IsIndeterminate = true; _upscalerProgressBar.Value = 0; }
            if (_upscalerProgressDetail != null) _upscalerProgressDetail.Text = "";
            UpdateUpscalerStatus(LauncherI18n.Tr(isDlss
                ? "Checking latest official NVIDIA Streamline / DLSS release..."
                : "Checking latest official AMD FidelityFX SDK release..."));

            var t = new Thread(delegate()
            {
                string err = null;
                bool wasCancelled = false;
                try
                {
                    ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;
                    string dir = UpscalerDir();
                    Directory.CreateDirectory(dir);
                    if (!isDlss)
                    {
                        string tag = "v2.4.0";
                        try
                        {
                            string json = HttpGetStringAsync("https://api.github.com/repos/GPUOpen-LibrariesAndSDKs/FidelityFX-SDK/releases/latest", ct);
                            var m = Regex.Match(json, "\"tag_name\"\\s*:\\s*\"([^\"]+)\"");
                            if (m.Success) tag = m.Groups[1].Value;
                        }
                        catch (OperationCanceledException) { throw; }
                        catch { }

                        ct.ThrowIfCancellationRequested();
                        string rawBase = "https://raw.githubusercontent.com/GPUOpen-LibrariesAndSDKs/FidelityFX-SDK/" + tag + "/Kits/FidelityFX/signedbin/";
                        string loaderTmp = System.IO.Path.Combine(dir, "amd_fidelityfx_loader_vk.dll.tmp");
                        string upscalerTmp = System.IO.Path.Combine(dir, "amd_fidelityfx_upscaler_vk.dll.tmp");
                        try
                        {
                            SafeDispatch(new Action(delegate { UpdateUpscalerStatus(string.Format(LauncherI18n.Tr("Downloading AMD FidelityFX {0} ({1})..."), tag, "amd_fidelityfx_loader_vk.dll")); }));
                            DownloadFileStreaming(rawBase + "amd_fidelityfx_loader_vk.dll", loaderTmp, ct);
                            SafeDispatch(new Action(delegate { UpdateUpscalerStatus(string.Format(LauncherI18n.Tr("Downloading AMD FidelityFX {0} ({1})..."), tag, "amd_fidelityfx_upscaler_vk.dll, ~35 MB")); }));
                            DownloadFileStreaming(rawBase + "amd_fidelityfx_upscaler_vk.dll", upscalerTmp, ct);
                            if (new FileInfo(loaderTmp).Length < 4096 || new FileInfo(upscalerTmp).Length < 65536 ||
                                !IsValidPeBinary(loaderTmp) || !IsValidPeBinary(upscalerTmp))
                                throw new InvalidDataException("Downloaded AMD FidelityFX library is incomplete or invalid.");
                            ReplaceFile(loaderTmp, System.IO.Path.Combine(dir, "amd_fidelityfx_loader_vk.dll"));
                            ReplaceFile(upscalerTmp, System.IO.Path.Combine(dir, "amd_fidelityfx_upscaler_vk.dll"));
                        }
                        finally
                        {
                            try { if (File.Exists(loaderTmp)) File.Delete(loaderTmp); } catch { }
                            try { if (File.Exists(upscalerTmp)) File.Delete(upscalerTmp); } catch { }
                        }
                    }
                    else
                    {
                        string zipUrl = "https://github.com/NVIDIA-RTX/Streamline/releases/download/v2.14.16/streamline-sdk-v2.14.16.zip";
                        string tag = "v2.14.16";
                        try
                        {
                            string json = HttpGetStringAsync("https://api.github.com/repos/NVIDIA-RTX/Streamline/releases/latest", ct);
                            var mt = Regex.Match(json, "\"tag_name\"\\s*:\\s*\"([^\"]+)\"");
                            if (mt.Success) tag = mt.Groups[1].Value;
                            foreach (Match mx in Regex.Matches(json, "\"browser_download_url\"\\s*:\\s*\"(https://[^\"]+/streamline-sdk-[^\"]+\\.zip)\""))
                            {
                                string cand = mx.Groups[1].Value;
                                if (cand.IndexOf("aarch64", StringComparison.OrdinalIgnoreCase) < 0 &&
                                    cand.IndexOf("arm64", StringComparison.OrdinalIgnoreCase) < 0)
                                {
                                    zipUrl = cand;
                                    break;
                                }
                            }
                        }
                        catch (OperationCanceledException) { throw; }
                        catch { }

                        ct.ThrowIfCancellationRequested();
                        string tmpZip = System.IO.Path.Combine(dir, "streamline_tmp.zip");
                        string stageDir = System.IO.Path.Combine(dir, "_dlss_stage_" + Process.GetCurrentProcess().Id);
                        try
                        {
                            SafeDispatch(new Action(delegate { UpdateUpscalerStatus(string.Format(LauncherI18n.Tr("Downloading NVIDIA Streamline {0} (~260 MB, please wait)..."), tag)); }));
                            DownloadFileStreaming(zipUrl, tmpZip, ct);
                            ct.ThrowIfCancellationRequested();
                            SafeDispatch(new Action(delegate
                            {
                                if (_upscalerProgressBar != null) _upscalerProgressBar.IsIndeterminate = true;
                                UpdateUpscalerStatus(LauncherI18n.Tr("Extracting NVIDIA DLSS 4/4.5 & FG libraries..."));
                            }));
                            var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
                                "sl.interposer.dll", "sl.common.dll", "sl.dlss.dll", "sl.dlss_d.dll", "sl.dlss_g.dll",
                                "sl.reflex.dll", "sl.pcl.dll", "nvngx_dlss.dll", "nvngx_dlssd.dll", "nvngx_dlssg.dll"
                            };
                            Directory.CreateDirectory(stageDir);
                            var extracted = new List<string>();
                            using (var za = ZipFile.OpenRead(tmpZip))
                            {
                                foreach (var e in za.Entries)
                                {
                                    ct.ThrowIfCancellationRequested();
                                    if (!e.FullName.StartsWith("bin/x64/", StringComparison.OrdinalIgnoreCase)) continue;
                                    string fn = System.IO.Path.GetFileName(e.FullName);
                                    if (wanted.Contains(fn))
                                    {
                                        string outPath = System.IO.Path.Combine(stageDir, fn);
                                        e.ExtractToFile(outPath, true);
                                        if (!IsValidPeBinary(outPath))
                                            throw new InvalidDataException("Extracted DLSS binary is invalid: " + fn);
                                        extracted.Add(fn);
                                    }
                                }
                            }
                            if (!File.Exists(System.IO.Path.Combine(stageDir, "sl.interposer.dll")) ||
                                !File.Exists(System.IO.Path.Combine(stageDir, "nvngx_dlss.dll")))
                                throw new InvalidDataException("Streamline archive did not contain required DLSS x64 binaries.");
                            foreach (string fn in extracted)
                                ReplaceFile(System.IO.Path.Combine(stageDir, fn), System.IO.Path.Combine(dir, fn));
                        }
                        finally
                        {
                            try { if (File.Exists(tmpZip)) File.Delete(tmpZip); } catch { }
                            try { if (Directory.Exists(stageDir)) Directory.Delete(stageDir, true); } catch { }
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    wasCancelled = true;
                }
                catch (WebException wex)
                {
                    if (ct.IsCancellationRequested || wex.Status == WebExceptionStatus.RequestCanceled)
                        wasCancelled = true;
                    else
                        err = wex.Message;
                }
                catch (Exception ex)
                {
                    if (ct.IsCancellationRequested) wasCancelled = true;
                    else err = ex.Message;
                }
                _upscalerDownloading = false;
                var doneCts = Interlocked.Exchange(ref _upscalerDownloadCts, null);
                if (doneCts != null) { try { doneCts.Dispose(); } catch { } }
                SafeDispatch(new Action(delegate
                {
                    if (_downloadFsrBtn != null) _downloadFsrBtn.IsEnabled = true;
                    if (_downloadDlssBtn != null) _downloadDlssBtn.IsEnabled = true;
                    if (_upscalerProgressPanel != null) _upscalerProgressPanel.Visibility = Visibility.Collapsed;
                    if (wasCancelled)
                        UpdateUpscalerStatus(LauncherI18n.Tr("Download cancelled."));
                    else if (err != null)
                        UpdateUpscalerStatus(string.Format(LauncherI18n.Tr("Download failed: {0}"), err));
                    else
                        UpdateUpscalerStatus();
                    if (_optionControls.ContainsKey("PS2X_GS_BACKEND"))
                        UpdateOptionAvailability();
                }));
            });
            t.IsBackground = true;
            t.Start();
        }

        private void SelectSettingsTab(int tab)
        {
            _currentSettingsTab = tab;
            var buttons = new[] { _tabDisplay, _tabGraphics, _tabRtUpscaling, _tabAudioQol, _tabControls, _tabData };
            UIElement[] views = new UIElement[] { _displayTabView, _graphicsTabView, _rtUpscalingTabView, _audioQolTabView, _controlsTabView, _dataTabView };
            string[] titles = new[] { "Display", "Graphics", "RT & Upscaling", "Audio & QoL", "Controls", "Data & Saves" };
            for (int i = 0; i < buttons.Length; i++)
            {
                bool active = i == tab;
                views[i].Visibility = active ? Visibility.Visible : Visibility.Collapsed;
                if (_isDarkTheme)
                {
                    buttons[i].Background = active ? BrushFromHex("#FAF6EE") : Brushes.Transparent;
                    buttons[i].Foreground = BrushFromHex(active ? "#121822" : "#A6B2C3");
                }
                else
                {
                    buttons[i].Background = active ? BrushFromHex("#1D2F45") : Brushes.Transparent;
                    buttons[i].Foreground = BrushFromHex(active ? "#FAF7F0" : "#3D4959");
                }
            }
            if (_settingsHeaderTitle != null && tab >= 0 && tab < titles.Length)
                _settingsHeaderTitle.Text = LauncherI18n.Tr(titles[tab]);
        }

        private void OpenSettingsModal(int initialTab)
        {
            EndBindingCapture();
            _pendingResetDefaults = false;
            SyncFromRunnerIni();
            _editingControls = _controlsConfig != null ? _controlsConfig.Clone() : ControlsConfig.MakePreset("classic");
            _controlsDirty = false;
            _geoBackupSnapshot = new Dictionary<string, string>(_geoBackup, StringComparer.OrdinalIgnoreCase);
            _updatingAvailability = true;
            _syncingLangCombo = true;
            _syncingThemeCombo = true;
            try
            {
                foreach (var spec in OptionSpecs)
                {
                    int idx = Array.IndexOf(spec.Values, _settings[spec.Key]);
                    if (_optionControls.ContainsKey(spec.Key))
                        _optionControls[spec.Key].SelectedIndex = idx >= 0 ? idx : 0;
                }
            }
            finally
            {
                _updatingAvailability = false;
                _syncingLangCombo = false;
                _syncingThemeCombo = false;
            }
            _lastNativeRenderer = _optionControls["PS2X_GS_BACKEND"].SelectedIndex == 0;
            UpdateOptionAvailability();
            SyncGpuComboSelection();
            SyncRegionCombo();
            var initRegItem = _regionCombo != null ? (_regionCombo.SelectedItem as ComboBoxItem) : null;
            _regionAtSettingsOpen = (initRegItem != null && initRegItem.IsEnabled) ? (Convert.ToString(initRegItem.Tag) ?? "") : "";
            RefreshControlsUi();
            UpdateDynamicHotkeysUi();
            if (!_gpuProbeDone) ProbeAvailableGpusAsync();
            _hidePlaying.IsChecked = _hideWhilePlaying;
            UpdateHidePlayingStateLabel();
            _debugEnvBox.Text = _debugEnvText ?? "";
            SelectSettingsTab(initialTab);
            _settingsSessionOpen = true;
            UpdateSaveButtonDirtyState();
            _settingsPanel.Visibility = Visibility.Visible;
        }

        private bool HasUnsavedSettingsChanges()
        {
            if (!_settingsSessionOpen) return false;
            if (_pendingResetDefaults) return true;
            foreach (var spec in OptionSpecs)
            {
                ComboBox cb;
                if (!_optionControls.TryGetValue(spec.Key, out cb)) continue;
                int idx = cb.SelectedIndex;
                if (idx < 0 || idx >= spec.Values.Length) continue;
                string cur = spec.Values[idx];
                string saved = _settings.ContainsKey(spec.Key) ? _settings[spec.Key] : spec.Default;
                if (!string.Equals(cur, saved, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            if (_gpuCombo != null && _gpuCombo.SelectedIndex >= 0 && _gpuCombo.SelectedIndex < _gpuValues.Count)
            {
                string pickedGpu = _gpuValues[_gpuCombo.SelectedIndex];
                if (!string.Equals(pickedGpu, string.IsNullOrWhiteSpace(_selectedGpu) ? "auto" : _selectedGpu.Trim(), StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            if (_regionCombo != null)
            {
                var rItem = _regionCombo.SelectedItem as ComboBoxItem;
                string curReg = (rItem != null && rItem.IsEnabled) ? (Convert.ToString(rItem.Tag) ?? "") : "";
                if (!string.Equals(curReg, _regionAtSettingsOpen ?? "", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            if (_hidePlaying != null && (_hidePlaying.IsChecked == true) != _hideWhilePlaying)
                return true;
            if (_debugEnvBox != null && !string.Equals(_debugEnvBox.Text ?? "", _debugEnvText ?? "", StringComparison.Ordinal))
                return true;
            if (_controlsDirty) return true;
            if (_editingControls != null && _controlsConfig != null && !_editingControls.ContentEquals(_controlsConfig))
                return true;
            return false;
        }

        private void UpdateSaveButtonDirtyState()
        {
            if (_saveSettings == null) return;
            string label = LauncherI18n.Tr("Save");
            _saveSettings.Content = HasUnsavedSettingsChanges() ? (label + " *") : label;
        }

        private bool CommitAndCloseSettings()
        {
            try
            {
                EndBindingCapture();
                bool cleanReset = _pendingResetDefaults;
                if (_pendingResetDefaults)
                {
                    _geoBackup.Clear();
                    _pendingResetDefaults = false;
                }
                foreach (var spec in OptionSpecs)
                    _settings[spec.Key] = spec.Values[_optionControls[spec.Key].SelectedIndex];
                if (_gpuCombo != null && _gpuCombo.SelectedIndex >= 0 && _gpuCombo.SelectedIndex < _gpuValues.Count)
                    _selectedGpu = _gpuValues[_gpuCombo.SelectedIndex];
                if (_regionCombo != null)
                {
                    var rItem = _regionCombo.SelectedItem as ComboBoxItem;
                    string rTag = rItem != null && rItem.IsEnabled ? Convert.ToString(rItem.Tag) : null;
                    if (rTag == "us" || rTag == "jp")
                        _selectedRegion = rTag;
                }
                _hideWhilePlaying = _hidePlaying.IsChecked == true;
                _debugEnvText = _debugEnvBox.Text ?? "";
                LauncherI18n.SetLangSetting(_settings["PS2X_LANG"]);
                bool saveControls = _controlsDirty;
                if (cleanReset && !saveControls)
                {
                    _controlsConfig = ControlsConfig.MakePreset("classic");
                    DeleteControlsFilesForReset();
                }
                else if (saveControls && _editingControls != null)
                {
                    _controlsConfig = _editingControls.Clone();
                    WriteControlsFile(_controlsConfig);
                    _controlsDirty = false;
                }
                SavePreferences(cleanReset, saveControls);
                _settingsSessionOpen = false;
                _settingsPanel.Visibility = Visibility.Collapsed;
                ApplyLocalization();
                ApplyTheme();
                UpdateDynamicHotkeysUi();
                return true;
            }
            catch (Exception ex)
            {
                ShowError(ex.Message);
                return false;
            }
        }

        private bool ConfirmLeaveSettings()
        {
            if (!_settingsSessionOpen) return true;
            if (!HasUnsavedSettingsChanges())
            {
                RevertUnsavedSettingsChanges();
                return true;
            }
            var res = MessageBox.Show(
                _window,
                LauncherI18n.Tr("You have unsaved settings changes.\r\n\r\nYes — Save changes\r\nNo — Discard changes\r\nCancel — Keep editing"),
                LauncherI18n.Tr("Unsaved Changes — Project Geo-Fortress"),
                MessageBoxButton.YesNoCancel,
                MessageBoxImage.Warning);
            if (res == MessageBoxResult.Yes)
                return CommitAndCloseSettings();
            if (res == MessageBoxResult.No)
            {
                RevertUnsavedSettingsChanges();
                return true;
            }
            return false;
        }

        private void RevertUnsavedSettingsChanges()
        {
            EndBindingCapture();
            if (!_settingsSessionOpen && (_settingsPanel == null || _settingsPanel.Visibility != Visibility.Visible))
                return;
            _settingsSessionOpen = false;
            _pendingResetDefaults = false;
            _controlsDirty = false;
            _editingControls = _controlsConfig != null ? _controlsConfig.Clone() : ControlsConfig.MakePreset("classic");
            if (_geoBackupSnapshot != null)
            {
                _geoBackup.Clear();
                foreach (var kv in _geoBackupSnapshot) _geoBackup[kv.Key] = kv.Value;
                _geoBackupSnapshot = null;
            }
            _updatingAvailability = true;
            _syncingLangCombo = true;
            _syncingThemeCombo = true;
            try
            {
                foreach (var spec in OptionSpecs)
                {
                    if (!_optionControls.ContainsKey(spec.Key)) continue;
                    string savedVal = _settings.ContainsKey(spec.Key) ? _settings[spec.Key] : spec.Default;
                    int idx = Array.IndexOf(spec.Values, savedVal);
                    _optionControls[spec.Key].SelectedIndex = idx >= 0 ? idx : 0;
                }
                int savedLangIdx = Array.IndexOf(LauncherI18n.LangCodes, _settings["PS2X_LANG"]);
                if (_homeLangCombo != null) _homeLangCombo.SelectedIndex = savedLangIdx >= 0 ? savedLangIdx : 0;
                if (_hidePlaying != null) _hidePlaying.IsChecked = _hideWhilePlaying;
                if (_debugEnvBox != null) _debugEnvBox.Text = _debugEnvText ?? "";
            }
            finally
            {
                _updatingAvailability = false;
                _syncingLangCombo = false;
                _syncingThemeCombo = false;
            }
            if (_optionControls.ContainsKey("PS2X_GS_BACKEND"))
                _lastNativeRenderer = _optionControls["PS2X_GS_BACKEND"].SelectedIndex == 0;
            LauncherI18n.SetLangSetting(_settings["PS2X_LANG"]);
            // Always invalidate any in-flight preview GPU probe started during the cancelled Settings session.
            Interlocked.Increment(ref _gpuProbeGeneration);
            SyncGpuComboSelection();
            if (!string.Equals(_lastProbedGpu, _selectedGpu, StringComparison.OrdinalIgnoreCase))
                ProbeAvailableGpusAsync(_selectedGpu);
            if (_settingsPanel != null) _settingsPanel.Visibility = Visibility.Collapsed;
            SyncRegionCombo();
            ApplyLocalization();
            ApplyTheme();
            UpdateOptionAvailability();
            UpdateDynamicHotkeysUi();
        }

        private string GetSaveCardRoot()
        {
            if (!string.IsNullOrEmpty(_recompDataDir)) return System.IO.Path.Combine(_recompDataDir, "saves");
            string envMc = Environment.GetEnvironmentVariable("PS2X_MC_ROOT");
            if (_portable) return System.IO.Path.Combine(_root, "saves");
            if (!string.IsNullOrEmpty(envMc)) return envMc;
            string refCards = System.IO.Path.Combine(_root, "generated", "mc_blockers_reference");
            if (Directory.Exists(System.IO.Path.Combine(refCards, "mc0"))) return refCards;
            return System.IO.Path.Combine(_root, "generated", "mc_blockers");
        }

        private void ClearShaderCache()
        {
            string cacheDir = GetShaderCacheDir();
            bool hasCacheFiles = false;
            if (Directory.Exists(cacheDir))
            {
                foreach (var fi in new DirectoryInfo(cacheDir).GetFiles("*", SearchOption.AllDirectories))
                {
                    if (string.Equals(fi.Name, CacheSchemaMarkerName, StringComparison.OrdinalIgnoreCase)) continue;
                    hasCacheFiles = true;
                    break;
                }
            }
            if (!hasCacheFiles)
            {
                MessageBox.Show(_window, LauncherI18n.Tr("Shader cache is already empty."), "Project Geo-Fortress", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (MessageBox.Show(_window, LauncherI18n.Tr("Clear the compiled Vulkan pipeline & shader cache?\r\nIt will rebuild automatically on the next launch."), LauncherI18n.Tr("Clear Shader Cache"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;
            try
            {
                long freed = 0;
                foreach (var fi in new DirectoryInfo(cacheDir).GetFiles("*", SearchOption.AllDirectories))
                {
                    if (string.Equals(fi.Name, CacheSchemaMarkerName, StringComparison.OrdinalIgnoreCase)) continue;
                    freed += fi.Length;
                    try { fi.Delete(); } catch { }
                }
                MessageBox.Show(_window, string.Format(System.Globalization.CultureInfo.InvariantCulture, LauncherI18n.Tr("Shader cache cleared ({0:0.0} MB freed)."), freed / (1024.0 * 1024.0)), "Project Geo-Fortress", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex) { ShowError(ex.Message); }
        }

        private string GetConfigDir()
        {
            if (!string.IsNullOrEmpty(_recompDataDir)) return _recompDataDir;
            return System.IO.Path.GetDirectoryName(_settingsJsonPath) ?? _dataDir;
        }

        private void OpenConfigFolder()
        {
            try
            {
                string dir = GetConfigDir();
                Directory.CreateDirectory(dir);
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + dir + "\"") { UseShellExecute = true });
            }
            catch (Exception ex) { ShowError(ex.Message); }
        }

        private void BackupSavesZip()
        {
            try
            {
                string root = GetSaveCardRoot();
                string[] subDirs = new[] { "mc0", "mc1", "states" };
                var filesToPack = new List<Tuple<string, string>>();
                foreach (string sub in subDirs)
                {
                    string fullSub = System.IO.Path.Combine(root, sub);
                    if (!Directory.Exists(fullSub)) continue;
                    foreach (string f in Directory.GetFiles(fullSub, "*", SearchOption.AllDirectories))
                    {
                        string rel = sub + "/" + f.Substring(fullSub.Length).TrimStart('\\', '/').Replace('\\', '/');
                        filesToPack.Add(Tuple.Create(f, rel));
                    }
                }
                if (filesToPack.Count == 0)
                {
                    MessageBox.Show(_window, LauncherI18n.Tr("No saves or savestates were found to back up."), "Project Geo-Fortress", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
                var dlg = new Microsoft.Win32.SaveFileDialog
                {
                    Title = LauncherI18n.Tr("Backup Saves (.zip)"),
                    Filter = "ZIP Archive (*.zip)|*.zip",
                    FileName = "GeoFortress_Saves_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".zip"
                };
                if (dlg.ShowDialog(_window) != true) return;
                if (File.Exists(dlg.FileName)) File.Delete(dlg.FileName);
                using (var za = ZipFile.Open(dlg.FileName, ZipArchiveMode.Create))
                {
                    foreach (var pair in filesToPack)
                        za.CreateEntryFromFile(pair.Item1, pair.Item2, CompressionLevel.Optimal);
                }
                MessageBox.Show(
                    _window,
                    string.Format(LauncherI18n.Tr("Backed up {0} file(s) to:\r\n{1}"), filesToPack.Count, dlg.FileName),
                    "Project Geo-Fortress",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch (Exception ex) { ShowError(ex.Message); }
        }

        private string GetSelectedImportTargetSlot()
        {
            if (_importTargetCombo != null)
            {
                var item = _importTargetCombo.SelectedItem as ComboBoxItem;
                string tag = item != null ? Convert.ToString(item.Tag) : null;
                if (string.Equals(tag, "mc1", StringComparison.OrdinalIgnoreCase)) return "mc1";
            }
            return "mc0";
        }

        private void ImportPs2SavesFromPath(string sourcePath, string targetSlot = null)
        {
            _importSavePanel.Visibility = Visibility.Collapsed;
            RevertUnsavedSettingsChanges();
            if (Process.GetProcessesByName("ps2EntryRunner").Length > 0 || Process.GetProcessesByName("ps2EntryRunner_jp").Length > 0)
            {
                ShowError(LauncherI18n.Tr("Close the game before importing save data."));
                return;
            }
            try
            {
                var found = Ps2SaveImporter.InspectSource(sourcePath);
                if (found == null || found.Count == 0)
                {
                    MessageBox.Show(_window, LauncherI18n.Tr("No Shining Force EXA (SLUS-21567 / SLPM-66646) saves were found in the selected source."), LauncherI18n.Tr("Import PS2 / PCSX2 Saves"), MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
                string slot = string.Equals(targetSlot, "mc1", StringComparison.OrdinalIgnoreCase) ? "mc1" : "mc0";
                string targetMcDir = System.IO.Path.Combine(GetSaveCardRoot(), slot);
                var conflicts = new List<string>();
                foreach (string name in found)
                {
                    if (Directory.Exists(System.IO.Path.Combine(targetMcDir, name))) conflicts.Add(name);
                }
                if (conflicts.Count > 0)
                {
                    conflicts.Sort(StringComparer.OrdinalIgnoreCase);
                    string conflictMsg = string.Format(
                        LauncherI18n.Tr("The following save(s) already exist in your memory card and will be replaced (an automatic backup will be created first):\r\n\r\n{0}\r\n\r\nContinue with import?"),
                        string.Join(", ", conflicts.ToArray()));
                    if (MessageBox.Show(_window, conflictMsg, LauncherI18n.Tr("Overwrite Existing Saves?"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                        return;
                }
                var res = Ps2SaveImporter.Import(sourcePath, targetMcDir, true);
                string msg = string.Format(
                    LauncherI18n.Tr("Imported {0} save(s) into:\r\n{1}\r\n\r\n{2}"),
                    res.ImportedSaves.Count, res.TargetDirectory, "  - " + string.Join("\r\n  - ", res.ImportedSaves.ToArray()));
                if (!string.IsNullOrEmpty(res.BackupDirectory))
                    msg += "\r\n\r\n" + string.Format(LauncherI18n.Tr("Previous saves were backed up to:\r\n{0}"), res.BackupDirectory);
                MessageBox.Show(_window, msg, LauncherI18n.Tr("Import Complete — Project Geo-Fortress"), MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex) { ShowError(ex.Message); }
        }

        private static bool TryResolveCueFromLines(string[] lines, string cueDir, string cueDirPrefix, out string resolvedPath, out string missingRef)
        {
            resolvedPath = null;
            missingRef = null;
            var rxQuoted = new Regex(@"^\s*FILE\s+""([^""]+)""\s+\S+", RegexOptions.IgnoreCase);
            var rxBare = new Regex(@"^\s*FILE\s+(\S+)\s+\S+", RegexOptions.IgnoreCase);
            foreach (string line in lines)
            {
                var m = rxQuoted.Match(line);
                if (!m.Success) m = rxBare.Match(line);
                if (m.Success)
                {
                    string fileRef = m.Groups[1].Value;
                    string candidate = System.IO.Path.GetFullPath(
                        System.IO.Path.IsPathRooted(fileRef) ? fileRef : System.IO.Path.Combine(cueDir, fileRef));
                    if (!candidate.StartsWith(cueDirPrefix, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("CUE sheet references a file outside its folder: " + fileRef);
                    if (File.Exists(candidate))
                    {
                        resolvedPath = candidate;
                        return true;
                    }
                    missingRef = fileRef;
                    return false;
                }
            }
            return false;
        }

        private static string ResolveCueImage(string cuePath)
        {
            var cueFi = new FileInfo(cuePath);
            if (!cueFi.Exists) throw new FileNotFoundException("CUE sheet was not found.", cuePath);
            if (cueFi.Length > 1024L * 1024L)
                throw new InvalidDataException("The selected CUE sheet is unexpectedly large (> 1 MB).");
            string cueDir = System.IO.Path.GetFullPath(System.IO.Path.GetDirectoryName(cuePath));
            string cueDirPrefix = cueDir.EndsWith(System.IO.Path.DirectorySeparatorChar.ToString())
                ? cueDir
                : (cueDir + System.IO.Path.DirectorySeparatorChar);

            string resolved, missingRef;
            if (TryResolveCueFromLines(File.ReadAllLines(cuePath, Encoding.UTF8), cueDir, cueDirPrefix, out resolved, out missingRef))
                return resolved;

            string fallbackResolved, fallbackMissing;
            if (TryResolveCueFromLines(File.ReadAllLines(cuePath, Encoding.Default), cueDir, cueDirPrefix, out fallbackResolved, out fallbackMissing))
                return fallbackResolved;

            string reportRef = !string.IsNullOrEmpty(missingRef) ? missingRef : fallbackMissing;
            if (!string.IsNullOrEmpty(reportRef))
                throw new FileNotFoundException("CUE references missing image file: " + reportRef);
            throw new InvalidDataException("The selected CUE sheet does not reference a disc image file.");
        }

        private void SyncRegionCombo(bool preserveSelection = false)
        {
            if (_regionCombo == null) return;
            bool hasUs = IsRegionInstalled(false);
            bool hasJp = IsRegionInstalled(true);
            bool activeJp = ResolveActiveIsJp();
            string notInst = " (" + LauncherI18n.Tr("not installed") + ")";
            int prevIdx = preserveSelection ? _regionCombo.SelectedIndex : -1;

            _regionCombo.Items.Clear();
            var usItem = new ComboBoxItem
            {
                Content = "NTSC-U (SLUS-21567)" + (hasUs ? "" : notInst),
                Tag = "us",
                IsEnabled = hasUs
            };
            var jpItem = new ComboBoxItem
            {
                Content = "NTSC-J (SLPM-66646)" + (hasJp ? "" : notInst),
                Tag = "jp",
                IsEnabled = hasJp
            };
            _regionCombo.Items.Add(usItem);
            _regionCombo.Items.Add(jpItem);
            if (preserveSelection && (prevIdx == 0 || prevIdx == 1))
                _regionCombo.SelectedIndex = prevIdx;
            else
                _regionCombo.SelectedIndex = activeJp ? 1 : 0;
            _regionCombo.IsEnabled = hasUs || hasJp;

            if (_regionStatusText != null)
            {
                if (hasUs && hasJp)
                    _regionStatusText.Text = LauncherI18n.Tr("Installed: NTSC-U & NTSC-J");
                else if (hasUs)
                    _regionStatusText.Text = LauncherI18n.Tr("Installed: NTSC-U (install a JP disc to add NTSC-J)");
                else if (hasJp)
                    _regionStatusText.Text = LauncherI18n.Tr("Installed: NTSC-J (install a USA disc to add NTSC-U)");
                else
                    _regionStatusText.Text = LauncherI18n.Tr("No game disc installed yet");
            }
        }

        internal static void EnsureChdDiskSpace(long chdBytes, string tempBaseDir, string targetDir)
        {
            const long margin = 134217728L;
            if (chdBytes > (long.MaxValue - margin) / 2L)
                throw new IOException("Not enough free disk space for CHD decompression and game data.");
            string tempRoot = System.IO.Path.GetPathRoot(System.IO.Path.GetFullPath(tempBaseDir));
            string targetRoot = System.IO.Path.GetPathRoot(System.IO.Path.GetFullPath(targetDir));
            bool tempIsLocal = !string.IsNullOrEmpty(tempRoot) && !tempRoot.StartsWith(@"\\", StringComparison.Ordinal);
            bool targetIsLocal = !string.IsNullOrEmpty(targetRoot) && !targetRoot.StartsWith(@"\\", StringComparison.Ordinal);

            if (tempIsLocal && targetIsLocal && string.Equals(tempRoot, targetRoot, StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var drive = new DriveInfo(tempRoot);
                    if (drive.AvailableFreeSpace < (chdBytes * 2L + margin))
                        throw new IOException("Not enough free disk space for CHD decompression and game data.");
                }
                catch (ArgumentException) { }
                return;
            }
            if (tempIsLocal)
            {
                try
                {
                    if (new DriveInfo(tempRoot).AvailableFreeSpace < (chdBytes + margin))
                        throw new IOException("Not enough free disk space in the temporary folder for CHD decompression.");
                }
                catch (ArgumentException) { }
            }
            if (targetIsLocal)
            {
                try
                {
                    if (new DriveInfo(targetRoot).AvailableFreeSpace < (chdBytes + margin))
                        throw new IOException("Not enough free disk space on the game drive for extracted disc data.");
                }
                catch (ArgumentException) { }
            }
        }

        private static void SwapStagingIntoTarget(string stageDir, string targetDir)
        {
            string parent = System.IO.Path.GetDirectoryName(targetDir);
            if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
            string backupDir = null;
            if (Directory.Exists(targetDir))
            {
                backupDir = targetDir + ".replace-bak-" + Guid.NewGuid().ToString("N");
                Directory.Move(targetDir, backupDir);
            }
            try
            {
                Directory.Move(stageDir, targetDir);
            }
            catch
            {
                if (backupDir != null && Directory.Exists(backupDir))
                {
                    try
                    {
                        if (Directory.Exists(targetDir)) Directory.Delete(targetDir, true);
                        Directory.Move(backupDir, targetDir);
                    }
                    catch { }
                }
                throw;
            }
            if (backupDir != null && Directory.Exists(backupDir))
            {
                try { Directory.Delete(backupDir, true); } catch { }
            }
        }

        private void StartInstallFromPath(string sourcePath)
        {
            if (_busy) return;
            if (Process.GetProcessesByName("ps2EntryRunner").Length > 0 || Process.GetProcessesByName("ps2EntryRunner_jp").Length > 0)
            {
                ShowError(LauncherI18n.Tr("Close the game before installing or replacing disc data."));
                return;
            }
            string preInputPath = System.IO.Path.GetFullPath(sourcePath);
            string preDetectedRegion = null;
            bool preIsChd = false;
            try
            {
                if (Directory.Exists(preInputPath))
                {
                    preDetectedRegion = ExaDiscInstaller.DetectFolderRegion(preInputPath);
                }
                else
                {
                    string probePath = preInputPath;
                    if (string.Equals(System.IO.Path.GetExtension(probePath), ".cue", StringComparison.OrdinalIgnoreCase))
                        probePath = ResolveCueImage(probePath);
                    using (var fs = File.OpenRead(probePath))
                    {
                        byte[] hdr = new byte[8];
                        if (fs.Read(hdr, 0, 8) == 8 && Encoding.ASCII.GetString(hdr) == "MComprHD")
                            preIsChd = true;
                    }
                    if (!preIsChd && !string.Equals(System.IO.Path.GetExtension(probePath), ".chd", StringComparison.OrdinalIgnoreCase))
                        preDetectedRegion = ExaDiscInstaller.DetectDiscRegion(probePath);
                }
            }
            catch { }

            if (!preIsChd && preDetectedRegion != null)
            {
                bool preReplace;
                ResolveInstallTargetDir(preDetectedRegion, out preReplace);
                if (preReplace)
                {
                    string rLabel = preDetectedRegion == "jp" ? "NTSC-J (SLPM-66646)" : "NTSC-U (SLUS-21567)";
                    string prompt = string.Format(LauncherI18n.Tr("{0} is already installed.\n\nReplace its game disc files with the selected copy? Your saves and settings will be kept."), rLabel);
                    if (MessageBox.Show(_window, prompt, "Project Geo-Fortress", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                        return;
                }
            }

            RevertUnsavedSettingsChanges();
            _settingsPanel.Visibility = Visibility.Collapsed;
            _installSourcePanel.Visibility = Visibility.Collapsed;
            if (_crashPanel != null) _crashPanel.Visibility = Visibility.Collapsed;
            _busy = true;
            _installCts = new CancellationTokenSource();
            var installCt = _installCts.Token;
            _play.IsEnabled = false;
            _settingsBtn.IsEnabled = false;
            _busyPanel.Visibility = Visibility.Visible;
            if (_cancelInstallBtn != null) { _cancelInstallBtn.IsEnabled = true; _cancelInstallBtn.Visibility = Visibility.Visible; }
            _sessionText.Text = LauncherI18n.Tr("Checking your game files...");
            _progressHint.Text = LauncherI18n.Tr("Installing data from your game backup. Source files will not be modified.");
            _installProgress.Visibility = Visibility.Visible;
            _installProgress.IsIndeterminate = true;
            _installProgress.Value = 0;
            _statusDot.Fill = BrushFromHex("#B57B28");
            _statusText.Text = LauncherI18n.Tr("Checking your game files...");

            string statusFile = System.IO.Path.Combine(_dataDir, "install_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".json");
            _activeInstallStatusFile = statusFile;

            ThreadPool.QueueUserWorkItem(_ =>
            {
                string tempChdDir = null;
                string stageDir = null;
                string targetDir = null;
                string installedRegion = null;
                bool cancelled = false;
                string errorMessage = null;
                string successMessage = "Game data installed successfully.";
                try
                {
                    installCt.ThrowIfCancellationRequested();
                    string inputPath = System.IO.Path.GetFullPath(sourcePath);
                    ExaDiscInstaller.ProgressBase = 0;

                    if (Directory.Exists(inputPath))
                    {
                        installedRegion = ExaDiscInstaller.DetectFolderRegion(inputPath);
                        if (installedRegion == null)
                            throw new InvalidDataException("Selected folder is missing SLUS_215.67 / SLPM_666.46 or SYSTEM.CNF. Shining Force EXA NTSC-U or NTSC-J is required.");
                        bool replace;
                        targetDir = ResolveInstallTargetDir(installedRegion, out replace);
                        stageDir = targetDir + ".install-stage-" + Guid.NewGuid().ToString("N");
                        ExaDiscInstaller.InstallFolder(inputPath, stageDir, statusFile, installCt);
                        installCt.ThrowIfCancellationRequested();
                        SwapStagingIntoTarget(stageDir, targetDir);
                        stageDir = null;
                    }
                    else
                    {
                        if (string.Equals(System.IO.Path.GetExtension(inputPath), ".cue", StringComparison.OrdinalIgnoreCase))
                        {
                            ExaLauncherStatus.WriteInstall(statusFile, "installing", "Reading CUE sheet...", 0);
                            inputPath = ResolveCueImage(inputPath);
                        }

                        bool isChd = false;
                        using (var fs = File.OpenRead(inputPath))
                        {
                            byte[] hdr = new byte[8];
                            if (fs.Read(hdr, 0, 8) == 8 && Encoding.ASCII.GetString(hdr) == "MComprHD")
                                isChd = true;
                        }

                        bool wasChd = isChd || string.Equals(System.IO.Path.GetExtension(inputPath), ".chd", StringComparison.OrdinalIgnoreCase);
                        if (wasChd)
                        {
                            if (!isChd) throw new InvalidDataException("This file is not a valid CHD backup.");
                            string decoder = System.IO.Path.Combine(_launcherDir, "tools", "GeoChdTool.exe");
                            if (!File.Exists(decoder)) throw new FileNotFoundException("The bundled CHD decoder is missing. Extract the complete release folder.");

                            ExaLauncherStatus.WriteInstall(statusFile, "installing", "Checking CHD backup...", 0);
                            long chdBytes = QueryChdSize(decoder, inputPath, installCt);
                            installCt.ThrowIfCancellationRequested();

                            string scratchBase = System.IO.Path.GetTempPath();
                            if (string.IsNullOrWhiteSpace(scratchBase) || !Directory.Exists(scratchBase))
                                scratchBase = System.IO.Path.GetDirectoryName(GetGameDataDir()) ?? _root;
                            Directory.CreateDirectory(scratchBase);
                            EnsureChdDiskSpace(chdBytes, scratchBase, GetGameDataDir());

                            tempChdDir = System.IO.Path.Combine(scratchBase, ".sfexa-chd-" + Guid.NewGuid().ToString("N"));
                            Directory.CreateDirectory(tempChdDir);
                            string decodedPath = System.IO.Path.Combine(tempChdDir, "decoded.disc");

                            DecompressChd(decoder, inputPath, decodedPath, statusFile, installCt);
                            installCt.ThrowIfCancellationRequested();
                            inputPath = decodedPath;
                            ExaDiscInstaller.ProgressBase = 35;
                        }

                        installedRegion = ExaDiscInstaller.DetectDiscRegion(inputPath);
                        if (installedRegion == null)
                            throw new InvalidDataException("Wrong game or region. Shining Force EXA NTSC-U (SLUS-21567) or NTSC-J (SLPM-66646) is required.");

                        bool replace;
                        targetDir = ResolveInstallTargetDir(installedRegion, out replace);
                        if (wasChd && replace && Directory.Exists(targetDir))
                        {
                            string rLabel = installedRegion == "jp" ? "NTSC-J (SLPM-66646)" : "NTSC-U (SLUS-21567)";
                            string prompt = string.Format(LauncherI18n.Tr("{0} is already installed.\n\nReplace its game disc files with the selected copy? Your saves and settings will be kept."), rLabel);
                            bool confirmed = false;
                            _window.Dispatcher.Invoke(new Action(() =>
                            {
                                confirmed = MessageBox.Show(_window, prompt, "Project Geo-Fortress", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
                            }));
                            if (!confirmed)
                            {
                                cancelled = true;
                                return;
                            }
                        }

                        stageDir = targetDir + ".install-stage-" + Guid.NewGuid().ToString("N");
                        ExaDiscInstaller.Install(inputPath, stageDir, statusFile, installCt);
                        installCt.ThrowIfCancellationRequested();
                        SwapStagingIntoTarget(stageDir, targetDir);
                        stageDir = null;
                    }

                    if (installedRegion == "us" || installedRegion == "jp")
                        successMessage = string.Format(LauncherI18n.Tr("{0} installed successfully."), installedRegion == "jp" ? "NTSC-J (SLPM-66646)" : "NTSC-U (SLUS-21567)");
                }
                catch (OperationCanceledException)
                {
                    cancelled = true;
                }
                catch (Exception ex)
                {
                    if (installCt.IsCancellationRequested)
                    {
                        cancelled = true;
                    }
                    else
                    {
                        errorMessage = ex.GetBaseException().Message;
                        try { ExaLauncherStatus.WriteInstall(statusFile, "error", errorMessage, 0); } catch { }
                    }
                }
                finally
                {
                    if (stageDir != null && Directory.Exists(stageDir))
                    {
                        try { Directory.Delete(stageDir, true); } catch { }
                    }
                    if (tempChdDir != null && Directory.Exists(tempChdDir))
                    {
                        try { Directory.Delete(tempChdDir, true); } catch { }
                    }
                }

                _window.Dispatcher.BeginInvoke(new Action(() =>
                {
                    _activeInstallStatusFile = null;
                    var oldCts = _installCts;
                    _installCts = null;
                    if (oldCts != null) { try { oldCts.Dispose(); } catch { } }
                    _busy = false;
                    _busyPanel.Visibility = Visibility.Collapsed;
                    if (_cancelInstallBtn != null) _cancelInstallBtn.Visibility = Visibility.Collapsed;
                    _installProgress.Visibility = Visibility.Collapsed;
                    _play.IsEnabled = true;
                    _settingsBtn.IsEnabled = true;
                    if (!cancelled && errorMessage == null && (installedRegion == "us" || installedRegion == "jp"))
                    {
                        _selectedRegion = installedRegion;
                        try { SavePreferences(); } catch { }
                    }
                    UpdateReadyStatus();
                    if (cancelled) return;
                    if (errorMessage != null)
                    {
                        _statusDot.Fill = BrushFromHex("#B53835");
                        _statusText.Text = LauncherI18n.Tr("Installation failed");
                        ShowError(errorMessage);
                    }
                    else
                    {
                        MessageBox.Show(_window, successMessage, "Project Geo-Fortress", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                }));
            });
        }

        private static long QueryChdSize(string decoder, string chdPath, CancellationToken ct = default(CancellationToken))
        {
            var psi = new ProcessStartInfo
            {
                FileName = decoder,
                Arguments = "--info \"" + chdPath + "\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using (var proc = Process.Start(psi))
            using (ct.Register(() => { try { if (!proc.HasExited) proc.Kill(); } catch { } }))
            {
                try
                {
                    var errBuf = new StringBuilder();
                    proc.ErrorDataReceived += (s, e) => { if (e.Data != null) errBuf.AppendLine(e.Data); };
                    proc.BeginErrorReadLine();
                    string stdout = proc.StandardOutput.ReadToEnd();
                    proc.WaitForExit();
                    ct.ThrowIfCancellationRequested();
                    string stderr = errBuf.ToString();
                    if (proc.ExitCode != 0) throw new InvalidOperationException("CHD: " + (stdout + " " + stderr).Trim());
                    var m = Regex.Match(stdout, @"(?m)^BYTES=(\d+)\r?$");
                    if (!m.Success) throw new InvalidDataException("Cannot determine the CHD backup size.");
                    return long.Parse(m.Groups[1].Value);
                }
                finally
                {
                    try { if (!proc.HasExited) proc.Kill(); } catch { }
                    try { proc.WaitForExit(3000); } catch { }
                }
            }
        }

        private static void DecompressChd(string decoder, string chdPath, string decodedPath, string statusFile, CancellationToken ct = default(CancellationToken))
        {
            var psi = new ProcessStartInfo
            {
                FileName = decoder,
                Arguments = "\"" + chdPath + "\" \"" + decodedPath + "\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using (var proc = Process.Start(psi))
            using (ct.Register(() => { try { if (!proc.HasExited) proc.Kill(); } catch { } }))
            {
                try
                {
                    var errBuf = new StringBuilder();
                    proc.ErrorDataReceived += (s, e) => { if (e.Data != null) errBuf.AppendLine(e.Data); };
                    proc.BeginErrorReadLine();
                    int last = -1;
                    ExaLauncherStatus.WriteInstall(statusFile, "installing", "Decompressing CHD backup...", 0);
                    string line;
                    while ((line = proc.StandardOutput.ReadLine()) != null)
                    {
                        ct.ThrowIfCancellationRequested();
                        var m = Regex.Match(line, @"^PROGRESS (\d+)$");
                        if (m.Success)
                        {
                            int pct = int.Parse(m.Groups[1].Value) * 35 / 100;
                            if (pct != last)
                            {
                                ExaLauncherStatus.WriteInstall(statusFile, "installing", "Decompressing CHD backup...", pct);
                                last = pct;
                            }
                        }
                    }
                    proc.WaitForExit();
                    ct.ThrowIfCancellationRequested();
                    if (proc.ExitCode != 0) throw new InvalidOperationException("CHD: " + errBuf.ToString().Trim());
                }
                finally
                {
                    try { if (!proc.HasExited) proc.Kill(); } catch { }
                    try { proc.WaitForExit(3000); } catch { }
                }
            }
        }

        private const long MaxSessionLogBytes = 16L * 1024 * 1024;
        private const int LogTailCapacity = 64;

        internal sealed class BoundedLogState
        {
            public long WrittenBytes;
            public bool Truncated;
            public readonly string[] Tail = new string[LogTailCapacity];
            public int TailHead;
            public int TailCount;
        }

        internal static void WriteBoundedLogLine(StreamWriter writer, BoundedLogState state, string line)
        {
            string safeLine = line ?? "";
            if (state.Truncated)
            {
                state.Tail[state.TailHead] = safeLine.Length > 8192 ? safeLine.Substring(0, 8192) : safeLine;
                state.TailHead = (state.TailHead + 1) % LogTailCapacity;
                if (state.TailCount < LogTailCapacity) state.TailCount++;
                return;
            }
            long bytes = Encoding.UTF8.GetByteCount(safeLine) + Encoding.UTF8.GetByteCount(Environment.NewLine);
            if (state.WrittenBytes + bytes > MaxSessionLogBytes)
            {
                state.Truncated = true;
                try
                {
                    writer.WriteLine("[launcher] Log size limit (16 MB) reached; further output suppressed (keeping last 64 lines before exit).");
                }
                catch (IOException) { }
                state.Tail[0] = safeLine.Length > 8192 ? safeLine.Substring(0, 8192) : safeLine;
                state.TailHead = 1 % LogTailCapacity;
                state.TailCount = 1;
                return;
            }
            try
            {
                writer.WriteLine(safeLine);
                state.WrittenBytes += bytes;
            }
            catch (IOException)
            {
                state.Truncated = true;
                state.Tail[0] = safeLine.Length > 8192 ? safeLine.Substring(0, 8192) : safeLine;
                state.TailHead = 1 % LogTailCapacity;
                state.TailCount = 1;
            }
        }

        internal static void FlushBoundedLogTail(StreamWriter writer, BoundedLogState state)
        {
            if (!state.Truncated || state.TailCount <= 0) return;
            try
            {
                writer.WriteLine("--- [launcher] tail (last " + state.TailCount + " lines before exit) ---");
                int start = (state.TailHead - state.TailCount + LogTailCapacity) % LogTailCapacity;
                for (int i = 0; i < state.TailCount; i++)
                    writer.WriteLine(state.Tail[(start + i) % LogTailCapacity]);
                writer.Flush();
            }
            catch (IOException) { }
        }

        private void RotateLogs()
        {
            string[] patterns = { "game_*.log", "game_*.err", "install_*.json", "prepare_*.json" };
            foreach (string pat in patterns)
            {
                try
                {
                    var files = new DirectoryInfo(_dataDir).GetFiles(pat);
                    Array.Sort(files, (a, b) => b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc));
                    for (int i = 5; i < files.Length; i++)
                    {
                        try { files[i].Delete(); } catch { }
                    }
                }
                catch { }
            }
        }

        private string ResolveElfPath(out bool isJp, out string expectedHash)
        {
            isJp = ResolveActiveIsJp();
            expectedHash = isJp ? ExpectedJpElfSha256 : ExpectedElfSha256;
            string dir = FindInstalledRegionDir(isJp);
            if (!string.IsNullOrEmpty(dir))
                return System.IO.Path.Combine(dir, isJp ? "SLPM_666.46" : "SLUS_215.67");
            if (_portable)
                return System.IO.Path.Combine(GetGameDataDir(), isJp ? "SLPM_666.46" : "SLUS_215.67");
            string parentDir = System.IO.Path.GetDirectoryName(_root);
            return System.IO.Path.Combine(parentDir, isJp ? "disc_jp" : "disc", isJp ? "SLPM_666.46" : "SLUS_215.67");
        }

        private string PrepareRunnerBinary(bool isJp = false)
        {
            string runnerSource = GetRunnerSourceForRegion(isJp);
            if (!File.Exists(runnerSource)) throw new FileNotFoundException("Runner not found: " + runnerSource);
            if (string.IsNullOrEmpty(_externalSettingsFile) && File.Exists(_runtimeSettingsFile))
            {
                string targetIni = System.IO.Path.ChangeExtension(runnerSource, ".settings.ini");
                if (!string.Equals(targetIni, _runtimeSettingsFile, StringComparison.OrdinalIgnoreCase))
                {
                    try { File.Copy(_runtimeSettingsFile, targetIni, true); } catch { }
                }
            }
            if (string.IsNullOrEmpty(_externalSettingsFile))
            {
                string targetCtrl = System.IO.Path.ChangeExtension(runnerSource, ".controls.ini");
                if (!string.Equals(targetCtrl, _runtimeControlsFile, StringComparison.OrdinalIgnoreCase))
                {
                    if (File.Exists(_runtimeControlsFile))
                    {
                        try { File.Copy(_runtimeControlsFile, targetCtrl, true); } catch { }
                    }
                    else if (File.Exists(targetCtrl))
                    {
                        try { File.Delete(targetCtrl); } catch { }
                    }
                }
            }
            if (_portable) return runnerSource;

            Directory.CreateDirectory(_runnerDirectory);
            string srcDir = System.IO.Path.GetDirectoryName(runnerSource);
            var toCopy = new List<FileInfo> { new FileInfo(runnerSource) };
            foreach (var dll in new DirectoryInfo(srcDir).GetFiles("*.dll"))
                toCopy.Add(dll);

            foreach (var fi in toCopy)
            {
                string dest = System.IO.Path.Combine(_runnerDirectory, fi.Name);
                var existing = new FileInfo(dest);
                if (!existing.Exists || existing.Length != fi.Length || existing.LastWriteTimeUtc != fi.LastWriteTimeUtc)
                {
                    string tmp = dest + ".tmp";
                    File.Copy(fi.FullName, tmp, true);
                    ReplaceFile(tmp, dest);
                }
            }
            if (!File.Exists(_runtimeSettingsFile))
            {
                string origIni = System.IO.Path.ChangeExtension(runnerSource, ".settings.ini");
                if (File.Exists(origIni)) File.Copy(origIni, _runtimeSettingsFile, true);
            }
            string copiedRunner = System.IO.Path.Combine(_runnerDirectory, System.IO.Path.GetFileName(runnerSource));
            if (File.Exists(_runtimeSettingsFile))
            {
                string copiedIni = System.IO.Path.ChangeExtension(copiedRunner, ".settings.ini");
                if (!string.Equals(copiedIni, _runtimeSettingsFile, StringComparison.OrdinalIgnoreCase))
                {
                    try { File.Copy(_runtimeSettingsFile, copiedIni, true); } catch { }
                }
            }
            string copiedCtrl = System.IO.Path.ChangeExtension(copiedRunner, ".controls.ini");
            if (!string.Equals(copiedCtrl, _runtimeControlsFile, StringComparison.OrdinalIgnoreCase))
            {
                if (File.Exists(_runtimeControlsFile))
                {
                    try { File.Copy(_runtimeControlsFile, copiedCtrl, true); } catch { }
                }
                else if (File.Exists(copiedCtrl))
                {
                    try { File.Delete(copiedCtrl); } catch { }
                }
            }
            return copiedRunner;
        }

        private ProcessStartInfo BuildRunnerStartInfo(string runnerExe, string elfPath, bool syncFromIni = true)
        {
            var psi = new ProcessStartInfo
            {
                FileName = runnerExe,
                Arguments = "\"" + elfPath + "\"",
                WorkingDirectory = _dataDir,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            var toRemove = new List<string>();
            foreach (DictionaryEntry de in psi.EnvironmentVariables)
            {
                string k = Convert.ToString(de.Key);
                if (Regex.IsMatch(k, @"^PS2X_.*(DUMP|TRACE|PROF|CONTROL|PAD_SCRIPT|SAVE_STATE|SAVESTATE|WATCH)", RegexOptions.IgnoreCase))
                    toRemove.Add(k);
            }
            foreach (string k in toRemove) psi.EnvironmentVariables.Remove(k);

            // Let GeoFortress.exe own exit-code-75 restarts (renderer switch, GPU change, DLSS FG, Restart Now)
            // so logs, window state, and RecompLauncher .settings.ini sync remain intact.
            psi.EnvironmentVariables["SFEXA_LAUNCHER_HANDOFF"] = "1";
            if (!string.IsNullOrEmpty(_externalSettingsFile))
                psi.EnvironmentVariables["PS2X_SETTINGS_FILE"] = _externalSettingsFile;
            if (!string.IsNullOrEmpty(_recompDataDir))
                psi.EnvironmentVariables["PS2X_UPSCALER_DIR"] = UpscalerDir();

            string mcRoot = GetSaveCardRoot();
            Directory.CreateDirectory(System.IO.Path.Combine(mcRoot, "mc0"));
            Directory.CreateDirectory(System.IO.Path.Combine(mcRoot, "mc1"));
            psi.EnvironmentVariables["PS2X_MC_ROOT"] = mcRoot;
            if (_portable || !string.IsNullOrEmpty(_recompDataDir))
            {
                string stateDir = System.IO.Path.Combine(mcRoot, "states");
                Directory.CreateDirectory(stateDir);
                psi.EnvironmentVariables["PS2X_STATE_DIR"] = stateDir;
            }
            try
            {
                string shotsDir = GetScreenshotsDir();
                psi.EnvironmentVariables["PS2X_SCREENSHOT_DIR"] = shotsDir;
            }
            catch { }

            Dictionary<string, string> snap;
            string selectedGpuSnap;
            string debugEnvSnap;
            lock (_settingsSync)
            {
                if (syncFromIni) SyncFromRunnerIni();
                snap = new Dictionary<string, string>(_settings, StringComparer.OrdinalIgnoreCase);
                selectedGpuSnap = _selectedGpu;
                debugEnvSnap = _debugEnvText;
            }

            string fps60, targetFps;
            SplitUnifiedFps(snap["PS2X_UNIFIED_FPS"], out fps60, out targetFps);
            psi.EnvironmentVariables["PS2X_60FPS"] = fps60;
            psi.EnvironmentVariables["PS2X_TARGET_FPS"] = targetFps;

            foreach (var spec in OptionSpecs)
            {
                if (!spec.VirtualKey && spec.Tab != "Debug" && spec.Key != "PS2X_STATE_LOAD" &&
                    spec.Key.StartsWith("PS2X_", StringComparison.OrdinalIgnoreCase))
                    psi.EnvironmentVariables[spec.Key] = snap[spec.Key];
            }
            psi.EnvironmentVariables["PS2X_WINDOW_MODE"] = snap["windowMode"];
            if (!string.IsNullOrWhiteSpace(selectedGpuSnap) && !string.Equals(selectedGpuSnap, "auto", StringComparison.OrdinalIgnoreCase))
                psi.EnvironmentVariables["PS2X_VK_GPU"] = selectedGpuSnap.Trim();
            else
                psi.EnvironmentVariables.Remove("PS2X_VK_GPU");
            psi.EnvironmentVariables["PS2X_480P"] = "0";
            psi.EnvironmentVariables["PS2X_PROGRESSIVE_TEST"] = "1";
            psi.EnvironmentVariables["PS2X_CIRCUIT_SCANOUT"] = "1";
            psi.EnvironmentVariables["PS2X_WIDESCREEN"] = "0";
            psi.EnvironmentVariables["PS2X_EE_CYCLE_SCALE"] = snap.ContainsKey("PS2X_EE_CYCLE_SCALE") ? snap["PS2X_EE_CYCLE_SCALE"] : "0";
            psi.EnvironmentVariables.Remove("PS2X_NATIVE_DRAW");

            if (snap.ContainsKey("PS2X_STATE_LOAD") && !string.IsNullOrEmpty(snap["PS2X_STATE_LOAD"]))
                psi.EnvironmentVariables["PS2X_STATE_LOAD"] = snap["PS2X_STATE_LOAD"];
            else
                psi.EnvironmentVariables.Remove("PS2X_STATE_LOAD");
            if (snap.ContainsKey("PS2X_DRAWSTATS") && snap["PS2X_DRAWSTATS"] == "1")
                psi.EnvironmentVariables["PS2X_DRAWSTATS"] = "1";
            else
                psi.EnvironmentVariables.Remove("PS2X_DRAWSTATS");
            if (snap.ContainsKey("PS2X_DIALOG_TRACE") && snap["PS2X_DIALOG_TRACE"] == "1")
                psi.EnvironmentVariables["PS2X_DIALOG_TRACE"] = "1";
            else
                psi.EnvironmentVariables.Remove("PS2X_DIALOG_TRACE");

            bool wide = snap["PS2X_ASPECT"] != "4:3";
            psi.EnvironmentVariables["PS2X_SIDE_EXPANSION"] = wide ? "1" : "0";
            psi.EnvironmentVariables["PS2X_SIDE_GS_READY"] = wide ? "1" : "0";
            psi.EnvironmentVariables["PS2X_ORIGINAL_43"] = wide ? "0" : "1";
            if (wide) psi.EnvironmentVariables["PS2X_GIF_VIEWPORT_QWORD"] = "0x2DA";
            else psi.EnvironmentVariables.Remove("PS2X_GIF_VIEWPORT_QWORD");

            var overrideKeys = new List<string>();
            if (!string.IsNullOrWhiteSpace(debugEnvSnap))
            {
                foreach (string rawLine in debugEnvSnap.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string line = rawLine.Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim();
                    string v = line.Substring(eq + 1).Trim();
                    if (k.Length == 0) continue;
                    if (v.Length == 0) psi.EnvironmentVariables.Remove(k);
                    else
                    {
                        psi.EnvironmentVariables[k] = v;
                        if (k.StartsWith("PS2X_", StringComparison.OrdinalIgnoreCase))
                            overrideKeys.Add(k);
                    }
                }
            }
            if (overrideKeys.Count > 0)
                psi.EnvironmentVariables["PS2X_OVERRIDE_KEYS"] = string.Join(",", overrideKeys.ToArray());
            else
                psi.EnvironmentVariables.Remove("PS2X_OVERRIDE_KEYS");

            try
            {
                string cache = GetShaderCacheDir();
                Directory.CreateDirectory(cache);
                cache = NativeMethods.ToShortPathIfNonAscii(cache);
                psi.EnvironmentVariables["PS2X_GSN_PIPELINE_CACHE"] = cache;
                psi.EnvironmentVariables["PS2X_PGS_PIPELINE_CACHE"] = System.IO.Path.Combine(cache, "pipeline_cache.bin");
            }
            catch { }

            return psi;
        }

        private void StartGame()
        {
            if (_busy) return;
            if (_portable && !IsGameInstalled())
            {
                _installSourcePanel.Visibility = Visibility.Visible;
                return;
            }
            if (Process.GetProcessesByName("ps2EntryRunner").Length > 0 || Process.GetProcessesByName("ps2EntryRunner_jp").Length > 0)
            {
                ShowError(LauncherI18n.Tr("The game is already running. Close its window before starting another session."));
                return;
            }

            try
            {
                SavePreferences();
                bool isJp;
                string expectedHash;
                string elfPath = ResolveElfPath(out isJp, out expectedHash);
                string runnerExe = PrepareRunnerBinary(isJp);

                if (!File.Exists(elfPath))
                {
                    ShowError(string.Format(LauncherI18n.Tr("Game executable {0} was not found."), System.IO.Path.GetFileName(elfPath)));
                    return;
                }
                if (_portable && !string.Equals(ComputeSha256Hex(elfPath), expectedHash, StringComparison.OrdinalIgnoreCase))
                {
                    ShowError(string.Format(LauncherI18n.Tr("Unsupported or corrupted {0} executable."), System.IO.Path.GetFileName(elfPath)));
                    return;
                }

                _busy = true;
                _play.IsEnabled = false;
                _settingsBtn.IsEnabled = false;
                _busyPanel.Visibility = Visibility.Visible;
                _sessionText.Text = LauncherI18n.Tr("Game is running");
                _installProgress.Visibility = Visibility.Collapsed;
                _progressHint.Text = LauncherI18n.Tr("Close the game window to return to the launcher.");
                _statusDot.Fill = BrushFromHex("#2E7D4F");
                _statusText.Text = LauncherI18n.Tr("Game is running");

                if (_hideWhilePlaying) _window.Hide();
                lock (_settingsSync) { SyncFromRunnerIni(); }

                ThreadPool.QueueUserWorkItem(_ =>
                {
                    int exitCode = 0;
                    int restartCount = 0;
                    string launchError = null;
                    string lastErrLogPath = null;
                    try
                    {
                        while (true)
                        {
                            RotateLogs();
                            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss_fff");
                            string logOut = System.IO.Path.Combine(_dataDir, "game_" + stamp + ".log");
                            string logErr = System.IO.Path.Combine(_dataDir, "game_" + stamp + ".err");
                            lastErrLogPath = logErr;

                            var psi = BuildRunnerStartInfo(runnerExe, elfPath, restartCount > 0);
                            var outLog = new BoundedLogState();
                            var errLog = new BoundedLogState();
                            using (var outWriter = new StreamWriter(logOut, false, Encoding.UTF8))
                            using (var errWriter = new StreamWriter(logErr, false, Encoding.UTF8))
                            using (var proc = new Process { StartInfo = psi })
                            {
                                proc.OutputDataReceived += (s, e) => { if (e.Data != null) lock (outWriter) { WriteBoundedLogLine(outWriter, outLog, e.Data); } };
                                proc.ErrorDataReceived += (s, e) =>
                                {
                                    if (e.Data == null) return;
                                    lock (errWriter) { WriteBoundedLogLine(errWriter, errLog, e.Data); }
                                    lock (outWriter) { WriteBoundedLogLine(outWriter, outLog, "[err] " + e.Data); }
                                };
                                if (!proc.Start()) throw new InvalidOperationException("Failed to start ps2EntryRunner.exe.");
                                proc.BeginOutputReadLine();
                                proc.BeginErrorReadLine();
                                proc.WaitForExit();
                                exitCode = proc.ExitCode;
                                lock (errWriter) { FlushBoundedLogTail(errWriter, errLog); }
                                lock (outWriter) { FlushBoundedLogTail(outWriter, outLog); }
                            }

                            SyncRunnerIniToRuntime(runnerExe);
                            if (exitCode == 75 && ++restartCount <= 16)
                            {
                                _window.Dispatcher.BeginInvoke(new Action(() => { _sessionText.Text = LauncherI18n.Tr("Restarting game..."); }));
                                continue;
                            }
                            break;
                        }
                    }
                    catch (Exception ex) { launchError = ex.Message; }

                    _window.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        _busy = false;
                        _busyPanel.Visibility = Visibility.Collapsed;
                        _play.IsEnabled = true;
                        _settingsBtn.IsEnabled = true;
                        SyncRuntimeSettingsToExternal();
                        SyncFromRunnerIni();
                        if (_homeLangCombo != null)
                        {
                            int langIdx = Array.IndexOf(LauncherI18n.LangCodes, _settings["PS2X_LANG"]);
                            _syncingLangCombo = true;
                            _homeLangCombo.SelectedIndex = langIdx >= 0 ? langIdx : 0;
                            _syncingLangCombo = false;
                        }
                        ApplyLocalization();
                        ApplyTheme();
                        _window.Show();
                        if (_window.WindowState == WindowState.Minimized)
                            _window.WindowState = WindowState.Normal;
                        _window.Activate();
                        UpdateReadyStatus();
                        if (launchError != null) ShowError(launchError);
                        else if (exitCode != 0) ShowCrashDialog(exitCode, lastErrLogPath);
                    }));
                });
            }
            catch (Exception ex)
            {
                _busy = false;
                _busyPanel.Visibility = Visibility.Collapsed;
                _play.IsEnabled = true;
                _settingsBtn.IsEnabled = true;
                ShowError(ex.Message);
            }
        }

        private void ShowCrashDialog(int exitCode, string errLogPath)
        {
            string summary = string.Format(LauncherI18n.Tr("The game exited with code {0}. Check logs for details."), exitCode);
            string tailText = "";
            if (!string.IsNullOrEmpty(errLogPath) && File.Exists(errLogPath))
            {
                try
                {
                    var nonEmpty = new List<string>();
                    foreach (string raw in File.ReadAllLines(errLogPath))
                    {
                        string trimmed = (raw ?? "").TrimEnd();
                        if (!string.IsNullOrWhiteSpace(trimmed)) nonEmpty.Add(trimmed);
                    }
                    int start = Math.Max(0, nonEmpty.Count - 6);
                    var slice = new List<string>();
                    for (int i = start; i < nonEmpty.Count; i++) slice.Add(nonEmpty[i]);
                    tailText = string.Join(Environment.NewLine, slice.ToArray());
                }
                catch { }
            }
            if (_crashPanel == null || _crashExitText == null || _crashErrTail == null)
            {
                ShowError(string.IsNullOrEmpty(tailText) ? summary : (summary + "\r\n\r\n" + tailText));
                return;
            }
            _crashExitText.Text = summary;
            if (string.IsNullOrEmpty(tailText))
            {
                _crashErrTail.Text = LauncherI18n.Tr("No stderr output recorded.");
            }
            else
            {
                _crashErrTail.Text = tailText;
            }
            _crashPanel.Visibility = Visibility.Visible;
        }

        private static bool TryParseVersionParts(string tag, out int[] nums, out int stage, out int preNum)
        {
            nums = new int[4];
            stage = 4;
            preNum = 0;
            if (string.IsNullOrWhiteSpace(tag)) return false;

            string s = tag.Trim().TrimStart('v', 'V');
            var numMatch = Regex.Match(s, @"^(\d+(?:\.\d+){0,3})");
            if (!numMatch.Success) return false;

            string[] parts = numMatch.Groups[1].Value.Split('.');
            for (int i = 0; i < parts.Length && i < 4; i++)
            {
                int val;
                if (!int.TryParse(parts[i], out val)) return false;
                nums[i] = val;
            }

            string tail = s.Substring(numMatch.Length).Trim();
            if (!string.IsNullOrEmpty(tail))
            {
                var preMatch = Regex.Match(tail, @"(?i)\b(alpha|beta|rc|pre)(?:[.\-\s_]*(\d+))?");
                if (preMatch.Success)
                {
                    string kind = preMatch.Groups[1].Value.ToLowerInvariant();
                    if (kind == "alpha") stage = 1;
                    else if (kind == "beta") stage = 2;
                    else stage = 3;

                    if (preMatch.Groups[2].Success)
                    {
                        int n;
                        if (int.TryParse(preMatch.Groups[2].Value, out n)) preNum = n;
                    }
                }
            }
            return true;
        }

        private static bool IsRemoteNewer(string localTag, string remoteTag)
        {
            if (string.IsNullOrWhiteSpace(remoteTag)) return false;
            string a = (localTag ?? "").Trim().TrimStart('v', 'V');
            string b = remoteTag.Trim().TrimStart('v', 'V');
            if (string.IsNullOrEmpty(a)) return true;
            if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) return false;

            int[] va, vb;
            int sa, sb, pa, pb;
            if (TryParseVersionParts(a, out va, out sa, out pa) && TryParseVersionParts(b, out vb, out sb, out pb))
            {
                for (int i = 0; i < 4; i++)
                {
                    if (vb[i] != va[i]) return vb[i] > va[i];
                }
                if (sb != sa) return sb > sa;
                return pb > pa;
            }

            return !string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        private void ShowUpdatePrompt()
        {
            if (_latestRelease == null) return;
            string tag = _latestRelease.Tag;
            string url = string.IsNullOrEmpty(_latestRelease.Url) ? (_repoUrl + "/releases/latest") : _latestRelease.Url.Trim();
            if (!url.StartsWith("https://github.com/coasterpop/Project-GeoFortress", StringComparison.OrdinalIgnoreCase))
                url = _repoUrl + "/releases/latest";
            string body = _latestRelease.Notes ?? "";
            if (body.Length > 320) body = body.Substring(0, 320).Trim() + "...";
            string msg = string.Format(LauncherI18n.Tr("A new release of Project Geo-Fortress is available: {0}"), tag);
            if (!string.IsNullOrEmpty(_localVersion)) msg += string.Format(LauncherI18n.Tr(" (installed: {0})"), _localVersion);
            if (!string.IsNullOrEmpty(body)) msg += "\r\n\r\n" + body;
            msg += "\r\n\r\n" + LauncherI18n.Tr("Open the GitHub release page to download the update?");
            if (MessageBox.Show(_window, msg, LauncherI18n.Tr("Update Available — Project Geo-Fortress"), MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }

        private void StartUpdateCheck(bool manual)
        {
            if (_underRecompLauncher) return;
            if (_checkingUpdates) return;
            _checkingUpdates = true;
            if (manual)
            {
                _checkUpdatesLink.Inlines.Clear();
                _checkUpdatesLink.Inlines.Add(LauncherI18n.Tr("Checking..."));
            }

            ThreadPool.QueueUserWorkItem(_ =>
            {
                var info = new ReleaseInfo();
                try
                {
                    ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
                    var req = (HttpWebRequest)WebRequest.Create(ReleasesApiUrl);
                    req.Method = "GET";
                    req.CachePolicy = new System.Net.Cache.HttpRequestCachePolicy(System.Net.Cache.HttpRequestCacheLevel.NoCacheNoStore);
                    req.UserAgent = "ProjectGeoFortress-Launcher";
                    req.Accept = "application/vnd.github+json";
                    req.Timeout = 6000;
                    req.ReadWriteTimeout = 6000;
                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    {
                        var ser = new JavaScriptSerializer();
                        var map = ser.Deserialize<Dictionary<string, object>>(sr.ReadToEnd());
                        info.Ok = true;
                        info.Status = 200;
                        if (map != null)
                        {
                            if (map.ContainsKey("tag_name") && map["tag_name"] != null) info.Tag = Convert.ToString(map["tag_name"]);
                            if (map.ContainsKey("name") && map["name"] != null) info.Name = Convert.ToString(map["name"]);
                            if (map.ContainsKey("html_url") && map["html_url"] != null) info.Url = Convert.ToString(map["html_url"]);
                            if (map.ContainsKey("body") && map["body"] != null) info.Notes = Convert.ToString(map["body"]);
                        }
                    }
                }
                catch (WebException wex)
                {
                    info.Ok = false;
                    var hr = wex.Response as HttpWebResponse;
                    info.Status = hr != null ? (int)hr.StatusCode : 0;
                    info.Error = wex.Message;
                }
                catch (Exception ex) { info.Ok = false; info.Error = ex.Message; }

                _window.Dispatcher.BeginInvoke(new Action(() =>
                {
                    _checkingUpdates = false;
                    _checkUpdatesLink.Inlines.Clear();
                    _checkUpdatesLink.Inlines.Add(LauncherI18n.Tr("Updates"));
                    if (!info.Ok)
                    {
                        if (manual)
                        {
                            if (info.Status == 404)
                                MessageBox.Show(_window, LauncherI18n.Tr("No published GitHub releases were found yet.") + "\r\n\r\n" + _repoUrl, "Project Geo-Fortress", MessageBoxButton.OK, MessageBoxImage.Information);
                            else
                                MessageBox.Show(_window, LauncherI18n.Tr("Could not reach GitHub to check for updates. Check your internet connection or visit:") + "\r\n" + _repoUrl + "/releases", "Project Geo-Fortress", MessageBoxButton.OK, MessageBoxImage.Warning);
                        }
                        return;
                    }
                    if (IsRemoteNewer(_localVersion, info.Tag))
                    {
                        _latestRelease = info;
                        _updateBanner.Visibility = Visibility.Visible;
                        _updateBanner.ApplyTemplate();
                        var tb = _updateBanner.Template.FindName("UpdateBannerText", _updateBanner) as TextBlock;
                        if (tb != null) tb.Text = string.Format(LauncherI18n.Tr("Update available: {0}  ·  Click to download"), info.Tag);
                        if (manual) ShowUpdatePrompt();
                    }
                    else if (manual)
                    {
                        string upToDateMsg = string.IsNullOrEmpty(_localVersion)
                            ? string.Format(LauncherI18n.Tr("You are up to date ({0})."), info.Tag)
                            : string.Format(LauncherI18n.Tr("You are up to date.\r\n\r\nInstalled: {0}\r\nLatest release: {1}"), _localVersion, info.Tag);
                        MessageBox.Show(_window, upToDateMsg, "Project Geo-Fortress", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                }));
            });
        }

        private void PollStatus()
        {
            if (_activeInstallStatusFile != null)
            {
                try
                {
                    if (File.Exists(_activeInstallStatusFile))
                    {
                        string json = ExaLauncherStatus.ReadJson(_activeInstallStatusFile);
                        var ser = new JavaScriptSerializer();
                        var map = ser.Deserialize<Dictionary<string, object>>(json);
                        if (map != null && Convert.ToString(map["state"]) == "installing")
                        {
                            int pct = Math.Max(0, Math.Min(100, Convert.ToInt32(map["percent"])));
                            string msg = Convert.ToString(map["message"]);
                            _installProgress.Visibility = Visibility.Visible;
                            _installProgress.IsIndeterminate = false;
                            _installProgress.Value = pct;
                            _sessionText.Text = msg;
                            _progressHint.Text = string.Format(LauncherI18n.Tr("Installing your disc data: {0}%"), pct);
                            _statusDot.Fill = BrushFromHex("#B57B28");
                            _statusText.Text = string.Format(LauncherI18n.Tr("Installing game data: {0}%"), pct);
                        }
                    }
                }
                catch { }
                return;
            }

            if (!_busy && DateTime.UtcNow >= _nextReadyCheck)
            {
                UpdateReadyStatus();
                _nextReadyCheck = DateTime.UtcNow.AddSeconds(3);
            }
        }

        private void ToggleMaximize()
        {
            _window.WindowState = _window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        }

        private void HandleDragStripMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ClickCount == 2)
            {
                ToggleMaximize();
                return;
            }
            if (e.ButtonState == MouseButtonState.Pressed)
                _window.DragMove();
        }

        private void AddSectionHeader(StackPanel host, string sectionKey, bool first)
        {
            var tb = new TextBlock
            {
                Text = LauncherI18n.Tr(sectionKey),
                FontSize = 11,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, first ? 2 : 14, 0, 6)
            };
            tb.SetResourceReference(TextBlock.ForegroundProperty, "ThAccentGold");
            _i18nBlocks.Add(Tuple.Create(tb, sectionKey));
            host.Children.Add(tb);
        }

        private StackPanel AddFlatOptionRow(StackPanel host, string labelKey, string desc, FrameworkElement control, bool topBorder, string optionKey = null)
        {
            var border = new Border
            {
                BorderThickness = new Thickness(0, topBorder ? 1 : 0, 0, 1),
                Padding = new Thickness(2, 9, 2, 9)
            };
            border.SetResourceReference(Border.BorderBrushProperty, "ThHairline");
            if (!string.IsNullOrEmpty(optionKey))
                _optionRowBorders[optionKey] = border;
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(258) });

            var labelStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
            var lbl = new TextBlock
            {
                Text = LauncherI18n.Tr(labelKey),
                FontSize = 14,
                FontWeight = FontWeights.SemiBold
            };
            lbl.SetResourceReference(TextBlock.ForegroundProperty, "ThText");
            _optionLabelBlocks[labelKey] = lbl;
            labelStack.Children.Add(lbl);
            if (!string.IsNullOrEmpty(desc))
            {
                var descBlock = new TextBlock
                {
                    Text = LauncherI18n.Tr(desc),
                    FontSize = 11.5,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 2, 0, 0)
                };
                descBlock.SetResourceReference(TextBlock.ForegroundProperty, "ThMuted");
                _i18nBlocks.Add(Tuple.Create(descBlock, desc));
                labelStack.Children.Add(descBlock);
            }
            Grid.SetColumn(labelStack, 0);
            grid.Children.Add(labelStack);

            control.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(control, 1);
            grid.Children.Add(control);

            border.Child = grid;
            host.Children.Add(border);
            return labelStack;
        }

        private void UpdateDynamicHotkeysUi()
        {
            var cfg = (_settingsPanel != null && _settingsPanel.Visibility == Visibility.Visible && _editingControls != null)
                ? _editingControls
                : (_controlsConfig ?? ControlsConfig.MakePreset("classic"));

            string hkMenu = cfg.FormatHotkeyPrimary("host_menu", "\u2014");
            string hkHud = cfg.FormatHotkeyPrimary("hide_hud", "\u2014");
            string hkPerf = cfg.FormatHotkeyPrimary("perf_overlay", "\u2014");
            string hkShot = cfg.FormatHotkeyPrimary("screenshot", "\u2014");
            string hkMute = cfg.FormatHotkeyPrimary("mute", "\u2014");

            if (_homeHotkeysFooter != null)
            {
                _homeHotkeysFooter.Text = string.Format(
                    LauncherI18n.Tr("In-game: {0} Menu  \u00B7  {1} HUD  \u00B7  {2} Stats  \u00B7  {3} Screenshot"),
                    hkMenu, hkHud, hkPerf, hkShot);
            }
            if (_settingsHeaderHotkeys != null)
            {
                _settingsHeaderHotkeys.Text = string.Format(
                    LauncherI18n.Tr("In-game: R1+Select / {0}  \u00B7  Perf: {1}"),
                    hkMenu, hkPerf);
            }
            // Keep Audio & QoL hotkey hint labels dynamically synced with active Controls config.
            if (_optionLabelBlocks.ContainsKey("Mute audio (M)"))
                _optionLabelBlocks["Mute audio (M)"].Text = LauncherI18n.Tr("Mute audio (M)").Replace("(M)", "(" + hkMute + ")");
            if (_optionLabelBlocks.ContainsKey("Performance overlay (F3)"))
                _optionLabelBlocks["Performance overlay (F3)"].Text = LauncherI18n.Tr("Performance overlay (F3)").Replace("(F3)", "(" + hkPerf + ")");
            if (_optionLabelBlocks.ContainsKey("Hide gameplay HUD (F2)"))
                _optionLabelBlocks["Hide gameplay HUD (F2)"].Text = LauncherI18n.Tr("Hide gameplay HUD (F2)").Replace("(F2)", "(" + hkHud + ")");
        }

        private void BuildControlsTab()
        {
            if (_controlsGeneralHost == null || _controlsBindingsHost == null) return;
            _controlsGeneralHost.Children.Clear();
            _controlsBindingsHost.Children.Clear();
            if (_controlsGamepadHost != null) _controlsGamepadHost.Children.Clear();
            if (_controlsGamepadBindingsHost != null) _controlsGamepadBindingsHost.Children.Clear();
            _ctrlSlotButtons.Clear();
            _ctrlRowBorders.Clear();
            _ctrlSectionHeaders.Clear();
            _ctrlFilterRows.Clear();
            _ctrlGpSlotCombos.Clear();
            _ctrlGpRowBorders.Clear();

            Style toggleStyle = (Style)_window.FindResource("ToggleSwitch");
            Style slotBtnStyle = (Style)_window.FindResource("BindingSlotButton");
            Style actionBtnStyle = (Style)_window.FindResource("ModalActionButton");

            // Compact 2-column GENERAL card (keeps MOVEMENT & AIM immediately visible without scrolling)
            AddSectionHeader(_controlsGeneralHost, "GENERAL", true);
            var genGrid = new Grid();
            genGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            genGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
            genGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            genGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Row 0: Preset + inline Reset
            genGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Row 1: Mouse aiming | Walk mode
            genGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Row 2: Menu mouse | Auto-hide cursor

            // Row 0: Preset label + combo + inline Reset to preset button
            var presetRowGrid = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            presetRowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            presetRowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            presetRowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var presetLbl = new TextBlock
            {
                Text = LauncherI18n.Tr("Control preset"),
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0),
                ToolTip = LauncherI18n.Tr("Choose a keyboard & mouse preset (editing any binding switches to Custom).")
            };
            presetLbl.SetResourceReference(TextBlock.ForegroundProperty, "ThText");
            _i18nBlocks.Add(Tuple.Create(presetLbl, "Control preset"));
            _i18nToolTips.Add(Tuple.Create((FrameworkElement)presetLbl, "Choose a keyboard & mouse preset (editing any binding switches to Custom)."));
            Grid.SetColumn(presetLbl, 0);
            presetRowGrid.Children.Add(presetLbl);

            _ctrlPresetCombo = new ComboBox { Height = 30, FontSize = 12.5, ToolTip = LauncherI18n.Tr("Choose a keyboard & mouse preset (editing any binding switches to Custom).") };
            _i18nToolTips.Add(Tuple.Create((FrameworkElement)_ctrlPresetCombo, "Choose a keyboard & mouse preset (editing any binding switches to Custom)."));
            AutomationProperties.SetName(_ctrlPresetCombo, "Control preset");
            for (int pi = 0; pi < ControlsConfig.PresetLabels.Length; pi++)
            {
                bool isCustomItem = string.Equals(ControlsConfig.PresetIds[pi], "custom", StringComparison.OrdinalIgnoreCase);
                _ctrlPresetCombo.Items.Add(new ComboBoxItem
                {
                    Content = LauncherI18n.Tr(ControlsConfig.PresetLabels[pi]),
                    IsEnabled = !isCustomItem,
                    Visibility = isCustomItem ? Visibility.Collapsed : Visibility.Visible
                });
            }
            _ctrlPresetCombo.SelectionChanged += (s, e) =>
            {
                if (_syncingControlsUi || _ctrlPresetCombo.SelectedIndex < 0 || _ctrlPresetCombo.SelectedIndex >= ControlsConfig.PresetIds.Length) return;
                string pid = ControlsConfig.PresetIds[_ctrlPresetCombo.SelectedIndex];
                if (pid == "custom") return;
                var nextCfg = ControlsConfig.MakePreset(pid, _editingControls);
                if (_editingControls == null || !_editingControls.ContentEquals(nextCfg))
                {
                    _editingControls = nextCfg;
                    _controlsDirty = true;
                }
                RefreshControlsUi();
                UpdateDynamicHotkeysUi();
            };
            Grid.SetColumn(_ctrlPresetCombo, 1);
            presetRowGrid.Children.Add(_ctrlPresetCombo);

            _ctrlResetPresetBtn = new Button
            {
                Content = LauncherI18n.Tr("Reset to preset"),
                Style = actionBtnStyle,
                Height = 30,
                FontSize = 12,
                Margin = new Thickness(10, 0, 0, 0),
                ToolTip = LauncherI18n.Tr("Restore all bindings to the active preset defaults (or Classic if Custom).")
            };
            _i18nToolTips.Add(Tuple.Create((FrameworkElement)_ctrlResetPresetBtn, "Restore all bindings to the active preset defaults (or Classic if Custom)."));
            _ctrlResetPresetBtn.Click += (s, e) =>
            {
                string target = (_editingControls != null && !string.Equals(_editingControls.Preset, "custom", StringComparison.OrdinalIgnoreCase))
                    ? _editingControls.Preset
                    : "classic";
                var nextCfg = ControlsConfig.MakePreset(target, _editingControls);
                if (_editingControls == null || !_editingControls.ContentEquals(nextCfg))
                {
                    _editingControls = nextCfg;
                    _controlsDirty = true;
                }
                RefreshControlsUi();
                UpdateDynamicHotkeysUi();
            };
            Grid.SetColumn(_ctrlResetPresetBtn, 2);
            presetRowGrid.Children.Add(_ctrlResetPresetBtn);
            Grid.SetRow(presetRowGrid, 0);
            Grid.SetColumnSpan(presetRowGrid, 3);
            genGrid.Children.Add(presetRowGrid);

            // Row 1 Col 0: Mouse aiming
            var aimCol = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var aimLbl = new TextBlock
            {
                Text = LauncherI18n.Tr("Mouse aiming"),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0),
                ToolTip = LauncherI18n.Tr("Aim attacks and magic toward the mouse cursor in 3D gameplay.")
            };
            aimLbl.SetResourceReference(TextBlock.ForegroundProperty, "ThText");
            _i18nBlocks.Add(Tuple.Create(aimLbl, "Mouse aiming"));
            _i18nToolTips.Add(Tuple.Create((FrameworkElement)aimLbl, "Aim attacks and magic toward the mouse cursor in 3D gameplay."));
            DockPanel.SetDock(aimLbl, Dock.Left);
            aimCol.Children.Add(aimLbl);

            _ctrlMouseAimCombo = new ComboBox { Height = 28, FontSize = 12, ToolTip = LauncherI18n.Tr("Aim attacks and magic toward the mouse cursor in 3D gameplay.") };
            _i18nToolTips.Add(Tuple.Create((FrameworkElement)_ctrlMouseAimCombo, "Aim attacks and magic toward the mouse cursor in 3D gameplay."));
            AutomationProperties.SetName(_ctrlMouseAimCombo, "Mouse aiming");
            foreach (string lbl in ControlsConfig.MouseAimLabels)
                _ctrlMouseAimCombo.Items.Add(new ComboBoxItem { Content = LauncherI18n.Tr(lbl) });
            _ctrlMouseAimCombo.SelectionChanged += (s, e) =>
            {
                if (_syncingControlsUi || _ctrlMouseAimCombo.SelectedIndex < 0 || _ctrlMouseAimCombo.SelectedIndex >= ControlsConfig.MouseAimIds.Length) return;
                string nextAim = ControlsConfig.MouseAimIds[_ctrlMouseAimCombo.SelectedIndex];
                if (!string.Equals(_editingControls.MouseAimMode, nextAim, StringComparison.OrdinalIgnoreCase))
                {
                    _editingControls.MouseAimMode = nextAim;
                    _controlsDirty = true;
                }
                RefreshControlsUi();
            };
            aimCol.Children.Add(_ctrlMouseAimCombo);
            Grid.SetRow(aimCol, 1);
            Grid.SetColumn(aimCol, 0);
            genGrid.Children.Add(aimCol);

            // Row 1 Col 2: Walk modifier mode
            var walkCol = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var walkLbl = new TextBlock
            {
                Text = LauncherI18n.Tr("Walk modifier mode"),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0),
                ToolTip = LauncherI18n.Tr("Hold the Walk key to walk instead of running, or press once to toggle.")
            };
            walkLbl.SetResourceReference(TextBlock.ForegroundProperty, "ThText");
            _i18nBlocks.Add(Tuple.Create(walkLbl, "Walk modifier mode"));
            _i18nToolTips.Add(Tuple.Create((FrameworkElement)walkLbl, "Hold the Walk key to walk instead of running, or press once to toggle."));
            DockPanel.SetDock(walkLbl, Dock.Left);
            walkCol.Children.Add(walkLbl);

            _ctrlWalkModeCombo = new ComboBox { Height = 28, FontSize = 12, ToolTip = LauncherI18n.Tr("Hold the Walk key to walk instead of running, or press once to toggle.") };
            _i18nToolTips.Add(Tuple.Create((FrameworkElement)_ctrlWalkModeCombo, "Hold the Walk key to walk instead of running, or press once to toggle."));
            AutomationProperties.SetName(_ctrlWalkModeCombo, "Walk modifier mode");
            foreach (string lbl in ControlsConfig.WalkModeLabels)
                _ctrlWalkModeCombo.Items.Add(new ComboBoxItem { Content = LauncherI18n.Tr(lbl) });
            _ctrlWalkModeCombo.SelectionChanged += (s, e) =>
            {
                if (_syncingControlsUi || _ctrlWalkModeCombo.SelectedIndex < 0 || _ctrlWalkModeCombo.SelectedIndex >= ControlsConfig.WalkModeIds.Length) return;
                string nextWalk = ControlsConfig.WalkModeIds[_ctrlWalkModeCombo.SelectedIndex];
                if (!string.Equals(_editingControls.WalkMode, nextWalk, StringComparison.OrdinalIgnoreCase))
                {
                    _editingControls.WalkMode = nextWalk;
                    _controlsDirty = true;
                }
                UpdateSaveButtonDirtyState();
            };
            walkCol.Children.Add(_ctrlWalkModeCombo);
            Grid.SetRow(walkCol, 1);
            Grid.SetColumn(walkCol, 2);
            genGrid.Children.Add(walkCol);

            // Row 2 Col 0: Contextual menu mouse toggle
            var menuMouseCol = new DockPanel { ToolTip = LauncherI18n.Tr("Use left/right click to confirm or cancel inside in-game menus and dialogs.") };
            _i18nToolTips.Add(Tuple.Create((FrameworkElement)menuMouseCol, "Use left/right click to confirm or cancel inside in-game menus and dialogs."));
            _ctrlMenuMouseState = new TextBlock
            {
                Text = LauncherI18n.Tr("On"),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            };
            _ctrlMenuMouseToggle = new CheckBox { Style = toggleStyle };
            AutomationProperties.SetName(_ctrlMenuMouseToggle, "Contextual menu mouse");
            _ctrlMenuMouseToggle.Checked += (s, e) => { if (!_syncingControlsUi && !_editingControls.MenuMouse) { _editingControls.MenuMouse = true; _controlsDirty = true; RefreshControlsUi(); } };
            _ctrlMenuMouseToggle.Unchecked += (s, e) => { if (!_syncingControlsUi && _editingControls.MenuMouse) { _editingControls.MenuMouse = false; _controlsDirty = true; RefreshControlsUi(); } };
            var menuMouseRight = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            menuMouseRight.Children.Add(_ctrlMenuMouseState);
            menuMouseRight.Children.Add(_ctrlMenuMouseToggle);
            DockPanel.SetDock(menuMouseRight, Dock.Right);
            menuMouseCol.Children.Add(menuMouseRight);
            var menuMouseLbl = new TextBlock
            {
                Text = LauncherI18n.Tr("Contextual menu mouse"),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            menuMouseLbl.SetResourceReference(TextBlock.ForegroundProperty, "ThText");
            _i18nBlocks.Add(Tuple.Create(menuMouseLbl, "Contextual menu mouse"));
            menuMouseCol.Children.Add(menuMouseLbl);
            Grid.SetRow(menuMouseCol, 2);
            Grid.SetColumn(menuMouseCol, 0);
            genGrid.Children.Add(menuMouseCol);

            // Row 2 Col 2: Auto-hide cursor toggle
            var autoHideCol = new DockPanel { ToolTip = LauncherI18n.Tr("Automatically hide the mouse cursor when idle during gameplay or menus.") };
            _i18nToolTips.Add(Tuple.Create((FrameworkElement)autoHideCol, "Automatically hide the mouse cursor when idle during gameplay or menus."));
            _ctrlAutoHideState = new TextBlock
            {
                Text = LauncherI18n.Tr("On"),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            };
            _ctrlAutoHideToggle = new CheckBox { Style = toggleStyle };
            AutomationProperties.SetName(_ctrlAutoHideToggle, "Auto-hide cursor");
            _ctrlAutoHideToggle.Checked += (s, e) => { if (!_syncingControlsUi && !_editingControls.CursorAutoHide) { _editingControls.CursorAutoHide = true; _controlsDirty = true; RefreshControlsUi(); } };
            _ctrlAutoHideToggle.Unchecked += (s, e) => { if (!_syncingControlsUi && _editingControls.CursorAutoHide) { _editingControls.CursorAutoHide = false; _controlsDirty = true; RefreshControlsUi(); } };
            var autoHideRight = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            autoHideRight.Children.Add(_ctrlAutoHideState);
            autoHideRight.Children.Add(_ctrlAutoHideToggle);
            DockPanel.SetDock(autoHideRight, Dock.Right);
            autoHideCol.Children.Add(autoHideRight);
            var autoHideLbl = new TextBlock
            {
                Text = LauncherI18n.Tr("Auto-hide cursor"),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            autoHideLbl.SetResourceReference(TextBlock.ForegroundProperty, "ThText");
            _i18nBlocks.Add(Tuple.Create(autoHideLbl, "Auto-hide cursor"));
            autoHideCol.Children.Add(autoHideLbl);
            Grid.SetRow(autoHideCol, 2);
            Grid.SetColumn(autoHideCol, 2);
            genGrid.Children.Add(autoHideCol);

            _controlsGeneralHost.Children.Add(genGrid);

            // Grouped binding tables
            bool firstGroup = true;
            string currentSection = "";
            foreach (var row in ControlsConfig.UiRows)
            {
                bool startsSection = !string.IsNullOrEmpty(row.Section);
                if (startsSection)
                {
                    currentSection = row.Section;
                    var hdrGrid = new Grid { Margin = new Thickness(0, firstGroup ? 2 : 14, 0, 6) };
                    hdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    hdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(116) });
                    hdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
                    hdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(116) });

                    var secLbl = new TextBlock
                    {
                        Text = LauncherI18n.Tr(row.Section),
                        FontSize = 11,
                        FontWeight = FontWeights.Bold,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    secLbl.SetResourceReference(TextBlock.ForegroundProperty, "ThAccentGold");
                    _i18nBlocks.Add(Tuple.Create(secLbl, row.Section));
                    Grid.SetColumn(secLbl, 0);
                    hdrGrid.Children.Add(secLbl);

                    var s1Lbl = new TextBlock
                    {
                        Text = LauncherI18n.Tr("Slot 1"),
                        FontSize = 10.5,
                        FontWeight = FontWeights.SemiBold,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    s1Lbl.SetResourceReference(TextBlock.ForegroundProperty, "ThMuted");
                    _i18nBlocks.Add(Tuple.Create(s1Lbl, "Slot 1"));
                    Grid.SetColumn(s1Lbl, 1);
                    hdrGrid.Children.Add(s1Lbl);

                    var s2Lbl = new TextBlock
                    {
                        Text = LauncherI18n.Tr("Slot 2"),
                        FontSize = 10.5,
                        FontWeight = FontWeights.SemiBold,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    s2Lbl.SetResourceReference(TextBlock.ForegroundProperty, "ThMuted");
                    _i18nBlocks.Add(Tuple.Create(s2Lbl, "Slot 2"));
                    Grid.SetColumn(s2Lbl, 3);
                    hdrGrid.Children.Add(s2Lbl);

                    _ctrlSectionHeaders[currentSection] = hdrGrid;
                    _controlsBindingsHost.Children.Add(hdrGrid);
                    firstGroup = false;
                }

                var border = new Border
                {
                    BorderThickness = new Thickness(0, startsSection ? 1 : 0, 0, 1),
                    Padding = new Thickness(2, 6, 2, 6)
                };
                border.SetResourceReference(Border.BorderBrushProperty, "ThHairline");

                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(116) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(116) });

                var textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
                var titleTb = new TextBlock
                {
                    Text = LauncherI18n.Tr(row.Label),
                    FontSize = 13.5,
                    FontWeight = FontWeights.SemiBold
                };
                titleTb.SetResourceReference(TextBlock.ForegroundProperty, "ThText");
                _i18nBlocks.Add(Tuple.Create(titleTb, row.Label));
                textStack.Children.Add(titleTb);

                var descTb = new TextBlock
                {
                    Text = LauncherI18n.Tr(row.Description),
                    FontSize = 11,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 1.5, 0, 0)
                };
                descTb.SetResourceReference(TextBlock.ForegroundProperty, "ThMuted");
                _i18nBlocks.Add(Tuple.Create(descTb, row.Description));
                textStack.Children.Add(descTb);
                Grid.SetColumn(textStack, 0);
                grid.Children.Add(textStack);

                var btn0 = new Button { Style = slotBtnStyle, Content = "\u2014", VerticalAlignment = VerticalAlignment.Center };
                var btn1 = new Button { Style = slotBtnStyle, Content = "\u2014", VerticalAlignment = VerticalAlignment.Center };
                AutomationProperties.SetName(btn0, row.Label + " Slot 1");
                AutomationProperties.SetName(btn1, row.Label + " Slot 2");

                var capturedRow = row;
                btn0.Click += (s, e) => StartBindingCapture(capturedRow.IsHotkey, capturedRow.Key, capturedRow.Label, 0);
                btn1.Click += (s, e) => StartBindingCapture(capturedRow.IsHotkey, capturedRow.Key, capturedRow.Label, 1);
                btn0.MouseRightButtonUp += (s, e) => { ClearBindingSlot(capturedRow.IsHotkey, capturedRow.Key, 0); e.Handled = true; };
                btn1.MouseRightButtonUp += (s, e) => { ClearBindingSlot(capturedRow.IsHotkey, capturedRow.Key, 1); e.Handled = true; };

                Grid.SetColumn(btn0, 1);
                Grid.SetColumn(btn1, 3);
                grid.Children.Add(btn0);
                grid.Children.Add(btn1);

                string mapKey = (row.IsHotkey ? "H:" : "A:") + row.Key;
                _ctrlSlotButtons[mapKey] = new[] { btn0, btn1 };
                _ctrlRowBorders[mapKey] = border;
                _ctrlFilterRows.Add(Tuple.Create(row, border, currentSection));

                border.Child = grid;
                _controlsBindingsHost.Children.Add(border);
            }

            // Gamepad Settings card & 16-button table
            if (_controlsGamepadHost != null && _controlsGamepadBindingsHost != null)
            {
                AddSectionHeader(_controlsGamepadHost, "GAMEPAD SETTINGS", true);
                var gpRowGrid = new Grid();
                gpRowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                gpRowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                gpRowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var trigLbl = new TextBlock
                {
                    Text = LauncherI18n.Tr("Trigger threshold"),
                    FontSize = 12.5,
                    FontWeight = FontWeights.SemiBold,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 10, 0),
                    ToolTip = LauncherI18n.Tr("Minimum analog trigger pull required to register L2 / R2.")
                };
                trigLbl.SetResourceReference(TextBlock.ForegroundProperty, "ThText");
                _i18nBlocks.Add(Tuple.Create(trigLbl, "Trigger threshold"));
                _i18nToolTips.Add(Tuple.Create((FrameworkElement)trigLbl, "Minimum analog trigger pull required to register L2 / R2."));
                Grid.SetColumn(trigLbl, 0);
                gpRowGrid.Children.Add(trigLbl);

                _ctrlGpTriggerCombo = new ComboBox
                {
                    Height = 30,
                    FontSize = 12.5,
                    ToolTip = LauncherI18n.Tr("Minimum analog trigger pull required to register L2 / R2.")
                };
                _i18nToolTips.Add(Tuple.Create((FrameworkElement)_ctrlGpTriggerCombo, "Minimum analog trigger pull required to register L2 / R2."));
                AutomationProperties.SetName(_ctrlGpTriggerCombo, "Trigger threshold");
                for (int ti = 0; ti < ControlsConfig.TriggerThresholdLabels.Length; ti++)
                {
                    string tLbl = (ti == 3)
                        ? LauncherI18n.Tr("25% (Default)")
                        : ControlsConfig.TriggerThresholdLabels[ti];
                    _ctrlGpTriggerCombo.Items.Add(new ComboBoxItem { Content = tLbl });
                }
                _ctrlGpTriggerCombo.SelectionChanged += (s, e) =>
                {
                    if (_syncingControlsUi || _editingControls == null) return;
                    int idx = _ctrlGpTriggerCombo.SelectedIndex;
                    if (idx < 0 || idx >= ControlsConfig.TriggerThresholdValues.Length) return;
                    int nextVal = ControlsConfig.TriggerThresholdValues[idx];
                    if (_editingControls.GamepadTriggerThreshold != nextVal)
                    {
                        _editingControls.GamepadTriggerThreshold = nextVal;
                        _controlsDirty = true;
                        UpdateSaveButtonDirtyState();
                    }
                };
                Grid.SetColumn(_ctrlGpTriggerCombo, 1);
                gpRowGrid.Children.Add(_ctrlGpTriggerCombo);

                _ctrlGpResetBtn = new Button
                {
                    Content = LauncherI18n.Tr("Reset gamepad"),
                    Style = actionBtnStyle,
                    Height = 30,
                    FontSize = 12,
                    Margin = new Thickness(10, 0, 0, 0),
                    ToolTip = LauncherI18n.Tr("Restore all gamepad button bindings and trigger threshold to defaults.")
                };
                _i18nToolTips.Add(Tuple.Create((FrameworkElement)_ctrlGpResetBtn, "Restore all gamepad button bindings and trigger threshold to defaults."));
                _ctrlGpResetBtn.Click += (s, e) =>
                {
                    if (_editingControls == null) return;
                    var before = _editingControls.Clone();
                    _editingControls.ResetGamepadDefaults();
                    if (!_editingControls.ContentEquals(before))
                        _controlsDirty = true;
                    RefreshControlsUi();
                };
                Grid.SetColumn(_ctrlGpResetBtn, 2);
                gpRowGrid.Children.Add(_ctrlGpResetBtn);
                _controlsGamepadHost.Children.Add(gpRowGrid);

                // GAMEPAD BUTTONS section header
                var gpHdr = new Grid { Margin = new Thickness(0, 2, 0, 6) };
                gpHdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                gpHdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(136) });
                gpHdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
                gpHdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(136) });

                var gpSecLbl = new TextBlock
                {
                    Text = LauncherI18n.Tr("GAMEPAD BUTTONS"),
                    FontSize = 11,
                    FontWeight = FontWeights.Bold,
                    VerticalAlignment = VerticalAlignment.Center
                };
                gpSecLbl.SetResourceReference(TextBlock.ForegroundProperty, "ThAccentGold");
                _i18nBlocks.Add(Tuple.Create(gpSecLbl, "GAMEPAD BUTTONS"));
                Grid.SetColumn(gpSecLbl, 0);
                gpHdr.Children.Add(gpSecLbl);

                var gpS1Lbl = new TextBlock
                {
                    Text = LauncherI18n.Tr("Slot 1"),
                    FontSize = 10.5,
                    FontWeight = FontWeights.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                gpS1Lbl.SetResourceReference(TextBlock.ForegroundProperty, "ThMuted");
                _i18nBlocks.Add(Tuple.Create(gpS1Lbl, "Slot 1"));
                Grid.SetColumn(gpS1Lbl, 1);
                gpHdr.Children.Add(gpS1Lbl);

                var gpS2Lbl = new TextBlock
                {
                    Text = LauncherI18n.Tr("Slot 2"),
                    FontSize = 10.5,
                    FontWeight = FontWeights.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                gpS2Lbl.SetResourceReference(TextBlock.ForegroundProperty, "ThMuted");
                _i18nBlocks.Add(Tuple.Create(gpS2Lbl, "Slot 2"));
                Grid.SetColumn(gpS2Lbl, 3);
                gpHdr.Children.Add(gpS2Lbl);

                _controlsGamepadBindingsHost.Children.Add(gpHdr);

                bool gpFirstRow = true;
                foreach (var gpRow in ControlsConfig.GamepadUiRows)
                {
                    var border = new Border
                    {
                        BorderThickness = new Thickness(0, gpFirstRow ? 1 : 0, 0, 1),
                        Padding = new Thickness(2, 6, 2, 6)
                    };
                    border.SetResourceReference(Border.BorderBrushProperty, "ThHairline");
                    gpFirstRow = false;

                    var grid = new Grid();
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(136) });
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(136) });

                    var textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
                    var titleTb = new TextBlock
                    {
                        Text = LauncherI18n.Tr(gpRow.Label),
                        FontSize = 13.5,
                        FontWeight = FontWeights.SemiBold
                    };
                    titleTb.SetResourceReference(TextBlock.ForegroundProperty, "ThText");
                    _i18nBlocks.Add(Tuple.Create(titleTb, gpRow.Label));
                    textStack.Children.Add(titleTb);

                    var descTb = new TextBlock
                    {
                        Text = LauncherI18n.Tr(gpRow.Description),
                        FontSize = 11,
                        TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(0, 1.5, 0, 0)
                    };
                    descTb.SetResourceReference(TextBlock.ForegroundProperty, "ThMuted");
                    _i18nBlocks.Add(Tuple.Create(descTb, gpRow.Description));
                    textStack.Children.Add(descTb);
                    Grid.SetColumn(textStack, 0);
                    grid.Children.Add(textStack);

                    var combos = new ComboBox[2];
                    for (int s = 0; s < 2; s++)
                    {
                        var cb = new ComboBox
                        {
                            Height = 28,
                            FontSize = 12,
                            VerticalAlignment = VerticalAlignment.Center
                        };
                        AutomationProperties.SetName(cb, gpRow.Label + " Gamepad Slot " + (s + 1));
                        for (int ti = 0; ti < ControlsConfig.GamepadTokens.Length; ti++)
                            cb.Items.Add(new ComboBoxItem { Content = ControlsConfig.GamepadTokens[ti].Label });

                        string capturedKey = gpRow.Key;
                        int capturedSlot = s;
                        cb.SelectionChanged += (sender, args) =>
                        {
                            if (_syncingControlsUi || _editingControls == null) return;
                            int selIdx = cb.SelectedIndex;
                            if (selIdx < 0 || selIdx >= ControlsConfig.GamepadTokens.Length) return;
                            string tok = ControlsConfig.GamepadTokens[selIdx].Token;
                            if (_editingControls.SetGamepadBinding(capturedKey, capturedSlot, tok))
                            {
                                _controlsDirty = true;
                                RefreshControlsUi();
                            }
                        };
                        cb.PreviewMouseRightButtonUp += (sender, args) =>
                        {
                            if (_editingControls == null) return;
                            if (_editingControls.SetGamepadBinding(capturedKey, capturedSlot, ""))
                            {
                                _controlsDirty = true;
                                RefreshControlsUi();
                            }
                            args.Handled = true;
                        };

                        combos[s] = cb;
                        Grid.SetColumn(cb, s == 0 ? 1 : 3);
                        grid.Children.Add(cb);
                    }

                    _ctrlGpSlotCombos[gpRow.Key] = combos;
                    _ctrlGpRowBorders[gpRow.Key] = border;
                    border.Child = grid;
                    _controlsGamepadBindingsHost.Children.Add(border);
                }
            }
            SetControlsMode(_controlsMode);
        }

        private void ApplyControlsModeVisuals()
        {
            if (_controlsModeKbmBtn == null || _controlsModeGamepadBtn == null) return;
            bool kbmActive = (_controlsMode == 0);
            if (_isDarkTheme)
            {
                _controlsModeKbmBtn.Background = kbmActive ? BrushFromHex("#FAF6EE") : Brushes.Transparent;
                _controlsModeKbmBtn.Foreground = BrushFromHex(kbmActive ? "#121822" : "#A6B2C3");
                _controlsModeGamepadBtn.Background = !kbmActive ? BrushFromHex("#FAF6EE") : Brushes.Transparent;
                _controlsModeGamepadBtn.Foreground = BrushFromHex(!kbmActive ? "#121822" : "#A6B2C3");
            }
            else
            {
                _controlsModeKbmBtn.Background = kbmActive ? BrushFromHex("#1D2F45") : Brushes.Transparent;
                _controlsModeKbmBtn.Foreground = BrushFromHex(kbmActive ? "#FAF7F0" : "#3D4959");
                _controlsModeGamepadBtn.Background = !kbmActive ? BrushFromHex("#1D2F45") : Brushes.Transparent;
                _controlsModeGamepadBtn.Foreground = BrushFromHex(!kbmActive ? "#FAF7F0" : "#3D4959");
            }
        }

        private void SetControlsMode(int mode)
        {
            _controlsMode = (mode == 1) ? 1 : 0;
            bool isGp = (_controlsMode == 1);
            if (_controlsGeneralCard != null) _controlsGeneralCard.Visibility = isGp ? Visibility.Collapsed : Visibility.Visible;
            if (_controlsGamepadCard != null) _controlsGamepadCard.Visibility = isGp ? Visibility.Visible : Visibility.Collapsed;
            if (_controlsFilterRow != null) _controlsFilterRow.Visibility = isGp ? Visibility.Collapsed : Visibility.Visible;
            if (_controlsBindingsHost != null) _controlsBindingsHost.Visibility = isGp ? Visibility.Collapsed : Visibility.Visible;
            if (_controlsGamepadBindingsHost != null) _controlsGamepadBindingsHost.Visibility = isGp ? Visibility.Visible : Visibility.Collapsed;
            if (_controlsBindingsScroll != null) _controlsBindingsScroll.ScrollToTop();
            ApplyControlsModeVisuals();
            RefreshControlsUi();
        }

        private void ClearBindingSlot(bool isHotkey, string key, int slot)
        {
            if (_editingControls == null) return;
            if (_editingControls.SetBinding(isHotkey, key, slot, ControlsBinding.None()))
            {
                _controlsDirty = true;
                RefreshControlsUi();
                UpdateDynamicHotkeysUi();
            }
        }

        private void ApplyControlsSearchFilter()
        {
            string q = (_controlsSearchBox != null ? (_controlsSearchBox.Text ?? "") : "").Trim();
            if (_controlsSearchPlaceholder != null)
                _controlsSearchPlaceholder.Visibility = string.IsNullOrEmpty(q) ? Visibility.Visible : Visibility.Collapsed;
            if (_controlsSearchClearBtn != null)
                _controlsSearchClearBtn.Visibility = string.IsNullOrEmpty(q) ? Visibility.Collapsed : Visibility.Visible;

            var sectionHasVisible = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in _ctrlFilterRows)
            {
                var row = entry.Item1;
                var border = entry.Item2;
                string sec = entry.Item3;
                bool match = string.IsNullOrEmpty(q);
                if (!match)
                {
                    string lbl = LauncherI18n.Tr(row.Label);
                    string desc = LauncherI18n.Tr(row.Description);
                    match = row.Label.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 ||
                            lbl.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 ||
                            desc.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;
                    if (!match && _editingControls != null)
                    {
                        var pair = row.IsHotkey ? _editingControls.Hotkeys[row.Key] : _editingControls.Actions[row.Key];
                        for (int s = 0; s < 2 && !match; s++)
                        {
                            if (pair != null && s < pair.Length && pair[s] != null && !pair[s].IsNone)
                            {
                                string disp = pair[s].FormatDisplay();
                                if (disp.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) match = true;
                            }
                        }
                    }
                }
                border.Visibility = match ? Visibility.Visible : Visibility.Collapsed;
                if (match) sectionHasVisible.Add(sec);
            }
            foreach (var kv in _ctrlSectionHeaders)
                kv.Value.Visibility = sectionHasVisible.Contains(kv.Key) ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ScrollControlsElementToTop(FrameworkElement target)
        {
            if (target == null || _controlsBindingsScroll == null) return;
            _window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                if (target == null || _controlsBindingsScroll == null || target.Visibility != Visibility.Visible) return;
                try
                {
                    _controlsBindingsScroll.UpdateLayout();
                    var content = _controlsBindingsScroll.Content as Visual;
                    if (content != null && target.IsDescendantOf(content))
                    {
                        Point pt = target.TransformToAncestor(content).Transform(new Point(0, 0));
                        _controlsBindingsScroll.ScrollToVerticalOffset(Math.Max(0, pt.Y - 8));
                        return;
                    }
                }
                catch { }
                target.BringIntoView();
            }));
        }

        private void JumpToControlsSection(string sectionKey)
        {
            if (_controlsSearchBox != null && !string.IsNullOrEmpty(_controlsSearchBox.Text))
                _controlsSearchBox.Text = "";
            FrameworkElement hdr;
            if (_ctrlSectionHeaders.TryGetValue(sectionKey, out hdr) && hdr != null)
                ScrollControlsElementToTop(hdr);
        }

        private void ScrollToFirstConflict()
        {
            if (string.IsNullOrEmpty(_firstConflictMapKey)) return;
            Border target = null;
            if (_firstConflictIsGamepad)
            {
                if (_controlsMode != 1)
                    SetControlsMode(1);
                _ctrlGpRowBorders.TryGetValue(_firstConflictMapKey, out target);
            }
            else
            {
                if (_controlsMode != 0)
                    SetControlsMode(0);
                if (_controlsSearchBox != null && !string.IsNullOrEmpty(_controlsSearchBox.Text))
                    _controlsSearchBox.Text = "";
                _ctrlRowBorders.TryGetValue(_firstConflictMapKey, out target);
            }
            if (target == null) return;
            ScrollControlsElementToTop(target);
            if (_highlightedConflictBorder != null)
                _highlightedConflictBorder.ClearValue(Border.BackgroundProperty);
            _highlightedConflictBorder = target;
            target.Background = BrushFromHex(_isDarkTheme ? "#352814" : "#FFF1D6");
            if (_conflictHighlightTimer == null)
            {
                _conflictHighlightTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(950) };
                _conflictHighlightTimer.Tick += (s, e) =>
                {
                    _conflictHighlightTimer.Stop();
                    if (_highlightedConflictBorder != null)
                    {
                        _highlightedConflictBorder.ClearValue(Border.BackgroundProperty);
                        _highlightedConflictBorder = null;
                    }
                };
            }
            _conflictHighlightTimer.Stop();
            _conflictHighlightTimer.Start();
        }

        private void RefreshControlsUi()
        {
            if (_ctrlPresetCombo == null || _editingControls == null) return;
            _syncingControlsUi = true;
            try
            {
                string normPreset = ControlsConfig.NormalizePreset(_editingControls.Preset);
                int customIdx = Array.IndexOf(ControlsConfig.PresetIds, "custom");
                if (customIdx >= 0 && customIdx < _ctrlPresetCombo.Items.Count)
                {
                    var customItem = _ctrlPresetCombo.Items[customIdx] as ComboBoxItem;
                    if (customItem != null)
                    {
                        customItem.IsEnabled = false;
                        customItem.Visibility = string.Equals(normPreset, "custom", StringComparison.OrdinalIgnoreCase)
                            ? Visibility.Visible
                            : Visibility.Collapsed;
                    }
                }
                int pIdx = Array.IndexOf(ControlsConfig.PresetIds, normPreset);
                _ctrlPresetCombo.SelectedIndex = pIdx >= 0 ? pIdx : 0;

                int aIdx = Array.IndexOf(ControlsConfig.MouseAimIds, ControlsConfig.NormalizeMouseAim(_editingControls.MouseAimMode));
                _ctrlMouseAimCombo.SelectedIndex = aIdx >= 0 ? aIdx : 0;

                int wIdx = string.Equals(_editingControls.WalkMode, "toggle", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
                _ctrlWalkModeCombo.SelectedIndex = wIdx;

                _ctrlMenuMouseToggle.IsChecked = _editingControls.MenuMouse;
                _ctrlMenuMouseState.Text = LauncherI18n.Tr(_editingControls.MenuMouse ? "On" : "Off");
                _ctrlMenuMouseState.Foreground = BrushFromHex(_isDarkTheme
                    ? (_editingControls.MenuMouse ? "#F5DFB0" : "#8491A3")
                    : (_editingControls.MenuMouse ? "#182230" : "#7B7265"));

                _ctrlAutoHideToggle.IsChecked = _editingControls.CursorAutoHide;
                _ctrlAutoHideState.Text = LauncherI18n.Tr(_editingControls.CursorAutoHide ? "On" : "Off");
                _ctrlAutoHideState.Foreground = BrushFromHex(_isDarkTheme
                    ? (_editingControls.CursorAutoHide ? "#F5DFB0" : "#8491A3")
                    : (_editingControls.CursorAutoHide ? "#182230" : "#7B7265"));

                if (_ctrlGpTriggerCombo != null)
                {
                    int tIdx = ControlsConfig.NearestTriggerThresholdIndex(_editingControls.GamepadTriggerThreshold);
                    _ctrlGpTriggerCombo.SelectedIndex = tIdx;
                }
                foreach (var gpRow in ControlsConfig.GamepadUiRows)
                {
                    ComboBox[] cbs;
                    if (!_ctrlGpSlotCombos.TryGetValue(gpRow.Key, out cbs)) continue;
                    string[] pair;
                    _editingControls.GamepadButtons.TryGetValue(gpRow.Key, out pair);
                    for (int s = 0; s < 2; s++)
                    {
                        string tok = (pair != null && s < pair.Length) ? (pair[s] ?? "") : "";
                        cbs[s].SelectedIndex = ControlsConfig.GamepadTokenIndex(tok);
                    }
                }
            }
            finally
            {
                _syncingControlsUi = false;
            }

            ApplyControlsModeVisuals();

            var conflicts = _editingControls.FindConflicts();
            var gpConflicts = _editingControls.FindGamepadConflicts();
            bool r1SelectWarn = _editingControls.HasR1SelectMenuComboConflict();
            bool gpR1SelectWarn = _editingControls.HasGamepadR1SelectConflict();

            Brush amberBg = BrushFromHex(_isDarkTheme ? "#352814" : "#FFF1D6");
            Brush amberBorder = BrushFromHex(_isDarkTheme ? "#E0A43B" : "#C8841D");
            Brush amberFg = BrushFromHex(_isDarkTheme ? "#FAD88A" : "#7A4C07");

            foreach (var row in ControlsConfig.UiRows)
            {
                string mapKey = (row.IsHotkey ? "H:" : "A:") + row.Key;
                Button[] btns;
                if (!_ctrlSlotButtons.TryGetValue(mapKey, out btns)) continue;
                var pair = row.IsHotkey ? _editingControls.Hotkeys[row.Key] : _editingControls.Actions[row.Key];
                for (int s = 0; s < 2; s++)
                {
                    var binding = (pair != null && s < pair.Length) ? pair[s] : ControlsBinding.None();
                    string disp = (binding != null && !binding.IsNone) ? binding.FormatDisplay() : "";
                    bool empty = string.IsNullOrEmpty(disp);
                    btns[s].Content = empty ? "\u2014" : disp;

                    // Check conflict on this exact slot
                    ControlsConflict hit = null;
                    foreach (var c in conflicts)
                    {
                        if ((c.FirstIsHotkey == row.IsHotkey && string.Equals(c.FirstKey, row.Key, StringComparison.OrdinalIgnoreCase) && c.FirstSlot == s) ||
                            (c.SecondIsHotkey == row.IsHotkey && string.Equals(c.SecondKey, row.Key, StringComparison.OrdinalIgnoreCase) && c.SecondSlot == s))
                        {
                            hit = c;
                            break;
                        }
                    }

                    if (hit != null)
                    {
                        bool otherIsHk = (hit.FirstIsHotkey == row.IsHotkey && string.Equals(hit.FirstKey, row.Key, StringComparison.OrdinalIgnoreCase) && hit.FirstSlot == s)
                            ? hit.SecondIsHotkey : hit.FirstIsHotkey;
                        string otherKey = (hit.FirstIsHotkey == row.IsHotkey && string.Equals(hit.FirstKey, row.Key, StringComparison.OrdinalIgnoreCase) && hit.FirstSlot == s)
                            ? hit.SecondKey : hit.FirstKey;
                        string otherLabel = LauncherI18n.Tr(ControlsConfig.GetRowLabel(otherIsHk, otherKey));

                        btns[s].Background = amberBg;
                        btns[s].BorderBrush = amberBorder;
                        btns[s].BorderThickness = new Thickness(1.5);
                        btns[s].Foreground = amberFg;
                        btns[s].ToolTip = string.Format(LauncherI18n.Tr("Conflict: {0} is also bound to {1}"), disp, otherLabel);
                    }
                    else
                    {
                        btns[s].ClearValue(Button.BackgroundProperty);
                        btns[s].ClearValue(Button.BorderBrushProperty);
                        btns[s].BorderThickness = new Thickness(1);
                        if (empty)
                            btns[s].SetResourceReference(Button.ForegroundProperty, "ThMuted");
                        else
                            btns[s].ClearValue(Button.ForegroundProperty);
                        btns[s].ToolTip = empty ? null : LauncherI18n.Tr("Right-click to clear");
                    }
                }
            }

            // Update gamepad slot ComboBox conflict styling & right-click tooltips
            foreach (var gpRow in ControlsConfig.GamepadUiRows)
            {
                ComboBox[] cbs;
                if (!_ctrlGpSlotCombos.TryGetValue(gpRow.Key, out cbs)) continue;
                string[] pair;
                _editingControls.GamepadButtons.TryGetValue(gpRow.Key, out pair);
                for (int s = 0; s < 2; s++)
                {
                    string tok = (pair != null && s < pair.Length) ? (pair[s] ?? "") : "";
                    bool empty = string.IsNullOrEmpty(tok);
                    GamepadConflict gpHit = null;
                    foreach (var c in gpConflicts)
                    {
                        if ((string.Equals(c.FirstKey, gpRow.Key, StringComparison.OrdinalIgnoreCase) && c.FirstSlot == s) ||
                            (string.Equals(c.SecondKey, gpRow.Key, StringComparison.OrdinalIgnoreCase) && c.SecondSlot == s))
                        {
                            gpHit = c;
                            break;
                        }
                    }
                    if (gpHit != null)
                    {
                        string otherKey = (string.Equals(gpHit.FirstKey, gpRow.Key, StringComparison.OrdinalIgnoreCase) && gpHit.FirstSlot == s)
                            ? gpHit.SecondKey : gpHit.FirstKey;
                        string otherLabel = LauncherI18n.Tr(ControlsConfig.GetRowLabel(false, otherKey));
                        string tokLabel = ControlsConfig.FormatGamepadTokenLabel(tok);
                        cbs[s].Background = amberBg;
                        cbs[s].BorderBrush = amberBorder;
                        cbs[s].BorderThickness = new Thickness(1.5);
                        cbs[s].Foreground = amberFg;
                        cbs[s].ToolTip = string.Format(LauncherI18n.Tr("Conflict: {0} is also bound to {1}"), tokLabel, otherLabel);
                    }
                    else
                    {
                        cbs[s].ClearValue(ComboBox.BackgroundProperty);
                        cbs[s].ClearValue(ComboBox.BorderBrushProperty);
                        cbs[s].BorderThickness = new Thickness(1);
                        if (empty)
                            cbs[s].SetResourceReference(ComboBox.ForegroundProperty, "ThMuted");
                        else
                            cbs[s].ClearValue(ComboBox.ForegroundProperty);
                        cbs[s].ToolTip = empty ? null : LauncherI18n.Tr("Right-click to clear");
                    }
                }
            }

            _firstConflictMapKey = null;
            _firstConflictIsGamepad = false;
            if (_controlsConflictBanner != null && _controlsConflictText != null)
            {
                bool showGpFirst = (_controlsMode == 1 && (gpConflicts.Count > 0 || gpR1SelectWarn)) ||
                                   (conflicts.Count == 0 && gpConflicts.Count > 0);
                if (conflicts.Count > 0 || gpConflicts.Count > 0 || r1SelectWarn)
                {
                    _controlsConflictBanner.Background = amberBg;
                    _controlsConflictBanner.BorderBrush = amberBorder;
                    _controlsConflictText.Foreground = amberFg;
                    var msgs = new List<string>();
                    if (showGpFirst && gpConflicts.Count > 0)
                    {
                        var first = gpConflicts[0];
                        _firstConflictMapKey = first.FirstKey;
                        _firstConflictIsGamepad = true;
                        string firstDisp = ControlsConfig.FormatGamepadTokenLabel(first.Token);
                        string l1 = LauncherI18n.Tr(ControlsConfig.GetRowLabel(false, first.FirstKey));
                        string l2 = LauncherI18n.Tr(ControlsConfig.GetRowLabel(false, first.SecondKey));
                        string line = string.Format(LauncherI18n.Tr("Conflict: {0} is also bound to {1}"), firstDisp, l2) + " (" + l1 + ")";
                        if (gpConflicts.Count > 1)
                            line += "  [+" + (gpConflicts.Count - 1) + "]";
                        msgs.Add(line);
                    }
                    else if (conflicts.Count > 0)
                    {
                        var first = conflicts[0];
                        _firstConflictMapKey = (first.FirstIsHotkey ? "H:" : "A:") + first.FirstKey;
                        _firstConflictIsGamepad = false;
                        string firstDisp = first.Input != null ? first.Input.FormatDisplay() : "";
                        string l1 = LauncherI18n.Tr(ControlsConfig.GetRowLabel(first.FirstIsHotkey, first.FirstKey));
                        string l2 = LauncherI18n.Tr(ControlsConfig.GetRowLabel(first.SecondIsHotkey, first.SecondKey));
                        string line = string.Format(LauncherI18n.Tr("Conflict: {0} is also bound to {1}"), firstDisp, l2) + " (" + l1 + ")";
                        if (conflicts.Count > 1)
                            line += "  [+" + (conflicts.Count - 1) + "]";
                        msgs.Add(line);
                    }
                    else if (r1SelectWarn)
                    {
                        if (gpR1SelectWarn)
                        {
                            string[] gpR1;
                            _editingControls.GamepadButtons.TryGetValue("r1", out gpR1);
                            bool hasR1 = gpR1 != null && (!string.IsNullOrEmpty(gpR1[0]) || (gpR1.Length > 1 && !string.IsNullOrEmpty(gpR1[1])));
                            _firstConflictMapKey = hasR1 ? "select" : "r1";
                            _firstConflictIsGamepad = true;
                        }
                        else
                        {
                            _firstConflictMapKey = "H:host_menu";
                            _firstConflictIsGamepad = false;
                        }
                    }
                    if (r1SelectWarn)
                        msgs.Add(LauncherI18n.Tr("Warning: conflicts with the R1+Select menu shortcut."));
                    _controlsConflictText.Text = string.Join("\n", msgs.ToArray());
                    _controlsConflictBanner.ToolTip = LauncherI18n.Tr("Click to jump to the conflicting binding");
                    _controlsConflictBanner.Visibility = Visibility.Visible;
                }
                else
                {
                    _controlsConflictBanner.Visibility = Visibility.Collapsed;
                }
            }
            UpdateSaveButtonDirtyState();
        }

        private void StartBindingCapture(bool isHotkey, string key, string labelKey, int slot)
        {
            if (_bindingCapturePanel == null) return;
            _captureActive = true;
            _captureIsHotkey = isHotkey;
            _captureKey = key;
            _captureSlot = slot;
            _captureArmedAtUtc = DateTime.UtcNow.AddMilliseconds(90);

            if (_captureKicker != null)
                _captureKicker.Text = LauncherI18n.Tr(isHotkey ? "HOTKEYS" : "Controls").ToUpperInvariant();
            if (_captureTitle != null)
                _captureTitle.Text = LauncherI18n.Tr(labelKey) + "  \u2014  " + LauncherI18n.Tr(slot == 0 ? "Slot 1" : "Slot 2");
            if (_capturePrompt != null)
                _capturePrompt.Text = LauncherI18n.Tr(isHotkey
                    ? "Press key or chord (Ctrl/Alt/Shift + key)..."
                    : "Press any key or mouse button...");
            if (_captureHint != null)
                _captureHint.Text = LauncherI18n.Tr("Esc \u2014 cancel   \u00B7   Backspace \u2014 clear");

            _bindingCapturePanel.Visibility = Visibility.Visible;
            _window.Focus();
        }

        private void EndBindingCapture()
        {
            _captureActive = false;
            if (_bindingCapturePanel != null)
                _bindingCapturePanel.Visibility = Visibility.Collapsed;
        }

        private void CommitCapturedBinding(ControlsBinding binding)
        {
            if (!_captureActive || _editingControls == null) return;
            if (_editingControls.SetBinding(_captureIsHotkey, _captureKey, _captureSlot, binding))
                _controlsDirty = true;
            EndBindingCapture();
            RefreshControlsUi();
            UpdateDynamicHotkeysUi();
        }

        private static bool IsSyntheticAltGrLeftControl(int vk, bool extended)
        {
            const int vkControl = 0x11;
            const int vkMenu = 0x12;
            const uint wmKeyDown = 0x0100;
            const uint wmSysKeyDown = 0x0104;
            const uint wmKeyFirst = 0x0100;
            const uint wmKeyLast = 0x0109;
            const uint pmNoRemove = 0x0000;
            if (vk != vkControl || extended) return false;
            NativeMethods.MSG nextMsg;
            uint msgTime = NativeMethods.GetMessageTime();
            if (NativeMethods.PeekMessageW(out nextMsg, IntPtr.Zero, wmKeyFirst, wmKeyLast, pmNoRemove))
            {
                if ((nextMsg.message == wmKeyDown || nextMsg.message == wmSysKeyDown) &&
                    (nextMsg.wParam.ToInt32() & 0xFFFF) == vkMenu &&
                    ((nextMsg.lParam.ToInt64() >> 24) & 1L) != 0L &&
                    nextMsg.time == msgTime)
                {
                    return true;
                }
            }
            return false;
        }

        private IntPtr CaptureWndProcHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (!_captureActive) return IntPtr.Zero;
            const int wmKeyDown = 0x0100;
            const int wmKeyUp = 0x0101;
            const int wmSysKeyDown = 0x0104;
            const int wmSysKeyUp = 0x0105;
            if (msg != wmKeyDown && msg != wmSysKeyDown && msg != wmKeyUp && msg != wmSysKeyUp)
                return IntPtr.Zero;

            int vk = wParam.ToInt32() & 0xFFFF;
            long lp = lParam.ToInt64();
            int scanCode = (int)((lp >> 16) & 0xFF);
            bool extended = ((lp >> 24) & 1L) != 0L;
            bool isRepeat = ((lp >> 30) & 1L) != 0L;
            bool isSynthAltGr = (msg == wmKeyDown || msg == wmSysKeyDown) && IsSyntheticAltGrLeftControl(vk, extended);
            int activeMods = _captureIsHotkey ? ControlsBinding.GetCurrentWin32Modifiers() : ControlsBinding.ModNone;

            ControlsBinding captured;
            bool cancelCapture;
            if (!ControlsBinding.EvaluateWin32CaptureKey(
                    msg, vk, scanCode, extended, isRepeat, _captureIsHotkey, activeMods, isSynthAltGr,
                    out captured, out cancelCapture))
                return IntPtr.Zero;

            handled = true;
            if (cancelCapture)
                EndBindingCapture();
            else if (captured != null)
                CommitCapturedBinding(captured);
            return IntPtr.Zero;
        }

        private void HandleCapturePreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (!_captureActive) return;
            e.Handled = true;
            if (e.IsRepeat) return;
            Key actualKey = e.Key;
            if (actualKey == Key.System) actualKey = e.SystemKey;
            else if (actualKey == Key.ImeProcessed) actualKey = e.ImeProcessedKey;
            else if (actualKey == Key.DeadCharProcessed) actualKey = e.DeadCharProcessedKey;

            if (actualKey == Key.Escape)
            {
                EndBindingCapture();
                return;
            }
            if (actualKey == Key.Back)
            {
                CommitCapturedBinding(ControlsBinding.None());
                return;
            }
            if (actualKey == Key.LWin || actualKey == Key.RWin)
                return;
            if (_captureIsHotkey && ControlsBinding.IsWpfModifierKey(actualKey))
                return;

            string sdlName = ControlsBinding.MapWpfKeyToSdlName(actualKey);
            if (string.IsNullOrEmpty(sdlName) || ControlsBinding.IsSdlGuiName(sdlName)) return;

            int mods = ControlsBinding.ModNone;
            if (_captureIsHotkey)
            {
                mods = ControlsBinding.GetCurrentWin32Modifiers();
                if (string.Equals(sdlName, "F4", StringComparison.OrdinalIgnoreCase) && (mods & ControlsBinding.ModAlt) != 0)
                    return;
            }
            CommitCapturedBinding(ControlsBinding.Key(sdlName, mods));
        }

        private static bool IsClickInsideElement(DependencyObject src, DependencyObject target)
        {
            if (src == null || target == null) return false;
            DependencyObject cur = src;
            while (cur != null)
            {
                if (ReferenceEquals(cur, target)) return true;
                cur = VisualTreeHelper.GetParent(cur);
            }
            return false;
        }

        private void HandleCapturePreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (!_captureActive) return;
            var src = e.OriginalSource as DependencyObject;
            if (IsClickInsideElement(src, _captureClearBtn) || IsClickInsideElement(src, _captureCancelBtn))
                return;
            e.Handled = true;
            if (DateTime.UtcNow < _captureArmedAtUtc) return;
            if (_captureIsHotkey) return;

            string mouseTok = null;
            switch (e.ChangedButton)
            {
                case MouseButton.Left: mouseTok = "Mouse1"; break;
                case MouseButton.Middle: mouseTok = "Mouse2"; break;
                case MouseButton.Right: mouseTok = "Mouse3"; break;
                case MouseButton.XButton1: mouseTok = "Mouse4"; break;
                case MouseButton.XButton2: mouseTok = "Mouse5"; break;
            }
            if (!string.IsNullOrEmpty(mouseTok))
                CommitCapturedBinding(ControlsBinding.Mouse(mouseTok));
        }

        private void HandleCapturePreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (!_captureActive) return;
            e.Handled = true;
            if (_captureIsHotkey || e.Delta == 0) return;
            CommitCapturedBinding(e.Delta > 0 ? ControlsBinding.WheelUp() : ControlsBinding.WheelDown());
        }

        private void BuildWindow()
        {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("MainWindow.xaml"))
            {
                if (stream == null) throw new InvalidOperationException("Embedded MainWindow.xaml resource is missing.");
                using (var xr = XmlReader.Create(stream))
                    _window = (Window)XamlReader.Load(xr);
            }

            var work = SystemParameters.WorkArea;
            if (work.Width > 0 && work.Height > 0)
            {
                double maxW = work.Width * 0.92;
                double maxH = work.Height * 0.92;
                double fit = Math.Min(1.0, Math.Min(maxW / _window.Width, maxH / _window.Height));
                if (fit < 1.0)
                {
                    _window.Width = Math.Max(_window.MinWidth, Math.Round(_window.Width * fit));
                    _window.Height = Math.Max(_window.MinHeight, Math.Round(_window.Height * fit));
                }
            }

            _window.Icon = BitmapFrame.Create(new Uri(System.IO.Path.Combine(_assetsDir, "project-sword.ico"), UriKind.Absolute));
            _window.SourceInitialized += (s, e) =>
            {
                ApplyShellIcon();
                if (_hwndSource == null)
                {
                    _hwndSource = PresentationSource.FromVisual(_window) as HwndSource;
                    if (_hwndSource != null) _hwndSource.AddHook(CaptureWndProcHook);
                }
            };
            _window.ContentRendered += (s, e) => ApplyShellIcon();
            _window.Deactivated += (s, e) => { if (_captureActive) EndBindingCapture(); };

            _rootGrid = (Grid)_window.FindName("RootGrid");
            _play = (Button)_window.FindName("Play");
            _playBtnText = (TextBlock)_window.FindName("PlayBtnText");
            _homePresetLabel = (TextBlock)_window.FindName("HomePresetLabel");
            _homePresetPs2 = (Button)_window.FindName("HomePresetPs2");
            _homePresetHd = (Button)_window.FindName("HomePresetHd");
            _homePresetHandheld = (Button)_window.FindName("HomePresetHandheld");
            _homePresetGeoRt = (Button)_window.FindName("HomePresetGeoRt");
            _homePresetToast = (Border)_window.FindName("HomePresetToast");
            _homePresetToastText = (TextBlock)_window.FindName("HomePresetToastText");
            _homePresetUndoBtn = (Button)_window.FindName("HomePresetUndoBtn");
            _settingsBtn = (Button)_window.FindName("Settings");
            _dataSavesBtn = (Button)_window.FindName("DataSavesBtn");
            _minimize = (Button)_window.FindName("Minimize");
            _maximize = (Button)_window.FindName("Maximize");
            _close = (Button)_window.FindName("Close");
            _dragBar = (Border)_window.FindName("DragBar");
            _homeThemeBtn = (Button)_window.FindName("HomeThemeBtn");
            _homeLangCombo = (ComboBox)_window.FindName("HomeLangCombo");
            _homeGpuText = (TextBlock)_window.FindName("HomeGpuText");
            _regionTag = (TextBlock)_window.FindName("RegionTag");
            _regionSwitchBtn = (Button)_window.FindName("RegionSwitchBtn");
            _systemCheckLink = (Hyperlink)_window.FindName("SystemCheckLink");
            _systemCheckLinkText = (Run)_window.FindName("SystemCheckLinkText");

            _settingsPanel = (Grid)_window.FindName("SettingsPanel");
            _settingsRailTitle = (TextBlock)_window.FindName("SettingsRailTitle");
            _presetsRailTitle = (TextBlock)_window.FindName("PresetsRailTitle");
            _settingsHeaderTitle = (TextBlock)_window.FindName("SettingsHeaderTitle");
            _settingsHeaderHotkeys = (TextBlock)_window.FindName("SettingsHeaderHotkeys");
            _homeHotkeysFooter = (TextBlock)_window.FindName("HomeHotkeysFooter");
            _tabDisplay = (Button)_window.FindName("TabDisplay");
            _tabGraphics = (Button)_window.FindName("TabGraphics");
            _tabRtUpscaling = (Button)_window.FindName("TabRtUpscaling");
            _tabAudioQol = (Button)_window.FindName("TabAudioQol");
            _tabControls = (Button)_window.FindName("TabControls");
            _tabData = (Button)_window.FindName("TabData");
            _presetPs2 = (Button)_window.FindName("PresetPs2");
            _presetHd = (Button)_window.FindName("PresetHd");
            _presetHandheld = (Button)_window.FindName("PresetHandheld");
            _presetGeoRt = (Button)_window.FindName("PresetGeoRt");

            _displayTabView = (ScrollViewer)_window.FindName("DisplayTabView");
            _graphicsTabView = (ScrollViewer)_window.FindName("GraphicsTabView");
            _rtUpscalingTabView = (ScrollViewer)_window.FindName("RtUpscalingTabView");
            _audioQolTabView = (ScrollViewer)_window.FindName("AudioQolTabView");
            _controlsTabView = (Grid)_window.FindName("ControlsTabView");
            _controlsBindingsScroll = (ScrollViewer)_window.FindName("ControlsBindingsScroll");
            _dataTabView = (ScrollViewer)_window.FindName("DataTabView");

            _displayOptionsHost = (StackPanel)_window.FindName("DisplayOptionsHost");
            _graphicsOptionsHost = (StackPanel)_window.FindName("GraphicsOptionsHost");
            _rtUpscalingOptionsHost = (StackPanel)_window.FindName("RtUpscalingOptionsHost");
            _audioQolOptionsHost = (StackPanel)_window.FindName("AudioQolOptionsHost");
            _controlsGeneralHost = (StackPanel)_window.FindName("ControlsGeneralHost");
            _controlsBindingsHost = (StackPanel)_window.FindName("ControlsBindingsHost");
            _controlsModeKbmBtn = (Button)_window.FindName("ControlsModeKbmBtn");
            _controlsModeGamepadBtn = (Button)_window.FindName("ControlsModeGamepadBtn");
            _controlsGeneralCard = (Border)_window.FindName("ControlsGeneralCard");
            _controlsGamepadCard = (Border)_window.FindName("ControlsGamepadCard");
            _controlsGamepadHost = (StackPanel)_window.FindName("ControlsGamepadHost");
            _controlsFilterRow = (Grid)_window.FindName("ControlsFilterRow");
            _controlsGamepadBindingsHost = (StackPanel)_window.FindName("ControlsGamepadBindingsHost");
            _controlsSearchBox = (TextBox)_window.FindName("ControlsSearchBox");
            _controlsSearchPlaceholder = (TextBlock)_window.FindName("ControlsSearchPlaceholder");
            _controlsSearchClearBtn = (Button)_window.FindName("ControlsSearchClearBtn");
            _jumpMovement = (Button)_window.FindName("JumpMovement");
            _jumpCombat = (Button)_window.FindName("JumpCombat");
            _jumpQuickSlots = (Button)_window.FindName("JumpQuickSlots");
            _jumpMenu = (Button)_window.FindName("JumpMenu");
            _jumpHotkeys = (Button)_window.FindName("JumpHotkeys");
            _controlsConflictBanner = (Border)_window.FindName("ControlsConflictBanner");
            _controlsConflictText = (TextBlock)_window.FindName("ControlsConflictText");
            _debugOptionsHost = (StackPanel)_window.FindName("DebugOptionsHost");
            _debugEnvBox = (TextBox)_window.FindName("DebugEnvBox");
            _optionsHint = (TextBlock)_window.FindName("OptionsHint");
            _upscalerStatusText = (TextBlock)_window.FindName("UpscalerStatusText");
            _upscalerProgressPanel = (StackPanel)_window.FindName("UpscalerProgressPanel");
            _upscalerProgressBar = (ProgressBar)_window.FindName("UpscalerProgressBar");
            _upscalerProgressDetail = (TextBlock)_window.FindName("UpscalerProgressDetail");
            _cancelUpscalerDownloadBtn = (Button)_window.FindName("CancelUpscalerDownloadBtn");
            _downloadFsrBtn = (Button)_window.FindName("DownloadFsrBtn");
            _downloadDlssBtn = (Button)_window.FindName("DownloadDlssBtn");
            _openUpscalersFolderBtn = (Button)_window.FindName("OpenUpscalersFolderBtn");
            _removeUpscalersBtn = (Button)_window.FindName("RemoveUpscalersBtn");
            _hidePlaying = (CheckBox)_window.FindName("HidePlaying");
            _hidePlayingLabel = (TextBlock)_window.FindName("HidePlayingLabel");
            _hidePlayingState = (TextBlock)_window.FindName("HidePlayingState");
            if (_hidePlaying != null)
            {
                _hidePlaying.Checked += (s, e) => { UpdateHidePlayingStateLabel(); UpdateSaveButtonDirtyState(); };
                _hidePlaying.Unchecked += (s, e) => { UpdateHidePlayingStateLabel(); UpdateSaveButtonDirtyState(); };
            }

            _dataInstallHeader = (TextBlock)_window.FindName("DataInstallHeader");
            _dataInstallDesc = (TextBlock)_window.FindName("DataInstallDesc");
            _regionSelectLabel = (TextBlock)_window.FindName("RegionSelectLabel");
            _regionStatusText = (TextBlock)_window.FindName("RegionStatusText");
            _regionCombo = (ComboBox)_window.FindName("RegionCombo");
            _dataSavesHeader = (TextBlock)_window.FindName("DataSavesHeader");
            _dataSavesDesc = (TextBlock)_window.FindName("DataSavesDesc");
            _upscalerLibsTitle = (TextBlock)_window.FindName("UpscalerLibsTitle");
            _customEnvHeader = (TextBlock)_window.FindName("CustomEnvHeader");
            _installKicker = (TextBlock)_window.FindName("InstallKicker");
            _installTitle = (TextBlock)_window.FindName("InstallTitle");
            _installDesc = (TextBlock)_window.FindName("InstallDesc");
            _installSupportedRun = (Run)_window.FindName("InstallSupportedRun");
            _importKicker = (TextBlock)_window.FindName("ImportKicker");
            _importTitle = (TextBlock)_window.FindName("ImportTitle");
            _importDesc = (TextBlock)_window.FindName("ImportDesc");
            _importTargetLabel = (TextBlock)_window.FindName("ImportTargetLabel");
            _importTargetCombo = (ComboBox)_window.FindName("ImportTargetCombo");
            _installGame = (Button)_window.FindName("InstallGame");
            _installFolder = (Button)_window.FindName("InstallFolder");
            _importSaves = (Button)_window.FindName("ImportSaves");
            _backupSavesBtn = (Button)_window.FindName("BackupSavesBtn");
            _savesBtn = (Button)_window.FindName("Saves");
            _openConfigBtn = (Button)_window.FindName("OpenConfigBtn");
            _screenshotsBtn = (Button)_window.FindName("ScreenshotsBtn");
            _clearCacheBtn = (Button)_window.FindName("ClearCacheBtn");
            _logsBtn = (Button)_window.FindName("Logs");
            _runCompatFromDataBtn = (Button)_window.FindName("RunCompatFromDataBtn");
            _advancedExpander = (Expander)_window.FindName("AdvancedExpander");

            _resetDefaults = (Button)_window.FindName("ResetDefaults");
            _cancelSettings = (Button)_window.FindName("CancelSettings");
            _saveSettings = (Button)_window.FindName("SaveSettings");

            _compatPanel = (Grid)_window.FindName("CompatPanel");
            _compatKicker = (TextBlock)_window.FindName("CompatKicker");
            _compatTitle = (TextBlock)_window.FindName("CompatTitle");
            _compatBadge = (Border)_window.FindName("CompatBadge");
            _compatVerdict = (TextBlock)_window.FindName("CompatVerdict");
            _compatSummary = (TextBlock)_window.FindName("CompatSummary");
            _cardSysTitle = (TextBlock)_window.FindName("CardSysTitle");
            _cardSysBody = (TextBlock)_window.FindName("CardSysBody");
            _cardGpuTitle = (TextBlock)_window.FindName("CardGpuTitle");
            _cardGpuBody = (TextBlock)_window.FindName("CardGpuBody");
            _cardRenTitle = (TextBlock)_window.FindName("CardRenTitle");
            _cardRenBody = (TextBlock)_window.FindName("CardRenBody");
            _cardRtTitle = (TextBlock)_window.FindName("CardRtTitle");
            _cardRtBody = (TextBlock)_window.FindName("CardRtBody");
            _compatReport = (TextBox)_window.FindName("CompatReport");
            _copyCompatReport = (Button)_window.FindName("CopyCompatReport");
            _compatOpenLogsBtn = (Button)_window.FindName("CompatOpenLogsBtn");
            _rerunCompatBtn = (Button)_window.FindName("RerunCompatBtn");
            _closeCompat = (Button)_window.FindName("CloseCompat");

            _installSourcePanel = (Grid)_window.FindName("InstallSourcePanel");
            _pickDiscImage = (Button)_window.FindName("PickDiscImage");
            _pickDiscFolder = (Button)_window.FindName("PickDiscFolder");
            _cancelInstallSource = (Button)_window.FindName("CancelInstallSource");
            _importSavePanel = (Grid)_window.FindName("ImportSavePanel");
            _pickSaveFile = (Button)_window.FindName("PickSaveFile");
            _pickSaveFolder = (Button)_window.FindName("PickSaveFolder");
            _cancelImportSave = (Button)_window.FindName("CancelImportSave");
            _bindingCapturePanel = (Grid)_window.FindName("BindingCapturePanel");
            _captureKicker = (TextBlock)_window.FindName("CaptureKicker");
            _captureTitle = (TextBlock)_window.FindName("CaptureTitle");
            _capturePrompt = (TextBlock)_window.FindName("CapturePrompt");
            _captureHint = (TextBlock)_window.FindName("CaptureHint");
            _captureClearBtn = (Button)_window.FindName("CaptureClearBtn");
            _captureCancelBtn = (Button)_window.FindName("CaptureCancelBtn");
            _busyPanel = (Grid)_window.FindName("BusyPanel");
            _sessionText = (TextBlock)_window.FindName("SessionText");
            _progressHint = (TextBlock)_window.FindName("ProgressHint");
            _installProgress = (ProgressBar)_window.FindName("InstallProgress");
            _cancelInstallBtn = (Button)_window.FindName("CancelInstallBtn");
            _crashPanel = (Grid)_window.FindName("CrashPanel");
            _crashKicker = (TextBlock)_window.FindName("CrashKicker");
            _crashTitle = (TextBlock)_window.FindName("CrashTitle");
            _crashExitText = (TextBlock)_window.FindName("CrashExitText");
            _crashLogBox = (Border)_window.FindName("CrashLogBox");
            _crashErrTail = (TextBox)_window.FindName("CrashErrTail");
            _crashOpenLogsBtn = (Button)_window.FindName("CrashOpenLogsBtn");
            _crashCloseBtn = (Button)_window.FindName("CrashCloseBtn");
            _dropOverlay = (Grid)_window.FindName("DropOverlay");
            _dropOverlayTitle = (TextBlock)_window.FindName("DropOverlayTitle");
            _dropOverlayText = (TextBlock)_window.FindName("DropOverlayText");
            _statusDot = (Ellipse)_window.FindName("StatusDot");
            _statusText = (TextBlock)_window.FindName("StatusText");
            _configSummary = (TextBlock)_window.FindName("ConfigSummary");
            _updateBanner = (Button)_window.FindName("UpdateBanner");
            _repoLink = (Hyperlink)_window.FindName("RepoLink");
            _checkUpdatesLink = (Hyperlink)_window.FindName("CheckUpdatesLink");
            _versionLabel = (Run)_window.FindName("VersionLabel");

            if (!string.IsNullOrEmpty(_localVersion))
                _versionLabel.Text = "v" + _localVersion.TrimStart('v', 'V');
            else if (!string.IsNullOrEmpty(_localCommit))
                _versionLabel.Text = _localCommit;

            // Populate Home language dropdown
            foreach (string disp in LauncherI18n.LangDisplayNames)
                _homeLangCombo.Items.Add(new ComboBoxItem { Content = disp });
            int initLangIdx = Array.IndexOf(LauncherI18n.LangCodes, _settings["PS2X_LANG"]);
            _syncingLangCombo = true;
            _homeLangCombo.SelectedIndex = initLangIdx >= 0 ? initLangIdx : 0;
            _syncingLangCombo = false;
            _homeLangCombo.SelectionChanged += (s, e) =>
            {
                if (_syncingLangCombo || _homeLangCombo.SelectedIndex < 0) return;
                string code = LauncherI18n.LangCodes[_homeLangCombo.SelectedIndex];
                _settings["PS2X_LANG"] = code;
                LauncherI18n.SetLangSetting(code);
                if (_optionControls.ContainsKey("PS2X_LANG"))
                {
                    _syncingLangCombo = true;
                    _optionControls["PS2X_LANG"].SelectedIndex = _homeLangCombo.SelectedIndex;
                    _syncingLangCombo = false;
                }
                ApplyLocalization();
                try { SavePreferences(); } catch { }
            };

            // Build Flat Hairline Option Rows inside each Tab
            var seenFirst = new HashSet<string>();
            Style toggleStyle = (Style)_window.FindResource("ToggleSwitch");
            foreach (var spec in OptionSpecs)
            {
                StackPanel host = spec.Tab == "Graphics" ? _graphicsOptionsHost :
                                  spec.Tab == "RtUpscaling" ? _rtUpscalingOptionsHost :
                                  spec.Tab == "AudioQol" ? _audioQolOptionsHost :
                                  spec.Tab == "Debug" ? _debugOptionsHost : _displayOptionsHost;
                bool isFirst = seenFirst.Add(spec.Tab);
                if (!string.IsNullOrEmpty(spec.Section))
                    AddSectionHeader(host, spec.Section, isFirst);

                var combo = new ComboBox();
                AutomationProperties.SetName(combo, spec.Label);
                foreach (string s in spec.Shown) combo.Items.Add(new ComboBoxItem { Content = s });
                int idx = Array.IndexOf(spec.Values, _settings[spec.Key]);
                combo.SelectedIndex = idx >= 0 ? idx : 0;
                _optionControls[spec.Key] = combo;

                bool isBoolToggle = spec.Values.Length == 2 && spec.Shown.Length == 2 &&
                    spec.Shown[0].StartsWith("Off", StringComparison.OrdinalIgnoreCase) &&
                    spec.Shown[1].StartsWith("On", StringComparison.OrdinalIgnoreCase);

                if (isBoolToggle)
                {
                    var stateLbl = new TextBlock
                    {
                        Text = LauncherI18n.Tr(spec.Shown[combo.SelectedIndex]),
                        FontSize = 12.5,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = BrushFromHex(combo.SelectedIndex == 1 ? "#182230" : "#7B7265"),
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(0, 0, 12, 0)
                    };
                    var toggle = new CheckBox
                    {
                        Style = toggleStyle,
                        IsChecked = combo.SelectedIndex == 1
                    };
                    AutomationProperties.SetName(toggle, spec.Label);
                    var capturedSpec = spec;
                    var capturedCombo = combo;
                    var capturedToggle = toggle;
                    var capturedLbl = stateLbl;
                    bool syncingToggle = false;

                    toggle.Checked += (s, e) =>
                    {
                        if (syncingToggle) return;
                        syncingToggle = true;
                        capturedCombo.SelectedIndex = 1;
                        capturedLbl.Text = LauncherI18n.Tr(capturedSpec.Shown[1]);
                        capturedLbl.Foreground = BrushFromHex(_isDarkTheme ? "#F5DFB0" : "#182230");
                        syncingToggle = false;
                    };
                    toggle.Unchecked += (s, e) =>
                    {
                        if (syncingToggle) return;
                        syncingToggle = true;
                        capturedCombo.SelectedIndex = 0;
                        capturedLbl.Text = LauncherI18n.Tr(capturedSpec.Shown[0]);
                        capturedLbl.Foreground = BrushFromHex(_isDarkTheme ? "#8491A3" : "#7B7265");
                        syncingToggle = false;
                    };
                    combo.SelectionChanged += (s, e) =>
                    {
                        if (syncingToggle) return;
                        syncingToggle = true;
                        bool on = capturedCombo.SelectedIndex == 1;
                        capturedToggle.IsChecked = on;
                        capturedLbl.Text = LauncherI18n.Tr(capturedSpec.Shown[on ? 1 : 0]);
                        capturedLbl.Foreground = BrushFromHex(_isDarkTheme ? (on ? "#F5DFB0" : "#8491A3") : (on ? "#182230" : "#7B7265"));
                        syncingToggle = false;
                    };
                    combo.IsEnabledChanged += (s, e) =>
                    {
                        bool en = capturedCombo.IsEnabled;
                        capturedToggle.IsEnabled = en;
                        capturedLbl.Opacity = en ? 1.0 : 0.45;
                    };

                    var rowRight = new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    rowRight.Children.Add(stateLbl);
                    rowRight.Children.Add(toggle);
                    _optionToggles[spec.Key] = toggle;
                    _optionToggleLabels[spec.Key] = stateLbl;
                    var toggleLabelStack = AddFlatOptionRow(host, spec.Label, spec.Description, rowRight, !string.IsNullOrEmpty(spec.Section) || isFirst, spec.Key);
                    if (spec.Key == "PS2X_PT_MODE")
                    {
                        _rtHardwareNote = new TextBlock
                        {
                            Text = LauncherI18n.Tr("Active GPU does not report Vulkan Ray Tracing support."),
                            FontSize = 11,
                            FontStyle = FontStyles.Italic,
                            TextWrapping = TextWrapping.Wrap,
                            Margin = new Thickness(0, 3, 0, 0),
                            Visibility = Visibility.Collapsed
                        };
                        _rtHardwareNote.SetResourceReference(TextBlock.ForegroundProperty, "ThAccentGold");
                        toggleLabelStack.Children.Add(_rtHardwareNote);
                    }
                }
                else
                {
                    var labelStack = AddFlatOptionRow(host, spec.Label, spec.Description, combo, !string.IsNullOrEmpty(spec.Section) || isFirst, spec.Key);
                    if (spec.Key == "PS2X_UPSCALER")
                    {
                        _upscalerHardwareNote = new TextBlock
                        {
                            Text = LauncherI18n.Tr("NVIDIA DLSS requires an NVIDIA RTX GPU (AMD FSR works on all GPUs)."),
                            FontSize = 11,
                            FontStyle = FontStyles.Italic,
                            TextWrapping = TextWrapping.Wrap,
                            Margin = new Thickness(0, 3, 0, 0),
                            Visibility = Visibility.Collapsed
                        };
                        _upscalerHardwareNote.SetResourceReference(TextBlock.ForegroundProperty, "ThAccentGold");
                        labelStack.Children.Add(_upscalerHardwareNote);
                    }
                    else if (spec.Key == "PS2X_FRAME_GEN")
                    {
                        _fgHardwareNote = new TextBlock
                        {
                            Text = LauncherI18n.Tr("Requires NVIDIA RTX 40+ on Windows."),
                            FontSize = 11,
                            FontStyle = FontStyles.Italic,
                            TextWrapping = TextWrapping.Wrap,
                            Margin = new Thickness(0, 3, 0, 0),
                            Visibility = Visibility.Collapsed
                        };
                        _fgHardwareNote.SetResourceReference(TextBlock.ForegroundProperty, "ThAccentGold");
                        labelStack.Children.Add(_fgHardwareNote);
                    }
                }
                combo.SelectionChanged += (s, e) => { if (!_updatingAvailability) UpdateSaveButtonDirtyState(); };

                if (spec.Key == "PS2X_GS_BACKEND")
                {
                    _gpuCombo = new ComboBox();
                    AutomationProperties.SetName(_gpuCombo, "Graphics adapter (GPU)");
                    _gpuCombo.Items.Add(new ComboBoxItem { Content = LauncherI18n.Tr("Auto (Recommended)") });
                    SyncGpuComboSelection();
                    _gpuCombo.SelectionChanged += (s, e) =>
                    {
                        if (_syncingGpuCombo || _updatingAvailability) return;
                        if (_gpuCombo.SelectedIndex >= 0 && _gpuCombo.SelectedIndex < _gpuValues.Count)
                        {
                            string pickedGpu = _gpuValues[_gpuCombo.SelectedIndex];
                            if (!string.Equals(pickedGpu, _lastProbedGpu, StringComparison.OrdinalIgnoreCase))
                                ProbeAvailableGpusAsync(pickedGpu);
                        }
                        UpdateSaveButtonDirtyState();
                    };
                    AddFlatOptionRow(host, "Graphics adapter (GPU)", "Choose which Vulkan GPU runs Geo renderer and paraLLEl-GS.", _gpuCombo, false);
                }
            }

            if (_homeThemeBtn != null)
            {
                _homeThemeBtn.Click += (s, e) =>
                {
                    string cur = _settings.ContainsKey("PS2X_THEME") ? _settings["PS2X_THEME"] : "auto";
                    string next = cur == "auto" ? "light" : cur == "light" ? "dark" : "auto";
                    _settings["PS2X_THEME"] = next;
                    if (_optionControls.ContainsKey("PS2X_THEME"))
                    {
                        _syncingThemeCombo = true;
                        _optionControls["PS2X_THEME"].SelectedIndex = next == "light" ? 1 : next == "dark" ? 2 : 0;
                        _syncingThemeCombo = false;
                    }
                    ApplyTheme();
                    try { SavePreferences(); } catch { }
                };
            }
            if (_optionControls.ContainsKey("PS2X_THEME"))
            {
                _optionControls["PS2X_THEME"].SelectionChanged += (s, e) =>
                {
                    if (_syncingThemeCombo) return;
                    int idx = _optionControls["PS2X_THEME"].SelectedIndex;
                    if (idx < 0 || idx > 2) return;
                    string previewMode = idx == 1 ? "light" : idx == 2 ? "dark" : "auto";
                    ApplyTheme(previewMode);
                };
            }

            if (_optionControls.ContainsKey("PS2X_LANG"))
            {
                _optionControls["PS2X_LANG"].SelectionChanged += (s, e) =>
                {
                    if (_syncingLangCombo) return;
                    int idx = _optionControls["PS2X_LANG"].SelectedIndex;
                    if (idx < 0 || idx >= LauncherI18n.LangCodes.Length) return;
                    _syncingLangCombo = true;
                    _homeLangCombo.SelectedIndex = idx;
                    _syncingLangCombo = false;
                    LauncherI18n.SetLangSetting(LauncherI18n.LangCodes[idx]);
                    ApplyLocalization();
                };
            }

            if (_downloadFsrBtn != null) _downloadFsrBtn.Click += delegate { StartUpscalerDownload(false); };
            if (_downloadDlssBtn != null) _downloadDlssBtn.Click += delegate { StartUpscalerDownload(true); };
            if (_openUpscalersFolderBtn != null) _openUpscalersFolderBtn.Click += delegate { OpenUpscalersFolder(); };
            if (_removeUpscalersBtn != null) _removeUpscalersBtn.Click += delegate { RemoveInstalledUpscalers(); };
            if (_cancelUpscalerDownloadBtn != null) _cancelUpscalerDownloadBtn.Click += delegate { CancelUpscalerDownload(); };
            UpdateUpscalerStatus();

            BuildControlsTab();

            if (_controlsModeKbmBtn != null) _controlsModeKbmBtn.Click += (s, e) => SetControlsMode(0);
            if (_controlsModeGamepadBtn != null) _controlsModeGamepadBtn.Click += (s, e) => SetControlsMode(1);
            if (_controlsSearchBox != null) _controlsSearchBox.TextChanged += (s, e) => ApplyControlsSearchFilter();
            if (_controlsSearchClearBtn != null) _controlsSearchClearBtn.Click += (s, e) => { if (_controlsSearchBox != null) _controlsSearchBox.Text = ""; };
            if (_jumpMovement != null) _jumpMovement.Click += (s, e) => JumpToControlsSection("MOVEMENT & AIM");
            if (_jumpCombat != null) _jumpCombat.Click += (s, e) => JumpToControlsSection("COMBAT");
            if (_jumpQuickSlots != null) _jumpQuickSlots.Click += (s, e) => JumpToControlsSection("QUICK SLOTS");
            if (_jumpMenu != null) _jumpMenu.Click += (s, e) => JumpToControlsSection("MENU & MAP");
            if (_jumpHotkeys != null) _jumpHotkeys.Click += (s, e) => JumpToControlsSection("HOTKEYS");
            if (_controlsConflictBanner != null) _controlsConflictBanner.MouseLeftButtonUp += (s, e) => ScrollToFirstConflict();
            if (_captureClearBtn != null) _captureClearBtn.Click += (s, e) => CommitCapturedBinding(ControlsBinding.None());
            if (_captureCancelBtn != null) _captureCancelBtn.Click += (s, e) => EndBindingCapture();
            if (_regionCombo != null) _regionCombo.SelectionChanged += (s, e) => UpdateSaveButtonDirtyState();
            if (_debugEnvBox != null) _debugEnvBox.TextChanged += (s, e) => UpdateSaveButtonDirtyState();

            _tabDisplay.Click += (s, e) => SelectSettingsTab(0);
            _tabGraphics.Click += (s, e) => SelectSettingsTab(1);
            _tabRtUpscaling.Click += (s, e) => SelectSettingsTab(2);
            _tabAudioQol.Click += (s, e) => SelectSettingsTab(3);
            _tabControls.Click += (s, e) => SelectSettingsTab(4);
            _tabData.Click += (s, e) => SelectSettingsTab(5);

            _presetPs2.Click += (s, e) => ApplyPresetToControls("ps2");
            _presetHd.Click += (s, e) => ApplyPresetToControls("hd");
            _presetHandheld.Click += (s, e) => ApplyPresetToControls("handheld");
            _presetGeoRt.Click += (s, e) => { if (ConfirmGeoRtPresetIfNeeded()) ApplyPresetToControls("geort"); };

            if (_homePresetPs2 != null) _homePresetPs2.Click += (s, e) => ApplyHomePreset("ps2");
            if (_homePresetHd != null) _homePresetHd.Click += (s, e) => ApplyHomePreset("hd");
            if (_homePresetHandheld != null) _homePresetHandheld.Click += (s, e) => ApplyHomePreset("handheld");
            if (_homePresetGeoRt != null) _homePresetGeoRt.Click += (s, e) => ApplyHomePreset("geort");
            if (_homePresetUndoBtn != null) _homePresetUndoBtn.Click += (s, e) => UndoHomePreset();

            _resetDefaults.Click += (s, e) =>
            {
                _pendingResetDefaults = true;
                _updatingAvailability = true;
                _syncingLangCombo = true;
                _syncingThemeCombo = true;
                try
                {
                    foreach (var spec in OptionSpecs)
                    {
                        int idx = Array.IndexOf(spec.Values, spec.Default);
                        if (_optionControls.ContainsKey(spec.Key))
                            _optionControls[spec.Key].SelectedIndex = idx >= 0 ? idx : 0;
                    }
                    if (_homeLangCombo != null) _homeLangCombo.SelectedIndex = 0;
                    _hidePlaying.IsChecked = true;
                    _debugEnvBox.Text = "";
                    if (_gpuCombo != null)
                    {
                        _syncingGpuCombo = true;
                        try { _gpuCombo.SelectedIndex = 0; } finally { _syncingGpuCombo = false; }
                    }
                }
                finally
                {
                    _updatingAvailability = false;
                    _syncingLangCombo = false;
                    _syncingThemeCombo = false;
                }
                _lastNativeRenderer = _optionControls["PS2X_GS_BACKEND"].SelectedIndex == 0;
                if (!string.Equals(_lastProbedGpu, "auto", StringComparison.OrdinalIgnoreCase))
                    ProbeAvailableGpusAsync("auto");
                _editingControls = ControlsConfig.MakePreset("classic");
                _controlsDirty = false;
                LauncherI18n.SetLangSetting("auto");
                ApplyLocalization();
                ApplyTheme("light");
                UpdateHidePlayingStateLabel();
                RefreshControlsUi();
                UpdateDynamicHotkeysUi();
                UpdateOptionAvailability();
            };

            _optionControls["PS2X_GS_BACKEND"].SelectionChanged += (s, e) => UpdateOptionAvailability();
            _optionControls["PS2X_ASPECT"].SelectionChanged += (s, e) => UpdateOptionAvailability();
            _optionControls["PS2X_GSN_SCALE"].SelectionChanged += (s, e) => UpdateOptionAvailability();
            _optionControls["PS2X_PT_MODE"].SelectionChanged += (s, e) => UpdateOptionAvailability();
            _optionControls["PS2X_RT_QUALITY"].SelectionChanged += (s, e) => UpdateOptionAvailability();
            _optionControls["PS2X_PT_DENOISER"].SelectionChanged += (s, e) => UpdateOptionAvailability();
            _optionControls["PS2X_UPSCALER"].SelectionChanged += (s, e) => UpdateOptionAvailability();
            _optionControls["PS2X_FRAME_GEN"].SelectionChanged += (s, e) => UpdateOptionAvailability();
            if (_optionControls.ContainsKey("PS2X_SHOW_FPS"))
                _optionControls["PS2X_SHOW_FPS"].SelectionChanged += (s, e) => UpdateOptionAvailability();
            _optionControls["PS2X_UNIFIED_FPS"].SelectionChanged += (s, e) =>
            {
                if (!_updatingAvailability && _optionControls["PS2X_UNIFIED_FPS"].SelectedIndex == 0 &&
                    _optionControls.ContainsKey("PS2X_FRAME_GEN") && _optionControls["PS2X_FRAME_GEN"].SelectedIndex != 0)
                {
                    _optionControls["PS2X_FRAME_GEN"].SelectedIndex = 0; // 30 FPS (original game mode) clears FG; 60+ keeps it
                }
                UpdateOptionAvailability();
            };
            _lastNativeRenderer = _optionControls["PS2X_GS_BACKEND"].SelectedIndex == 0;
            UpdateOptionAvailability();

            if (_regionSwitchBtn != null)
            {
                _regionSwitchBtn.Click += (s, e) =>
                {
                    if (!(IsRegionInstalled(false) && IsRegionInstalled(true))) return;
                    _selectedRegion = ResolveActiveIsJp() ? "us" : "jp";
                    try { SavePreferences(); } catch { }
                    UpdateReadyStatus();
                };
            }

            _play.Click += (s, e) => StartGame();
            _settingsBtn.Click += (s, e) => OpenSettingsModal(0);
            _dataSavesBtn.Click += (s, e) => OpenSettingsModal(5);
            _installGame.Click += (s, e) => { if (ConfirmLeaveSettings()) PickAndInstallImage(); };
            _installFolder.Click += (s, e) => { if (ConfirmLeaveSettings()) PickAndInstallFolder(); };
            _pickDiscImage.Click += (s, e) => PickAndInstallImage();
            _pickDiscFolder.Click += (s, e) => PickAndInstallFolder();
            _cancelInstallSource.Click += (s, e) => _installSourcePanel.Visibility = Visibility.Collapsed;
            if (_cancelInstallBtn != null)
            {
                _cancelInstallBtn.Click += (s, e) =>
                {
                    var cts = _installCts;
                    if (cts != null)
                    {
                        _cancelInstallBtn.IsEnabled = false;
                        try { cts.Cancel(); } catch { }
                    }
                };
            }

            _importSaves.Click += (s, e) =>
            {
                if (_busy) return;
                if (!ConfirmLeaveSettings()) return;
                _importSavePanel.Visibility = Visibility.Visible;
            };
            _cancelImportSave.Click += (s, e) => { _importSavePanel.Visibility = Visibility.Collapsed; if (_settingsSessionOpen) _settingsPanel.Visibility = Visibility.Visible; };
            _pickSaveFile.Click += (s, e) =>
            {
                var dlg = new Microsoft.Win32.OpenFileDialog
                {
                    Title = LauncherI18n.Tr("Select a PS2 / PCSX2 Memory Card or Save File (SLUS-21567 / SLPM-66646)"),
                    Filter = "All supported PS2 saves (*.ps2;*.psu;*.mcd;*.bin)|*.ps2;*.psu;*.mcd;*.bin|All files (*.*)|*.*"
                };
                if (dlg.ShowDialog(_window) == true) ImportPs2SavesFromPath(dlg.FileName, GetSelectedImportTargetSlot());
            };
            _pickSaveFolder.Click += (s, e) =>
            {
                string picked = PickFolderModern(LauncherI18n.Tr("Select a PCSX2 Folder Memory Card or a BASLUS-21567 / BISLPM-66646 save folder"));
                if (!string.IsNullOrEmpty(picked)) ImportPs2SavesFromPath(picked, GetSelectedImportTargetSlot());
            };

            _saveSettings.Click += (s, e) => CommitAndCloseSettings();
            _cancelSettings.Click += (s, e) => ConfirmLeaveSettings();

            _logsBtn.Click += (s, e) => { Directory.CreateDirectory(_dataDir); Process.Start(new ProcessStartInfo("explorer.exe", "\"" + _dataDir + "\"") { UseShellExecute = true }); };
            if (_backupSavesBtn != null) _backupSavesBtn.Click += (s, e) => BackupSavesZip();
            if (_openConfigBtn != null) _openConfigBtn.Click += (s, e) => OpenConfigFolder();
            _savesBtn.Click += (s, e) =>
            {
                string cards = GetSaveCardRoot();
                Directory.CreateDirectory(cards);
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + cards + "\"") { UseShellExecute = true });
            };
            _screenshotsBtn.Click += (s, e) =>
            {
                string dir = GetScreenshotsDir();
                Directory.CreateDirectory(dir);
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + dir + "\"") { UseShellExecute = true });
            };
            _clearCacheBtn.Click += (s, e) => ClearShaderCache();
            _runCompatFromDataBtn.Click += (s, e) => { if (ConfirmLeaveSettings()) RunSystemCompatibilityCheck(); };

            _repoLink.RequestNavigate += (s, e) => { Process.Start(new ProcessStartInfo(_repoUrl) { UseShellExecute = true }); e.Handled = true; };
            if (_underRecompLauncher)
            {
                _checkUpdatesLink.Inlines.Clear();
                _checkUpdatesLink.Inlines.Add(LauncherI18n.Tr("Managed by RecompLauncher"));
                _checkUpdatesLink.IsEnabled = false;
                _updateBanner.Visibility = Visibility.Collapsed;
            }
            else
            {
                _checkUpdatesLink.Click += (s, e) => StartUpdateCheck(true);
                _updateBanner.Click += (s, e) => ShowUpdatePrompt();
            }

            _minimize.Click += (s, e) => _window.WindowState = WindowState.Minimized;
            _maximize.Click += (s, e) => ToggleMaximize();
            _close.Click += (s, e) => _window.Close();
            _window.Closing += (s, e) =>
            {
                if (_upscalerDownloading)
                {
                    if (MessageBox.Show(_window,
                        LauncherI18n.Tr("An upscaler download is in progress. Cancel the download and close the launcher?"),
                        "Project Geo-Fortress", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                    {
                        e.Cancel = true;
                        return;
                    }
                }
                if (_busy)
                {
                    bool isInstalling = _installCts != null;
                    string msg = LauncherI18n.Tr(isInstalling
                        ? "A disc installation is in progress. Cancel the installation and close the launcher?"
                        : "The game is currently running. Close the launcher anyway?");
                    if (MessageBox.Show(_window, msg, "Project Geo-Fortress", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                    {
                        e.Cancel = true;
                        return;
                    }
                }
                if (_settingsSessionOpen && !ConfirmLeaveSettings())
                {
                    e.Cancel = true;
                    return;
                }
                CancelUpscalerDownload();
                var icts = _installCts;
                if (icts != null) { try { icts.Cancel(); } catch { } }
            };
            _window.StateChanged += (s, e) =>
            {
                bool isMax = _window.WindowState == WindowState.Maximized;
                _maximize.Content = isMax ? "\u2750" : "\u25A1";
                _rootGrid.Margin = isMax ? new Thickness(7) : new Thickness(0);
            };
            _dragBar.MouseLeftButtonDown += HandleDragStripMouseDown;

            _systemCheckLink.Click += (s, e) => RunSystemCompatibilityCheck();
            _rerunCompatBtn.Click += (s, e) => RunSystemCompatibilityCheck();
            _closeCompat.Click += (s, e) => _compatPanel.Visibility = Visibility.Collapsed;
            if (_compatOpenLogsBtn != null) _compatOpenLogsBtn.Click += (s, e) => { Directory.CreateDirectory(_dataDir); Process.Start(new ProcessStartInfo("explorer.exe", "\"" + _dataDir + "\"") { UseShellExecute = true }); };
            if (_crashOpenLogsBtn != null) _crashOpenLogsBtn.Click += (s, e) => { Directory.CreateDirectory(_dataDir); Process.Start(new ProcessStartInfo("explorer.exe", "\"" + _dataDir + "\"") { UseShellExecute = true }); };
            if (_crashCloseBtn != null) _crashCloseBtn.Click += (s, e) => { if (_crashPanel != null) _crashPanel.Visibility = Visibility.Collapsed; };
            _copyCompatReport.Click += (s, e) =>
            {
                try
                {
                    Clipboard.SetText(_compatReport.Text ?? "");
                    _copyCompatReport.Content = LauncherI18n.Tr("Copied!");
                    if (_copiedResetTimer == null)
                    {
                        _copiedResetTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                        _copiedResetTimer.Tick += (ts, te) =>
                        {
                            _copiedResetTimer.Stop();
                            if (_copyCompatReport != null) _copyCompatReport.Content = LauncherI18n.Tr("Copy Full Report");
                        };
                    }
                    _copiedResetTimer.Stop();
                    _copiedResetTimer.Start();
                }
                catch { }
            };

            // Drag-and-Drop disc install or PS2 save import
            _window.PreviewDragEnter += (s, e) => HandleWindowDragOver(e);
            _window.PreviewDragOver += (s, e) => HandleWindowDragOver(e);
            _window.PreviewDragLeave += (s, e) => { if (_dropOverlay != null) _dropOverlay.Visibility = Visibility.Collapsed; };
            _window.PreviewDrop += (s, e) => HandleWindowDrop(e);

            _window.PreviewKeyDown += (s, e) =>
            {
                if (_captureActive)
                {
                    HandleCapturePreviewKeyDown(s, e);
                    return;
                }
                if (_settingsPanel != null && _settingsPanel.Visibility == Visibility.Visible)
                {
                    bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
                    if (ctrl && e.Key == Key.S)
                    {
                        CommitAndCloseSettings();
                        e.Handled = true;
                        return;
                    }
                    if (ctrl && e.Key == Key.Tab)
                    {
                        bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
                        int nextTab = (_currentSettingsTab + (shift ? 5 : 1)) % 6;
                        SelectSettingsTab(nextTab);
                        e.Handled = true;
                        return;
                    }
                }
            };
            _window.PreviewMouseDown += HandleCapturePreviewMouseDown;
            _window.PreviewMouseWheel += HandleCapturePreviewMouseWheel;

            _window.KeyDown += (s, e) =>
            {
                if (_captureActive) return;
                if (e.Key == Key.Escape)
                {
                    if (_crashPanel != null && _crashPanel.Visibility == Visibility.Visible)
                    {
                        _crashPanel.Visibility = Visibility.Collapsed;
                    }
                    else if (_importSavePanel.Visibility == Visibility.Visible)
                    {
                        _importSavePanel.Visibility = Visibility.Collapsed;
                        if (_settingsSessionOpen) _settingsPanel.Visibility = Visibility.Visible;
                    }
                    else if (_settingsPanel.Visibility == Visibility.Visible)
                    {
                        ConfirmLeaveSettings();
                    }
                    if (_installSourcePanel.Visibility == Visibility.Visible) _installSourcePanel.Visibility = Visibility.Collapsed;
                    if (_compatPanel.Visibility == Visibility.Visible) _compatPanel.Visibility = Visibility.Collapsed;
                }
            };

            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            _timer.Tick += (s, e) => PollStatus();

            _window.Closed += (s, e) =>
            {
                CancelUpscalerDownload();
                var icts = _installCts;
                if (icts != null) { try { icts.Cancel(); } catch { } }
                _timer.Stop();
                if (_hwndSource != null) { _hwndSource.RemoveHook(CaptureWndProcHook); _hwndSource = null; }
                if (_shellSmallIcon != IntPtr.Zero) { NativeMethods.DestroyIcon(_shellSmallIcon); _shellSmallIcon = IntPtr.Zero; }
                if (_shellLargeIcon != IntPtr.Zero) { NativeMethods.DestroyIcon(_shellLargeIcon); _shellLargeIcon = IntPtr.Zero; }
                Dispatcher.CurrentDispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
            };

            ApplyLocalization();
            ApplyTheme();
            ProbeAvailableGpusAsync();
        }

        private void RunSystemCompatibilityCheck()
        {
            _copyCompatReport.Content = LauncherI18n.Tr("Copy Full Report");
            _compatVerdict.Text = LauncherI18n.Tr("CHECKING...");
            _compatBadge.Background = BrushFromHex(_isDarkTheme ? "#1B2330" : "#EFE9DC");
            _compatBadge.BorderBrush = BrushFromHex(_isDarkTheme ? "#354358" : "#C8B9A2");
            _compatVerdict.Foreground = BrushFromHex(_isDarkTheme ? "#A4B0C0" : "#48505C");
            _compatSummary.Text = LauncherI18n.Tr("Probing OS, CPU instructions, memory, and Vulkan graphics capabilities...");
            _cardSysBody.Text = _cardGpuBody.Text = _cardRenBody.Text = _cardRtBody.Text = LauncherI18n.Tr("Checking...");
            _compatReport.Text = LauncherI18n.Tr("Checking...");
            _compatPanel.Visibility = Visibility.Visible;

            string probeExe = ResolveGpuProbeExe();
            string verSnap = string.IsNullOrEmpty(_localCommit) ? _localVersion : (_localVersion + " (" + _localCommit + ")");
            string regionSnap = ResolveActiveIsJp() ? "NTSC-J (SLPM-66646)" : "NTSC-U (SLUS-21567)";
            string backendSnap = _settings.ContainsKey("PS2X_GS_BACKEND") ? _settings["PS2X_GS_BACKEND"] : "engine";
            string scaleSnap = _settings.ContainsKey("PS2X_GSN_SCALE") ? _settings["PS2X_GSN_SCALE"] : "1";
            string fpsSnap = _settings.ContainsKey("PS2X_UNIFIED_FPS") ? _settings["PS2X_UNIFIED_FPS"] : "60";
            string ptSnap = _settings.ContainsKey("PS2X_PT_MODE") ? _settings["PS2X_PT_MODE"] : "0";
            string rtQualSnap = _settings.ContainsKey("PS2X_RT_QUALITY") ? _settings["PS2X_RT_QUALITY"] : "high";
            string upSnap = _settings.ContainsKey("PS2X_UPSCALER") ? _settings["PS2X_UPSCALER"] : "off";
            string upQualSnap = _settings.ContainsKey("PS2X_UPSCALER_QUALITY") ? _settings["PS2X_UPSCALER_QUALITY"] : "quality";
            string fgSnap = _settings.ContainsKey("PS2X_FRAME_GEN") ? _settings["PS2X_FRAME_GEN"] : "off";

            System.Threading.Tasks.Task.Run(() =>
            {
                var lines = new List<string>();
                var fails = new List<string>();
                var warns = new List<string>();
                var sysCard = new List<string>();
                var gpuCard = new List<string>();
                var renCard = new List<string>();
                var rtCard = new List<string>();

                lines.Add("=== Geo-Fortress ===");
                lines.Add("Version: " + (string.IsNullOrEmpty(verSnap) ? "Dev" : verSnap));
                lines.Add("Active Region: " + regionSnap);
                lines.Add("Config: renderer=" + backendSnap + ", scale=" + scaleSnap + "x, fps=" + fpsSnap +
                          ", rt=" + (ptSnap != "0" ? ("on/" + rtQualSnap) : "off") +
                          ", upscaler=" + upSnap + (upSnap != "off" ? ("/" + upQualSnap) : "") +
                          ", fg=" + fgSnap);
                lines.Add("");

                lines.Add("=== System ===");
                bool is64 = Environment.Is64BitOperatingSystem;
                lines.Add((is64 ? "[OK]   " : "[FAIL] ") + "OS: " + Environment.OSVersion.VersionString + (is64 ? " (64-bit)" : " (32-bit)"));
                sysCard.Add((is64 ? "OK   " : "FAIL ") + "Windows " + (is64 ? "64-bit" : "32-bit"));
                if (!is64) fails.Add("64-bit Windows is required.");

                bool hasAvx2 = false;
                try { hasAvx2 = NativeMethods.IsProcessorFeaturePresent(40); } catch { }
                lines.Add((hasAvx2 ? "[OK]   " : "[FAIL] ") + "CPU AVX2: " + (hasAvx2 ? "Supported" : "Not supported") + " (" + Environment.ProcessorCount + " logical cores)");
                sysCard.Add((hasAvx2 ? "OK   " : "FAIL ") + "AVX2 (" + Environment.ProcessorCount + " threads)");
                if (!hasAvx2) fails.Add("CPU does not support AVX2 instructions.");

                double totalGb = 0;
                try
                {
                    var mem = new NativeMethods.MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf(typeof(NativeMethods.MEMORYSTATUSEX)) };
                    if (NativeMethods.GlobalMemoryStatusEx(ref mem))
                        totalGb = mem.ullTotalPhys / (1024.0 * 1024.0 * 1024.0);
                }
                catch { }
                if (totalGb > 0)
                {
                    bool lowRam = totalGb < 7.5;
                    bool critRam = totalGb < 3.5;
                    string ramStr = string.Format(System.Globalization.CultureInfo.InvariantCulture, "RAM: {0:0.0} GB", totalGb);
                    lines.Add((critRam ? "[FAIL] " : lowRam ? "[WARN] " : "[OK]   ") + ramStr);
                    sysCard.Add((critRam ? "FAIL " : lowRam ? "WARN " : "OK   ") + ramStr);
                    if (critRam) fails.Add("Less than 4 GB RAM detected.");
                    else if (lowRam) warns.Add("Less than 8 GB RAM: stick to 1x-2x scale.");
                }

                IntPtr vkLib = NativeMethods.LoadLibraryW("vulkan-1.dll");
                bool hasVkDll = vkLib != IntPtr.Zero;
                if (hasVkDll) NativeMethods.FreeLibrary(vkLib);
                lines.Add((hasVkDll ? "[OK]   " : "[FAIL] ") + "Vulkan Loader: " + (hasVkDll ? "Installed (vulkan-1.dll)" : "Not found"));
                sysCard.Add((hasVkDll ? "OK   " : "FAIL ") + "Vulkan Loader (vulkan-1.dll)");
                if (!hasVkDll) fails.Add("Vulkan driver (vulkan-1.dll) is not installed.");

                bool probedCapsValid = false;
                int probedMaxFgMult = 1;
                bool probedHasRt = false;
                bool probedIsNvidia = false;
                bool probedIsNvidiaRtx = false;
                bool probedHasExtStorage = true;
                string probedGpuTarget = string.IsNullOrWhiteSpace(_selectedGpu) ? "auto" : _selectedGpu.Trim();

                if (hasAvx2 && hasVkDll && !string.IsNullOrEmpty(probeExe))
                {
                    try
                    {
                        var kv = RunGpuCheckProcess(probeExe, _selectedGpu, 8000);
                        probedCapsValid = kv.ContainsKey("VK_OK");
                        probedMaxFgMult = ParseMaxFgMult(kv);
                        bool pVkOk = kv.ContainsKey("VK_OK") && kv["VK_OK"] == "1";
                        string pGpu = kv.ContainsKey("GPU_NAME") ? kv["GPU_NAME"] : "";
                        string pVid = kv.ContainsKey("VENDOR_ID") ? kv["VENDOR_ID"] : "";
                        probedIsNvidia = pVkOk && (string.Equals(pVid, "0x10DE", StringComparison.OrdinalIgnoreCase) || pGpu.IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) >= 0);
                        probedIsNvidiaRtx = probedIsNvidia && IsNvidiaRtxGpuName(pGpu);
                        probedHasExtStorage = !kv.ContainsKey("STORAGE_EXT_FORMATS") || kv["STORAGE_EXT_FORMATS"] == "1";
                        probedHasRt = pVkOk && probedHasExtStorage &&
                                      kv.ContainsKey("RAY_TRACING") && kv["RAY_TRACING"] == "1" &&
                                      kv.ContainsKey("BINDLESS") && kv["BINDLESS"] == "1";

                        var detectedGpus = new List<string>();
                        int gpuCount = 0;
                        if (kv.ContainsKey("GPU_COUNT")) int.TryParse(kv["GPU_COUNT"], out gpuCount);
                        for (int gi = 0; gi < gpuCount; gi++)
                        {
                            string gVal;
                            if (kv.TryGetValue("GPU_" + gi, out gVal) && !string.IsNullOrWhiteSpace(gVal))
                                detectedGpus.Add(gVal);
                        }

                        lines.Add("");
                        lines.Add("=== Graphics & Renderers ===");

                        string vkOk;
                        if (kv.TryGetValue("VK_OK", out vkOk) && vkOk == "1")
                        {
                            string gpu = kv.ContainsKey("GPU_NAME") ? kv["GPU_NAME"] : "Unknown GPU";
                            string devType = kv.ContainsKey("DEVICE_TYPE") ? kv["DEVICE_TYPE"] : "";
                            bool isSoftwareCpu = string.Equals(devType, "CPU", StringComparison.OrdinalIgnoreCase) ||
                                                 gpu.IndexOf("llvmpipe", StringComparison.OrdinalIgnoreCase) >= 0;
                            string api = kv.ContainsKey("VK_API") ? kv["VK_API"] : "1.2";
                            string gpuApiVer = kv.ContainsKey("GPU_API_VERSION") ? kv["GPU_API_VERSION"] : api;
                            string drvName = kv.ContainsKey("DRIVER_NAME") ? kv["DRIVER_NAME"] : "";
                            string drvInfo = kv.ContainsKey("DRIVER_INFO") ? kv["DRIVER_INFO"] : "";
                            string drvVer = kv.ContainsKey("DRIVER_VERSION") ? kv["DRIVER_VERSION"] : "";
                            bool hasOut = kv.ContainsKey("HAS_OUTPUT") && kv["HAS_OUTPUT"] == "1";
                            bool dynRop = kv.ContainsKey("DYNAMIC_ROP") && kv["DYNAMIC_ROP"] == "1";
                            bool dualSrc = kv.ContainsKey("DUAL_SRC_BLEND") && kv["DUAL_SRC_BLEND"] == "1";
                            bool sharedQ = kv.ContainsKey("SHARED_QUEUE") && kv["SHARED_QUEUE"] == "1";
                            string msaa = kv.ContainsKey("MAX_MSAA") ? kv["MAX_MSAA"] : "1";
                            string aniso = kv.ContainsKey("MAX_ANISO") ? kv["MAX_ANISO"] : "1";
                            bool hasRt = kv.ContainsKey("RAY_TRACING") && kv["RAY_TRACING"] == "1";
                            bool hasBindless = kv.ContainsKey("BINDLESS") && kv["BINDLESS"] == "1";
                            bool hasExtStorage = !kv.ContainsKey("STORAGE_EXT_FORMATS") || kv["STORAGE_EXT_FORMATS"] == "1";
                            string vendorId = kv.ContainsKey("VENDOR_ID") ? kv["VENDOR_ID"] : "";
                            long vramMb = 0;
                            if (kv.ContainsKey("VRAM_MB")) long.TryParse(kv["VRAM_MB"], out vramMb);

                            bool isNvidia = string.Equals(vendorId, "0x10DE", StringComparison.OrdinalIgnoreCase) || gpu.IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) >= 0;
                            bool isAmd = string.Equals(vendorId, "0x1002", StringComparison.OrdinalIgnoreCase) || gpu.IndexOf("AMD", StringComparison.OrdinalIgnoreCase) >= 0 || gpu.IndexOf("Radeon", StringComparison.OrdinalIgnoreCase) >= 0;
                            bool isRtx = isNvidia && IsNvidiaRtxGpuName(gpu);
                            bool isRtx50 = isNvidia && (Regex.IsMatch(gpu, @"RTX\s*50\d{2}", RegexOptions.IgnoreCase) || gpu.IndexOf("Blackwell", StringComparison.OrdinalIgnoreCase) >= 0);
                            bool isRtx40 = isNvidia && (Regex.IsMatch(gpu, @"RTX\s*40\d{2}", RegexOptions.IgnoreCase) || Regex.IsMatch(gpu, @"RTX\s*\d{4}\s*Ada", RegexOptions.IgnoreCase));
                            bool isAmdRdna4 = isAmd && Regex.IsMatch(gpu, @"RX\s*9\d{3}", RegexOptions.IgnoreCase);

                            string vramStr = vramMb > 0 ? string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0.0} GB VRAM", vramMb / 1024.0) : "";
                            string drvLine = !string.IsNullOrEmpty(drvInfo) ? drvInfo : (!string.IsNullOrEmpty(drvVer) ? drvVer : drvName);

                            gpuCard.Add(gpu);
                            gpuCard.Add((!string.IsNullOrEmpty(devType) ? devType + " · " : "") + vramStr);
                            gpuCard.Add("Vulkan " + gpuApiVer + (string.IsNullOrEmpty(drvLine) ? "" : " · " + drvLine));
                            gpuCard.Add(hasOut ? (sharedQ ? "WARN Shared single queue" : "OK   Dedicated render + present") : "FAIL No swapchain");

                            lines.Add((isSoftwareCpu ? "[WARN] " : "[OK]   ") + "Selected GPU: " + gpu + (string.IsNullOrEmpty(vramStr) ? "" : " (" + devType + ", " + vramStr + ")"));
                            lines.Add((api == "1.3" ? "[OK]   " : "[WARN] ") + "Driver & API: " + drvName + " " + drvLine + " — Vulkan " + gpuApiVer);
                            if (isSoftwareCpu) warns.Add("Software CPU Vulkan renderer active.");
                            if (api == "1.2") warns.Add("Driver supports Vulkan 1.2 (KHR fallback).");
                            if (!hasOut) fails.Add("GPU does not expose a Vulkan swapchain.");
                            else if (sharedQ) warns.Add("Single graphics queue: recommended 1x-2x scale.");

                            bool geoOk = dualSrc;
                            renCard.Add(geoOk ? ("OK   Geo Renderer (MSAA " + msaa + "x, AF " + aniso + "x)") : "WARN Geo Renderer unavailable");
                            renCard.Add(dynRop ? "OK   Dynamic ROP state" : "INFO Static pipeline mode");
                            renCard.Add("OK   paraLLEl-GS (<= 16:9)");
                            renCard.Add("INFO " + Math.Max(1, detectedGpus.Count) + " Vulkan device(s) detected");

                            lines.Add((geoOk ? "[OK]   " : "[WARN] ") + "Geo Renderer: " + (geoOk ? ("Supported (MSAA " + msaa + "x, AF " + aniso + "x)") : "Unsupported (fallback paraLLEl-GS)"));
                            lines.Add("[OK]   paraLLEl-GS: Supported");

                            bool hasFsrDll = HasUpscalerFile("amd_fidelityfx_loader_vk.dll") &&
                                             HasUpscalerFile("amd_fidelityfx_upscaler_vk.dll");
                            bool hasDlssDll = HasUpscalerFile("sl.interposer.dll") &&
                                              HasUpscalerFile("nvngx_dlss.dll");
                            bool hasRrDll = HasUpscalerFile("sl.dlss_d.dll") &&
                                            HasUpscalerFile("nvngx_dlssd.dll");
                            bool hasFgDll = HasUpscalerFile("sl.dlss_g.dll") &&
                                            HasUpscalerFile("nvngx_dlssg.dll");

                            bool hagsEnabled = false;
                            try
                            {
                                object hagsVal = Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", null);
                                if (hagsVal != null) hagsEnabled = Convert.ToInt32(hagsVal) == 2;
                            }
                            catch { }

                            bool upscalerReady = geoOk && hasExtStorage && !isSoftwareCpu;
                            bool rtReady = upscalerReady && hasRt && hasBindless;
                            bool dlssReady = isRtx && upscalerReady;
                            string fsrVer = isAmdRdna4 ? "FSR 4.1.2" : "FSR 3.1.6";
                            if (!hasExtStorage)
                                warns.Add("GPU lacks shaderStorageImageExtendedFormats: Geo RT and upscalers (FSR/DLSS/FG) unavailable.");
                            rtCard.Add(rtReady ? "OK   Geo RT (Ray Query + Bindless)"
                                               : (!hasExtStorage && geoOk && hasRt && hasBindless && !isSoftwareCpu)
                                                   ? "INFO Geo RT (no ext storage formats)"
                                                   : "INFO Geo RT not supported");
                            rtCard.Add(upscalerReady ? ("OK   AMD " + fsrVer + (hasFsrDll ? " [Installed]" : " [Download]"))
                                                     : (!hasExtStorage ? ("INFO AMD " + fsrVer + " (no ext storage formats)")
                                                                       : ("INFO AMD " + fsrVer + " unavailable")));
                            rtCard.Add(dlssReady ? ("OK   DLSS 4.5" + (hasRrDll ? " + RR" : "") + (hasDlssDll ? " [Installed]" : " [Download]"))
                                                 : (isRtx ? (!hasExtStorage ? "INFO DLSS 4.5 (no ext storage formats)" : "INFO DLSS 4.5 unavailable")
                                                          : "INFO NVIDIA DLSS (RTX only)"));
                            int maxFgMult = ParseMaxFgMult(kv);
                            string fgReportLine;
                            if (maxFgMult >= 4)
                            {
                                rtCard.Add((hagsEnabled ? "OK   " : "WARN ") + "DLSS MFG 4x" + (hasFgDll ? " [Installed]" : " [Download]"));
                                if (!hagsEnabled) warns.Add("Windows HAGS is OFF (required for DLSS Frame Generation).");
                                fgReportLine = (hagsEnabled ? "[OK]   " : "[WARN] ") + "DLSS Frame Generation: MFG 4x [" + (hasFgDll ? "Installed" : "Not downloaded") + "]" + (hagsEnabled ? "" : " (Windows HAGS is OFF)");
                            }
                            else if (maxFgMult == 3)
                            {
                                rtCard.Add((hagsEnabled ? "OK   " : "WARN ") + "DLSS MFG 3x" + (hasFgDll ? " [Installed]" : " [Download]"));
                                if (!hagsEnabled) warns.Add("Windows HAGS is OFF (required for DLSS Frame Generation).");
                                fgReportLine = (hagsEnabled ? "[OK]   " : "[WARN] ") + "DLSS Frame Generation: MFG 3x [" + (hasFgDll ? "Installed" : "Not downloaded") + "]" + (hagsEnabled ? "" : " (Windows HAGS is OFF)");
                            }
                            else if (maxFgMult == 2)
                            {
                                rtCard.Add((hagsEnabled ? "OK   " : "WARN ") + "DLSS FG 2x" + (hasFgDll ? " [Installed]" : " [Download]"));
                                if (!hagsEnabled) warns.Add("Windows HAGS is OFF (required for DLSS Frame Generation).");
                                fgReportLine = (hagsEnabled ? "[OK]   " : "[WARN] ") + "DLSS Frame Generation: FG 2x [" + (hasFgDll ? "Installed" : "Not downloaded") + "]" + (hagsEnabled ? "" : " (Windows HAGS is OFF)");
                            }
                            else if (!hasExtStorage && (isRtx50 || isRtx40))
                            {
                                string fgTier = isRtx50 ? "DLSS MFG 4x" : "DLSS FG 2x";
                                rtCard.Add("INFO " + fgTier + " (no ext storage formats)");
                                fgReportLine = "[INFO] DLSS Frame Generation: Unavailable (missing shaderStorageImageExtendedFormats)";
                            }
                            else if (!upscalerReady && (isRtx50 || isRtx40))
                            {
                                string fgTier = isRtx50 ? "DLSS MFG 4x" : "DLSS FG 2x";
                                rtCard.Add("INFO " + fgTier + " unavailable");
                                fgReportLine = "[INFO] DLSS Frame Generation: Unavailable";
                            }
                            else
                            {
                                rtCard.Add("INFO Frame Gen (RTX 40/50 only)");
                                fgReportLine = "[INFO] DLSS Frame Generation: RTX 40/50 only";
                            }

                            lines.Add("");
                            lines.Add("=== Ray Tracing, Upscalers & Frame Generation ===");
                            lines.Add((rtReady ? "[OK]   " : "[INFO] ") + "Geo RT: " + (rtReady ? "Supported"
                                : (!hasExtStorage && geoOk && hasRt && hasBindless && !isSoftwareCpu)
                                    ? "Unavailable (missing shaderStorageImageExtendedFormats)"
                                    : "Not supported"));
                            lines.Add((upscalerReady ? "[OK]   " : "[INFO] ") + "AMD " + fsrVer + ": " + (upscalerReady
                                ? ("Supported [" + (hasFsrDll ? "Installed" : "Not downloaded") + "]")
                                : (!hasExtStorage ? "Unavailable (missing shaderStorageImageExtendedFormats)" : "Unavailable")));
                            lines.Add((dlssReady ? "[OK]   " : "[INFO] ") + "NVIDIA DLSS: " + (dlssReady
                                ? ("DLSS 4.5 [" + (hasDlssDll ? "Installed" : "Not downloaded") + "]")
                                : (isRtx ? (!hasExtStorage ? "Unavailable (missing shaderStorageImageExtendedFormats)" : "Unavailable") : "RTX only")));
                            lines.Add(fgReportLine);
                        }
                        else
                        {
                            string err = kv.ContainsKey("VK_ERROR") ? kv["VK_ERROR"] : "No compatible Vulkan 1.2+ GPU detected.";
                            lines.Add("[FAIL] Vulkan GPU: " + err);
                            gpuCard.Add("FAIL " + err);
                            renCard.Add("FAIL No compatible GPU");
                            rtCard.Add("INFO Unavailable");
                            fails.Add(err);
                        }
                    }
                    catch (Exception ex)
                    {
                        lines.Add("[WARN] GPU probe failed: " + ex.Message);
                        gpuCard.Add("WARN Probe failed");
                        warns.Add("Could not complete GPU probe: " + ex.Message);
                    }
                }
                else if (string.IsNullOrEmpty(probeExe))
                {
                    gpuCard.Add("FAIL Runner executable missing");
                    renCard.Add("FAIL Unavailable");
                    rtCard.Add("INFO Unavailable");
                    fails.Add("Runner executable is missing.");
                }
                else
                {
                    string skipReason = !hasAvx2 && !hasVkDll
                        ? "Skipped (CPU lacks AVX2 and vulkan-1.dll missing)"
                        : (!hasAvx2 ? "Skipped (CPU lacks AVX2)" : "Skipped (vulkan-1.dll missing)");
                    lines.Add("");
                    lines.Add("=== Graphics & Renderers ===");
                    lines.Add("[FAIL] GPU probe skipped: " + skipReason);
                    gpuCard.Add("FAIL " + skipReason);
                    renCard.Add("FAIL Unavailable");
                    rtCard.Add("INFO Unavailable");
                }

                if (fails.Count > 0) { lines.Add(""); lines.Add("--- Blocking Issues ---"); foreach (string f in fails) lines.Add(" * " + f); }
                if (warns.Count > 0) { lines.Add(""); lines.Add("--- Notes ---"); foreach (string w in warns) lines.Add(" * " + w); }

                string reportText = string.Join(Environment.NewLine, lines);
                string sText = string.Join(Environment.NewLine, sysCard);
                string gText = string.Join(Environment.NewLine, gpuCard);
                string rText = string.Join(Environment.NewLine, renCard);
                string rtText = string.Join(Environment.NewLine, rtCard);

                _window.Dispatcher.Invoke(() =>
                {
                    if (probedCapsValid)
                    {
                        _detectedMaxFgMult = probedMaxFgMult;
                        _gpuHasRayTracing = probedHasRt;
                        _gpuIsNvidia = probedIsNvidia;
                        _gpuIsNvidiaRtx = probedIsNvidiaRtx;
                        _gpuHasExtStorage = probedHasExtStorage;
                        _gpuCapsKnown = true;
                        _lastProbedGpu = probedGpuTarget;
                        if (_optionControls.ContainsKey("PS2X_GS_BACKEND"))
                            UpdateOptionAvailability();
                    }
                    _cardSysBody.Text = sText;
                    _cardGpuBody.Text = gText;
                    _cardRenBody.Text = rText;
                    _cardRtBody.Text = rtText;
                    _compatReport.Text = reportText;
                    if (fails.Count > 0)
                    {
                        _compatVerdict.Text = LauncherI18n.Tr("NOT COMPATIBLE");
                        _compatBadge.Background = BrushFromHex(_isDarkTheme ? "#2E1619" : "#FCE8E6");
                        _compatBadge.BorderBrush = BrushFromHex(_isDarkTheme ? "#993B40" : "#C6483E");
                        _compatVerdict.Foreground = BrushFromHex(_isDarkTheme ? "#F59598" : "#9E241C");
                        _compatSummary.Text = LauncherI18n.Tr("Your system does not meet one or more mandatory requirements. See details below.");
                    }
                    else if (warns.Count > 0)
                    {
                        _compatVerdict.Text = LauncherI18n.Tr("CONDITIONAL (OK)");
                        _compatBadge.Background = BrushFromHex(_isDarkTheme ? "#2B2213" : "#FFF4DE");
                        _compatBadge.BorderBrush = BrushFromHex(_isDarkTheme ? "#9E7730" : "#CC9230");
                        _compatVerdict.Foreground = BrushFromHex(_isDarkTheme ? "#F0CA7B" : "#8E5C10");
                        _compatSummary.Text = LauncherI18n.Tr("Your system can run Project Geo-Fortress with the notes listed below.");
                    }
                    else
                    {
                        _compatVerdict.Text = LauncherI18n.Tr("COMPATIBLE (OK)");
                        _compatBadge.Background = BrushFromHex(_isDarkTheme ? "#142B1E" : "#E4F2E8");
                        _compatBadge.BorderBrush = BrushFromHex(_isDarkTheme ? "#3B8258" : "#4C9A63");
                        _compatVerdict.Foreground = BrushFromHex(_isDarkTheme ? "#7CE6A6" : "#1F6E4A");
                        _compatSummary.Text = LauncherI18n.Tr("All system requirements are met. Geo renderer and 60 FPS mode are fully supported.");
                    }
                });
            });
        }

        private string PickFolderModern(string title)
        {
            IntPtr hwnd = _window != null ? new WindowInteropHelper(_window).Handle : IntPtr.Zero;
            string selected;
            if (NativeMethods.TryPickFolderVista(hwnd, title, out selected))
                return string.IsNullOrEmpty(selected) ? null : selected;

            using (var dlg = new System.Windows.Forms.FolderBrowserDialog())
            {
                dlg.Description = title;
                dlg.ShowNewFolderButton = false;
                return dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK ? dlg.SelectedPath : null;
            }
        }

        private void HandleWindowDragOver(DragEventArgs e)
        {
            if (!_busy && !_captureActive && e.Data != null && e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                e.Effects = DragDropEffects.Copy;
                if (_dropOverlay != null) _dropOverlay.Visibility = Visibility.Visible;
            }
            else
            {
                e.Effects = DragDropEffects.None;
            }
            e.Handled = true;
        }

        private static bool IsPs2MemoryCardFile(string path)
        {
            try
            {
                using (var fs = File.OpenRead(path))
                {
                    byte[] buf = new byte[28];
                    if (fs.Read(buf, 0, buf.Length) == buf.Length)
                        return Encoding.ASCII.GetString(buf) == "Sony PS2 Memory Card Format ";
                }
            }
            catch { }
            return false;
        }

        private void HandleWindowDrop(DragEventArgs e)
        {
            if (_dropOverlay != null) _dropOverlay.Visibility = Visibility.Collapsed;
            if (_busy || _captureActive || e.Data == null || !e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            e.Handled = true;
            var paths = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (paths == null || paths.Length == 0) return;
            string path = paths[0];
            if (string.IsNullOrWhiteSpace(path)) return;

            if (File.Exists(path))
            {
                string ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
                if (ext == ".ps2" || ext == ".psu" || ext == ".mcd" || (ext == ".bin" && IsPs2MemoryCardFile(path)))
                {
                    if (ConfirmLeaveSettings()) ImportPs2SavesFromPath(path, GetSelectedImportTargetSlot());
                    return;
                }
                if (ext == ".iso" || ext == ".chd" || ext == ".bin" || ext == ".cue" || ext == ".img")
                {
                    if (ConfirmLeaveSettings()) StartInstallFromPath(path);
                    return;
                }
                ShowError(LauncherI18n.Tr("Unsupported file dropped. Drop a disc image (.iso, .chd, .bin, .cue), extracted game folder, or PS2 save (.ps2, .psu, .mcd)."));
                return;
            }
            if (Directory.Exists(path))
            {
                if (ExaDiscInstaller.DetectFolderRegion(path) != null)
                {
                    if (ConfirmLeaveSettings()) StartInstallFromPath(path);
                    return;
                }
                try
                {
                    var found = Ps2SaveImporter.InspectSource(path);
                    if (found != null && found.Count > 0)
                    {
                        if (ConfirmLeaveSettings()) ImportPs2SavesFromPath(path, GetSelectedImportTargetSlot());
                        return;
                    }
                }
                catch { }
                ShowError(LauncherI18n.Tr("Dropped folder is neither an extracted Shining Force EXA disc folder nor a PS2 save folder."));
            }
        }

        private void PickAndInstallImage()
        {
            if (_busy) return;
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = LauncherI18n.Tr("Select a disc backup image (NTSC-U SLUS-21567 / Undub or NTSC-J SLPM-66646)"),
                Filter = "All supported disc images (*.iso;*.chd;*.bin;*.cue;*.img)|*.iso;*.chd;*.bin;*.cue;*.img|All files (*.*)|*.*"
            };
            if (dlg.ShowDialog(_window) == true) StartInstallFromPath(dlg.FileName);
        }

        private void PickAndInstallFolder()
        {
            if (_busy) return;
            string picked = PickFolderModern(LauncherI18n.Tr("Select the folder containing extracted Shining Force EXA disc files"));
            if (!string.IsNullOrEmpty(picked)) StartInstallFromPath(picked);
        }

        public int RunPrepareCli(string sourcePath)
        {
            string tempChdDir = null;
            string stageDir = null;
            try
            {
                if (string.IsNullOrWhiteSpace(sourcePath))
                {
                    if (IsGameInstalled()) { Console.WriteLine("progress 1 Already built"); Console.Out.Flush(); return 0; }
                    Console.Error.WriteLine("Game files are missing. Please select your Shining Force EXA copy again.");
                    return 1;
                }
                string inputPath = System.IO.Path.GetFullPath(sourcePath);
                if (IsGameInstalled())
                {
                    string probePath = inputPath;
                    if (!Directory.Exists(probePath) && string.Equals(System.IO.Path.GetExtension(probePath), ".cue", StringComparison.OrdinalIgnoreCase))
                    {
                        try { probePath = ResolveCueImage(probePath); } catch { }
                    }
                    string detected = Directory.Exists(probePath)
                        ? ExaDiscInstaller.DetectFolderRegion(probePath)
                        : ExaDiscInstaller.DetectDiscRegion(probePath);
                    if ((detected == "us" && IsRegionInstalled(false)) || (detected == "jp" && IsRegionInstalled(true)))
                    {
                        Console.WriteLine("progress 1 Already built");
                        Console.Out.Flush();
                        return 0;
                    }
                }
                string targetDir = GetGameDataDir();
                string statusFile = System.IO.Path.Combine(_dataDir, "prepare_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".json");
                ExaDiscInstaller.ProgressBase = 0;
                ExaLauncherStatus.ProgressCallback = (fraction, message) =>
                {
                    Console.WriteLine("progress " + fraction.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + " " + (message ?? ""));
                    Console.Out.Flush();
                };
                Console.WriteLine("progress 0.01 Checking Shining Force EXA disc copy...");
                Console.Out.Flush();

                // Install into a clean staging directory first so a previously interrupted/corrupt targetDir never blocks --prepare.
                stageDir = targetDir + ".prepare-stage-" + Guid.NewGuid().ToString("N");

                if (Directory.Exists(inputPath))
                {
                    ExaDiscInstaller.InstallFolder(inputPath, stageDir, statusFile);
                }
                else
                {
                    if (string.Equals(System.IO.Path.GetExtension(inputPath), ".cue", StringComparison.OrdinalIgnoreCase))
                        inputPath = ResolveCueImage(inputPath);
                    bool isChd = false;
                    using (var fs = File.OpenRead(inputPath))
                    {
                        byte[] hdr = new byte[8];
                        if (fs.Read(hdr, 0, 8) == 8 && Encoding.ASCII.GetString(hdr) == "MComprHD") isChd = true;
                    }
                    if (isChd || string.Equals(System.IO.Path.GetExtension(inputPath), ".chd", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!isChd) throw new InvalidDataException("This file is not a valid CHD backup.");
                        string decoder = System.IO.Path.Combine(_launcherDir, "tools", "GeoChdTool.exe");
                        if (!File.Exists(decoder)) throw new FileNotFoundException("The bundled CHD decoder is missing.");
                        long chdBytes = QueryChdSize(decoder, inputPath);
                        string scratchBase = System.IO.Path.GetTempPath();
                        if (string.IsNullOrWhiteSpace(scratchBase) || !Directory.Exists(scratchBase))
                            scratchBase = System.IO.Path.GetDirectoryName(targetDir);
                        Directory.CreateDirectory(scratchBase);
                        EnsureChdDiskSpace(chdBytes, scratchBase, targetDir);
                        tempChdDir = System.IO.Path.Combine(scratchBase, ".sfexa-chd-" + Guid.NewGuid().ToString("N"));
                        Directory.CreateDirectory(tempChdDir);
                        string decodedPath = System.IO.Path.Combine(tempChdDir, "decoded.disc");
                        DecompressChd(decoder, inputPath, decodedPath, statusFile);
                        inputPath = decodedPath;
                        ExaDiscInstaller.ProgressBase = 35;
                    }
                    ExaDiscInstaller.Install(inputPath, stageDir, statusFile);
                }
                SwapStagingIntoTarget(stageDir, targetDir);
                stageDir = null;
                Console.WriteLine("progress 1 Ready");
                Console.Out.Flush();
                return 0;
            }
            catch (InvalidDataException ex) { Console.Error.WriteLine(ex.GetBaseException().Message); return 2; }
            catch (Exception ex) { Console.Error.WriteLine(ex.GetBaseException().Message); return 1; }
            finally
            {
                ExaLauncherStatus.ProgressCallback = null;
                if (tempChdDir != null && Directory.Exists(tempChdDir)) { try { Directory.Delete(tempChdDir, true); } catch { } }
                if (stageDir != null && Directory.Exists(stageDir)) { try { Directory.Delete(stageDir, true); } catch { } }
            }
        }

        public int RunPlayCli()
        {
            try
            {
                SyncExternalSettingsToRuntime();
                SyncFromRunnerIni();
                if (string.Equals(Environment.GetEnvironmentVariable("RECOMPLAUNCHER_MODE"), "bigpicture", StringComparison.OrdinalIgnoreCase))
                {
                    var extIni = ReadRunnerSettings();
                    if (!extIni.ContainsKey("PS2X_WINDOW_MODE")) _settings["windowMode"] = "borderless";
                }
                bool isJp;
                string expectedHash;
                string elfPath = ResolveElfPath(out isJp, out expectedHash);
                string runnerExe = PrepareRunnerBinary(isJp);
                if (!File.Exists(elfPath)) { Console.Error.WriteLine("Game executable not found."); return 2; }
                if (_portable && !string.Equals(ComputeSha256Hex(elfPath), expectedHash, StringComparison.OrdinalIgnoreCase))
                {
                    Console.Error.WriteLine("Unsupported or corrupted game executable.");
                    return 2;
                }
                int exitCode = 0;
                int restartCount = 0;
                while (true)
                {
                    RotateLogs();
                    string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss_fff");
                    string logOut = System.IO.Path.Combine(_dataDir, "game_" + stamp + ".log");
                    string logErr = System.IO.Path.Combine(_dataDir, "game_" + stamp + ".err");
                    var psi = BuildRunnerStartInfo(runnerExe, elfPath);
                    var outLog = new BoundedLogState();
                    var errLog = new BoundedLogState();
                    using (var outWriter = new StreamWriter(logOut, false, Encoding.UTF8))
                    using (var errWriter = new StreamWriter(logErr, false, Encoding.UTF8))
                    using (var proc = new Process { StartInfo = psi })
                    {
                        proc.OutputDataReceived += (s, e) => { if (e.Data != null) lock (outWriter) { WriteBoundedLogLine(outWriter, outLog, e.Data); } };
                        proc.ErrorDataReceived += (s, e) =>
                        {
                            if (e.Data == null) return;
                            lock (errWriter) { WriteBoundedLogLine(errWriter, errLog, e.Data); }
                            lock (outWriter) { WriteBoundedLogLine(outWriter, outLog, "[err] " + e.Data); }
                        };
                        if (!proc.Start()) throw new InvalidOperationException("Failed to start ps2EntryRunner.exe.");
                        proc.BeginOutputReadLine();
                        proc.BeginErrorReadLine();
                        proc.WaitForExit();
                        exitCode = proc.ExitCode;
                        lock (errWriter) { FlushBoundedLogTail(errWriter, errLog); }
                        lock (outWriter) { FlushBoundedLogTail(outWriter, outLog); }
                    }
                    SyncRunnerIniToRuntime(runnerExe);
                    if (exitCode == 75 && ++restartCount <= 16) continue;
                    break;
                }
                SyncRuntimeSettingsToExternal();
                return exitCode;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex.GetBaseException().Message); return 1; }
        }

        public int Run(bool renderOnly, bool renderSettings, bool renderCompat, string renderThemeOverride = null, int renderSettingsTab = 1, string renderLangOverride = null, int renderControlsMode = 0)
        {
            if (!string.IsNullOrEmpty(renderThemeOverride))
                _settings["PS2X_THEME"] = renderThemeOverride;
            if (!string.IsNullOrEmpty(renderLangOverride))
            {
                _settings["PS2X_LANG"] = renderLangOverride;
                LauncherI18n.SetLangSetting(renderLangOverride);
            }
            BuildWindow();
            if (renderOnly)
            {
                _window.Show();
                if (renderSettings)
                {
                    OpenSettingsModal(Math.Max(0, Math.Min(5, renderSettingsTab)));
                    if (renderSettingsTab == 4 && renderControlsMode == 1)
                        SetControlsMode(1);
                    if (!string.IsNullOrEmpty(renderLangOverride))
                    {
                        _settings["PS2X_LANG"] = renderLangOverride;
                        LauncherI18n.SetLangSetting(renderLangOverride);
                        ApplyLocalization();
                    }
                    if (!string.IsNullOrEmpty(renderThemeOverride))
                        ApplyTheme(renderThemeOverride);
                }
                else if (renderCompat)
                {
                    RunSystemCompatibilityCheck();
                    var until = DateTime.UtcNow.AddMilliseconds(2200);
                    while (DateTime.UtcNow < until)
                    {
                        _window.Dispatcher.Invoke(DispatcherPriority.Background, new Action(delegate { }));
                        Thread.Sleep(40);
                    }
                }
                else
                {
                    var until = DateTime.UtcNow.AddMilliseconds(1200);
                    while (DateTime.UtcNow < until)
                    {
                        _window.Dispatcher.Invoke(DispatcherPriority.Background, new Action(delegate { }));
                        Thread.Sleep(40);
                    }
                }
                _window.UpdateLayout();
                var rtb = new RenderTargetBitmap((int)_window.ActualWidth, (int)_window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                rtb.Render((Visual)_window.Content);
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(rtb));
                string tabSuffix = (renderSettings && renderSettingsTab != 1) ? ("-tab" + renderSettingsTab) : "";
                string langSuffix = !string.IsNullOrEmpty(renderLangOverride) ? ("-" + renderLangOverride) : "";
                string suffix = !string.IsNullOrEmpty(renderThemeOverride) ? ("-" + renderThemeOverride) : "";
                string outName = (renderCompat ? "compat-panel" : renderSettings ? "settings-panel" : "prototype") + tabSuffix + langSuffix + suffix + ".png";
                using (var fs = File.Create(System.IO.Path.Combine(_dataDir, outName)))
                    enc.Save(fs);
                _settingsSessionOpen = false;
                _window.Close();
                return 0;
            }

            _timer.Start();
            _window.ContentRendered += (s, e) => StartUpdateCheck(false);
            _window.Show();
            Dispatcher.Run();
            return 0;
        }
    }

    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            bool checkOnly = false;
            bool renderOnly = false;
            bool renderSettings = false;
            bool renderCompat = false;
            string renderThemeOverride = null;
            int renderSettingsTab = 1;
            int renderControlsMode = 0;
            string renderLangOverride = null;
            bool prepareMode = false;
            bool playMode = false;
            string gameArg = null;
            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];
                if (arg == "--check") checkOnly = true;
                else if (arg == "--render-only") renderOnly = true;
                else if (arg == "--render-settings") { renderOnly = true; renderSettings = true; }
                else if (arg == "--render-compat") { renderOnly = true; renderCompat = true; }
                else if (arg == "--render-dark") { renderOnly = true; renderThemeOverride = "dark"; }
                else if (arg == "--render-light") { renderOnly = true; renderThemeOverride = "light"; }
                else if (arg.StartsWith("--render-tab=", StringComparison.OrdinalIgnoreCase))
                {
                    int parsedTab;
                    if (int.TryParse(arg.Substring("--render-tab=".Length), out parsedTab))
                        renderSettingsTab = parsedTab;
                }
                else if (arg.StartsWith("--render-lang=", StringComparison.OrdinalIgnoreCase))
                    renderLangOverride = arg.Substring("--render-lang=".Length).Trim().ToLowerInvariant();
                else if (string.Equals(arg, "--render-controls-mode=gamepad", StringComparison.OrdinalIgnoreCase))
                    renderControlsMode = 1;
                else if (arg == "--prepare") prepareMode = true;
                else if (arg == "--play") playMode = true;
                else if (arg.StartsWith("--game=", StringComparison.OrdinalIgnoreCase)) gameArg = arg.Substring("--game=".Length);
                else if (string.Equals(arg, "--game", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length) gameArg = args[++i];
            }

            string baseDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar);
            string launcherDir = baseDir;
            string rootDir = baseDir;
            if (Directory.Exists(System.IO.Path.Combine(baseDir, "launcher", "assets")))
            {
                launcherDir = System.IO.Path.Combine(baseDir, "launcher");
                rootDir = baseDir;
            }
            else if (Directory.Exists(System.IO.Path.Combine(baseDir, "assets")))
            {
                launcherDir = baseDir;
                rootDir = System.IO.Path.GetDirectoryName(baseDir);
            }

            if (prepareMode) return new LauncherApp(rootDir, launcherDir).RunPrepareCli(gameArg);
            if (playMode) return new LauncherApp(rootDir, launcherDir).RunPlayCli();

            try
            {
                string assetsDir = System.IO.Path.Combine(launcherDir, "assets");
                foreach (string asset in new[] { "launcher.ico", "project-sword.ico" })
                {
                    if (!File.Exists(System.IO.Path.Combine(assetsDir, asset)))
                        throw new FileNotFoundException("Launcher asset is missing: " + asset);
                }
                if (checkOnly) return 0;

                NativeMethods.SetCurrentProcessExplicitAppUserModelID("ProjectGeoFortress.Launcher");

                bool createdNew;
                using (var mutex = new Mutex(false, @"Local\GeoFortressLauncherUI", out createdNew))
                {
                    bool locked = false;
                    if (!renderOnly)
                    {
                        try { locked = mutex.WaitOne(0); }
                        catch (AbandonedMutexException) { locked = true; }
                        if (!locked)
                        {
                            IntPtr existingHwnd = NativeMethods.FindExistingLauncherWindow();
                            if (existingHwnd != IntPtr.Zero)
                            {
                                NativeMethods.ShowWindow(existingHwnd, NativeMethods.IsIconic(existingHwnd) ? 9 : 5);
                                NativeMethods.SetForegroundWindow(existingHwnd);
                                return 0;
                            }
                            LauncherI18n.SetLangSetting("auto");
                            MessageBox.Show(LauncherI18n.Tr("The launcher is already open."), "Project Geo-Fortress", MessageBoxButton.OK, MessageBoxImage.Information);
                            return 0;
                        }
                    }
                    try
                    {
                        var app = new LauncherApp(rootDir, launcherDir, renderOnly);
                        return app.Run(renderOnly, renderSettings, renderCompat, renderThemeOverride, renderSettingsTab, renderLangOverride, renderControlsMode);
                    }
                    finally
                    {
                        if (locked) mutex.ReleaseMutex();
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "Project Geo-Fortress", MessageBoxButton.OK, MessageBoxImage.Error);
                return 1;
            }
        }
    }
}
