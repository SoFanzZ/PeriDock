using System.Globalization;
using System.IO;
using PeriDock.Application;
using PeriDock.Application.Storage;

namespace PeriDock.Benchmarks;

// Count completed, atomic JSON replacements, not calls to Schedule or physical SSD writes.
internal sealed class SettingsBurst(JsonSettings store) : ISettingsStore
{
    private int writes;
    private long bytes;

    public LoadedSettings Load() => store.Load();

    public void Save(Preferences value)
    {
        store.Save(value);
        bytes += new FileInfo(store.FilePath).Length;
        writes++;
    }

    internal static async Task RunAsync()
    {
        var home = Directory.CreateTempSubdirectory("PeriDock-settings-bench-");
        try
        {
            var disk = new JsonSettings(home.FullName);
            var output = new SettingsBurst(disk);
            var prefs = new Preferences();
            const int groups = 6, batch = 6;
            for (int i = 0; i < batch; i++) prefs.Devices[Key(i)] = new("外设 " + Key(i));
            disk.Save(prefs); // Exclude serializer startup.
            int failures = 0;
            await using (var writer = new SettingsWriter(output))
            {
                writer.Failed += () => failures++;
                for (int group = 0; group < groups; group++)
                {
                    if (group > 0) await Task.Delay(230);
                    for (int i = 0; i < batch; i++)
                    {
                        if (i > 0) await Task.Delay(8);
                        prefs.OfflineLevels[Key(i)] = 1 + group * batch + i;
                        writer.Schedule(prefs);
                    }
                }
            } // No wait after the last reading.
            var final = output.Load();
            if (failures != 0 || final.Status != LoadStatus.Loaded ||
                !prefs.OfflineLevels.All(x => final.Value.OfflineLevels.GetValueOrDefault(x.Key) == x.Value))
                throw new InvalidDataException();
            Console.WriteLine($"scheduled={groups * batch},saves={output.writes},jsonBytes={output.bytes},lastBatchVerified=true");
        }
        finally { home.Delete(recursive: true); }
    }

    private static string Key(int i) => "demo-" + i.ToString(CultureInfo.InvariantCulture);
}
