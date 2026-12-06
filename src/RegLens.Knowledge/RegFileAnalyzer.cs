using RegLens.Knowledge.Resources;
using RegLens.Core.Abstractions;
using RegLens.Core.Knowledge;
using RegLens.Core.RegFiles;
using RegLens.Core.Registry;
using RegLens.Core.Safety;

namespace RegLens.Knowledge;

/// <summary>What an operation in a .reg file would do to this computer.</summary>
public enum RegFileEffect
{
    CreateKey,
    KeyAlreadyExists,
    DeleteKey,
    KeyAlreadyAbsent,
    CreateValue,
    ModifyValue,
    ValueUnchanged,
    DeleteValue,
    ValueAlreadyAbsent,
    /// <summary>The current state could not be read, so the effect is unknown.</summary>
    Unknown,
}

/// <summary>One analyzed operation of a .reg file. Nothing here modifies the registry.</summary>
public sealed class RegFileAnalysisRow
{
    public required RegFileOperation Operation { get; init; }
    public required RegFileEffect Effect { get; init; }
    public required string ExistingText { get; init; }
    public required string ProposedText { get; init; }
    public RegistryValueData? ExistingValue { get; init; }
    public required RiskAssessment Risk { get; init; }
    public KnowledgeResolutionResult? Knowledge { get; init; }
    /// <summary>Documented meaning of the proposed data, when knowledge describes it.</summary>
    public string? ProposedMeaning { get; init; }
    public IReadOnlyList<string> Warnings { get; init; } = [];

    public bool ChangesRegistry => Effect is RegFileEffect.CreateKey or RegFileEffect.DeleteKey or RegFileEffect.CreateValue
        or RegFileEffect.ModifyValue or RegFileEffect.DeleteValue or RegFileEffect.Unknown;

    /// <summary>The registry operation that applies this row, or null when the row changes nothing.</summary>
    public RegistryOperation? ToRegistryOperation(RegistryViewKind view) => !ChangesRegistry ? null : Operation.Kind switch
    {
        RegFileOperationKind.CreateKey => RegistryOperation.CreateKey(Operation.KeyPath, view),
        RegFileOperationKind.DeleteKey => RegistryOperation.DeleteKey(Operation.KeyPath, view),
        RegFileOperationKind.SetValue => RegistryOperation.SetValue(Operation.KeyPath, Operation.Value!, view),
        RegFileOperationKind.DeleteValue => RegistryOperation.DeleteValue(Operation.KeyPath, Operation.ValueName ?? string.Empty, view),
        _ => null,
    };
}

/// <summary>
/// Explains a parsed .reg file against the current registry and the local knowledge base. Operations are simulated
/// in file order, so a value written to a key the file creates earlier is reported as a new value.
/// </summary>
public sealed class RegFileAnalyzer(IRegistryReader reader, IKnowledgeResolver resolver)
{
    private sealed record ValueState(bool Known, RegistryValueData? Value);

