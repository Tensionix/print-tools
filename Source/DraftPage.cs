using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using System.Text.Json;
using static Audion.Print.Ui;
namespace Audion.Print;

public sealed partial class PlannerWindow
{
    sealed class Documents
    {
        public readonly List<string> Paths = [];
        public readonly HashSet<string> Checked = new(StringComparer.OrdinalIgnoreCase);
        public void Add(IEnumerable<string> files)
        {
            var known = Paths.ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var path in files)
                if (known.Add(path)) { Paths.Add(path); Checked.Add(path); }
        }
    }
    readonly Dictionary<DocumentType,Documents> baskets = [];
    readonly Dictionary<(DocumentType,string,string?),Dictionary<string,string>> drafts = [];
    static (DocumentType,string,string?) DraftKey(DocumentType format,string queue,string? profile)
        => (format,queue,OfficeProof.IsOffice(format.Name)?profile:null);
    readonly Dictionary<string,string> values = [];
    Dictionary<string,string> settings = [];
    StackPanel fileRows = null!;
    TextBlock fileCount = null!, draftInfo = null!, deviceState = null!, draftTotal = null!, draftNote = null!;
    Button draftSave = null!;
    Button? proofButton;
    readonly HashSet<string> unavailableChoices=[];
    PrintDraft? draft;
    Documents Basket => baskets[Format];
    bool PresentationOutput => Format.Name=="PowerPoint" && PresentationPdf.Supports(CurrentQueue);
    bool Reached => GroupRoute || CurrentQueue is { Active:true };
    PrinterOptions? OptionsNow => CurrentQueue is {} q && QueueKey(q) == optionsKey ? capabilities : null;
    HpMedia[]? CurrentStock=>IsRoll && CurrentQueue is {} q?mediaNow.GetValueOrDefault(q.Name):null;
    Action? refreshRoll;
    TextBlock? rollHelp;
    RollFeed? pendingFeed;
    string? SuggestedLoad(QueueInfo q,RollFeed? feed)
    {
        if(!PlotQuality.Supported(q) || q.Name!=route || !DocumentRoute || !IsRoll || !q.Active)return null;
        int? width=Format==DocumentType.Packed && int.TryParse(values.GetValueOrDefault(RollOptions.WidthKey),out int w)?w:null;
        return PaperAdvice.Before(q.Name,values,mediaNow.GetValueOrDefault(q.Name),feed,width)?.Prompt(q);
    }
    void UpdateRollHelp(RollFeed? feed)
    {
        pendingFeed=feed;
        if(rollHelp==null || CurrentQueue is not {} q)return;
        var message=SuggestedLoad(q,feed);
        rollHelp.Foreground=B(message==null?Soft:Amber);
        rollHelp.Text=message??(values.GetValueOrDefault(RollFeed.Key)==RollFeed.Auto
            ?"Выбираем рулон с наибольшим остатком на весь тираж. Номер виден под превью."
            :"Режим бумаги можно задать независимо от загруженного материала.");
    }
    void ShowDraft()
    {
        live?.Dispose();live=null;refreshRoll=null;rollHelp=null;
        var fmt = Format;
        if (!baskets.ContainsKey(fmt))
        {
            baskets[fmt] = new();
            if (fmt.Name=="MapInfo") baskets[fmt].Add(sheets.Where(s=>included.Contains(s.Id)).Select(s=>s.File));
        }
        var key = DraftKey(fmt,CurrentQueue is {} q ? QueueKey(q) : route,SelectedPreset?.Name);
        if (!drafts.TryGetValue(key,out var saved))
        {
            try { saved=JobPresetRoute?ProfileDefaults():new(); }
            catch(Exception){saved=new();}
            drafts[key]=saved;
        }
        if(IsRoll && DocumentRoute)drafts[key]=saved=RollFeed.Normalize(saved,PlotQuality.Supported(CurrentQueue));
        settings = saved;
        values.Clear();
        unavailableChoices.Clear();
        draftInfo = Wrap(""); deviceState = Wrap("");
        fileRows = Stack(6); fileCount = Txt("",13,Soft);
        draftTotal = Txt("",17,White,true); draftNote = Wrap("");
        draftSave = Btn("Сохранить черновик",SaveDraft,"Сохранить выбор файлов и параметры в JSON. Задания в Windows не создаются.","file-down",true);
        printActions.Content = Row(7,Btn("Открыть черновик",OpenDraft,"Загрузить сохранённое задание JSON без запуска программ.","folder-open"),draftSave);
        var sourcesTop = Stack(10, Col("*,Auto",Txt("Документы",17,White,true),fileCount),
            Row(6, Btn("Файлы",()=>AddDocuments(false),"Добавить один или несколько файлов выбранного формата.","plus"),
                Btn("Папка",()=>AddDocuments(true),"Добавить подходящие файлы из папки без вложенных каталогов.","folder-open")),
            Row(6,Btn("Все",()=>MarkDocuments(true),"Отметить все файлы"), Btn("Снять",()=>MarkDocuments(false),"Снять все отметки"),
                Btn("Очистить",()=>{ Basket.Checked.Clear(); Basket.Paths.Clear(); ListFiles(); },"Убрать документы из списка, файлы на диске сохранятся.")),
            draftInfo,Rule());
        var files = Card(Rows("Auto,10,*",sourcesTop,new Border(),Scroll(fileRows)));
        var formatPanel = Stack(12, Row(9,Icon("file-stack"),Txt(fmt.Name,17,White,true)),Rule());
        var output = Stack(12,Row(9,Icon("printer"),Txt(IsRoll ? "Плоттер" : "Принтер",17,White,true)),deviceState,Rule());
        var opts = OptionsNow;
        var widths = slots.Where(s => s.On.IsChecked == true && (GroupRoute || route == (s.Roll.Device=="L" ? leftName : rightName)))
            .Select(s=>s.Roll.WorkingWidth.ToString("0")+" мм").Distinct().ToArray();
        var colour = Stack(8); var quality=Stack(8);
        proofButton=null;
        foreach(var field in DraftCatalog.Fields(fmt,CurrentQueue,opts,IsRoll,widths,settings.GetValueOrDefault("Носитель")))
        {
            if(!field.Visible(values)) continue;
            var box=field.Group switch { "output"=>output,"colour"=>colour,"quality"=>quality,_=>formatPanel };
            if(values.GetValueOrDefault(Imposition.Layout)==Imposition.Book && field.Label is "Ориентация" or "Стороны")
            {
                string forced=field.Label=="Ориентация"?"Альбомная":"Дуплекс · короткий край";
                values[field.Label]=forced;
                box.Children.Add(Pill(forced));
                continue;
            }
            if(field.Label==PlotQuality.Label)
            {
                var paper=values.GetValueOrDefault("Бумага");
                if(paper=="По профилю" && CurrentQueue is {} hp && mediaNow.TryGetValue(hp.Name,out var media))
                {
                    var tray=values.GetValueOrDefault(RollFeed.Key);
                    paper=media.FirstOrDefault(m=>tray==RollFeed.BinName(m))?.Paper;
                }
                string current=settings.GetValueOrDefault(field.Label,field.Initial);
                if(!PlotQuality.Choices(paper).Contains(current))
                {
                    settings[field.Label]=current=PlotQuality.Best;
                    box.Children.Add(Wrap("Для выбранной бумаги установлено наилучшее качество.",Amber));
                }
                values[field.Label]=current;
                box.Children.Add(PlotQuality.Picker(paper,current,next=>{settings[field.Label]=values[field.Label]=next;Summarize();}));
                continue;
            }
            if(field.Choices is {} choices) Choice(box,field.Label,choices,field.Tip,field.Redraw);
            else Entry(box,field.Label,field.Initial,field.Tip,field.Placeholder);
        }
        if(quality.Children.Count>0)
            output.Children.Add(new Expander{Header="Качество Kyocera",Content=quality,HorizontalAlignment=HorizontalAlignment.Stretch});
        if(DocumentRoute) printBadge.Content=Pill("Проверка");
        else printBadge.Content=Pill("Черновик",Amber,"#433320");
        if(fmt.Name=="MapInfo") formatPanel.Children.Add(Wrap("Список WOR и номера отчётов в черновике задаются отдельно от раскладки плоттеров."));
        if(fmt==DocumentType.Mixed) formatPanel.Children.Add(Wrap("Формат каждого файла определяется по расширению. Для комплекта задаются общие параметры. Индивидуальные настройки доступны в разделе соответствующего формата."));
        if(colour.Children.Count>0)
        {
            string profile=values["Цветовой профиль"];
            if(DocumentRoute && !IsDisc)
            {
                if(profile!="Драйвер")
                {
                    string desc=profile switch
                    {
                        "CMYK"=>"Цветопроба · U.S. Web Coated (SWOP) v2",
                        "Исходный" or "sRGB"=>"Учёт исходного ICC → sRGB",
                        _=>"Цветопроба · "+profile+" → sRGB"
                    };
                    colour.Children.Add(Wrap(desc,Accent));
                    if(values.ContainsKey("Обработка PDF"))
                        colour.Children.Add(Wrap("Для ICC на страницах PDF нужен режим «Как изображение».",Soft));
                }
                colour.Children.Add(Hint(new HyperlinkButton { Content="ICC-профили Adobe ↗",
                    NavigateUri=new Uri("https://www.adobe.com/support/downloads/iccprofiles/iccprofiles_win.html") },
                    "Открыть страницу Adobe для Windows. Для личной установки выбери End Users."));
            }
            formatPanel.Children.Add(new Expander { Header="Цвет и яркость · "+profile,Content=colour, HorizontalAlignment=HorizontalAlignment.Stretch, IsExpanded=profile!="Драйвер" });
        }
        formatPanel.Children.Add(Rule());
        if(PresentationOutput)
        {
            printBadge.Content=Pill("В PDF");
            output.Children.Add(Wrap("PowerPoint может передать буквы в виде векторных контуров. Внешний вид сохранится, но поиск и копирование такого текста будут недоступны."));
            proofButton=Btn("Сохранить в PDF…",SavePresentationPdf,"Выбери папку для отдельных PDF. Файлы с совпадающими именами защищены от замены.","file-down",true);
            formatPanel.Children.Add(Wrap("Один слайд на страницу, вписанный в лист Microsoft Print to PDF. Размер бумаги берётся из виртуального принтера. Шрифты должны быть доступны в PowerPoint."));
        }
        else if(OfficeRoute)
        {
            printBadge.Content=Pill("Проверка");
            proofButton=Btn("Проверить и посмотреть",ReviewDocuments,
                "Открыть копии в "+fmt.Name+" и проверить итоговые стороны через временный PDF. Отправка только после подтверждения.","printer",true);
            formatPanel.Children.Add(Wrap("Для проверки нужен настольный "+fmt.Name+". Выбирай только доверенные документы."));
        }
        else if (DocumentRoute)
        {
            proofButton=Btn("Проверить и посмотреть",ReviewDocuments,"Прочитать все выбранные страницы и проверить параметры принтера. Отправка только отдельной кнопкой.","printer",true);

            formatPanel.Children.Add(Wrap(fmt==DocumentType.Packed
                ? "PDF, JPG, PNG и TIFF · 100%. Все страницы целиком, без обрезки и меток. Каждый экземпляр отдельным комплектом. При проверке создаются временные форматы Windows."
                : IsRoll
                ? "Для печати целиком выбери формат драйвера. Ширину оставь «Авто». Проверь бумагу и качество задания."
                : "Проверь формат бумаги и лоток. Отправка доступна только после проверки."));
        }
        else formatPanel.Children.Add(Wrap(fmt==DocumentType.Packed ? "Выбери один плоттер для раскладки целых страниц." : DocumentFormat && GroupRoute
            ? "Для просмотра и печати выбери конкретное устройство вверху. Для группы можно сохранить черновик."
            : "Черновик сохраняет выбор для подготовки тиража. Загрузка страниц, проверка параметров профиля и отправка на печать для этого сочетания пока недоступны."));
        live=new InlineProof(DocumentRoute && !OfficeRoute, OfficeRoute?"Отметь документы и нажми «Проверить и посмотреть». "+fmt.Name+" подготовит временные PDF. Отправку на печать подтверди в окне проверки.":PresentationOutput?"Создай PDF через PowerPoint. Затем открой его в разделе PDF для проверки страниц.":IsDisc?"Проверь диаметры и смещение диска. Для CD/DVD доступен черновик.":GroupRoute?"Для предпросмотра PDF и изображений выбери один принтер.":"Для этого формата доступен черновик. Предпросмотр страниц пока не подключён.",proofButton);
        if(JobPresetRoute)
        {
            var save=Btn("Сохранить пресет…",ManageJobPreset,"Сохранить, скопировать или переименовать настройки принтера и размещения.","save");
            save.IsEnabled=Reached && OptionsNow!=null;
            sourcesTop.Children.Add(save);
        }
        live.FeedChanged=UpdateRollHelp;
        UpdateRollHelp(null);
        var config=DocumentSettings(formatPanel,output);
        var body = Col("0.92*,12,1.04*,12,1.18*",files,new Border(),config,new Border(),live.View);
        pages.Content = Rows("*,10,Auto",body,new Border(), Card(Stack(5,draftTotal,draftNote),"#17212B",12));
        ListFiles(); UpdateQueueState();
    }

    bool IsDisc => values.GetValueOrDefault("Носитель")=="CD/DVD";
    void Choice(StackPanel box,string label,string[] options,string tip,bool redraw=false)
    {
        string current = settings.GetValueOrDefault(label) ?? options[0];
        if (!options.Contains(current))
        {
            if (Reached && (IsRoll || OptionsNow!=null))
            {
                box.Children.Add(Wrap($"«{label}» — сохранённый вариант недоступен. Проверь новое значение.", Amber));
                if(JobPresetRoute) unavailableChoices.Add(label);
            }
            current = options[0];
        }
        values[label] = current;
        const string more="Другие материалы…";
        string[] common=["По профилю","Обычная","Плотная","Карточки","Прозрачная плёнка"];
        bool compact=label=="Тип бумаги" && options.Length>6 && common.Contains(current) && !allMedia;
        if(label==RollFeed.Key && PlotQuality.Supported(CurrentQueue))
        {
            var selector=Pick(options,current);
            selector.MinWidth=0;
            bool updating=false;
            refreshRoll=()=>{
                if(selector.IsDropDownOpen)return;
                var media=CurrentStock;
                var labels=options.Select(name=>{
                    if(name==RollFeed.Auto)return name;
                    var entry=media?.FirstOrDefault(r=>RollFeed.BinName(r)==name);
                    return entry!=null?RollFeed.Caption(entry):name+(media==null?" · нет данных":" · не загружен");
                }).ToArray();
                if(selector.ItemsSource is string[] old && old.SequenceEqual(labels))return;
                updating=true;
                selector.ItemsSource=labels;
                selector.SelectedIndex=Array.IndexOf(options,values[label]);
                updating=false;
            };
            refreshRoll();
            selector.SelectionChanged+=(_,_)=>{
                int index=selector.SelectedIndex;
                if(updating || index<0 || index>=options.Length)return;
                settings[label]=values[label]=options[index];
                ShowDraft();
            };
            box.Children.Add(Field(label,selector,tip));
            rollHelp=Wrap("");
            box.Children.Add(rollHelp);
            if(unavailableChoices.Contains(label))
                box.Children.Add(Btn("Выбрать автоматически",()=>{settings[label]=RollFeed.Auto;ShowDraft();},"Сменить недоступное гнездо на автоматический выбор."));
            return;
        }
        var pick = Pick(compact?[..common.Where(options.Contains),more]:options,current);
        pick.MinWidth=0; pick.IsEnabled=options.Length>1;
        if(label=="Тип бумаги" && OptionsNow?.Paper is {Length:>0} catalog)
            pick.ItemTemplate=new Avalonia.Controls.Templates.FuncDataTemplate<string>((text,_)=>{
                var entry=catalog.FirstOrDefault(m=>m.Choice==text);
                var item=Wrap(entry?.OptionLabel??text,White);
                item.MaxWidth=275;
                return item;
            });
        pick.SelectionChanged += (_,_) =>
        {
            if (pick.SelectedItem is not string next) return;
            if(compact && next==more){ allMedia=true; ShowDraft(); return; }
            settings[label]=values[label]=next;
            unavailableChoices.Remove(label);
            if (redraw) ShowDraft(); else Summarize();
        };
        box.Children.Add(Field(label,pick,tip));
        if(label=="Тип бумаги" && OptionsNow?.Paper is {} media)
        {
            if(media.FirstOrDefault(m=>m.Choice==current) is {Trays.Length:>0} selected)
                box.Children.Add(Wrap("Назначено на МФУ · "+string.Join(", ",selected.Trays),Soft));
            else if(media.Length==0)box.Children.Add(Wrap("МФУ не сообщило плотность бумаги.",Soft));
        }
        if(unavailableChoices.Contains(label))
            box.Children.Add(Btn("Принять показанное значение",()=>{
                settings[label]=values[label]; ShowDraft();
            },"Подтверди замену недоступного параметра для этого задания."));
    }
    void Entry(StackPanel box,string label,string initial,string tip,string placeholder="")
    {
        if(label==Imposition.Percent)
        {
            var initialText=values[label]=settings.GetValueOrDefault(label)??initial;
            var spin=new NumericUpDown { Increment=0.1m, Minimum=0.1m,Maximum=1000m,FormatString="0.0",HorizontalAlignment=HorizontalAlignment.Stretch };
            if(decimal.TryParse(initialText.Replace(',','.'),System.Globalization.NumberStyles.AllowDecimalPoint,System.Globalization.CultureInfo.InvariantCulture,out var percent) && percent is >=0.1m and <=1000m) spin.Value=percent;
            spin.ValueChanged+=(_,_)=>{ settings[label]=values[label]=spin.Value?.ToString("0.0")??""; Summarize(); };
            box.Children.Add(Field(label,spin,tip));
            return;
        }
        var text = Number(values[label] = settings.GetValueOrDefault(label) ?? initial);
        text.PlaceholderText = placeholder;
        text.PropertyChanged += (_,e) =>
        {
            if (e.Property != TextBox.TextProperty) return;
            settings[label]=values[label]=text.Text ?? ""; Summarize();
        };
        if(label is "Файл ICC" or JobIcc.Input)
        {
            text.MinWidth=0;
            box.Children.Add(Field(label,Col("*,Auto",text,Btn("…",async ()=>
            {
                var selected=await StorageProvider.OpenFilePickerAsync(new(){Title=label,FileTypeFilter=[new FilePickerFileType("ICC / ICM"){Patterns=["*.icc","*.icm"]}]});
                if(selected.Count>0)text.Text=selected[0].TryGetLocalPath();
            },"Выбрать профиль ICC или ICM")),tip));
        }
        else box.Children.Add(Field(label,text,tip));
    }
}
