using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Tracker.Desktop;

/// <summary>Editable Active Folders tree and its live tree filter.</summary>
internal sealed class ActiveFoldersPane : UserControl
{
    readonly TextBox filter = new() { PlaceholderText = "Find folders / keywords", Name = "ActiveFoldersFilter" };
    readonly CheckBox includeKeywords = new() { Content = "Include keywords", IsChecked = true, Name = "IncludeKeywords" };
    readonly TreeView tree = new() { Name = "ActiveFoldersTree" };
    readonly Button allDocuments = new() { Content = "All documents", Name = "AllDocuments" };
    readonly Grid rootPanel = new() { RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,Auto,*"), RowSpacing = 7, ClipToBounds = true, Margin = new Thickness(9, 10, 9, 8) };
    readonly List<MenuItem> libraryMenuItems = [];
    FolderMap map = new();
    string? libraryRoot;
    LibraryViewState? savedState;
    FolderTag? selected;
    bool documentMode;
    bool restoring;
    bool mapDirty;
    string? mapHash;
    TreeViewItem[]? originalRoots;
    Dictionary<TreeViewItem, bool>? originalOpenings;
    FolderTag? hiddenSelection;
    bool? expansionOverride;
    Dictionary<string, bool>? openingsBeforeOverride;
    string? pendingEditId;

    internal ActiveFoldersPane()
    {
        AutomationProperties.SetName(filter, "Active Folders tree filter");
        AutomationProperties.SetName(includeKeywords, "Include keywords in tree filter");
        AutomationProperties.SetName(tree, "Active Folders");
        AutomationProperties.SetName(allDocuments, "Show all documents");
        var heading = new TextBlock { Text = "Active Folders", FontSize = 17, FontWeight = FontWeight.Bold, Foreground = DesktopPalette.Ink, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetHeadingLevel(heading, 1);
        var actionsButton = new Button { Content = "⋯", Name = "FolderActions", HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, Width = 34, Height = 30, Padding = new Thickness(0), FontSize = 18, BorderBrush = DesktopPalette.Border, BorderThickness = new Thickness(1), Background = DesktopPalette.Surface, Foreground = DesktopPalette.Ink, CornerRadius = new CornerRadius(0) };
        AutomationProperties.SetName(actionsButton, "Active Folders actions menu");
        ToolTip.SetTip(actionsButton, "Manage, arrange, and save folders");
        var menu = new MenuFlyout();
        AddMenuAction(menu, "Add root branch  ·  Ctrl+Insert", "AddRootBranch", () => AddBranch(false));
        AddMenuAction(menu, "Add child branch  ·  Insert", "AddChildBranch", () => AddBranch(true));
        AddMenuAction(menu, "Add keyword  ·  Ctrl+K", "AddKeyword", AddKeyword);
        AddMenuAction(menu, "Rename  ·  F2", "RenameItem", BeginRename);
        AddMenuAction(menu, "Delete  ·  Delete", "DeleteItem", DeleteSelected);
        AddMenuAction(menu, "Move up  ·  Ctrl+Up", "MoveUp", () => MoveSelected(-1));
        AddMenuAction(menu, "Move down  ·  Ctrl+Down", "MoveDown", () => MoveSelected(1));
        AddMenuAction(menu, "Indent branch", "IndentBranch", IndentBranch);
        AddMenuAction(menu, "Outdent branch", "OutdentBranch", OutdentBranch);
        AddMenuAction(menu, "Expand all", "ExpandAll", () => SetExpansion(true));
        AddMenuAction(menu, "Collapse all", "CollapseAll", () => SetExpansion(false));
        AddMenuAction(menu, "Restore openings", "RestoreOpenings", RestoreOpenings);
        menu.Items.Add(new Separator());
        string commandModifier = OperatingSystem.IsMacOS() ? "⌘" : "Ctrl";
        AddMenuAction(menu, $"Save map  ·  {commandModifier}+S", "SaveMap", () => SaveMap());
        AddMenuAction(menu, $"Reload map  ·  {commandModifier}+R", "ReloadMap", ReloadMap);
        actionsButton.Flyout = menu;
        var headerRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 6 };
        headerRow.Children.Add(heading);
        Grid.SetColumn(actionsButton, 1);
        headerRow.Children.Add(actionsButton);
        var filterRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,30"), ColumnSpacing = 4 };
        filter.MinWidth = 0;
        filter.Height = 34;
        filter.Padding = new Thickness(9, 5);
        filter.BorderBrush = DesktopPalette.Border;
        filter.BorderThickness = new Thickness(1);
        filter.Background = DesktopPalette.Surface;
        filter.Foreground = DesktopPalette.Ink;
        filter.PlaceholderText = "Find folders or keywords";
        filter.CornerRadius = new CornerRadius(0);
        filterRow.Children.Add(filter);
        var clear = new Button { Content = "×", Name = "ClearTreeFilter", HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(0), Width = 30, Height = 34, BorderBrush = DesktopPalette.Border, BorderThickness = new Thickness(1), Background = DesktopPalette.Surface, Foreground = DesktopPalette.Muted, CornerRadius = new CornerRadius(0) };
        AutomationProperties.SetName(clear, "Clear tree filter");
        clear.Click += (_, _) => ClearFilter();
        Grid.SetColumn(clear, 1);
        filterRow.Children.Add(clear);
        allDocuments.HorizontalAlignment = HorizontalAlignment.Stretch;
        allDocuments.HorizontalContentAlignment = HorizontalAlignment.Left;
        allDocuments.Height = 36;
        allDocuments.Padding = new Thickness(10, 5);
        allDocuments.BorderThickness = new Thickness(1, 1, 1, 1);
        allDocuments.CornerRadius = new CornerRadius(0);
        allDocuments.Click += (_, _) => { selected = null; hiddenSelection = null; documentMode = false; tree.SelectedItem = null; RaiseSelectionChanged(); };
        includeKeywords.VerticalAlignment = VerticalAlignment.Center;
        includeKeywords.Foreground = DesktopPalette.Muted;
        includeKeywords.FontSize = 12;
        var treeHeading = new TextBlock { Text = "FOLDER STRUCTURE", FontSize = 10, FontWeight = FontWeight.Bold, Foreground = DesktopPalette.Muted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(1, 3, 0, 0) };
        AutomationProperties.SetName(treeHeading, "Folder structure");
        rootPanel.Children.Add(headerRow);
        rootPanel.Children.Add(allDocuments);
        Grid.SetRow(allDocuments, 1);
        rootPanel.Children.Add(filterRow);
        Grid.SetRow(filterRow, 2);
        rootPanel.Children.Add(includeKeywords);
        Grid.SetRow(includeKeywords, 3);
        rootPanel.Children.Add(treeHeading);
        Grid.SetRow(treeHeading, 4);
        tree.VerticalAlignment = VerticalAlignment.Stretch;
        tree.ClipToBounds = true;
        ScrollViewer.SetHorizontalScrollBarVisibility(tree, Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled);
        tree.Background = Brushes.Transparent;
        tree.Foreground = DesktopPalette.Ink;
        tree.BorderThickness = new Thickness(0);
        rootPanel.Children.Add(tree);
        Grid.SetRow(tree, 5);
        Content = rootPanel;
        tree.SelectionChanged += (_, _) =>
        {
            if (restoring) return;
            var item = tree.SelectedItem as TreeViewItem;
            selected = item?.Tag as FolderTag;
            if (selected is { Kind: "group" }) selected = selected with { Kind = "branch" };
            if (item != null && !string.IsNullOrEmpty(filter.Text)) hiddenSelection = selected;
            documentMode = true;
            RaiseSelectionChanged();
        };
        filter.TextChanged += (_, _) => { if (!restoring) ApplyFilter(); };
        includeKeywords.IsCheckedChanged += (_, _) => { if (!restoring) ApplyFilter(); };
        filter.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { ClearFilter(); e.Handled = true; }
            else if (e.Key == Key.Enter) { ApplyFilter(); e.Handled = true; }
        };
        tree.KeyDown += (_, e) => HandleKey(e);
        SetValue(MinHeightProperty, 160d);
    }

