using PeriDock.Core;

namespace PeriDock.Application.Storage;

// No strings from devices, users, exception messages or paths can enter this log.
public enum LogEvent { Startup, Shutdown, Scan, Read, SettingsLoad, SettingsSave, Watcher, Notification, Shell, Recovery }

public sealed class LocalLog(string directory, long maxLength = 128 * 1024)
{
    private readonly object gate = new();
    public void Write(LogEvent action, Failure failure = Failure.None)
    {
        lock (gate)
        {
            try
            {
                Directory.CreateDirectory(directory);
                string path = Path.Combine(directory, "events.log");
                var next = $"{DateTimeOffset.UtcNow:O} {action} {failure}\n";
                if (File.Exists(path) && new FileInfo(path).Length + next.Length > maxLength)
                    File.Move(path, path + ".1", true);
                File.AppendAllText(path, next);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
