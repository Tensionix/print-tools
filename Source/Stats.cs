using Avalonia;
using Avalonia.Input.Platform;
using Avalonia.Controls;
using Avalonia.Layout;
using System.Globalization;
using static Audion.Print.Ui;

namespace Audion.Print;

public sealed partial class PlannerWindow
{
    static string Prices => Path.Combine(Program.Local, "prices.json");
    Dictionary<string, Rate> rates = new();
    void LoadRates(Request r)
    {
        rates = JournalReport.Rates(r.Expenses);
    }
    static string Dec(decimal? value) => value?.ToString("0.######") ?? "";
    static decimal? Money(TextBox field) => string.IsNullOrWhiteSpace(field.Text) ? null : Program.Number(field.Text);
    static Control Metric(string name, string value) => Card(Stack(3, Txt(name, 12, Soft), Txt(value, 19, Accent, true)), Ui.Panel, 12);
    static Control Figures(Usage[] rolls, decimal total, bool partial)
    {
        return Col("*,10,*,10,*,10,*", Metric("Подача", $"{rolls.Sum(x => x.Used) / 1000:N3} м"), new Border(),
            Metric("Площадь бумаги", $"{rolls.Sum(x => x.AreaM2):N2} м²"), new Border(),
            Metric("Отрезы", rolls.Sum(x => x.Cuts).ToString()), new Border(),
            Metric(partial ? "По известным ценам" : "Расходники", partial && total == 0 ? "—" : $"{total:N2} ₽"));
    }
    static Control RollTable(Usage[] rolls)
    {
        var grid = Stack(8, Txt("Расход бумаги по рабочей ширине", 16, White, true),
            Col("*,*,*,*", new[] { "Рулон", "Среднее", "Отрезы", "Всего" }.Select(t => Txt(t, 12, Soft)).ToArray()));
        foreach (int width in new[] { 595, 900, 1050 })
        {
            var group = rolls.Where(u => u.Width == width);
            int n = group.Sum(x => x.Cuts);
            decimal m = group.Sum(x => x.Used) / 1000;
            grid.Children.Add(Col("*,*,*,*", Txt(width + " мм", 14, Accent, true),
                Txt(n == 0 ? "—" : Math.Round(m / n, 1, MidpointRounding.AwayFromZero).ToString("N1") + " м"),
                Txt(n.ToString()), Txt($"{m:N3} м")));
        }
        return Card(grid);
    }

