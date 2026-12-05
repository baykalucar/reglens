using System.Globalization;
using RegLens.Core.Abstractions;
using RegLens.Core.Registry;

namespace RegLens.Registry;

public sealed record RegistrySearchCriteria(
    string Text,
    bool MatchKeys = true,
    bool MatchValueNames = true,
    bool MatchData = true,
    bool MatchWholeString = false,
    bool CaseSensitive = false);

public enum RegistrySearchMatchKind
{
    Key,
    ValueName,
    ValueData,
}

public sealed record RegistrySearchMatch(RegistryPath KeyPath, RegistrySearchMatchKind Kind, string? ValueName, string? Data);

public sealed record RegistrySearchProgress(long KeysVisited, long Matches, string CurrentPath, long AccessDenied);

/// <summary>Iterative, cancellable registry search. Runs on a background thread and never loads the full registry.</summary>
public sealed class RegistrySearchService(IRegistryReader reader)
{
    public Task<long> SearchAsync(
        RegistryPath root,
        RegistryViewKind view,
        RegistrySearchCriteria criteria,
        Action<RegistrySearchMatch> onMatch,
        IProgress<RegistrySearchProgress>? progress,
        CancellationToken cancellationToken) =>
        Task.Run(() => Search(root, view, criteria, onMatch, progress, cancellationToken), cancellationToken);

    public long Search(RegistryPath root, RegistryViewKind view, RegistrySearchCriteria criteria, Action<RegistrySearchMatch> onMatch,
        IProgress<RegistrySearchProgress>? progress, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(criteria.Text)) return 0;
        var comparison = criteria.CaseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        bool Matches(string? candidate) => candidate is not null &&
            (criteria.MatchWholeString ? string.Equals(candidate, criteria.Text, comparison) : candidate.Contains(criteria.Text, comparison));

        // Text with a backslash is a path fragment, such as "Explorer\Advanced": keys whose path contains it also match.
        var matchPaths = criteria.Text.Contains('\\');
        long visited = 0, matches = 0, denied = 0;
        var lastReport = Environment.TickCount64;
        var stack = new Stack<RegistryPath>();
        stack.Push(root);

        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var path = stack.Pop();
            visited++;

            if (path != root && criteria.MatchKeys && (Matches(path.Name) || (matchPaths && (Matches(path.FullPath) || Matches(path.ShortPath)))))
            {
                matches++;
                onMatch(new RegistrySearchMatch(path, RegistrySearchMatchKind.Key, null, null));
            }

            if (criteria.MatchValueNames || criteria.MatchData)
            {
                try
                {
                    foreach (var value in reader.GetValues(path, view))
                    {
                        if (criteria.MatchValueNames && value.Name.Length > 0 && Matches(value.Name))
                        {
                            matches++;
                            onMatch(new RegistrySearchMatch(path, RegistrySearchMatchKind.ValueName, value.Name, null));
                        }
                        else if (criteria.MatchData && DataMatches(value, Matches))
                        {
                            matches++;
                            onMatch(new RegistrySearchMatch(path, RegistrySearchMatchKind.ValueData, value.Name, RegistryValueFormatter.FormatForList(value, 200)));
                        }
                    }
                }
                catch (RegistryOperationException)
                {
                    denied++;
                }
            }

            try
            {
                var children = reader.GetSubKeyNames(path, view);
                for (var i = children.Count - 1; i >= 0; i--)
                {
                    if (children[i].Length is > 0 and <= RegistryPath.MaxKeyNameLength) stack.Push(path.Append(children[i]));
                }
            }
            catch (RegistryOperationException)
            {
                denied++;
            }

            var now = Environment.TickCount64;
            if (progress is not null && now - lastReport > 150)
            {
                lastReport = now;
                progress.Report(new RegistrySearchProgress(visited, matches, path.FullPath, denied));
            }
        }

        progress?.Report(new RegistrySearchProgress(visited, matches, root.FullPath, denied));
        return matches;
    }

    private static bool DataMatches(RegistryValueData value, Func<string?, bool> matches)
    {
        switch (value.RawType)
        {
            case (uint)RegValueType.String:
            case (uint)RegValueType.ExpandString:
                return matches(value.GetString());
            case (uint)RegValueType.MultiString:
                return value.GetMultiString()?.Any(matches) == true;
            case (uint)RegValueType.DWord:
            case (uint)RegValueType.DWordBigEndian:
            case (uint)RegValueType.QWord:
                return value.GetNumber() is { } n &&
                       (matches(n.ToString(CultureInfo.InvariantCulture)) || matches("0x" + n.ToString("x", CultureInfo.InvariantCulture)));
            default:
                return false;
        }
    }
}
