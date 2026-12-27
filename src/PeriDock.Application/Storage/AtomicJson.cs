using System.Text.Json;

namespace PeriDock.Application.Storage;

internal static class AtomicJson
{
    public static void Write<T>(string path, string? backup, T value, JsonSerializerOptions format, int limit,
        JsonSerializerOptions? compact = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(file, value, format);
                if (file.Length > limit && compact != null)
                {
                    // Preserve all entries. Only discard whitespace in the private
                    // staging file if pretty printing alone would exceed the read cap.
                    file.SetLength(0);
                    file.Position = 0;
                    JsonSerializer.Serialize(file, value, compact);
                }
                if (file.Length > limit) throw new InvalidDataException();
                file.Flush(flushToDisk: true);
            }
            if (File.Exists(path)) File.Replace(temp, path, backup);
            else File.Move(temp, path);
        }
        finally
        {
            try { File.Delete(temp); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
