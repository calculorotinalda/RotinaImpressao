using System.Runtime.InteropServices;

namespace RotinaImpressao.PrinterManager.Interop;

internal static class WinSpoolInterop
{
    public const int PRINTER_ACCESS_ADMINISTER = 0x00000004;
    public const int PRINTER_ACCESS_USE = 0x00000008;
    public const int STANDARD_RIGHTS_REQUIRED = 0x000F0000;
    public const int PRINTER_ALL_ACCESS = STANDARD_RIGHTS_REQUIRED | PRINTER_ACCESS_ADMINISTER | PRINTER_ACCESS_USE;

    public const uint PRINTER_CONTROL_PAUSE = 1;
    public const uint PRINTER_CONTROL_RESUME = 2;
    public const uint PRINTER_CONTROL_PURGE = 3;

    public const uint JOB_CONTROL_PAUSE = 1;
    public const uint JOB_CONTROL_RESUME = 2;
    public const uint JOB_CONTROL_CANCEL = 3;
    public const uint JOB_CONTROL_RESTART = 4;
    public const uint JOB_CONTROL_DELETE = 5;

    // Printer attributes
    public const uint PRINTER_ATTRIBUTE_QUEUED = 0x00000001;
    public const uint PRINTER_ATTRIBUTE_DIRECT = 0x00000002;
    public const uint PRINTER_ATTRIBUTE_DEFAULT = 0x00000004;
    public const uint PRINTER_ATTRIBUTE_SHARED = 0x00000008;
    public const uint PRINTER_ATTRIBUTE_NETWORK = 0x00000010;
    public const uint PRINTER_ATTRIBUTE_LOCAL = 0x00000040;
    public const uint PRINTER_ATTRIBUTE_KEEPPRINTEDJOBS = 0x00000100;
    public const uint PRINTER_ATTRIBUTE_WORK_OFFLINE = 0x00000400;
    public const uint PRINTER_ATTRIBUTE_ENABLE_BIDI = 0x00000800;
    public const uint PRINTER_ATTRIBUTE_PUBLISHED = 0x00002000;

    // Job status masks
    public const uint JOB_STATUS_PAUSED = 0x00000001;
    public const uint JOB_STATUS_ERROR = 0x00000002;
    public const uint JOB_STATUS_DELETING = 0x00000004;
    public const uint JOB_STATUS_SPOOLING = 0x00000008;
    public const uint JOB_STATUS_PRINTING = 0x00000010;
    public const uint JOB_STATUS_OFFLINE = 0x00000020;
    public const uint JOB_STATUS_PAPEROUT = 0x00000040;
    public const uint JOB_STATUS_PRINTED = 0x00000080;
    public const uint JOB_STATUS_DELETED = 0x00000100;
    public const uint JOB_STATUS_BLOCKED_DEVQ = 0x00000200;
    public const uint JOB_STATUS_USER_INTERVENTION = 0x00000400;
    public const uint JOB_STATUS_RESTART = 0x00000800;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct PRINTER_DEFAULTS
    {
        public string? pDatatype;
        public IntPtr pDevMode;
        public int DesiredAccess;
    }

    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool OpenPrinter(string pPrinterName, out IntPtr phPrinter, ref PRINTER_DEFAULTS pDefault);

    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool OpenPrinter(string pPrinterName, out IntPtr phPrinter, IntPtr pDefault);

    [DllImport("winspool.drv", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool ClosePrinter(IntPtr hPrinter);

    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetPrinter(IntPtr hPrinter, uint level, IntPtr pPrinter, uint command);

    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetDefaultPrinter(string pszPrinter);

    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetJob(IntPtr hPrinter, int jobId, int level, IntPtr pJob, uint command);

    public static bool TryExecutePrinterCommand(string printerName, uint command, out int win32Error)
    {
        win32Error = 0;
        var defaults = new PRINTER_DEFAULTS { DesiredAccess = PRINTER_ALL_ACCESS };
        if (!OpenPrinter(printerName, out var handle, ref defaults))
        {
            defaults.DesiredAccess = PRINTER_ACCESS_ADMINISTER;
            if (!OpenPrinter(printerName, out handle, ref defaults))
            {
                if (!OpenPrinter(printerName, out handle, IntPtr.Zero))
                {
                    win32Error = Marshal.GetLastWin32Error();
                    return false;
                }
            }
        }

        try
        {
            var ok = SetPrinter(handle, 0, IntPtr.Zero, command);
            if (!ok)
                win32Error = Marshal.GetLastWin32Error();
            return ok;
        }
        finally
        {
            ClosePrinter(handle);
        }
    }

    public static bool TryExecuteJobCommand(string printerName, int jobId, uint command, out int win32Error)
    {
        win32Error = 0;
        var defaults = new PRINTER_DEFAULTS { DesiredAccess = PRINTER_ALL_ACCESS };
        if (!OpenPrinter(printerName, out var handle, ref defaults))
        {
            if (!OpenPrinter(printerName, out handle, IntPtr.Zero))
            {
                win32Error = Marshal.GetLastWin32Error();
                return false;
            }
        }

        try
        {
            var ok = SetJob(handle, jobId, 0, IntPtr.Zero, command);
            if (!ok)
                win32Error = Marshal.GetLastWin32Error();
            return ok;
        }
        finally
        {
            ClosePrinter(handle);
        }
    }
}
