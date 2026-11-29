using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

internal static class VrcxDatabase
{
    private const int OpenReadOnlyUri = 0x41;
    private const int Row = 100;
    public const int WalHeaderSize = 32;
    private const string CheckSchema =
        "SELECT EXISTS (SELECT 1 FROM sqlite_master WHERE type='table' " +
        "AND name IN ('gamelog_location', 'gamelog_join_leave')) " +
        "AND EXISTS (SELECT 1 FROM sqlite_master WHERE type='table' " +
        "AND name IN ('favorite_avatar', 'favorite_world', 'memos', 'cache_world'))";

    public static void ValidateSchema(string path, string scratch)
    {
        var wal = new FileInfo(path + "-wal");
        if (!wal.Exists || wal.Length <= WalHeaderSize)
        {
            CheckReadOnlySchema(path, true);
            return;
        }

        // SQLite may rebuild its WAL index during a read. Keep that work away
        // from the files that will actually be installed.
        Directory.CreateDirectory(scratch);
        string copy = Path.Combine(scratch, Path.GetFileName(path));
        File.Copy(path, copy);
        File.Copy(wal.FullName, copy + "-wal");
        CheckReadOnlySchema(copy, false);
    }

    private static void CheckReadOnlySchema(string path, bool immutable)
    {
        string uri = new Uri(path).AbsoluteUri + "?mode=ro";
        if (immutable)
            uri += "&immutable=1";
        IntPtr database;
        int opened = sqlite3_open_v2(Utf8(uri), out database, OpenReadOnlyUri, IntPtr.Zero);
        try
        {
            if (opened != 0)
                throw InvalidDatabase();

            IntPtr statement;
            if (sqlite3_prepare_v2(database, Utf8(CheckSchema), -1, out statement, IntPtr.Zero) != 0)
                throw InvalidDatabase();
            try
            {
                if (sqlite3_step(statement) != Row)
                    throw InvalidDatabase();
                if (sqlite3_column_int(statement, 0) != 1)
                    throw new InvalidDataException("VRCX.sqlite3 缺少 VRCX 的数据表。这可能是选错的压缩包。");
            }
            finally
            {
                sqlite3_finalize(statement);
            }
        }
        finally
        {
            if (database != IntPtr.Zero)
                sqlite3_close(database);
        }
    }

    private static byte[] Utf8(string value)
    {
        return Encoding.UTF8.GetBytes(value + "\0");
    }

    private static InvalidDataException InvalidDatabase()
    {
        return new InvalidDataException("压缩包里的 VRCX.sqlite3 无法读取。请确认备份完整。");
    }

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_open_v2(byte[] name, out IntPtr database, int flags, IntPtr vfs);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_prepare_v2(IntPtr database, byte[] sql, int length,
        out IntPtr statement, IntPtr tail);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_step(IntPtr statement);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_column_int(IntPtr statement, int column);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_finalize(IntPtr statement);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_close(IntPtr database);
}