    void ShowStats()
    {
        var p = plan;
        var top = Col("*,Auto", Row(12, Icon("bar-chart"), Txt("Статистика", 20, White, true), Pill("Текущий расчёт", Accent, "#153953")),
            Row(8,Btn("Мои отправки",()=>History(true),"Найти документ по пути и дате отправки.","list"),
                Btn("Журнал за период",()=>History(), "Планы и подтверждённый расход.", "calendar-range")));
        if (!InLayout || p == null || !p.Fits)
        {
            pages.Content = Stack(14, top, Wrap(InLayout ? "Сначала проверьте раскладку." :
                "Черновик не списывает бумагу. Для просмотра прошлых заданий открой журнал за период.", Amber));
            return;
        }
        var figures = new ContentControl();
        var note = Wrap("");
        const string columns = "*,98,8,96,8,106,12,98";
        var rows = Stack(9, Txt("Стоимость расходников", 17, White, true), Wrap("Вводите цену упаковки и её объём в тех же единицах, что и расход. Цена рулона 45 м распределяется на 43 рабочих метра, рулона 30 м — на 30. Учитывается фактический тип бумаги."),
            Col(columns, Txt("Материал", 12, Soft), Txt("Расход", 12, Soft), new Border(), Txt("В упаковке", 12, Soft), new Border(), Txt("Цена, ₽", 12, Soft), new Border(), Txt("Сумма, ₽", 12, Soft)));
        var fields = new List<(Charge item, TextBox amount, TextBox pack, TextBox price, TextBlock sum)>();
        bool ok = false;
        void Calc()
        {
            if (tab != 1) return;
            try
            {
                var edit = new Dictionary<string, Rate>(rates);
                foreach (var row in fields)
                    edit[row.item.Key] = new(Money(row.price), Money(row.pack) ?? throw new ArgumentException("Укажите объём упаковки."), row.item.Manual ? Money(row.amount) : null);
                var cost = Materials.EstimateFor(p.Usage, edit);
                for (int i = 0; i < cost.Items.Length; i++) fields[i].sum.Text = cost.Items[i].Sum?.ToString("N2") ?? "—";
                figures.Content = Figures(p.Usage, cost.Known, cost.Missing > 0);
                note.Text = cost.Missing > 0 ? $"Частичная сумма. Не заполнено строк: {cost.Missing}. Для неиспользованных позиций укажите 0." : $"На комплект {cost.Known / p.Input.Copies:N2} ₽. Работа и прочие издержки учитываются только при ручном вводе.";
                note.Foreground = B(cost.Missing > 0 ? Amber : Mint);
                rates = edit; plan = p with { Input = p.Input with { Expenses = edit } }; save.IsEnabled = ok = true;
            }
            catch (Exception ex)
            {
                figures.Content = null; note.Text = ex.Message; note.Foreground = B(Amber); save.IsEnabled = ok = false;
                foreach (var r in fields) r.sum.Text = "—";
            }
        }
        foreach (var item in Materials.EstimateFor(p.Usage, rates).Items)
        {
            var amount = Number(Dec(item.Amount)); amount.IsReadOnly = !item.Manual;
            var pack = Number(Dec(item.Pack)); pack.IsReadOnly = !item.Manual;
            var price = Number(Dec(item.Price)); var sum = Txt("—", 14, Mint, true);
            var name = Wrap($"{item.Name} · {item.Unit}", White);
            rows.Children.Add(Col(columns, Hint(name, name.Text!), amount, new Border(), pack, new Border(), price, new Border(), sum));
            fields.Add((item, amount, pack, price, sum));
            foreach (var field in new[] { amount, pack, price })
            {
                field.PlaceholderText = "—";
                if (field.IsReadOnly) field.Foreground = B(Soft);
                field.PropertyChanged += (_, e) => { if (e.Property == TextBox.TextProperty) Calc(); };
            }
        }
        var action = Wrap("");
        var project = Number(Path.GetFileName(Path.GetDirectoryName(p.Sheets[0].Sheet.File)) ?? "Тираж");
        var recorded = new HashSet<bool>();
        async void Add(bool actual)
        {
            if (!ok || plan == null) return;
            if (recorded.Contains(actual)) { action.Text = "Эта запись уже добавлена за текущий просмотр."; return; }
            if (string.IsNullOrWhiteSpace(project.Text)) { action.Text = "Укажите название проекта."; return; }
            var entry = new LogEntry(DateTime.Now, project.Text, p.Usage, plan.Estimate!, p.Input.Copies, actual, RecordedLayout.Capture(plan));
            if (actual && !await Confirm("Подтверждение расхода", "Подтверждаешь, что тираж выполнен, а длины и ручные значения соответствуют расходу? Если они отличаются, запись не добавляй.")) return;
            try
            {
                Materials.Save(Path.Combine(Materials.Store, Guid.NewGuid().ToString("N") + ".json"), entry);
                recorded.Add(actual); action.Text = actual ? "Расход подтверждён вручную." : "План записан. Фактический расход не изменился.";
            }
            catch (Exception ex) { action.Text = ex.Message; }
        }
        rows.Children.Add(note);
        rows.Children.Add(Btn("Сохранить цены", () =>
        {
            if (!ok) return;
            try { Materials.Save(Prices, rates.ToDictionary(x => x.Key, x => x.Value with { Quantity = null })); action.Text = "Цены и объёмы упаковок сохранены локально."; }
            catch (Exception ex) { action.Text = ex.Message; }
        }, "Сохранить тарифы для следующих расчётов. Количества не переносятся.", "save"));
        rows.Children.Add(Wrap("Чернила, тонер и офисные листы вводятся на весь тираж. Уровни картриджей не измеряют расход отдельного документа."));
        var journal = Card(Stack(10, Txt("Добавить в журнал", 16, White, true), project,
            Row(9, Btn("Записать план", () => Add(false), "Сохранить прогноз без списания.", "plus"),
                Btn("Подтвердить расход", () => Add(true), "Внести расчёт как вручную подтверждённый факт.", "check")), action));
        var needs = Stack(7, Txt("Подготовить", 16, White, true));
        foreach (var x in p.Prepare) needs.Children.Add(Wrap(x.Message, Soft));
        pages.Content = Scroll(Stack(12, top, figures, Col("1.35*,12,*", Card(rows), new Border(), Stack(10, RollTable(p.Usage), journal, Card(needs)))));
        Calc();
    }

