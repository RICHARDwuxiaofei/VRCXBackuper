using System;
using System.Threading;
using System.Windows.Forms;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        bool firstInstance;
        using (var instance = new Mutex(true, @"Local\VRCXBackuper", out firstInstance))
        {
            if (!firstInstance)
            {
                MessageBox.Show("启动器已经打开。请把压缩包拖入现有窗口。", "VRCX 备份助手",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrEmpty(roaming) || string.IsNullOrEmpty(local))
            {
                MessageBox.Show("找不到当前账户的 AppData 目录。", "VRCX 备份助手",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            Application.Run(new MainForm(new DataFolderSettings(roaming, local)));
            instance.ReleaseMutex();
        }
    }

}
