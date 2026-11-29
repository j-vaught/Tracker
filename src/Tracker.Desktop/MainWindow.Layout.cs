using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;

namespace Tracker.Desktop;

internal sealed partial class MainWindow
{
    MenuItem MenuAction(string label, string id, Func<Task> action)
    {
        var item = new MenuItem { Header = label };
        DesktopDialogs.Label(item, label, id);
        item.Click += async (_, _) => await GuardAsync(action);
        return item;
    }

    static Button MenuButton(object label, string name, string id, params MenuItem[] items)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7 };
        content.Children.Add(label as Control ?? new TextBlock { Text = label.ToString() });
        content.Children.Add(new TextBlock { Text = "⌄", Foreground = DesktopPalette.Muted, VerticalAlignment = VerticalAlignment.Center });
        var menu = new MenuFlyout();
        foreach (var item in items) menu.Items.Add(item);
        var button = new Button { Content = content, Flyout = menu, MinHeight = 36, Padding = new Thickness(12, 7) };
        DesktopPalette.Secondary(button);
        DesktopDialogs.Label(button, name, id);
        return button;
    }

    Control BuildWorkspace(MenuItem openLibrary, MenuItem createLibrary, MenuItem settings, MenuItem help)
    {
        var toolbar = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12 };
        var branding = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14, VerticalAlignment = VerticalAlignment.Center };
        branding.Children.Add(new TextBlock { Text = "Tracker", FontSize = 22, FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center });
        branding.Children.Add(MenuButton(location, "Choose library", "ChooseLibrary", openLibrary, createLibrary, showRoot));
        toolbar.Children.Add(branding);

        var commands = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
        var addOther = MenuButton("Add other", "Add other record types", "AddOther", newCabinet, addNote, newChronicle, recordAudio);
        addOther.Bind(IsEnabledProperty, newDocument.GetObservable(IsEnabledProperty));
        DesktopPalette.Secondary(refresh);
        DesktopPalette.Primary(newDocument);
        commands.Children.Add(refresh);
        commands.Children.Add(MenuButton("Library tools", "Library tools", "LibraryTools", settings, issuesButton, help));
        commands.Children.Add(new Border { Width = 1, Background = DesktopPalette.Border, Margin = new Thickness(3, 4) });
        commands.Children.Add(newDocument);
        commands.Children.Add(addOther);
        Grid.SetColumn(commands, 1);
        toolbar.Children.Add(commands);

        var navigation = new Border { Background = DesktopPalette.Sidebar, Padding = new Thickness(8, 10, 8, 4), Child = folders };
        var list = BuildResults();
        var inspector = BuildInspector();
        workbench.Background = DesktopPalette.Border;
        workbench.ColumnSpacing = 1;
        workbench.RowSpacing = 1;
        workbench.Children.Add(navigation);
        workbench.Children.Add(list);
        workbench.Children.Add(inspector);
        bool? compact = null;
        void Arrange(double width)
        {
            bool narrow = width < 1125;
            if (compact == narrow) return;
            compact = narrow;
            workbench.ColumnDefinitions = new ColumnDefinitions(narrow ? "200,*" : "246,*,325");
            workbench.RowDefinitions = new RowDefinitions(narrow ? "3*,2*" : "*");
            Grid.SetRowSpan(navigation, narrow ? 2 : 1);
            Grid.SetColumn(list, 1);
            Grid.SetColumn(inspector, narrow ? 1 : 2);
            Grid.SetRow(inspector, narrow ? 1 : 0);
        }
        Arrange(Width);
        SizeChanged += (_, e) => Arrange(e.NewSize.Width);

        var start = new StackPanel { Spacing = 14, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        start.Children.Add(new TextBlock { Text = "Open a Tracker library", FontSize = 28, FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Center });
        var open = Action("Open library…", "OpenLibraryStart", PickLibraryAsync);
        var create = Action("New library…", "NewLibraryStart", NewLibraryAsync);
        DesktopPalette.Primary(open);
        DesktopPalette.Secondary(create);
        start.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center, Children = { open, create } });
        noLibrary.Background = DesktopPalette.Canvas;
        noLibrary.Child = start;

        status.FontSize = 12;
        status.Foreground = DesktopPalette.Muted;
        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        root.Children.Add(new Border
        {
            Background = DesktopPalette.Surface, BorderBrush = DesktopPalette.Border, BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(16, 12), Child = toolbar
        });
        root.Children.Add(workbench);
        root.Children.Add(noLibrary);
        Grid.SetRow(workbench, 1);
        Grid.SetRow(noLibrary, 1);
        var footer = new Border
        {
            Background = DesktopPalette.Surface, BorderBrush = DesktopPalette.Border, BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(16, 6), Child = status
        };
        Grid.SetRow(footer, 2);
        root.Children.Add(footer);
        return root;
    }

    Control BuildResults()
    {
        categories.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<string>((label, _) =>
            new TextBlock { Text = label, FontSize = 15, FontWeight = FontWeight.SemiBold });
        categories.Styles.Add(new Style(selector => selector.OfType<TabStripItem>())
        {
            Setters = { new Setter(TemplatedControl.PaddingProperty, new Thickness(13, 9)), new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(0)) }
        });
        categories.Styles.Add(new Style(selector => selector.OfType<TabStripItem>().Class(":selected"))
        {
            Setters = { new Setter(TemplatedControl.BackgroundProperty, DesktopPalette.AccentTint), new Setter(TemplatedControl.ForegroundProperty, DesktopPalette.Accent) }
        });
        var tabs = new Border { Child = categories, Background = DesktopPalette.Surface, Padding = new Thickness(8, 7, 8, 0) };

        var columns = new List<MenuItem>();
        foreach (var column in results.Columns.Skip(2))
        {
            var item = new MenuItem { Header = column.Header, ToggleType = MenuItemToggleType.CheckBox, IsChecked = column.IsVisible };
            item.Click += (_, _) => column.IsVisible = item.IsChecked;
            columns.Add(item);
        }
        var columnButton = MenuButton("Columns", "Choose result columns", "ChooseColumns", columns.ToArray());
        var search = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 12 };
        filter.MinHeight = 36;
        filter.CornerRadius = new CornerRadius(0);
        filter.Background = DesktopPalette.Surface;
        filter.BorderBrush = DesktopPalette.Border;
        resultCount.FontSize = 12;
        resultCount.Foreground = DesktopPalette.Muted;
        search.Children.Add(filter);
        Grid.SetColumn(resultCount, 1);
        search.Children.Add(resultCount);
        Grid.SetColumn(columnButton, 2);
        search.Children.Add(columnButton);
        var header = new StackPanel { Spacing = 10, Margin = new Thickness(16, 11) };
        header.Children.Add(search);
        activeScope.Foreground = DesktopPalette.Muted;
        activeScope.FontSize = 12;
        activeScope.FontWeight = FontWeight.SemiBold;
        activeScope.MaxLines = 2;
        activeScope.TextTrimming = TextTrimming.CharacterEllipsis;
        header.Children.Add(activeScope);

        results.BorderThickness = new Thickness(0, 1, 0, 0);
        results.BorderBrush = DesktopPalette.Border;
        results.Styles.Add(new Style(selector => selector.OfType<DataGridColumnHeader>())
        {
            Setters =
            {
                new Setter(TemplatedControl.BackgroundProperty, DesktopPalette.Canvas),
                new Setter(TemplatedControl.ForegroundProperty, DesktopPalette.Ink),
                new Setter(TemplatedControl.FontWeightProperty, FontWeight.SemiBold),
                new Setter(TemplatedControl.FontSizeProperty, 12d)
            }
        });
        foreach (var button in new[] { exportChecked, deleteChecked }) DesktopPalette.Secondary(button);
        selectionBar.Background = DesktopPalette.Canvas;
        selectionBar.BorderBrush = DesktopPalette.Border;
        selectionBar.BorderThickness = new Thickness(0, 1, 0, 0);
        selectionBar.Padding = new Thickness(16, 8);
        var selection = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 8 };
        selection.Children.Add(selectionCount);
        Grid.SetColumn(exportChecked, 1);
        selection.Children.Add(exportChecked);
        Grid.SetColumn(deleteChecked, 2);
        selection.Children.Add(deleteChecked);
        selectionBar.Child = selection;

        var list = new Grid
        {
            Background = DesktopPalette.Surface, RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto"),
            Children = { tabs, header, results, selectionBar }
        };
        Grid.SetRow(header, 1);
        Grid.SetRow(results, 2);
        Grid.SetRow(selectionBar, 3);
        return list;
    }

    Control BuildInspector()
    {
        var label = new TextBlock { Text = "Record details", FontSize = 16, FontWeight = FontWeight.Bold };
        AutomationProperties.SetHeadingLevel(label, 1);
        recordStatus.FontSize = 12;
        recordStatus.Foreground = DesktopPalette.Muted;
        var heading = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8, Children = { label, recordStatus } };
        Grid.SetColumn(recordStatus, 1);

        detail.Foreground = DesktopPalette.Muted;
        detail.FontSize = 13;
        var details = new StackPanel { Spacing = 8, Children = { detailCaption, detail } };
        var content = new StackPanel { Spacing = 18, Margin = new Thickness(18, 16), Children = { detailTitle, recordFields, details } };
        var scroll = new ScrollViewer { Content = content, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        DesktopPalette.Secondary(openAttachment);
        DesktopPalette.Secondary(editRecord);
        editRecord.FontWeight = FontWeight.SemiBold;
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { openAttachment, editRecord } };

        var top = new Border { Padding = new Thickness(18, 15), BorderBrush = DesktopPalette.Border, BorderThickness = new Thickness(0, 0, 0, 1), Child = heading };
        var bottom = new Border { Padding = new Thickness(18, 11), BorderBrush = DesktopPalette.Border, BorderThickness = new Thickness(0, 1, 0, 0), Child = actions };
        var panel = new Grid { Background = DesktopPalette.Canvas, RowDefinitions = new RowDefinitions("Auto,*,Auto"), Children = { top, scroll, bottom } };
        Grid.SetRow(scroll, 1);
        Grid.SetRow(bottom, 2);
        return panel;
    }

    void ShowRecord(ResultRow? item)
    {
        recordFields.Children.Clear();
        detailTitle.Text = item?.Title ?? "Select a record";
        detailTitle.FontSize = item is null ? 18 : 23;
        recordStatus.Text = item?.Review;
        detailCaption.IsVisible = item is not null;
        detail.Text = item is null ? "Choose a row to see its metadata and attachment." :
            string.IsNullOrWhiteSpace(item.Record.Details) ? "No details or keywords" : item.Record.Details;
        if (item is null) return;

        var record = item.Record;
        AddField("Author", record.Author);
        AddField("Year", record.Year);
        AddField("Venue", record.Venue);
        AddField("Source", record.Source);
        AddField("Added", record.Date);
        AddField("Score", record.Score);
        AddField("Imported via", record.AddedVia);
        AddField("Attachment", string.IsNullOrWhiteSpace(record.OriginalFilename) ? record.Attachment : record.OriginalFilename);
        AddField("Issue", item.Issue);

        void AddField(string name, string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            var nameLabel = new TextBlock { Text = name, FontSize = 12, Foreground = DesktopPalette.Muted, TextWrapping = TextWrapping.Wrap };
            var valueText = new SelectableTextBlock { Text = value, TextWrapping = TextWrapping.Wrap };
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("78,*"), ColumnSpacing = 8, Children = { nameLabel, valueText } };
            Grid.SetColumn(valueText, 1);
            recordFields.Children.Add(row);
        }
    }
}
