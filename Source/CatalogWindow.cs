using Avalonia;
using Avalonia.Controls;
using static Audion.Print.Ui;
namespace Audion.Print;

public sealed partial class PlannerWindow
{
    bool catalogOpen=Program.CatalogShot, catalogWorking, showArchive;
    string catalogFilter=Program.CatalogFilter??"", catalogMessage="";
    void OpenCatalog()
    {
        catalogOpen=true;
        DrawCatalog();
        if(PrinterCatalog.Read().At==default && Program.Shot==null)RefreshCatalog();
    }
    async void RefreshCatalog()
    {
        if(catalogWorking || Program.Shot!=null)return;
        catalogWorking=true;catalogMessage="Проверяю подключения Windows, общие очереди и модели при совпадении IP…";DrawCatalog();
        try {await PrinterCatalog.Discover(true);catalogMessage="";RefreshQueues();}
        catch(Exception ex){catalogMessage=ex.Message;}
        finally {catalogWorking=false;if(tab==3 && catalogOpen)DrawCatalog();}
    }
    async void ChangeCatalog(PrinterCard c,PrinterPath? p)
    {
        if(catalogWorking || Program.Shot!=null)return;
        bool add=p?.Installed==false;
        if(p!=null)
        {
            var win=new Window{Title=add?"Подключить принтер":"Отключить принтер",Width=575,SizeToContent=SizeToContent.Height,
                WindowStartupLocation=WindowStartupLocation.CenterOwner,CanResize=false,Background=B(Ui.Panel)};
            win.Content=Card(Stack(14,Wrap(p.Name,White),Wrap(p.Driver+"   ·   "+(p.Ip??"IP неизвестен")+(c.Identity?.Model is string model?"   ·   "+model:"")),
                Wrap(add?"Windows подключит эту общую очередь на текущем компьютере. Может потребоваться установка драйвера.":
                    "Будет отключено только подключение этого компьютера. На сервере принтер останется доступен.",Amber),
                Row(10,Btn("Отмена",()=>win.Close(false),"Вернуться в каталог."),
                    Btn(add?"Подключить":"Отключить",()=>win.Close(true),"Подтвердить изменение в Windows."))));
            if(!await win.ShowDialog<bool>(this))return;
        }
        catalogWorking=true;catalogMessage="Обновляю каталог…";DrawCatalog();
        try
        {
            if(p==null)await PrinterCatalog.Archive(c.Id,!c.Archived);
            else {await PrinterCatalog.ChangeConnection(c,p,add);RefreshQueues();}
            catalogMessage=p==null?"":add?"Подключение подтверждено в Windows.":"Подключение отключено в Windows.";
        }
        catch(Exception ex){catalogMessage=ex.Message;}
        finally {catalogWorking=false;if(tab==3 && catalogOpen)DrawCatalog();}
    }
    void DrawCatalog()
    {
        var catalog=PrinterCatalog.Read();
        var search=new TextBox{Text=catalogFilter,PlaceholderText="Название, IP, сервер или драйвер",MinHeight=36};
        var items=Stack(9);
        var summary=Txt("",13,Soft);
        var head=Stack(9,Col("Auto,16,*,10,Auto,10,Auto",Btn("К устройствам",()=>{catalogOpen=false;DrawSetup();},"Вернуться к установленным принтерам."),
            new Border(),search,new Border(),Btn(showArchive?"К каталогу":"Архив",()=>{showArchive=!showArchive;DrawCatalog();},"Архив хранится только в Print Tools."),
            new Border(),Btn("Поиск в сети",RefreshCatalog,"Проверить Windows, серверы печати и опубликованные в домене очереди. Без установки.","refresh")),summary);
        if(catalogMessage.Length>0)head.Children.Add(Wrap(catalogMessage,Amber));
        if(catalog.Warnings.Length>0)head.Children.Add(Wrap("Неполные сведения · "+string.Join(", ",catalog.Warnings),Amber));
        var scroll=Scroll(items);
        void Filter()
        {
            items.Children.Clear();scroll.Offset=default;
            int installed=0;
            foreach(var c in catalog.Cards.Where(c=>c.Archived==showArchive))
            {
                if(!(c.Identity?.Model?.Contains(catalogFilter.Trim(),StringComparison.OrdinalIgnoreCase)??false) && !c.Paths.Any(p=>$"{p.Name} {SupplyAlert.Place(p.Name)} {p.Ip} {p.Driver} {p.Port} {p.Version}".Contains(catalogFilter.Trim(),StringComparison.OrdinalIgnoreCase)))continue;
                if(c.Installed)installed++;
                var first=c.Paths[0];
                string label=c.Installed?"Установлен":!first.Current?"Нет свежих данных":first.Source=="Directory"?"Только в домене":"На сервере";
                var status=c.Installed?Pill(label):Pill(label,Soft,"#233447");
                var group=Stack(9,Col("*,170,190,Auto",Wrap(SupplyAlert.Place(c.Name),White),Txt(first.Ip??"IP неизвестен",14,Accent),status,
                    Btn(c.Archived?"Вернуть":"В архив",()=>ChangeCatalog(c,null),"Меняет видимость в каталоге. Подключения Windows сохраняются.")));
                if(c.DifferentDrivers)
                {
                    if(c.Identity is {Model:not null} identity)
                        group.Children.Add(Wrap($"Модель устройства   ·   {identity.Model}   ·   {identity.Source}   ·   {identity.CheckedAt:HH:mm:ss}",Mint));
                    if(c.NeedsReview)group.Children.Add(Wrap(c.Identity?.Note??(c.Identity==null?"Обнови поиск для проверки модели.":"Однозначно выбрать драйвер не удалось. Проверь модель вручную."),Amber));
                    if(c.Installed)group.Children.Add(Wrap("Уже установлено подключение к этому IP. Драйвер сохранён."));
                }
                foreach(var p in c.Paths)
                {
                    var source=!p.Current?"Нет в последнем поиске":p.Installed?"Windows":p.Source=="Directory"?"Домен":"Сервер";
                    var info=Stack(4,Wrap(source+"   ·   "+p.Name,p.Current?White:Soft),
                        Wrap(string.Join("   ·   ",new[]{p.Driver,p.Version,p.Port==p.Ip?null:p.Port,p.Status!=null?State(p.Status):null}.Where(s=>!string.IsNullOrWhiteSpace(s)))));
                    if(p.Current && c.ModelQueue!=null && p.Source!="Directory")
                    {
                        bool match=c.ModelQueue==p.Name;
                        info.Children.Add(Wrap(match?"Драйвер соответствует модели":p.Installed?
                            "Точное соответствие установленного драйвера не подтверждено.":"Соответствие модели не подтверждено.",match?Mint:Soft));
                    }
                    Control action=new Border();
                    if(c.CanDisconnect(p,primary))
                        action=Btn("Отключить",()=>ChangeCatalog(c,p),"Отключить эту сетевую очередь только на текущем компьютере.");
                    else if(c.CanConnect(p))action=Btn("Подключить",()=>ChangeCatalog(c,p),"Повторно проверить адрес и при разных драйверах сверить модель устройства.");
                    else if(c.Installed && !p.Installed && p.Current)action=Txt("Уже подключён по IP",13,Mint);
                    group.Children.Add(Col("*,12,Auto",info,new Border(),action));
                }
                items.Children.Add(Card(group));
            }
            summary.Text=(showArchive?"Архив":"Каталог")+$"   ·   Показано {items.Children.Count}   ·   Установлено {installed}   ·   "+
                (catalog.At==default?"Поиск ещё не выполнялся":catalog.At.ToString("dd.MM.yyyy HH:mm"))+"   ·   Один IP объединяет подключения";
            if(items.Children.Count==0 && !catalogWorking)items.Children.Add(Wrap(showArchive?"В архиве нет совпадений.":"Нет совпадений. Проверь фильтр или запусти поиск в сети."));
        }
        search.TextChanged+=(_,_)=>{catalogFilter=search.Text??"";Filter();};
        Filter();pages.Content=Rows("Auto,12,*",head,new Border(),scroll);
    }
}
