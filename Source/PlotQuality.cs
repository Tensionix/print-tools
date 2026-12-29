using Avalonia.Controls;
using static Audion.Print.Ui;
namespace Audion.Print;

internal static class PlotQuality
{
    public const string Label="Качество печати", Fast="Быстрое", Normal="Обычное", Best="Наилучшее";
    public const string Tip="Только для текущего задания HP. Быстрое экономит время. Наилучшее даёт максимум качества. На матовой фотобумаге доступны две позиции. DPI задаёт драйвер.";
    public static bool Supported(QueueInfo? q) => q?.Driver.Contains("HP DesignJet HPGL2",StringComparison.OrdinalIgnoreCase)==true;
    public static string[] Choices(string? paper) => Roll.DriverName(paper??"")=="Матовая фотобумага"
        ? [Fast,Best] : [Fast,Normal,Best];
    public static string Code(string quality,string? paper)
    {
        if(!Choices(paper).Contains(quality))
            throw new ArgumentException($"Режим «{quality}» недоступен для выбранной бумаги. Выбери качество печати заново.");
        return quality switch { Fast=>"Draft", Normal=>"Normal", Best=>"High", _=>throw new ArgumentException(Label) };
    }
    public static Control Picker(string? paper,string current,Action<string> changed)
    {
        var choices=Choices(paper);
        int pos=Array.IndexOf(choices,current);
        var value=Txt(pos<0?Best:current,13,Accent,true);
        var slider=new Slider{Minimum=0,Maximum=choices.Length-1,TickFrequency=1,SmallChange=1,LargeChange=1,
            IsSnapToTickEnabled=true,Value=pos<0?choices.Length-1:pos,MinWidth=72};
        slider.PropertyChanged+=(_,e)=>{
            if(e.Property.Name!="Value")return;
            string next=choices[(int)Math.Round(slider.Value)];
            if(next==value.Text)return;
            value.Text=next;changed(next);
        };
        return Hint(Col("Auto,10,*,10,96",Txt(Label,12,Soft),new Border(),slider,new Border(),value),Tip);
    }
}
