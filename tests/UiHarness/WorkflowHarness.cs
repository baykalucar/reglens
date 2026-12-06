#:property TargetFramework=net10.0-windows
#:property UseWPF=true
#:property PublishAot=false
#:property OutputType=WinExe
#:property ManagePackageVersionsCentrally=false
#:project ../../src/RegLens.App/RegLens.App.csproj

// Workflow UI test (editing, undo, history, Find, Knowledge Search). Run from the repository root (writes only under HKCU\Software\RegLensTests\<guid>):
//   dotnet build tests/UiHarness/WorkflowHarness.cs
//   <built WorkflowHarness exe> --data=<empty folder containing settings.json with StartWithEditingEnabled=true>
//                       --path=HKCU\Software\RegLensTests\<new guid> --log=<log file>
// The process exits when done; the log lists PASS/FAIL lines and ends with ALL PASSED.
//
// Drives the real RegLens application in-process: real view models, dialogs, bindings and change service.
// Registry writes happen only under the HKCU\Software\RegLensTests\<guid> key passed with --path.
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;
using RegLens.App.ViewModels;

var log = new StringBuilder();
void Log(string s) { lock (log) log.AppendLine(s); }
var failures = 0;
void Check(string label, bool ok) { Log((ok ? "PASS " : "FAIL ") + label); if (!ok) failures++; }

