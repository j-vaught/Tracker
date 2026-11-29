using SQLitePCL;
using static SQLitePCL.raw;

namespace Tracker;

public sealed class Sqlite : IDisposable
{
    readonly sqlite3 db;

    static Sqlite()
    {
        Batteries_V2.Init();
    }

    public Sqlite(string path)
    {
        path = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        int result = sqlite3_open_v2(path, out db,
            SQLITE_OPEN_READWRITE | SQLITE_OPEN_CREATE | SQLITE_OPEN_FULLMUTEX, (string)null!);
        try
        {
            if (result != SQLITE_OK)
                throw DatabaseError();
            Initialize();
        }
        catch
        {
            db.Dispose();
            throw;
        }
    }

    void Initialize()
    {
        Execute("PRAGMA busy_timeout=5000");
        Execute("PRAGMA journal_mode=WAL");
        Execute("PRAGMA synchronous=NORMAL");
        Execute("CREATE TABLE IF NOT EXISTS files(path TEXT PRIMARY KEY, stamp TEXT NOT NULL)");
        Execute("CREATE TABLE IF NOT EXISTS records(key INTEGER PRIMARY KEY,path TEXT NOT NULL,payload TEXT NOT NULL,category TEXT NOT NULL)");
        Execute("CREATE INDEX IF NOT EXISTS records_path ON records(path)");
        Execute("CREATE INDEX IF NOT EXISTS records_category_key ON records(category,key)");
        Execute("CREATE TABLE IF NOT EXISTS index_revision(id INTEGER PRIMARY KEY CHECK(id=1), value INTEGER NOT NULL)");
        Execute("INSERT OR IGNORE INTO index_revision VALUES(1,0)");
        foreach(string operation in new[]{"INSERT","UPDATE","DELETE"})Execute($"CREATE TRIGGER IF NOT EXISTS records_revision_{operation.ToLowerInvariant()} AFTER {operation} ON records BEGIN UPDATE index_revision SET value=value+1 WHERE id=1; END");
        Execute("CREATE TABLE IF NOT EXISTS grams(term TEXT NOT NULL,key INTEGER NOT NULL,PRIMARY KEY(term,key)) WITHOUT ROWID");
        Execute("CREATE INDEX IF NOT EXISTS grams_key ON grams(key)");
        Execute("CREATE TABLE IF NOT EXISTS issues(path TEXT NOT NULL,message TEXT NOT NULL)");
        // Version 3 caches store library-relative paths, so moving the library does not invalidate them.
        if(Query("PRAGMA user_version")[0][0]!="3")
        {
            Execute("BEGIN IMMEDIATE");
            try
            {
                if(Query("PRAGMA user_version")[0][0]!="3")
                {
                    Execute("DELETE FROM grams");Execute("DELETE FROM records");Execute("DELETE FROM files");Execute("DELETE FROM issues");Execute("PRAGMA user_version=3");
                }
                Execute("COMMIT");
            }
            catch{Execute("ROLLBACK");throw;}
        }
    }

    IOException DatabaseError() => new(sqlite3_errmsg(db).utf8_to_string() ?? "SQLite error");

    void Check(int result, int expected)
    {
        if (result != expected)
            throw DatabaseError();
    }

    sqlite3_stmt Prepare(string sql)
    {
        int result = sqlite3_prepare_v2(db, sql, out var statement);
        if (result == SQLITE_OK)
            return statement;

        var error = DatabaseError();
        statement.Dispose();
        throw error;
    }

    void Bind(sqlite3_stmt statement, string[] values)
    {
        for (int i = 0; i < values.Length; i++)
            Check(sqlite3_bind_text(statement, i + 1, values[i]), SQLITE_OK);
    }

    public List<string[]> Query(string sql, params string[] values) => Read(sql, values).ToList();

    public IEnumerable<string[]> Read(string sql, params string[] values)
    {
        using var statement = Prepare(sql);
        Bind(statement, values);
        int result;
        while ((result = sqlite3_step(statement)) == SQLITE_ROW)
        {
            var row = new string[sqlite3_column_count(statement)];
            for (int i = 0; i < row.Length; i++)
                row[i] = sqlite3_column_text(statement, i).utf8_to_string() ?? "";
            yield return row;
        }
        Check(result, SQLITE_DONE);
    }

    public void Execute(string sql, params string[] values)
    {
        foreach (var _ in Read(sql, values)) { }
    }

    public void ExecuteMany(string sql, IEnumerable<string[]> rows)
    {
        using var statement = Prepare(sql);
        foreach (var row in rows)
        {
            Bind(statement, row);
            Check(sqlite3_step(statement), SQLITE_DONE);
            Check(sqlite3_reset(statement), SQLITE_OK);
        }
    }

    public void Dispose() => db.Dispose();
}
