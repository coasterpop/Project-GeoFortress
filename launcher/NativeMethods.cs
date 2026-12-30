using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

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

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool MoveFileExW(string lpExistingFileName, string lpNewFileName, uint dwFlags);

        public const uint MOVEFILE_REPLACE_EXISTING = 0x1;
        public const uint MOVEFILE_WRITE_THROUGH = 0x8;

        [DllImport("kernel32.dll")]
        public static extern bool IsProcessorFeaturePresent(int processorFeature);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr LoadLibraryW(string lpLibFileName);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool FreeLibrary(IntPtr hModule);

        [DllImport("ntdll.dll", SetLastError = false)]
        public static extern int NtSuspendProcess(IntPtr processHandle);

        [DllImport("ntdll.dll", SetLastError = false)]
        public static extern int NtResumeProcess(IntPtr processHandle);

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
}
