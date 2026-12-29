using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.Platform.Storage;
using static Audion.Print.Ui;

namespace Audion.Print;

public sealed partial class PlannerWindow
{
    sealed class Slot(Roll roll, CheckBox on, TextBox stock, ComboBox paper)
    {
        public Roll Roll = roll;
        public TextBlock WidthText = null!;
        public readonly CheckBox On = on;
        public readonly TextBox Stock = stock;
        public readonly ComboBox Paper = paper;
    }
    readonly List<Slot> slots = [];
    readonly ComboBox crew = new() { HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 33 };
    readonly ContentControl pages = new(), deviceBar = new();
    readonly DispatcherTimer poll = new() { Interval = TimeSpan.FromSeconds(30) };
    Control planner = null!;
    readonly List<Button> tabs = [];
    int tab;
    Colours colours = new();
    bool busy;
    QueueInfo[] devices = [];
    string queried = "Запрос…";
    bool queryError;

    Control TabBar()
    {
        void Tab(string label, string icon, int i)
        {
            var b = Btn(label, () => Switch(i), label, icon);
            b.Padding = new Thickness(10, 8);
            if(i==3 && b.Content is StackPanel row)row.Children.Add(supplyBadge);
            tabs.Add(b);
        }
        Tab("Печать", "printer", 0); Tab("Статистика", "bar-chart", 1);
        Tab("Очередь", "list", 2); Tab("Устройства", "printer", 3);
        return Row(5, tabs.ToArray());
    }
    void Switch(int i)
    {
        if(tab==2 && i!=2)LeaveQueue();
        tab = i;
        if (i == 0) SyncPrinters(true);
        DrawDevices();
        for (int j = 0; j < tabs.Count; j++) tabs[j].Background = B(i == j ? "#225071" : "#1B2734");
        if (i != 0 || loading) ShowPrintPage();
        if (i == 1) ShowStats();
        if (i == 2) { DrawQueue(); if(busy)RefreshDetails(); RefreshQueues(); }
        if (i == 3) DrawSetup();
    }

