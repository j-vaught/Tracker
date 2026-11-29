namespace Tracker.Desktop;

// All work on the workspace connection is serialized. Import windows may use
// their own connection, and SQLite's existing revision tracking invalidates searches.
internal sealed class DesktopWorkspace(Library library)
{
    readonly SemaphoreSlim gate = new(1, 1);

    internal string Root { get; } = library.Root;
    internal string CachePath { get; } = library.CachePath;

    internal async Task<T> RunAsync<T>(Func<Library, T> action, CancellationToken cancellation = default)
    {
        await gate.WaitAsync(cancellation);
        try
        {
            return await Task.Run(() => action(library), cancellation);
        }
        finally
        {
            gate.Release();
        }
    }

    internal async Task CloseAsync()
    {
        await gate.WaitAsync();
        try
        {
            library.Dispose();
        }
        finally
        {
            gate.Release();
        }
    }
}
