using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using System.Text;
using System.Text.Json;
using static Audion.Print.Ui;

namespace Audion.Print;

public sealed partial class PlannerWindow : Window
{
    readonly Preview view = new();
    readonly CheckBox snap50 = new() { Content = "Шаг 50 мм", FontSize = 12, MinHeight = 28 };
    readonly RadioButton balanced = new() { Content = "Равномерно", FontSize = 12, MinWidth = 0, MinHeight = 28 };
    readonly RadioButton fullStrips = new() { Content = "Полные полосы + хвост", FontSize = 12, MinWidth = 0, MinHeight = 28 };
    readonly StackPanel sources = Stack(6), rollPanel = Stack(6), options = Stack(5), detail = Stack(6);
    readonly ContentControl header = new(), bottom = new(), stats = new();
    readonly TextBlock notice = Txt("", 13, Soft), help = Txt("", 12, Soft);
    readonly ComboBox mode = new(), turn = new();
    readonly TextBox fitTarget = Number("1050");
    readonly Control targetField;
    readonly TextBox copies = Number("1"), overlap = Number(Request.DefaultOverlap.ToString()), edge = Number("0"), feed = Number("0");
    readonly Button save;
    readonly Dictionary<string, Bitmap> photos = [];
    readonly Dictionary<string, Pin> pins = [];
    readonly HashSet<string> included = [];

    Sheet[] sheets = [];
    string active = "";
    Plan? plan;
    bool loading = true;
    Request template = new();
    static TextBox Number(string value) => new()
    {
        Text = value,
        MinWidth = 30,
        MinHeight = 32,
        Height = 33,
        FontSize = 14,
        Padding = new Thickness(8, 3),
        VerticalContentAlignment = VerticalAlignment.Center,
        CornerRadius = new CornerRadius(5)
    };
    static Control Field(string label, Control box, string tip) => Hint(Stack(5, Txt(label, 12, Soft), box), tip);
    static string Dim(decimal w, decimal h) => $"{w:N2} × {h:N2} мм";
    static Border Space(Control body, double size) => new() { Padding = new Thickness(size), Child = body };