    void LoadMedia(Request r)
    {
        colours = r.Colour; leftName = r.Left; rightName = r.Right;
        target.SelectedIndex = Array.IndexOf(new[] { "auto", "L", "R", "both" }, r.Target);
        replenish.IsChecked = r.Replenish;
        slots.Clear(); rollPanel.Children.Clear();
        foreach (var standard in Roll.Standard())
        {
            if (r.Queue(standard.Device) == "HP 7100 L" && standard.Width == 595) continue;
            var roll = r.Rolls.FirstOrDefault(b => b.Id == standard.Id) ?? standard with { Enabled = false };
            var on = new CheckBox { MinWidth = 0, Padding = new Thickness(0), IsChecked = roll.Enabled };
            var mm = Txt(roll.Device + " " + roll.WorkingWidth, 13, roll.Device == "L" ? Accent : Mint, true);
            string tip = $"{r.Queue(roll.Device)}  ·  рулон {roll.PhysicalWidth} мм\nПолезная ширина до {roll.Width} мм. Поля уже учтены.";
            Hint(on, tip); Hint(mm, tip);
            var left = Number((roll.LeftMm / 1000)?.ToString("0.###") ?? "");
            left.PlaceholderText = "—"; left.Height = 32;
            Hint(left, "Доступный остаток в метрах. Пусто — неизвестно. Нажми ширину слева, чтобы изменить параметры рулона в плане.");
            var paper = new ComboBox
            {
                ItemsSource = Roll.Papers,
                SelectedIndex = Array.IndexOf(Roll.Papers, roll.Paper),
                FontSize = 12,
                MinHeight = 32,
                Height = 32,
                Padding = new Thickness(6, 3),
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            var slot = new Slot(roll, on, left, paper) { WidthText = mm }; slots.Add(slot);
            mm.Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand);
            mm.PointerPressed += (_, e) => { if (e.GetCurrentPoint(mm).Properties.IsLeftButtonPressed) ChangeRoll(slot, false); };
            void Set() { left.IsEnabled = paper.IsEnabled = on.IsChecked == true; mm.Opacity = on.IsChecked == true ? 1 : .5; Hint(paper, paper.SelectedItem?.ToString() ?? "Тип бумаги"); }
            Set();
            on.IsCheckedChanged += (_, _) => { Set(); if (!loading) { pins.Clear(); Rebuild(); } };
            paper.SelectionChanged += (_, _) => { Set(); if (!loading) { loading = true; slot.Roll = slot.Roll.WithoutMeasurement(); left.Text = ""; loading = false; pins.Clear(); Rebuild(); } };
            Watch(left, false);
            rollPanel.Children.Add(Col("27,55,58,8,*", on, mm, left, new Border(), paper));
        }
    }
    Roll[] ReadMedia() => slots.Select(s => s.Roll with
    {
        Enabled = s.On.IsChecked == true,
        Paper = (string)s.Paper.SelectedItem!,
        LeftMm = string.IsNullOrWhiteSpace(s.Stock.Text) ? null : 1000 * Program.Number(s.Stock.Text)
    }).ToArray();
    async void FullRoll()
    {
        var buttons = Stack(8, Txt("Какой рулон заменили?", 18, White, true), Txt("Выбери рулон, затем проверь длину и тип бумаги.", 13, Soft));
        var dialog = new Window
        {
            Title = "Новый рулон",
            Width = 520,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            Background = B(Ground),
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = Space(buttons, 18)
        };
        foreach (var s in slots)
        {
            var btn = Btn($"{s.Roll.Device}   ·   {s.Roll.PhysicalWidth} мм   ·   {s.Roll.LengthLabel}   ·   {s.Paper.SelectedItem}", () =>
            {
                dialog.Close(s);
            }, "Сменить расчётный остаток только у этого рулона.");
            btn.HorizontalAlignment = HorizontalAlignment.Stretch;
            buttons.Children.Add(btn);
        }
        var chosen = await dialog.ShowDialog<Slot?>(this);
        if (chosen != null) ChangeRoll(chosen, true);
    }

