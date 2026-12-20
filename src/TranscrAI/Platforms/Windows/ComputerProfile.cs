using System.Management;
using System.Runtime.InteropServices;

namespace TranscrAI.Services;

public sealed record ComputerProfile(string Computer, string Processor, int Threads, int MemoryGb, string Graphics)
{
    public string Memory => MemoryGb > 0 ? $"{MemoryGb} GB" : "Onbekend";

    public static ComputerProfile Detect()
    {
        var ram = Read("Win32_PhysicalMemory", "Capacity") ?? Read("Win32_ComputerSystem", "TotalPhysicalMemory");
        var memory = long.TryParse(ram, out var bytes) ? (int)Math.Round(bytes / 1073741824d) : 0;
        return new ComputerProfile(
            Read("Win32_BaseBoard", "Product") ?? "Windows-pc",
            Read("Win32_Processor", "Name") ?? $"{Environment.ProcessorCount} logische processors",
            Environment.ProcessorCount, memory,
            Read("Win32_VideoController", "Name") ?? "Onbekend");
    }

    private static string? Read(string table, string column)
    {
        try
        {
            using var query = new ManagementObjectSearcher($"SELECT {column} FROM {table}");
            query.Options.Timeout = TimeSpan.FromSeconds(3);
            using var rows = query.Get();
            var names = new List<string>();
            foreach (ManagementObject row in rows)
            {
                using (row)
                    if (row[column]?.ToString()?.Trim() is { Length: > 0 } value)
                        names.Add(value);
            }
            if (names.Count == 0)
                return null;
            if (column == "Capacity")
                return names.Sum(name => long.TryParse(name, out var value) ? value : 0).ToString();
            return string.Join(" · ", names.Distinct());
        }
        catch (Exception ex) when (ex is ManagementException or COMException or UnauthorizedAccessException
            or InvalidOperationException or NotSupportedException or TimeoutException)
        {
            return null;
        }
    }
}
