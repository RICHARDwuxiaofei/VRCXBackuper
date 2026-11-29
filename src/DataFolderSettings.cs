using System;
using System.IO;

internal sealed class DataFolderSettings
{
    private readonly string settingsPath;

    public DataFolderSettings(string roaming, string local)
    {
        DefaultPath = Path.Combine(roaming, "VRCX");
        settingsPath = Path.Combine(local, "VRCXBackuper", "data-folder.txt");
    }

    public string DefaultPath { get; private set; }

    public BackupService Load()
    {
        if (File.Exists(settingsPath))
        {
            try { return CreateService(File.ReadAllText(settingsPath).Trim()); }
            catch (ArgumentException) { }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return CreateService(DefaultPath);
    }

    public BackupService Select(string folder)
    {
        string fullPath = Path.GetFullPath(folder);
        string selected = fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (string.Equals(selected, Path.GetPathRoot(fullPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("请选择数据文件夹，不要选择整个磁盘。");
        string child = Path.Combine(selected, "VRCX");
        if (!File.Exists(Path.Combine(selected, BackupService.DatabaseFile)) &&
            (Directory.Exists(child) || string.Equals(Path.GetFileName(selected), "Roaming", StringComparison.OrdinalIgnoreCase)))
            selected = child;

        var service = CreateService(selected);
        service.CheckRestoreTarget();
        Save(service.DataPath);
        return service;
    }

    public BackupService Reset()
    {
        var service = CreateService(DefaultPath);
        Save(service.DataPath);
        return service;
    }

    private BackupService CreateService(string path)
    {
        return new BackupService(path, DefaultPath);
    }

    private void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(settingsPath));
        string temporary = settingsPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, path);
            if (File.Exists(settingsPath))
                File.Replace(temporary, settingsPath, null);
            else
                File.Move(temporary, settingsPath);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }
}
