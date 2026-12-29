using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows.Forms;
using System.Reflection;

[assembly: AssemblyTitle("Audion Print Tools")]
[assembly: AssemblyProduct("Audion Print Tools")]
[assembly: AssemblyCompany("Audion")]
[assembly: AssemblyDescription("Audion Print Tools launcher")]

internal static class Start
{
    [STAThread]
    private static int Main(string[] args)
    {
        string root = AppDomain.CurrentDomain.BaseDirectory;
        string app = Path.Combine(root, "App", "AudionPrintTools.exe");
        bool present = File.Exists(app) && File.Exists(Path.ChangeExtension(app, ".dll"))
            && File.Exists(Path.ChangeExtension(app, ".runtimeconfig.json"));
        if (args.Length == 1 && args[0] == "--self-test") return present ? 0 : 2;
        try
        {
            if (!present) throw new FileNotFoundException("Не найдена полная сборка в папке App. Распакуй программу целиком или запусти build.cmd.");
            var command = new ProcessStartInfo(app, String.Join(" ", Array.ConvertAll(args, Quote))) {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = root
            };
            using (Process child = Process.Start(command))
            {
                if (child == null) throw new InvalidOperationException("Не удалось открыть приложение.");
            }
            return 0;
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Audion Print Tools", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }

    // Windows argument quoting: double trailing backslashes and escape embedded quotes.
    private static string Quote(string s)
    {
        var b = new StringBuilder("\"");
        int slashes = 0;
        foreach (char c in s)
        {
            if (c == '\\') { slashes++; continue; }
            b.Append('\\', c == '"' ? 2 * slashes + 1 : slashes);
            b.Append(c);
            slashes = 0;
        }
        return b.Append('\\', 2 * slashes).Append('"').ToString();
    }
}
