using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using static Audion.Print.Ui;

namespace Audion.Print;

public sealed partial class PlannerWindow
{
    async void ReviewDocuments()
    {
        if(!DocumentRoute || draft is not {} item || CurrentQueue is not { Active:true } q || q.Name!=item.Device) return;
        await ReviewFiles(item,q);
    }
    async Task ReviewFiles(PrintDraft item,QueueInfo q,bool choose=false,int? only=null,string[]? expected=null)
    {
        bool office=OfficeProof.IsOffice(item.Format);
        int? selected=null;
        string[]? signature=null;
        var unit=item.Format==RollOptions.Format?"ленту":"сторону";
        var dialog=new Window {
            Title=choose?"Выбери "+unit+" для допечатки":"Проверка печати · "+item.Format,Width=990,Height=725,MinWidth=770,MinHeight=530,
            Background=B(Ground),WindowStartupLocation=WindowStartupLocation.CenterOwner
        };
        using var stop=new CancellationTokenSource();
        DocumentEngine? check=null;
        Bitmap? bitmap=null;
        bool busy=true,sending=false,done=false,stockReady=true;
        int index=0;
        var photo=new Image {Stretch=Stretch.Uniform};
        var label=Wrap("",White);
        var details=Stack(10,Txt("Задание",17,White,true),Wrap(q.Name,Accent),Wrap(item.Profile?.Name??DriverDefault));
        var status=Wrap("Проверяю документы и настройки. Задания в очереди не создаются.");
        var paperStatus=Wrap("",Amber);
        paperStatus.IsVisible=false;
        void MonitorPaper()
        {
            var liveQueue=devices.FirstOrDefault(x=>x.Name==item.Device);
            if(liveQueue==null || check?.Feed is not {} feed)return;
            var stock=mediaNow.GetValueOrDefault(item.Device);
            string? message=PaperAdvice.Running(liveQueue,stock);
            if(message==null && !sending && !done && !stockReady)
                message=stock is not {Length:>0}?"Нет данных о рулонах. Проверь показания HP.":
                    PaperAdvice.Before(item.Device,item.Settings,stock,feed)?.Prompt(liveQueue)
                    ??"Показания обновлены. Закрой окно и повтори проверку.";
            paperStatus.Text=message??"";
            paperStatus.IsVisible=message!=null;
        }
        Button print=null!,prev=null!,next=null!,compare=null!;
        var position=Txt("",13,Accent);
        var leave=Btn("Закрыть",dialog.Close,"Закрыть проверку. Без подтверждения печать не начнётся.");
        var cancel=Btn("Остановить",()=>stop.Cancel(),"Остановить подготовку или дальнейшую передачу. Задания, уже переданные в Windows, остаются в очереди.");
        compare=Btn("Сравнить цвет…",Compare,"Показать текущую сторону в четырёх вариантах. Параметры задания не изменятся.");
        prev=Btn("Назад",()=>Move(-1),"Предыдущая страница");
        next=Btn("Далее",()=>Move(1),"Следующая страница");
        print=Btn(choose?"Выбрать "+unit+"…":"Отправить на печать",Submit,choose?"Перейти к проверке одной выбранной части. Печать пока не начнётся.":"Подтвердить показанный тираж.","printer",true);
        if(office)status.Text=item.Format+" готовит временные PDF. Остановка после текущего документа.";
        var controls=Col("Auto,*,Auto",Row(8,prev,next,position),new Border(),Row(8,cancel,leave,print));
        dialog.Content=Space(Rows("*,10,Auto,10,Auto",
            Col("1.5*,12,*",Card(Rows("*,12,Auto",photo,new Border(),label)),new Border(),Card(Scroll(details))),
            new Border(),Stack(4,paperStatus,status),new Border(),controls),16);
        void Update()
        {
            bool ready=!busy && !done && check!=null;
            print.IsEnabled=ready && (choose || stockReady) && Program.Shot==null;
            compare.IsEnabled=ready;
            prev.IsEnabled=ready && index>0;
            next.IsEnabled=ready && check!=null && index+1<check.SideCount;
            leave.IsVisible=!busy; cancel.IsVisible=busy;
        }
        async void Compare()
        {
            if(check==null || busy || done)return;
            busy=true; Update();
            var saved=status.Text;
            var images=new List<Bitmap>();
            try
            {
                status.Text="Готовлю четыре варианта текущей стороны…";
                var samples=await Task.Run(()=>check.CompareColour(index,stop.Token));
                stop.Token.ThrowIfCancellationRequested();
                var window=new Window{Title="Экранная цветопроба · сторона "+(index+1),Width=1040,Height=800,
                    MinWidth=720,MinHeight=530,Background=B(Ground),WindowStartupLocation=WindowStartupLocation.CenterOwner};
                Control Tile(DocumentEngine.Sample sample)
                {
                    Control body;
                    if(sample.Image is {} bytes)
                    {
                        using var stream=new MemoryStream(bytes);
                        var bitmap=new Bitmap(stream); images.Add(bitmap);
                        body=new Image{Source=bitmap,Stretch=Stretch.Uniform};
                    }
                    else body=Wrap(sample.Error??"ICC недоступен",Amber);
                    string title=sample.Title+(sample.SameAs==null?"":" · совпадает с «"+sample.SameAs+"»");
                    return Card(Rows("Auto,8,*",Wrap(title,White),new Border(),body));
                }
                var tiles=samples.Select(Tile).ToArray();
                window.Content=Space(Rows("*,10,*,10,Auto",
                    Col("*,10,*",tiles[0],new Border(),tiles[1]),new Border(),
                    Col("*,10,*",tiles[2],new Border(),tiles[3]),new Border(),
                    Col("*,Auto",Wrap("Имитация в sRGB при выбранной яркости. Настройки принтера и бумага могут изменить результат."),
                        Btn("Закрыть",window.Close,"Вернуться к проверке без изменения задания."))),14);
                await window.ShowDialog(dialog);
                status.Text=saved;
            }
            catch(OperationCanceledException e){Fail(e);}
            catch(Exception e){status.Text=e.Message;}
            finally {foreach(var image in images)image.Dispose();busy=false;Update();}
        }
        async void Move(int delta)
        {
            if(busy || check==null || done) return;
            index+=delta;
            await Display();
        }
        void Fail(Exception ex)
        {
            done=true;
            status.Text=ex is OperationCanceledException ? "Проверка остановлена." : ex.Message;
            status.Foreground=B(Amber);
        }
        async Task Display()
        {
            busy=true; Update();
            try
            {
                var job=check!;
                var (file,page)=job.Locate(index);
                position.Text=$"{index+1} из {job.SideCount}";
                label.Text=(job.RollSummary==null?job.Sets[file].Title+"  ·  ":"")+job.Label(file,page);
                Hint(label,job.AreaFor(file).Description);
                status.Text="Готовлю изображение…";
                var bytes=await Task.Run(()=>job.Preview(file,page,stop.Token));
                stop.Token.ThrowIfCancellationRequested();
                using var stream=new MemoryStream(bytes);
                var fresh=new Bitmap(stream);
                photo.Source=fresh; bitmap?.Dispose(); bitmap=fresh;
                status.Text=stockReady?"Серая рамка — поля принтера. Цвет превью не учитывает профиль принтера. Отправятся все выбранные страницы."
                    :"Проверь загруженный рулон. До повторной проверки отправка заблокирована.";
                if(office)status.Text="Будут напечатаны все проверенные стороны. Серая рамка показывает поля принтера. Сверь тираж и дуплекс.";
                if(choose)status.Text="Листай превью. В следующем окне останется только выбранная часть, один экземпляр.";
                else if(only!=null && stockReady)status.Text=$"Допечатка · только {unit} № {only+1} · один экземпляр. Проверь превью.";
                if(!stockReady && !choose)status.Foreground=B(Amber);
            }
            catch(Exception e) { Fail(e); }
            finally { busy=false; Update(); }
        }
        async void Submit()
        {
            if(Program.Shot!=null || busy || check==null || done || sending) return;
            if(choose)
            {
                var (set,page)=check.Locate(index);
                if(check.Sets[set].Sides[page].Items.Length==0){status.Text="Пустая сторона. Выбери другую.";return;}
                var key=check.Geometry()[index];
                if(expected is {Length:>0} && (index>=expected.Length || expected[index]!=key))
                {status.Text=office?"Исходник или раскладка изменились. Подготовь новое задание Office.":"Раскладка отличается от сохранённой. Автоматическая допечатка заблокирована.";return;}
                selected=index;signature=[key];dialog.Close();return;
            }
            if(!stockReady)return;
            busy=sending=true; Update();
            status.Text=office?"Сверяю исходные файлы, очередь и пресет…":"Повторно проверяю очередь и пресет…";
            try
            {
                var progress=new Progress<string>(s=>{if(!done)status.Text=s;});
                var ids=await check.Send(stop.Token,progress);
                status.Text=$"В Windows передано заданий — {ids.Length}. Номера {string.Join(", ",ids.Take(12))}{(ids.Length>12?"…":"")}. Проверь выдачу на устройстве.";
                status.Foreground=B(Mint);
            }
            catch(Exception e){ Fail(e); }
            finally { done=true; busy=false; Update(); RefreshQueues(); }
        }
        dialog.Closing+=(_,e)=>{if(busy){e.Cancel=true; stop.Cancel();}};
        Update();
        var closed=dialog.ShowDialog(this);
        StockUpdated+=MonitorPaper;
        try
        {
            try
            {
                var stock=await RollFeed.Read(item,q);
                stop.Token.ThrowIfCancellationRequested();
                check=await Task.Run(()=>DocumentEngine.Prepare(item,q,stop.Token,true,stock,only));
                if(!choose && expected is {Length:>0} && !expected.SequenceEqual(check.Geometry()))
                    throw new IOException("Файл или раскладка изменились. Проверь документ и параметры драйвера заново.");
                if(choose && expected is not {Length:>0})details.Children.Add(Wrap("Старая запись без контрольных размеров. Проверь расположение по текущему файлу.",Amber));
                if(only!=null)details.Children.Add(Wrap($"Только выбранная часть № {only+1} · 1 экз.",Mint));
                stop.Token.ThrowIfCancellationRequested();
                details.Children.Add(Rule());
                details.Children.Add(Wrap(check.DeviceSummary,White));
                if(check.Feed is {} feed)
                {
                    stockReady=feed.Selected!=null;
                    if(check.LoadPrompt!=null){paperStatus.Text=check.LoadPrompt;paperStatus.IsVisible=true;}
                    details.Children.Add(Wrap(feed.Summary,stockReady?Mint:Amber));
                    if(stockReady && check.RollSummary==null)details.Children.Add(Wrap($"На тираж нужно {feed.LengthM:0.###} м"));
                }
                if(check.RollSummary is {} summary)
                {
                    details.Children.Add(Wrap(summary,Mint));
                    for(int i=0;i<check.Sets.Length;i++)details.Children.Add(Wrap(check.Sets[i].Title+" · "+check.AreaFor(i).Description));
                }
                else details.Children.Add(Wrap(check.Paper.Description));
                foreach(var (k,v) in item.Settings)
                    if(v!="По профилю" && KyoceraTicket.IsFeature(k))details.Children.Add(Wrap(k+" · "+v));
                details.Children.Add(Wrap(check.Method+"  ·  яркость "+item.Settings.GetValueOrDefault("Яркость","0")));
                details.Children.Add(Pill($"{check.Sets.SelectMany(s=>s.Sides).SelectMany(s=>s.Items).Select(i=>i.File).Distinct().Count()} док. × {item.Copies} экз.  ·  {check.Sheets} лист."));
                if(check.ColourSummary is {} colour)
                {
                    details.Children.Add(Wrap(colour,Accent));
                    details.Children.Add(Wrap("Вывод в RGB. Коррекция GDI отключена. Проверь собственные настройки цвета драйвера.",Amber));
                }
                details.Children.Add(compare);
                if(check.Separators!=0)details.Children.Add(Wrap($"Прокладочных листов дополнительно — {check.Separators}."));
                details.Children.Add(Wrap($"Страниц с учётом копий — {check.Pages}. Заданий Windows — {check.Jobs}."));
                if(office)details.Children.Add(Wrap("Печать из проверенной копии PDF. Формат бумаги один для всего задания.",Accent));
                details.Children.Add(Rule());
                var printing=check.Sets.SelectMany(s=>s.Sides).SelectMany(s=>s.Items).Select(p=>p.File).Distinct().ToArray();
                foreach(int i in printing)
                {
                    var doc=check.Files[i];
                    if(only!=null){details.Children.Add(Wrap(Path.GetFileName(doc.Path),White));continue;}
                    var lo=doc.Pages.Min(x=>x.Output.Scale)*100; var hi=doc.Pages.Max(x=>x.Output.Scale)*100;
                    string scale=lo==hi?$"{lo:0.##}%":$"{lo:0.##}–{hi:0.##}%";
                    details.Children.Add(Hint(Wrap($"{Path.GetFileName(doc.Path)}  ·  {doc.Pages.Length} стр.  ·  {scale}",White),doc.Path));
                    if(check.Office is {} metadata)details.Children.Add(Wrap(metadata[i].Detail,Accent));
                    if((office || check.RollSummary!=null) && only==null)
                    {
                        var sizes=doc.Pages.Select(p=>$"{p.Original.MmX:0.##} × {p.Original.MmY:0.##} мм").Distinct();
                        details.Children.Add(Wrap(string.Join(" · ",sizes)));
                    }
                }
                await Display();
            }
            catch(Exception e){ Fail(e); busy=false; Update(); }
            await closed;
        }
        finally
        {
            StockUpdated-=MonitorPaper;
            photo.Source=null; bitmap?.Dispose();
            if(check!=null)
            {
                try {await Task.Run(check.Dispose);}
                catch(IOException error){await JobMessage("Очистка временных файлов",error.Message);}
            }
        }
        if(selected!=null)await ReviewFiles(item,q,false,selected,signature);
    }
}
