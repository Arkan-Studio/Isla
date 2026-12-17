using System;
using System.IO;

namespace Isla;

internal static class Log
{
    private const long MaxBytes = 512 * 1024;
    private static readonly object Gate = new();
    private static string _last = "";

    private static string Folder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Isla");

    public static void Error(string where, Exception ex)
    {
        try
        {
            lock (Gate)
            {
                string signature = where + "|" + ex.GetType().FullName + "|" + ex.Message;
                if (signature == _last) return;
                _last = signature;

                Directory.CreateDirectory(Folder);
                string file = Path.Combine(Folder, "isla.log");
                if (File.Exists(file) && new FileInfo(file).Length > MaxBytes)
                    File.Move(file, Path.Combine(Folder, "isla.anterior.log"), overwrite: true);
                File.AppendAllText(file, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {where}{Environment.NewLine}{ex}{Environment.NewLine}{Environment.NewLine}");
            }
        }
        catch { }
    }
}
