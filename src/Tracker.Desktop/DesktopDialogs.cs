using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;

namespace Tracker.Desktop;

internal static class DesktopDialogs
{
    internal static void Label(Control control, string name, string? id = null)
    {
        AutomationProperties.SetName(control, name);
        if (id is not null)
            AutomationProperties.SetAutomationId(control, id);
    }

    internal static Task<bool> ConfirmAsync(Window owner, string title, string message, string action)
    {
        var dialog = MakeWindow(owner, title);
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 84 };
        var accept = new Button { Content = action, MinWidth = 84 };
        cancel.Click += (_, _) => dialog.Close(false);
        accept.Click += (_, _) => dialog.Close(true);
        dialog.Opened += (_, _) => cancel.Focus();
        dialog.Content = Layout(Body(message), cancel, accept);
        return dialog.ShowDialog<bool>(owner);
    }

    internal static Task NoticeAsync(Window owner, string title, string message)
    {
        var dialog = MakeWindow(owner, title);
        var close = new Button { Content = "Close", IsDefault = true, IsCancel = true, MinWidth = 84 };
        close.Click += (_, _) => dialog.Close();
        dialog.Content = Layout(Body(message), close);
        return dialog.ShowDialog(owner);
    }

    internal static Task<string?> AskNameAsync(Window owner)
    {
        var dialog = MakeWindow(owner, "New library");
        var input = new TextBox { PlaceholderText = "Library name" };
        Label(input, "Library name", "NewLibraryName");
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 84 };
        var create = new Button { Content = "Create library", IsDefault = true, IsEnabled = false, MinWidth = 84 };
        cancel.Click += (_, _) => dialog.Close(null);
        create.Click += (_, _) => dialog.Close(input.Text?.Trim());
        input.TextChanged += (_, _) => create.IsEnabled = !string.IsNullOrWhiteSpace(input.Text);
        dialog.Opened += (_, _) => input.Focus(NavigationMethod.Tab);
        dialog.Content = Layout(new StackPanel
        {
            Spacing = 8,
            Children = { new TextBlock { Text = "Library name" }, input }
        }, cancel, create);
        return dialog.ShowDialog<string?>(owner);
    }

    static Window MakeWindow(Window owner, string title) => new()
    {
        Title = title,
        Width = 475,
        SizeToContent = SizeToContent.Height,
        CanResize = false,
        WindowStartupLocation = WindowStartupLocation.CenterOwner,
        Icon = owner.Icon
    };

    static TextBlock Body(string message) => new()
    {
        Text = message,
        TextWrapping = Avalonia.Media.TextWrapping.Wrap,
        MaxHeight = 350
    };

    static StackPanel Layout(Control body, params Button[] buttons)
    {
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8
        };
        foreach (var button in buttons) actions.Children.Add(button);
        return new StackPanel { Margin = new Thickness(22), Spacing = 20, Children = { body, actions } };
    }
}
