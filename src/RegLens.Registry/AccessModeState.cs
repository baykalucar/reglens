namespace RegLens.Registry;

/// <summary>Application-wide access mode. RegLens starts read-only; editing must be enabled explicitly.</summary>
public sealed class AccessModeState
{
    private bool _editingEnabled;

    public bool IsEditingEnabled
    {
        get => _editingEnabled;
        set
        {
            if (_editingEnabled == value) return;
            _editingEnabled = value;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public event EventHandler? Changed;
}