    Control SubmissionCard(JournalReport.Submission job,string filter)
    {
        var group=Stack(7);
        var details=Stack(7);
        var sources=job.Sources.OrderByDescending(f=>f.Path.Contains(filter.Trim(),StringComparison.OrdinalIgnoreCase)).ThenByDescending(f=>f.Selected>0).ToArray();
        var ids=string.Join(", ",job.Jobs.Select(n=>"№ "+n));
        if(job.Active!=null)ids+="  ·  проверь № "+job.Active;
        var name=sources.FirstOrDefault()?.Path;
        var title=name==null?"Путь не записан":Path.GetFileName(name)+(sources.Length>1?$"   +{sources.Length-1}":"");
        var heading=Wrap(title,White);
        heading.FontSize=16;heading.FontWeight=Avalonia.Media.FontWeight.SemiBold;
        group.Children.Add(Col("*,Auto",heading,Txt($"{job.Copies} экз.",14,Accent,true)));
        if(name!=null)group.Children.Add(new SelectableTextBlock{ContextMenu=HistoryMenu(job,name),Text=name,TextWrapping=Avalonia.Media.TextWrapping.Wrap,Foreground=B(Accent),FontSize=13});
        if(sources.FirstOrDefault()?.Recovered==true)group.Children.Add(Wrap("Путь восстановлен по контрольной сумме рабочего набора.",Amber));
        group.Children.Add(Wrap($"{job.At:dd.MM.yyyy HH:mm}   ·   {job.Device}   ·   {job.Format}",White));
        if(job.MapJob is {} map)
        {
            group.Children.Add(Wrap($"{(job.RepeatOf==null?"":"Допечатка · ")}Отчёт {map.Report} · исходный экз. {map.Copy} · полоса {map.Part} из {map.Count}",Mint));
            if(!job.CanRepeatStrip)group.Children.Add(Wrap(map.WindowsJob is >0
                ?"Нет параметров полосы. Используй сохранённую раскладку."
                :"Передача не подтверждена. Проверь очередь и бумагу.",Amber));
        }
        if(job.OnlySide is int n)group.Children.Add(Wrap($"Допечатка · только часть № {n+1}",Mint));
        var amount=job.Pages is long pages?$"   ·   по плану {pages} стр. с копиями   ·   {job.Sheets} лист.":"";
        if(job.SentSides is long sides)amount+=$"   ·   передано сторон {sides}";
        group.Children.Add(Wrap($"{job.Files} док.{amount}   ·   {job.State}  {ids}",job.Active!=null?Amber:Soft));
        if(job.PlannedRollMm is long mm)group.Children.Add(Wrap($"Рулон   ·   по плану {mm/1000m:0.###} м с полями"));
        details.Children.Add(Wrap(string.Join("   ·   ",new[]{job.Description??job.Paper?.Description,job.Driver,job.Profile}.Where(x=>!string.IsNullOrWhiteSpace(x)))));
        if(sources.Length>0)
        {
            Button copy=null!;
            copy=Btn("Скопировать пути",()=>CopySources(sources),"Скопировать исходные пути по одному на строку.");
            async void CopySources(JournalReport.Origin[] files)
            {
                try
                {
                    if(Clipboard==null)throw new IOException();
                    await Clipboard.SetTextAsync(string.Join(Environment.NewLine,files.Select(f=>f.Path)));
                    copy.Content=Txt("Скопировано",13,Mint);
                }
                catch(Exception){copy.Content=Txt("Буфер недоступен",13,Amber);}
            }
            details.Children.Add(copy);
        }
        foreach(var f in sources)
        {
            details.Children.Add(new SelectableTextBlock{ContextMenu=HistoryMenu(job,f.Path),Text=f.Path,TextWrapping=Avalonia.Media.TextWrapping.Wrap,Foreground=B(White),FontSize=13});
            if(f.OfficeDetail!=null && f.Selected!=0)details.Children.Add(Wrap(f.OfficeDetail,Accent));
            if(f.Selected==0)details.Children.Add(Wrap("Исходник комплекта, в допечатку не входил."));
            else if(f.Range!=null)details.Children.Add(Wrap(job.Format=="MapInfo"?f.Range:$"Страницы {f.Range}   ·   выбрано {f.Selected} из {f.OriginalPages}"));

        }
        if(job.Settings!=null)
            foreach(var setting in job.Settings.Where(x=>!string.IsNullOrWhiteSpace(x.Value)))
                details.Children.Add(Wrap(setting.Key+"   ·   "+setting.Value));
        details.Children.Add(Wrap("Код записи   ·   "+job.Id));
        group.Children.Add(new Expander{Header=Txt("Пути и параметры",14,Accent,true),Content=details,
            HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Stretch});
        var card=Card(group);
        if(sources.Length>0)card.ContextMenu=HistoryMenu(job);
        return card;
    }

