using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using static Audion.Print.Ui;
namespace Audion.Print;

public sealed partial class PlannerWindow
{
    readonly ContentControl feedBar = new();
    readonly Dictionary<string, JobFeed> feeds = [];
    const string DefaultJobMode = "Из плана рулона";

    // A refresh updates the menu but never replaces a selection behind the operator's back.
    sealed class FeedPicker
    {
        readonly PlannerWindow owner;
        readonly bool proof;
        readonly ComboBox source = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
        readonly ComboBox mode;
        readonly ContentControl qualityControl=new();
        string level=PlotQuality.Best;
        readonly TextBlock actual = Txt("", 12);
        readonly Action<JobFeed?> change;
        readonly List<(string Name, HpMedia Roll)> items = [];
        bool updating;
        public JobFeed? Current { get; private set; }
        public Control Body { get; }
        public FeedPicker(PlannerWindow owner, bool proof, JobFeed? initial, Action<JobFeed?> change)
        {
            this.owner = owner;
            this.proof = proof;
            this.change = change;
            Current = initial;
            level=initial?.Quality??PlotQuality.Best;
            string[] options = proof ? Roll.DriverPapers : [DefaultJobMode, ..Roll.DriverPapers];
            mode = Pick(options, initial?.PaperMode ?? options[0]);
            foreach (var box in new[] { source, mode })
            {
                box.FontSize = 13;
                box.MinHeight = 32;
                box.Height = 33;
                box.Padding = new Thickness(8, 3);
            }
            Body = Stack(4, Col("*,10,*",
                Field("Рулон",source,"Выбор гнезда относится к этому листу и всем его экземплярам. Зелёная точка вверху показывает активный рулон HP."),
                new Border(), Field("Режим бумаги",mode,"Параметр печати только для задания. Материал рулона и стоимость остаются прежними.")), qualityControl,actual);
            Refresh();
            ShowQuality();
            source.SelectionChanged += (_, _) => Changed(true);
            mode.SelectionChanged += (_, _) => Changed(false);
        }
        public void Refresh()
        {
            if (source.IsDropDownOpen) return;
            updating = true;
            items.Clear();
            var labels = new List<string> { proof ? "HP 7100 L · штатная подача" : "Авто · по раскладке" };
            int index = 0;
            foreach (var q in (proof ? new[] { "HP 7100 L", "HP 7100 R" } : new[] { owner.leftName, owner.rightName }).Distinct())
            {
                if (q is not ("HP 7100 L" or "HP 7100 R") || !owner.mediaNow.TryGetValue(q, out var rolls)) continue;
                foreach (var roll in rolls)
                {
                    items.Add((q,roll));
                    labels.Add($"{(proof ? q : q == owner.leftName ? "L" : "R")}  ·  №{roll.Slot}  ·  {roll.WidthMm:0} мм");
                    if (Current?.Queue == q && Current.Media?.Slot == roll.Slot) index = items.Count;
                }
            }
            if (index == 0 && Current?.Media is { } prior)
            {
                items.Add((Current.Queue!,prior));
                index = items.Count;
                labels.Add($"{Current.Queue} · №{prior.Slot} · {prior.WidthMm:0} мм");
            }
            if (source.ItemsSource is not IEnumerable<string> old || !old.SequenceEqual(labels))
            {
                source.SelectedIndex = -1;
                source.ItemsSource = labels;
            }
            source.SelectedIndex = index;
            mode.IsEnabled = !proof || index != 0;
            updating = false;
            Describe();
        }
        void Describe()
        {
            var m = Current?.Media;
            if (m == null)
            {
                actual.Text = proof ? "Штатная подача MapInfo. Для выбора режима укажи гнездо HP." :
                    "Для всех экземпляров выбранного листа";
                actual.Foreground = B(Soft);
            }
            else
            {
                bool mismatch = Current!.PaperMode != null && Current.Resolve(m.Paper) != Roll.DriverName(m.Paper);
                var live = owner.mediaNow.GetValueOrDefault(Current.Queue!)?.FirstOrDefault(r => r.Slot == m.Slot);
                bool stale = live != null && (live.WidthMm != m.WidthMm || live.MaxMm!=m.MaxMm || live.MarginsMm!=m.MarginsMm || live.Paper != m.Paper || live.Metres != m.Metres);
                actual.Text = $"На рулоне · {m.Paper}   /   {m.Remaining}" + (mismatch ? "   ·   Другой режим" : "");
                if (stale) actual.Text = $"Замер изменился · до {live!.MaxMm?.ToString("0")??"—"} мм · {live.Remaining}. Выбери гнездо заново.";
                if (live == null && !proof) actual.Text = $"Сохранённый замер · {m.Paper} · {m.Remaining}";
                actual.Foreground = B(stale || mismatch || m.Low ? Amber : Mint);
            }
            Hint(actual,actual.Text ?? "");
        }
        void ShowQuality()
        {
            qualityControl.IsVisible=Current?.Media!=null && Current.Queue is "HP 7100 L" or "HP 7100 R";
            if(!qualityControl.IsVisible)return;
            string paper=Current!.Resolve(Current.Media!.Paper);
            if(!PlotQuality.Choices(paper).Contains(level))level=PlotQuality.Best;
            qualityControl.Content=PlotQuality.Picker(paper,level,next=>{
                level=next;
                Current=Current! with {Quality=level};
                change(Current);
            });
        }
        void Changed(bool newSource)
        {
            if (updating || source.SelectedIndex < 0 || mode.SelectedIndex < 0) return;
            var selected = source.SelectedIndex == 0 ? null :
                newSource ? new JobFeed(items[source.SelectedIndex-1].Name,items[source.SelectedIndex-1].Roll,null) : Current;
            mode.IsEnabled = !proof || selected != null;
            string? value = mode.IsEnabled && mode.SelectedItem is string name && name != DefaultJobMode ? name : null;
            Current = selected == null && value == null ? null : new JobFeed(selected?.Queue,selected?.Media,value);
            ShowQuality();
            if(Current?.Media!=null)Current=Current with {Quality=level};
            Describe();
            change(Current);
        }
    }

    FeedPicker? sheetPicker, proofPicker;
    void ShowFeed()
    {
        if (active.Length == 0) { feedBar.Content = null; sheetPicker = null; return; }
        string id = active;
        sheetPicker = new FeedPicker(this, false, feeds.GetValueOrDefault(id), value =>
        {
            if (active != id) return;
            if(value!=null && feeds.TryGetValue(id,out var prior) && prior with {Quality=value.Quality}==value)
            {
                feeds[id]=value;
                if(plan!=null && plan.Input.Feeds.ContainsKey(id))plan.Input.Feeds[id]=value;
                SourceList();
                return;
            }
            if (value == null) feeds.Remove(id);
            else feeds[id] = value;
            pins.Remove(id);
            SourceList();
            Rebuild();
        });
        feedBar.Content = sheetPicker.Body;
        feedBar.Margin = new Thickness(0,0,0,10);
    }
}