    internal event EventHandler? SelectionChanged;
    internal event Action<string>? Error;
    internal bool HasUnsavedChanges => mapDirty;
    internal IReadOnlyList<string>? SelectedRules => !documentMode || selected is null ? null : RulesFor(selected);

    internal bool SavePendingChanges() => SaveMap();

    internal string? SelectedPath()
    {
        if (!documentMode || selected is not { } tag) return null;
        var names = new Stack<string>();
        for (FolderNode? node = tag.Folder; node is not null; node = ParentOf(node))
            names.Push(node.Title);
        return string.Join(" / ", names);
    }

    internal void SetDocumentMode(bool active)
    {
        documentMode = active;
        RaiseSelectionChanged();
    }

    internal void SetLibrary(string? root, LibraryViewState? state)
    {
        libraryRoot = root;
        foreach (var item in libraryMenuItems) item.IsEnabled = root is not null;
        savedState = state;
        map = root is null ? new FolderMap() : FolderMap.Load(root);
        mapHash = root is not null && File.Exists(FolderMap.FilePath(root)) ? JsonIO.Hash(FolderMap.FilePath(root)) : null;
        mapDirty = false;
        selected = null;
        hiddenSelection = null;
        documentMode = state?.DocumentsUseActiveFolder ?? false;
        includeKeywords.IsChecked = state?.TreeFilterIncludeKeywords ?? true;
        ClearFilter();
        BuildTree(state);
        RaiseSelectionChanged();
    }

