using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using static Audion.Print.Ui;

namespace Audion.Print;

public sealed partial class PlannerWindow
{
    async void OpenMapRun()
    {
        if(plan is not {Fits:true} current)return;
        MapStrip[] jobs;
        try
        {
            jobs=MapStrip.From(current);
            if(Program.RepeatShot is int n)
            {
                var original=jobs[n-1];
                var saved=RecordedLayout.Capture(current);
                var selection=saved.Selected.Single(x=>x.Id==original.Source.Id && x.Copy==original.Copy);
                var entry=new LogEntry(DateTime.Now,"Preview",[],new Estimate([]),current.Input.Copies,true,saved);
                jobs=[MapRepeat.From(entry,selection,original.Part-1)];
            }
        }
        catch(Exception ex)
        {
            notice.Text=ex.Message;
            notice.Foreground=B(Amber);
            if(Program.InitPage==5) Close();
            return;
        }
        await ReviewMapStrips(this,jobs);
    }

    async Task ReviewMapStrips(Window owner,MapStrip[] jobs)
    {
        bool repeat=jobs.Length==1 && jobs[0].RepeatOf!=null;
        var window=new Window{Title=repeat?"MapInfo · допечатка":"MapInfo · печать полос",Width=875,Height=repeat?640:730,MinWidth=720,MinHeight=540,
            Background=B(Ground),WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var status=Wrap("",Accent);
        var selection=Txt("",14,White,true);
        var body=Stack(8);
        var toggles=new List<CheckBox>();
        var hints=new List<TextBlock>();
        var claimed=new HashSet<int>();
        StripProof[]? proofs=null;
        Guid batch=Guid.NewGuid();
        CancellationTokenSource? running=null;
        var manual=new CheckBox{Content="Открывать диалог печати MapInfo для каждой полосы",IsChecked=true};
        Button all=null!, none=null!, report=null!, verify=null!, submit=null!, cancel=null!, close=null!;
        all=Btn("Все",()=>Mark(true),"Все полосы всех экземпляров.");
        none=Btn("Снять",()=>Mark(false),"Снять все отметки.");
        report=Btn("Текущий отчёт",()=>Mark(null),"Все экземпляры отчёта, открытого на схеме.");
        verify=Btn("Проверить в MapInfo",()=>Run(false),"Открыть временные макеты и проверить поля. Без печати.","check",true);
        submit=Btn("К отправке…",()=>Run(true),"Перейти к подтверждению. Команда печати доступна только после проверки.","printer");
        cancel=Btn("Остановить",()=>running?.Cancel(),"Остановить проверку или серию перед следующей полосой.");
        close=Btn("Закрыть",window.Close,"Вернуться к раскладке.");
        bool marking=false;
        MapStrip[] Selected()=>jobs.Where((j,i)=>toggles[i].IsChecked==true && !claimed.Contains(j.Number)).ToArray();
        void Mark(bool? on)
        {
            marking=true;
            for(int i=0;i<jobs.Length;i++)toggles[i].IsChecked=!claimed.Contains(jobs[i].Number) && (on??(jobs[i].Source.Id==active));
            marking=false;
            Change();
        }
        void Change()
        {
            if(marking)return;
            proofs=null;
            for(int i=0;i<hints.Count;i++)if(!claimed.Contains(i+1))hints[i].Text="";
            status.Text="Проверка откроет копии WOR в отдельном процессе. Задания в Windows не создаются.";
            status.Foreground=B(Soft);
            Update();
        }
        void Update()
        {
            bool idle=running==null;
            var chosen=Selected();
            bool required=chosen.Any(j=>j.NeedsDialog);
            if(required)manual.IsChecked=true;
            manual.IsEnabled=idle && !required;
            all.IsEnabled=none.IsEnabled=report.IsEnabled=close.IsEnabled=idle;
            verify.IsEnabled=idle && chosen.Length>0;
            submit.IsVisible=submit.IsEnabled=idle && proofs!=null && proofs.All(p=>p.StockWarning==null) && proofs.Select(p=>p.Job.Number).SequenceEqual(chosen.Select(p=>p.Number)) && chosen.Length>0;
            cancel.IsVisible=!idle;
            for(int i=0;i<jobs.Length;i++)toggles[i].IsEnabled=idle && !claimed.Contains(jobs[i].Number);
            selection.Text=$"Выбрано {chosen.Length} из {jobs.Length} · 100% · {chosen.Sum(j=>MapRun.FormSize(j).Length)/1000m:0.###} м с полями";
        }
        async void Run(bool send)
        {
            if(running!=null || send && !submit.IsEnabled)return;
            var chosen=Selected();
            if(chosen.Length==0)return;
            bool interactive=manual.IsChecked==true;
            using var stop=running=new CancellationTokenSource();
            Update();
            var progress=new Progress<string>(s=>{if(running==stop)status.Text=s;});
            try
            {
                if(!send)
                {
                    proofs=null;
                    status.Foreground=B(Accent);
                    foreach(var job in chosen)hints[job.Number-1].Text="";
                    proofs=await Task.Run(()=>MapRun.Check(chosen,stop.Token,progress));
                    foreach(var p in proofs)
                    {
                        var label=hints[p.Job.Number-1];
                        label.Foreground=B(p.StockWarning==null?Mint:Amber);
                        label.Text=$"MapInfo · {p.PageWidth:0.#} × {p.PageHeight:0.#} мм · поля слева, справа, сверху, снизу  {string.Join(" / ",p.Margins.Select(m=>m.ToString("0.##")))} мм";
                        if(p.StockWarning!=null)label.Text+="\n"+p.StockWarning;
                    }
                    int issues=proofs.Count(p=>p.StockWarning!=null);
                    status.Text=issues==0?"Поля и формат приняты в MapInfo. Проверь подачу и настройки драйвера перед отправкой.":
                        $"Форматы приняты. Проверь бумагу и остатки для {issues} полос. После загрузки повтори проверку.";
                    status.Foreground=B(issues==0?Mint:Amber);
                    return;
                }
                var confirm=new Window{Title="Подтверждение печати WOR",Width=610,Height=440,
                    WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=B(Ground)};
                var lines=Stack(7);
                foreach(var j in chosen)lines.Children.Add(Wrap($"{j.Queue} · {j.Title} · {j.Across:0.##} × {j.Along:0.##} мм",White));
                confirm.Content=Space(Rows("Auto,*,Auto",Stack(8,Txt($"Отправить на печать · {chosen.Length} шт.",19,White,true),
                    Wrap(interactive?"Для каждой полосы проверь рулон, бумагу и качество в диалоге MapInfo. Сохрани принтер, формат, поля, масштаб и один экземпляр.":
                    "MapInfo отправит все выбранные полосы сразу. Подачу, бумагу, качество и цвет определяет драйвер. Настройки цвета Audion не применяются.",Amber),Rule()),
                    Scroll(Space(lines,10)),Row(10,Btn("Отмена",()=>confirm.Close(false),"Не печатать"),
                        Btn("Печатать",()=>confirm.Close(true),"Начать прямую печать MapInfo.","printer",true))),20);
                if(!await confirm.ShowDialog<bool>(window))return;
                var accepted=proofs!;
                proofs=null;
                status.Foreground=B(Accent);
                await Task.Run(()=>MapRun.SendConfirmed(batch,accepted,interactive,claimed,stop.Token,progress));
                status.Text="Передача подтверждена очередью Windows. Проверь отпечатки.";
                status.Foreground=B(Mint);
            }
            catch(OperationCanceledException){status.Text="Остановлено. Перед повтором проверь очередь и журнал.";status.Foreground=B(Amber);}
            catch(Exception e){status.Text=e.Message;status.Foreground=B(Amber);}
            finally
            {
                running=null;
                marking=true;
                foreach(int n in claimed)
                {
                    toggles[n-1].IsChecked=false;
                    hints[n-1].Text="Попытка зарегистрирована · проверь историю отправок";
                    hints[n-1].Foreground=B(Amber);
                }
                marking=false;
                Update();
            }
        }
        foreach(var job in jobs)
        {
            var toggle=new CheckBox{IsChecked=true,VerticalAlignment=VerticalAlignment.Center,MinWidth=24};
            var hint=Wrap("");
            toggle.IsVisible=!repeat;
            int length=MapRun.FormSize(job).Length;
            string target=$"{job.Queue} · рулон {Roll.Physical(job.Cut.Roll)} мм · гнездо {job.Cut.SlotNumber?.ToString()??"авто"}";
            var info=Stack(4,Wrap(job.Title,White),
                Wrap($"{job.Side} · {job.Across:0.##} × {job.Along:0.##} мм · подача {length} мм · {(job.Rotated?"90°":"0°")}",Accent),
                Wrap($"{target} · {job.Cut.PaperMode??job.Paper} · {job.Quality??"по драйверу"}"));
            if(job.Cut.PaperMode!=null && job.Cut.PaperMode!=Roll.DriverName(job.Paper))
                info.Children.Add(Wrap("Бумага на рулоне по плану · "+job.Paper));
            if(repeat)
            {
                info.Children.Add(Wrap(job.Source.File));
                info.Children.Add(Wrap($"Нахлёст {job.Overlap:0.##} мм · область исходника, мм   X {job.Region.X:0.##} – {job.Region.Right:0.##}   Y {job.Region.Y:0.##} – {job.Region.Bottom:0.##}"));
            }
            info.Children.Add(hint);
            Hint(info,$"{job.Source.File}\nОбласть исходника, мм · X {job.Region.X:0.##}   Y {job.Region.Y:0.##}   Ш {job.Region.Width:0.##}   В {job.Region.Height:0.##}");
            body.Children.Add(Card(repeat?info:Col("36,*",toggle,info)));
            toggles.Add(toggle); hints.Add(hint);
            toggle.IsCheckedChanged+=(_,_)=>Change();
        }
        if(repeat)body.Children.Add(new Preview{Height=165,Sheet=jobs[0].Source,RepairRegion=jobs[0].Region,ReadOnly=true});
        window.Content=Space(Rows("Auto,*,Auto",
            Stack(8,Txt(repeat?"Допечатка одной полосы · 1 экземпляр":"Печать из MapInfo",21,White,true),
                repeat?Wrap(jobs[0].ExpectedSource==null
                    ?"По сохранённой раскладке. Сверь содержимое таблиц с отпечатком, в журнале нет их контрольных данных."
                    :"По исходной отправке. При проверке сверим WOR и данные таблиц.",Amber)
                    :Row(8,all,none,report),selection,Rule()),
            Scroll(Space(body,8)),Stack(7,Rule(),manual,
                Wrap("MapInfo получает геометрию и очередь. Гнездо, бумагу и качество сверь в драйвере. Яркость и ICC Audion не применяются.",Amber),
                status,Row(8,verify,submit,cancel,close))),18);
        ((Border)window.Content).Background=B(Ground);
        window.Closing+=(_,e)=>{if(running!=null)e.Cancel=true;};
        Change();
        if(Program.InitPage==5)
        {
            window.Opacity=0; window.ShowInTaskbar=false; window.WindowDecorations=WindowDecorations.None;
            window.Opened+=async(_,_)=>{
                await Task.Delay(450);
                var child=(Control)window.Content!;
                using var bmp=new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize((int)child.Bounds.Width,(int)child.Bounds.Height),new Vector(96,96));
                bmp.Render(child);bmp.Save(Program.Shot!,new Avalonia.Media.Imaging.PngBitmapEncoderOptions());window.Close();
            };
        }
        await window.ShowDialog(owner);
        if(Program.InitPage==5) Close();
    }
}
