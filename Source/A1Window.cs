using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using static Audion.Print.Ui;
namespace Audion.Print;

public sealed partial class PlannerWindow
{
    async void ControlSheet()
    {
        var dialog = new Window
        {
            Title = "Проба A1 · Радужный",
            Width = 765,
            Height = 790,
            MinWidth = 635,
            MinHeight = 500,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = B(Ground)
        };
        var state = Wrap("Проверка откроет локальную копию в отдельном процессе MapInfo. Печать запускается отдельной кнопкой.");
        var body = Stack(8);
        Control Checklist() => Card(Stack(6, Txt("Контроль на бумаге", 15, White, true),
            Wrap("Измерь внешнюю рамку по X и Y. Ожидается 490 × 670 мм. Проверь все четыре стороны, штамп и рез. Отметь, из какого гнезда вышла бумага.")));
        body.Children.Add(Checklist());
        var actions = Stack(8);
        bool running = false;
        A1Report? last = null;
        RightA1.Check? checkedFeed = null;
        var initial = feeds.GetValueOrDefault(ControlSource.Known + "/1");
        if (initial is { Queue: not null, Media: not null, PaperMode: null })
        {
            var stock = slots.FirstOrDefault(s => (s.Roll.Device == "L" ? leftName : rightName) == initial.Queue &&
                Math.Abs(s.Roll.PhysicalWidth - initial.Media.WidthMm) < 25);
            initial = initial with { PaperMode = stock?.Roll.DriverPaper ?? Roll.DriverPapers[0] };
        }
        FeedPicker picker = null!;
        picker = new FeedPicker(this, true, initial?.Media == null ? null : initial, _ =>
        {
            last = null;
            checkedFeed = null;
            body.Children.Clear();
            body.Children.Add(Checklist());
            state.Foreground = B(Soft);
            state.Text = "Подача изменена. Проверь параметры перед печатью.";
            Controls();
        });
        proofPicker = picker;
        void Show(A1Report a)
        {
            var b = a.Source.Sheet.Bounds;
            body.Children.Clear();
            body.Children.Add(Card(Stack(6, Txt("Отчёт и формат", 15, White, true),
                Wrap($"Рамка {b.Width:0} × {b.Height:0} мм · крайние координаты {b.Right:0} × {b.Bottom:0} мм · штамп найден", White),
                Wrap($"A1 · 594 × 841 мм · код {a.Device.A1.Id} · печатная область {a.Device.Printable[0]:0.##} × {a.Device.Printable[1]:0.##} мм"),
                Wrap("Книжная ориентация · цвет · поля 6 мм · без дополнительной рамки"),
                Wrap($"MapInfo · 14 таблиц · окно {a.Session.Window} · проверка {a.At:HH:mm:ss}", Mint))));
            var stock = Stack(6, Txt("Подача по настройкам плоттера", 15, White, true));
            foreach (var roll in a.Device.Rolls) stock.Children.Add(Wrap(roll.Label + "  ·  " + roll.Paper, roll.Low ? Amber : White));
            stock.Children.Add(Wrap("MapInfo не закрепляет гнездо. До печати проверь выбор рулона на HP.", Amber));
            body.Children.Add(Card(stock));
            body.Children.Add(Checklist());
            body.Children.Add(Wrap("Журнал   ·   " + a.Id));
            if (a.Message != null) body.Children.Add(Wrap(a.Message, Amber));
        }
        void Controls()
        {
            actions.Children.Clear();
            if (running) return;
            var buttons = Row(9, Btn("Проверить без печати", () => Run(false), "Проверить источники, MapInfo, формат и загрузку.", "check", true));
            if (checkedFeed != null || last is { State: "Проверено", Message: null } && !ControlA1.Reserved)
            {
                buttons.Children.Add(Btn("Печать одного A1…", () => Run(true), "Запросить подтверждение и повторить все проверки.", "printer"));
            }
            buttons.Children.Add(Btn("Закрыть", dialog.Close, "Вернуться в расчёт"));
            actions.Children.Add(buttons);
        }
        async void Run(bool send)
        {
            if (running) return;
            running = true;
            picker.Body.IsEnabled = false;
            actions.Children.Clear();
            try
            {
                var feed = picker.Current;
                var verified = checkedFeed;
                var id = send ? verified?.Id ?? last?.Id : null;
                if (send)
                {
                    if (id == null) return;
                    var confirm = new Window
                    {
                        Title = "Подтверди физическую печать",
                        Width = 495,
                        CanResize = false,
                        SizeToContent = SizeToContent.Height,
                        Background = B(Ground),
                        WindowStartupLocation = WindowStartupLocation.CenterOwner
                    };
                    var queue = verified?.Queue ?? ControlA1.Queue;
                    string prompt = verified != null
                        ? $"02 ГП_НП · один цветной A1, масштаб 100%.\n{queue} · гнездо №{verified.Roll.Slot} · {verified.Roll.WidthMm:0} мм\nНа рулоне — {verified.Roll.Paper}\nРежим задания — {verified.PaperMode} · {verified.Quality}\nMapInfo PNG 300 DPI → GDI."
                        : "Отправить 02 ГП_НП на HP 7100 L? Один цветной A1, поля 6 мм, масштаб 100%. Подача по настройкам плоттера. Убедись, что на выбранном рулоне хватает бумаги.";
                    confirm.Content = Space(Stack(13, Wrap(prompt, White),
                        Row(9, Btn("Отмена", () => confirm.Close(false), "Не отправлять"), Btn("Отправить на " + queue, () => confirm.Close(true), "Отправить один экземпляр после повторной проверки.", "printer"))), 18);
                    if (!await confirm.ShowDialog<bool>(dialog)) return;
                }
                last = null; checkedFeed = null; body.Children.Clear();
                state.Foreground = B(Accent);
                state.Text = send ? "Перепроверяю данные перед отправкой…" : "Проверяю источники, плоттер и отчёт MapInfo без печати…";
                if (feed is { Queue: not null, Media: not null })
                {
                    var proof = verified ?? await Task.Run(() => RightA1.Prepare(feed.Queue, feed.Media.Slot, feed.Resolve(feed.Media.Paper),feed.Quality??PlotQuality.Best));
                    if (proof.Queue != feed.Queue || proof.Roll.Slot != feed.Media.Slot || proof.Roll.Paper != feed.Media.Paper ||
                        proof.Roll.WidthMm != feed.Media.WidthMm || proof.PaperMode != feed.Resolve(feed.Media.Paper) || proof.Quality!=(feed.Quality??PlotQuality.Best))
                        throw new IOException("Рулон изменился. Заново выбери гнездо.");
                    await Task.Run(() => RightA1.Output(proof.Id,send,verified));
                    if (!send) checkedFeed = proof;
                    state.Text = send ? "Передано в Windows. Проверь выход бумаги." : "Проверено без печати · параметры драйвера подтверждены.";
                    state.Foreground = B(Mint);
                    body.Children.Add(Card(Stack(6,
                        Txt($"{proof.Queue} · гнездо №{proof.Roll.Slot} · {proof.Roll.WidthMm:0} мм", 15, White, true),
                        Wrap($"Бумага на рулоне — {proof.Roll.Paper} · {proof.Roll.Remaining}"),
                        Wrap($"Режим задания — {proof.PaperMode} · {proof.Quality}", Mint),
                        Wrap($"MapInfo PNG 300 DPI → GDI · A1 · 594 × 841 мм · код подачи {proof.Bin.Id}"))));
                    body.Children.Add(Checklist());
                    body.Children.Add(Wrap("Журнал   ·   " + proof.Id));
                    return;
                }
                last = await Task.Run(() => ControlA1.Run(id));
                state.Text = last.State + (send ? (last.JobId.HasValue ? $" · № {last.JobId}" : "") : " · заданий не отправлено");
                state.Foreground = B(send && !last.JobId.HasValue ? Amber : Mint);
                Show(last);
            }
            catch (Exception e) { last = null; state.Text = e.Message; state.Foreground = B(Amber); }
            finally { running = false; picker.Body.IsEnabled = true; Controls(); }
        }
        dialog.Closing += (_, e) => { if (running) e.Cancel = true; };
        try { if (ControlA1.LastAttempt() is string note) body.Children.Add(Wrap(note, Amber)); }
        catch (Exception e) { body.Children.Add(Wrap(e.Message, Amber)); }
        dialog.Content = Space(Rows("Auto,*,Auto",
            Stack(8, Txt("02 ГП_НП   ·   Радужный", 21, White, true),
                Txt("A1    /    100%    /    1 экземпляр", 16, Accent, true), picker.Body,
                Wrap("Проба 02 выполняется отдельно от тиража. Выбор здесь не меняет расчёт."),
                Rule(), state), Scroll(Space(body, 8)), actions), 20);
        ((Border)dialog.Content).Background = B(Ground);
        if (Program.InitPage == 4)
        {
            dialog.Opacity = 0; dialog.ShowInTaskbar = false; dialog.WindowDecorations = WindowDecorations.None;
            dialog.Opened += async (_, _) =>
            {
                Run(false);
                while (running) await Task.Delay(200);
                await Task.Delay(350);
                var child = (Control)dialog.Content!;
                using var bmp = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize((int)child.Bounds.Width, (int)child.Bounds.Height), new Vector(96, 96));
                bmp.Render(child); bmp.Save(Program.Shot!, new Avalonia.Media.Imaging.PngBitmapEncoderOptions()); dialog.Close();
            };
        }
        Controls();
        try { await dialog.ShowDialog(this); }
        finally { proofPicker = null; }
        if (Program.InitPage == 4) Close();
    }
}