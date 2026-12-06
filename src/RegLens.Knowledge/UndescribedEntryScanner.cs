using RegLens.Core.Abstractions;
using RegLens.Core.Knowledge;
using RegLens.Core.Registry;

namespace RegLens.Knowledge;

/// <summary>What to look at when listing entries that have no knowledge.</summary>
/// <param name="IncludeSubkeys">Walk the subtree instead of only the key's direct content.</param>
/// <param name="IncludeValues">Also report values, not only keys.</param>
/// <param name="MaxDepth">Levels below the start key to walk when <paramref name="IncludeSubkeys"/> is set.</param>
/// <param name="MaxEntries">Stop after this many undescribed entries.</param>
public sealed record UndescribedScanOptions(bool IncludeSubkeys, bool IncludeValues, int MaxDepth = 3, int MaxEntries = 2_000);

/// <summary>An entry that no knowledge record describes. Never carries registry data.</summary>
/// <param name="ParentContext">The nearest documented ancestor, if any, which is not a description of the entry itself.</param>
public sealed record UndescribedEntry(RegistryEntryIdentity Identity, InheritedKnowledge? ParentContext);

public sealed record UndescribedScanProgress(long KeysVisited, int Found, string CurrentPath);

public sealed record UndescribedScanResult(long KeysVisited, long AccessDenied, bool Truncated);

/// <summary>
/// Lists keys and values for which the resolver finds no knowledge, so the user can review them and choose which to
/// research. Reads names and types only; value data is never read into the result.
/// </summary>
public sealed class UndescribedEntryScanner(IRegistryReader reader, IKnowledgeResolver resolver)
{
    public UndescribedScanResult Scan(RegistryPath start, RegistryViewKind view, UndescribedScanOptions options, Action<UndescribedEntry> found,
        IProgress<UndescribedScanProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        long visited = 0, denied = 0;
        var count = 0;
        var stack = new Stack<(RegistryPath Path, int Depth)>();
        stack.Push((start, 0));

        bool Report(RegistryEntryIdentity identity)
        {
            var result = resolver.Resolve(identity);
            if (result.HasKnowledge) return true;
            if (count >= options.MaxEntries) return false;
            count++;
            found(new UndescribedEntry(identity, result.Inherited));
            return true;
        }

        while (stack.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (path, depth) = stack.Pop();
            visited++;
            if (visited % 50 == 0) progress?.Report(new UndescribedScanProgress(visited, count, path.FullPath));

            IReadOnlyList<string> children;
            IReadOnlyList<RegistryValueData> values;
            try
            {
                children = reader.GetSubKeyNames(path, view);
                values = options.IncludeValues ? reader.GetValues(path, view) : [];
            }
            catch (RegistryOperationException)
            {
                denied++;
                continue;
            }

            // The start key and hive roots are reported only through their content.
            foreach (var value in values.OrderBy(v => v.Name, StringComparer.OrdinalIgnoreCase))
            {
                if (value.Name.Length == 0) continue; // the default value is described with its key
                if (!Report(RegistryEntryIdentity.ForValue(path, value.Name, value.RawType, view)))
                    return new UndescribedScanResult(visited, denied, Truncated: true);
            }

            var ordered = children.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var name in ordered)
            {
                if (!Report(RegistryEntryIdentity.ForKey(path.Append(name), view)))
                    return new UndescribedScanResult(visited, denied, Truncated: true);
            }

            if (!options.IncludeSubkeys || depth >= options.MaxDepth) continue;
            for (var i = ordered.Count - 1; i >= 0; i--) stack.Push((path.Append(ordered[i]), depth + 1));
        }

        progress?.Report(new UndescribedScanProgress(visited, count, start.FullPath));
        return new UndescribedScanResult(visited, denied, Truncated: false);
    }
}
