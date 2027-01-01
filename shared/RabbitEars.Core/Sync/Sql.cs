using Microsoft.Data.Sqlite;

namespace RabbitEars.Core.Sync;

/// <summary>
/// SQL on the replica's and the queue's connections. Arguments bind in order as ?1, ?2 …; an id
/// binds as its 16 bytes, as the server stores it, and a bool as 0 or 1.
/// </summary>
internal static class Sql
{
    static Sql() => SQLitePCL.Batteries_V2.Init();

    /// <summary>A connection of the library's own, as every one here is; a missing file fails unless create.</summary>
    internal static SqliteConnection Connect(string path, bool readOnly = false, bool create = false)
    {
        var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = readOnly ? SqliteOpenMode.ReadOnly : create ? SqliteOpenMode.ReadWriteCreate : SqliteOpenMode.ReadWrite,
            Pooling = false,
            // The projection leaves out rows that the rows it carries point at.
            ForeignKeys = false,
            DefaultTimeout = 2,
        }.ToString());
        try
        {
            db.Open();
            // Every connection to the queue, the kept values' among them, waits out another's write.
            db.Execute("PRAGMA busy_timeout = 2000");
        }
        catch
        {
            db.Dispose();
            throw;
        }
        return db;
    }

    public static int Execute(this SqliteConnection db, string sql, params object?[] args)
    {
        using var command = db.Command(sql, args);
        return command.ExecuteNonQuery();
    }

    public static long? Long(this SqliteConnection db, string sql, params object?[] args) =>
        db.Scalar(sql, args) is long value ? value : null;

    public static string? Text(this SqliteConnection db, string sql, params object?[] args) =>
        db.Scalar(sql, args) as string;

    public static List<T> Rows<T>(this SqliteConnection db, string sql, Func<SqliteDataReader, T> read, params object?[] args)
    {
        using var command = db.Command(sql, args);
        using var reader = command.ExecuteReader();
        var rows = new List<T>();
        while (reader.Read()) rows.Add(read(reader));
        return rows;
    }

    public static SqliteCommand Command(this SqliteConnection db, string sql, params object?[] args)
    {
        var command = db.CreateCommand();
        command.CommandText = sql;
        Bind(command, args);
        return command;
    }

    /// <summary>Replaces the command's arguments, as for the next row of a prepared statement.</summary>
    public static void Bind(SqliteCommand command, IReadOnlyList<object?> args)
    {
        command.Parameters.Clear();
        for (var i = 0; i < args.Count; i++) command.Parameters.AddWithValue($"?{i + 1}", Value(args[i]));
    }

    /// <summary>`?1, ?2 … ?count` from first, for an IN list.</summary>
    public static string Marks(int count, int first = 1) => string.Join(", ", Enumerable.Range(first, count).Select(i => $"?{i}"));

    /// <summary>An id as the replica stores it: its 16 bytes in the UUID's own order.</summary>
    public static byte[] Bytes(Guid id) => id.ToByteArray(bigEndian: true);

    public static Guid Id(byte[] bytes) => new(bytes, bigEndian: true);

    /// <summary>An id only as the spec writes one: lowercase, a UUID of version 7 and variant 10xx; null otherwise.</summary>
    public static Guid? ParseId(string text) =>
        text.Length == 36 && text[14] == '7' && text[19] is '8' or '9' or 'a' or 'b' && text == text.ToLowerInvariant()
            && Guid.TryParseExact(text, "D", out var id) ? id : null;

    /// <summary>A value as SQLite reads it back: an id's 16 bytes as the id.</summary>
    internal static object? Read(object? value) => value switch
    {
        DBNull => null,
        byte[] { Length: 16 } bytes => Id(bytes),
        _ => value,
    };

    private static object? Scalar(this SqliteConnection db, string sql, object?[] args)
    {
        using var command = db.Command(sql, args);
        return command.ExecuteScalar();
    }

    private static object Value(object? value) => value switch
    {
        null => DBNull.Value,
        Guid id => Bytes(id),
        bool flag => flag ? 1L : 0L,
        _ => value,
    };
}
