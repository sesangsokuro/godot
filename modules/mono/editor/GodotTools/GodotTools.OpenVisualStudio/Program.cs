using EnvDTE;
using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text.RegularExpressions;

namespace GodotTools.OpenVisualStudio {
    internal static class Program {
        [DllImport("ole32.dll")]
        private static extern int GetRunningObjectTable(int reserved, out IRunningObjectTable pprot);

        [DllImport("ole32.dll")]
        private static extern void CreateBindCtx(int reserved, out IBindCtx ppbc);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        private static void ShowHelp() {
            Console.WriteLine("Opens the file(s) in a Visual Studio instance that is editing the specified solution.");
            Console.WriteLine("If an existing instance for the solution is not found, a new one is created.");
            Console.WriteLine();
            Console.WriteLine("Usage:");
            Console.WriteLine("  GodotTools.OpenVisualStudio.exe solution [file[;line[;col]]...]");
            Console.WriteLine();
            Console.WriteLine("Lines and columns begin at one. Zero or lower will result in an error.");
            Console.WriteLine("If a line is specified but a column is not, the line is selected in the text editor.");
        }

        public static void open(string[] args) {
            try {
                Console.Error.WriteLine($"open : {args[0]} {args[1]}");
                string FileName1 = args[0];
                string[] strArray = args[1].Split(';');
                string FileName2 = NormalizePath(strArray[0]);
                int result;
                int.TryParse(strArray[1], out result);
                DTE activeObject = (DTE)Marshal.GetActiveObject("VisualStudio.DTE.15.0");
                if (activeObject.get_IsOpenFile("{9DDABE98-1D02-11D3-89A1-00C04F688DDE}", FileName1)) {
                    activeObject.MainWindow.Activate();
                    activeObject.ItemOperations.OpenFile(FileName2, "{7651A703-06E5-11D1-8EBD-00A0C90F26EA}");
                    ((TextSelection)activeObject.ActiveDocument.Selection).GotoLine(result, true);
                } else {
                    DTE dte = TryVisualStudioLaunch("VisualStudio.DTE.15.0");
                    dte.MainWindow.Activate();
                    dte.ItemOperations.OpenFile(FileName2, "{7651A703-06E5-11D1-8EBD-00A0C90F26EA}");
                    ((TextSelection)dte.ActiveDocument.Selection).GotoLine(result, true);
                }
            } catch (Exception ex) {
                Console.Write(ex.Message);
            }
        }

        [STAThread]
        private static int Main(string[] args) {
            if (args.Length == 0 || args[0] == "--help" || args[0] == "-h") {
                ShowHelp();
                return 0;
            }
            string str = NormalizePath(args[0]);
            DTE dte = FindInstanceEditingSolution(str);
            if (dte == null) {
                dte = TryVisualStudioLaunch("VisualStudio.DTE.15.0") ?? TryVisualStudioLaunch("VisualStudio.DTE.16.0");
                dte.UserControl = true;
                try {
                    dte.Solution.Open(str);
                } catch (ArgumentException ex) {
                    Console.Error.WriteLine("Solution.Open: Invalid path or file not found");
                    return 1;
                }
                dte.MainWindow.Visible = true;
            }
            MessageFilter.Register();
            try {
                for (int index = 1; index < args.Length; ++index) {
                    string[] strArray = args[index].Split(';');
                    string FileName = NormalizePath(strArray[0]);
                    try {
                        dte.ItemOperations.OpenFile(FileName);
                    } catch (ArgumentException ex) {
                        Console.Error.WriteLine("ItemOperations.OpenFile: Invalid path or file not found");
                        return 1;
                    }
                    if (strArray.Length > 1) {
                        int result1;
                        if (int.TryParse(strArray[1], out result1)) {
                            TextSelection selection = (TextSelection)dte.ActiveDocument.Selection;
                            if (strArray.Length > 2) {
                                int result2;
                                if (int.TryParse(strArray[2], out result2)) {
                                    selection.MoveToLineAndOffset(result1, result2);
                                } else {
                                    Console.Error.WriteLine("The column part of the argument must be a valid integer");
                                    return 1;
                                }
                            } else
                                selection.GotoLine(result1, true);
                        } else {
                            Console.Error.WriteLine("The line part of the argument must be a valid integer");
                            return 1;
                        }
                    }
                }
            } finally {
                Window mainWindow = dte.MainWindow;
                mainWindow.Activate();
                SetForegroundWindow(new IntPtr(mainWindow.HWnd));
                MessageFilter.Revoke();
            }
            return 0;
        }

