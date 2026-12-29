using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using System.Text.Json;
using static Audion.Print.Ui;

namespace Audion.Print;

public sealed partial class PlannerWindow
{
    void UpdateQueueState()
    {
        if (tab!=0 || InLayout || deviceState==null) return;
        var q=CurrentQueue;
        var opts=OptionsNow;
        deviceState.Text = GroupRoute ? "Параметры рулонов взяты из настроек L и R." :
            q==null ? "Нет связи с выбранной очередью. Проверь «Устройства»." :
            $"{q.Name.Split('\\').Last()}  ·  {State(q.Status)}  ·  в очереди {q.Count?.ToString() ?? "—"}" +
            (!q.Active || IsRoll || PresentationOutput ? "" : opts==null ? "\nЧитаю параметры драйвера…" : opts.Error==null ? "" : "\n"+opts.Error);
        deviceState.Foreground = B(Reached ? Soft : Amber);
        Hint(deviceState, q?.Driver ?? route);
        Summarize();
    }
    async void AddDocuments(bool folder)
    {
        var fmt = Format;
        var docs = Basket;
        try
        {
            string[] paths;
            if (folder)
            {
                var list = await StorageProvider.OpenFolderPickerAsync(new() { Title = "Папки · " + fmt.Name, AllowMultiple=true });
                if (list.Count==0) return;
                var dirs = list.Select(f=>f.TryGetLocalPath() ?? throw new IOException("Требуется путь Windows.")).ToArray();
                paths = await Task.Run(()=>dirs.SelectMany(d=>Directory.EnumerateFiles(d).Where(fmt.Accepts).Order(StringComparer.OrdinalIgnoreCase)).ToArray());
            }
            else
            {
                var list = await StorageProvider.OpenFilePickerAsync(new() { Title=fmt.Name, AllowMultiple=true,
                    FileTypeFilter=[new FilePickerFileType(fmt.Name){ Patterns=fmt.Extensions.Select(s=>"*"+s).ToArray() }] });
                if (list.Count==0) return;
                paths=list.Select(f=>f.TryGetLocalPath() ?? throw new IOException("Требуется путь Windows.")).Where(fmt.Accepts).ToArray();
            }
            docs.Add(paths);
            if (fmt!=Format || InLayout || tab!=0) return;
            ListFiles();
            if (paths.Length==0) draftInfo.Text="Подходящих файлов нет.";
        }
        catch (Exception ex) { if (!InLayout && fmt==Format) draftInfo.Text=ex.Message; }
    }
    void MarkDocuments(bool all)
    {
        Basket.Checked.Clear();
        if (all) Basket.Checked.UnionWith(Basket.Paths);
        ListFiles();
    }
    void ListFiles()
    {
        var docs = Basket;
        fileRows.Children.Clear();
        draftInfo.Text = docs.Paths.Count==0 ? "Добавь файлы или папку. Подходят " + string.Join(", ",Format.Extensions.Select(e=>e[1..].ToUpperInvariant()))+"." : "";
        foreach (string path in docs.Paths)
        {
            var check = new CheckBox { IsChecked=docs.Checked.Contains(path), MinWidth=26, Padding=new Thickness(0) };
            check.IsCheckedChanged += (_,_) =>
            {
                if (check.IsChecked==true) docs.Checked.Add(path); else docs.Checked.Remove(path);
                Summarize();
            };
            var title = Stack(3, Txt(Path.GetFileName(path),14,White,true),Txt(Path.GetDirectoryName(path) ?? "",12,Soft));
            void Remove(){docs.Paths.Remove(path); docs.Checked.Remove(path); ListFiles();}
            var remove = Btn("×",Remove,"Убрать только из списка");
            remove.Padding = new Thickness(8,4);
            var card=Card(Col("32,*,Auto",check,Hint(title,path),remove),"#1E2835",8);
            var menu=card.ContextMenu=new ContextMenu();
            FileActions(menu,[path],route,Format.Name,Remove,true);
            if(DocumentRoute)menu.Items.Add(JobAction("Печатать этот файл…",async ()=>{
                if(!DocumentRoute || !Reached || OptionsNow==null || unavailableChoices.Count>0 ||
                    !int.TryParse(copies.Text,out var n) || n is <1 or >50)throw new IOException("Проверь устройство, параметры и число экземпляров.");
                await ReviewSource(new(route,Format.Name,IsRoll?"roll":"sheet",SelectedPreset,n,[path],new(values)));
            }));
            fileRows.Children.Add(card);
        }
        Summarize();
    }
    void Summarize()
    {
        if (InLayout || tab!=0 || draftTotal==null) return;
        draft = null; draftSave.IsEnabled=false;
        if(proofButton!=null) proofButton.IsEnabled=false;
        int count=Basket.Checked.Count;
        fileCount.Text=$"{count} из {Basket.Paths.Count}";
        draftTotal.Text=$"Документов   {count}";
        draftNote.Foreground=B(Amber);
        try
        {
            if (!int.TryParse(copies.Text,out int runs) || runs is <1 or >50)
                throw new ArgumentException("Число экземпляров должно быть от 1 до 50.");
            if (Format==DocumentType.Packed && !DocumentRoute) throw new ArgumentException("Для раскладки выбери один плоттер.");
            if (!Reached) throw new ArgumentException("Выбери доступную очередь в списке устройств.");
            if (!PresentationOutput && (!IsRoll || DocumentRoute) && OptionsNow==null) throw new ArgumentException("Ожидаю параметры драйвера.");
            var paths=Basket.Paths.Where(Basket.Checked.Contains).ToArray();
            long? total=DraftCatalog.Estimate(Format,IsDisc,values,paths,runs);
            string estimate=IsRoll || total==null || count==0 ? "" : $"    /    ориентировочно {total} " + (IsDisc?"диск.":"лист.");
            draftTotal.Text=$"Документов   {count}    ×    {runs} экз.    /    {count*(long)runs} копий"+estimate;
            if (count==0) { draftNote.Text=PresentationOutput?"Добавь презентации для сохранения в PDF.":DocumentRoute?"Добавь файлы или папку и отметь документы для печати.":"Добавь и отметь документы для сохранения черновика."; draftNote.Foreground=B(Soft); return; }
            if(JobPresetRoute && unavailableChoices.Count>0)
                throw new ArgumentException("Проверь недоступные параметры — "+string.Join(", ",unavailableChoices));
            draft=new(route,Format.Name,IsDisc?"disc":IsRoll?"roll":"sheet",SelectedPreset,runs,paths,new(values));
            draftNote.Text=estimate.Length>0 ? "Оценка по заданным позициям. Фактические страницы и параметры драйвера требуют проверки." :
                "Количество носителей будет известно после разбора документов. Отправка отключена.";
            draftNote.Foreground=B(Soft); draftSave.IsEnabled=true;
            if(proofButton!=null)
            {
                proofButton.IsEnabled=!PresentationOutput || !writingPresentationPdf;
                draftNote.Text=OfficeRoute?"Проверь страницы и тираж. Задания попадут в очередь после нажатия «Отправить на печать».":PresentationOutput?"Для каждой презентации будет создан отдельный PDF.":"Нажми «Проверить и посмотреть». До подтверждения ничего не уйдёт в очередь.";
            }
        }
        catch (Exception e) { draftNote.Text=e is FormatException or OverflowException ? "Проверь числовые параметры задания." : e.Message; }
        finally { live?.Set(DocumentRoute && !OfficeRoute?draft:null,CurrentQueue,CurrentStock); }
    }
    bool writingPresentationPdf;
    async void SavePresentationPdf()
    {
        if(writingPresentationPdf || !PresentationOutput || draft is not {} job || proofButton is not {} button)return;
        writingPresentationPdf=true;
        var note=draftNote;
        button.IsEnabled=false;
        try
        {
            var folders=await StorageProvider.OpenFolderPickerAsync(new(){Title="Куда сохранить PDF"});
            if(folders.Count==0)return;
            var folder=folders[0].TryGetLocalPath()??throw new IOException("Выбери папку Windows.");
            note.Text="PowerPoint готовит PDF…";
            var files=await PresentationPdf.Export(job,folder);
            note.Text=$"Сохранено PDF — {files.Length} · {folder}";
            note.Foreground=B(White);
        }
        catch(Exception e){note.Text=e.Message;note.Foreground=B(Amber);}
        finally
        {
            writingPresentationPdf=false;
            if(PresentationOutput && proofButton!=null)proofButton.IsEnabled=draft!=null;
        }
    }

