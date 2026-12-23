using System.Diagnostics;
using KeyPeck.Core;

namespace KeyPeck;

internal static class ProcessCatalog
{
    public static List<string> RunningNames()
    {
        Process[] processes;
        try
        {
            processes = Process.GetProcesses();
        }
        catch
        {
            return new List<string>();
        }

        var names = new List<string>(processes.Length);
        try
        {
            foreach (var process in processes)
            {
                try
                {
                    names.Add(process.ProcessName);
                }
                catch
                {
                }
            }
        }
        finally
        {
            foreach (var process in processes)
            {
                process.Dispose();
            }
        }

        return ProcessNameList.NormalizeSorted(names);
    }
}