var pathArg = args.First(a => a.StartsWith("--path=")).Substring(7);
var sub = pathArg.Substring(pathArg.IndexOf('\\') + 1); // Software\RegLensTests\<guid>
if (!sub.StartsWith(@"Software\RegLensTests\", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("test key outside namespace");
using (var k = Registry.CurrentUser.CreateSubKey(sub))
{
    k.SetValue("Count", 5, RegistryValueKind.DWord);
    k.SetValue("Mode", "a", RegistryValueKind.String);
    using var s = k.CreateSubKey(@"Sub\Deeper");
    using var s2 = k.CreateSubKey("Sub");
    s2.SetValue("Inner", 7, RegistryValueKind.DWord);
}
RegistryKey Key() => Registry.CurrentUser.OpenSubKey(sub)!;
object? Val(string name) { using var k = Key(); return k.GetValue(name); }

// Native message boxes: log their text and press Yes (or OK).
var pid = Environment.ProcessId;
var stop = false;
var boxThread = new Thread(() =>
{
    while (!stop)
    {
        Native.EnumWindows((h, _) =>
        {
            Native.GetWindowThreadProcessId(h, out var p);
            if (p != pid || !Native.IsWindowVisible(h)) return true;
            var cls = new StringBuilder(64); Native.GetClassName(h, cls, 64);
            if (cls.ToString() != "#32770") return true;
            var title = new StringBuilder(256); Native.GetWindowText(h, title, 256);
            var text = new StringBuilder(4096); Native.GetDlgItemText(h, 0xFFFF, text, 4096);
            Log($"MESSAGEBOX [{title}] {text.ToString().Replace("\r\n", " / ").Replace("\n", " / ")}");
            Native.PostMessage(h, 0x0111, 6, 0); // IDYES
            Thread.Sleep(300);
            if (Native.IsWindow(h)) Native.PostMessage(h, 0x0111, 1, 0); // IDOK
            Thread.Sleep(300);
            return true;
        }, 0);
        Thread.Sleep(150);
    }
}) { IsBackground = true };
boxThread.Start();

var ui = new Thread(() =>
{
    var app = new RegLens.App.App();
    app.InitializeComponent();
    var handlers = new Queue<(Type Type, Action<Window> Act)>();
    var handled = new HashSet<Window>();
    var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(150) };
    timer.Tick += (_, _) =>
    {
        foreach (Window w in app.Windows)
        {
            if (w == app.MainWindow || handled.Contains(w) || !w.IsLoaded) continue;
            handled.Add(w);
            if (handlers.Count == 0 || handlers.Peek().Type != w.GetType()) { Log("UNEXPECTED WINDOW " + w.GetType().Name + " " + w.Title); w.Close(); continue; }
            var (_, act) = handlers.Dequeue();
            try { act(w); } catch (Exception ex) { Log("HANDLER ERROR " + ex.Message); failures++; w.Close(); }
        }
    };
    timer.Start();

    void Expect<T>(Action<T> act) where T : Window => handlers.Enqueue((typeof(T), w => act((T)w)));
    static void Click(Window w, string name)
    {
        var b = (Button)w.FindName(name);
        ((IInvokeProvider)new ButtonAutomationPeer(b).GetPattern(PatternInterface.Invoke)!).Invoke();
    }
    static Button ButtonWith(DependencyObject root, string content)
    {
        foreach (var b in Descendants(root).OfType<Button>()) if ((b.Content as string)?.Replace("_", "") == content) return b;
        throw new InvalidOperationException("button " + content);
    }
    static IEnumerable<DependencyObject> Descendants(DependencyObject d)
    {
        foreach (var c in LogicalTreeHelper.GetChildren(d).OfType<DependencyObject>()) { yield return c; foreach (var x in Descendants(c)) yield return x; }
    }
    static T? FindVisual<T>(DependencyObject root, string name) where T : FrameworkElement
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T t && t.Name == name) return t;
            if (FindVisual<T>(child, name) is { } found) return found;
        }
        return null;
    }
    static void Press(Button b) => ((IInvokeProvider)new ButtonAutomationPeer(b).GetPattern(PatternInterface.Invoke)!).Invoke();
    void Prompt(string text) => Expect<RegLens.App.Views.InputDialog>(d => { ((TextBox)d.FindName("Input")).Text = text; Press(ButtonWith(d, "OK")); });
    void Approve(Action<ChangePreviewViewModel>? inspect = null) => Expect<RegLens.App.Views.ChangePreviewDialog>(d =>
    {
        var vm = (ChangePreviewViewModel)d.DataContext;
        Log($"PREVIEW: {vm.Description} | risk {vm.RiskText} ({string.Join("; ", vm.RiskReasons)}) | before: {vm.Before} | after: {vm.After} | warnings: {string.Join("; ", vm.Warnings)} | ack: {vm.RequiresAcknowledgement}");
        inspect?.Invoke(vm);
        if (vm.RequiresAcknowledgement)
        {
            Check("apply disabled before acknowledgement", !((Button)d.FindName("ApplyButton")).IsEnabled);
            vm.Acknowledged = true;
            d.UpdateLayout();
        }
        Click(d, "ApplyButton");
    });

    async Task WaitFor(Func<bool> cond, string label, int ms = 6000)
    {
        for (var i = 0; i < ms / 100 && !cond(); i++) await Task.Delay(100);
        Check(label, cond());
    }

    async Task Script()
    {
        var vm = (MainViewModel)app.MainWindow!.DataContext;
        await Task.Delay(2500);
        Log("access: " + vm.AccessModeText + ", status: " + vm.StatusText);
        RegistryValueItem V(string n) => vm.Values.First(v => v.ValueName == n);

        // a. Modify DWORD, with an invalid entry first.
        vm.SelectedValue = V("Count");
        Expect<RegLens.App.Views.EditValueDialog>(d =>
        {
            var e = (EditValueViewModel)d.DataContext;
            Log($"EDITOR title={d.Title} text={e.Text} hex={e.IsHex}");
            e.Text = "1ffffffff";
            d.UpdateLayout();
            Check("OK disabled for out-of-range DWORD", !((Button)d.FindName("OkButton")).IsEnabled);
            Log("error: " + e.Error);
            e.Text = "a";
            d.UpdateLayout();
            Click(d, "OkButton");
        });
        Approve();
        vm.ModifyValueCommand.Execute(null);
        await WaitFor(() => Val("Count") is 10, "DWORD modified to 10");
        await WaitFor(() => vm.StatusText.Contains("applied and verified"), "status reports verification");

        // b. Cancel in the preview changes nothing; base switch converts the number.
        // The value list reloads after a change; wait for it instead of racing it.
        for (var i = 0; i < 50 && !vm.Values.Any(v => v.ValueName == "Count"); i++) await Task.Delay(100);
        vm.SelectedValue = V("Count");
        Expect<RegLens.App.Views.EditValueDialog>(d =>
        {
            var e = (EditValueViewModel)d.DataContext;
            e.IsDecimal = true;
            Check("hex a shown as decimal 10", e.Text == "10");
            e.Text = "99";
            Click(d, "OkButton");
        });
        Expect<RegLens.App.Views.ChangePreviewDialog>(d => Press(ButtonWith(d, "Cancel")));
        vm.ModifyValueCommand.Execute(null);
        await Task.Delay(1500);
        Check("cancel leaves data unchanged", Val("Count") is 10);

        // c. New string value; existing names are rejected.
        Expect<RegLens.App.Views.EditValueDialog>(d =>
        {
            var e = (EditValueViewModel)d.DataContext;
            Log($"NEW title={d.Title} name={e.Name}");
            e.Name = "count";
            Check("existing name rejected", !e.CanAccept && e.Error!.Contains("already exists"));
            e.Name = "Fresh";
            e.Text = "hello";
            Click(d, "OkButton");
        });
        Approve();
        vm.NewValueCommand.Execute("String");
        await WaitFor(() => (Val("Fresh") as string) == "hello", "new string value created");

        // d. New QWORD in hex.
        Expect<RegLens.App.Views.EditValueDialog>(d =>
        {
            var e = (EditValueViewModel)d.DataContext;
            e.Name = "Big";
            e.Text = "100000000";
            Click(d, "OkButton");
        });
        Approve();
        vm.NewValueCommand.Execute("QWord");
        await WaitFor(() => Val("Big") is long l && l == 0x100000000L, "new QWORD created");

        // e. Multi-string with empty lines.
        Expect<RegLens.App.Views.EditValueDialog>(d =>
        {
            var e = (EditValueViewModel)d.DataContext;
            e.Name = "List";
            e.Text = "one\r\n\r\ntwo";
            Check("empty line notice shown", e.HasEmptyLines);
            Click(d, "OkButton");
        });
        Approve();
        vm.NewValueCommand.Execute("MultiString");
        await WaitFor(() => Val("List") is string[] a && a.SequenceEqual(new[] { "one", "two" }), "multi-string written without empty strings");

        // f. Rename value.
        vm.SelectedValue = V("Mode");
        Prompt("Mode2");
        Approve();
        vm.RenameValueCommand.Execute(null);
        await WaitFor(() => (Val("Mode2") as string) == "a" && Val("Mode") is null, "value renamed");

        // g. Delete value.
        await Task.Delay(500);
        vm.SelectedValue = V("Fresh");
        Approve();
        vm.DeleteValueCommand.Execute(null);
        await WaitFor(() => Val("Fresh") is null, "value deleted");

        // h. New key; it becomes selected.
        Prompt("NewSub");
        Approve();
        vm.NewKeyCommand.Execute(null);
        await WaitFor(() => { using var k = Key(); return k.OpenSubKey("NewSub") is not null; }, "key created");
        await WaitFor(() => vm.SelectedNode?.Path?.Name == "NewSub", "new key selected");

        // i. Rename key.
        Prompt("Renamed");
        Approve();
        vm.RenameKeyCommand.Execute(null);
        await WaitFor(() => { using var k = Key(); return k.OpenSubKey("Renamed") is not null && k.OpenSubKey("NewSub") is null; }, "key renamed");
        await WaitFor(() => vm.SelectedNode?.Path?.Name == "Renamed", "renamed key selected");

        // j. Delete a key with subkeys and values: acknowledgement required, subtree backed up.
        await vm.NavigateToTextAsync(pathArg + @"\Sub");
        await Task.Delay(800);
        Approve();
        vm.DeleteKeyCommand.Execute(null);
        await WaitFor(() => { using var k = Key(); return k.OpenSubKey("Sub") is null; }, "key deleted");
        await WaitFor(() => vm.SelectedNode?.Path?.FullPath.EndsWith(sub.Split('\\')[^1]) == true, "parent selected after deletion");

        // k. Undo the deletion (confirmation message box answered Yes).
        vm.UndoLastCommand.Execute(null);
        await WaitFor(() => { using var k = Key(); using var s = k.OpenSubKey("Sub"); return s?.GetValue("Inner") is 7 && s.OpenSubKey("Deeper") is not null; }, "undo restored subtree");

        // l. Undo refuses after a concurrent change (history window).
        using (var k = Registry.CurrentUser.OpenSubKey(sub, true)!) k.SetValue("Mode2", "changed elsewhere");
        Expect<RegLens.App.Views.ChangeHistoryWindow>(_ => { });
        vm.ShowHistoryCommand.Execute(null);
        await Task.Delay(1000);
        var history = app.Windows.OfType<RegLens.App.Views.ChangeHistoryWindow>().Single();
        var hvm = (ChangeHistoryViewModel)history.DataContext;
        foreach (var row in hvm.Changes) Log($"HISTORY {row.Operation} | {row.Entry} | {row.Before} -> {row.After} | {row.Risk} | {row.Status} | canUndo={row.CanUndo}");
        Check("history lists all changes", hvm.Changes.Count >= 9);
        hvm.SelectedChange = hvm.Changes.First(c => c.Operation == "Rename value");
        hvm.UndoCommand.Execute(null);
        await Task.Delay(2500);
        Check("undo refused on conflict", (Val("Mode2") as string) == "changed elsewhere" && Val("Mode") is null);
        history.Close();

        // n. Find: key names, path fragments and data under the current key; Go to selects the value.
        await vm.NavigateToTextAsync(pathArg);
        await Task.Delay(800);
        Expect<RegLens.App.Views.FindWindow>(_ => { });
        vm.FindCommand.Execute(null);
        await Task.Delay(1000);
        var find = app.Windows.OfType<RegLens.App.Views.FindWindow>().Single();
        var fvm = (FindViewModel)find.DataContext;
        async Task<List<FindResultRow>> RunFind(string text)
        {
            fvm.Text = text;
            fvm.FindCommand.Execute(null);
            await Task.Delay(300);
            for (var i = 0; i < 100 && fvm.IsSearching; i++) await Task.Delay(100);
            Log($"FIND '{text}': {fvm.Status} -> " + string.Join("; ", fvm.Results.Select(r => $"{r.Kind} {r.KeyPath.Split('\\')[^1]} {r.ValueName} {r.Data}")));
            return fvm.Results.ToList();
        }
        Check("find key name", (await RunFind("deeper")).Any(r => r.Kind == "Key" && r.KeyPath.EndsWith(@"Sub\Deeper")));
        Check("find path fragment", (await RunFind(@"sub\deeper")).Count(r => r.Kind == "Key") == 1);
        var dataHits = await RunFind("changed elsewhere");
        Check("find data", dataHits.Any(r => r.Kind == "Data" && r.ValueName == "Mode2"));
        fvm.SelectedResult = fvm.Results.First(r => r.ValueName == "Mode2");
        fvm.GoToCommand.Execute(null);
        await WaitFor(() => vm.SelectedValue?.ValueName == "Mode2", "go to selects the found value");
        find.Close();

        // n2. Undescribed entries report: lists the test key's content, previews a request, sends nothing.
        await vm.NavigateToTextAsync(pathArg);
        await Task.Delay(800);
        Expect<RegLens.App.Views.UndescribedReportWindow>(_ => { });
        vm.ReportUndescribedCommand.Execute(null);
        await Task.Delay(1000);
        var report = app.Windows.OfType<RegLens.App.Views.UndescribedReportWindow>().Single();
        var uvm = (UndescribedReportViewModel)report.DataContext;
        uvm.ScanCommand.Execute(null);
        await Task.Delay(300);
        for (var i = 0; i < 100 && uvm.IsBusy; i++) await Task.Delay(100);
        Log("REPORT: " + uvm.Status + " -> " + string.Join("; ", uvm.Rows.Take(8).Select(r => $"{r.KeyPath.Split('\\')[^1]} {r.ValueName} {r.TypeText} {r.StatusText}")));
        Check("report progress row hidden when idle", !uvm.IsBusy && !uvm.IsProgressIndeterminate && ((ProgressBar)report.FindName("Progress")).IsVisible == false);
        Check("report lists undescribed subkeys and values", uvm.Rows.Any(r => r.KeyPath.EndsWith(@"\Sub") && r.ValueName.Length == 0) && uvm.Rows.Any(r => r.ValueName == "Mode2"));
        Check("report reaches nested keys", uvm.Rows.Any(r => r.KeyPath.EndsWith(@"Sub\Deeper")));
        Check("nothing checked and nothing researched yet", uvm.CheckedCount == 0 && !uvm.ResearchCommand.CanExecute(null));
        uvm.SelectedRow = uvm.Rows.First(r => r.ValueName == "Mode2");
        Log("REPORT PREVIEW: " + uvm.PreviewText.Replace("\n", " / "));
        Check("selected entry shows its exact request without current data", uvm.PreviewText.Contains("Mode2") && !uvm.PreviewText.Contains("changed elsewhere"));
        uvm.SelectedRow.IsChecked = true;
        Check("checking an entry enables research", uvm.CheckedCount == 1 && uvm.ResearchCommand.CanExecute(null));
        var csv = UndescribedReportViewModel.BuildCsv(uvm.Rows.ToList()).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Check("CSV has a header and one line per entry", csv.Length == uvm.Rows.Count + 1 && csv[0].StartsWith("Key,Value,Type"));
        uvm.GoToCommand.Execute(null);
        await WaitFor(() => vm.SelectedValue?.ValueName == "Mode2", "report go to selects the value");
        report.Close();

        // o. Knowledge search: words, not names, find the entry; Go to opens it.
        Expect<RegLens.App.Views.KnowledgeSearchWindow>(_ => { });
        vm.SearchKnowledgeCommand.Execute(null);
        await Task.Delay(1000);
        var ks = app.Windows.OfType<RegLens.App.Views.KnowledgeSearchWindow>().Single();
        var kvm = (KnowledgeSearchViewModel)ks.DataContext;
        kvm.Query = "file extension visibility";
        await kvm.SearchAsync();
        Log("KNOWLEDGE: " + kvm.Status + " -> " + string.Join("; ", kvm.Results.Take(5).Select(r => $"{r.Title} [{r.Entry}] {r.Status}")));
        var ext = kvm.Results.FirstOrDefault(r => r.Record.Target.ValueName == "HideFileExt");
        Check("knowledge search finds HideFileExt in the top five", ext is not null && kvm.Results.IndexOf(ext) < 5);
        kvm.SelectedResult = ext;
        Log("DETAIL: " + kvm.Detail.Replace("\n", " / "));
        kvm.GoToCommand.Execute(null);
        await WaitFor(() => vm.SelectedNode?.Path?.Name == "Advanced", "go to opens the entry's key");
        kvm.Query = "zzqqxx";
        await kvm.SearchAsync();
        Check("no match stays unknown", kvm.Results.Count == 0 && kvm.Status.StartsWith("No local knowledge"));
        ks.Close();

        // p. Registry file viewer: analysis without changes, invalid files refused, confirmed import with acknowledgement.
        var dataDir = args.First(a => a.StartsWith("--data=")).Substring(7);
        var regPath = Path.Combine(dataDir, "import.reg");
        File.WriteAllText(regPath,
            "Windows Registry Editor Version 5.00\r\n\r\n" +
            $"[{pathArg.Replace("HKCU", "HKEY_CURRENT_USER")}]\r\n" +
            "\"Count\"=dword:00000010\r\n" +
            "\"Mode2\"=\"changed elsewhere\"\r\n" +
            "\"Big\"=-\r\n" +
            "\"FromFile\"=hex(7):61,00,00,00,62,00,00,00,00,00\r\n" +
            $"[{pathArg.Replace("HKCU", "HKEY_CURRENT_USER")}\\Imported\\Deep]\r\n" +
            "@=\"default text\"\r\n" +
            $"[-{pathArg.Replace("HKCU", "HKEY_CURRENT_USER")}\\Renamed]\r\n",
            new System.Text.UnicodeEncoding(false, true));
        var countBefore = Val("Count");
        Expect<RegLens.App.Views.RegFileWindow>(_ => { });
        await vm.OpenRegFileAsync(regPath);
        await Task.Delay(800);
        var regWindow = app.Windows.OfType<RegLens.App.Views.RegFileWindow>().Single();
        var rvm = (RegFileViewModel)regWindow.DataContext;
        foreach (var row in rvm.Rows) Log($"REG line {row.Line}: {row.Operation} {row.KeyPath.Split('\\')[^1]} {row.ValueName} | {row.Existing} -> {row.Proposed} | {row.Effect} | {row.Risk} | {row.KnowledgeStatus}");
        Log("REG summary: " + rvm.Summary);
        Check("viewing does not change the registry", Equals(Val("Count"), countBefore) && Val("FromFile") is null);
        Check("effects computed", rvm.Rows.Select(r => r.Effect).SequenceEqual(new[]
            { "No change", "Modifies value", "No change", "Deletes value", "Creates value", "Creates key", "Creates value", "Deletes key" }));
        Check("import possible", rvm.CanImport);
        Expect<RegLens.App.Views.ConfirmDialog>(d =>
        {
            Log("CONFIRM: " + ((TextBlock)d.FindName("Message")).Text.Replace("\n", " / "));
            var ok = (Button)d.FindName("OkButton");
            Check("import needs acknowledgement for key deletion", !ok.IsEnabled);
            ((CheckBox)d.FindName("Acknowledge")).IsChecked = true;
            Press(ok);
        });
        rvm.ImportCommand.Execute(null);
        await WaitFor(() => Val("Count") is 16 && Val("Big") is null && Val("FromFile") is string[] m && m.SequenceEqual(new[] { "a", "b" }), "import applied values");
        await WaitFor(() => { using var k = Key(); using var d = k.OpenSubKey(@"Imported\Deep"); return d?.GetValue("") is "default text" && k.OpenSubKey("Renamed") is null; }, "import applied keys");
        await WaitFor(() => rvm.Rows.All(r => !r.ChangesRegistry), "after import every row shows no change");
        await WaitFor(() => { lock (log) return log.ToString().Contains("MESSAGEBOX [Import Registry File] 6 change(s) applied"); }, "import reports the result");
        regWindow.Close();

        File.WriteAllText(regPath, "Windows Registry Editor Version 5.00\r\n\r\n[HKEY_CURRENT_USER\\Software\\RegLensTests\\x]\r\n\"Bad\"=dword:xyz\r\n");
        Expect<RegLens.App.Views.RegFileWindow>(_ => { });
        await vm.OpenRegFileAsync(regPath);
        await Task.Delay(800);
        var badWindow = app.Windows.OfType<RegLens.App.Views.RegFileWindow>().Single();
        var bvm = (RegFileViewModel)badWindow.DataContext;
        Log("BAD: " + string.Join("; ", bvm.Errors));
        Check("malformed file cannot be imported", bvm.HasErrors && !bvm.CanImport);
        badWindow.Close();

        // q. AI research against a local OpenAI-compatible stub (loopback only, no network): enable it in settings,
        //    preview without value data, send, validate and store as AI Inferred, Inspector refreshed.
        var credentials = new RegLens.App.Infrastructure.WindowsCredentialStore();
        var credentialTarget = "RegLens/Test/" + Guid.NewGuid().ToString("N");
        credentials.Write(credentialTarget, "test-secret-value");
        Check("credential round trip", credentials.Read(credentialTarget) == "test-secret-value");
        Check("credential deleted", credentials.Delete(credentialTarget) && credentials.Read(credentialTarget) is null && !credentials.Delete(credentialTarget));

        // A random port can be in use; try a few.
        int port = 0;
        System.Net.HttpListener? started = null;
        for (var attempt = 0; started is null; attempt++)
        {
            port = 49152 + Random.Shared.Next(10000);
            var candidate = new System.Net.HttpListener();
            candidate.Prefixes.Add($"http://localhost:{port}/");
            try { candidate.Start(); started = candidate; }
            catch (System.Net.HttpListenerException) when (attempt < 10) { candidate.Close(); }
        }
        using var listener = started;
        string? receivedBody = null;
        var serve = Task.Run(async () =>
        {
            var ctx = await listener.GetContextAsync();
            using (var reader = new StreamReader(ctx.Request.InputStream)) receivedBody = await reader.ReadToEndAsync();
            var answer = System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, object?>
            {
                ["schemaVersion"] = 1, ["recognized"] = true, ["title"] = "Harness counter", ["shortDescription"] = "A counter used by the RegLens UI harness.",
                ["plainLanguageDescription"] = null, ["technicalDescription"] = null, ["purpose"] = null, ["category"] = "Test", ["scope"] = "CurrentUser",
                ["affectedComponents"] = Array.Empty<string>(), ["interpretation"] = "Number", ["supportedValues"] = Array.Empty<object>(), ["defaultValue"] = null,
                ["absentBehavior"] = null, ["modificationImpact"] = null, ["deletionImpact"] = null, ["securityImplications"] = null, ["restartRequirement"] = null,
                ["riskLevel"] = "Low", ["examples"] = Array.Empty<object>(),
                ["sources"] = new[] { new Dictionary<string, object?> { ["title"] = "Made-up page", ["publisher"] = null, ["url"] = "https://example.invalid/x" } },
                ["uncertainty"] = null,
            });
            var response = System.Text.Json.JsonSerializer.Serialize(new
            {
                model = "local-test",
                choices = new[] { new { finish_reason = "stop", message = new { role = "assistant", content = answer } } },
                usage = new { prompt_tokens = 321, completion_tokens = 123 },
            });
            var bytes = Encoding.UTF8.GetBytes(response);
            ctx.Response.ContentType = "application/json";
            await ctx.Response.OutputStream.WriteAsync(bytes);
            ctx.Response.Close();
        });

        vm.AddressText = pathArg;
        vm.NavigateCommand.Execute(null);
        await Task.Delay(1000);
        vm.SelectedValue = V("Count");
        await Task.Delay(500);
        Check("no AI knowledge before research", vm.Inspector.StatusText != "AI Inferred");
        Expect<RegLens.App.Views.AiSettingsDialog>(d =>
        {
            var s = (AiSettingsViewModel)d.DataContext;
            s.Enabled = true;
            s.Provider = "OpenAICompatible";
            s.Endpoint = $"http://localhost:{port}/v1/chat/completions";
            s.Model = "local-test";
            Check("remote plain HTTP endpoint refused", ((Func<bool>)(() => { s.Endpoint = "http://example.invalid/v1"; var bad = !s.CanAccept; s.Endpoint = $"http://localhost:{port}/v1/chat/completions"; return bad; }))());
            Check("loopback endpoint accepted", s.CanAccept);
            Press((Button)d.FindName("OkButton"));
        });
        Expect<RegLens.App.Views.ResearchDialog>(async d =>
        {
            var r = (ResearchViewModel)d.DataContext;
            Log("RESEARCH PREVIEW: " + r.PreviewText.Replace("\r\n", " / ").Replace("\n", " / "));
            Log("RESEARCH STATUS: " + r.Status);
            Check("research preview names the entry", r.PreviewText.Contains("Value name: Count") && r.PreviewText.Contains("REG_DWORD"));
            Check("research preview has no value data", !r.PreviewText.Contains("registry-data") && !r.CanIncludeValue);
            Check("nothing sent before Send", receivedBody is null);
            Press((Button)d.FindName("SendButton"));
            for (var i = 0; i < 100 && !r.IsFinished; i++) await Task.Delay(100);
            Log("RESEARCH RESULT: " + r.Status + " | " + r.Result.Replace("\r\n", " / ").Replace("\n", " / "));
            Check("research stored", r.Stored);
            d.Close();
        });
        vm.ResearchCommand.Execute(null);
        await WaitFor(() => vm.Inspector.StatusText == "AI Inferred" && vm.Inspector.Title == "Harness counter", "Inspector shows AI Inferred knowledge", 15000);
        Check("request contained no value data", receivedBody is not null && !receivedBody.Contains("registry-data") && receivedBody.Contains("json_schema"));
        Check("fabricated link not stored", vm.Inspector.Sources.All(s => s.Url is null));
        await serve;
        listener.Stop();

        // r. Settings: diagnostics without registry data, validation, saving, deleting AI-researched knowledge.
        Expect<RegLens.App.Views.SettingsDialog>(async d =>
        {
            var s = (SettingsViewModel)d.DataContext;
            d.UpdateLayout();
            var combos = Descendants(d).OfType<ComboBox>().ToList();
            Check("settings drop-downs show their values", combos.Count >= 5 && combos.All(cb => cb.SelectedItem is not null && cb.Text.Length > 0));
            Check("drop-down text differs from its background", combos.Count(cb => cb.IsLoaded) >= 4 && combos.Where(cb => cb.IsLoaded).All(cb =>
            {
                var shown = System.Windows.Media.VisualTreeHelper.GetChildrenCount(cb) > 0 ? cb.Foreground : null;
                var box = FindVisual<Border>(cb, "Bd");
                return shown is System.Windows.Media.SolidColorBrush fg && box?.Background is System.Windows.Media.SolidColorBrush bg && fg.Color != bg.Color;
            }));
            Log("DIAGNOSTICS: " + s.Diagnostics.Replace("\r\n", " / ").Replace("\n", " / "));
            Check("diagnostics report no telemetry and AI state", s.Diagnostics.Contains("Telemetry: none") && s.Diagnostics.Contains("AI research: OpenAI-compatible"));
            Check("diagnostics contain no value data", !s.Diagnostics.Contains("Harness counter"));
            s.LogRetentionDays = "0";
            Press((Button)d.FindName("OkButton")); // the automation click is posted, so wait for it
            await Task.Delay(600);
            Check("invalid retention refused", d.IsVisible && s.Error is not null);
            s.LogRetentionDays = "21";
            s.DeleteAiKnowledgeCommand.Execute(null); // confirmation answered by the message box helper
            for (var i = 0; i < 50 && !s.Status.StartsWith("Deleted"); i++) await Task.Delay(100);
            Log("SETTINGS STATUS: " + s.Status);
            Check("AI-researched knowledge deleted", s.Status == "Deleted 1 AI-researched entries.");
            s.TextSize = 14;
            Press((Button)d.FindName("OkButton"));
        });
        vm.SettingsCommand.Execute(null);
        await WaitFor(() => vm.Inspector.StatusText != "AI Inferred", "Inspector no longer shows deleted AI knowledge", 10000);
        var dataFolder = args.First(a => a.StartsWith("--data=")).Substring(7);
        await WaitFor(() => File.ReadAllText(Path.Combine(dataFolder, "settings.json")).Contains("\"LogRetentionDays\": 21"), "settings saved");
        Check("text size applied to windows and menus", app.Resources["UiFontSize"] is 14.0 && app.MainWindow!.FontSize == 14.0
            && ((Menu)LogicalTreeHelper.GetChildren(((DockPanel)app.MainWindow.Content)).OfType<object>().First(o => o is Menu)).FontSize == 14.0);
        Check("text size saved", File.ReadAllText(Path.Combine(dataFolder, "settings.json")).Contains("\"FontSize\": 14"));

        // s. Navigation polish: sort indicators, address bar suggestions, favorites folders and Organize Favorites.
        await vm.NavigateToTextAsync(pathArg);
        await Task.Delay(800);
        var main = app.MainWindow!;
        GridViewColumnHeader HeaderOf(string column) => (GridViewColumnHeader)((GridViewColumn)main.FindName(column)).Header;
        Check("name column shows ascending sort", HeaderOf("NameColumn").Tag as string == "Ascending" && HeaderOf("TypeColumn").Tag is null);
        vm.SortCommand.Execute("Type");
        Check("type column shows ascending sort", HeaderOf("TypeColumn").Tag as string == "Ascending" && HeaderOf("NameColumn").Tag is null);
        vm.SortCommand.Execute("Type");
        Check("type column shows descending sort", HeaderOf("TypeColumn").Tag as string == "Descending"
            && System.Windows.Automation.AutomationProperties.GetItemStatus(HeaderOf("TypeColumn")) == "Sorted descending");
        vm.SortCommand.Execute("Name");

        // Large keys: children are listed by name first and their expanders corrected in the background.
        using (var large = Registry.CurrentUser.CreateSubKey(sub + @"\Large"))
        {
            for (var i = 0; i <= 1000; i++) large.CreateSubKey("Child" + i.ToString("D4")).Dispose();
            large.CreateSubKey(@"Child0500\Inner").Dispose();
        }
        await vm.NavigateToTextAsync(pathArg + @"\Large");
        await Task.Delay(500);
        var largeNode = vm.SelectedNode!;
        largeNode.IsExpanded = true;
        await largeNode.EnsureLoadedAsync();
        Check("large key lists all children", largeNode.Children.Count == 1001);
        await largeNode.ResolvingTask;
        Check("large key: leaf children lose their expander", largeNode.FindChild("Child0001")!.Children.Count == 0);
        Check("large key: child with subkeys keeps its expander", largeNode.FindChild("Child0500")!.Children.Count == 1);
        main.UpdateLayout();
        static IEnumerable<DependencyObject> VisualDescendants(DependencyObject d)
        {
            for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(d); i++)
            {
                var c = System.Windows.Media.VisualTreeHelper.GetChild(d, i);
                yield return c;
                foreach (var x in VisualDescendants(c)) yield return x;
            }
        }
        var expander = VisualDescendants(main).OfType<System.Windows.Controls.Primitives.ToggleButton>().FirstOrDefault(t => t.Name == "Expander" && t.IsChecked == true);
        Check("tree expander has an accessible name", expander is not null
            && System.Windows.Automation.AutomationProperties.GetName(expander) == "Collapse");
        largeNode.IsExpanded = false;
        await vm.NavigateToTextAsync(pathArg);
        await Task.Delay(500);

        await vm.UpdateAddressSuggestionsAsync(pathArg + @"\su");
        Log("SUGGESTIONS: " + string.Join(", ", vm.AddressSuggestions));
        Check("address bar suggests subkeys", vm.AddressSuggestionsOpen && vm.AddressSuggestions.Contains(pathArg + @"\Sub"));
        Check("suggestion popup open", ((System.Windows.Controls.Primitives.Popup)main.FindName("AddressPopup")).IsOpen);
        await vm.UpdateAddressSuggestionsAsync(@"Computer\HKEY_CURRENT_U");
        Check("address bar suggests root keys", vm.AddressSuggestions.SequenceEqual([@"Computer\HKEY_CURRENT_USER"]));
        await vm.UpdateAddressSuggestionsAsync(pathArg + @"\NoSuchKey\x");
        Check("no suggestions under a missing key", !vm.AddressSuggestionsOpen);
        vm.CloseAddressSuggestions();

        Prompt("Harness favorite");
        vm.AddFavoriteCommand.Execute(null);
        await vm.NavigateToTextAsync(@"HKEY_CURRENT_USER\Software");
        await Task.Delay(500);
        Expect<RegLens.App.Views.OrganizeFavoritesDialog>(async d =>
        {
            // Leave the handler's timer tick first: the commands below open nested modal prompts that the timer answers.
            await Task.Delay(100);
            var o = (OrganizeFavoritesViewModel)d.DataContext;
            o.Selected = o.Favorites.First(f => f.Name == "Harness favorite");
            o.MoveCommand.Execute(null);
            Check("favorite moved to folder", o.Selected?.Folder == "Harness folder");
            o.RenameCommand.Execute(null);
            Check("favorite renamed", o.Selected?.Name == "Harness renamed" && o.Selected.Folder == "Harness folder");
            o.OpenCommand.Execute(null);
        });
        Prompt("Harness folder");
        Prompt("Harness renamed");
        vm.OrganizeFavoritesCommand.Execute(null);
        var testKey = RegLens.Core.Registry.RegistryPath.Parse(pathArg).FullPath;
        await WaitFor(() => string.Equals(vm.SelectedNode?.Path?.FullPath, testKey, StringComparison.OrdinalIgnoreCase), "Open in Organize Favorites navigates");
        var favoritesMenu = (MenuItem)main.FindName("FavoritesMenu");
        favoritesMenu.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent, favoritesMenu));
        var folderMenu = favoritesMenu.Items.OfType<MenuItem>().FirstOrDefault(m => m.Header as string == "Harness folder");
        Check("favorites menu groups by folder", folderMenu is not null && folderMenu.Items.OfType<MenuItem>().Any(m => m.Header as string == "Harness renamed"));

        // m. Read-only mode: viewer only, editing commands disabled.
        await vm.NavigateToTextAsync(pathArg);
        await Task.Delay(800);
        vm.ToggleEditingCommand.Execute(null);
        Check("read-only after toggle", !vm.IsEditingEnabled);
        Check("delete disabled in read-only mode", !vm.DeleteValueCommand.CanExecute(null));
        vm.SelectedValue = V("Count");
        Expect<RegLens.App.Views.EditValueDialog>(d =>
        {
            Log("VIEWER title=" + d.Title);
            Check("viewer hides OK", ((Button)d.FindName("OkButton")).Visibility != Visibility.Visible);
            Press(ButtonWith(d, "Close"));
        });
        vm.ModifyValueCommand.Execute(null);
        await Task.Delay(1500);
        Check("all dialogs handled", handlers.Count == 0);
    }

    app.Startup += (_, _) => app.Dispatcher.BeginInvoke(async () =>
    {
        try { await Script(); }
        catch (Exception ex) { Log("SCRIPT ERROR " + ex); failures++; }
        finally { app.Shutdown(); }
    });
    app.Run();
});
ui.SetApartmentState(ApartmentState.STA);
ui.Start();
ui.Join();
stop = true;
Registry.CurrentUser.DeleteSubKeyTree(sub, throwOnMissingSubKey: false);
Log(failures == 0 ? "ALL PASSED" : $"{failures} FAILED");
File.WriteAllText(args.First(a => a.StartsWith("--log=")).Substring(6), log.ToString());

static class Native
{
    public delegate bool EnumProc(nint h, nint l);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc f, nint l);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(nint h, out int pid);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(nint h);
    [DllImport("user32.dll")] public static extern bool IsWindow(nint h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(nint h, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(nint h, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern uint GetDlgItemText(nint h, int id, StringBuilder s, int n);
    [DllImport("user32.dll")] public static extern bool PostMessage(nint h, uint m, nint w, nint l);
}

