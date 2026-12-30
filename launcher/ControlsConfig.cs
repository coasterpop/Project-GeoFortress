using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Input;

namespace GeoFortress
{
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
        public bool MenuPointClick = false;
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
                MenuPointClick = MenuPointClick,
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
            if (MenuMouse != other.MenuMouse || MenuPointClick != other.MenuPointClick || CursorAutoHide != other.CursorAutoHide) return false;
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
            sb.Append("menu_point_click=").Append(MenuPointClick ? "1" : "0").Append("\n");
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
                    else if (k == "menu_point_click")
                    {
                        bool b;
                        if (TryParseBoolStrict(v, out b)) cfg.MenuPointClick = b;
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
                    string pointVal;
                    if (settingsIni.TryGetValue("PS2X_MENU_POINT_CLICK", out pointVal))
                    {
                        bool pointClick;
                        if (TryParseBoolStrict(pointVal, out pointClick))
                            cfg.MenuPointClick = pointClick;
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
                string pointVal;
                if (settingsIni.TryGetValue("PS2X_MENU_POINT_CLICK", out pointVal))
                {
                    bool pointClick;
                    if (TryParseBoolStrict(pointVal, out pointClick))
                        fallback.MenuPointClick = pointClick;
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
}