    public IReadOnlyList<RegFileAnalysisRow> Analyze(RegFileDocument document, RegistryViewKind view, CancellationToken cancellationToken = default)
    {
        // Simulated changes made by earlier operations of the same file.
        var keys = new Dictionary<RegistryPath, bool>();               // key -> exists after earlier operations
        var fresh = new HashSet<RegistryPath>();                       // keys created by the file: no values from the registry
        var deleted = new List<RegistryPath>();                        // keys deleted by the file
        var values = new Dictionary<(RegistryPath, string), RegistryValueData?>();
        var rows = new List<RegFileAnalysisRow>();

        bool? KeyExists(RegistryPath path)
        {
            if (keys.TryGetValue(path, out var known)) return known;
            if (deleted.Any(path.IsSameOrDescendantOf)) return false;
            try
            {
                return reader.KeyExists(path, view);
            }
            catch (RegistryOperationException)
            {
                return null;
            }
        }

        ValueState GetValue(RegistryPath path, string name)
        {
            if (values.TryGetValue((path, name.ToUpperInvariant()), out var simulated)) return new ValueState(true, simulated);
            var keyExists = KeyExists(path);
            if (keyExists is null) return new ValueState(false, null);
            if (keyExists == false || fresh.Contains(path)) return new ValueState(true, null);
            try
            {
                return new ValueState(true, reader.GetValue(path, name, view));
            }
            catch (RegistryOperationException)
            {
                return new ValueState(false, null);
            }
        }

        void CreateKey(RegistryPath path)
        {
            // Creating a key also creates its missing ancestors.
            foreach (var p in path.SelfAndAncestors())
            {
                var exists = KeyExists(p);
                if (exists != false) break; // exists, or cannot be read: nothing is assumed
                keys[p] = true;
                fresh.Add(p);
            }
        }

        void DeleteKey(RegistryPath path)
        {
            foreach (var k in keys.Keys.Where(k => k.IsSameOrDescendantOf(path)).ToList()) keys.Remove(k);
            foreach (var v in values.Keys.Where(v => v.Item1.IsSameOrDescendantOf(path)).ToList()) values.Remove(v);
            fresh.RemoveWhere(k => k.IsSameOrDescendantOf(path));
            deleted.Add(path);
        }

        foreach (var op in document.Operations)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var path = op.KeyPath;
            switch (op.Kind)
            {
                case RegFileOperationKind.CreateKey:
                {
                    var exists = KeyExists(path);
                    var knowledge = resolver.Resolve(RegistryEntryIdentity.ForKey(path, view));
                    rows.Add(new RegFileAnalysisRow
                    {
                        Operation = op,
                        Effect = exists switch { true => RegFileEffect.KeyAlreadyExists, false => RegFileEffect.CreateKey, _ => RegFileEffect.Unknown },
                        ExistingText = exists switch { true => Strings.KeyExists, false => Strings.KeyDoesNotExist, _ => Strings.CannotBeReadAccessDenied },
                        ProposedText = exists == true ? Strings.NoChange : Strings.KeyIsCreated,
                        Risk = Assess(path, RegistryOperationKind.CreateKey, knowledge),
                        Knowledge = knowledge,
                    });
                    if (exists == false) CreateKey(path);
                    break;
                }
                case RegFileOperationKind.DeleteKey:
                {
                    var exists = KeyExists(path);
                    var knowledge = resolver.Resolve(RegistryEntryIdentity.ForKey(path, view));
                    rows.Add(new RegFileAnalysisRow
                    {
                        Operation = op,
                        Effect = exists switch { true => RegFileEffect.DeleteKey, false => RegFileEffect.KeyAlreadyAbsent, _ => RegFileEffect.Unknown },
                        ExistingText = exists switch { true => Strings.KeyExists, false => Strings.KeyDoesNotExist, _ => Strings.CannotBeReadAccessDenied },
                        ProposedText = exists == false ? Strings.NoChange : Strings.KeyAndAllOfItsSubkeys_57f8,
                        Risk = Assess(path, RegistryOperationKind.DeleteKey, knowledge),
                        Knowledge = knowledge,
                    });
                    DeleteKey(path);
                    break;
                }
                case RegFileOperationKind.SetValue:
                {
                    var value = op.Value!;
                    var state = GetValue(path, value.Name);
                    var knowledge = resolver.Resolve(RegistryEntryIdentity.ForValue(path, value.Name, value.RawType, view));
                    var effect = !state.Known ? RegFileEffect.Unknown
                        : state.Value is null ? RegFileEffect.CreateValue
                        : state.Value.DataEquals(value) ? RegFileEffect.ValueUnchanged
                        : RegFileEffect.ModifyValue;
                    rows.Add(new RegFileAnalysisRow
                    {
                        Operation = op,
                        Effect = effect,
                        ExistingText = !state.Known ? Strings.CannotBeReadAccessDenied : state.Value is null ? Strings.NotPresent : Summarize(state.Value),
                        ExistingValue = state.Value,
                        ProposedText = Summarize(value),
                        Risk = Assess(path, RegistryOperationKind.SetValue, knowledge),
                        Knowledge = knowledge,
                        ProposedMeaning = knowledge.Record is RegistryValueKnowledge vk ? ValueInterpretationHelper.FindMatch(vk, value)?.Meaning : null,
                        Warnings = ValueConstraintChecker.Check(knowledge, value),
                    });
                    CreateKey(path);
                    values[(path, value.Name.ToUpperInvariant())] = value;
                    break;
                }
                case RegFileOperationKind.DeleteValue:
                {
                    var name = op.ValueName ?? string.Empty;
                    var state = GetValue(path, name);
                    var knowledge = resolver.Resolve(RegistryEntryIdentity.ForValue(path, name, state.Value?.RawType, view));
                    rows.Add(new RegFileAnalysisRow
                    {
                        Operation = op,
                        Effect = !state.Known ? RegFileEffect.Unknown : state.Value is null ? RegFileEffect.ValueAlreadyAbsent : RegFileEffect.DeleteValue,
                        ExistingText = !state.Known ? Strings.CannotBeReadAccessDenied : state.Value is null ? Strings.NotPresent : Summarize(state.Value),
                        ExistingValue = state.Value,
                        ProposedText = state.Known && state.Value is null ? Strings.NoChange : Strings.ValueIsDeleted,
                        Risk = Assess(path, RegistryOperationKind.DeleteValue, knowledge),
                        Knowledge = knowledge,
                    });
                    values[(path, name.ToUpperInvariant())] = null;
                    break;
                }
            }
        }
        return rows;
    }

    /// <summary>Risk from the registry area; knowledge risk is considered only when the knowledge is verified.</summary>
    private static RiskAssessment Assess(RegistryPath path, RegistryOperationKind kind, KnowledgeResolutionResult knowledge) =>
        RiskClassifier.Classify(path, kind,
            knowledge.Record is { } r && knowledge.EffectiveStatus == VerificationStatus.Verified ? r.RiskLevel : RiskLevel.Unknown);

    private static string Summarize(RegistryValueData value) => $"{value.TypeName}: {RegistryValueFormatter.FormatForList(value, 200)}";
}
