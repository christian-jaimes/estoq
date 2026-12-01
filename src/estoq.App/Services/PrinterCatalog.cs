using System.Runtime.InteropServices;

namespace Estoq.App.Services;

/// <summary>The printers Windows knows, for the receipt printer choice in Settings > Store.</summary>
public static class PrinterCatalog
{
    private const int EnumLocal = 0x2;
    private const int EnumConnections = 0x4;
    private static readonly string[] VirtualPrinters = ["pdf", "xps", "onenote", "fax", "document writer"];

    /// <summary>PDF, XPS, OneNote and Fax printers cannot read ESC/POS, so receipts are never sent to them.</summary>
    public static bool IsVirtual(string name) =>
        VirtualPrinters.Any(word => name.Contains(word, StringComparison.OrdinalIgnoreCase));

    /// <summary>The installed printers that can take a receipt, sorted by name. Empty when Windows reports none.</summary>
    public static IReadOnlyList<string> Installed()
    {
        const int level = 4;
        EnumPrinters(EnumLocal | EnumConnections, null, level, IntPtr.Zero, 0, out var needed, out _);
        if (needed <= 0)
        {
            return [];
        }

        var buffer = Marshal.AllocHGlobal(needed);
        try
        {
            if (!EnumPrinters(EnumLocal | EnumConnections, null, level, buffer, needed, out _, out var count))
            {
                return [];
            }

            var names = new List<string>();
            var size = Marshal.SizeOf<PrinterInfo4>();
            for (var index = 0; index < count; index++)
            {
                var info = Marshal.PtrToStructure<PrinterInfo4>(buffer + (index * size));
                if (Marshal.PtrToStringUni(info.Name) is { Length: > 0 } name && !IsVirtual(name))
                {
                    names.Add(name);
                }
            }

            return names.Order(StringComparer.CurrentCultureIgnoreCase).ToList();
        }
        catch (Exception ex) when (ex is ArgumentException or AccessViolationException or DllNotFoundException)
        {
            return [];
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PrinterInfo4
    {
        public IntPtr Name;
        public IntPtr Server;
        public uint Attributes;
    }

    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool EnumPrinters(int flags, string? name, int level, IntPtr printers, int size, out int needed, out int returned);
}