    readonly Dictionary<string, DateTime> observedAt = [];
    event Action? StockUpdated;
    void DrawDevices()
    {
        foreach (var s in slots)
        {
            s.WidthText.Text = $"{s.Roll.Device} {s.Roll.WorkingWidth:0}";
            Hint(s.WidthText, $"План · {s.Roll.PhysicalWidth} мм · {s.Roll.LengthLabel} · {s.Roll.EffectivePaper}. Нажми для изменения.");
        }
        Control[] Side(string side, string ink)
        {
            var name = side == "L" ? leftName : rightName;
            var q = devices.FirstOrDefault(d => d.Name == name);
            bool available = q is { Active: true };
            bool supported = available && q!.Driver.Contains("HP DesignJet", StringComparison.OrdinalIgnoreCase) && q.Ip != null;
            bool known = observedAt.TryGetValue(name, out var when);
            var updated = known && supported ? when.ToString("HH:mm") : busy ? "Опрос…" : "Обновить";
            var title = Stack(2, Col("20,*", Icon("printer", ink), Txt(q == null && devices.Length > 0 ? "Не назначен" : name.Split((char)92).Last(), 12, White, true)),
                Row(6, Txt("Очередь " + (q?.Live().Count?.ToString() ?? "—"), 11, Soft), Txt(updated, 11, ink)));
            title.VerticalAlignment = VerticalAlignment.Center;
            title.Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand);
            title.PointerPressed += (_, e) => { if (e.GetCurrentPoint(title).Properties.IsLeftButtonPressed) RefreshQueues(); };
            Hint(title, (known && supported ? $"Опрос в {when:HH:mm:ss}. " : "") + "Показания плоттера и очередь Windows. Нажми для обновления. Автообновление каждые 30 с.");
            if (!supported || !mediaNow.TryGetValue(name, out var media) || media.Length == 0)
            {
                var reason = queryError ? "Нет связи с очередью" : q == null ? (busy || queried == "Запрос…" ? "Запрос устройств…" : "Выбери устройство") : !available ? State(q.Status) : !supported ? "Нет данных о рулонах" : busy ? "Проверяю гнёзда…" : "Нет показаний загрузки";
                return [title, Txt(reason, 12, Soft)];
            }
            var tags = new List<Control> { title };
            foreach (var roll in media)
            {
                string background = side == "L" ? "#193649" : "#163836";
                var measured = Txt((roll.Active ? "● " : "") + $"№{roll.Slot} · {roll.WidthMm:0} мм", roll.Active ? 11 : 11.5, ink, true);
                var maximum = Txt(roll.MaxMm is decimal max ? $"до {max:0} мм" : "Печать —", 11, White);
                var paper = Wrap(roll.Paper, White);
                paper.FontSize = 11;
                var stock = Txt(roll.Remaining, 11, roll.Low ? Amber : Soft, roll.Low);
                stock.HorizontalAlignment = HorizontalAlignment.Stretch;
                stock.SizeChanged += (_, e) =>
                    stock.Text = (e.NewSize.Width >= 99 ? "Остаток  " : e.NewSize.Width >= 76 ? "Ост.  " : "") + roll.Remaining;
                var grid = new Grid { ColumnDefinitions = new("Auto,*"), RowDefinitions = new("Auto,Auto"), RowSpacing = 1, ColumnSpacing = 7, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetRow(maximum, 1);
                Grid.SetColumn(paper, 1);
                Grid.SetColumn(stock, 1);
                Grid.SetRow(stock, 1);
                grid.Children.AddRange([measured, maximum, paper, stock]);
                var tag = Card(grid, background, 0, 14, background);
                tag.Padding = new Thickness(7, 4); tag.Margin = new Thickness(2, 0);
                var slot = slots.FirstOrDefault(x => x.Roll.Device == side && Math.Abs(roll.WidthMm - x.Roll.PhysicalWidth) < 25);
                if (roll.Active)
                {
                    tag.Background = B("#164536");
                    measured.Foreground = B("#99F8C3");
                    maximum.Foreground = B("#99F8C3");
                }
                var tip = (roll.Active ? "Активный рулон по данным HP. " : "") + $"{name} · гнездо № {roll.Slot} · {when:HH:mm:ss}\nШирина рулона {roll.WidthMm:0} мм. Максимальная ширина печати {roll.MaxMm?.ToString("0") ?? "—"} мм.\nБумага по данным плоттера — {roll.Paper}. Режим задания показывается отдельно. Остаток по счётчику, без списания плана." +
                    (roll.Low ? "\nПлоттер сообщает «Мало». Числовой остаток, если доступен, получен по SNMP." : "") +
                    (roll.MaxMm == null ? "\nЗамер или поля не подтверждены." : "\nМаксимум по точному замеру за вычетом полей, округлён вниз. Проверь формат задания.");
                if(roll is {PairMm:decimal pair,LeftMarginMm:decimal left,RightMarginMm:decimal right})
                    tip+=$"\nПоля · слева {left:0.##} мм, справа {right:0.##} мм. Две полосы встык без резервов — до {pair:0} мм.";
                if (slot != null && roll.MaxMm != null && tab == 0)
                {
                    tip += "\nНажми, чтобы выбрать этот замер для расчёта. Остаток и бумагу проверь вручную.";
                    tag.Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand);
                    tag.PointerPressed += (_, e) => { if (e.GetCurrentPoint(tag).Properties.IsLeftButtonPressed) ChangeRoll(slot, false, roll, when); };
                }
                tags.Add(Hint(tag, tip));
            }
            return tags.ToArray();
        }
        var left = Side("L", Accent);
        var right = Side("R", Mint);
        static string Columns(Control[] side) => "106," + string.Join(",", Enumerable.Repeat("*", side.Length - 1));
        var divider = new Border { Background = B("#415063"), Width = 1 };
        var bar = Col(Columns(left) + ",16," + Columns(right), [.. left, divider, .. right]);
        var loadingHints=devices.Select(d=>PaperAdvice.Running(d,mediaNow.GetValueOrDefault(d.Name)))
            .OfType<string>().Select(t=>Wrap(t,Amber)).ToArray();
        deviceBar.Content = Card(loadingHints.Length>0?Stack(6,bar,Stack(3,loadingHints)):bar, Ui.Panel, 6);
    }
    async void RefreshQueues()
    {
        if (busy || editingDriver) return;
        busy = true;
        var oldList = devices.Select(q => (q.Name, q.Active)).ToArray();
        try
        {
            devices = await Task.Run(QueueInfo.Read);
            PaperAdvice.Prune(devices);
            RefreshSupplies();
            if(Program.Shot==null)await Task.Run(()=>TemporaryForms.RecoverIdle(devices));
            primary = await Task.Run(DefaultPrinter.Current);
            queryError = false; queried = "Обновлено " + DateTime.Now.ToString("HH:mm:ss");
            SyncPrinters();
            if(Program.InitialDraft is {} initial)
            {
                Program.InitialDraft=null;
                try { ApplyDraft(initial); }
                catch(Exception ex) { notice.Text=ex.Message; notice.Foreground=B(Amber); }
                finally { updatingBar=false; }
            }
            DrawDevices();
            if (tab == 2) {DrawQueue();RefreshDetails();}
            if (tab == 3 && !editingDriver && (inventory.Children.Count == 0 || !oldList.SequenceEqual(devices.Select(q => (q.Name, q.Active))))) DrawSetup();
            var queues = devices.Where(q => q.Active && q.Ip != null && q.Driver.Contains("HP DesignJet", StringComparison.OrdinalIgnoreCase) &&
                (q.Name == leftName || q.Name == rightName || q.Name==CurrentQueue?.Name || q.Name is "HP 7100 L" or "HP 7100 R")).ToArray();
            foreach (var key in mediaNow.Keys.Where(k => !queues.Any(q => q.Name == k)).ToArray()) { mediaNow.Remove(key); observedAt.Remove(key); }
            await Task.WhenAll(queues.Select(async q =>
            {
                try { mediaNow[q.Name] = await HpMedia.Read(q); observedAt[q.Name] = DateTime.Now; }
                catch (Exception) { mediaNow.Remove(q.Name); observedAt.Remove(q.Name); }
                DrawDevices();
                if(tab==0 && !InLayout && DocumentRoute && CurrentQueue?.Name==q.Name)
                {
                    refreshRoll?.Invoke();
                    live?.Set(draft,q,CurrentStock);
                    UpdateRollHelp(live?.LastFeed);
                }
            }));
        }
        catch (Exception ex) { queryError = true; queried = "Не удалось обновить. " + ex.Message; devices = []; mediaNow.Clear(); observedAt.Clear(); RefreshSupplies(); SyncPrinters(); }
        finally { busy = false; DrawDevices(); StockUpdated?.Invoke(); sheetPicker?.Refresh(); proofPicker?.Refresh(); if (tab == 2) DrawQueue(); if (tab == 3 && !editingDriver) { if (queryError) DrawSetup(); else Inventory(); } }
    }
    static string State(string status) => status.Contains(',')
        ? string.Join(" · ",status.Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries).Select(State))
        : status switch
    {
        "Normal" => "Готов",
        "Restarted" => "Повторный запуск",
        "UserIntervention" => "Нужна помощь",
        "RenderingLocally" => "Обработка на компьютере",
        "TonerLow" => "Мало тонера",
        "NoToner" => "Нет тонера",
        "Printing" => "Печать",
        "WorkOffline" => "Автономно",
        "NotAvailable" => "Недоступен",
        "ServerUnknown" => "Нет сервера",
        "PendingDeletion" => "Удаляется",
        "Paused" => "Пауза",
        "Busy" => "Занят",
        "Offline" => "Нет связи",
        "PaperOut" => "Нет бумаги",
        "PaperJam" => "Замятие",
        "Spooling" => "Подготовка",
        "Error" => "Ошибка",
        "Printed" => "Отпечатано",
        "Deleting" => "Удаление",
        "Retained" => "Сохранено",
        "Blocked" => "Заблокировано",
        "None" => "Ожидает",
        _ => status
    };
    void DrawQueue()
    {
        var area = Stack(11);
        var head = Col("*,Auto", Row(12, Icon("list"), Txt("Очередь", 19, White, true), Txt(queried, 13, queryError ? Amber : Soft)),
            Btn("Обновить", RefreshQueues, "Автоматически обновляется каждые 30 секунд.", "refresh"));
        area.Children.Add(head);
        area.Children.Add(Txt("Текущие задания   ·   Обновление каждые 30 с   ·   Завершённые скрываются при обновлении", 13, Soft));
        area.Children.Add(ServerDetails());
        bool HasWork(QueueInfo d)=>d.Count>0 || d.Jobs.Length>0 || d.Ip!=null && hardware.GetValueOrDefault(d.Ip)?.Jobs?.Length>0;
        foreach (var d in devices.Select(q=>q.Live()).Where(d => PrinterPath.Physical(d) || HasWork(d))
            .OrderByDescending(HasWork).ThenByDescending(d => d.Name.StartsWith("HP ")).ThenBy(d => d.Name))
        {
            var title = Col("*,190,120", Row(10, Icon("printer"), Txt(SupplyAlert.Place(d.Name), 15, White, true)),
                Pill(State(d.Status), d.Status == "Normal" ? Mint : Amber, d.Status == "Normal" ? "#153B35" : "#433320"),
                Txt("Windows   " + (d.Count?.ToString() ?? "—"), 14, White, true));
            var group = Stack(9, Hint(title, d.Name));
            var stock=mediaNow.GetValueOrDefault(d.Name);
            if(PaperAdvice.Running(d,stock) is {} running)group.Children.Add(Wrap(running,Amber));
            else if(SuggestedLoad(d,pendingFeed) is {} next)group.Children.Add(Wrap(next,Amber));
            if (d.Unavailable) group.Children.Add(Txt("Нет доступа к деталям заданий.", 13, Amber));
            else if (d.Jobs.Length > 0)
            {
                const string cols = "60,72,*,195,128,128,106";
                group.Children.Add(Rule());
                group.Children.Add(Col(cols, new[] { "№", "ID", "Документ", "Состояние", "Страницы", "Размер", "Создано" }.Select(t => Txt(t, 12, Soft)).ToArray()));
                foreach (var j in d.Jobs.OrderBy(j => j.Position))
                {
                    var row = Col(cols, Txt(j.Position?.ToString() ?? "—"), Txt(j.Id.ToString()), Program.Shot==null?Hint(Txt(j.Title ?? "—"), j.Title ?? "—"):Txt("Документ"),
                        Txt(State(j.Status ?? "—"), 13, Accent), Txt(PageCount(j)),
                        Txt(j.Bytes > 0 ? $"{j.Bytes / 1048576d:N2} МБ" : "—"), Txt(j.Submitted ?? "—"));
                    group.Children.Add(row);
                }
            }
            AddDevice(group,d);
            area.Children.Add(Card(group,Ui.Panel,13));
        }
        queueScroll??=Scroll(area);
        ((Border)queueScroll.Content!).Child=area;
        pages.Content=queueScroll;
    }
}
