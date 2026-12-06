using RegLens.App.Resources;
using RegLens.App.Infrastructure;
using RegLens.Core.Knowledge;
using RegLens.Core.Registry;
using RegLens.Registry;

namespace RegLens.App.ViewModels;

/// <summary>What the change preview dialog shows before the user approves a modification.</summary>
public sealed class ChangePreviewViewModel : ObservableObject
{
    private bool _acknowledged;

    public ChangePreviewViewModel(ChangePreview preview, IReadOnlyList<string> knowledgeWarnings)
    {
        Preview = preview;
        Warnings = knowledgeWarnings.Concat(preview.Warnings).Distinct().ToList();
    }

    public ChangePreview Preview { get; }

    public string Description => Preview.Description;

    public string RiskKey => Preview.Risk.Level.ToString();

    public string RiskText => DisplayNames.Risk(Preview.Risk.Level);

    public IReadOnlyList<string> RiskReasons => Preview.Risk.Reasons;

    public string Before => Preview.BeforeSummary;

    public string After => Preview.AfterSummary;

    public IReadOnlyList<string> Warnings { get; }

    public string? BlockingReason => Preview.BlockingReason;

    public bool CanApply => Preview.CanApply && (!RequiresAcknowledgement || _acknowledged);

    /// <summary>High and critical changes, and deleting a key, need an explicit check box in addition to Apply.</summary>
    public bool RequiresAcknowledgement => Preview.CanApply
        && (Preview.Risk.RequiresStrongConfirmation || Preview.Operation.Kind == RegistryOperationKind.DeleteKey);

    public string AcknowledgementText => Preview.Operation.Kind == RegistryOperationKind.DeleteKey
        ? Strings.IUnderstandThatTheKeyAnd_9d08
        : Strings.IUnderstandThatThisChangeCan_fd26;

    public bool Acknowledged
    {
        get => _acknowledged;
        set
        {
            if (Set(ref _acknowledged, value)) OnPropertyChanged(nameof(CanApply));
        }
    }

    public string BackupText => Preview.BackupScope switch
    {
        BackupScope.Value => Strings.TheCurrentStateOfTheValue_6ddd,
        BackupScope.Key => Strings.TheCurrentStateOfTheKey_caee,
        _ => Strings.TheKeyAndItsCompleteSubtree_4c6f,
    };

    public string UndoText =>
        Strings.TheChangeCanBeUndoneFrom_0150;
}
