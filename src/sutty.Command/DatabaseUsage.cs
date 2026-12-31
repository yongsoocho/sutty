using System.Runtime.InteropServices;

namespace sutty.Command;

public sealed record DatabaseUsage(long Total, long Hosts, long History, long Commands, long Launcher, long Chats, long Free)
{
    public long Other => Total - Hosts - History - Commands - Launcher - Chats - Free;

    // Windows SQLite provides dbstat, which the bundled e_sqlite3 build omits.
    // Keep this read-only connection independent of the application's SQLite provider.
    public static DatabaseUsage Read()
    {
        var path = Db.DbPath;
        if (!File.Exists(path)) return new(0, 0, 0, 0, 0, 0, 0);

        const string sql = """
            WITH allocation AS (
                SELECT s.tbl_name AS feature, sum(d.pgsize) AS bytes
                FROM dbstat('main') AS d
                JOIN sqlite_schema AS s ON s.name = d.name AND s.type IN ('table', 'index')
                GROUP BY s.tbl_name
            )
            SELECT page_count * page_size,
                coalesce(sum(bytes) FILTER (WHERE feature IN ('host_profiles','personal_host_routes','host_pins','command_launcher_favorites')), 0),
                coalesce(sum(bytes) FILTER (WHERE feature = 'connection_log'), 0),
                coalesce(sum(bytes) FILTER (WHERE feature IN ('commands','linux_command_preferences')), 0),
                coalesce(sum(bytes) FILTER (WHERE feature = 'command_launcher_history'), 0),
                coalesce(sum(bytes) FILTER (WHERE feature IN ('ai_chats','ai_turns','ai_images')), 0),
                freelist_count * page_size
            FROM pragma_page_count, pragma_page_size, pragma_freelist_count
            LEFT JOIN allocation ON 1
            """;
        const int readOnly = 1, row = 100;
        var status = sqlite3_open_v2(path, out var db, readOnly, 0);
        nint statement = 0;
        try
        {
            if (status != 0 || sqlite3_prepare_v2(db, sql, -1, out statement, 0) != 0 ||
                sqlite3_step(statement) != row)
                throw new InvalidOperationException("SQLite page statistics unavailable.");

            long Bytes(int column) => sqlite3_column_int64(statement, column);
            return new(Bytes(0), Bytes(1), Bytes(2), Bytes(3), Bytes(4), Bytes(5), Bytes(6));
        }
        finally
        {
            if (statement != 0) sqlite3_finalize(statement);
            if (db != 0) sqlite3_close(db);
        }
    }

    private const string Library = "winsqlite3.dll";
    [DllImport(Library, ExactSpelling = true)]
    private static extern int sqlite3_open_v2([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out nint db, int flags, nint vfs);
    [DllImport(Library, ExactSpelling = true)]
    private static extern int sqlite3_prepare_v2(nint db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, int length, out nint statement, nint tail);
    [DllImport(Library, ExactSpelling = true)]
    private static extern int sqlite3_step(nint statement);
    [DllImport(Library, ExactSpelling = true)]
    private static extern long sqlite3_column_int64(nint statement, int column);
    [DllImport(Library, ExactSpelling = true)]
    private static extern int sqlite3_finalize(nint statement);
    [DllImport(Library, ExactSpelling = true)]
    private static extern int sqlite3_close(nint db);
}
