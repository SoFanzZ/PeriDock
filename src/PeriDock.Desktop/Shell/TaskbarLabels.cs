using System.Globalization;
using PeriDock.Application;

namespace PeriDock.Desktop.Shell;

// Keep a label on a surviving tile when a neighbour goes offline. Store no
// battery data or offline entries. Percentage changes reuse the existing labels.
internal sealed class TaskbarLabels
{
    private readonly record struct Key(string Id, string Title, DeviceIcon Icon);
    private Key[] keys = [];
    private string[] labels = [];
    private static readonly char[] Separators = [' ', '-', '_', '/', '·', '(', ')', '（', '）'];

    internal IReadOnlyList<string> Resolve(IReadOnlyList<TaskbarDevice> devices)
    {
        static Key From(TaskbarDevice d) => new(d.Id, d.Title, d.DisplayIcon);
        if (keys.Length == devices.Count)
        {
            int i = 0;
            while (i < keys.Length && keys[i] == From(devices[i])) i++;
            if (i == keys.Length) return labels;
        }
        var prior = new Dictionary<Key, string>();
        for (int i = 0; i < keys.Length; i++)
            if (labels[i].Length != 0) prior[keys[i]] = labels[i];
        keys = devices.Select(From).ToArray();
        labels = new string[keys.Length];
        foreach (var kind in Enumerable.Range(0, keys.Length).GroupBy(i => keys[i].Icon))
        {
            if (kind.Count() == 1)
            {
                int i = kind.First();
                labels[i] = prior.GetValueOrDefault(keys[i]) ?? "";
                continue;
            }
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            // A surviving numbered device must keep its number even when a
            // reconnect makes another model distinguishable by name again.
            foreach (int i in kind)
                if (prior.TryGetValue(keys[i], out var previous) && previous.StartsWith('#') && used.Add(previous))
                    labels[i] = previous;
            var groups = kind.GroupBy(i => Short(keys[i].Title.Trim(), false), StringComparer.OrdinalIgnoreCase);
            foreach (var group in groups)
            {
                var members = group.ToArray();
                if (members.Length == 1)
                {
                    int i = members[0];
                    if (labels[i] != null) continue;
                    string preferred = prior.GetValueOrDefault(keys[i]) ?? group.Key;
                    if (preferred.Length > 0 && used.Add(preferred)) labels[i] = preferred;
                    continue;
                }
                // Resolve unique suffixes first. Only the remaining ambiguous
                // devices need to compare the preceding token or use a number.
                var tokens = members.ToDictionary(i => i,
                    i => keys[i].Title.Split(Separators, StringSplitOptions.RemoveEmptyEntries));
                int length = tokens.Values.Min(t => t.Length);
                for (int offset = 1; offset <= length && members.Length > 0; offset++)
                {
                    var suffixes = members.GroupBy(i => Short(tokens[i][^offset], true), StringComparer.OrdinalIgnoreCase);
                    foreach (var suffix in suffixes)
                    {
                        if (suffix.Count() != 1) continue;
                        int i = suffix.First();
                        if (labels[i] == null && used.Add(suffix.Key)) labels[i] = suffix.Key;
                    }
                    members = members.Where(i => labels[i] == null || labels[i].StartsWith('#')).ToArray();
                }
            }
            foreach (int i in kind)
            {
                if (labels[i] != null) continue;
                int number = i + 1;
                while (!used.Add($"#{number}")) number++;
                labels[i] = $"#{number}";
            }
        }
        return labels;
    }

    private static string Short(string text, bool tail)
    {
        int limit = text.All(char.IsAscii) ? 3 : 2;
        var value = new StringInfo(text);
        int length = value.LengthInTextElements;
        return length <= limit ? text : value.SubstringByTextElements(tail ? length - limit : 0, limit);
    }
}