        private static DTE TryVisualStudioLaunch(string version) {
            try {
                return (DTE)Activator.CreateInstance(Type.GetTypeFromProgID(version, true));
            } catch (COMException ex) {
                return (DTE)null;
            }
        }

        private static DTE FindInstanceEditingSolution(string solutionPath) {
            IRunningObjectTable pprot;
            if (GetRunningObjectTable(0, out pprot) != 0)
                return (DTE)null;
            try {
                IEnumMoniker ppenumMoniker;
                pprot.EnumRunning(out ppenumMoniker);
                ppenumMoniker.Reset();
                IMoniker[] rgelt = new IMoniker[1];
                while (ppenumMoniker.Next(1, rgelt, IntPtr.Zero) == 0) {
                    IBindCtx ppbc;
                    CreateBindCtx(0, out ppbc);
                    string ppszDisplayName;
                    try {
                        rgelt[0].GetDisplayName(ppbc, (IMoniker)null, out ppszDisplayName);
                    } finally {
                        Marshal.ReleaseComObject((object)ppbc);
                    }
                    object ppunkObject;
                    if (ppszDisplayName != null && Regex.IsMatch(ppszDisplayName, "!VisualStudio.DTE.1[5-7].0:[0-9]") && pprot.GetObject(rgelt[0], out ppunkObject) == 0 && ppunkObject is DTE instanceEditingSolution && instanceEditingSolution.Solution.FullName.Length > 0 && NormalizePath(instanceEditingSolution.Solution.FullName) == solutionPath)
                        return instanceEditingSolution;
                }
            } finally {
                Marshal.ReleaseComObject((object)pprot);
            }
            return (DTE)null;
        }

        private static string NormalizePath(string path) {
            return new Uri(Path.GetFullPath(path)).LocalPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).ToUpperInvariant();
        }

        private class MessageFilter : IOleMessageFilter {
            private static IOleMessageFilter _oldFilter;

            public static void Register() {
                int num = MessageFilter.CoRegisterMessageFilter((IOleMessageFilter)new MessageFilter(), out MessageFilter._oldFilter);
                if (num == 0)
                    return;
                Console.Error.WriteLine($"CoRegisterMessageFilter failed with error code: {num}");
            }

            public static void Revoke() {
                int num = MessageFilter.CoRegisterMessageFilter(MessageFilter._oldFilter, out IOleMessageFilter _);
                if (num == 0)
                    return;
                Console.Error.WriteLine($"CoRegisterMessageFilter failed with error code: {num}");
            }

            int IOleMessageFilter.HandleInComingCall(
              int dwCallType,
              IntPtr hTaskCaller,
              int dwTickCount,
              IntPtr lpInterfaceInfo) {
                return 0;
            }

            int IOleMessageFilter.RetryRejectedCall(
              IntPtr hTaskCallee,
              int dwTickCount,
              int dwRejectType) {
                return dwRejectType == 2 ? 99 : -1;
            }

            int IOleMessageFilter.MessagePending(
              IntPtr hTaskCallee,
              int dwTickCount,
              int dwPendingType) {
                return 2;
            }

            [DllImport("ole32.dll")]
            private static extern int CoRegisterMessageFilter(
              IOleMessageFilter newFilter,
              out IOleMessageFilter oldFilter);
        }

        [Guid("00000016-0000-0000-C000-000000000046")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        [ComImport]
        private interface IOleMessageFilter {
            [MethodImpl(MethodImplOptions.PreserveSig)]
            int HandleInComingCall(
              int dwCallType,
              IntPtr hTaskCaller,
              int dwTickCount,
              IntPtr lpInterfaceInfo);

            [MethodImpl(MethodImplOptions.PreserveSig)]
            int RetryRejectedCall(IntPtr hTaskCallee, int dwTickCount, int dwRejectType);

            [MethodImpl(MethodImplOptions.PreserveSig)]
            int MessagePending(IntPtr hTaskCallee, int dwTickCount, int dwPendingType);
        }
    }
}
