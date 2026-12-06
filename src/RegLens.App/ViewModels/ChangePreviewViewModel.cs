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

    public string RiskText => Preview.Risk.Level == RiskLevel.Unknown ? "Unknown" : Preview.Risk.Level.ToString();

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
        ? "I understand that the key and all of its subkeys and values will be deleted."
        : "I understand that this change can affect how Windows or applications work.";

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
        BackupScope.Value => "The current state of the value, including whether it exists, is saved before the change.",
        BackupScope.Key => "The current state of the key is saved before the change.",
        _ => "The key and its complete subtree (all subkeys and values) are saved before the change.",
    };

    public string UndoText =>
        "The change can be undone from Edit > Change History. Undo is refused if the entry is changed again afterwards, " +
        "so later changes are never overwritten. Backups of deleted keys include their owner and permissions (not " +
        "auditing settings); restoring a different owner requires administrator rights. Programs that already read the " +
        "old data are not notified.";
}
