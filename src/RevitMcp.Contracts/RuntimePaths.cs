using System;
using System.IO;

namespace RevitMcp.Contracts;

public static class RuntimePaths
{
    public static string StateDirectory => Environment.GetEnvironmentVariable("REVIT_MCP_STATE_DIR")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RevitMcp2021");
    public static string InstancesDirectory => Path.Combine(StateDirectory, "instances");
}

public sealed class RollingLog
{
    private readonly object gate = new object();
    private readonly string path;
    public RollingLog(string path) { this.path = path; }
    public void Write(string message)
    {
        try
        {
            lock (gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                if (File.Exists(path) && new FileInfo(path).Length > 2 * 1024 * 1024)
                {
                    if (File.Exists(path + ".1")) File.Delete(path + ".1");
                    File.Move(path, path + ".1");
                }
                File.AppendAllText(path, DateTime.UtcNow.ToString("O") + " " + message + Environment.NewLine);
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
