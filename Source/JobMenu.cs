using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using System.Diagnostics;
using static Audion.Print.Ui;

namespace Audion.Print;

public sealed partial class PlannerWindow
{
    async Task<bool> JobMessage(string title,string text,string? confirm=null)
    {
        var win=new Window{Title=title,Width=570,SizeToContent=SizeToContent.Height,CanResize=false,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=B(Ui.Panel)};
        var actions=Row(10,Btn(confirm==null?"Закрыть":"Назад",()=>win.Close(false),"Закрыть окно."));
        if(confirm!=null)actions.Children.Add(Btn(confirm,()=>win.Close(true),title));
        win.Content=Card(Stack(15,Wrap(text,White),actions));
        return await win.ShowDialog<bool>(this);
    }
    MenuItem JobAction(string title,Func<Task> action,bool enabled=true)
    {
        var item=new MenuItem{Header=title,IsEnabled=enabled};
        item.Click+=async (_,_)=>{
            if(Program.Shot!=null)return;
            try{await action();}
            catch(Exception ex){await JobMessage(title,ex.Message);}
        };
        return item;
    }
    static async Task VerifyPaths(string[] paths)
    {
        if(paths.Length==0)throw new IOException("Нет исходного пути для этого задания.");
        await Task.Run(()=>{
            foreach(var path in paths)
            {
                if(!Path.IsPathFullyQualified(path) || !DocumentType.Mixed.Accepts(path))
                    throw new IOException("Неподдерживаемый путь документа.");
                if(!File.Exists(path))throw new IOException("Файл перемещён или недоступен.\n"+path);
            }
        });
    }
    async Task OpenSource(string path,bool folder)
    {
        await VerifyPaths([path]);
        if(folder)
        {
            var start=new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe")){UseShellExecute=false};
            start.ArgumentList.Add("/select,");start.ArgumentList.Add(path);
            Process.Start(start);
        }
        else Process.Start(new ProcessStartInfo(path){UseShellExecute=true,Verb="open"});
    }
    async Task AddSources(string[] paths,string? device,string? format)
    {
        await VerifyPaths(paths);
        var fmt=DocumentType.All.FirstOrDefault(f=>f.Name==format && paths.All(f.Accepts))??
            DocumentType.All.First(f=>paths.All(f.Accepts));
        var prior=devices.FirstOrDefault(q=>q.Name==device && q.Active);
        bool map=fmt.Name=="MapInfo";
        if(map)
        {
            var found=await Task.Run(()=>paths.SelectMany(Workspace.Read).ToArray());
            if(found.Length==0)throw new IOException("В WOR нет доступных отчётов.");
            var known=sheets.Select(s=>s.Id).ToHashSet();
            sheets=[..sheets,..found.Where(s=>known.Add(s.Id))];
            foreach(var sheet in found)included.Add(sheet.Id);
            active=found[0].Id;
            SourceList();
        }
        else
        {
            if(!baskets.TryGetValue(fmt,out var docs))baskets[fmt]=docs=new Documents();
            docs.Add(paths);
            docs.Checked.UnionWith(paths);
        }
        updatingBar=true;
        try
        {
            if(map && !Assigned)route=prior!=null && (prior.Name==leftName || prior.Name==rightName)?prior.Name:AutoRoute;
            else if(!map && GroupRoute && prior!=null)route=prior.Name;
            formats.SelectedIndex=Array.IndexOf(DocumentType.All,fmt);
        }
        finally{updatingBar=false;}
        Switch(0);
        if(InLayout)Rebuild();
    }
    async Task ReviewSource(PrintDraft? request,bool choose=false,int? only=null,string[]? expected=null)
    {
        if(request==null)throw new IOException("Для проверки выбери формат и устройство в разделе «Печать».");
        request.Validate();
        await VerifyPaths(request.Files);
        var q=devices.FirstOrDefault(x=>x.Name==request.Device && x.Active);
        if(q==null)throw new IOException("Прежний принтер недоступен. Добавь файл в список и выбери устройство.");
        await ReviewFiles(request,q,choose,only,expected);
    }
    void FileActions(ContextMenu menu,string[] paths,string? device,string? format,
        Action? remove=null,bool basket=false)
    {
        if(paths.Length==0)return;
        if(paths.Length==1)
        {
            menu.Items.Add(JobAction("Открыть файл",()=>OpenSource(paths[0],false)));
            menu.Items.Add(JobAction("Показать в папке",()=>OpenSource(paths[0],true)));
        }
        menu.Items.Add(JobAction(paths.Length==1?"Скопировать путь":"Скопировать пути",async ()=>{
            if(Clipboard!=null)await Clipboard.SetTextAsync(string.Join(Environment.NewLine,paths));
        }));
        if(!basket)menu.Items.Add(JobAction("Добавить в список печати",()=>AddSources(paths,device,format)));
        if(remove!=null)menu.Items.Add(JobAction("Убрать из списка",()=>{remove();return Task.CompletedTask;}));
    }
    ContextMenu HistoryMenu(JournalReport.Submission record,string? single=null)
    {
        var menu=new ContextMenu();
        var paths=single==null?record.Sources.Select(f=>f.Path).ToArray():[single];
        FileActions(menu,paths,record.Device,record.Format);
        if(record.MapJob is {} map && record.CanRepeatStrip)
            menu.Items.Add(JobAction($"Допечатать полосу {map.Part} из {map.Count}…",async ()=>
            {
                var job=await Task.Run(()=>MapRepeat.From(map));
                await ReviewMapStrips(this,[job]);
            }));
        if(record.Replay is {} request && request.Media!="disc" &&
            (request.Format is "PDF" or "Изображения" or RollOptions.Format || OfficeProof.IsOffice(request.Format)))
        {
            bool individual=single!=null && record.Files>1;
            var once=request with {Copies=1,Files=paths};
            if(individual)menu.Items.Add(JobAction("Печатать выбранный файл…",()=>ReviewSource(once)));
            else
            {
                var unit=request.Format==RollOptions.Format?"ленту":"сторону";
                if(record.OnlySide is int n)
                    menu.Items.Add(JobAction($"Повторить {unit} № {n+1}…",()=>ReviewSource(once,false,n,record.Geometry)));
                else menu.Items.Add(JobAction("Допечатать "+unit+"…",()=>ReviewSource(once,true,null,record.Geometry)));
                menu.Items.Add(JobAction("Весь комплект · 1 экз.…",()=>ReviewSource(once,false,null,record.OnlySide==null?record.Geometry:null)));
                if(request.Copies>1)menu.Items.Add(JobAction($"Повторить тираж · {request.Copies} экз.…",()=>ReviewSource(request,false,null,record.Geometry)));
            }
        }
        return menu;
    }
}