    internal void RememberSelection(LibraryViewState state)
    {
        var tag = selected;
        state.FolderId = tag?.Folder.Id ?? "";
        state.NodeKind = tag?.Kind ?? "branch";
        state.KeywordIndex = tag?.Index ?? -1;
        state.KeywordText = tag?.Kind == "keyword" ? tag.Folder.Keywords.ElementAtOrDefault(tag.Index) ?? "" : "";
        state.DocumentsUseActiveFolder = documentMode;
        state.TreeFilterIncludeKeywords = includeKeywords.IsChecked ?? true;
    }

    internal bool SelectFolderForSmokeTest(string title)
    {
        ClearFilter();
        var item = Flatten(tree.Items.OfType<TreeViewItem>())
            .FirstOrDefault(candidate => candidate.Tag is FolderTag { Kind: "branch" } &&
                candidate.Header is TextBlock label && string.Equals(label.Text, title, StringComparison.Ordinal));
        if (item is null) return false;
        foreach (var parent in ParentItems(item)) parent.IsExpanded = true;
        tree.SelectedItem = item;
        tree.Focus();
        if (selected?.Folder.Id != ((FolderTag)item.Tag!).Folder.Id)
        {
            selected = (FolderTag)item.Tag!;
            documentMode = true;
            RaiseSelectionChanged();
        }
        return ReferenceEquals(tree.SelectedItem, item);
    }

    static string[] RulesFor(FolderTag tag) => tag.Kind == "keyword" ? [tag.Folder.Keywords.ElementAtOrDefault(tag.Index) ?? ""] : [.. tag.Folder.Keywords];
    void AddMenuAction(MenuFlyout flyout, string title, string name, Action action)
    {
        var item = new MenuItem { Header = title, Name = name, IsEnabled = false };
        AutomationProperties.SetName(item, title);
        item.Click += (_, _) => Try(action);
        flyout.Items.Add(item);
        libraryMenuItems.Add(item);
    }
    void RaiseSelectionChanged()
    {
        bool allActive = !documentMode || selected is null;
        allDocuments.Background = allActive ? DesktopPalette.AccentTint : DesktopPalette.Surface;
        allDocuments.BorderBrush = allActive ? DesktopPalette.Accent : DesktopPalette.Border;
        allDocuments.Foreground = allActive ? DesktopPalette.Accent : DesktopPalette.Ink;
        allDocuments.FontWeight = allActive ? FontWeight.SemiBold : FontWeight.Normal;
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }
    static IEnumerable<TreeViewItem> Flatten(IEnumerable<TreeViewItem> items) => items.SelectMany(item => new[] { item }.Concat(Flatten(item.Items.OfType<TreeViewItem>())));
    static IEnumerable<TreeViewItem> ParentItems(TreeViewItem item) { for (var parent = item.Parent as TreeViewItem; parent != null; parent = parent.Parent as TreeViewItem) yield return parent; }
    static bool Same(FolderTag a, FolderTag b) => a.Folder.Id == b.Folder.Id && a.Kind == b.Kind && (a.Kind != "keyword" || a.Index == b.Index);

