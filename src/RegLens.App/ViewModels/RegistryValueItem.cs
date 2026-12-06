using RegLens.App.Resources;
using RegLens.App.Infrastructure;
using RegLens.Core.Knowledge;
using RegLens.Core.Registry;

namespace RegLens.App.ViewModels;

/// <summary>A row in the value list.</summary>
public sealed class RegistryValueItem : ObservableObject
{
    private KnowledgeResolutionResult? _knowledge;

    public RegistryValueItem(RegistryPath keyPath, RegistryViewKind view, RegistryValueData? data, bool isUnsetDefault = false)
    {
        KeyPath = keyPath;
        View = view;
        Data = data;
        IsUnsetDefault = isUnsetDefault;
    }

    /// <summary>The (Default) row Registry Editor shows when the default value does not exist.</summary>
    public static RegistryValueItem UnsetDefault(RegistryPath keyPath, RegistryViewKind view) => new(keyPath, view, null, true);

    public RegistryPath KeyPath { get; }

    public RegistryViewKind View { get; }

    /// <summary>Null for the synthetic unset default value.</summary>
    public RegistryValueData? Data { get; }

    public bool IsUnsetDefault { get; }

    public string ValueName => Data?.Name ?? string.Empty;

    public bool IsDefault => ValueName.Length == 0;

    public string DisplayName => RegistryValueFormatter.DisplayName(ValueName);

    public string TypeName => Data?.TypeName ?? "REG_SZ";

    public uint? RawType => Data?.RawType;

    /// <summary>Registry Editor shows the "ab" icon for REG_SZ, REG_EXPAND_SZ and REG_MULTI_SZ.</summary>
    public bool IsStringType => Data is null || RegValueTypeInfo.IsStringType(Data.RawType) || Data.RawType == (uint)RegValueType.MultiString;

    public string DataText => Data is null ? RegistryValueFormatter.ValueNotSet : RegistryValueFormatter.FormatForList(Data);

    public RegistryEntryIdentity Identity => RegistryEntryIdentity.ForValue(KeyPath, ValueName, RawType, View);

    public KnowledgeResolutionResult? Knowledge
    {
        get => _knowledge;
        set
        {
            if (!Set(ref _knowledge, value)) return;
            OnPropertyChanged(nameof(Description));
            OnPropertyChanged(nameof(KnowledgeStatusKey));
            OnPropertyChanged(nameof(KnowledgeStatusText));
            OnPropertyChanged(nameof(RiskKey));
            OnPropertyChanged(nameof(RiskText));
        }
    }

    public string Description => _knowledge?.Record is { } r ? r.ShortDescription ?? r.Title ?? string.Empty : string.Empty;

    public string KnowledgeStatusKey => _knowledge is null ? string.Empty : _knowledge.HasKnowledge ? _knowledge.EffectiveStatus.ToString() : "None";

    public string KnowledgeStatusText => _knowledge is null ? string.Empty : _knowledge.HasKnowledge ? _knowledge.EffectiveStatus.DisplayName() : Strings.NoKnowledge;

    public string RiskKey => _knowledge?.Record?.RiskLevel.ToString() ?? string.Empty;

    public string RiskText => _knowledge?.Record is { } r && r.RiskLevel != RiskLevel.Unknown ? DisplayNames.Risk(r.RiskLevel) : string.Empty;

    /// <summary>Sort key placing (Default) first, as Registry Editor does.</summary>
    public string SortName => IsDefault ? string.Empty : ValueName;
}
