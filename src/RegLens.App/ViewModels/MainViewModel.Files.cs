using RegLens.App.Resources;
using System.Globalization;
using System.Windows.Input;
using Microsoft.Extensions.Logging;
using RegLens.App.Infrastructure;
using RegLens.App.Views;
using RegLens.Core.Abstractions;
using RegLens.Core.RegFiles;
using RegLens.Core.Registry;
using RegLens.Knowledge;

namespace RegLens.App.ViewModels;

/// <summary>Registry files: open in the smart viewer (never imported automatically) and export keys.</summary>
public sealed partial class MainViewModel
{
    private static string RegFileFilter => Strings.RegistrationFilesRegRegAllFiles;

    private readonly IRegistryReader _reader;
    private readonly RegFileAnalyzer _regFileAnalyzer;
    private ICommand? _openRegFileCommand;
    private ICommand? _exportKeyCommand;

    public ICommand OpenRegFileCommand => _openRegFileCommand ??= new AsyncRelayCommand(async () =>
    {
        var file = _dialogs.OpenFile(Strings.OpenRegistryFile, RegFileFilter);
        if (file is not null) await OpenRegFileAsync(file);
    }, onError: ReportError);

    public ICommand ExportKeyCommand => _exportKeyCommand ??= new AsyncRelayCommand(ExportKeyAsync, () => _selectedNode?.Path is not null, ReportError);

    /// <summary>Parses the file and shows it in the viewer. Never modifies the registry.</summary>
    public async Task OpenRegFileAsync(string file)
    {
        RegFileDocument document;
        try
        {
            document = await Task.Run(() => RegFileParser.ParseFile(file));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            _dialogs.ShowError(string.Format(CultureInfo.CurrentCulture, Strings.TheFileCouldNotBeReadFormat, ex.Message), Strings.OpenRegistryFile);
            return;
        }
        var viewer = new RegFileViewModel(file, document, _view, _regFileAnalyzer, _changes, _accessMode, _dialogs, GoToFromToolAsync,
            AfterImportAsync, _logger);
        _dialogs.ShowWindow(new RegFileWindow(viewer));
        await viewer.AnalyzeAsync();
    }

    private async Task AfterImportAsync()
    {
        foreach (var node in _computer.Children.Where(c => c.IsLoaded)) await ReloadLoadedTreeAsync(node);
        await RefreshAsync();
    }

    private static async Task ReloadLoadedTreeAsync(RegistryNodeViewModel node)
    {
        // Imports can create or delete keys anywhere; re-read the expanded parts of the tree.
        var expanded = node.Children.Where(c => c.IsExpanded && c.IsLoaded).ToList();
        await node.ReloadAsync();
        foreach (var child in node.Children.Where(c => c.IsLoaded && expanded.Any(e => string.Equals(e.Name, c.Name, StringComparison.OrdinalIgnoreCase))))
            await ReloadLoadedTreeAsync(child);
    }

    private async Task ExportKeyAsync()
    {
        if (_selectedNode?.Path is not { } path) return;
        var name = string.Concat(path.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        var file = _dialogs.SaveFile(Strings.ExportRegistryKey, RegFileFilter, name + ".reg");
        if (file is null) return;

        IsBusy = true;
        StatusText = string.Format(CultureInfo.CurrentCulture, Strings.ExportingFormat, path.FullPath);
        try
        {
            var snapshot = await Task.Run(() => _reader.Snapshot(path, _view, recursive: true, maxKeys: 1_000_000));
            await Task.Run(() => RegFileWriter.WriteFile(file, [snapshot]));
            StatusText = (
                string.Format(CultureInfo.CurrentCulture, Strings.ExportedKeysAndValuesToFormat, snapshot.CountKeys(), snapshot.CountValues(), file));
            _logger.LogInformation("Exported a key ({Keys} keys)", snapshot.CountKeys());
            if (!snapshot.IsComplete)
            {
                _dialogs.ShowInfo(Strings.SomeKeysCouldNotBeRead_983d +
                                  string.Join("\n", snapshot.Problems.Distinct().Take(10)) +
                                  (snapshot.Problems.Count > 10 ? "\n…" : string.Empty), Strings.ExportRegistryKey);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or RegistryOperationException)
        {
            _dialogs.ShowError(string.Format(CultureInfo.CurrentCulture, Strings.TheKeyCouldNotBeExportedFormat, ex.Message), Strings.ExportRegistryKey);
            StatusText = Strings.ExportFailed;
        }
        finally
        {
            IsBusy = false;
        }
    }
}