    void BuildTree(LibraryViewState? state = null)
    {
        restoring = true;
        try
        {
            tree.Items.Clear();
            foreach (var node in map.Roots) tree.Items.Add(BuildBranch(node));
            if (state is not null)
            {
                var wanted = new FolderTag(FindFolder(state.FolderId) ?? new FolderNode(), state.NodeKind, state.KeywordIndex, state.KeywordText);
                selected = FindItem(wanted);
                tree.SelectedItem = selected is null ? null : Flatten(tree.Items.OfType<TreeViewItem>()).FirstOrDefault(x => x.Tag is FolderTag tag && Same(tag, selected));
            }
            RestoreVisibilityAndMode();
        }
        finally { restoring = false; }
        RaiseSelectionChanged();
    }

    TreeViewItem BuildBranch(FolderNode folder)
    {
        var row = new TreeViewItem { Header = Header(folder.Title, folder.Id, "branch"), Tag = new FolderTag(folder, "branch"), IsExpanded = folder.Expanded, Name = "Branch_" + folder.Id };
        if (folder.Keywords.Count > 0)
        {
            var group = new TreeViewItem { Header = Header("Keywords", folder.Id, "group"), Tag = new FolderTag(folder, "group"), IsExpanded = folder.KeywordsExpanded, Name = "Keywords_" + folder.Id };
            for (var i = 0; i < folder.Keywords.Count; i++) group.Items.Add(new TreeViewItem { Header = Header(folder.Keywords[i], folder.Id, "keyword", i), Tag = new FolderTag(folder, "keyword", i, folder.Keywords[i]), Name = $"Keyword_{folder.Id}_{i}" });
            group.PropertyChanged += (_, e) => { if (e.Property == TreeViewItem.IsExpandedProperty && !restoring && !FilterActive) { folder.KeywordsExpanded = group.IsExpanded; mapDirty = true; } };
            row.Items.Add(group);
        }
        foreach (var child in folder.Children) row.Items.Add(BuildBranch(child));
        row.PropertyChanged += (_, e) => { if (e.Property == TreeViewItem.IsExpandedProperty && !restoring && !FilterActive) { folder.Expanded = row.IsExpanded; mapDirty = true; } };
        return row;
    }

