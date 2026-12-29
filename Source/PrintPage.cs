using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using static Audion.Print.Ui;

namespace Audion.Print;

public sealed partial class PlannerWindow
{
    const string AutoRoute = Automation.Auto, BothRoute = Automation.Both;
    const string DriverDefault = "Настройки драйвера";
    readonly ContentControl printActions = new(), printBadge = new();
    readonly ComboBox printers = new(), formats = Pick(DocumentType.All.Select(t => t.Name).ToArray(), "MapInfo"), presets = new();
    readonly Dictionary<string, string> chosenProfile = [];
    Grid printFields = null!;
    Control printBar = null!, rollTail = null!, rollActions = null!;
    bool updatingBar;
    string route = AutoRoute, queueSignature = "";
    int optionsRevision;
    string? optionsKey;
    PrinterOptions? capabilities;
    DocumentType Format => DocumentType.All[Math.Max(0, formats.SelectedIndex)];
    QueueInfo? CurrentQueue => devices.FirstOrDefault(q => q.Name == route);
    bool GroupRoute => route is AutoRoute or BothRoute;
    bool Assigned => GroupRoute || route == leftName || route == rightName;
    bool IsRoll => Assigned || CurrentQueue is {} q && DocumentType.IsPlotter(q,leftName,rightName);
    bool InLayout => Assigned && Format.Name == "MapInfo";
    bool OfficeRoute => OfficeProof.Available(Format.Name,CurrentQueue,IsRoll);
    bool DocumentFormat => OfficeRoute || Format.Name is "PDF" or "Изображения" || Format==DocumentType.Packed && IsRoll;
    bool JobPresetRoute => DocumentRoute || (Format.Name=="PowerPoint" && !GroupRoute && !IsRoll);
    bool DocumentRoute => DocumentFormat && !GroupRoute && !IsDisc;
    static string QueueKey(QueueInfo q) => string.Join('\0', q.Name, q.Driver, q.Version, q.Port);
    PresetIntent? SelectedPreset => CurrentQueue is { Active:true } q && presets.SelectedIndex > 0 &&
        presets.SelectedItem is string name ? new(q.Name,q.Driver,q.Version,q.Port,name) : null;
    Control PrintBar()
    {
        var line = printFields = Col("1.45*,14,*,14,1.05*,14,98,14,Auto",
            Field("Устройство", printers, "Выбери очередь Windows или группу плоттеров. Автоподбор и работа на обоих используют назначения L и R."),
            new Border(), Field("Формат документов", formats, "Формат определяет доступные файлы и параметры обработки."),
            new Border(), Field("Профиль", presets, "Локальные пресеты выбранной очереди из «Устройств». Выбор сохраняется в задании и не меняет Windows."),
            new Border(), Field("Экземпляры", copies, "Общее число экземпляров каждого отмеченного документа, от 1 до 50."),
            new Border(), printBadge);
        printBadge.VerticalAlignment = VerticalAlignment.Center;
        printBadge.Margin = new Thickness(0,18,0,0);
        foreach (var c in new[] { formats, printers, presets })
        {
            c.MinWidth = 0; c.MinHeight = 34; c.FontSize = 13;
            c.HorizontalAlignment = HorizontalAlignment.Stretch;
        }
        printers.HorizontalContentAlignment = HorizontalAlignment.Left;
        printers.SelectionChanged += (_,_) =>
        {
            if (updatingBar || printers.SelectedItem is not ComboBoxItem { Tag:string id, IsEnabled:true } || id==route) return;
            allMedia=false;
            route = id;
            Hint(printers,route);
            if (Assigned) target.SelectedIndex = route == AutoRoute ? 0 : route == leftName ? 1 : route == rightName ? 2 : 3;
            RefreshPresets(); ShowPrintPage();
            if (InLayout) Rebuild();
        };
        formats.SelectionChanged += (_,_) =>
        {
            if (updatingBar || formats.SelectedIndex < 0) return;
            paperTab=false;
            ShowPrintPage();
            if (InLayout) Rebuild();
        };
        presets.SelectionChanged += (_,_) =>
        {
            if (updatingBar || CurrentQueue is not {} q || presets.SelectedItem is not string value) return;
            chosenProfile[QueueKey(q)] = value;
            Hint(presets,value);
            if (InLayout) Rebuild(); else SelectJobPreset();
        };
        var bar = Card(line, Ui.Panel, 10);
        bar.Margin = new Thickness(0,0,0,8);
        return bar;
    }
    void LoadPrintChoice(Request r)
    {
        route = r.Target switch { "L" => leftName, "R" => rightName, "both" => BothRoute, _ => AutoRoute };
        if (r.Profile is {} p && p.Queue == route)
            chosenProfile[string.Join('\0',p.Queue,p.Driver,p.Version,p.Port)] = p.Name;
        updatingBar = true;
        formats.SelectedIndex = 0;
        updatingBar = false;
        SyncPrinters(true);
    }
    void SyncPrinters(bool force = false)
    {
        string signature = string.Join('\n',devices.Select(q => QueueKey(q) + q.Active)) + leftName + '\0' + rightName + queryError;
        if (!force && signature == queueSignature) { UpdateQueueState(); return; }
        queueSignature = signature;
        updatingBar = true;
        var items = new List<ComboBoxItem>();
        void Add(string id, string label, bool enabled = true)
        {
            var item = new ComboBoxItem { Content = Txt(label,13,enabled ? White : Soft), Tag = id, IsEnabled = enabled };
            items.Add(Hint(item,id));
        }
        Add(AutoRoute, AutoRoute); Add(BothRoute, BothRoute);
        foreach (var q in devices.OrderBy(q => q.Name == leftName ? 0 : q.Name == rightName ? 1 : Physical(q) ? 2 : 3))
        {
            string side = q.Name == leftName ? "L  ·  " : q.Name == rightName ? "R  ·  " : "";
            Add(q.Name, side + SupplyAlert.Place(q.Name) + (q.Active ? "" : "  ·  " + State(q.Status)), q.Active);
        }
        printers.ItemsSource = items;
        printers.PlaceholderText = GroupRoute ? route : route.Split('\\').Last() + " · нет связи";
        printers.SelectedIndex = items.FindIndex(i => (string)i.Tag! == route);
        Hint(printers,route);
        updatingBar = false;
        if (Program.PrintShot is {} shot && devices.Length > 0)
        {
            Program.PrintShot = null;
            formats.SelectedIndex = Array.FindIndex(DocumentType.All,t=>t.Name == shot[1]);
            printers.SelectedIndex = items.FindIndex(i => (string)i.Tag! == shot[0] && i.IsEnabled);
            if (shot.Length == 3 && shot[2] == "disc" && !InLayout) settings["Носитель"] = "CD/DVD";
        }
        RefreshPresets();
        if (tab == 0 && !loading) { ShowPrintPage(); if (InLayout && sheets.Length > 0) Rebuild(); }
    }
    void RefreshPresets()
    {
        updatingBar = true;
        string[] names = [GroupRoute ? "По устройствам" : DriverDefault];
        string selected = names[0];
        string tip = "Настройки драйвера. Сохранить локальный профиль можно в «Устройствах».";
        if (CurrentQueue is { Active:true } q)
        {
            try
            {
                var book = new DriverProfiles(q).Read();
                names = [DriverDefault, ..book.Presets.Keys.Order()];
                selected = chosenProfile.GetValueOrDefault(QueueKey(q)) ?? book.Preferred ?? names[0];
                if (!names.Contains(selected)) { selected = names[0]; tip = "Пресет недоступен. Проверь выбор профиля."; }
            }
            catch (Exception e) { tip = e.Message; }
        }
        presets.ItemsSource = names;
        presets.SelectedIndex = Array.IndexOf(names,selected);
        presets.IsEnabled = !GroupRoute && Reached;
        Hint(presets,selected==names[0]?tip:selected);
        updatingBar = false;
    }
    void ShowPrintPage()
    {
        bool show = tab == 0;
        if(!show || InLayout){live?.Dispose();live=null;}
        printBar.IsVisible = show;
        printFields.ColumnDefinitions[2].Width=new(PresentationOutput?0.78:1,GridUnitType.Star);
        printFields.ColumnDefinitions[4].Width=new(PresentationOutput?1.85:1.05,GridUnitType.Star);
        rollTail.IsVisible = show && InLayout;
        deviceBar.IsVisible = show ? Assigned : tab == 3;
        if (!show) { printActions.Content = null; return; }
        printBadge.Content = InLayout ? Pill("Раскладка") : Pill("Черновик",Amber,"#433320");
        if (InLayout)
        {
            pages.Content = planner; printActions.Content = rollActions;
            return;
        }
        ShowDraft();
        if (CurrentQueue is {Active:true} q && (!IsRoll || DocumentFormat) && optionsKey != QueueKey(q)) ReadOptions(q);
    }
    async void ReadOptions(QueueInfo q)
    {
        int stamp = ++optionsRevision;
        optionsKey = QueueKey(q);
        capabilities = null;
        try
        {
            var result = await Task.Run(() => Probe.ForQueue(q)).WaitAsync(TimeSpan.FromSeconds(15));
            if (stamp != optionsRevision) return;
            capabilities = result;
        }
        catch (Exception e) { if (stamp == optionsRevision) capabilities = new([],[],false,false,e.Message); }
        if (stamp == optionsRevision && CurrentQueue is {Active:true} current && QueueKey(current) == optionsKey && tab == 0 && !InLayout)
            ShowDraft();

    }
}