    void History(bool own=false)
    {
        var today = DateTime.Today;
        var from = new CalendarDatePicker { SelectedDate = own?today:today.AddDays(1 - today.Day), Width = 158 };
        var until = new CalendarDatePicker { SelectedDate = today, Width = 158 };
        var kind = Pick(["Планы", "Подтверждено вручную", "Отправки Print Tools"], "Планы"); kind.Width = 226;
        if(own || Program.HistoryShot) kind.SelectedIndex=2;
        var search=new TextBox{PlaceholderText="Файл, папка, устройство, профиль или код записи",MinHeight=34};
        JournalReport.Submission[]? snapshot=null;
        var quick=Btn("Позавчера",()=>{from.SelectedDate=until.SelectedDate=today.AddDays(-2);},"Показать отправки за позавчерашний день.");
        var tools=Col("*,10,Auto",search,new Border(),quick);
        var items = Stack(12);
        void Refresh()
        {
            items.Children.Clear();
            try
            {
                if (from.SelectedDate == null || until.SelectedDate == null) throw new ArgumentException("Укажите обе даты.");
                tools.IsVisible=kind.SelectedIndex==2;
                if(kind.SelectedIndex==2)
                {
                    if(from.SelectedDate.Value.Date>until.SelectedDate.Value.Date)throw new ArgumentException("Проверь порядок дат.");
                    snapshot??=JournalReport.History(DateTime.MinValue,DateTime.MaxValue);
                    var log=snapshot.Where(j=>j.At.Date>=from.SelectedDate.Value.Date && j.At.Date<=until.SelectedDate.Value.Date &&
                        j.Matches(search.Text??"")).ToArray();
                    items.Children.Add(Wrap($"Собственные отправки Print Tools   ·   записей {log.Length}   ·   передано в Windows заданий {log.Sum(j=>j.Jobs.Length)}. Правый клик по записи — допечатка. Расход подтверждается отдельно."));
                    foreach(var job in log)items.Children.Add(SubmissionCard(job,search.Text??""));
                    var recorded=Materials.Period(JournalReport.Read(),from.SelectedDate.Value,until.SelectedDate.Value,true)
                        .Where(e=>e.Layout!=null && (e.Project.Contains(search.Text??"",StringComparison.OrdinalIgnoreCase) ||
                            e.Layout.Sheets.Any(s=>s.File.Contains(search.Text??"",StringComparison.OrdinalIgnoreCase)))).ToArray();
                    if(recorded.Length>0)items.Children.Add(Txt("MapInfo · подтверждено вручную",16,White,true));
                    foreach(var entry in recorded)
                    {
                        var layout=entry.Layout!;
                        var paths=layout.Sheets.Select(s=>s.File).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                        var line=Card(Stack(6,Wrap($"{entry.Date:dd.MM.yyyy HH:mm}   ·   {entry.Project}",White),
                            Wrap(string.Join(Environment.NewLine,paths),Accent),
                            Btn("Выбрать полосу…",()=>RecordedSheets(entry),"Сохранённые размеры и положение стыков.")));
                        var menu=line.ContextMenu=new ContextMenu();
                        menu.Items.Add(JobAction("Выбрать полосу для допечатки…",()=>{RecordedSheets(entry);return Task.CompletedTask;}));
                        FileActions(menu,paths,null,"MapInfo");
                        items.Children.Add(line);
                    }
                    if(log.Length==0 && recorded.Length==0)items.Children.Add(Wrap("Нет совпадений. Проверь даты и строку поиска."));
                    return;
                }
                var all = Materials.Period(JournalReport.Read(),
                    from.SelectedDate.Value, until.SelectedDate.Value, kind.SelectedIndex == 1);
                if (all.Length == 0) { items.Children.Add(Card(Wrap("Записей за период пока нет. Добавляйте планы или подтверждённый расход из текущего расчёта."))); return; }
                var rolls = all.SelectMany(a => a.Rolls).ToArray();
                items.Children.Add(Figures(rolls, all.Sum(a => a.Cost.Known), all.Any(a => a.Cost.Missing > 0)));
                var extra = Stack(9, Txt("Расход за период", 16, White, true));
                foreach (var group in all.SelectMany(a => a.Cost.Items).Where(x => x.Manual).GroupBy(x => x.Key))
                {
                    var first = group.First();
                    extra.Children.Add(Col("*,Auto", Txt(first.Name), Txt(group.All(t => t.Amount == null) ? "—" : $"{group.Sum(t => t.Amount):N2} {first.Unit}" + (group.Any(t => t.Amount == null) ? " · частично" : ""), 13, Accent)));
                }
                items.Children.Add(Col("*,12,*", RollTable(rolls), new Border(), Card(extra)));
                foreach (var entry in all)
                {
                    var open = Btn("Раскладка", () => RecordedSheets(entry), "Ширина каждой полосы, стыки, рулоны и схема из сохранённого расчёта.", "split");
                    open.IsVisible = entry.Layout != null;
                    items.Children.Add(Card(Col("165,*,95,180,Auto", Txt(entry.Date.ToString("dd.MM.yyyy HH:mm"), 13, Soft), Txt(entry.Project), Txt(entry.Copies + " экз."),
                    Txt($"{entry.Cost.Known:N2} ₽" + (entry.Cost.Missing > 0 ? " · частично" : ""), 14, Accent, true), open)));
                }
            }
            catch (Exception e) { items.Children.Add(Wrap(e.Message, Amber)); }
        }
        search.TextChanged+=(_,_)=>Refresh();
        from.SelectedDateChanged += (_, _) => Refresh(); until.SelectedDateChanged += (_, _) => Refresh(); kind.SelectionChanged += (_, _) => Refresh();
        pages.Content = Scroll(Stack(14, Col("*,Auto", Txt("Журнал · период включительно", 19, White, true), Btn("К расчёту", ShowStats, "Текущий тираж", "arrow-left")),
            Row(9, Txt("С"), from, Txt("по"), until, kind, Btn("Сегодня", () => { from.SelectedDate = until.SelectedDate = today; Refresh(); }, "Показать сегодняшний день")),
            tools,Wrap("Суммы сохранены по ценам на дату записи. Очередь Windows не пополняет журнал автоматически."), items));
        Refresh();
    }

