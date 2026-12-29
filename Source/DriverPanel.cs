using Avalonia.Controls;
using Avalonia.Layout;
using static Audion.Print.Ui;
namespace Audion.Print;

public sealed partial class PlannerWindow
{
    readonly Dictionary<string, string> pickedPresets = [];
    bool editingDriver;
    Control DriverPanel(QueueInfo d, bool isDefault)
    {
        var driver = new DriverProfiles(d);
        var status = Wrap("");
        status.IsVisible = false;
        var buttons = Row(7);
        var root = Stack(8, buttons);
        async void Run(Func<Task> action)
        {
            if (editingDriver) return;
            editingDriver = true;
            try
            {
                status.IsVisible = true; status.Foreground = B(Soft); status.Text = "Проверяю доступность…";
                await driver.CheckQueue();
                status.Text = "";
                await action();
            }
            catch (Exception e) { status.Text = e.Message; status.Foreground = B(Amber); }
            finally { editingDriver = false; status.IsVisible = !string.IsNullOrEmpty(status.Text); }
        }
        buttons.Children.Add(Btn("Свойства принтера", () => Run(() =>
        {
            Probe.ShowProperties(this.TryGetPlatformHandle()?.Handle ?? 0, d.Name);
            Avalonia.Threading.Dispatcher.UIThread.Post(RefreshQueues); return Task.CompletedTask;
        }), "Открыть системное окно свойств Windows. Изменения в этом окне применяет Windows.", "sliders"));
        if (!isDefault) buttons.Children.Add(Btn("Сделать основным", () => ChangeDefault(d), "После подтверждения назначить принтером по умолчанию в Windows.", "printer-check"));
        var preset = Pick([], "");
        var defaultLabel = Wrap("");
        var actions = new WrapPanel();
        void Update(string? select = null)
        {
            var book = driver.Read();
            var names = book.Presets.Keys.Order().ToArray();
            preset.ItemsSource = names;
            preset.SelectedItem = select ?? pickedPresets.GetValueOrDefault(d.Name) ?? book.Preferred ?? names.FirstOrDefault();
            preset.IsVisible = names.Length > 0;
            defaultLabel.Text = "В Audion по умолчанию   ·   " + (book.Preferred ?? "как в Windows");
            actions.Children.Clear(); actions.IsVisible = names.Length > 0 || book.Previous != null;
            if (names.Length > 0)
            {
                actions.Children.Add(Btn("По умолчанию в Audion", () => Run(() =>
                {
                    var choice = preset.SelectedItem as string;
                    if (choice == null) return Task.CompletedTask;
                    driver.Write(driver.Read().Prefer(choice)); Update(choice); return Task.CompletedTask;
                }), "Запомнить выбранный пресет для очереди в Audion. Параметры Windows сохраняются.", "check"));
                actions.Children.Add(Btn("Применить в Windows", () => Use(false), "Установить настройки для твоей учётной записи до возврата прежних.", "printer"));
            }
            if (book.Preferred != null) actions.Children.Add(Btn("Как в Windows", () => Run(() =>
            {
                driver.Write(driver.Read().Prefer(null)); Update(); return Task.CompletedTask;
            }), "Снять выбор по умолчанию в Audion. Настройки Windows сохраняются."));
            if (book.Previous != null) actions.Children.Add(Btn("Вернуть прежние", () => Use(true), "Вернуть значения до первого применения пресета в Windows.", "history"));
            foreach (var action in actions.Children) action.Margin = new Avalonia.Thickness(0, 0, 6, 4);
        }
        void Use(bool restore) => Run(async () =>
        {
            string? name = restore ? null : preset.SelectedItem as string;
            if (!restore && name == null) return;
            bool adjusted = await Task.Run(() => driver.Adjusted(name));
            var warning = adjusted ? " Драйвер скорректировал данные пресета. Совпадение всех параметров не подтверждено." : "";
            var what = restore ? "Вернуть прежние параметры" : "Установить «" + name + "»";
            if (!await Confirm("Настройки печати Windows", what + " для " + d.Name + "?" + warning + " Это затронет твои новые задания из других программ. Уже открытые документы могут сохранить собственные настройки.")) { return; }
            await driver.CheckQueue();
            status.Text = "Применяю…";
            var ok = await Task.Run(() => driver.Apply(name));
            Update(name);
            status.Text = ok ? "Windows подтвердила параметры." : "Драйвер изменил или не подтвердил часть параметров. Проверь настройки перед печатью.";
        });
        void Edit(bool create) => Run(async () =>
        {
            var book = driver.Read();
            var from = create ? null : preset.SelectedItem as string;
            var mode = driver.Edit(this.TryGetPlatformHandle()?.Handle ?? 0, from == null ? null : book.Presets[from]);
            if (mode == null) return;
            var title = new TextBox { Text = from, PlaceholderText = "Например, Элитный", MaxLength = 70 };
            var win = new Window
            {
                Title = "Пресет Audion",
                Width = 460,
                CanResize = false,
                SizeToContent = SizeToContent.Height,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = B(Ground)
            };
            win.Content = Space(Stack(10, Wrap(d.Name), title, Row(10, Btn("Отмена", () => win.Close(), "Не сохранять"),
                Btn("Сохранить", () => { if (!string.IsNullOrWhiteSpace(title.Text)) win.Close(title.Text.Trim()); }, "Сохранить в профиле Windows текущего пользователя.", "save", true))), 18);
            string? name = await win.ShowDialog<string?>(this);
            if (name == null) return;
            book = driver.Read();
            if (book.Presets.ContainsKey(name) && !await Confirm("Замена пресета", "Заменить сохранённые параметры «" + name + "» у " + d.Name + "?")) return;
            await driver.CheckQueue();
            driver.Write(book.Save(name, mode)); Update(name);
            status.Text = "Пресет сохранён в Audion. Параметры Windows не изменены.";
        });
        preset.SelectionChanged += (_, _) => { if (preset.SelectedItem is string name) pickedPresets[d.Name] = name; };
        var edit = Btn("Изменить", () => Edit(false), "Открыть сохранённые настройки в диалоге драйвера. Можно сохранить под другим именем.");
        preset.PropertyChanged += (_, e) => { if (e.Property == ComboBox.SelectedItemProperty) edit.IsVisible = preset.SelectedItem != null; };
        edit.IsVisible = false;
        root.Children.Add(defaultLabel);
        root.Children.Add(Col("*,6,Auto,6,Auto", preset, new Border(), edit, new Border(), Btn("Новый пресет", () => Edit(true), "Настроить в драйвере и сохранить в Audion без создания профиля на принтере.", "plus")));
        root.Children.Add(actions);
        root.Children.Add(status);
        try { Update(); } catch (Exception e) { status.IsVisible = true; status.Text = e.Message; }
        return root;
    }
}