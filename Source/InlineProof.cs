using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using System.Text.Json;
using static Audion.Print.Ui;
namespace Audion.Print;

public sealed partial class PlannerWindow
{
    InlineProof? live;
    sealed class InlineProof : IDisposable
    {
        readonly Image image=new(){Stretch=Stretch.Uniform};
        readonly TextBlock note=Wrap(""), details=Wrap(""), counter=Txt("",13,Accent);
        readonly Button prev,next;
        readonly Panel nav;
        public Control View {get;}
        CancellationTokenSource? pending;
        Bitmap? bitmap;
        string? key;
        int current,total;
        QueueInfo? queue;
        HpMedia[] media=[];
        PrintDraft? item;
        readonly string hint;
        public Action<RollFeed?>? FeedChanged;
        public RollFeed? LastFeed {get;private set;}
        public InlineProof(bool available,string help,Button? confirm)
        {
            hint=available?"Добавь файлы или папку и отметь документы. Здесь появится лист с полями принтера.":help;
            note.Text=hint;
            prev=Btn("Назад",()=>Move(-1),"Предыдущая сторона");
            next=Btn("Далее",()=>Move(1),"Следующая сторона");
            nav=Col("Auto,*,Auto",prev,counter,next);
            nav.IsVisible=false;
            counter.HorizontalAlignment=HorizontalAlignment.Center;
            var head=Stack(7,Row(8,Icon("file-stack"),Txt("Предпросмотр",17,White,true)),Rule());
            var tail=Stack(9,nav,details);
            if(confirm!=null) tail.Children.Add(confirm);
            note.HorizontalAlignment=HorizontalAlignment.Center;
            note.VerticalAlignment=VerticalAlignment.Center;
            var content=new Grid{Children={image,Scroll(note)}};
            View=Card(Rows("Auto,10,*,10,Auto",head,new Border(),Card(content,"#101821",12),new Border(),tail));
            Hint(image,"Серым показаны непечатаемые поля. Цветовой профиль принтера в просмотре не учитывается.");
        }
        void Clear()
        {
            image.Source=null;bitmap?.Dispose();bitmap=null;
            details.Text="";nav.IsVisible=false;
        }
        public void Dispose(){pending?.Cancel();pending=null;Clear();}
        public void Set(PrintDraft? value,QueueInfo? q,HpMedia[]? stock)
        {
            media=stock??[];
            string? signature=value==null?null:JsonSerializer.Serialize(new {value,media,busy=q!=null && value.Media=="roll" && PaperAdvice.Busy(q)});
            if(signature==key) return;
            key=signature;item=value;queue=q;current=0;
            LastFeed=null;
            FeedChanged?.Invoke(null);
            if(value==null){Dispose();note.Text=hint;note.Foreground=B(Soft);return;}
            Refresh();
        }
        void Move(int by)
        {
            if(current+by>=0 && current+by<total){current+=by;Refresh();}
        }
        async void Refresh()
        {
            if(item is not {} input || queue is not {} target) return;
            pending?.Cancel();
            using var ticket=new CancellationTokenSource();
            pending=ticket;
            var token=ticket.Token;
            Clear();note.Foreground=B(Soft);note.Text="Рассчитываю листы…";
            int requested=current;var snapshot=media;
            try
            {
                await Task.Delay(350,token);
                var result=await Task.Run(()=>
                {
                    using var job=DocumentEngine.Prepare(input,target,token,media:snapshot);
                    token.ThrowIfCancellationRequested();
                    int pos=Math.Min(requested,job.SideCount-1);
                    var (f,p)=job.Locate(pos);
                    var sheet=job.Sets[f];
                    return (image:job.Preview(f,p,token),pos,count:job.SideCount,label:job.Label(f,p),title:sheet.Title,job.ColourSummary,feed:job.Feed,job.LoadPrompt,
                        summary:job.RollSummary??$"Итого {job.Sheets} лист. · {input.Copies} экз. · {job.Paper.MmX:0.#} × {job.Paper.MmY:0.#} мм под печать"+(job.Separators>0?$" + {job.Separators} прокладочных":""));
                },token);
                if(token.IsCancellationRequested) return;
                using var data=new MemoryStream(result.image);
                bitmap=new Bitmap(data);image.Source=bitmap;note.Text="";
                current=result.pos;total=result.count;
                nav.IsVisible=true;prev.IsEnabled=current>0;next.IsEnabled=current+1<total;
                counter.Text=$"{current+1} из {total}";
                LastFeed=result.feed;
                FeedChanged?.Invoke(result.feed);
                string? message=result.LoadPrompt??result.feed?.Summary;
                details.Text=result.label+"\n"+result.summary+(result.ColourSummary==null?"":"\n"+result.ColourSummary)+(message==null?"":"\n"+message);
                details.Foreground=B(result.feed?.Problem==null?Soft:Amber);
                Hint(details,result.feed?.Problem??result.title);
            }
            catch(OperationCanceledException) when(token.IsCancellationRequested) {}
            catch(Exception ex)
            {
                if(token.IsCancellationRequested) return;
                note.Text=ex.Message;note.Foreground=B(Amber);
                // Polling the queue should not keep retrying a rejected ticket.
            }
            finally { if(pending==ticket) pending=null; }
        }
    }
}