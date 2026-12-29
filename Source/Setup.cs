using Avalonia;
using Avalonia.Input.Platform;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using static Audion.Print.Ui;

namespace Audion.Print;

public record Equipment(string Left, string Right, Roll[] Rolls, Colours Colour);
public sealed partial class PlannerWindow
{
    string leftName = "HP 7100 L", rightName = "HP 7100 R";
    readonly ComboBox target = new() { HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 32 };
    readonly CheckBox replenish = new() { Content = "Учитывать замену рулонов", MinHeight = 26 };
    static string SetupFile => Path.Combine(Program.Local, "equipment.json");
    static bool Physical(QueueInfo q) => q.Ip != null || q.Port?.StartsWith("USB") == true ||
        q.Name.StartsWith(@"\\") || q.Port?.StartsWith("WSD") == true;
    static Request WithLocalProfile(string path, Request req)
    {
        if (!string.Equals(path, Program.Default, StringComparison.OrdinalIgnoreCase) || !File.Exists(SetupFile)) return req;
        var e = Materials.Read<Equipment?>(SetupFile, null);
        return e == null ? req : req with { Left = e.Left, Right = e.Right, Colour = e.Colour, Rolls = e.Rolls };
    }
    async void Preparation()
    {
        if (plan is not { Fits: true } p) return;
        var lines = p.Prepare.Select(n => n.Message).ToArray();
        var summary = Stack(14, Txt("Бумага для тиража", 20, White, true),
            Txt("В скобках указана длина в настройках плоттера. Бумага указана по фактической загрузке.", 14, Soft));
        foreach (var n in p.Prepare)
            summary.Children.Add(Card(Stack(6, Wrap(n.Message, n.NewRolls == 0 ? Mint : Accent),
                Txt($"Полезная ширина {n.Width} мм   ·   всего {n.PlannedMm / 1000:N3} м", 13, Soft))));
        summary.Children.Add(Txt("При неизвестном остатке подготовка рассчитана с нуля.", 13, Amber));
        var win = new Window { Title = "Что подготовить", Background = B(Ground), Width = 780, Height = 510, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var copied = Txt("", 13, Mint);
        summary.Children.Add(Row(10, Btn("Копировать", async () =>
        {
            try { if (win.Clipboard != null) { await win.Clipboard.SetTextAsync(string.Join(Environment.NewLine, lines)); copied.Text = "Скопировано"; } }
            catch (Exception e) { copied.Text = e.Message; }
        }, "Копировать сводку для подготовки бумаги.", "clipboard"), copied));
        win.Content = Scroll(Space(summary, 22));
        await win.ShowDialog(this);
    }
    static ComboBox Pick(string[] list, string selected)
        => new() { ItemsSource = list, SelectedIndex = Array.IndexOf(list, selected), HorizontalAlignment = HorizontalAlignment.Stretch, FontSize = 13, MinHeight = 34 };
    static TextBlock Wrap(string text, string color = Soft) => new() { Text = text, FontSize = 13, Foreground = B(color), TextWrapping = TextWrapping.Wrap };
    readonly Dictionary<string, HpMedia[]> mediaNow = [];
    readonly Dictionary<string,KyoceraPaper[]> devicePaper=[];
    readonly HashSet<string> expandedPaper=[];
    readonly Dictionary<string, Supply[]> levels = [];
    bool querying;
    TextBlock levelStatus = Txt("", 13, Soft);
    StackPanel inventory = Stack(9);
    const string Critical="#FF938B";
    readonly ContentControl supplyBadge=new(){IsVisible=false,VerticalAlignment=VerticalAlignment.Center};
    readonly Dictionary<string,string> levelAddresses=new();
    ContentControl alertPanel=new();
    DateTime lastPoll;
    string supplyKey="";
    void RefreshSupplies()
    {
        var current=devices.Where(q=>q.Ip!=null).ToArray();
        foreach(var key in levels.Keys.Where(k=>!current.Any(q=>q.Name==k && q.Active && q.Ip==levelAddresses.GetValueOrDefault(k))).ToArray())
        {
            levels.Remove(key);levelAddresses.Remove(key);devicePaper.Remove(key);
        }
        var keyNow=string.Join("|",current.Select(q=>$"{q.Name}:{q.Ip}:{q.Active}:{q.Status}"));
        ShowSupplyAlerts();
        if(current.Length>0 && !querying && (keyNow!=supplyKey || DateTime.UtcNow-lastPoll>=TimeSpan.FromMinutes(1)))
        {
            supplyKey=keyNow;
            Levels();
        }
    }
    void ShowSupplyAlerts()
    {
        var alerts=devices.Where(d=>d.Ip!=null).GroupBy(d=>d.Ip).Select(g=>g.Select(q=>SupplyAlert.For(q,levels.GetValueOrDefault(q.Name)))
            .OfType<SupplyAlert>().OrderByDescending(a=>a.Empty).ThenByDescending(a=>a.Critical).FirstOrDefault())
            .OfType<SupplyAlert>().OrderByDescending(a=>a.Empty).ThenByDescending(a=>a.Critical).ToArray();
        bool critical=alerts.Any(a=>a.Critical);
        var tip=string.Join("\n",alerts.Select(a=>a.Device+"   ·   "+a.Text));
        supplyBadge.IsVisible=alertPanel.IsVisible=alerts.Length>0;
        if(tabs.Count>3)Hint(tabs[3],alerts.Length==0?"Устройства":"Расходники\n"+tip);
        if(alerts.Length==0){alertPanel.Content=supplyBadge.Content=null;return;}
        var badge=Pill(alerts.Length.ToString(),critical?Critical:Amber,critical?"#5A262B":"#4D371F");
        badge.Padding=new Thickness(7,1);
        supplyBadge.Content=badge;
        var list=Stack(5);
        foreach(var a in alerts.Take(3))
            list.Children.Add(Wrap(a.Device+"    ·    "+a.Text,a.Critical?Critical:Amber));
        if(alerts.Length>3)list.Children.Add(Wrap($"Ещё устройств с предупреждениями · {alerts.Length-3}"));
        alertPanel.Content=Hint(Card(list,critical?"Transparent":"#32291E",10,8,critical?"#E55E5E":"#493A27"),tip);
    }
    static Control SupplyRow(Supply s)
    {
        bool dark=s.Channel is "K" or "MK" or "DG";
        var swatch=new Border{Width=12,Height=12,CornerRadius=new CornerRadius(6),Background=B(s.Tint),
            BorderBrush=B(dark?"#9BAABC":s.Tint),BorderThickness=new Thickness(1),VerticalAlignment=VerticalAlignment.Center};
        var bar=new ProgressBar{Maximum=100,Value=s.Percent??0,Height=7,Width=123,MinWidth=0,
            Foreground=B(s.Tint),Background=B(dark?"#9DAEBE":"#354251"),VerticalAlignment=VerticalAlignment.Center};
        bar.IsVisible=s.Percent.HasValue;
        var number=Txt(s.Reading,13,s.Critical?Critical:s.Warning?Amber:White,true);
        number.HorizontalAlignment=HorizontalAlignment.Right;
        var line=Col("22,*,135,48",swatch,Txt(s.Label,13),bar,number);
        return Hint(line,s.Label+"   ·   "+s.Reading+(s.State!=null?"   ·   "+s.State:"")+
            (s.Notice.Length>0?"   ·   "+s.Notice:""));
    }
    async void Levels()
    {
        if (querying) return;
        querying = true;
        try
        {
            levelStatus.Text = "Читаю счётчики устройств…";
            lastPoll=DateTime.UtcNow;
            var groups=devices.Where(q=>q.Active && q.Ip!=null).GroupBy(q=>q.Ip).ToArray();
            await Task.WhenAll(groups.Select(async group=>
            {
                Supply[] data;
                try {data=await group.First().Levels();}
                catch(Exception){data=[];}
                var kx=group.FirstOrDefault(KyoceraPaper.Supported);
                var media=kx==null?[]:await Task.Run(()=>KyoceraPaper.Read(kx));
                foreach(var q in group)
                {
                    if(!devices.Any(current=>current.Active && current.Name==q.Name && current.Ip==q.Ip))continue;
                    levels[q.Name]=data;levelAddresses[q.Name]=q.Ip!;
                    if(KyoceraPaper.Supported(q))
                    {
                        devicePaper[q.Name]=media;
                        if(tab==3 && optionsKey==QueueKey(q)) optionsKey=null;
                    }
                }
                ShowSupplyAlerts();
            }));
            levelStatus.Text = DateTime.Now.ToString("HH:mm:ss") + "   ·   прочерк — нет показаний";
        }
        finally { querying=false; if(!editingDriver && tab==3 && !catalogOpen)Inventory(); }
    }
    string primary = "";
    readonly HashSet<string> expanded = [];
    async void ChangeDefault(QueueInfo device)
    {
        if (!device.Active || !await Confirm("Принтер по умолчанию", "Сделать «" + device.Name + "» принтером по умолчанию в Windows для текущего пользователя? Выбор L и R не изменится.")) return;
        try
        {
            await DefaultPrinter.Choose(device.Name);
            primary = DefaultPrinter.Current();
            Inventory();
            levelStatus.Text = "Принтер по умолчанию изменён.";
        }
        catch (Exception ex) { levelStatus.Text = ex.Message; }
    }
    void Inventory()
    {
        inventory.Children.Clear();
        foreach (var d in devices.OrderBy(q => q.Name == leftName ? 0 : q.Name == rightName ? 1 : Physical(q) ? 2 : 3))
        {
            bool isDefault = primary.Equals(d.Name, StringComparison.OrdinalIgnoreCase);
            var name = Hint(Txt((isDefault ? "★  " : "") + SupplyAlert.Place(d.Name), 14, isDefault ? Accent : White, true), d.Name);
            var address = d.Ip ?? d.Port ?? "—";
            var driver = $"{d.Driver}   ·   {d.Version ?? "—"}   ·   заданий {d.Live().Count?.ToString() ?? "—"}" + (isDefault ? "   ·   по умолчанию" : "");
            var details = Stack(3, name, Hint(Txt(driver, 12, Soft), driver));
            details.Margin = new Thickness(0, 0, 8, 0);
            var endpoint = Hint(Txt(address, 12, Soft), address);
            var status = Pill(State(d.Status), d.Status == "Normal" ? Mint : Amber, d.Status == "Normal" ? "#153B35" : "#433320");
            status.HorizontalAlignment = HorizontalAlignment.Center;
            var header = Col("*,128,138", details, endpoint, status);
            var body = Stack(8);
            if (d.Name.Contains((char)92)) body.Children.Add(Wrap(d.Name));
            if (d.Active) body.Children.Add(DriverPanel(d, isDefault));
            if (mediaNow.TryGetValue(d.Name, out var observed))
            {
                body.Children.Add(Rule());
                body.Children.Add(Wrap("Гнёзда плоттера · показания при последнем опросе"));
                foreach (var x in observed) body.Children.Add(Wrap(x.Label + "    ·    " + x.Paper + (x.Precise ? "" : "  ·  округлено"), White));
                if (observed.Length == 0) body.Children.Add(Wrap("Нет показаний ширины.", Amber));
            }
            if (levels.TryGetValue(d.Name, out var ink) && ink.Length > 0)
            {
                body.Children.Add(Rule());
                foreach (var level in ink)body.Children.Add(SupplyRow(level));
            }
            else body.Children.Add(Txt(d.Ip == null ? "Нет адреса для опроса расходников" : querying ? "Запрос расходников…" : "Уровни неизвестны", 12, Soft));
            if(d.Active && devicePaper.TryGetValue(d.Name,out var media))
            {
                var table=Stack(6,Wrap("Настройки МФУ по SNMP. Диапазон указан по классу бумаги. Плотность загруженного листа аппарат не измеряет."));
                foreach(var row in media.OrderByDescending(r=>r.Trays.Length>0).ThenBy(r=>r.Index))
                    table.Children.Add(Col("*,1.35*,*",Wrap(row.Name,White),Wrap(row.Weight),Wrap(string.Join(", ",row.Trays),Mint)));
                var disclosure=new Expander {Header=media.Length>0?$"Типы бумаги · {media.Length}":"Типы бумаги · нет данных",
                    HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Stretch,
                    Content=table,IsExpanded=expandedPaper.Contains(d.Name)};
                disclosure.PropertyChanged+=(_,e)=>{
                    if(e.Property!=Expander.IsExpandedProperty)return;
                    if(disclosure.IsExpanded)expandedPaper.Add(d.Name);else expandedPaper.Remove(d.Name);
                };
                body.Children.Add(disclosure);
            }
            if(SupplyAlert.For(d,ink) is {} warning)
                details.Children.Add(Hint(Wrap(warning.Text,warning.Critical?Critical:Amber),warning.Text));
            if (!d.Active)
            {
                var card = Card(header); card.Opacity = .45; card.IsEnabled = false; inventory.Children.Add(card);
                continue;
            }
            header.Margin = new Thickness(0, 8);
            var panel = new Expander
            {
                Header = header,
                Content = body,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                IsExpanded = expanded.Contains(d.Name)
            };
            panel.PropertyChanged += (_, e) =>
            {
                if (e.Property == Expander.IsExpandedProperty)
                {
                    if (panel.IsExpanded) expanded.Add(d.Name); else expanded.Remove(d.Name);
                }
            };
            inventory.Children.Add(panel);
        }
    }
    void DrawSetup()
    {
        if(catalogOpen){DrawCatalog();return;}
        levelStatus = Txt(queryError ? queried : querying ? "Читаю счётчики устройств…" : "Прочерк — нет показаний", 13, Soft);
        inventory = Stack(9);
        var queues = devices.Where(q => q.Active).Select(q => q.Name).Distinct().ToArray();
        var left = Pick(queues, leftName); var right = Pick(queues, rightName);
        var slotRows = new List<(string side, int width, CheckBox on, ComboBox paper, Func<Roll> read)>();
        var controls = new List<Func<Colour>>();
        Control ColourPanel(string title, Colour value, bool kyo = false)
        {
            var select = Pick(Colour.Names, value.Profile);
            var path = Number(value.Icc ?? ""); path.PlaceholderText = "Путь к ICC / ICM";
            var fileRow = Col("*,Auto", path, Btn("Выбрать", async () =>
            {
                var results = await StorageProvider.OpenFilePickerAsync(new() { FileTypeFilter = [new FilePickerFileType("ICC / ICM") { Patterns = ["*.icc", "*.icm"] }] });
                if (results.Count > 0) path.Text = results[0].TryGetLocalPath();
            }, "Выбрать профиль"));
            fileRow.IsVisible = select.SelectedItem as string == "Свой ICC";
            select.SelectionChanged += (_, _) => fileRow.IsVisible = select.SelectedItem as string == "Свой ICC";
            var slider = new Slider { Minimum = -100, Maximum = 100, Value = value.Brightness, TickFrequency = 1, IsSnapToTickEnabled = true };
            var valueText = Txt(value.Brightness.ToString("+0;-0;0"), 14, Accent, true);
            slider.PropertyChanged += (_, e) => { if (e.Property.Name == "Value") valueText.Text = slider.Value.ToString("+0;-0;0"); };
            var gloss = new CheckBox { Content = "Глянцевый режим Kyocera", IsChecked = value.Gloss, IsVisible = kyo };
            controls.Add(() => new((string)select.SelectedItem!, (int)slider.Value, kyo && gloss.IsChecked == true, fileRow.IsVisible ? path.Text : null));
            return new Expander
            {
                Header = Row(9, Icon("palette"), Txt(title, 14, White, true)),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Content = Stack(7, select, fileRow, Col("100,*,46", Txt("Яркость", 13), slider, valueText), gloss,
                Wrap("Применяется к плану. Изображения и драйвер не изменяются."))
            };
        }
        Control Plot(string side, ComboBox queue, Colour colour)
        {
            var members = Stack(8, Txt(side == "L" ? "L   Левый плоттер" : "R   Правый плоттер", 16, White, true), queue);
            foreach (var width in new[] { 595, 900, 1050 })
            {
                var prior = slots.FirstOrDefault(x => x.Roll.Device == side && x.Roll.Width == width);
                var on = new CheckBox { Content = $"{Roll.Physical(width)} мм", IsChecked = prior?.On.IsChecked == true, MinHeight = 28 };
                var media = Pick(Roll.Papers, prior?.Paper.SelectedItem as string ?? Roll.Papers[0]);
                var spec = prior?.Roll ?? new Roll(width, Device: side);
                slotRows.Add((side, width, on, media, () => spec));
                var settings = Btn(spec.LengthLabel, () => { }, "Длина рулона и показание плоттера. Нажми, чтобы задать также тип бумаги в драйвере.");
                var extra = Wrap("", Amber);
                void Summary()
                {
                    settings.Content = Txt(spec.LengthLabel, 13, Accent, true);
                    extra.IsVisible = spec.DriverPaper != null || spec.MeasuredMm != null;
                    extra.Text = string.Join("   ·   ", new[] { spec.MeasuredMm == null ? null : $"Печать {spec.WorkingWidth:0} мм", spec.DriverPaper == null ? null : "В драйвере · " + spec.DriverPaper }.Where(t => t != null));
                }
                Summary();
                settings.Click += async (_, _) =>
                {
                    var edited = await EditRoll(spec with { Paper = (string)media.SelectedItem! }, false, true, queue.SelectedItem as string);
                    if (edited == null) return;
                    spec = edited; media.SelectedItem = spec.Paper; Summary();
                };
                Hint(on, $"Использовать для расчёта. Полезная ширина {width} мм.");
                void Lock()
                {
                    on.IsEnabled = !(width == 595 && (queue.SelectedItem as string) == "HP 7100 L");
                    settings.IsEnabled = media.IsEnabled = on.IsEnabled && on.IsChecked == true;
                    if (!on.IsEnabled) on.IsChecked = false;
                }
                queue.SelectionChanged += (_, _) => { spec = spec.WithoutMeasurement(); Summary(); Lock(); }; on.IsCheckedChanged += (_, _) => Lock(); Lock();
                members.Children.Add(Stack(2, Col("110,*,6,101", on, media, new Border(), settings), extra));
            }
            members.Children.Add(Btn("Только 1067 мм", () => Only(side), "Учитывать только широкий рулон на этом устройстве.", "ruler"));
            members.Children.Add(ColourPanel("Цвет и яркость · " + side, colour));
            return Card(members);
        }
        void Only(string? side)
        {
            foreach (var t in slotRows.Where(t => side == null || side == t.side)) t.on.IsChecked = t.width == 1050;
        }
        var message = Wrap("Длина рулона указана в метрах, в скобках — значение на плоттере. Нажми на длину для настройки.");
        void Apply(bool persist)
        {
            try
            {
                if (left.SelectedItem is not string l || right.SelectedItem is not string r)
                    throw new ArgumentException("Выберите доступные очереди для L и R.");
                var configured = slotRows.Select(x =>
                {
                    var existing = slots.FirstOrDefault(s => s.Roll.Device == x.side && s.Roll.Width == x.width);
                    var spec = x.read();
                    bool unchanged = spec.SlotNumber == existing?.Roll.SlotNumber && spec.LengthM == existing?.Roll.LengthM && (x.side == "L" ? leftName == l : rightName == r) && existing?.Paper.SelectedItem as string == x.paper.SelectedItem as string;
                    decimal? stock = unchanged && !string.IsNullOrWhiteSpace(existing?.Stock.Text) ? Program.Number(existing.Stock.Text) * 1000 : null;
                    return spec with { LeftMm = stock, MaxCut = unchanged ? existing?.Roll.MaxCut : null, Paper = (string)x.paper.SelectedItem!, Enabled = x.on.IsChecked == true };
                }).ToArray();
                var color = new Colours { Left = controls[0](), Right = controls[1](), Kyocera = controls[2]() };
                var request = template with { Feeds = new(), Left = l, Right = r, Rolls = configured, Colour = color, Mode = "scale", Target = "auto", Replenish = replenish.IsChecked == true };
                Layout.Validate(request);
                if (persist) Materials.Save(SetupFile, new Equipment(l, r, configured.Select(x => x.WithoutMeasurement() with { LeftMm = null }).ToArray(), color));
                loading = true;
                var previous = target.SelectedIndex;
                bool selectedSide = Assigned && !GroupRoute;
                var replace = previous is 1 or 2 && !configured.Any(x => x.Enabled && x.Device == (previous == 1 ? "L" : "R"));
                LoadMedia(request); target.SelectedIndex = replace ? 0 : previous;
                if (selectedSide) route = replace ? AutoRoute : previous == 1 ? l : r;
                pins.Clear(); loading = false; Rebuild(); Switch(0);
            }
            catch (Exception e) { loading = false; message.Text = e.Message; message.Foreground = B(Amber); }
        }
        var rollTitle = Txt("Доступные рулоны для расчёта", 17, White, true);
        rollTitle.TextWrapping = TextWrapping.Wrap;
        rollTitle.Margin = new Thickness(0, 0, 10, 0);
        var box = Stack(10, Col("*,Auto", rollTitle, Btn("Только 1067 на обоих", () => Only(null), "Не менять записанные типы бумаги.", "ruler")),
            message, Plot("L", left, colours.Left), Plot("R", right, colours.Right), ColourPanel("Kyocera · цвет и глянец", colours.Kyocera, true));
        var buttons = Row(8, Btn("Применить", () => Apply(false), "Изменить только открытый расчёт.", "check", true),
            Btn("Сохранить загрузку", () => Apply(true), "Сохранить устройство, выбор бумаги и цвет. Остатки не сохраняются.", "save"));
        alertPanel=new ContentControl();ShowSupplyAlerts();
        var rightSide = Stack(11, Col("*,Auto,8,Auto,8,Auto", Txt("Принтеры Windows", 19, White, true), Btn("Каталог", OpenCatalog, "Найти опубликованные принтеры и проверить подключения по IP.", "list"), new Border(), Btn("Проверить HP", ShowDrivers, "Проверка форматов WORK.", "printer-check"), new Border(),
            Btn("Обновить", () => { RefreshQueues(); Levels(); }, "Повторить опрос.", "refresh")), levelStatus, alertPanel, inventory);
        pages.Content = Col("503,14,*", Rows("*,54", Scroll(box), buttons), new Border(), Scroll(rightSide));
        Inventory();
        if(devices.Length>0)RefreshSupplies();
    }
}
