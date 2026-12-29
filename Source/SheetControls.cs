using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using static Audion.Print.Ui;

namespace Audion.Print;

public sealed partial class PlannerWindow
{
    readonly Dictionary<string,ContentControl> sheetControls=[];
    readonly ScrollViewer sheetScroll=Scroll(new Border());
    static string Direction(Variant v)=>v.Parts.Length==1?"Целиком":v.Rotated?"Гориз.":"Верт.";
    internal static string StripSummary(Variant v)=>$"{Direction(v)} · {v.Parts.Length} × {v.Parts[0].Length:0} мм";
    static string StockName(Variant v,Dictionary<string,Roll> stocks)
    {
        var widths=v.Parts.Select(p=>stocks[p.Stock].WorkingWidth).Distinct().ToArray();
        return v.Devices+" "+(widths.Length==1?$"{widths[0]:0} мм":"разные");
    }
    static Button SmallChoice(string title,string tip,string color)
    {
        var button=new Button { Content=Txt(title,11.5,color,true),CornerRadius=new CornerRadius(5),
            Background=B("#101D29"),Padding=new Thickness(6,4),MinHeight=25, MinWidth=0,
            HorizontalAlignment=HorizontalAlignment.Stretch, HorizontalContentAlignment=HorizontalAlignment.Center };
        return Hint(button,tip);
    }
    void RefreshSheetControls(Plan result)
    {
        var stocks=result.Input.Active.ToDictionary(r=>r.Stock);
        foreach(var analysis in result.Sheets)
        {
            string id=analysis.Sheet.Id;
            if(!sheetControls.TryGetValue(id,out var row))continue;
            var selected=result.Selected.Where(x=>x.Id==id).Select(x=>x.Layout).DistinctBy(x=>x.Key).ToArray();
            bool pinned=result.Input.Pins.TryGetValue(id,out var pin);
            var choice=selected.FirstOrDefault()??analysis.Choices.FirstOrDefault(x=>x.Key==pin?.Key)??analysis.Choices.FirstOrDefault();
            if(choice==null){row.Content=Txt("Нет допустимой раскладки",12,Amber);continue;}
            void Set(Variant? next)
            {
                if(next==null)pins.Remove(id);
                else if(pin?.Key!=next.Key)pins[id]=new(next.Key,FillFirst:pin?.FillFirst==true && next.Parts.Length>1);
                active=id;
                SourceList();
                Rebuild();
            }
            var details=string.Join("\n",selected.DefaultIfEmpty(choice).Select(v=>
            {
                string label=v.Parts.Length==1?"Без стыков":v.Rotated?"Горизонтальные полосы":"Вертикальные полосы";
                string cuts=string.Join("\n",v.Parts.Select(p=>$"{result.Input.Queue(p.Device)} · рулон {Roll.Physical(p.Roll)} мм · полоса {p.Width:0.##} × {p.Length:0.##} мм"));
                string usage=v.Scale==1 && v.Parts.All(p=>p.Device is "L" or "R")
                    ? $"\nС полями подачи на экземпляр · {v.Parts.Sum(p=>Math.Max(210,Math.Ceiling(p.Length+10.08m)))/1000m:0.###} м" : "";
                return $"{label} · поворот {(v.Rotated?90:0)}°\n{cuts}{usage}";
            }));
            string state=selected.Length==0?"Предварительный вариант. Проверь остатки.\n":"";
            var orient=SmallChoice(StripSummary(choice),state+details+"\nВыбери направление стыка для этого отчёта.",
                choice.SeamMm>1700?Amber:White);
            var roll=SmallChoice(selected.Length>1?"Несколько":StockName(choice,stocks),state+details+
                "\nВыбери плоттер и рабочую ширину. Доступны включённые рулоны плана.",Accent);
            var auto=SmallChoice(pinned?"Фикс.":"Авто",pinned?"Вернуть автоподбор для этого отчёта. Ручные стыки сбросятся.":"Автоподбор. Нажми, чтобы закрепить текущий вариант.",pinned?Amber:Mint);
            auto.Click+=(_,_)=>Set(pinned?null:choice);
            void Menu(Button owner,IEnumerable<Variant> options)
            {
                var menu=new MenuFlyout();
                foreach(var v in options)
                {
                    var item=new MenuItem {Header=$"{(v.Key==choice.Key?"✓ ":"")}{StripSummary(v)}  ·  {StockName(v,stocks)}  ·  {v.Total/1000m:0.###} м"+
                        (v.HitsStamp?"  ·  штамп":"")};
                    item.Click+=(_,_)=>Set(v);
                    menu.Items.Add(item);
                }
                var reset=new MenuItem {Header="Автоподбор для этого листа"};
                reset.Click+=(_,_)=>Set(null);
                menu.Items.Add(reset);
                menu.ShowAt(owner);
            }
            orient.Click+=(_,_)=>Menu(orient,analysis.Choices.GroupBy(v=>v.Rotated).Select(g=>
                g.FirstOrDefault(v=>v.Key==choice.Key)??g.First()));
            roll.Click+=(_,_)=>Menu(roll,analysis.Choices.Where(v=>v.Switches==0 || v.Key==choice.Key)
                .GroupBy(v=>v.Parts[0].Stock+(v.Switches>0?"*":"")).Select(g=>
                    g.FirstOrDefault(v=>v.Key==choice.Key)??g.FirstOrDefault(v=>v.Rotated==choice.Rotated)??g.First()));
            row.Content=Col("*,4,84,4,54",orient,new Border(),roll,new Border(),auto);
        }
    }
}
