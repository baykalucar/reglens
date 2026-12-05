using System.Text.RegularExpressions;
using RegLens.Core.Registry;

namespace RegLens.Knowledge;

/// <summary>An equivalent location whose knowledge also applies to the requested path.</summary>
public sealed record PathAlias(RegistryPath Path, string? Note);

/// <summary>
/// Documented registry equivalences used during knowledge lookup:
/// WOW64 redirection (<c>SOFTWARE\WOW6432Node</c>), user hives loaded under <c>HKEY_USERS</c>,
/// the merged <c>HKEY_CLASSES_ROOT</c> view and <c>ControlSet00n</c> versus <c>CurrentControlSet</c>.
/// </summary>
public static partial class KnowledgePathAliases
{
    public static IReadOnlyList<PathAlias> GetCandidates(RegistryPath path)
    {
        var result = new List<PathAlias> { new(path, null) };
        var queue = new Queue<PathAlias>();
        queue.Enqueue(result[0]);

        while (queue.Count > 0 && result.Count < 8)
        {
            var current = queue.Dequeue();
            foreach (var alias in Direct(current.Path))
            {
                if (result.Any(r => r.Path == alias.Path)) continue;
                var note = current.Note is null ? alias.Note : current.Note + " " + alias.Note;
                var combined = new PathAlias(alias.Path, note);
                result.Add(combined);
                queue.Enqueue(combined);
            }
        }
        return result;
    }

    private static IEnumerable<PathAlias> Direct(RegistryPath path)
    {
        var segs = path.Segments;

        // HKLM\SOFTWARE\WOW6432Node\X -> HKLM\SOFTWARE\X
        if (path.Hive == RegistryHive.LocalMachine && segs.Count >= 2 &&
            Eq(segs[0], "SOFTWARE") && Eq(segs[1], "WOW6432Node"))
        {
            yield return new PathAlias(Build(RegistryHive.LocalMachine, ["SOFTWARE", .. segs.Skip(2)]),
                "Matched through WOW64 redirection: WOW6432Node holds the 32-bit view of the corresponding SOFTWARE key.");
        }

        // HKLM\SYSTEM\ControlSet00n\X -> HKLM\SYSTEM\CurrentControlSet\X
        if (path.Hive == RegistryHive.LocalMachine && segs.Count >= 2 && Eq(segs[0], "SYSTEM") && ControlSetRegex().IsMatch(segs[1]))
        {
            yield return new PathAlias(Build(RegistryHive.LocalMachine, ["SYSTEM", "CurrentControlSet", .. segs.Skip(2)]),
                $"Matched through CurrentControlSet: {segs[1]} is a stored control set; CurrentControlSet refers to the one in use.");
        }

        if (path.Hive == RegistryHive.Users && segs.Count >= 1)
        {
            // HKU\<SID>_Classes\X -> HKCU\Software\Classes\X
            if (segs[0].EndsWith("_Classes", StringComparison.OrdinalIgnoreCase))
            {
                yield return new PathAlias(Build(RegistryHive.CurrentUser, ["Software", "Classes", .. segs.Skip(1)]),
                    "Matched through the per-user classes hive (HKEY_CURRENT_USER\\Software\\Classes of that user).");
            }
            // HKU\<SID>\X -> HKCU\X
            else if (segs.Count >= 1 && (SidRegex().IsMatch(segs[0]) || Eq(segs[0], ".DEFAULT")))
            {
                yield return new PathAlias(Build(RegistryHive.CurrentUser, segs.Skip(1)),
                    "Matched through HKEY_CURRENT_USER: this is the profile hive of a user loaded under HKEY_USERS.");
            }
        }

        // HKCU\Software\Classes\X and HKLM\SOFTWARE\Classes\X -> HKCR\X
        if ((path.Hive is RegistryHive.CurrentUser or RegistryHive.LocalMachine) && segs.Count >= 2 && Eq(segs[0], "Software") && Eq(segs[1], "Classes"))
        {
            yield return new PathAlias(Build(RegistryHive.ClassesRoot, segs.Skip(2)),
                "Matched through HKEY_CLASSES_ROOT, which merges HKLM\\SOFTWARE\\Classes and HKCU\\Software\\Classes.");
        }
    }

    private static RegistryPath Build(RegistryHive hive, IEnumerable<string> segments)
    {
        var p = RegistryPath.Root(hive);
        foreach (var s in segments) p = p.Append(s);
        return p;
    }

    private static bool Eq(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"^ControlSet\d{3}$", RegexOptions.IgnoreCase)]
    private static partial Regex ControlSetRegex();

    [GeneratedRegex(@"^S-1-\d+(-\d+)+$", RegexOptions.IgnoreCase)]
    private static partial Regex SidRegex();
}
