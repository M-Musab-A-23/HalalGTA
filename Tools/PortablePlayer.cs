using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows.Forms;

internal static class PortablePlayer
{
    // Preserve Windows command-line quoting when forwarding player options.
    private static string Quote(string value)
    {
        string escaped = Regex.Replace(value, @"(\\*)""", "$1$1\\\"");
        return "\"" + Regex.Replace(escaped, @"(\\+)$", "$1$1") + "\"";
    }

    [STAThread]
    private static int Main(string[] args)
    {
        string folder = Path.Combine(Path.GetTempPath(), "MargallaDrive-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(folder);
            using (Stream payload = Assembly.GetExecutingAssembly().GetManifestResourceStream("WindowsPlayer.zip"))
            using (ZipArchive archive = new ZipArchive(payload, ZipArchiveMode.Read))
                archive.ExtractToDirectory(folder);

            ProcessStartInfo info = new ProcessStartInfo(Path.Combine(folder, "MargallaDrive.exe"));
            info.WorkingDirectory = folder;
            info.UseShellExecute = false;
            info.Arguments = string.Join(" ", args.Select(Quote));
            using (Process game = Process.Start(info))
            {
                game.WaitForExit();
                return game.ExitCode;
            }
        }
        catch (Exception error)
        {
            MessageBox.Show(error.Message, "Margalla Drive could not start", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
        finally
        {
            try { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
