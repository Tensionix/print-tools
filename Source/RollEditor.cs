using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using static Audion.Print.Ui;
namespace Audion.Print;

public sealed partial class PlannerWindow
{
    async Task<Roll?> EditRoll(Roll original, bool fresh, bool setup = false, string? queueName = null)
    {
        var dialog = new Window { Title = "Параметры рулона", Width = 535, SizeToContent = SizeToContent.Height, CanResize = false, Background = B(Ground), WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var length = Pick(["45", "30"], original.LengthM.ToString());
        var printer = Number(original.SettingM.ToString("0.###"));
        var actual = Pick(Roll.Papers, original.Paper);
        var driver = Pick(Roll.DriverPapers, original.DriverPaper ?? Roll.DriverPapers[0]);
        var remain = Number((original.LeftMm / 1000)?.ToString("0.###") ?? "");
        remain.PlaceholderText = "Неизвестен";
        var message = Wrap("");
        var badge = Txt("", 17, Accent, true);
        var ok = Btn(fresh ? "Установить новый" : "Применить", () => { }, "Для расчёта в Audion. Настройки устройства не изменяются.", "check", true);
        var queue = queueName ?? (original.Device == "L" ? leftName : rightName);
        bool hp = queue is "HP 7100 L" or "HP 7100 R";
        if (fresh) original = original.WithoutMeasurement();
        var measured = Number(original.MeasuredMm?.ToString("0") ?? "");
        measured.PlaceholderText = "Нет замера";
        var maximize = new CheckBox { Content = "Максимум", IsChecked = original.Maximize, MinHeight = 30 };
        var sensor = original.MeasuredMm;
        var margins = original.MarginsMm;
        var leftMargin=original.LeftMarginMm;
        var source = original.SlotNumber;
        var sampled = original.MeasuredAt;
        var detail = Wrap("");
        bool assigning = false;
        var picks = Stack(4);
        var poll = Btn("Считать HP", async () =>
        {
            picks.Children.Clear(); picks.Children.Add(Wrap("Запрашиваю ширину…"));
            try
            {
                var current = devices.FirstOrDefault(x => x.Name == queue && x.Active) ?? throw new IOException("Обнови список устройств.");
                var data = await HpMedia.Read(current);
                picks.Children.Clear();
                var matches = data.Where(x => Math.Abs(x.WidthMm - original.PhysicalWidth) < 25 && x.MaxMm != null);
                var preferred = HpMedia.Preferred(matches, original.PhysicalWidth,
                    (string)actual.SelectedItem!, original.WorkingWidth, 0);
                foreach (var reading in matches.OrderByDescending(x => x == preferred).ThenBy(x => x.Slot))
                {
                    var choose = Btn((reading == preferred ? "Рекомендуем  ·  " : "") + reading.Label, () =>
                    {
                        assigning = true;
                        if (source != reading.Slot) remain.Text = "";
                        margins = reading.MarginsMm!.Value; leftMargin=reading.LeftMarginMm; sensor = reading.WidthMm; source = reading.Slot; sampled = DateTime.Now;
                        measured.Text = reading.WidthMm.ToString("0");
                        maximize.IsEnabled = true; assigning = false; picks.Children.Clear(); Update();
                    }, $"{reading.Paper}. Первым предлагаем подходящий рулон с наибольшим известным остатком. Переносится только ширина. При смене гнезда укажи остаток заново.");
                    picks.Children.Add(choose);
                }
                if (picks.Children.Count == 0) picks.Children.Add(Wrap("Согласованного замера для этой ширины нет.", Amber));
            }
            catch (Exception e) { picks.Children.Clear(); picks.Children.Add(Wrap(e.Message, Amber)); }
        }, "Показать текущие гнёзда по данным плоттера и SNMP. Выбери одно для расчёта.");
        var widthControls = Stack(6, Col("*,115,8,Auto", Txt("Замер ширины, мм", 14), measured, new Border(), poll),
            picks, Col("125,*", maximize, detail));
        widthControls.IsVisible = hp;
        Roll Read()
        {
            var result = original with
            {
                MeasuredMm = hp ? sensor : null,
                MarginsMm = margins, LeftMarginMm=leftMargin,
                SlotNumber = hp ? source : null,
                MeasuredAt = hp ? sampled : null,
                Maximize = hp && maximize.IsChecked == true,
                LengthM = length.SelectedIndex == 1 ? 30 : 45,
                PrinterM = Program.Number(printer.Text ?? ""),
                Paper = (string)actual.SelectedItem!,
                DriverPaper = driver.SelectedIndex == 0 ? null : (string)driver.SelectedItem!,
                LeftMm = setup || fresh || string.IsNullOrWhiteSpace(remain.Text) ? null : Program.Number(remain.Text) * 1000
            };
            if (hp && !string.IsNullOrWhiteSpace(measured.Text) && sensor == null) throw new FormatException();
            result.Validate();
            return fresh ? result with { LeftMm = result.Limit, Enabled = true } : result;
        }
        void Update()
        {
            try
            {
                var result = Read();
                detail.Text = (source == null ? "" : $"№ {source} · {sampled:HH:mm} · ") + $"Печать {result.WorkingWidth:0} мм" + (sensor == null ? "  ·  без замера" : $"  ·  предел {result.WidthLimit:0} мм");
                detail.Text += $"  ·  две полосы встык до {2*result.WorkingWidth:0} мм";
                Hint(detail,"Две одинаковые полосы, без нахлёста и дополнительных полей. После перезагрузки рулона повтори замер.");
                badge.Text = $"{result.LengthLabel}   ·   доступно до {result.Limit / 1000:0.###} м";
                bool clipped = result.SettingM > result.LengthM || result.LeftMm > result.Limit;
                bool glossy = result.Paper == "Глянцевая фотобумага" && result.LengthM == 45;
                message.Foreground = B(clipped || glossy ? Amber : Soft);
                message.Text = (glossy ? "Проверь, не 30 м ли в глянцевом рулоне. " : "") + (clipped ? "Указано больше рабочего запаса. " : "") + (result.LengthM == 45 ? "Последние 2 м оставляем в резерве. " : "") +
                    (result.DriverPaper == null ? "Тип в драйвере соответствует бумаге на рулоне." : "Стоимость и подготовка считаются по бумаге на рулоне.");
                ok.IsEnabled = true;
            }
            catch (Exception) { detail.Text = "Проверь замер"; badge.Text = "Проверь параметры рулона"; message.Foreground = B(Amber); message.Text = "Укажи положительную длину в настройках. Остаток не может превышать реальную длину рулона."; ok.IsEnabled = false; }
        }
        measured.PropertyChanged += (_, e) =>
        {
            if (e.Property != TextBox.TextProperty || assigning) return;
            source = null; sampled = null; sensor = null; margins = 10.08m; leftMargin=null;
            if (decimal.TryParse(measured.Text?.Replace('.', ','), out var value)) { sensor = value; sampled = DateTime.Now; }
            if (sensor == null) maximize.IsChecked = false;
            maximize.IsEnabled = sensor != null; Update();
        };
        maximize.IsEnabled = sensor != null;
        maximize.IsCheckedChanged += (_, _) => Update();
        Hint(maximize, "Расчётная ширина по замеру и стандартным полям HP. Перед печатью проверь формат и повтори замер при перестановке рулона.");
        length.SelectionChanged += (_, _) => { printer.Text = length.SelectedIndex == 1 ? "30" : "43"; remain.Text = ""; Update(); };
        actual.SelectionChanged += (_, _) => { picks.Children.Clear(); remain.Text = ""; Update(); };
        driver.SelectionChanged += (_, _) => { picks.Children.Clear(); Update(); };
        foreach (var entry in new[] { printer, remain }) entry.PropertyChanged += (_, e) => { if (e.Property == TextBox.TextProperty) Update(); };
        ok.Click += (_, _) => dialog.Close(Read());
        var stockRow = Col("*,135", Txt("Доступный остаток, м", 14), remain); stockRow.IsVisible = !setup && !fresh;
        var body = Stack(11, Txt($"{original.Device}  ·  рулон {original.PhysicalWidth} мм  ·  база {original.Width} мм", 19, White, true), widthControls,
            Col("*,135", Txt("Фактическая длина, м", 14), length),
            Col("*,135", Txt("В настройках плоттера, м", 14), printer), stockRow,
            Card(Stack(6, badge, message)), Txt("Бумага на рулоне", 14, White, true), actual,
            Txt("Тип бумаги в драйвере", 14, White, true), driver,
            Wrap("Можно выбрать матовую фотобумагу для более медленной печати. Параметры сохраняются в расчёте."),
            Row(9, ok, Btn("Отмена", () => dialog.Close(), "Оставить всё как было.")));
        dialog.MaxHeight = 710; dialog.Content = Scroll(Space(body, 20));
        Update(); return await dialog.ShowDialog<Roll?>(this);
    }
    async void ChangeRoll(Slot slot, bool fresh, HpMedia? reading = null, DateTime? observed = null)
    {
        var current = slot.Roll with { Paper = (string)slot.Paper.SelectedItem!, LeftMm = decimal.TryParse(slot.Stock.Text?.Replace('.', ','), out var m) ? m * 1000 : null };
        if (reading is { MarginsMm: decimal margin, Precise: true })
        {
            current = current with
            {
                SlotNumber = reading.Slot,
                MeasuredMm = reading.WidthMm,
                MeasuredAt = observed,
                MarginsMm = margin, LeftMarginMm=reading.LeftMarginMm,
                LeftMm = current.SlotNumber == reading.Slot ? current.LeftMm : null
            };
        }
        var result = await EditRoll(current, fresh);
        if (result == null) return;
        loading = true;
        slot.Roll = result;
        slot.Paper.SelectedItem = result.Paper;
        slot.Stock.Text = (result.LeftMm / 1000)?.ToString("0.###") ?? "";
        if (fresh || reading != null) slot.On.IsChecked = true;
        pins.Clear(); loading = false; Rebuild();
    }
}