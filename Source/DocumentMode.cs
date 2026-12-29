namespace Audion.Print;

public sealed partial class DriverProfiles
{
    internal byte[] ForDocument(string? preset, Dictionary<string,string> settings, PrinterOptions options, KyoceraHalftone halftone) => Open(p =>
    {
        var mode = preset == null ? UserMode(p) ?? Mode(p,null,0,false)! :
            Read().Presets.TryGetValue(preset,out var saved) ? saved.ToArray() : throw new IOException("Пресет недоступен.");
        if (BitConverter.ToUInt16(mode,68)<102) throw new IOException("Неполный DEVMODE.");
        int flags = BitConverter.ToInt32(mode,72);
        var requested = new List<(int Offset,short Value,string Name,int Flag)>();
        void Set(int flag,int offset,int value,string name)
        {
            flags|=flag;
            var v=checked((short)value);
            BitConverter.TryWriteBytes(mode.AsSpan(offset),v);
            requested.Add((offset,v,name,flag));
        }
        // One copy per spool job. Never multiply by the driver's saved copy count.
        Set(0x100,86,1,"Экземпляры");
        if ((flags & 16)!=0) Set(16,84,100,"Масштаб");
        var paper=settings.GetValueOrDefault("Формат бумаги","По профилю");
        if (paper!="По профилю")
        {
            var form=options.Forms.SingleOrDefault(f=>DocumentEngine.FormName(f)==paper)
                ?? throw new IOException("Драйвер не подтвердил формат бумаги.");
            flags &= ~0x1000c;
            Set(2,78,form.Id,"Формат бумаги");
        }
        var tray=settings.GetValueOrDefault(RollFeed.Key,settings.GetValueOrDefault("Лоток","По профилю"));
        if(tray==RollFeed.Auto)tray=options.Bins.Any(b=>b.Id==7)?"Автоподача":"По профилю";
        if (tray!="По профилю")
            Set(512,88,tray=="Автоподача"?7:options.Bins.SingleOrDefault(b=>b.Name==tray)?.Id ??
                throw new IOException("Источник подачи недоступен."),settings.ContainsKey(RollFeed.Key)?RollFeed.Key:"Лоток");
        var orientation=settings.GetValueOrDefault("Ориентация","Авто");
        if(orientation!="Авто") Set(1,76,orientation=="Книжная"?1:2,"Ориентация");
        var colour=settings.GetValueOrDefault("Режим цвета","По профилю");
        if(colour!="По профилю") Set(2048,92,colour=="Цветная"?2:1,"Режим цвета");
        var sides=settings.GetValueOrDefault("Стороны","Односторонняя");
        if(options.Duplex || sides!="Односторонняя")
            Set(4096,94,sides switch { "Односторонняя"=>1,"Дуплекс · длинный край"=>2,_=>3 },"Стороны");
        BitConverter.TryWriteBytes(mode.AsSpan(72),flags);
        var result=Mode(p,mode,0,false)!;
        var quality=settings.GetValueOrDefault(PlotQuality.Label);
        string? material=settings.GetValueOrDefault("Бумага","По профилю");
        if(material=="По профилю")material=null;
        if(quality!=null || material!=null)
        {
            if(!PlotQuality.Supported(device))throw new IOException("Для этой очереди выбери режим в профиле драйвера.");
            using var hp=new HpTicket(name);
            result=hp.ForPlot(result,quality,material,converted=>
            {
                // The ticket provider can replace a Windows form with an equivalent HP identifier.
                // Keep the original format, tray, orientation, scale, copies and colour for this job.
                if(!Compatible(result,converted))throw new IOException("HP изменил структуру параметров.");
                if(BitConverter.ToUInt16(converted,68)<166)throw new IOException("Неполный формат HP.");
                Array.Copy(result,72,converted,72,18);
                Array.Copy(result,92,converted,92,4);
                Array.Copy(result,102,converted,102,64);
                return Mode(p,converted,0,false)!;
            });
        }
        bool kx=device.Driver.Contains("Kyocera",StringComparison.OrdinalIgnoreCase);
        bool custom=KyoceraTicket.Requested(settings);
        if(custom && !kx)throw new IOException("Для этой очереди выбери материал и качество через профиль драйвера.");
        if(kx && (custom || preset!=null || settings.GetValueOrDefault(Imposition.Layout,Imposition.One)!=Imposition.One))
        {
            using var ticket=new KyoceraTicket(name);
            if(custom) result=ticket.Apply(result,settings,updated=>Mode(p,updated,0,false)!,
                (copy,option)=>halftone.Select(copy,option,
                    (input,choice)=>KyoceraHalftone.Configure(this,input,choice)));
            ticket.CheckLayout(result);
        }
        foreach(var (offset,value,label,flag) in requested)
            if(BitConverter.ToInt16(result,offset)!=value ||
                (flag!=256 && (BitConverter.ToInt32(result,72)&flag)==0))
                throw new IOException($"Драйвер не подтвердил «{label}». Проверь пресет и формат.");
        return result;
    });
}