    public PlannerWindow()
    {
        Title = "Audion Print Tools · Печать"; Width = 1440; Height = 943; MinWidth = 1180; MinHeight = 730;
        Background = B(Ground); Foreground = B(White); FontFamily = new FontFamily("Segoe UI"); FontSize = 14;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        if (Program.Shot != null) { ShowInTaskbar = false; Opacity = 0; WindowDecorations = WindowDecorations.None; }
        var mark = Card(Icon("layers", Accent), "#1E3E56", 10, 9, "#284E69"); mark.VerticalAlignment = VerticalAlignment.Center;
        save = Btn("Сохранить расчёт", Save, "Сохранить полный план в JSON. Задание печати не создаётся.", "file-down", true);
        var actions = Row(8, Btn("Открыть WOR", Open, "Открыть один или несколько WOR либо повторно проверить сохранённый JSON.", "folder-open"),
            Btn("Черновик",OpenDraft,"Открыть сохранённое задание других форматов.","file-stack"),
            save);
        rollActions = actions;
        var banner = Col("*,Auto", Row(12, mark, Txt("Audion Print Tools", 21, White, true), TabBar()), printActions);
        mode.ItemsSource = new[] { "В масштабе 100%", "Вписать по ширине" };
        turn.ItemsSource = new[] { "Авто", "0°", "90°" };
        foreach (var c in new[] { mode, turn }) { c.HorizontalAlignment = HorizontalAlignment.Stretch; c.FontSize = 13; c.MinHeight = 34; }
        var reload = Btn("Радужный", () => ReadConfig(Program.Default), "Вернуть исходные листы 02 и 03 и начальные параметры.", "refresh");
        targetField = Col("*,90", Txt("Вписать в рулон, мм", 13), Hint(fitTarget, "Введите одну из включённых полезных ширин."));
        sheetScroll.MaxHeight=310;
        ((Border)sheetScroll.Content!).Child=sources;
        var side = Stack(8, Col("*,Auto", Txt("Листы", 17, White, true), Row(7, Btn("Проба A1", ControlSheet, "Отдельная проверка 02 Радужного на выбранном HP без отправки. Печать только после подтверждения.", "printer"), reload)), sheetScroll, Rule(),
            Col("*,8,84", Field("Режим", mode, "Вписывание меняет физический масштаб. Малые листы не увеличиваются."), new Border(),
                Field("Поворот", turn, "Разрешить обе ориентации или зафиксировать одну.")), targetField,
            replenish, Col("*,155", Row(7, Icon("users"), Txt("Склейка", 14, White, true)), crew),
            Rule(), Col("*,Auto", Row(8, Icon("printer"), Txt("Рулоны плана", 16, White, true)), Btn("Новый рулон", FullRoll, "Выбрать 45 или 30 м и указать настройку плоттера.")),
            Col("82,66,*", Txt("Рулон, мм", 12, Soft), Txt("Запас, м", 12, Soft), Txt("Бумага", 12, Soft)), rollPanel,
            Rule(), Row(8, Icon("sliders"), Txt("Припуски, мм", 16, White, true)),
            Col("*,8,*,8,*", Field("Нахлёст", overlap, "По умолчанию 0 мм. Полосы стыкуются без повторения изображения. Для нахлёста укажи ширину общей полосы в мм."), new Border(),
                Field("Сбоку", edge, "Резерв с каждой стороны под метки или склейку сверх полей рулона."), new Border(),
                Field("Подача", feed, "Сумма припусков по длине на один отрез.")),
            Row(7, Btn("Сбросить", () => { pins.Clear(); Rebuild(); }, "Снять фиксации для всех листов.", "refresh"),
                Btn("На сколько хватит?", ShowCapacity, "Сколько полных комплектов можно сделать из указанных остатков?")));
        Hint(balanced, "По умолчанию на одном рулоне полосы равны. Их удобнее обрезать и склеивать. Выбор заменит ручные стыки текущего отчёта.");
        Hint(fullStrips, "Заполнить первые полосы до доступной ширины. Весь свободный край останется на последней. Можно выбрать для листа с плотной заливкой. Выбор заменит ручные стыки текущего отчёта.");
        Hint(snap50, "При перетаскивании ширина полосы слева от стыка, включая нахлёст, меняется с шагом 50 мм. Если кратная ширина не помещается, стык останется на месте.");
        snap50.IsCheckedChanged += (_, _) => view.Snap50 = snap50.IsChecked == true;
        void SetDistribution(bool fillFirst)
        {
            if (view.Variant is not { Parts.Length: > 1 } selected) return;
            pins[active] = new(selected.Key, FillFirst: fillFirst);
            Rebuild();
        }
        balanced.Click += (_, _) => SetDistribution(false);
        fullStrips.Click += (_, _) => SetDistribution(true);
        var controls = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        controls.Children.Add(Row(8, balanced, fullStrips));
        snap50.Margin = new Thickness(10, 0, 0, 0);
        controls.Children.Add(snap50);
        controls.Children.Add(help);
        var instruction = Col("*,Auto", controls, Row(6, Txt("▰", 16, Amber), Txt("Штамп", 12, Soft)));
        var center = Rows("55,Auto,*,Auto,Auto", header, feedBar, Card(view, "#10161D", 0, 7), instruction, detail);
        instruction.Margin = new Thickness(0, 4, 0, 4);
        var auto = Btn("Авто", () => { pins.Remove(active); Rebuild(); }, "Снять фиксацию и подобрать вариант для всего тиража.");
        var top = Col("*,Auto", Txt("Варианты", 17, White, true), auto);
        var labels = Col("40,*,45,64", Txt("L/R", 12, Soft), Txt("Рулоны, мм", 12, Soft), Txt("Угол", 12, Soft), Txt("Подача", 12, Soft));
        var right = Rows("46,27,*,Auto", top, labels, Scroll(options), stats);
        var leftPanel = Card(Scroll(side));
        leftPanel.Padding = new Thickness(14, 14, 3, 14);
        labels.Margin = new Thickness(0, 0, 18, 0);
        var body = Col("367,12,*,12,346", leftPanel, new Border(), Card(center), new Border(), Card(right));
        rollTail = Card(Stack(9, bottom, notice), "#17212B", 13);
        printBar = PrintBar();
        Content = new Border { Background = B(Ground), Padding = new Thickness(18, 0, 18, 16), Child = Rows("58,Auto,Auto,10,*,Auto", banner, printBar, deviceBar, new Border(), pages, rollTail) };
        rollTail.Margin = new Thickness(0, 10, 0, 0);
        planner = body;
        target.ItemsSource = new[] { "Автоподбор", "Левый · L", "Правый · R", "Оба" };
        target.SelectionChanged += (_, _) => { if (!loading) { pins.Clear(); Rebuild(); } };
        replenish.IsCheckedChanged += (_, _) => { if (!loading) Rebuild(); };
        Hint(replenish, "После расходования остатков посчитать новые рулоны. Без отметки для известных остатков замена запрещена.");
        Hint(target, "На обоих устройствах распределяются целые тиражи разных листов. При нехватке бумаги допускается перенос оставшихся копий.");
        ShowPrintPage();
        crew.ItemsSource = new[] { "В одиночку", "Вдвоём" };
        crew.SelectionChanged += (_, _) => { if (!loading) Rebuild(); };
        Hint(crew, "До 1700 мм удобно. До 2000 мм можно одному, до 2200 мм лучше вдвоём. При близкой длине стыков предпочтителен горизонтальный. Ручные фиксации сохраняются.");
        foreach (var t in new[] { overlap, edge, feed, fitTarget }) Watch(t, true);
        copies.TextChanged += (_, _) => { if (!loading) { if (InLayout) Rebuild(); else Summarize(); } };
        mode.SelectionChanged += (_, _) =>
        {
            targetField.IsVisible = mode.SelectedIndex == 1;
            overlap.IsEnabled = mode.SelectedIndex == 0;
            if (!loading) { pins.Clear(); Rebuild(); }
        };
        turn.SelectionChanged += (_, _) => { if (!loading) { pins.Clear(); Rebuild(); } };
        view.Changed = centres => { if (view.Variant is { } v) { pins[active] = new(v.Key, centres); Rebuild(); } };
        StockUpdated+=RefreshStripWidths;
        Closed += (_, _) => { live?.Dispose(); poll.Stop(); foreach (var image in photos.Values) image.Dispose(); };
        Opened += (_, _) =>
        {
            if(Program.InitialDraft==null) ReadConfig(Program.Input ?? Program.Default);
            else
            {
                // Opening a document draft must not read the sample WOR or require its network drive.
                template=WithLocalProfile(Program.Default,new Request());
                LoadMedia(template); LoadRates(template);
                loading=false; save.IsEnabled=false;
                notice.Text="Читаю очереди для черновика…";
            }
            if (printers.ItemCount == 0) Switch(0);
            if (Program.InitPage == 3) expanded.Add(Program.ExpandDevice??leftName);
            if (Program.InitPage == 4) { ControlSheet(); return; }
            if (Program.InitPage == 5) { OpenMapRun(); return; }
            if (Program.InitPage != 0) Switch(Program.InitPage);
            if (Program.HistoryShot) History();
            poll.Tick += (_, _) => RefreshQueues(); poll.Start(); RefreshQueues();
            if (Program.Shot != null) DispatcherTimer.RunOnce(Snapshot, TimeSpan.FromMilliseconds(Program.InitPage == 3 ? 17000 : Program.InitPage == 2 ? 24000 : 8500));
        };
    }
    void Snapshot()
    {
        try
        {
            var child = (Control)Content!;
            using var bmp = new RenderTargetBitmap(new PixelSize((int)child.Bounds.Width, (int)child.Bounds.Height), new Vector(96, 96));
            bmp.Render(child); bmp.Save(Program.Shot!, new PngBitmapEncoderOptions());
        }
        finally { Close(); }
    }
    void Watch(TextBox t, bool clear)
    {
        t.PropertyChanged += (_, e) =>
        {
            if (!loading && e.Property == TextBox.TextProperty) { if (clear) pins.Clear(); Rebuild(); }
        };
    }
    void ReadConfig(string path)
    {
        try { LoadFiles(WithLocalProfile(path, Program.Load(path))); }
        catch (Exception ex) { loading = false; Error(ex.Message + "  •  Укажите WOR через «Открыть WOR»."); }
    }