    async void OpenDraft()
    {
        try
        {
            var files=await StorageProvider.OpenFilePickerAsync(new() { Title="Открыть черновик",
                FileTypeFilter=[new FilePickerFileType("Черновик JSON"){ Patterns=["*.json"] }] });
            if (files.Count==0) return;
            var path=files[0].TryGetLocalPath() ?? throw new IOException("Нужен путь Windows.");
            var item=JsonSerializer.Deserialize<PrintDraft>(await File.ReadAllTextAsync(path),Program.Json)
                ?? throw new InvalidDataException("Пустой черновик.");
            ApplyDraft(item);
        }
        catch (Exception e)
        {
            var message=InLayout?notice:draftNote;
            message.Text=e.Message; message.Foreground=B(Amber); Hint(message,e.Message);
        }
        finally { updatingBar=false; }
    }
    void ApplyDraft(PrintDraft item)
    {
        var fmt=item.Validate();
        var q=devices.FirstOrDefault(p=>p.Name==item.Device && p.Active);
        bool group=item.Device is AutoRoute or BothRoute;
        if (!group && q==null) throw new InvalidDataException("Очередь недоступна. Проверь «Устройства».");
        bool assigned=group || item.Device==leftName || item.Device==rightName;
        bool roll=assigned || q!=null && DocumentType.IsPlotter(q,leftName,rightName);
        if (group && fmt==DocumentType.Packed || assigned && fmt.Name=="MapInfo" || roll!=(item.Media=="roll") ||
            (item.Media=="disc") != (item.Settings.GetValueOrDefault("Носитель")=="CD/DVD") ||
            item.Media=="disc" && (!fmt.CanUseDisc || q==null || !DocumentType.DiscPrinter(q.Driver) || item.Settings.GetValueOrDefault("Носитель")!="CD/DVD"))
            throw new InvalidDataException("Устройство и носитель не соответствуют черновику.");
        string key=q==null ? item.Device : QueueKey(q);
        if (item.Profile is {} preset && (q==null || q.Driver!=preset.Driver || q.Port!=preset.Port || q.Version!=preset.Version ||
            !new DriverProfiles(q).Read().Presets.ContainsKey(preset.Name)))
            throw new InvalidDataException("Профиль недоступен или драйвер изменился. Проверь «Устройства».");
        if (q!=null) chosenProfile[key]=item.Profile?.Name ?? DriverDefault;
        var docs=new Documents();
        docs.Add(item.Files);
        baskets[fmt]=docs;
        drafts[DraftKey(fmt,key,item.Profile?.Name)]=item.Settings;
        updatingBar=true;
        route=item.Device;
        formats.SelectedIndex=Array.IndexOf(DocumentType.All,fmt);
        copies.Text=item.Copies.ToString();
        if (assigned) target.SelectedIndex=route==AutoRoute?0:route==leftName?1:route==rightName?2:3;
        updatingBar=false;
        SyncPrinters(true);
    }
    async void SaveDraft()
    {
        if (draft is not {} item || InLayout) return;
        try
        {
            var file=await StorageProvider.SaveFilePickerAsync(new() { Title="Сохранить параметры без отправки",SuggestedFileName="Задание — "+item.Format+".json",
                DefaultExtension="json",FileTypeChoices=[new FilePickerFileType("Черновик JSON"){ Patterns=["*.json"] }] });
            if (file==null) return;
            string path=file.TryGetLocalPath() ?? throw new IOException("Нужен путь Windows.");
            if (!path.EndsWith(".json",StringComparison.OrdinalIgnoreCase) || string.Equals(path, Program.Default, StringComparison.OrdinalIgnoreCase)) throw new IOException("Выбери отдельный файл .json");
            await File.WriteAllTextAsync(path,JsonSerializer.Serialize(item,Program.Json));
            draftNote.Text="Черновик сохранён  ·  "+path;
        }
        catch(Exception e) { draftNote.Text=e.Message; draftNote.Foreground=B(Amber); }
    }
}
