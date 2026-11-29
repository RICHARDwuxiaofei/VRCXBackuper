using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;

internal sealed class BackupService
{
    private const string DataFolder = "VRCX";
    public const string DatabaseFile = "VRCX.sqlite3";
    private static readonly byte[] SqliteHeader = Encoding.ASCII.GetBytes("SQLite format 3\0");
    private static readonly char[] InvalidNameCharacters = Path.GetInvalidFileNameChars();
    private static readonly HashSet<string> DeviceNames = new HashSet<string>(
        new[] { "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$" }.Concat(
            "123456789¹²³".SelectMany(digit => new[] { "COM" + digit, "LPT" + digit })),
        StringComparer.OrdinalIgnoreCase);

    private readonly string dataParent;
    private readonly bool isDefaultDirectory;

    public BackupService(string dataPath, string defaultPath)
    {
        string fullPath = Path.GetFullPath(dataPath);
        DataPath = fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        dataParent = Path.GetDirectoryName(DataPath);
        if (string.IsNullOrEmpty(dataParent) || !Path.IsPathRooted(DataPath) ||
            string.Equals(DataPath, Path.GetPathRoot(fullPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("请选择 VRCX 数据文件夹，或包含它的 Roaming 文件夹。");
        isDefaultDirectory = string.Equals(DataPath, Path.GetFullPath(defaultPath), StringComparison.OrdinalIgnoreCase);
    }

    public string DataPath { get; private set; }
    public string DefaultBackupFolder { get { return dataParent; } }

    public void CheckRestoreTarget()
    {
        RequireDirectory(dataParent, false);
        if (File.Exists(DataPath))
            throw new IOException("VRCX 数据位置指向一个文件，请重新选择目录。");
        if (!Directory.Exists(DataPath))
            return;
        RequireDirectory(DataPath);
        if (!isDefaultDirectory && !File.Exists(Path.Combine(DataPath, DatabaseFile)) &&
            Directory.EnumerateFileSystemEntries(DataPath).Any())
            throw new InvalidOperationException("此目录内有其他文件，且未找到 VRCX.sqlite3。请选择 VRCX 数据目录或空目录。");
    }

    public static bool IsVrcxRunning()
    {
        Process[] processes = Process.GetProcessesByName("VRCX");
        foreach (Process process in processes)
            process.Dispose();
        return processes.Length != 0;
    }

    public static void EnsureVrcxClosed()
    {
        if (IsVrcxRunning())
            throw new InvalidOperationException("VRCX 正在运行。请从系统托盘完全退出 VRCX，然后重试。");
    }

    public string Backup(string folder, Action<string> report)
    {
        var guard = new VrcxGuard();
        folder = Path.GetFullPath(folder);
        RequireOutsideData(folder);
        RequireDirectory(DataPath);
        ValidateDatabase(DataPath);
        RequireDirectory(folder, false);

        string output = Path.Combine(folder, "VRCX-" + Timestamp() + ".zip");
        string temporary = Path.Combine(folder, ".vrcx-backup-" + Guid.NewGuid().ToString("N") + ".part");

        try
        {
            report("正在压缩 VRCX 数据…");
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                using (var archive = new ZipArchive(file, ZipArchiveMode.Create, true, Encoding.UTF8))
                {
                    var buffer = new byte[1024 * 1024];
                    AddFolder(archive, DataPath, DataFolder, buffer, guard);
                }
                file.Flush(true);
            }
            EnsureVrcxClosed();
            File.Move(temporary, output);
            return output;
        }
        finally
        {
            TryClean(() => File.Delete(temporary));
        }
    }

    public string Restore(string input, Action<string> report, Func<string, bool> confirm)
    {
        var guard = new VrcxGuard();
        CheckRestoreTarget();
        input = input.Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(input))
            throw new ArgumentException("请拖入备份包，或先选择 ZIP / RAR 文件。");
        input = Path.GetFullPath(File.Exists(input) ? input : Environment.ExpandEnvironmentVariables(input));
        RequireOutsideData(input);
        string extension = Path.GetExtension(input);
        if (!extension.Equals(".zip", StringComparison.OrdinalIgnoreCase) &&
            !extension.Equals(".rar", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("请选择 ZIP 或 RAR 压缩包。");

        string tar = Path.Combine(Environment.SystemDirectory, "tar.exe");
        if (!File.Exists(tar))
            throw new FileNotFoundException("找不到 Windows 自带的 tar.exe，暂时无法解压备份。");

        string stage = Path.Combine(dataParent, ".vrcx-restore-" + Guid.NewGuid().ToString("N"));
        string extracted = Path.Combine(stage, "files");
        try
        {
            string restored;
            using (var archive = OpenArchive(input))
            {
                VerifyArchiveSignature(archive, extension);
                report("正在检查压缩包…");
                string[] paths = ListLines(RunTar(tar, "-tf " + Quote(input), guard));
                string[] types = ListLines(RunTar(tar, "-tvf " + Quote(input), guard));
                bool wrapped = ValidateArchive(paths, types);

                report("正在解压到临时目录…");
                Directory.CreateDirectory(extracted);
                RunTar(tar, "-xf " + Quote(input) + " -C " + Quote(extracted) +
                    " --safe-writes --no-same-owner --no-same-permissions --no-acls --no-xattrs --no-fflags", guard);

                restored = wrapped ? Path.Combine(extracted, DataFolder) : extracted;
                VerifyExtractedTree(extracted, guard);
                ValidateDatabase(restored);
                VrcxDatabase.ValidateSchema(Path.Combine(restored, DatabaseFile), Path.Combine(stage, "database-check"));
            }
            report("正在比较备份和当前的数据时间…");
            ConfirmRestoreIfNeeded(input, restored, confirm);
            report("正在替换 VRCX 数据目录…");
            return InstallRestoredFolder(restored, guard, report);
        }
        finally
        {
            TryClean(() => DeleteRestoreStage(stage));
        }
    }

    private void ConfirmRestoreIfNeeded(string input, string restored, Func<string, bool> confirm)
    {
        var backup = VrcxDataTimes.Read(restored);
        var current = VrcxDataTimes.Read(DataPath);
        while (true)
        {
            string message = VrcxDataTimes.Confirmation(input, backup, current);
            if (message == null)
                return;
            if (!confirm(message))
                throw new OperationCanceledException();

            EnsureVrcxClosed();
            var latest = VrcxDataTimes.Read(DataPath);
            if (latest.Equals(current))
                return;
            current = latest;
        }
    }

    private static FileStream OpenArchive(string input)
    {
        try
        {
            return File.Open(input, FileMode.Open, FileAccess.Read, FileShare.Read);
        }
        catch (IOException error)
        {
            if (!IsSharingViolation(error))
                throw;
            throw new IOException("备份包正在被其他程序写入或独占。请等复制或同步完成，再重新还原。", error);
        }
    }

    private static void AddFolder(ZipArchive archive, string folder, string entryName, byte[] buffer,
        VrcxGuard guard)
    {
        guard.Check();
        RequireDirectory(folder);
        var folderEntry = archive.CreateEntry(entryName + "/");
        SetEntryTime(folderEntry, Directory.GetLastWriteTime(folder));

        foreach (string path in Directory.EnumerateFileSystemEntries(folder))
        {
            guard.Check();
            FileAttributes attributes = GetOrdinaryAttributes(path);
            string name = entryName + "/" + Path.GetFileName(path);
            if ((attributes & FileAttributes.Directory) != 0)
            {
                AddFolder(archive, path, name, buffer, guard);
                continue;
            }

            var entry = archive.CreateEntry(name, CompressionLevel.Fastest);
            SetEntryTime(entry, File.GetLastWriteTime(path));
            using (var source = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var target = entry.Open())
            {
                int bytes;
                while ((bytes = source.Read(buffer, 0, buffer.Length)) != 0)
                {
                    guard.Check();
                    target.Write(buffer, 0, bytes);
                }
            }
        }
    }

    private static void SetEntryTime(ZipArchiveEntry entry, DateTime time)
    {
        if (time.Year >= 1980 && time.Year <= 2107)
            entry.LastWriteTime = time;
    }

    private static string RunTar(string tar, string arguments, VrcxGuard guard)
    {
        EnsureVrcxClosed();
        var start = new ProcessStartInfo(tar, arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        using (Process child = Process.Start(start))
        {
            var output = child.StandardOutput.ReadToEndAsync();
            var errors = child.StandardError.ReadToEndAsync();
            try
            {
                while (!child.WaitForExit(500))
                    guard.Check();
                EnsureVrcxClosed();
            }
            catch
            {
                if (!child.HasExited)
                {
                    try { child.Kill(); }
                    catch (InvalidOperationException) { }
                    child.WaitForExit();
                }
                throw;
            }

            if (child.ExitCode != 0)
            {
                string detail = errors.GetAwaiter().GetResult().Trim();
                throw new InvalidDataException("无法读取或解压压缩包（Windows tar 错误 " + child.ExitCode +
                    "）。" + (detail.Length == 0 ? "" : Environment.NewLine + detail.Substring(0, Math.Min(400, detail.Length))));
            }
            return output.GetAwaiter().GetResult();
        }
    }

    private static string[] ListLines(string text)
    {
        return text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
    }

    private static bool ValidateArchive(string[] paths, string[] types)
    {
        if (paths.Length == 0 || paths.Length != types.Length)
            throw new InvalidDataException("压缩包为空或文件清单有误。");

        var unique = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        for (int index = 0; index < paths.Length; index++)
        {
            char type = types[index][0];
            if (type != '-' && type != 'd')
                throw new InvalidDataException("压缩包包含链接或特殊文件，无法还原。");

            string entry = paths[index];
            while (entry.StartsWith("./", StringComparison.Ordinal))
                entry = entry.Substring(2);
            if (type == 'd' && (entry.Length == 0 || entry == "."))
                continue;
            if (type == 'd' && entry.EndsWith("/", StringComparison.Ordinal))
                entry = entry.Substring(0, entry.Length - 1);

            string[] components = entry.Split('/');
            if (components.Any(component => !IsValidComponent(component)))
                throw new InvalidDataException("压缩包包含 Windows 无法安全解压的路径。");
            if (unique.ContainsKey(entry))
                throw new InvalidDataException("压缩包包含重名文件或文件夹。");

            unique.Add(entry, type == 'd');
        }

        foreach (string entry in unique.Keys)
        {
            for (int split = entry.LastIndexOf('/'); split > 0; split = entry.LastIndexOf('/', split - 1))
            {
                bool parentIsDirectory;
                if (unique.TryGetValue(entry.Substring(0, split), out parentIsDirectory) && !parentIsDirectory)
                    throw new InvalidDataException("压缩包中有同名文件与目录，请检查备份的目录结构。");
            }
        }

        bool isDirectory;
        bool wrapped = !unique.TryGetValue(DatabaseFile, out isDirectory) || isDirectory;
        string prefix = wrapped ? DataFolder + "/" : "";
        if (!unique.TryGetValue(prefix + DatabaseFile, out isDirectory) || isDirectory)
            throw new InvalidDataException("压缩包中没有找到 VRCX.sqlite3 数据库。");
        if (wrapped && unique.Keys.Any(entry => !entry.Equals(DataFolder, StringComparison.OrdinalIgnoreCase)
            && !entry.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("压缩包根目录包含 VRCX 数据之外的文件。");
        foreach (string name in new[] { "VRCX.json", DatabaseFile + "-wal", DatabaseFile + "-shm" })
        {
            string expectedFile = prefix + name;
            if ((unique.TryGetValue(expectedFile, out isDirectory) && isDirectory) ||
                unique.Keys.Any(entry => entry.StartsWith(expectedFile + "/", StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("压缩包中的 " + name + " 应当是文件，请检查备份的目录结构。");
        }
        return wrapped;
    }

    private static bool IsValidComponent(string component)
    {
        return component.Length > 0 && component.IndexOfAny(InvalidNameCharacters) < 0 &&
            !component.EndsWith(".", StringComparison.Ordinal) &&
            !component.EndsWith(" ", StringComparison.Ordinal) &&
            !DeviceNames.Contains(component.Split('.')[0].TrimEnd(' '));
    }

    private static void VerifyArchiveSignature(Stream stream, string extension)
    {
        byte[] bytes = new byte[8];
        int length = stream.Read(bytes, 0, bytes.Length);
        bool zip = length >= 4 && bytes[0] == 0x50 && bytes[1] == 0x4b &&
            ((bytes[2] == 3 && bytes[3] == 4) || (bytes[2] == 5 && bytes[3] == 6));
        bool rar = length >= 7 && bytes[0] == 'R' && bytes[1] == 'a' && bytes[2] == 'r' &&
            bytes[3] == '!' && bytes[4] == 0x1a && bytes[5] == 7 &&
            (bytes[6] == 0 || (length == 8 && bytes[6] == 1 && bytes[7] == 0));
        if (extension.Equals(".zip", StringComparison.OrdinalIgnoreCase) ? !zip : !rar)
            throw new InvalidDataException("压缩包格式与扩展名不匹配，或文件已损坏。");
    }

    private static void VerifyExtractedTree(string folder, VrcxGuard guard)
    {
        foreach (string path in Directory.EnumerateFileSystemEntries(folder))
        {
            guard.Check();
            if ((GetOrdinaryAttributes(path) & FileAttributes.Directory) != 0)
                VerifyExtractedTree(path, guard);
        }
    }

    private static void ValidateDatabase(string root)
    {
        string path = Path.Combine(root, DatabaseFile);
        if (!File.Exists(path))
            throw new FileNotFoundException("找不到 VRCX.sqlite3 数据库。", path);
        GetOrdinaryAttributes(path);
        using (var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var header = new byte[SqliteHeader.Length];
            if (file.Read(header, 0, header.Length) != header.Length || !header.SequenceEqual(SqliteHeader))
                throw new InvalidDataException("VRCX.sqlite3 的文件头无效，操作已停止。");
        }
    }

    private string InstallRestoredFolder(string restored, VrcxGuard guard, Action<string> report)
    {
        string previous = null;
        EnsureVrcxClosed();
        CheckRestoreTarget();
        if (Directory.Exists(DataPath))
        {
            RequireDirectory(DataPath);
            previous = Path.Combine(dataParent, Path.GetFileName(DataPath) + ".previous-" + Timestamp());
            if (!TryMoveFolder(DataPath, previous))
            {
                report("部分目录正被其他程序打开，正在逐项替换…");
                return ReplaceFolderContents(restored, previous, guard);
            }
        }
        try
        {
            EnsureVrcxClosed();
            Directory.Move(restored, DataPath);
        }
        catch (Exception installError)
        {
            if (previous != null)
            {
                try { Directory.Move(previous, DataPath); }
                catch (Exception rollbackError)
                {
                    throw new IOException("未能自动恢复旧目录。原数据保存在：" + Environment.NewLine + previous,
                        new AggregateException(installError, rollbackError));
                }
            }
            throw;
        }
        return previous;
    }

    private string ReplaceFolderContents(string restored, string previous, VrcxGuard guard)
    {
        var undo = new List<Action>();
        Directory.CreateDirectory(previous);
        try
        {
            ReplaceDirectoryContents(DataPath, restored, previous, undo, guard);
            EnsureVrcxClosed();
            return previous;
        }
        catch (Exception installError)
        {
            var errors = new List<Exception> { installError };
            for (int index = undo.Count - 1; index >= 0; index--)
            {
                try { undo[index](); }
                catch (Exception rollbackError) { errors.Add(rollbackError); }
            }

            if (errors.Count > 1)
                throw new IOException("还原中断，部分文件无法自动移回。请保留原目录和以下回退目录。" +
                    Environment.NewLine + previous, new AggregateException(errors));

            TryClean(() => Directory.Delete(previous));
            throw new IOException("还原已停止，原数据已保留。" + Environment.NewLine + installError.Message,
                installError);
        }
    }

    private static void ReplaceDirectoryContents(string current, string restored, string previous,
        List<Action> undo, VrcxGuard guard)
    {
        var replacedDirectories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string entry in Directory.GetFileSystemEntries(current))
        {
            guard.Check();
            string name = Path.GetFileName(entry);
            string oldDestination = Path.Combine(previous, name);
            FileAttributes attributes = File.GetAttributes(entry);
            var directoryFlags = FileAttributes.Directory | FileAttributes.ReparsePoint;
            if ((attributes & directoryFlags) != FileAttributes.Directory)
            {
                MoveAndRecord(entry, oldDestination, undo);
                continue;
            }
            if (TryMoveFolder(entry, oldDestination))
            {
                undo.Add(() => MoveRestoredEntry(oldDestination, entry));
                continue;
            }

            string replacement = restored == null ? null : Path.Combine(restored, name);
            if (replacement != null && Directory.Exists(replacement))
                replacedDirectories.Add(name);
            else
                replacement = null;
            ReplaceOpenDirectory(entry, replacement, oldDestination, attributes, undo, guard);
        }

        if (restored == null)
            return;
        foreach (string entry in Directory.GetFileSystemEntries(restored))
        {
            guard.Check();
            string name = Path.GetFileName(entry);
            if (!replacedDirectories.Contains(name))
                MoveAndRecord(entry, Path.Combine(current, name), undo);
        }
    }

    private static void ReplaceOpenDirectory(string current, string restored, string previous,
        FileAttributes attributes, List<Action> undo, VrcxGuard guard)
    {
        Directory.CreateDirectory(previous);
        undo.Add(() => Directory.Delete(previous));
        ReplaceDirectoryContents(current, restored, previous, undo, guard);
        if (restored != null)
            return;

        // An old-only directory can be removed once all its entries have been saved.
        // If Windows still holds the directory open, the recorded moves put its contents back.
        Directory.Delete(current);
        undo.Add(() =>
        {
            Directory.CreateDirectory(current);
            File.SetAttributes(current, attributes);
        });
    }

    private static void MoveAndRecord(string source, string target, List<Action> undo)
    {
        MoveRestoredEntry(source, target);
        undo.Add(() => MoveRestoredEntry(target, source));
    }

    private static bool TryMoveFolder(string source, string target)
    {
        try
        {
            Directory.Move(source, target);
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            // Windows reports access denied when a descendant handle prevents a directory move.
            return false;
        }
        catch (IOException error)
        {
            if (!IsSharingViolation(error) && error.HResult != unchecked((int)0x80070005))
                throw;
            return false;
        }
    }

    private static void MoveRestoredEntry(string source, string target)
    {
        bool directory = (File.GetAttributes(source) & FileAttributes.Directory) != 0;
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                if (directory)
                    Directory.Move(source, target);
                else
                    File.Move(source, target);
                return;
            }
            catch (IOException error)
            {
                if (!IsSharingViolation(error))
                    throw;
                if (attempt == 3)
                    throw new IOException("以下文件或子目录正被占用。请关闭相关程序或暂停同步后重试。" +
                        Environment.NewLine + Path.GetFileName(source), error);
                Thread.Sleep(150);
            }
        }
    }

    private static bool IsSharingViolation(IOException error)
    {
        return error.HResult == unchecked((int)0x80070020) || error.HResult == unchecked((int)0x80070021);
    }

    private void RequireOutsideData(string path)
    {
        string normalized = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (normalized.Equals(DataPath, StringComparison.OrdinalIgnoreCase) ||
            normalized.StartsWith(DataPath + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("请选择 VRCX 数据目录之外的备份位置。");
    }

    private static FileAttributes GetOrdinaryAttributes(string path)
    {
        FileAttributes attributes = File.GetAttributes(path);
        if ((attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException("数据中包含链接或目录联接，操作已停止。");
        return attributes;
    }

    private static void RequireDirectory(string path, bool rejectLinks = true)
    {
        if (!Directory.Exists(path))
            throw new DirectoryNotFoundException("找不到目录：" + Environment.NewLine + path);
        if (rejectLinks)
            GetOrdinaryAttributes(path);
    }

    private static string Timestamp()
    {
        return DateTime.Now.ToString("yyyy-MM-dd_HHmmss_fff", CultureInfo.InvariantCulture);
    }

    private static string Quote(string path)
    {
        return "\"" + path + "\"";
    }

    private static void TryClean(Action cleanup)
    {
        try { cleanup(); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static void DeleteRestoreStage(string path)
    {
        if (!Directory.Exists(path))
            return;
        ClearReadOnlyStageEntries(path);
        Directory.Delete(path, true);
    }

    private static void ClearReadOnlyStageEntries(string path)
    {
        FileAttributes attributes = File.GetAttributes(path);
        if ((attributes & FileAttributes.ReparsePoint) != 0)
            return;
        if ((attributes & FileAttributes.ReadOnly) != 0)
            File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
        if ((attributes & FileAttributes.Directory) != 0)
            foreach (string entry in Directory.EnumerateFileSystemEntries(path))
                ClearReadOnlyStageEntries(entry);
    }

    private sealed class VrcxGuard
    {
        private readonly Stopwatch timer = Stopwatch.StartNew();

        public VrcxGuard()
        {
            EnsureVrcxClosed();
        }

        public void Check()
        {
            if (timer.ElapsedMilliseconds < 500)
                return;
            EnsureVrcxClosed();
            timer.Restart();
        }
    }
}