    void LoadFiles(Request r)
    {
        Layout.Validate(r);
        var read = Program.Read(r);
        if (read.Length == 0) throw new ArgumentException("Нет отчётов");
        loading = true;
        sheets = read; template = r;
        included.Clear(); pins.Clear(); feeds.Clear();
        foreach (var pair in r.Feeds) feeds.Add(pair.Key,pair.Value);
        foreach (var s in sheets) included.Add(s.Id);
        foreach (var pin in r.Pins) pins[pin.Key] = pin.Value;
        active = sheets.OrderByDescending(s => s.Bounds.Area).First().Id;
        copies.Text = r.Copies.ToString();
        overlap.Text = r.Overlap.ToString();
        edge.Text = r.Edge.ToString(); feed.Text = r.Feed.ToString();
        fitTarget.Text = r.FitWidth.ToString();
        mode.SelectedIndex = r.Mode == "scale" ? 0 : 1;
        targetField.IsVisible = mode.SelectedIndex == 1; overlap.IsEnabled = !targetField.IsVisible;
        turn.SelectedIndex = Array.IndexOf(new[] { "auto", "0", "90" }, r.Rotation);
        crew.SelectedIndex = r.Crew == "pair" ? 1 : 0;
        LoadMedia(r);
        LoadRates(r);
        LoadPrintChoice(r);
        loading = false; SourceList(); Switch(0);
    }
    void SourceList()
    {
        sources.Children.Clear();
        sheetControls.Clear();
        foreach (var s in sheets)
        {
            var check = new CheckBox { IsChecked = included.Contains(s.Id), MinWidth = 24, Padding = new Thickness(0) };
            Hint(check, "Включить этот отчёт в тираж");
            check.IsCheckedChanged += (_, _) =>
            {
                if (check.IsChecked == true) { included.Add(s.Id); active = s.Id; }
                else { included.Remove(s.Id); pins.Remove(s.Id); if (active == s.Id) active = included.FirstOrDefault() ?? ""; }
                SourceList(); Rebuild();
            };
            var button = new Button
            {
                Content = Stack(2, Txt(s.Name + (s.Layout > 1 ? $" · {s.Layout}" : ""), 14, active == s.Id ? Accent : White, true),
                Txt(Dim(s.Bounds.Width, s.Bounds.Height), 12, Soft)),
                Background = Brushes.Transparent,
                Padding = new Thickness(2, 4),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left
            };
            button.Click += (_, _) => { active = s.Id; included.Add(s.Id); SourceList(); Rebuild(); };
            Hint(button, $"{s.File}\nОтчёт {s.Layout} · {s.Objects} объектов\nРамка {Dim(s.Frame.Width, s.Frame.Height)}\nНачало {s.Bounds.X:N2} / {s.Bounds.Y:N2} мм\nКрай {s.Bounds.Right:N2} / {s.Bounds.Bottom:N2} мм\nЗа рамкой {s.Outside} объектов");
            if (feeds.TryGetValue(s.Id, out var feed) && button.Content is StackPanel text)
                text.Children.Add(Txt((feed.Media == null ? "Авто" : $"{feed.Queue} №{feed.Media.Slot}") +
                    " · " + (feed.PaperMode ?? DefaultJobMode) + (feed.Quality is {} level ? " · "+level : ""), 11, Mint));
            var controls=sheetControls[s.Id]=new ContentControl { HorizontalContentAlignment=HorizontalAlignment.Stretch };
            var card=Card(Stack(2,Col("31,*", check, button),controls), active == s.Id ? "#1A364C" : "#1E2835", 6, 7, active == s.Id ? "#39739B" : Line);
            var menu=card.ContextMenu=new ContextMenu();
            FileActions(menu,[s.File],route,"MapInfo",()=>{
                sheets=sheets.Where(x=>x.Id!=s.Id).ToArray();included.Remove(s.Id);pins.Remove(s.Id);feeds.Remove(s.Id);
                if(active==s.Id)active=included.FirstOrDefault()??"";
                SourceList();Rebuild();
            },true);
            sources.Children.Add(card);
        }
    }
    async void Open()
    {
        try
        {
            var list = await StorageProvider.OpenFilePickerAsync(new()
            {
                Title = "Отчёты MapInfo",
                AllowMultiple = true,
                FileTypeFilter = [new FilePickerFileType("Рабочие наборы и расчёты") { Patterns = ["*.wor", "*.json"] }]
            });
            if (list.Count == 1 && list[0].Name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) ReadConfig(list[0].TryGetLocalPath()!);
            else if (list.Count > 0) LoadFiles((plan?.Input ?? template) with { Pins = new(), Feeds = new(), ReportIds = null, Expenses = new(), Files = list.Select(i => i.TryGetLocalPath() ?? throw new IOException("Нужен локальный путь")).ToArray() });
        }
        catch (Exception ex) { Error(ex.Message); }
    }
    async void Save()
    {
        if (plan == null) return;
        try
        {
            var current = plan;
            var file = await StorageProvider.SaveFilePickerAsync(new()
            {
                Title = "Сохранить расчёт",
                SuggestedFileName = "Раскладка.json",
                DefaultExtension = "json",
                FileTypeChoices = [new FilePickerFileType("JSON") { Patterns = ["*.json"] }]
            });
            if (file == null) return;
            string path = file.TryGetLocalPath() ?? throw new IOException("Нужен локальный путь");
            if (!path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || string.Equals(path, Program.Default, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Выберите отдельный файл .json");
            File.WriteAllText(path, JsonSerializer.Serialize(current, Program.Json), new UTF8Encoding(false));
            notice.Text = "Сохранено  ·  " + path;
        }
        catch (Exception e) { notice.Text = e.Message; }
    }

    void Error(string message)
    {
        foreach(var c in sheetControls.Values)c.Content=null;
        plan = null; save.IsEnabled = false; options.Children.Clear(); detail.Children.Clear();
        header.Content = Txt("Расчёт приостановлен", 17, Amber, true);
        stats.Content = null; bottom.Content = Txt("Проверьте условия", 15, Amber);
        view.Variant = null; view.InvalidateVisual(); help.Text = "";
        balanced.IsVisible = fullStrips.IsVisible = snap50.IsVisible = false;
        notice.Text = message; notice.Foreground = B(Amber); Hint(notice, message);
    }
    void Rebuild()
    {
        if (loading) return;
        try
        {
            if (!InLayout) return;
            DrawDevices();
            ShowFeed();
            var rolls = ReadMedia();
            var picked = sheets.Where(s => included.Contains(s.Id)).ToArray();
            if (picked.Length == 0) throw new ArgumentException("Отметьте хотя бы один лист.");
            var request = template with
            {
                Files = picked.Select(s => s.File).Distinct().ToArray(),
                Profile = SelectedPreset,
                Rolls = rolls,
                Left = leftName,
                Right = rightName,
                Target = new[] { "auto", "L", "R", "both" }[target.SelectedIndex],
                Replenish = replenish.IsChecked == true,
                Crew = crew.SelectedIndex == 1 ? "pair" : "solo",
                Colour = colours,
                Expenses = new(rates),
                Copies = int.Parse(copies.Text ?? ""),
                Overlap = Program.Number(overlap.Text ?? ""),
                Edge = Program.Number(edge.Text ?? ""),
                Feed = Program.Number(feed.Text ?? ""),
                Rotation = new[] { "auto", "0", "90" }[turn.SelectedIndex],
                Mode = mode.SelectedIndex == 0 ? "scale" : "fit",
                FitWidth = mode.SelectedIndex == 1 ? int.Parse(fitTarget.Text ?? "") : template.FitWidth,
                ReportIds = picked.Select(s => s.Id).ToArray(),
                Feeds = feeds.Where(x => included.Contains(x.Key)).ToDictionary(),
                Pins = new(pins)
            };
            plan = Layout.Solve(request, picked);
            save.IsEnabled = true;
            Present(plan);
        }
        catch (FormatException) { Error("Проверьте числовые поля. Для дробных значений подходит запятая или точка."); }
        catch (Exception ex) { Error(ex.Message); }
    }

    readonly TextBlock widthNotice=Wrap("",Amber);
    void RefreshStripWidths()
    {
        widthNotice.Text=plan!=null && view.Variant is {} layout
            ? WidthReview.Recheck(plan.Input,layout,mediaNow) : null;
        widthNotice.IsVisible=widthNotice.Text!=null;
    }

    void Present(Plan result)
    {
        RefreshSheetControls(result);
        var a = result.Sheets.First(x => x.Sheet.Id == active);
        var s = a.Sheet;
        var sel = result.Selected.Where(x => x.Id == active).ToArray();
        var v = sel.FirstOrDefault()?.Layout ?? a.Choices.FirstOrDefault(x => x.Key == pins.GetValueOrDefault(active)?.Key) ?? a.Choices.FirstOrDefault();
        var req = result.Input;
        view.Variant = v; view.Input = req; view.Sheet = s;
        if (!photos.TryGetValue(s.Id, out var photo) && s.Layout == 1)
        {
            var file = Path.Combine(Program.Local, s.Sha256 + ".png");
            if (File.Exists(file)) photos[s.Id] = photo = new Bitmap(file);
        }
        view.Photo = photo; view.InvalidateVisual();
        var status = v == null ? Pill("Нет варианта", Amber, "#45301F") : v.Scale == 1 ? Pill("100%  ·  без изменения") :
            Pill($"{100 * v.Scale:N1}%  ·  вписано", Amber, "#45301F");
        header.Content = Col("*,Auto", Stack(3, Txt(s.Name, 18, White, true),
            Txt(photo == null ? "Схема по WOR" : "Геометрия WOR  ·  превью PNG", 12, Soft)), status);
        options.Children.Clear();
        foreach (var choice in a.Choices)
        {
            bool selected = v == choice;
            bool fixedChoice = pins.GetValueOrDefault(active)?.Key == choice.Key;
            bool shortage = choice.Parts.GroupBy(t => t.Stock).Any(g => g.Sum(p => p.Length) * req.Copies > req.Active.Single(r => r.Stock == g.Key).Available);
            var widths=choice.Parts.Select(t=>req.Active.Single(x=>x.Stock==t.Stock).WorkingWidth.ToString("0")).ToArray();
            var labelWidths=widths.Length>2 && widths.Distinct().Count()==1 ? $"{widths.Length} × {widths[0]}" : string.Join(" + ",widths);
            var name = Txt((choice.HitsStamp ? "⚠  " : "") + labelWidths, 13, choice.HitsStamp ? Amber : selected ? Accent : White, true);
            var angle = Txt(choice.Rotated ? "90°" : "0°", 13, Soft);
            var length = Txt($"{choice.Total / 1000:N2} м", 13, selected ? Accent : White);
            name.Margin=new Thickness(0,0,8,0);
            var content = Col("35,*,42,58", Txt(choice.Devices, 12, choice.Switches > 0 ? Amber : Mint, true), name, angle, length);
            var button = new Button
            {
                Opacity = shortage && !selected ? .48 : 1,
                Content = content,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(9, 9),
                CornerRadius = new CornerRadius(6),
                Background = B(selected ? "#1A3D56" : "#202B37"),
                BorderThickness = new Thickness(1),
                BorderBrush = B(selected ? "#427794" : "#202B37")
            };
            Hint(button, (choice.Switches > 0 ? "Смена рулона на одном листе. Есть риск разницы длин.\n" : "") + (choice.SeamMm > 0 ? $"Длина стыка {choice.SeamMm:N2} мм\n" : "") + (shortage ? "Недостаточно остатка для всех копий этого листа.\n" : "") + (fixedChoice ? "Закреплено. Снять выбор кнопкой «Авто»." : "Нажмите для фиксации на все экземпляры листа.") +
                $"\n{choice.Parts.Length} отр. по {choice.Parts[0].Length:N2} мм на экземпляр\n" + string.Join("  +  ", choice.Parts.Select(p => $"{p.Width:N2}")) + " мм" +
                (choice.HitsStamp ? "\nВнимание, стык на штампе" : ""));
            button.Click += (_, _) =>
            {
                if (!fixedChoice)
                    pins[active] = new(choice.Key, FillFirst: choice.Parts.Length > 1 && pins.GetValueOrDefault(active)?.FillFirst == true);
                Rebuild();
            };
            options.Children.Add(button);
        }
        detail.Children.Clear(); help.Text = "";
        balanced.IsVisible = fullStrips.IsVisible = snap50.IsVisible = v is { Parts.Length: > 1 };
        var pin = pins.GetValueOrDefault(active);
        bool manual = pin?.Centres != null && pin.Key == v?.Key;
        fullStrips.IsChecked = pin is { FillFirst: true } && pin.Key == v?.Key;
        balanced.IsChecked = !manual && fullStrips.IsChecked != true;
        if (v != null)
        {
            help.Text = v.Centres.Length > 0 ? "" : "Целый лист  ·  ширина изображения в мм";
            Hint(view, "Под листом указана ширина каждой полосы в мм. Перетаскивание стыка включает ручную раскладку.");
            RefreshStripWidths();
            detail.Children.Add(widthNotice);
            var check=WidthReview.Measure(new(s.Id,1,v),req.Active.ToDictionary(r=>r.Stock),req.Edge,req.Overlap);
            if(v.Parts.Length>1)
            {
                var widthInfo=Wrap($"По ширине {check.AcrossMm:0.##} из {check.UsefulMm:0.##} мм · запас {check.SpareMm:0.##} мм"+
                    (check.Measured?" · по замеру":" · проверь ширину рулона"),check.Measured?Mint:Amber);
                string why="";
                if(check.PairShortfallMm is decimal gap && gap>0)
                {
                    string shortage=gap<1?"менее 1":gap==Math.Floor(gap)?gap.ToString("0"):$"около {gap:0}";
                    why=$"В этом повороте на двух полосах помещается {check.AcrossMm-gap:0.###} мм из {check.AcrossMm:0.###} мм.\n"+
                        "При выходе за поля возможны лишний лист или обрезка. Раскладка сохраняет весь чертёж.\n"+widthInfo.Text+"\n\n";
                    widthInfo.Text=$"Для двух полос не хватает {shortage} мм · расчёт на три"+(check.Measured?"":" · проверь замер");
                    widthInfo.Foreground=B(Amber);
                }
                detail.Children.Add(Hint(widthInfo,why+string.Join("\n\n",check.Cuts.Select(c=>c.Explain(true)))));
            }
            int i = 0;
            foreach (var part in v.Parts)
            {
                var label = Txt($"{++i}   {part.Device} · {req.Active.Single(x => x.Stock == part.Stock).WorkingWidth:0}", 13, i % 2 == 1 ? Accent : Mint, true);
                var cut = check.Cuts[i-1];
                var fill = Txt(cut.WidthLabel, 12, cut.WidthPercent >= 95 ? Mint : Soft, true);
                var line = Col("84,*,56,Auto", label, Txt($"{part.Start:N0} – {part.End:N0}", 12, Soft), fill, Txt($"{part.Width:N0} × {part.Length:N0}", 13, White, true));
                Hint(line, $"{req.Queue(part.Device)} · гнездо {part.SlotNumber?.ToString() ?? "авто"} · режим «{part.PaperMode}». Длина {part.Length:N2} мм.\n{cut.Explain(v.Parts.Length>1)}");
                detail.Children.Add(line);
            }
        }
        var summary = Stack(8, Rule(), Txt(manual ? "Стыки вручную" : pins.ContainsKey(active) ? "Вариант закреплён" : "Автоматический подбор", 14, Accent, true));
        if (v != null)
        {
            summary.Children.Add(Txt(v.Parts.Length == 1 ? $"Целый лист   ·   {v.Total / 1000:N3} м" : $"Полосы · {v.Parts.Length}   {(v.Rotated?"Горизонтальный":"Вертикальный")} стык {v.SeamMm:N0} мм", 13, v.SeamMm > 1700 ? Amber : White));
            if (sel.Select(x => x.Layout.Key).Distinct().Count() > 1)
                summary.Children.Add(Txt("По копиям   " + string.Join("   /   ", sel.GroupBy(x => x.Layout.Devices).Select(g => $"{g.Key} × {g.Count()}")) + "  ·  показана первая", 12, Amber));
            if (Layout.WiderHint(v,req) is string wider) summary.Children.Add(Wrap(wider,Accent));
            if (v.HitsStamp) summary.Children.Add(Txt("Стык задевает штамп", 13, Amber));
        }
        summary.Children.Add(Rule()); summary.Children.Add(Txt("Расход на весь тираж", 14, White, true));
        foreach (var u in result.Usage.Where(u => u.Cuts > 0))
        {
            var line = Col("102,*,Auto", Txt($"{u.Device}{(u.SlotNumber is int n ? $" №{n}" : "")} · {u.Width} мм", 12, Soft), Txt(result.Fits ? $"{u.Used / 1000:N3} м" : "—", 14, White, true),
                Txt(!result.Fits ? "—" : u.Remaining == null ? $"{u.Cuts} отр." : $"ост. {u.Remaining / 1000:N3} м", 12, Soft));
            summary.Children.Add(line);
        }
        if (result.Fits) summary.Children.Add(Row(7,
            Btn("Что подготовить", Preparation, "Список бумаги для загрузки по плоттерам.", "list"),
            Btn("Печать WOR", OpenMapRun, "Выбор полос и проверка в MapInfo. Отправка только после отдельного подтверждения.", "printer",true)));
        stats.Content = summary;
        var ttl = result.Fits ? $"{result.Sheets.Length} лист.   ×   {req.Copies} экз.     /     {result.Usage.Sum(t => t.Cuts)} отр.     /     {result.Usage.Sum(t => t.Used) / 1000:N3} пог. м" :
            "Тираж не размещён. Показаны варианты без учёта запасов.";
        bottom.Content = Col("*,Auto", Txt(ttl, 17, White, true), result.Fits ?
            result.StockConfirmed ? Pill("По заданным остаткам хватает") : Pill($"К подготовке  ·  {result.Prepare.Sum(n => n.NewRolls)} рул.", Amber, "#433320") :
            Pill("Проверьте условия", Amber, "#433320"));
        notice.Text = result.Warnings.Length > 0 ? string.Join("   ·   ", result.Warnings) : "Прогноз по заданным ширинам и остаткам. Загрузка рулонов не проверялась.";
        notice.Foreground = B(result.Fits && !result.SuggestHelper ? Soft : Amber); Hint(notice, notice.Text);
    }
    async void ShowCapacity()
    {
        var current = plan;
        if (current == null) return;
        notice.Text = "Проверяю остатки…";
        try
        {
            var result = await Task.Run(() => Layout.HowMany(current.Input, current.Sheets.Select(a => a.Sheet).ToArray()));
            if (current != plan) return;
            notice.Text = result.Summary; notice.Foreground = B(result.Sets >= current.Input.Copies ? Mint : Amber);
            Hint(notice, result.Summary + " Среди рассчитанных вариантов с учётом закреплённых стыков.");
        }
        catch (Exception ex) { if (current == plan) { notice.Text = ex.Message; notice.Foreground = B(Amber); Hint(notice, ex.Message); } }
    }
    async void ShowDrivers()
    {
        var page = Stack(14, Txt("Геометрия драйверов HP", 20, White, true),
            Txt("Только чтение. Рулоны в расчёте заданы вручную.", 14, Soft));
        var win = new Window
        {
            Title = "Проверка HP",
            Width = 720,
            Height = 615,
            Background = B(Ground),
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = Scroll(Space(page, 20))
        };
        var task = win.ShowDialog(this);
        try
        {
            var hp = devices.Where(d => d.Active && d.Name is "HP 7100 L" or "HP 7100 R").Select(d => d.Name).ToArray();
            if (hp.Length == 0) page.Children.Add(Wrap("Нет активных очередей HP 7100. Обновите список устройств."));
            var a1 = await Task.Run(() => hp.Select(n => Probe.Inspect(n)).ToArray());
            foreach (var probe in a1)
            {
                var limits = await Task.Run(probe.Widths);
                var card = Stack(7, Txt(probe.Name + "   ·   ширина печати, мм", 16, Accent, true),
                    Col("72,*,86,86,85,85", new[] { "Рулон", "Формат", "Лист", "Печать", "Слева", "Справа" }.Select(t => Txt(t, 12, Soft)).ToArray()));
                foreach (var w in limits)
                {
                    if (w.Error != null) { card.Children.Add(Wrap($"{w.RollMm} мм  ·  {w.Error}", Amber)); continue; }
                    card.Children.Add(Col("72,*,86,86,85,85", Txt(w.RollMm.ToString()), Txt(w.Form + (w.Landscape ? "  ·  90°" : "")), Txt($"{w.Physical:N0}"), Txt($"{Math.Floor(w.Printable!.Value):0}", 14, Mint, true), Txt($"{w.Left:N0}"), Txt($"{w.Right:N0}")));
                }
                card.Children.Add(Wrap("Ширина печати округлена вниз, лист и поля показаны приблизительно. Подача, фактическая ширина бумаги и перекос требуют проверки на рулоне. Рабочие ширины в плане сохранены."));
                page.Children.Add(Card(card));
            }
            var custom = await Task.Run(() => hp.Select(n => Probe.Inspect(n, new Form(256, "Проверка", 1067, 2237))).ToArray());
            foreach (var x in a1.Concat(custom))
            {
                var group = Stack(6, Txt(x.Name, 16, Accent, true));
                if (x.Error != null) group.Children.Add(Txt(x.Error, 14, Amber));
                else
                {
                    group.Children.Add(Txt($"Запрос {x.Requested!.Width} × {x.Requested.Height} мм   →   {x.Physical[0]} × {x.Physical[1]} мм   ·   " +
                        (x.Match ? "размер совпал" : "размер подменён"), 14, x.Match ? Mint : Amber, true));
                    group.Children.Add(Txt($"Печатная область {x.Printable[0]} × {x.Printable[1]} мм", 14));
                    if (x.Requested.Name == "A1")
                    {
                        group.Children.Add(Txt(string.Join("   /   ", x.Bins.Select(b => b.Name)), 13, Soft));
                        var forms = Txt(string.Join("   ·   ", x.Forms.Where(f => f.Id is >= 1000 and < 1100).Select(f => $"{f.Width} × {f.Height}")), 13, Soft);
                        forms.TextWrapping = TextWrapping.Wrap; group.Children.Add(forms);
                    }
                }
                page.Children.Add(Card(group));
            }
        }
        catch (Exception ex) { page.Children.Add(Txt(ex.Message, 14, Amber)); }
        await task;
    }
}
