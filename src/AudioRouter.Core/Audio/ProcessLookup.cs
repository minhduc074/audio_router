using System.Diagnostics;
using AudioRouter.Core.Interop;

namespace AudioRouter.Core.Audio;

public static class ProcessLookup
{
    public static ProcessInfo Resolve(uint pid)
    {
        if (pid == 0)
        {
            return ProcessInfo.System;
        }

        var path = ProcessPath.TryGet(pid);
        var exeName = string.IsNullOrEmpty(path) ? string.Empty : Path.GetFileName(path);
        var display = exeName;

        if (string.IsNullOrEmpty(exeName))
        {
            try
            {
                using var process = Process.GetProcessById((int)pid);
                exeName = process.ProcessName + ".exe";
                display = process.ProcessName;
            }
            catch
            {
                exeName = pid.ToString();
                display = exeName;
            }
        }
        else
        {
            display = DescribeFile(path, exeName);
        }

        return new ProcessInfo
        {
            Pid = pid,
            ExeName = exeName,
            ExePath = path,
            DisplayName = display,
        };
    }

    public static string DescribeFile(string path, string fallback)
    {
        if (string.IsNullOrEmpty(path))
        {
            return fallback;
        }

        try
        {
            var description = FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim();
            if (!string.IsNullOrWhiteSpace(description))
            {
                return description;
            }
        }
        catch
        {
            // protected process or missing version resource
        }

        return fallback;
    }

    public static IReadOnlyList<ProcessInfo> EnumerateWindowedProcesses()
    {
        var result = new Dictionary<string, ProcessInfo>(StringComparer.OrdinalIgnoreCase);
        var self = (uint)Environment.ProcessId;

        foreach (var process in Process.GetProcesses())
        {
            try
            {
                if ((uint)process.Id == self || string.IsNullOrEmpty(process.MainWindowTitle))
                {
                    continue;
                }

                var info = Resolve((uint)process.Id);
                if (string.IsNullOrEmpty(info.ExeName))
                {
                    continue;
                }

                var key = string.IsNullOrEmpty(info.ExePath) ? info.ExeName : info.ExePath;
                result.TryAdd(key, info);
            }
            catch
            {
                // process exited or is protected
            }
            finally
            {
                process.Dispose();
            }
        }

        return result.Values
            .OrderBy(i => i.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }
}
