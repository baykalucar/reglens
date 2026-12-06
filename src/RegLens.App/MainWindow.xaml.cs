using System.ComponentModel;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using RegLens.App.Infrastructure;
using RegLens.App.ViewModels;

namespace RegLens.App;

/// <summary>
/// Main window. Code-behind holds view-only logic (layout persistence, focus, tree scrolling, dynamic menus);
/// all registry, knowledge and data access goes through <see cref="MainViewModel"/>.
/// </summary>
public partial class MainWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly SettingsStore _settings;
    private readonly AppPaths _paths;
    private readonly GridViewColumn _descriptionColumn;
    private readonly GridViewColumn _knowledgeColumn;
    private readonly GridViewColumn _riskColumn;

    public MainWindow(MainViewModel vm, SettingsStore settings, AppPaths paths)
    {
        InitializeComponent();
        _vm = vm;
        _settings = settings;
        _paths = paths;
        DataContext = vm;

        _descriptionColumn = CreateTextColumn("Description", nameof(RegistryValueItem.Description), ValueSortColumn.Description, 260, null);
        _knowledgeColumn = CreateTextColumn("Knowledge", nameof(RegistryValueItem.KnowledgeStatusText), ValueSortColumn.Knowledge, 120, "StatusText");
        _riskColumn = CreateTextColumn("Risk", nameof(RegistryValueItem.RiskText), ValueSortColumn.Risk, 70, "RiskText");

        ApplyLayout();
        UpdateOptionalColumns();
        UpdateSortIndicators();
        UpdateInspectorVisibility();

        vm.PropertyChanged += OnViewModelPropertyChanged;
        vm.RevealNodeRequested += (_, node) => Dispatcher.BeginInvoke(() => RevealNode(node), System.Windows.Threading.DispatcherPriority.Background);

        InputBindings.Add(new KeyBinding(new RelayCommand(FocusAddressBar), Key.L, ModifierKeys.Control));
        InputBindings.Add(new KeyBinding(new RelayCommand(FocusAddressBar), Key.D, ModifierKeys.Alt));
        InputBindings.Add(new KeyBinding(new RelayCommand(() => _vm.InspectorVisible = !_vm.InspectorVisible), Key.I, ModifierKeys.Control));
        InputBindings.Add(new KeyBinding(new RelayCommand(CycleFocus), Key.F6, ModifierKeys.None));
        ValueList.GotKeyboardFocus += (_, _) => _valueListFocusedLast = true;
        Tree.GotKeyboardFocus += (_, _) => _valueListFocusedLast = false;
        InputBindings.Add(new KeyBinding(vm.UndoLastCommand, Key.Z, ModifierKeys.Control));
        InputBindings.Add(new KeyBinding(vm.ShowHistoryCommand, Key.H, ModifierKeys.Control));
        InputBindings.Add(new KeyBinding(vm.FindCommand, Key.F, ModifierKeys.Control));
        InputBindings.Add(new KeyBinding(vm.OpenRegFileCommand, Key.O, ModifierKeys.Control));
        InputBindings.Add(new KeyBinding(vm.SearchKnowledgeCommand, Key.F, ModifierKeys.Control | ModifierKeys.Shift));
        vm.ActivateRequested += (_, _) =>
        {
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
        };
        MouseDown += OnMouseNavigation;
        // The suggestion popup is a separate window: close it when the main window moves or loses activation.
        Deactivated += (_, _) => _vm.CloseAddressSuggestions();
        LocationChanged += (_, _) => _vm.CloseAddressSuggestions();
        Closing += OnClosing;
    }

    // ---------------------------------------------------------------- layout persistence

    private void ApplyLayout()
    {
        var w = _settings.Current.Window;
        Width = Math.Max(MinWidth, w.Width);
        Height = Math.Max(MinHeight, w.Height);
        if (w.Left is { } left && w.Top is { } top && IsOnScreen(left, top, Width, Height))
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = left;
            Top = top;
        }
        else
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }
        if (w.Maximized) WindowState = WindowState.Maximized;
        TreeColumn.Width = new GridLength(Math.Clamp(w.TreeWidth, 120, 1200));
        InspectorRow.Height = new GridLength(Math.Clamp(w.InspectorHeight, 80, 1600));
        NameColumn.Width = w.NameColumnWidth;
        TypeColumn.Width = w.TypeColumnWidth;
        DataColumn.Width = w.DataColumnWidth;
    }

    private static bool IsOnScreen(double left, double top, double width, double height)
    {
        var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        return screen.IntersectsWith(new Rect(left, top, Math.Min(width, 200), Math.Min(height, 100)));
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        var w = _settings.Current.Window;
        var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        if (!bounds.IsEmpty)
        {
            w.Left = bounds.Left;
            w.Top = bounds.Top;
            w.Width = bounds.Width;
            w.Height = bounds.Height;
        }
        w.Maximized = WindowState == WindowState.Maximized;
        w.TreeWidth = TreeColumn.ActualWidth;
        if (_vm.InspectorVisible) w.InspectorHeight = InspectorRow.ActualHeight;
        w.NameColumnWidth = NameColumn.ActualWidth;
        w.TypeColumnWidth = TypeColumn.ActualWidth;
        w.DataColumnWidth = DataColumn.ActualWidth;
        _vm.SaveState();
        try
        {
            _settings.Save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Settings are a convenience; failing to save them must not block closing.
        }
    }

    // ---------------------------------------------------------------- view model reactions

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.ShowDescriptionColumn):
            case nameof(MainViewModel.ShowKnowledgeColumn):
            case nameof(MainViewModel.ShowRiskColumn):
                UpdateOptionalColumns();
                break;
            case nameof(MainViewModel.InspectorVisible):
                UpdateInspectorVisibility();
                break;
            case nameof(MainViewModel.SortColumn):
            case nameof(MainViewModel.SortDescending):
                UpdateSortIndicators();
                break;
            case nameof(MainViewModel.SelectedValue) when _vm.SelectedValue is { } item:
                ValueList.ScrollIntoView(item);
                break;
        }
    }

    private GridViewColumn CreateTextColumn(string header, string property, ValueSortColumn sort, double width, string? styleKey)
    {
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(property));
        text.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        if (styleKey is not null)
        {
            text.SetValue(StyleProperty, FindResource(styleKey));
            text.SetBinding(TagProperty, new System.Windows.Data.Binding(styleKey == "RiskText" ? nameof(RegistryValueItem.RiskKey) : nameof(RegistryValueItem.KnowledgeStatusKey)));
        }
        return new GridViewColumn
        {
            Width = width,
            Header = new GridViewColumnHeader { Content = header, Command = _vm.SortCommand, CommandParameter = sort.ToString() },
            CellTemplate = new DataTemplate { VisualTree = text },
        };
    }

    /// <summary>Shows the sort chevron on the sorted column header and reports the sort state to assistive technology.</summary>
    private void UpdateSortIndicators()
    {
        var columns = ValueGrid.Columns.Concat([_descriptionColumn, _knowledgeColumn, _riskColumn]).Distinct();
        foreach (var column in columns)
        {
            if (column.Header is not GridViewColumnHeader header) continue;
            var sorted = header.CommandParameter is string name && name == _vm.SortColumn.ToString();
            var state = !sorted ? null : _vm.SortDescending ? "Descending" : "Ascending";
            header.Tag = state;
            System.Windows.Automation.AutomationProperties.SetItemStatus(header, state is null ? string.Empty : "Sorted " + state.ToLowerInvariant());
        }
    }

    private void UpdateOptionalColumns()
    {
        SetColumn(_descriptionColumn, _vm.ShowDescriptionColumn);
        SetColumn(_knowledgeColumn, _vm.ShowKnowledgeColumn);
        SetColumn(_riskColumn, _vm.ShowRiskColumn);
    }

    private void SetColumn(GridViewColumn column, bool visible)
    {
        var present = ValueGrid.Columns.Contains(column);
        if (visible && !present) ValueGrid.Columns.Add(column);
        else if (!visible && present) ValueGrid.Columns.Remove(column);
    }

    private double _inspectorHeight = 300;

    private void UpdateInspectorVisibility()
    {
        if (_vm.InspectorVisible)
        {
            InspectorHost.Visibility = Visibility.Visible;
            InspectorSplitter.Visibility = Visibility.Visible;
            InspectorSplitterRow.Height = new GridLength(4);
            InspectorRow.Height = new GridLength(InspectorRow.ActualHeight > 0 ? InspectorRow.ActualHeight : Math.Max(_inspectorHeight, _settings.Current.Window.InspectorHeight));
        }
        else
        {
            if (InspectorRow.ActualHeight > 0) _inspectorHeight = InspectorRow.ActualHeight;
            InspectorHost.Visibility = Visibility.Collapsed;
            InspectorSplitter.Visibility = Visibility.Collapsed;
            InspectorSplitterRow.Height = new GridLength(0);
            InspectorRow.Height = new GridLength(0);
        }
    }

    // ---------------------------------------------------------------- tree

    private void OnTreeSelectionChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is RegistryNodeViewModel node && !node.IsPlaceholder) _vm.SelectedNode = node;
    }

    /// <summary>Generates the containers along the node's ancestry (the tree is virtualized), then scrolls it into view.</summary>
    private void RevealNode(RegistryNodeViewModel node)
    {
        var chain = node.SelfAndAncestors().Reverse().ToList();
        ItemsControl parent = Tree;
        TreeViewItem? container = null;
        foreach (var item in chain)
        {
            container = GetContainer(parent, item);
            if (container is null) return;
            if (!ReferenceEquals(item, node))
            {
                container.IsExpanded = true;
                container.ApplyTemplate();
                container.UpdateLayout();
            }
            parent = container;
        }
        if (container is null) return;
        container.BringIntoView();
        if (Tree.IsKeyboardFocusWithin || !AddressBox.IsKeyboardFocusWithin) container.Focus();
    }

    private static TreeViewItem? GetContainer(ItemsControl parent, object item)
    {
        if (parent.ItemContainerGenerator.ContainerFromItem(item) is TreeViewItem existing) return existing;
        var index = parent.Items.IndexOf(item);
        if (index < 0) return null;
        parent.ApplyTemplate();
        if (parent.Template?.FindName("ItemsHost", parent) is ItemsPresenter presenter) presenter.ApplyTemplate();
        parent.UpdateLayout();
        var panel = FindVisualChild<VirtualizingStackPanel>(parent);
        if (panel is not null)
        {
            // BringIndexIntoView is protected; BringIndexIntoViewPublic exists on VirtualizingStackPanel.
            panel.BringIndexIntoViewPublic(index);
            parent.UpdateLayout();
        }
        return parent.ItemContainerGenerator.ContainerFromIndex(index) as TreeViewItem;
    }

    private static T? FindVisualChild<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) return match;
            // Do not descend into nested TreeViewItems: we want this level's panel.
            if (child is TreeViewItem) continue;
            if (FindVisualChild<T>(child) is { } found) return found;
        }
        return null;
    }

    // ---------------------------------------------------------------- address bar and focus

    private void FocusAddressBar()
    {
        if (!_vm.AddressBarVisible) _vm.AddressBarVisible = true;
        AddressBox.Focus();
        AddressBox.SelectAll();
    }

    private void OnAddressFocused(object sender, KeyboardFocusChangedEventArgs e) => AddressBox.SelectAll();

    // ---------------------------------------------------------------- editing shortcuts

    private static void Run(ICommand command)
    {
        if (command.CanExecute(null)) command.Execute(null);
    }

    private void OnValueDoubleClick(object sender, MouseButtonEventArgs e)
    {
        // Only a double-click on a row edits; double-clicking empty space or a header does nothing.
        if (e.OriginalSource is DependencyObject source && ItemsControl.ContainerFromElement(ValueList, source) is ListViewItem)
        {
            Run(_vm.ModifyValueCommand);
            e.Handled = true;
        }
    }

    private void OnValueListKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None) return;
        ICommand? command = e.Key switch
        {
            Key.Enter => _vm.ModifyValueCommand,
            Key.Delete => _vm.DeleteValueCommand,
            Key.F2 => _vm.RenameValueCommand,
            _ => null,
        };
        if (command is null) return;
        Run(command);
        e.Handled = true;
    }

    private void OnTreeKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None) return;
        ICommand? command = e.Key switch
        {
            Key.Delete => _vm.DeleteKeyCommand,
            Key.F2 => _vm.RenameKeyCommand,
            _ => null,
        };
        if (command is null) return;
        Run(command);
        e.Handled = true;
    }

    /// <summary>Edit > Delete and Rename act on the value list when it has focus, otherwise on the selected key.</summary>
    /// <remarks>The menu takes keyboard focus while open, so the pane that had focus last is remembered.</remarks>
    private bool ValueListHasFocus => _valueListFocusedLast && _vm.SelectedValue is not null;

    private bool _valueListFocusedLast;

    private void OnDeleteClick(object sender, RoutedEventArgs e) => Run(ValueListHasFocus ? _vm.DeleteValueCommand : _vm.DeleteKeyCommand);

    private void OnRenameClick(object sender, RoutedEventArgs e) => Run(ValueListHasFocus ? _vm.RenameValueCommand : _vm.RenameKeyCommand);

    // ---------------------------------------------------------------- address bar autocomplete

    private static readonly HashSet<Key> AddressNonEditingKeys =
    [
        Key.Left, Key.Right, Key.Up, Key.Down, Key.Home, Key.End, Key.PageUp, Key.PageDown, Key.Enter, Key.Escape, Key.Tab,
        Key.LeftShift, Key.RightShift, Key.LeftCtrl, Key.RightCtrl, Key.LeftAlt, Key.RightAlt, Key.System, Key.F6,
    ];

    /// <summary>Set by keys that edit the text, so that programmatic address changes do not open suggestions.</summary>
    private bool _addressEditPending;

    private void OnAddressTextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_addressEditPending || !AddressBox.IsKeyboardFocusWithin) return;
        _addressEditPending = false;
        _ = _vm.UpdateAddressSuggestionsAsync(AddressBox.Text);
    }

    private void OnAddressLostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        _addressEditPending = false;
        _vm.CloseAddressSuggestions();
    }

    private void MoveAddressSuggestion(int delta)
    {
        var count = AddressSuggestionList.Items.Count;
        if (count == 0) return;
        var index = AddressSuggestionList.SelectedIndex + delta;
        index = index < 0 ? count - 1 : index >= count ? 0 : index;
        AddressSuggestionList.SelectedIndex = index;
        AddressSuggestionList.ScrollIntoView(AddressSuggestionList.SelectedItem);
    }

    /// <summary>Puts a suggestion into the address bar; navigating is left to the caller (Enter) or the user (Tab).</summary>
    private void AcceptAddressSuggestion(string suggestion)
    {
        _addressEditPending = false;
        _vm.AddressText = suggestion;
        _vm.CloseAddressSuggestions();
        AddressBox.CaretIndex = AddressBox.Text.Length;
    }

    private void OnAddressSuggestionClicked(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source ||
            ItemsControl.ContainerFromElement(AddressSuggestionList, source) is not ListBoxItem { Content: string suggestion }) return;
        AcceptAddressSuggestion(suggestion);
        Run(_vm.NavigateCommand);
        e.Handled = true;
    }

    private bool HandleAddressSuggestionKey(KeyEventArgs e)
    {
        if (!_vm.AddressSuggestionsOpen) return false;
        var selected = AddressSuggestionList.SelectedItem as string;
        switch (e.Key)
        {
            case Key.Down:
                MoveAddressSuggestion(1);
                return true;
            case Key.Up:
                MoveAddressSuggestion(-1);
                return true;
            case Key.Tab when selected is not null || AddressSuggestionList.Items.Count == 1:
                AcceptAddressSuggestion(selected ?? (string)AddressSuggestionList.Items[0]);
                return true;
            case Key.Enter:
                // Not handled: the Return key binding then navigates to the accepted text.
                if (selected is not null) AcceptAddressSuggestion(selected);
                else _vm.CloseAddressSuggestions();
                return false;
            case Key.Escape:
                _vm.CloseAddressSuggestions();
                return true;
            default:
                return false;
        }
    }

    private void OnAddressKeyDown(object sender, KeyEventArgs e)
    {
        if (HandleAddressSuggestionKey(e))
        {
            e.Handled = true;
            return;
        }
        if (!AddressNonEditingKeys.Contains(e.Key)) _addressEditPending = true;
        if (e.Key == Key.Escape)
        {
            _vm.AddressText = _vm.SelectedNode?.Path?.ToAddressBarText(MainViewModel.ComputerLabel) ?? MainViewModel.ComputerLabel;
            Tree.Focus();
            e.Handled = true;
        }
    }

    /// <summary>F6 cycles focus between the address bar, the tree, the value list and the Inspector, as in File Explorer.</summary>
    private void CycleFocus()
    {
        var targets = new List<UIElement>();
        if (_vm.AddressBarVisible) targets.Add(AddressBox);
        targets.Add(Tree);
        targets.Add(ValueList);
        if (_vm.InspectorVisible) targets.Add(InspectorHost);
        var current = targets.FindIndex(t => t.IsKeyboardFocusWithin);
        var next = targets[(current + 1) % targets.Count];
        if (next == Tree && Tree.ItemContainerGenerator.ContainerFromItem(_vm.SelectedNode ?? (object)_vm.Roots[0]) is TreeViewItem tvi) tvi.Focus();
        else if (next == ValueList && ValueList.SelectedItem is not null && ValueList.ItemContainerGenerator.ContainerFromItem(ValueList.SelectedItem) is ListViewItem lvi) lvi.Focus();
        else if (next == InspectorHost) InspectorHost.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        else next.Focus();
    }

    private void OnMouseNavigation(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.XButton1 && _vm.BackCommand.CanExecute(null))
        {
            _vm.BackCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.ChangedButton == MouseButton.XButton2 && _vm.ForwardCommand.CanExecute(null))
        {
            _vm.ForwardCommand.Execute(null);
            e.Handled = true;
        }
    }

    // ---------------------------------------------------------------- menus

    private void OnFavoritesOpened(object sender, RoutedEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, FavoritesMenu)) return;
        _vm.RefreshFavorites();
        _vm.RefreshRecent();
        FavoritesMenu.Items.Clear();
        FavoritesMenu.Items.Add(new MenuItem { Header = "_Add to Favorites...", Command = _vm.AddFavoriteCommand });

        var remove = new MenuItem { Header = "_Remove Favorite", IsEnabled = _vm.Favorites.Count > 0 };
        foreach (var f in _vm.Favorites)
            remove.Items.Add(new MenuItem { Header = EscapeAccessKey(f.Folder is null ? f.Name : f.Folder + " › " + f.Name), Command = _vm.RemoveFavoriteCommand, CommandParameter = f, ToolTip = f.Path });
        FavoritesMenu.Items.Add(remove);
        FavoritesMenu.Items.Add(new MenuItem { Header = "_Organize Favorites...", Command = _vm.OrganizeFavoritesCommand, IsEnabled = _vm.Favorites.Count > 0 });

        // Folders first (as submenus), then favorites without a folder, as in the Internet Explorer favorites menu.
        if (_vm.Favorites.Count > 0) FavoritesMenu.Items.Add(new Separator());
        foreach (var folder in _vm.Favorites.Where(f => f.Folder is not null).GroupBy(f => f.Folder!, StringComparer.CurrentCultureIgnoreCase))
        {
            var sub = new MenuItem { Header = EscapeAccessKey(folder.Key) };
            foreach (var f in folder)
                sub.Items.Add(new MenuItem { Header = EscapeAccessKey(f.Name), Command = _vm.OpenFavoriteCommand, CommandParameter = f, ToolTip = f.Path });
            FavoritesMenu.Items.Add(sub);
        }
        foreach (var f in _vm.Favorites.Where(f => f.Folder is null))
            FavoritesMenu.Items.Add(new MenuItem { Header = EscapeAccessKey(f.Name), Command = _vm.OpenFavoriteCommand, CommandParameter = f, ToolTip = f.Path });

        FavoritesMenu.Items.Add(new Separator());
        var recent = new MenuItem { Header = "Recent _Locations", IsEnabled = _vm.RecentLocations.Count > 0 };
        foreach (var path in _vm.RecentLocations)
            recent.Items.Add(new MenuItem { Header = EscapeAccessKey(path), Command = _vm.OpenRecentCommand, CommandParameter = path });
        if (_vm.RecentLocations.Count > 0)
        {
            recent.Items.Add(new Separator());
            recent.Items.Add(new MenuItem { Header = "_Clear Recent Locations", Command = _vm.ClearHistoryCommand });
        }
        FavoritesMenu.Items.Add(recent);
    }

    private static string EscapeAccessKey(string text) => text.Replace("_", "__", StringComparison.Ordinal);

    private void OnExit(object sender, RoutedEventArgs e) => Close();

    private void OnAbout(object sender, RoutedEventArgs e)
    {
        var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";
        MessageBox.Show(this,
            $"RegLens {version}\nUnderstand your registry.\n\n" +
            "A Windows Registry explorer with an offline knowledge base. RegLens starts in read-only mode and sends no data anywhere unless you explicitly ask it to.\n\n" +
            $"Data folder: {_paths.Root}",
            "About RegLens", MessageBoxButton.OK, MessageBoxImage.Information);
    }
}