    Control Header(string text, string id, string kind, int index = -1)
    {
        var label = new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Name = "Label_" + id + "_" + kind + "_" + index, Margin = kind == "keyword" ? new Thickness(3, 0, 0, 0) : new Thickness(0) };
        label.Foreground = kind switch { "group" => DesktopPalette.Muted, "keyword" => DesktopPalette.Muted, _ => DesktopPalette.Ink };
        label.FontWeight = kind switch { "group" => FontWeight.SemiBold, "branch" => FontWeight.Medium, _ => FontWeight.Normal };
        label.FontSize = kind == "group" ? 11 : 13;
        AutomationProperties.SetName(label, kind switch { "keyword" => "Keyword " + text, "group" => "Keyword group", _ => "Folder " + text });
        ToolTip.SetTip(label, text);
        label.DoubleTapped += (_, _) => { if (kind != "group") StartEdit(id, kind, index); };
        return label;
    }

    bool FilterActive => originalRoots != null;
    FolderNode? FindFolder(string id) => Walk(map.Roots).FirstOrDefault(x => x.Id == id);
    static IEnumerable<FolderNode> Walk(IEnumerable<FolderNode> nodes) => nodes.SelectMany(x => new[] { x }.Concat(Walk(x.Children)));
    FolderTag? FindItem(FolderTag wanted)
    {
        var folder = FindFolder(wanted.Folder.Id);
        if (folder is null) return null;
        if (wanted.Kind == "keyword" && wanted.Index >= 0 && wanted.Index < folder.Keywords.Count && folder.Keywords[wanted.Index] == wanted.Text) return new FolderTag(folder, "keyword", wanted.Index, wanted.Text);
        return wanted.Kind == "keyword" ? folder.Keywords.Select((text, i) => new FolderTag(folder, "keyword", i, text)).FirstOrDefault(x => x.Text == wanted.Text) : new FolderTag(folder, wanted.Kind == "group" ? "group" : "branch");
    }

    void ApplyFilter()
    {
        string query = filter.Text?.Trim() ?? "";
        if (query.Length == 0) { ClearFilter(); return; }
        var selectedTag = selected;
        restoring = true;
        try
        {
            if (originalRoots is null)
            {
                originalRoots = tree.Items.OfType<TreeViewItem>().ToArray();
                originalOpenings = Flatten(originalRoots).ToDictionary(x => x, x => x.IsExpanded);
            }
            hiddenSelection = selectedTag;
            var roots = new List<TreeViewItem>();
            TreeViewItem? FilterItem(TreeViewItem source, bool retain)
            {
                var tag = (FolderTag)source.Tag!;
                bool searchable = tag.Kind == "branch" || (includeKeywords.IsChecked ?? true) && tag.Kind == "keyword";
                bool match = searchable && (source.Header as Control is TextBlock text && text.Text?.Contains(query, StringComparison.OrdinalIgnoreCase) == true);
                bool keepChildren = retain || (match && tag.Kind == "branch");
                var children = source.Items.OfType<TreeViewItem>().Select(x => FilterItem(x, keepChildren)).Where(x => x != null).Cast<TreeViewItem>().ToArray();
                if (!retain && !match && children.Length == 0) return null;
                var clone = new TreeViewItem { Header = CloneHeader(source), Tag = tag, IsExpanded = children.Length > 0, Name = source.Name };
                foreach (var child in children) clone.Items.Add(child);
                return clone;
            }
            foreach (var item in originalRoots) if (FilterItem(item, false) is { } clone) roots.Add(clone);
            tree.Items.Clear(); foreach (var root in roots) tree.Items.Add(root);
            var visible = hiddenSelection is null ? null : Flatten(roots).FirstOrDefault(x => x.Tag is FolderTag tag && Same(tag, hiddenSelection));
            while (visible != null && ParentItems(visible).Any(x => !x.IsExpanded)) visible = visible.Parent as TreeViewItem;
            tree.SelectedItem = visible;
        }
        finally { restoring = false; }
    }

    static Control CloneHeader(TreeViewItem item) => item.Header is TextBlock text ? new TextBlock { Text = text.Text, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center } : new TextBlock { Text = item.Header?.ToString() ?? "" };
    void ClearFilter()
    {
        restoring = true;
        try
        {
            filter.Text = "";
            if (originalRoots is null) return;
            var savedSelection = hiddenSelection;
            tree.Items.Clear();
            foreach (var item in originalRoots) { tree.Items.Add(item); item.IsExpanded = originalOpenings?.GetValueOrDefault(item) ?? item.IsExpanded; }
            foreach (var item in Flatten(originalRoots)) item.IsExpanded = originalOpenings?.GetValueOrDefault(item) ?? item.IsExpanded;
            originalRoots = null; originalOpenings = null; hiddenSelection = null;
            selected = savedSelection is null ? null : FindItem(savedSelection);
            tree.SelectedItem = selected is null ? null : Flatten(tree.Items.OfType<TreeViewItem>()).FirstOrDefault(x => x.Tag is FolderTag tag && Same(tag, selected));
        }
        finally { restoring = false; }
    }

    void RestoreVisibilityAndMode()
    {
        if (selected is null) tree.SelectedItem = null;
        documentMode = savedState?.DocumentsUseActiveFolder ?? documentMode;
    }
    void AddBranch(bool child)
    {
        if (libraryRoot is null) { Error?.Invoke("Open a library before editing Active Folders."); return; }
        var parent = selected?.Folder;
        if (child && parent is null) { Error?.Invoke("Select a parent branch first."); return; }
        var node = new FolderNode();
        if (child) { parent!.Children.Add(node); parent.Expanded = true; } else map.Roots.Add(node);
        mapDirty = true; BuildTree(new LibraryViewState { FolderId = node.Id, NodeKind = "branch" }); StartEdit(node.Id, "branch");
    }
    void AddKeyword()
    {
        if (libraryRoot is null || selected is null) { Error?.Invoke("Select a branch before adding a keyword."); return; }
        var folder = selected.Folder;
        folder.Keywords.Add("New keyword"); folder.Expanded = folder.KeywordsExpanded = true; mapDirty = true;
        BuildTree(new LibraryViewState { FolderId = folder.Id, NodeKind = "keyword", KeywordIndex = folder.Keywords.Count - 1, KeywordText = "New keyword" });
        StartEdit(folder.Id, "keyword", folder.Keywords.Count - 1);
    }
    void BeginRename() { if (selected is { Kind: not "group" } tag) StartEdit(tag.Folder.Id, tag.Kind, tag.Index); }
    void StartEdit(string id, string kind, int index = -1)
    {
        string value = kind == "keyword" ? FindFolder(id)?.Keywords.ElementAtOrDefault(index) ?? "" : kind == "branch" ? FindFolder(id)?.Title ?? "" : "";
        if (kind == "group") return;
        var editor = new TextBox { Text = value, MinWidth = 130, Name = "InlineFolderEditor" };
        AutomationProperties.SetName(editor, "Edit " + kind);
        editor.KeyDown += (_, e) => { if (e.Key == Key.Enter) { CommitEdit(id, kind, index, editor.Text); e.Handled = true; } else if (e.Key == Key.Escape) { BuildTree(new LibraryViewState { FolderId = id, NodeKind = kind, KeywordIndex = index, KeywordText = value }); e.Handled = true; } };
        editor.LostFocus += (_, _) => CommitEdit(id, kind, index, editor.Text);
        var target = Flatten(tree.Items.OfType<TreeViewItem>()).FirstOrDefault(x => x.Tag is FolderTag tag && tag.Folder.Id == id && tag.Kind == kind && (kind != "keyword" || tag.Index == index));
        if (target is null) return;
        target.Header = editor; pendingEditId = id; editor.Focus(); editor.SelectAll();
    }
    void CommitEdit(string id, string kind, int index, string? value)
    {
        if (pendingEditId != id) return;
        pendingEditId = null;
        string title = value?.Trim() ?? "";
        if (title.Length == 0) { Error?.Invoke("A folder or keyword name cannot be empty."); BuildTree(new LibraryViewState { FolderId = id, NodeKind = kind, KeywordIndex = index }); return; }
        var folder = FindFolder(id);
        if (folder is null) return;
        if (kind == "keyword" && index >= 0 && index < folder.Keywords.Count) folder.Keywords[index] = title;
        else if (kind == "branch") folder.Title = title;
        mapDirty = true;
        BuildTree(new LibraryViewState { FolderId = id, NodeKind = kind, KeywordIndex = index, KeywordText = title });
    }

    void DeleteSelected()
    {
        if (selected is null || libraryRoot is null) return;
        var tag = selected;
        if (tag.Kind == "keyword") tag.Folder.Keywords.RemoveAt(tag.Index);
        else if (tag.Kind == "group") tag.Folder.Keywords.Clear();
        else Siblings(tag.Folder).Remove(tag.Folder);
        selected = null; mapDirty = true; BuildTree(); RaiseSelectionChanged();
    }
    List<FolderNode> Siblings(FolderNode target)
    {
        if (map.Roots.Contains(target)) return map.Roots;
        foreach (var parent in Walk(map.Roots)) if (parent.Children.Contains(target)) return parent.Children;
        throw new InvalidOperationException("Branch no longer exists.");
    }
    FolderNode? ParentOf(FolderNode target) => Walk(map.Roots).FirstOrDefault(node => node.Children.Contains(target));
    void IndentBranch()
    {
        if (selected is not { Kind: "branch" } tag) return;
        var siblings = Siblings(tag.Folder);
        int index = siblings.IndexOf(tag.Folder);
        if (index <= 0) return;
        var parent = siblings[index - 1];
        siblings.RemoveAt(index);
        parent.Children.Add(tag.Folder);
        parent.Expanded = true;
        mapDirty = true;
        BuildTree(new LibraryViewState { FolderId = tag.Folder.Id, NodeKind = "branch" });
    }
    void OutdentBranch()
    {
        if (selected is not { Kind: "branch" } tag) return;
        var parent = ParentOf(tag.Folder);
        if (parent is null) return;
        int index = parent.Children.IndexOf(tag.Folder);
        parent.Children.RemoveAt(index);
        var destination = Siblings(parent);
        destination.Insert(destination.IndexOf(parent) + 1, tag.Folder);
        mapDirty = true;
        BuildTree(new LibraryViewState { FolderId = tag.Folder.Id, NodeKind = "branch" });
    }
    void MoveSelected(int direction)
    {
        if (selected is not { Kind: not "group" } tag) return;
        int i, next;
        if (tag.Kind == "keyword")
        {
            var words = tag.Folder.Keywords; i = tag.Index; next = i + direction;
            if (next < 0 || next >= words.Count) return;
            (words[i], words[next]) = (words[next], words[i]);
        }
        else
        {
            var nodes = Siblings(tag.Folder); i = nodes.IndexOf(tag.Folder); next = i + direction;
            if (next < 0 || next >= nodes.Count) return;
            (nodes[i], nodes[next]) = (nodes[next], nodes[i]);
        }
        mapDirty = true; BuildTree(new LibraryViewState { FolderId = tag.Folder.Id, NodeKind = tag.Kind, KeywordIndex = tag.Kind == "keyword" ? next : -1, KeywordText = tag.Kind == "keyword" ? tag.Folder.Keywords[next] : "" });
    }

    void SetExpansion(bool expand)
    {
        var items = Flatten(tree.Items.OfType<TreeViewItem>()).Where(x => x.Items.Count > 0).ToArray();
        restoring = true;
        try
        {
        if (expansionOverride == expand && openingsBeforeOverride is not null)
        {
            foreach (var item in items) item.IsExpanded = openingsBeforeOverride.GetValueOrDefault(ExpansionKey(item));
            expansionOverride = null; openingsBeforeOverride = null; return;
        }
        openingsBeforeOverride ??= items.ToDictionary(ExpansionKey, x => x.IsExpanded);
        expansionOverride = expand;
        foreach (var item in items) item.IsExpanded = expand;
        }
        finally { restoring = false; }
    }
    static string ExpansionKey(TreeViewItem item) => item.Tag is FolderTag tag ? tag.Folder.Id + "|" + tag.Kind : "";
    void RestoreOpenings()
    {
        if (expansionOverride is null || openingsBeforeOverride is null) return;
        restoring = true;
        try { foreach (var item in Flatten(tree.Items.OfType<TreeViewItem>())) item.IsExpanded = openingsBeforeOverride.GetValueOrDefault(ExpansionKey(item)); expansionOverride = null; openingsBeforeOverride = null; }
        finally { restoring = false; }
    }
    bool SaveMap()
    {
        if (!mapDirty) return true;
        if (libraryRoot is null) return false;
        try
        {
            string path = FolderMap.FilePath(libraryRoot);
            if (mapHash is null ? File.Exists(path) : !File.Exists(path) || JsonIO.Hash(path) != mapHash)
                throw new IOException("The active-folder map changed outside Tracker. Your edits remain in memory; reload the map before saving.");
            JsonIO.Write(path, map);
            mapHash = JsonIO.Hash(path);
            mapDirty = false;
            return true;
        }
        catch (Exception ex) { Error?.Invoke(ex.Message); return false; }
    }
    void ReloadMap()
    {
        if (libraryRoot is null) return;
        if (mapDirty) { Error?.Invoke("Save your Active Folders changes before reloading the map."); return; }
        try
        {
            map = FolderMap.Load(libraryRoot);
            mapHash = File.Exists(FolderMap.FilePath(libraryRoot)) ? JsonIO.Hash(FolderMap.FilePath(libraryRoot)) : null;
            mapDirty = false;
            selected = null;
            BuildTree();
            RaiseSelectionChanged();
        }
        catch (Exception ex) { Error?.Invoke(ex.Message); }
    }
    void HandleKey(KeyEventArgs e)
    {
        var saveModifier = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        switch (e.Key)
        {
            case Key.Insert when e.KeyModifiers.HasFlag(KeyModifiers.Control): AddBranch(false); break;
            case Key.Insert: AddBranch(true); break;
            case Key.K when e.KeyModifiers.HasFlag(KeyModifiers.Control): AddKeyword(); break;
            case Key.F2: BeginRename(); break;
            case Key.Delete: DeleteSelected(); break;
            case Key.Up when e.KeyModifiers.HasFlag(KeyModifiers.Control): MoveSelected(-1); break;
            case Key.Down when e.KeyModifiers.HasFlag(KeyModifiers.Control): MoveSelected(1); break;
            case Key.S when e.KeyModifiers.HasFlag(saveModifier): SaveMap(); break;
            case Key.R when e.KeyModifiers.HasFlag(saveModifier): ReloadMap(); break;
            case Key.Enter: documentMode = true; RaiseSelectionChanged(); break;
            default: return;
        }
        e.Handled = true;
    }
    void Try(Action action) { try { action(); } catch (Exception ex) { Error?.Invoke(ex.Message); } }

    sealed record FolderTag(FolderNode Folder, string Kind, int Index = -1, string Text = "");
}
