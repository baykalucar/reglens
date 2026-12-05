using System.Globalization;
using RegLens.App.Infrastructure;
using RegLens.Core.Knowledge;
using RegLens.Core.Registry;
using RegLens.Knowledge;

namespace RegLens.App.ViewModels;

/// <summary>A documented value offered as a choice in the value editor.</summary>
public sealed record DocumentedChoice(string Value, string Meaning, ulong? Number)
{
    public string Display => Meaning.Length == 0 ? Value : $"{Value}  —  {Meaning}";

    public override string ToString() => Display;
}

/// <summary>
/// State of the value editor dialog. Parsing and building data are delegated to <see cref="RegistryValueEditing"/>;
/// constraint warnings come from verified knowledge only and never block the edit.
/// </summary>
public sealed class EditValueViewModel : ObservableObject
{
    private readonly KnowledgeResolutionResult? _knowledge;
    private readonly HashSet<string> _existingNames;
    private string _name;
    private string _text;
    private bool _isHex = true;
    private string? _error;
    private IReadOnlyList<string> _warnings = [];
    private DocumentedChoice? _selectedChoice;
    private RegistryValueData? _result;
    private readonly bool _asBinary;

    public EditValueViewModel(string name, uint rawType, RegistryValueData? current, KnowledgeResolutionResult? knowledge,
        bool isNew, bool isReadOnly, IEnumerable<string>? existingNames = null, bool asBinary = false)
    {
        _name = name;
        RawType = rawType;
        Current = current;
        _knowledge = knowledge;
        IsNew = isNew;
        IsReadOnly = isReadOnly;
        _existingNames = new HashSet<string>(existingNames ?? [], StringComparer.OrdinalIgnoreCase);
        EditorKind = RegistryValueEditing.EditorFor(rawType);

        // Data that cannot be shown faithfully in the type's editor (for example a DWORD with 3 bytes) is edited as binary.
        if (asBinary || (current is not null && EditorKind != ValueEditorKind.Binary && !CanEditNatively(current))) EditorKind = ValueEditorKind.Binary;
        _asBinary = asBinary;

        _text = current is null
            ? EditorKind == ValueEditorKind.Number ? "0" : string.Empty
            : EditorKind == ValueEditorKind.Binary
                ? RegistryValueFormatter.FormatHex(current.Data, int.MaxValue)
                : RegistryValueEditing.ToEditText(current, _isHex);

        if (knowledge?.Record is RegistryValueKnowledge record && knowledge.HasKnowledge)
        {
            Choices = record.SupportedValues
                .Select(s => new DocumentedChoice(s.Value, s.Meaning, ValueInterpretationHelper.TryParseNumber(s.Value, out var n) ? n : null))
                .Where(c => EditorKind != ValueEditorKind.Number || c.Number is not null)
                .ToList();
            ChoicesCaption = $"Documented values ({knowledge.EffectiveStatus.DisplayName()}: {record.Title ?? "knowledge entry"})";
        }
        else
        {
            Choices = [];
        }
        Validate();
    }

    public uint RawType { get; }

    public RegistryValueData? Current { get; }

    public bool IsNew { get; }

    public bool IsReadOnly { get; }

    public bool IsNameEditable => IsNew && !IsReadOnly;

    public ValueEditorKind EditorKind { get; }

    /// <summary>True when the data is malformed for its type and is therefore shown as bytes.</summary>
    public bool IsFallbackBinary => !_asBinary && EditorKind == ValueEditorKind.Binary && RegistryValueEditing.EditorFor(RawType) != ValueEditorKind.Binary;

    public string Title => _asBinary ? (IsReadOnly ? "View Binary Data" : "Edit Binary Data") : IsReadOnly
        ? RegistryValueEditing.EditorTitle(RawType).Replace("Edit ", "View ", StringComparison.Ordinal)
        : RegistryValueEditing.EditorTitle(RawType);

    public string TypeName => RegValueTypeInfo.Name(RawType);

    public bool IsNumber => EditorKind == ValueEditorKind.Number;

    public bool IsMultiline => EditorKind is ValueEditorKind.MultiString or ValueEditorKind.Binary;

    public bool IsBinary => EditorKind == ValueEditorKind.Binary;

