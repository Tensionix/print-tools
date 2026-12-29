using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Audion.Print;

internal record A1Device(string Driver, string Version, string Port, Form A1, double[] Physical, double[] Printable, double[] Origin,
    HpMedia[] Rolls, int[] Jobs, string Status, string Settings = "");
internal record A1Report(string Id, DateTime At, string State, string Queue, ControlSource Source, A1Device Device, MapReport Session,
    string Signature, int? JobId = null, string? Message = null);

internal static class ControlA1
{
    public const string Queue = "HP 7100 L";
    public static string Root => Path.Combine(Program.Local, "A1");
    static string Folder(string id) => Path.Combine(Root, Guid.ParseExact(id, "N").ToString("N"));
    public static string Guard => Path.Combine(Root, "02-A1-L.once");
    public static bool Reserved => File.Exists(Guard);
    public static void Claim(string file, string id)
    {
        using var f = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
        f.Write(Encoding.UTF8.GetBytes(id)); f.Flush(true);
    }
    public static string Signature(ControlSource src, A1Device dev)
    {
        var list = dev.Rolls.OrderBy(x => x.Slot).Select(r => new { r.Slot, r.WidthMm, r.Paper, r.Low, r.Metres, r.Precise });
        var data = new { src.PathName, src.Digest, Queue, dev.Driver, dev.Version, dev.Port, dev.Settings, dev.A1, dev.Physical, dev.Printable, dev.Origin, list };
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(data)));
    }
    public static void CheckArea(Box b, Probe p)
    {
        if (!p.Match || p.Requested is not { Name: "A1", Width: 594, Height: 841 } ||
            p.Printable.Length != 2 || p.Origin.Length != 2 || p.Physical.Length != 2 ||
            p.Printable.Any(x => !double.IsFinite(x) || x <= 0) || p.Origin.Any(x => !double.IsFinite(x) || x < 0))
            throw new IOException("Драйвер не подтвердил A1 в книжной ориентации. " + p.Error);
        if ((double)b.X < Math.Max(6, p.Origin[0]) || (double)b.Y < Math.Max(6, p.Origin[1]) ||
            (double)b.Right > Math.Min(588, p.Origin[0] + p.Printable[0]) || (double)b.Bottom > Math.Min(835, p.Origin[1] + p.Printable[1]))
            throw new IOException("Рамка или содержимое выйдут за границы печати A1.");
    }
    static async Task<QueueInfo> WindowsQueue()
    {
        var queue = (await QueueInfo.Read()).SingleOrDefault(x => x.Name == Queue);
        if (queue is not { Active: true, Unavailable: false }) throw new IOException("Нет доступа к активной очереди HP 7100 L.");
        return queue;
    }
    static async Task<A1Device> ReadTarget(ControlSource source)
    {
        var q = await WindowsQueue();
        var p = Probe.Inspect(Queue);
        CheckArea(source.Sheet.Bounds, p);
        var media = await HpMedia.Read(q);
        return new(q.Driver, q.Version, q.Port, p.Requested!, p.Physical, p.Printable, p.Origin, media, q.Jobs.Select(j => j.Id).ToArray(), q.Status, new DriverProfiles(q).SettingsStamp());
    }
    public static string? Blocker(A1Device d)
    {
        if (d.Status != "Normal" || d.Jobs.Length != 0) return "Дождись готовности и освобождения очереди HP 7100 L.";
        if (!d.Rolls.Any(r => r.MaxMm >= 582 && r.Metres >= .841m && !r.Low)) return "Не подтверждён достаточный запас для A1.";
        if (Reserved) return "Отправка уже зарегистрирована. Проверь журнал и очередь.";
        return null;
    }
    public static string? LastAttempt()
    {
        if (!Reserved) return null;
        string id = File.ReadAllText(Guard);
        if (!Guid.TryParseExact(id, "N", out _)) return "Есть отметка отправки. Статус неизвестен.";
        var file = Path.Combine(Folder(id), "send.json");
        return Materials.Read<A1Report?>(file, null) is { } last ?
            $"{last.At:dd.MM.yyyy HH:mm} · {last.State}" + (last.JobId == null ? "" : $" · № {last.JobId}") + " · " + last.Message :
            $"Попытка {id} · статус неизвестен. Сверь очередь и бумагу перед повтором.";
    }
    public static A1Report Load(string id)
    {
        string path = Path.Combine(Folder(id), "check.json");
        var result = Materials.Read<A1Report?>(path, null);
        if (result == null || result.Id != id || result.State != "Проверено") throw new IOException("Нет успешной проверки с таким номером.");
        return result;
    }
    static async Task<int?> Track(string title)
    {
        for (int n = 0; n < 5; n++)
        {
            try
            {
                var q = await WindowsQueue();
                var jobs = q.Jobs.Where(x => string.Equals(x.Title,title,StringComparison.OrdinalIgnoreCase)).ToArray();
                if (jobs.Length > 0) return jobs.Length == 1 ? jobs[0].Id : null;
            }
            catch (Exception) { return null; }
            await Task.Delay(400);
        }
        return null;
    }
    public static async Task<A1Report> Run(string? approvedId = null)
    {
        var approved = approvedId == null ? null : Load(approvedId);
        var id = Guid.NewGuid().ToString("N");
        var folder = Folder(id);
        Directory.CreateDirectory(folder);
        using var gate = new FileStream(Path.Combine(Root, "run.lock"), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
        var log = Path.Combine(folder, "events.jsonl");
        void Note(string state, object? data = null)
        {
            using var f = new FileStream(log, FileMode.Append, FileAccess.Write, FileShare.Read);
            f.Write(JsonSerializer.SerializeToUtf8Bytes(new { at = DateTime.Now, id, approvedId, state, data }));
            f.WriteByte(10); f.Flush(true);
        }
        bool claimed = false;
        Task<int?>? watch = null;
        try
        {
            Note("Подготовка");
            if (approved != null && Reserved) throw new IOException("Повторная отправка заблокирована.");
            var source = ControlSource.Capture(folder);
            var device = await ReadTarget(source);
            var signature = Signature(source, device);
            Note("Проверка", new { source, device, signature });
            if (approved != null && (approved.Signature != signature || Blocker(device) != null))
                throw new IOException(Blocker(device) ?? "Изменился источник, профиль или загрузка. Проверь A1 заново.");
            async Task Reserve()
            {
                var live = ControlSource.Capture();
                var endpoint = await ReadTarget(live);
                if (Blocker(endpoint) != null || Signature(live, endpoint) != signature)
                    throw new IOException(Blocker(endpoint) ?? "Данные изменились перед отправкой.");
                Claim(Guard, id); claimed = true;
                Note("Передаётся", new { Queue, copies = 1, form = device.A1.Id, signature });
                watch = Track(Path.GetFileName(source.PathName));
            }
            var report = await MapInfoSession.Run(folder, device.A1.Id, approved == null ? null : Reserve, workspace:source.PathName);
            var state = "Проверено";
            string? message = Blocker(device);
            int? job = null;
            if (approved != null)
            {
                job = await watch!;
                state = job.HasValue ? "Принято очередью" : "Статус неизвестен";
                message = "PrintWin завершён. Выход бумаги нужно подтвердить отдельно. Повтор заблокирован.";
            }
            if (ControlSource.Capture().Digest != source.Digest) throw new IOException("Исходники изменились во время проверки.");
            var result = new A1Report(id, DateTime.Now, state, Queue, source, device, report, signature, job, message);
            Materials.Save(Path.Combine(folder, approved == null ? "check.json" : "send.json"), result);
            Note(state, new { report, job, message });
            return result;
        }
        catch (Exception e)
        {
            Note(claimed ? "Статус неизвестен" : "Ошибка", e.Message);
            if (claimed) throw new IOException("Статус неизвестен. Не повторять. " + e.Message, e);
            throw;
        }
    }
}