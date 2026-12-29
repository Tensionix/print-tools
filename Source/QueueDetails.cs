using Avalonia.Controls;
using static Audion.Print.Ui;
namespace Audion.Print;

public sealed partial class PlannerWindow
{
    readonly HashSet<string> queueExpanded=new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,DeviceQueue> hardware=[];
    ServerQueue? serverView;
    ScrollViewer? queueScroll;
    bool hardwareBusy;
    int queueGeneration;
    void LeaveQueue()
    {
        queueGeneration++;
        queueScroll=null;
        hardware.Clear();
        serverView=null;
    }
    async void RefreshDetails()
    {
        if(hardwareBusy || tab!=2 || devices.Length==0)return;
        hardwareBusy=true;
        int generation=queueGeneration;
        bool Visible()=>generation==queueGeneration && tab==2;
        foreach(var ip in hardware.Keys.Where(ip=>!devices.Any(q=>q.Active && q.Ip==ip)).ToArray())hardware.Remove(ip);
        async Task Server()
        {
            ServerQueue result;
            try {result=await ServerQueue.Read();}
            catch(Exception){result=new(DateTime.Now,0,[],["Нет ответа"]);}
            if(Visible()){serverView=result;DrawQueue();}
        }
        async Task Printer(QueueInfo q)
        {
            DeviceQueue result;
            try{result=await DeviceQueue.Read(q);}
            catch(Exception){result=new(q.Name,DateTime.Now,null,null,null,null,"Нет ответа от устройства.");}
            if(Visible()){hardware[q.Ip!]=result;DrawQueue();}
        }
        try
        {
            await Task.WhenAll(devices.Where(d=>d.Active && d.Ip!=null).DistinctBy(d=>d.Ip).Select(Printer).Append(Server()));
        }
        finally
        {
            hardwareBusy=false;
            if(generation!=queueGeneration && tab==2)RefreshDetails();
        }
    }
    Control FoldQueue(string key,string text,Control details)
    {
        var exp=new Expander{Header=Txt(text,14,Accent,true),Content=details,IsExpanded=queueExpanded.Contains(key),
            HorizontalAlignment=Avalonia.Layout.HorizontalAlignment.Stretch,HorizontalContentAlignment=Avalonia.Layout.HorizontalAlignment.Stretch};
        exp.Expanded+=(_,_)=>queueExpanded.Add(key);
        exp.Collapsed+=(_,_)=>queueExpanded.Remove(key);
        return exp;
    }
    static string PageCount(JobInfo j)=>j.Total>0?$"{j.Done?.ToString()??"—"} / {j.Total}":j.Done>0?$"{j.Done} / —":"—";
    void AddDevice(StackPanel group,QueueInfo d)
    {
        if(!d.Active || d.Ip==null)return;
        if(!hardware.TryGetValue(d.Ip,out var view)){group.Children.Add(Wrap("Устройство   ·   запрос показаний…"));return;}
        var count=view.Lifetime is long value?$"   ·   Общий счётчик {value:N0} {view.Unit}":"";
        group.Children.Add(Wrap($"Устройство   ·   {view.At:HH:mm:ss}   ·   {view.State??"Состояние неизвестно"}{count}   {view.Note}",Soft));
        if(view.Jobs==null)return;
        const string widths="75,*,220,100,100,165";
        Control Job(PrinterJob j)
        {
            string title=Program.Shot==null?j.Document:"Документ";
            return Col(widths,Txt(j.Id,13),Hint(Txt(title,13),title),Wrap(j.Label,j.Status=="printing"?Accent:Amber),
                Txt(j.Pages?.ToString()??"—",13),Txt(j.Copies?.ToString()??"—",13),Txt(j.Date,13,Soft));
        }
        Grid Header()=>Col(widths,new[]{"ID HP","Документ","Состояние","Страниц","Экз.","Дата HP"}.Select(x=>Txt(x,12,Soft)).ToArray());
        if(view.Jobs.Length>0){group.Children.Add(Header());foreach(var j in view.Jobs)group.Children.Add(Job(j));}
        else group.Children.Add(Wrap("В очереди HP нет активных заданий.",Mint));
    }
    Control ServerDetails()
    {
        if(serverView==null)return Wrap("Серверы печати   ·   запрос очередей…");
        var s=serverView;
        var list=Stack(8,Wrap("Подключённые в Windows общие очереди показаны у принтеров. Здесь видны остальные очереди с заданиями."));
        if(s.Warnings.Length>0)list.Children.Add(Wrap("Недоступно   ·   "+string.Join(", ",s.Warnings),Amber));
        foreach(var q in s.Queues)
        {
            list.Children.Add(Rule());
            list.Children.Add(Wrap($"{q.Name}   ·   {State(q.Status)}   ·   заданий {q.Count}",White));
            if(q.Unavailable || q.Jobs.Length==0)list.Children.Add(Wrap("Сервер не вернул детали заданий.",Amber));
            foreach(var j in q.Jobs)list.Children.Add(Col("95,*,190,125",Txt($"ID {j.Id}",13),Wrap(State(j.Status??"—"),Accent),
                Txt("Страницы   "+PageCount(j),13),Txt(j.Submitted??"—",13,Soft)));
        }
        var status=s.Checked>0?$"Проверено {s.Checked}   ·   С заданиями {s.Queues.Length}":
            s.Warnings.Length>0?"Нет доступа":"Нет дополнительных очередей";
        return FoldQueue("@server",$"Серверы печати   ·   {s.At:HH:mm:ss}   ·   {status}",list);
    }
}