    async void RecordedSheets(LogEntry entry)
    {
        if (entry.Layout is not { } saved || saved.Selected.Length == 0) return;
        var preview = new Preview { Input = saved.Input, ReadOnly = true };
        var picker = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        var details = Stack(6);
        var win = new Window
        {
            Title = entry.Project + " · раскладка из журнала",
            Width = 940,
            Height = 740,
            MinWidth = 650,
            MinHeight = 530,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = B(Ground)
        };
        Avalonia.Media.Imaging.Bitmap? bitmap = null;
        win.Closed += (_, _) => bitmap?.Dispose();
        picker.ItemsSource = saved.Selected.Select(x =>
        {
            var sheet = saved.Sheets.FirstOrDefault(s => s.Id == x.Id);
            return $"{sheet?.Name} · лист {sheet?.Layout} · экземпляр {x.Copy} · {x.Layout.Devices}";
        }).ToArray();
        picker.SelectionChanged += (_, _) =>
        {
            if (picker.SelectedIndex < 0) return;
            details.Children.Clear();
            var item = saved.Selected[picker.SelectedIndex];
            var sheet = saved.Sheets.FirstOrDefault(x => x.Id == item.Id);
            var v = item.Layout;
            preview.Sheet = sheet; preview.Variant = v;
            preview.Photo = null; bitmap?.Dispose(); bitmap = null;
            if (sheet is { Layout: 1, Sha256.Length: 64 } && sheet.Sha256.All(Uri.IsHexDigit))
            {
                var file = Path.Combine(Program.Local, sheet.Sha256 + ".png");
                try { if (File.Exists(file)) bitmap = new Avalonia.Media.Imaging.Bitmap(file); } catch (Exception) { bitmap = null; }
            }
            preview.Photo = bitmap; preview.InvalidateVisual();
            details.Children.Add(Wrap((bitmap == null ? "Схема" : "Локальное превью") + $" · поворот {(v.Rotated ? 90 : 0)}° · масштаб {v.Scale * 100:0.##}% · нахлёст {saved.Input.Overlap} мм · сбоку {saved.Input.Edge} мм · подача {saved.Input.Feed} мм"));
            preview.Highlight=-1;
            if(sheet==null)return;
            details.Children.Add(Wrap(sheet.File,Accent));
            var result=Wrap("Выбери полосу по номеру. «Допечатать…» откроет проверку одной полосы с исходным нахлёстом.");
            details.Children.Add(result);
            int i = 0;
            foreach (var part in v.Parts)
            {
                var stock = saved.Input.Active.FirstOrDefault(x => x.Stock == part.Stock) ?? saved.Input.Rolls.FirstOrDefault(x => x.Id == part.Stock);
                i++;
                var line = Wrap($"{saved.Input.Queue(part.Device)}  ·  рулон {Roll.Physical(part.Roll)} мм" + (stock?.SlotNumber is int slot ? $" № {slot}" : "") +
                   $"  ·  {part.Width:0} × {part.Length:0} мм  ·  от {part.Start:0} до {part.End:0} мм  ·  {stock?.Paper}", White);
                var fragment=RepairPart.From(sheet,v,i-1);
                var region=fragment.Region;
                string note=$"{fragment.Title} · № {fragment.Index+1} · границы на исходном листе, мм   X {region.X:0.##} – {region.Right:0.##}   Y {region.Y:0.##} – {region.Bottom:0.##}";
                void SelectPart(){preview.Highlight=fragment.Index;preview.InvalidateVisual();result.Text=note;}
                async void SavePart()
                {
                    SelectPart();
                    try
                    {
                        await RepairPart.CheckOriginal(sheet);
                        var name=Path.Combine(Program.Local,"repair-plans",Guid.NewGuid().ToString("N")+".json");
                        Materials.Save(name,new {calculationOnly=true,source=sheet.File,sheet.Sha256,sheet.Layout,part=fragment,
                            v.Scale,v.Rotated,copies=1,device=saved.Input.Queue(part.Device),stock,
                            saved.Input.Edge,saved.Input.Feed,saved.Input.Overlap},compact:true);
                        result.Text=note+"\nПлан без печати сохранён · "+name;
                    }
                    catch(Exception e){result.Text=e.Message;}
                }
                Button repeat=null!;
                repeat=Btn("Допечатать…",PreparePart,"Открыть проверку одной полосы в масштабе 100%. Отправка подтверждается отдельно.");
                async void PreparePart()
                {
                    SelectPart();
                    repeat.IsEnabled=false;
                    try
                    {
                        var job=await Task.Run(()=>MapRepeat.From(entry,item,fragment.Index));
                        if(win.IsVisible && saved.Selected.ElementAtOrDefault(picker.SelectedIndex)==item)
                            await ReviewMapStrips(win,[job]);
                    }
                    catch(Exception e){result.Text=e.Message;}
                    finally {repeat.IsEnabled=true;}
                }
                details.Children.Add(Col("130,*,Auto,Auto",Btn($"{fragment.Index+1}. {fragment.Title}",SelectPart,note),
                    Hint(line,$"Режим бумаги «{part.PaperMode ?? stock?.EffectivePaper}»."),
                    Btn("Сохранить план",SavePart,"Сверить исходный WOR и сохранить только эту полосу в Local. Без отправки на принтер."),repeat));
            }
        };
        picker.SelectedIndex = 0;
        win.Content = Space(Rows("48,*,10,235", picker, preview, new Border(), Scroll(details)), 16);
        await win.ShowDialog(this);
    }

    async Task<bool> Confirm(string caption, string text)
    {
        var win = new Window
        {
            Title = caption,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = 485,
            CanResize = false,
            SizeToContent = SizeToContent.Height,
            Background = B(Ground)
        };
        win.Content = Space(Stack(16, Wrap(text, White), Row(9,
            Btn("Отмена", () => win.Close(false), "Отменить"), Btn("Подтвердить", () => win.Close(true), "Выполнить действие", "check", true))), 20);
        return await win.ShowDialog<bool>(this);
    }
}
