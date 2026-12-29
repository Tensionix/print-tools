using Avalonia.Controls;
using Avalonia.Layout;
using static Audion.Print.Ui;
namespace Audion.Print;

public sealed partial class PlannerWindow
{
    Dictionary<string,string> ProfileDefaults()
    {
        if(CurrentQueue is not {Active:true} q || SelectedPreset is not {} preset) return new();
        var saved=new DriverProfiles(q).Read().Job(preset.Name,Format.Name);
        return saved==null?new():new(saved);
    }
    void SelectJobPreset()
    {
        if(!JobPresetRoute || CurrentQueue==null){Summarize();return;}
        try
        {
            var next=ProfileDefaults();
            var rangeName=Format.Units??"Страницы";
            if(settings.TryGetValue(rangeName,out string? range))next[rangeName]=range;
            drafts[DraftKey(Format,QueueKey(CurrentQueue),SelectedPreset?.Name)]=next;
            ShowDraft();
        }
        catch(Exception e){draftNote.Text=e.Message;draftNote.Foreground=B(Amber);}
    }

    async void ManageJobPreset()
    {
        if(CurrentQueue is not {Active:true} q || !JobPresetRoute) return;
        try
        {
            var device=new DriverProfiles(q);
            var format=Format;
            var parameters=new Dictionary<string,string>(values);
            string? before=SelectedPreset?.Name;
            var title=new TextBox{Text=before,PlaceholderText="Например, Элитный",MaxLength=70};
            var prefer=new CheckBox{Content="По умолчанию в Audion",IsChecked=before!=null && device.Read().Preferred==before};
            var dialog=new Window {Title="Пресет задания",Width=490,CanResize=false,SizeToContent=SizeToContent.Height,
                Background=B(Ground),WindowStartupLocation=WindowStartupLocation.CenterOwner};
            var note=Wrap("Сохраняются профиль драйвера и параметры раздела «"+Format.Name+"». Файлы, страницы и тираж остаются в задании.");
            void Finish(bool rename)
            {
                var key=title.Text?.Trim();
                if(string.IsNullOrWhiteSpace(key) || key==DriverDefault || (rename && key==before))
                {note.Text="Укажи новое имя пресета.";note.Foreground=B(Amber);return;}
                dialog.Close(rename?"rename":"save");
            }
            var rename=Btn("Переименовать",()=>Finish(true),"Сохранить прежние параметры под новым именем без создания копии.");
            rename.IsVisible=before!=null;
            dialog.Content=Space(Stack(10,Wrap(q.Name,White),title,prefer,note,
                Row(8,Btn("Отмена",dialog.Close,"Закрыть без сохранения"),rename,
                    Btn("Сохранить",()=>Finish(false),"Введи другое имя, чтобы сохранить копию.","save",true))),18);
            var operation=await dialog.ShowDialog<string?>(this);
            if(operation==null || CurrentQueue?.Name!=q.Name)return;
            string name=title.Text!.Trim();
            await device.CheckQueue();
            var book=device.Read();
            if(operation=="rename")book=book.Rename(before!,name);
            else
            {
                if(unavailableChoices.Count!=0) throw new ArgumentException("Сначала проверь недоступные параметры.");
                if(book.Presets.ContainsKey(name) && !await Confirm("Замена пресета","Заменить параметры пресета «"+name+"»?"))return;
                var data=before==null?device.Snapshot():book.Presets[before];
                book=book.SaveJob(name,data,format.Name,parameters);
            }
            if(prefer.IsChecked==true)book=book.Prefer(name);
            else if(book.Preferred==name)book=book.Prefer(null);
            device.Write(book);
            chosenProfile[QueueKey(q)]=name;
            pickedPresets[q.Name]=name;
            drafts[DraftKey(format,QueueKey(q),name)]=settings;
            RefreshPresets();Summarize();
        }
        catch(Exception e){draftNote.Text=e.Message;draftNote.Foreground=B(Amber);}
    }

    bool paperTab,allMedia;
    Control DocumentSettings(StackPanel format,StackPanel output)
    {
        if(!DocumentRoute)return Card(Scroll(Stack(15,format,Rule(),output)));
        var content=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};
        var buttons=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch};
        var a=Scroll(format);var b=Scroll(output);
        void Tab(bool printer)
        {
            paperTab=printer;
            content.Content=printer?b:a;
            var layout=Btn("Размещение",()=>Tab(false),"Страницы, масштаб, поворот и компоновка.",primary:!printer);
            var paper=Btn("Бумага и качество",()=>Tab(true),"Формат листа, лоток, материал, дуплекс и параметры драйвера.",primary:printer);
            layout.HorizontalAlignment=paper.HorizontalAlignment=HorizontalAlignment.Stretch;
            buttons.Content=Col("*,6,1.25*",layout,new Border(),paper);
        }
        Tab(paperTab || Program.PaperShot);
        return Card(Rows("Auto,10,*",buttons,new Border(),content));
    }
}