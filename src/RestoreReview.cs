using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

internal struct VrcxDataTimes
{
    private static readonly TimeSpan ZipTimeResolution = TimeSpan.FromSeconds(2);
    private static readonly Regex VrcxName = new Regex(@"(?<![a-z0-9])VRCX(?![a-z0-9])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public readonly bool HasData;
    public readonly DateTime? Database;
    public readonly DateTime? Settings;

    private VrcxDataTimes(bool hasData, DateTime? database, DateTime? settings)
    {
        HasData = hasData;
        Database = database;
        Settings = settings;
    }

    public static VrcxDataTimes Read(string root)
    {
        if (!Directory.Exists(root))
            return default(VrcxDataTimes);

        DateTime? database = ReadTime(Path.Combine(root, "VRCX.sqlite3"));
        // A WAL header alone contains no database changes.
        DateTime? wal = ReadTime(Path.Combine(root, "VRCX.sqlite3-wal"), VrcxDatabase.WalHeaderSize + 1);
        if (wal.HasValue && (!database.HasValue || wal.Value > database.Value))
            database = wal;
        DateTime? settings = ReadTime(Path.Combine(root, "VRCX.json"));
        return new VrcxDataTimes(Directory.EnumerateFileSystemEntries(root).Any(), database, settings);
    }

    public static string Confirmation(string archivePath, VrcxDataTimes backup, VrcxDataTimes current)
    {
        var reasons = new List<string>();
        if (current.HasData)
        {
            if (!current.Database.HasValue || !backup.Database.HasValue ||
                (current.Settings.HasValue && !backup.Settings.HasValue))
            {
                reasons.Add("有数据或设置缺少可比较的时间，无法确认这份备份更新。");
            }
            else
            {
                int databaseOrder = Compare(backup.Database, current.Database);
                int settingsOrder = Compare(backup.Settings, current.Settings);
                if (databaseOrder < 0)
                    reasons.Add("当前电脑的数据库比压缩包里的更新。");
                if (settingsOrder < 0)
                    reasons.Add("当前电脑的设置比压缩包里的更新。");
                if (databaseOrder == 0 && settingsOrder == 0)
                    reasons.Add("压缩包里的数据时间与当前数据相同或很接近，未发现明确更新。");
            }
        }

        if (!VrcxName.IsMatch(Path.GetFileNameWithoutExtension(archivePath)))
            reasons.Add("压缩包文件名里找不到完整的 VRCX 字样，请核对文件名。");
        if (reasons.Count == 0)
            return null;

        return string.Join(Environment.NewLine, reasons) + Environment.NewLine + Environment.NewLine +
            "压缩包  " + Path.GetFileName(archivePath) + Environment.NewLine +
            "备份数据库  " + Format(backup.Database) + Environment.NewLine +
            "当前数据库  " + Format(current.Database) + Environment.NewLine +
            "备份设置  " + Format(backup.Settings) + Environment.NewLine +
            "当前设置  " + Format(current.Settings) + Environment.NewLine + Environment.NewLine +
            "要使用这份压缩包还原吗？";
    }

    private static int Compare(DateTime? backup, DateTime? current)
    {
        if (!backup.HasValue || !current.HasValue)
            return 0;
        TimeSpan difference = backup.Value - current.Value;
        return difference.Duration() < ZipTimeResolution ? 0 : difference.CompareTo(TimeSpan.Zero);
    }

    private static DateTime? ReadTime(string path, int minimumLength = 1)
    {
        var file = new FileInfo(path);
        if (!file.Exists || (file.Attributes & FileAttributes.ReparsePoint) != 0 || file.Length < minimumLength)
            return null;
        DateTime modified = file.LastWriteTimeUtc;
        return modified.Year > 1980 ? (DateTime?)modified : null;
    }

    private static string Format(DateTime? value)
    {
        return value.HasValue ? value.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
            : "缺失或未知";
    }
}
