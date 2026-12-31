using Godot;
using System.IO;

namespace EnsembleRoot.Common.Diagnostics;

internal static class BootTrace
{
    private static readonly object Gate = new();
    private static string? _path;
    public static void Mark(string stage)
    {
        try
        {
            var line = $"{DateTime.UtcNow:O} {stage}";
            Console.WriteLine("FORMNIX_BOOT " + line);
            lock (Gate)
            {
                _path ??= ProjectSettings.GlobalizePath("user://boot_trace.txt");
                using var stream = new FileStream(_path, FileMode.Append, System.IO.FileAccess.Write, FileShare.Read);
                using var writer = new StreamWriter(stream);
                writer.WriteLine(line);
                writer.Flush();
                stream.Flush(true);
            }
        }
        catch { /* Diagnostics must never turn into a startup failure. */ }
    }
    public static string Read()
    {
        lock (Gate)
        {
            try
            {
                var previous = ProjectSettings.GlobalizePath("user://boot_trace_previous.txt");
                var current = ProjectSettings.GlobalizePath("user://boot_trace.txt");
                var native = ProjectSettings.GlobalizePath("user://boot_native.txt");
                var oldNative = ProjectSettings.GlobalizePath("user://boot_native_previous.txt");
                string Text(string path) => File.Exists(path) ? File.ReadAllText(path) : "-";
                return "NATIVE PREVIOUS\n" + Text(oldNative) + "\nNATIVE CURRENT\n" + Text(native) + "\nPREVIOUS\n" + Text(previous) + "\nCURRENT\n" + Text(current);
            }
            catch { return "Boot log unavailable"; }
        }
    }
}
