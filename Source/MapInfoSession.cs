using System.Diagnostics;
using System.Text;

namespace Audion.Print;

internal sealed record MapReport(int Pid, int Window, string Parameters, bool Returned);
internal static class MapInfoSession
{
    // No submission without both an explicit action at launch and a successful
    // durable reservation by the parent after the report has been checked.
    public static async Task<MapReport> Run(string folder, int form, Func<Task>? reserve, string? renderQueue = null,string? workspace=null,StripSettings? strip=null,CancellationToken stop=default)
    {
        using var script = typeof(MapInfoSession).Assembly.GetManifestResourceStream("MapInfoA1.ps1")!;
        using var reader = new StreamReader(script);
        var start = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            @"SysWOW64\WindowsPowerShell\v1.0\powershell.exe"))
        {
            WorkingDirectory = folder,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var arg in new[]{"-NoLogo","-NoProfile","-NonInteractive","-STA","-EncodedCommand",
            Convert.ToBase64String(Encoding.Unicode.GetBytes(reader.ReadToEnd()))}) start.ArgumentList.Add(arg);
        if (renderQueue != null && (reserve != null || renderQueue is not ("HP 7100 R" or "HP 7100 L"))) throw new InvalidOperationException();
        if(strip!=null)
        {
            start.Environment["AUDION_STRIP"]=System.Text.Json.JsonSerializer.Serialize(strip);
            if(renderQueue!=null || strip.Queue is not ("HP 7100 L" or "HP 7100 R"))throw new IOException("Неверный режим полосы.");
        }
        else start.Environment.Remove("AUDION_STRIP");
        var title=Path.GetFileName(workspace);
        if(string.IsNullOrWhiteSpace(title) || title.IndexOfAny(Path.GetInvalidFileNameChars())>=0 || !title.EndsWith(".wor",StringComparison.OrdinalIgnoreCase))
            throw new IOException("Не удалось определить имя исходного WOR.");
        start.Environment["AUDION_A1_TITLE"]=title;
        start.Environment["AUDION_A1_TARGET"] = strip?.Queue ?? renderQueue ?? "HP 7100 L";
        start.Environment["AUDION_A1_RENDER"] = renderQueue == null ? "0" : "1";
        start.Environment["AUDION_A1_FORM"] = form.ToString();
        start.Environment["AUDION_A1_ACTION"] = reserve == null ? "inspect" : "confirmed";
        using var timeout = new CancellationTokenSource();
        using var cancel=stop.Register(timeout.Cancel);
        timeout.CancelAfter(TimeSpan.FromMinutes(strip==null?2:strip.Interactive?30:5));
        stop.ThrowIfCancellationRequested();
        using var worker = Process.Start(start) ?? throw new IOException("Не запустился MapInfo x86.");
        Task<string> errors = worker.StandardError.ReadToEndAsync();
        Process? engine = null;
        int window = 0;
        string parameters = "";
        bool sent = false, authorized = false;
        try
        {
            while (await worker.StandardOutput.ReadLineAsync(timeout.Token) is string line)
            {
                var fields = line.Split(' ', 3);
                if (fields[0] == "OWN" && engine == null)
                {
                    var p = Process.GetProcessById(int.Parse(fields[1]));
                    if (!p.ProcessName.Equals("Mapinfow", StringComparison.OrdinalIgnoreCase) ||
                        p.StartTime.ToFileTimeUtc() != long.Parse(fields[2])) throw new IOException("Чужой процесс MapInfo.");
                    engine = p;
                }
                else if (fields[0] == "READY" && engine != null && window == 0)
                {
                    window = int.Parse(fields[1]); parameters = fields[2];
                    if (window <= 0 || engine.HasExited) throw new IOException("Окно отчёта недоступно.");
                    timeout.Token.ThrowIfCancellationRequested();
                    if (reserve != null)
                    {
                        await reserve();
                        timeout.Token.ThrowIfCancellationRequested();
                        // Stop between strips. Never kill MapInfo in the middle of PrintWin.
                        cancel.Dispose();
                        timeout.Token.ThrowIfCancellationRequested();
                        authorized = true;
                    }
                    await worker.StandardInput.WriteLineAsync(authorized ? $"SEND {window}" : "CLOSE");
                    worker.StandardInput.Close();
                }
                else if (line == "RETURNED" && authorized) sent = true;
            }
            await worker.WaitForExitAsync(timeout.Token);
            var error = await errors;
            if (worker.ExitCode != 0 || engine == null || window == 0 || sent != authorized)
                throw new IOException("MapInfo x86. " + (string.IsNullOrWhiteSpace(error) ? "Нет подтверждения отчёта." : error.Trim()[..Math.Min(error.Trim().Length, 750)]));
            return new(engine.Id, window, parameters, sent);
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested) { throw new TimeoutException("Истекло время ожидания MapInfo."); }
        finally
        {
            try { worker.StandardInput.Close(); } catch (IOException) { }
            if (!worker.HasExited && !worker.WaitForExit(6000) && !authorized) worker.Kill();
            if (engine != null)
            {
                if (!engine.HasExited && !engine.WaitForExit(6500) && !authorized) engine.Kill();
                engine.Dispose();
            }
        }
    }
}