    public string DataLabel => EditorKind switch
    {
        ValueEditorKind.Binary => "_Value data (hexadecimal bytes):",
        ValueEditorKind.MultiString => "_Value data (one string per line):",
        _ => "_Value data:",
    };

    public IReadOnlyList<DocumentedChoice> Choices { get; }

    public bool HasChoices => Choices.Count > 0;

    public string? ChoicesCaption { get; }

    public string Name
    {
        get => _name;
        set
        {
            if (Set(ref _name, value)) Validate();
        }
    }

    public string Text
    {
        get => _text;
        set
        {
            if (Set(ref _text, value)) Validate();
        }
    }

    public bool IsHex
    {
        get => _isHex;
        set
        {
            if (_isHex == value) return;
            // Convert the number to the new base when it is valid; otherwise keep the text as typed.
            var valid = RegistryValueEditing.TryParseNumber(_text, _isHex, RawType == (uint)RegValueType.QWord, out var n, out _);
            _isHex = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsDecimal));
            if (valid) Text = value ? n.ToString("x", CultureInfo.InvariantCulture) : n.ToString(CultureInfo.InvariantCulture);
            else Validate();
        }
    }

    public bool IsDecimal
    {
        get => !_isHex;
        set => IsHex = !value;
    }

    public DocumentedChoice? SelectedChoice
    {
        get => _selectedChoice;
        set
        {
            if (!Set(ref _selectedChoice, value) || value is null || IsReadOnly) return;
            Text = value.Number is { } n && IsNumber
                ? _isHex ? n.ToString("x", CultureInfo.InvariantCulture) : n.ToString(CultureInfo.InvariantCulture)
                : value.Value;
        }
    }

    public string? Error
    {
        get => _error;
        private set
        {
            if (Set(ref _error, value)) OnPropertyChanged(nameof(CanAccept));
        }
    }

    /// <summary>Differences from verified documented constraints. Advisory only.</summary>
    public IReadOnlyList<string> Warnings
    {
        get => _warnings;
        private set
        {
            if (Set(ref _warnings, value)) OnPropertyChanged(nameof(HasWarnings));
        }
    }

    public bool HasWarnings => _warnings.Count > 0;

    public bool HasEmptyLines => EditorKind == ValueEditorKind.MultiString && RegistryValueEditing.HasEmptyLines(_text);

    public bool CanAccept => !IsReadOnly && _error is null && _result is not null;

    /// <summary>The data to write, available when <see cref="CanAccept"/> is true.</summary>
    public RegistryValueData? Result => _result;

    /// <summary>
    /// True when the type's editor shows the data faithfully: editing text and saving it unchanged reproduces the
    /// same bytes. Otherwise (missing terminators, embedded empty strings, wrong lengths) the binary editor is used.
    /// </summary>
    private static bool CanEditNatively(RegistryValueData value)
    {
        if (value.Data.Length == 0 && RegValueTypeInfo.IsStringType(value.RawType)) return true;
        var text = RegistryValueEditing.ToEditText(value, hex: true);
        return RegistryValueEditing.TryBuild(value.Name, value.RawType, text, hex: true, out var rebuilt, out _) && value.DataEquals(rebuilt);
    }

    private void Validate()
    {
        OnPropertyChanged(nameof(HasEmptyLines));
        string? error = null;
        _result = null;
        if (IsNew)
        {
            if (_name.Length == 0) error = "Enter a value name.";
            else if (_name.Length > 16383) error = "Value names cannot be longer than 16,383 characters.";
            else if (_existingNames.Contains(_name)) error = $"A value named '{_name}' already exists in this key.";
        }
        if (error is null)
        {
            // Values shown as binary because their data is malformed keep their original type.
            if (EditorKind == ValueEditorKind.Binary)
            {
                if (RegistryValueFormatter.TryParseHex(_text, out var bytes)) _result = new RegistryValueData(_name, RawType, bytes);
                else error = "Enter pairs of hexadecimal digits, for example 01 a0 ff.";
            }
            else if (RegistryValueEditing.TryBuild(_name, RawType, _text, _isHex, out var built, out var buildError)) _result = built;
            else error = buildError;
        }
        Error = error;
        Warnings = _result is null ? [] : ValueConstraintChecker.Check(_knowledge, _result);
        OnPropertyChanged(nameof(CanAccept));
    }
}
