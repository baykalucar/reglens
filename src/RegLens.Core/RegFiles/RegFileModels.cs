using RegLens.Core.Registry;

namespace RegLens.Core.RegFiles;

public enum RegFileOperationKind
{
    /// <summary>A [key] header: the key is created if it does not exist.</summary>
    CreateKey,
    /// <summary>A [-key] header: the key and its subtree are deleted.</summary>
    DeleteKey,
    SetValue,
    DeleteValue,
}

public sealed record RegFileOperation(
    int LineNumber,
    RegFileOperationKind Kind,
    RegistryPath KeyPath,
    string? ValueName = null,
    RegistryValueData? Value = null);

public sealed record RegFileError(int LineNumber, string Message, string LineText);

public enum RegFileFormat
{
    Version5,
    Regedit4,
}

public sealed class RegFileDocument
{
    public RegFileFormat Format { get; init; }
    public string EncodingName { get; init; } = string.Empty;
    public IReadOnlyList<RegFileOperation> Operations { get; init; } = [];
    public IReadOnlyList<RegFileError> Errors { get; init; } = [];
    public bool IsValid => Errors.Count == 0;
}
