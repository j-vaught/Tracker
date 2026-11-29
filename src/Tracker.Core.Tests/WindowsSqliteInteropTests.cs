using System.Runtime.InteropServices;

namespace Tracker;

// Checks that the cache remains readable by Windows' in-box SQLite engine used by V3.
internal static class WindowsSqliteInteropTests
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    delegate int RowCallback(IntPtr context, int columnCount, IntPtr values, IntPtr names);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    static extern int sqlite3_open_v2(IntPtr filename, out IntPtr database, int flags, IntPtr vfs);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    static extern int sqlite3_exec(IntPtr database, IntPtr sql, RowCallback? callback, IntPtr context, out IntPtr error);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    static extern int sqlite3_close(IntPtr database);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    static extern void sqlite3_free(IntPtr value);

    internal static void Verify(string cachePath, int expectedRecords, int expectedDocuments, Action<bool, string> check)
    {
        if (!OperatingSystem.IsWindows()) return;
        IntPtr filename = Marshal.StringToCoTaskMemUTF8(Path.GetFullPath(cachePath));
        IntPtr database = IntPtr.Zero;
        try
        {
            int openResult = sqlite3_open_v2(filename, out database, 0x00000001, IntPtr.Zero);
            check(openResult == 0 && database != IntPtr.Zero,
                "Windows in-box SQLite opens the generated cache using its UTF-8 path");
            if (openResult != 0 || database == IntPtr.Zero) return;

            string version = Scalar(database, "PRAGMA user_version;");
            string count = Scalar(database, "SELECT count(*) FROM records;");
            string documents = Scalar(database, "SELECT count(*) FROM records WHERE category='documents';");
            check(version == "3" && count == expectedRecords.ToString(System.Globalization.CultureInfo.InvariantCulture) && documents == expectedDocuments.ToString(System.Globalization.CultureInfo.InvariantCulture),
                $"Windows in-box SQLite reads the V3 schema and expected record counts (version {version}, {count} total, {documents} documents)");
        }
        finally
        {
            if (database != IntPtr.Zero)
                check(sqlite3_close(database) == 0, "Windows in-box SQLite closes the generated cache cleanly");
            Marshal.FreeCoTaskMem(filename);
        }
    }

    static string Scalar(IntPtr database, string sql)
    {
        var rows = new List<string>();
        RowCallback callback = (_, count, values, _) =>
        {
            if (count > 0)
            {
                IntPtr value = Marshal.ReadIntPtr(values);
                rows.Add(value == IntPtr.Zero ? "" : Marshal.PtrToStringUTF8(value) ?? "");
            }
            return 0;
        };
        IntPtr statement = Marshal.StringToCoTaskMemUTF8(sql);
        try
        {
            int result = sqlite3_exec(database, statement, callback, IntPtr.Zero, out IntPtr error);
            if (result != 0)
            {
                string message = error == IntPtr.Zero ? $"SQLite error {result}" : Marshal.PtrToStringUTF8(error) ?? $"SQLite error {result}";
                if (error != IntPtr.Zero) sqlite3_free(error);
                throw new InvalidOperationException(message);
            }
        }
        finally
        {
            GC.KeepAlive(callback);
            Marshal.FreeCoTaskMem(statement);
        }
        return rows.Single();
    }
}
