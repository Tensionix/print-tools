namespace Audion.Print;

internal record DraftField(string Group,string Label,string Initial,string Tip,string[]? Choices=null,
    bool Redraw=false,string Placeholder="",string? When=null,string? EqualsValue=null)
{
    public bool Visible(Dictionary<string,string> values) => When==null || EqualsValue!.Split('|').Contains(values.GetValueOrDefault(When));
}

internal static class DraftCatalog
{
    public static DraftField[] Fields(DocumentType fmt,QueueInfo? queue,PrinterOptions? opts,bool roll,string[] widths,string? media)
    {
        const string formatPanel="format",output="output",colour="colour";
        bool documentRoute=OfficeProof.Available(fmt.Name,queue,roll) || queue!=null && fmt.Name is ("PDF" or "Изображения") && media!="CD/DVD";
        List<DraftField> fields=[];
        void Choice(string group,string label,string[] choices,string tip,bool redraw=false)
            => fields.Add(new(group,label,choices[0],tip,choices,redraw));
        void Entry(string group,string label,string initial,string tip,string placeholder="",string? when=null,string? equals=null)
            => fields.Add(new(group,label,initial,tip,Placeholder:placeholder,When:when,EqualsValue:equals));
        void AddColour(bool raster,bool canManage)
        {
            Choice(colour,"Цветовой профиль",Colour.Names,"Драйвер оставляет цвет без преобразования Audion. Исходный учитывает встроенный ICC и приводит изображение к sRGB. CMYK и Adobe RGB имитируются в sRGB.",true);
            Entry(colour,"Файл ICC","","Профиль для экранной пробы и подготовки RGB для GDI.",when:"Цветовой профиль",equals:"Свой ICC");
            if(!canManage)return;
            string active=string.Join('|',Colour.Names.Skip(1));
            if(raster)Entry(colour,JobIcc.Input,"","Пустое поле использует встроенный ICC. Для RGB без профиля принят sRGB. Файл заменяет входной ICC всех выбранных изображений.","Авто · из изображения","Цветовой профиль",active);
            fields.Add(new(colour,JobIcc.Intent,JobIcc.Intents[0],"Относительный сохраняет цвета внутри охвата. Перцепционный сжимает охват. Насыщенность подходит для диаграмм. Абсолютный имитирует белизну бумаги.",JobIcc.Intents,When:"Цветовой профиль",EqualsValue:active));
            fields.Add(new(colour,JobIcc.Black,"Да","Согласовать глубокие тени профилей. Для абсолютного метода отключена.",["Да","Нет"],When:"Цветовой профиль",EqualsValue:active));
        }
        void RollSelector()
        {
            bool hp=PlotQuality.Supported(queue);
            Choice(output,RollFeed.Key,RollFeed.Choices(opts,hp),hp?RollFeed.Tip:"Автоматическую подачу определяет драйвер плоттера.",true);
        }
        if(fmt==DocumentType.Packed)
        {
            Entry(formatPanel,RollOptions.WidthKey,"1050","Полезная ширина без полей. Для рулонов 610, 914 и 1067 мм обычно 595, 900 и 1050 мм.");
            Entry(formatPanel,RollOptions.LengthKey,"2000","Ограничивает длину размещения. Следующие листы переходят на новую ленту. Поля подачи добавляются отдельно.");
            Entry(formatPanel,RollOptions.GapKey,"0","Расстояние между целыми страницами. Ноль — встык, без линий реза.");
            Choice(formatPanel,RollOptions.RotateKey,["Разрешить","Запретить"],"Поворот целой страницы без изменения масштаба.");
            Choice(formatPanel,"Размер оригинала",["По DPI файла","Задать DPI"],"Для JPG, PNG и TIFF. Если в файле нет DPI, Windows может сообщить 96. Сверь размер перед печатью.",true);
            Entry(formatPanel,"DPI","300","Единое разрешение для изображений. Размеры PDF не меняются.",when:"Размер оригинала",equals:"Задать DPI");
            Choice(formatPanel,"Обработка PDF",["Сохранить вектор","Как изображение"],"Вывод полной страницы PDF. Для изменения яркости PDF выбери растровый вывод.");
            RollSelector();
            if(PlotQuality.Supported(queue))
            {
                Choice(output,"Бумага",["По профилю",..Roll.Papers],"Режим задания не меняет показания датчика.",true);
                fields.Add(new(output,PlotQuality.Label,PlotQuality.Best,PlotQuality.Tip,PlotQuality.Choices(null)));
            }
            if(opts?.Colour==true)Choice(output,"Режим цвета",["По профилю","Цветная","Чёрно-белая"],"Только для текущего тиража.");
            AddColour(true,true);
            Entry(colour,"Яркость","0","От −100 до +100. Для векторного PDF оставь 0.");
            return fields.ToArray();
        }
        bool disc = fmt.CanUseDisc && queue is {} printer && DocumentType.DiscPrinter(printer.Driver);
        if (disc) Choice(output,"Носитель",["Бумага","CD/DVD"],"Для дисков укажи печатную область и смещение центра.",true);
        bool discMode = disc && media=="CD/DVD";
        if(fmt.Name=="PowerPoint" && PresentationPdf.Supports(queue))
        {
            Entry(formatPanel,"Слайды","","Один диапазон или все слайды.","Все  ·  2–5");
            Choice(formatPanel,PresentationPdf.Quality,["Включить","Как в презентации","Выключить"],"Высокое качество печати в PowerPoint.");
            Choice(formatPanel,"Скрытые слайды",["Пропустить","Включить"],"Включать ли скрытые слайды в PDF.");
            return fields.ToArray();
        }
        if (fmt.Units != null)
            Entry(formatPanel,fmt.Units,"","Один диапазон для каждого выбранного документа. Пустое поле означает все позиции.","Все  ·  1–3, 5");
        switch (fmt.Name)
        {
            case "PDF":
                Choice(formatPanel,"Область страницы",["По рамке обрезки","Полная страница"],"CropBox или MediaBox исходного PDF.");
                Choice(formatPanel,"Обработка PDF",["Сохранить вектор","Как изображение"],"PDFium передаёт команды в GDI. Драйвер может растрировать отдельные элементы. Для коррекции яркости выбери «Как изображение»."); break;
            case "Изображения":
                Entry(formatPanel,"Страницы","","Для многостраничного TIFF. У одиночных изображений одна страница.","Все  ·  1–3, 5");
                Choice(formatPanel,"Подготовка",["PDF без потерь","Напрямую"],"Временный PDF без дополнительного сжатия с потерями. Для печати прозрачность сводится на белый, цвет выводится в RGB 8 бит на канал.");
                Choice(formatPanel,"Размер оригинала",["По DPI файла","Задать DPI"],"Масштаб оригинала до вписывания.",true);
                Entry(formatPanel,"DPI","300","Разрешение для расчёта физического размера.",when:"Размер оригинала",equals:"Задать DPI"); break;
            case "Word":
                Choice(formatPanel,"Содержимое",["Документ","Документ с исправлениями"],"Учитывать ли правки и примечания Word.");
                Choice(formatPanel,"Разделы",["Сохранить форматы разделов","Единый формат бумаги"],"Единый формат заменит размер и ориентацию всех разделов в копии на формат устройства. Нумерация страниц может измениться."); break;
            case "Excel":
                Choice(formatPanel,"Область",["Области печати книги","Используемые ячейки"],"Номера по порядку вкладок книги. Пустое поле выбирает все видимые листы.");
                Choice(formatPanel,"Разбиение",["Как в книге","Все столбцы на странице","Лист на странице"],"Способ размещения диапазона Excel."); break;
            case "PowerPoint":
                if(documentRoute)
                {
                    Choice(formatPanel,"Материал",["Слайды","Страницы заметок"],"Страницы заметок содержат слайд и текст докладчика.",true);
                    Choice(formatPanel,"Рамка слайда",["Нет","Да"],"Тонкая рамка PowerPoint вокруг слайда.");
                }
                Choice(formatPanel,"Высокое качество макета",["Как в презентации","Включить","Выключить"],
                    "Параметр печати PowerPoint «Высокое качество» (PrintOptions.HighQuality). Сохраняется в черновике отдельно от настроек драйвера.");
                fields.Add(new(formatPanel,"Слайдов на стороне","1","Число слайдов на одной стороне физического листа.",["1","2","3","4","6","9"],
                    When:documentRoute?"Материал":null,EqualsValue:"Слайды"));
                Choice(formatPanel,"Скрытые слайды",["Пропустить","Включить"],"Включение скрытых слайдов влияет на итоговый тираж."); break;
            case "CorelDRAW":
                Choice(formatPanel,"Область рисунка",["Страница","Все объекты"],"Рамка исходного чертежа или границы объектов."); break;
            case "MapInfo":
                Choice(formatPanel,"Рамка отчёта",["По объектам","Весь отчёт"],"Границы отчёта MapInfo.");
                break;
        }
        if(OfficeProof.Available(fmt.Name,queue,roll))
            Choice(formatPanel,"Обработка PDF",["Сохранить вектор","Как изображение"],"Для поправки яркости выбери «Как изображение».");
        if (discMode)
        {
            Entry(output,"Внешний диаметр, мм","118","Проверь печатную область конкретного диска.");
            Entry(output,"Внутренний диаметр, мм","22","Непечатаемая центральная область.");
            Entry(output,"Сдвиг X, мм","0","Смещение центра по горизонтали.");
            Entry(output,"Сдвиг Y, мм","0","Смещение центра по вертикали.");
            Choice(output,"Поверхность",["По профилю","Матовая","Глянцевая"],"Покрытие диска.");
        }
        else
        {
            if(documentRoute && !roll && fmt.Name!="PowerPoint")
            {
                var modes=new List<string>{Imposition.One,Imposition.Nup};
                if(opts?.Duplex==true) modes.Add(Imposition.Book);
                if(fmt.Name=="Изображения") modes.AddRange([Imposition.Repeat,Imposition.Mix]);
                Choice(formatPanel,Imposition.Layout,modes.ToArray(),"Брошюра автоматически выбирает альбомную ориентацию и короткий край. Разные изображения занимают соседние ячейки одного комплекта.",true);
                fields.Add(new(formatPanel,"Страниц на стороне","2","По порядку чтения, слева направо и сверху вниз.",["2","4","6","9","16"],When:Imposition.Layout,EqualsValue:Imposition.Nup));
                if(fmt.Name=="Изображения")
                {
                    const string tile=Imposition.Repeat+"|"+Imposition.Mix;
                    foreach(var (label,v) in new[]{("Ширина ячейки, мм","90"),("Высота ячейки, мм","50"),("Поля, мм","3"),("Зазор, мм","2")})
                        Entry(formatPanel,label,v,"Размеры в миллиметрах внутри доступной печатной области.",when:Imposition.Layout,equals:tile);
                    fields.Add(new(formatPanel,"Метки реза","Нет","Короткие метки снаружи углов изображения.",["Нет","Да"],When:Imposition.Layout,EqualsValue:tile));
                }
                fields.Add(new(formatPanel,"Разбор по копиям","Да","Да — полный документ на каждый экземпляр. Нет — повтор каждого листа вместе с его оборотом.",["Да","Нет"],When:Imposition.Layout,EqualsValue:string.Join('|',modes.Where(m=>m!=Imposition.Book))));
                fields.Add(new(formatPanel,"Порядок листов","Прямой","При обратном порядке обе стороны листа остаются вместе.",["Прямой","Обратный"],When:Imposition.Layout,EqualsValue:string.Join('|',modes.Where(m=>m!=Imposition.Book))));
            }
            Choice(formatPanel,"Масштаб",documentRoute?["Вписать","100%","Уменьшить только крупные",Imposition.Custom]:["Вписать","100%","Уменьшить только крупные"],"100% сохраняет действительный размер. Вписывание учитывает поля печати и размер ячейки.",documentRoute);
            if(documentRoute) Entry(formatPanel,Imposition.Percent,"100,0","Действительный размер умножается на этот процент. Шаг 0,1%.",when:"Масштаб",equals:Imposition.Custom);
            Choice(formatPanel,"Ориентация",["Авто","Книжная","Альбомная"],"Положение документа относительно носителя.");
            if (roll)
            {
                Choice(output,"Ширина печати",["Авто",..widths],"Доступные ширины из настроек плоттеров.");
                bool hp=documentRoute && PlotQuality.Supported(queue);
                if(documentRoute)RollSelector();
                Choice(output,"Бумага",["По профилю",..Roll.Papers],"Тип бумаги для задания.",hp);
                if(hp)fields.Add(new(output,PlotQuality.Label,PlotQuality.Best,PlotQuality.Tip,PlotQuality.Choices(null)));
                Choice(output,"Деление",["Целиком","Полосами"],"Пожелание для раскладки после получения размеров страниц.",true);
                Entry(output,"Нахлёст, мм",Request.DefaultOverlap.ToString(),"По умолчанию 0 мм. Для нахлёста укажи ширину общей полосы в мм.",when:"Деление",equals:"Полосами");
            }
            if (opts != null && (!roll || documentRoute))
            {
                Choice(output,"Формат бумаги",["По профилю",..opts.Forms.OrderBy(f=>f.Name=="A4"?0:f.Name=="A3"?1:2)
                    .Select(DocumentEngine.FormName).Distinct()],"Список форматов из драйвера Windows.");
                if(!roll)
                {
                    Choice(output,"Лоток",new[]{documentRoute?"По профилю":"Автоподача"}
                        .Concat(OfficeProof.IsOffice(fmt.Name)?["Автоподача"]:Array.Empty<string>())
                        .Concat(opts.Bins.Select(b=>b.Name).Where(n=>n.Length>0)).Distinct().ToArray(),"Доступные источники подачи по данным драйвера.");
                    var materials=opts.Advanced?.GetValueOrDefault("Тип бумаги");
                    Choice(output,"Тип бумаги",materials??["По профилю","Обычная","Плотная","Матовая","Глянцевая"],
                        materials==null?"Для отправки задай материал в пресете драйвера.":"Диапазон в г/м² соответствует режиму МФУ по SNMP. Проверь фактическую бумагу в лотке. Глянец задаётся отдельно.",true);
                    if(opts.Advanced?.GetValueOrDefault("Прокладка плёнки") is {} film)
                        fields.Add(new(output,"Прокладка плёнки","По профилю","Дополнительная бумага для разделения плёнок учитывается отдельно.",film,When:"Тип бумаги",EqualsValue:"Прозрачная плёнка"));
                }
                if (opts.Duplex) Choice(output,"Стороны",["Односторонняя","Дуплекс · длинный край","Дуплекс · короткий край"],"Каждый документ и каждый экземпляр начинаются с нового листа.");
                if (opts.Colour) Choice(output,"Режим цвета",["По профилю","Цветная","Чёрно-белая"],"Передача цвета для задания.");
                if (queue!.Driver.Contains("Kyocera",StringComparison.OrdinalIgnoreCase))
                {
                    if(opts.Advanced is {} extra)
                    {
                        foreach(var (label,choices) in extra)
                            if(label is not ("Тип бумаги" or "Прокладка плёнки"))
                                Choice("quality",label,choices,label=="Качество Kyocera"
                                    ?"Экран полутонов KX. Для плавных переходов выбери «Приоритет градации». Программа проверит выбор до печати."
                                    :"Выбор применяется только к этому заданию и проверяется драйвером.");
                    }
                    else
                    {
                        Choice(output,"Режим Kyocera",["По профилю","Текст и фотографии","Текст и графика"],"Запрос режима обработки драйвером Kyocera.");
                        Choice(output,"Глянцевый режим",["По профилю","Включить","Выключить"],"Желаемая настройка драйвера.");
                    }
                }
            }
        }
        AddColour(fmt.Name=="Изображения",documentRoute && !discMode);
        Entry(colour,"Яркость",roll && fmt.Name!="PDF" ? "15" : "0","Поправка яркости от −100 до +100. Для векторного PDF оставь 0.");
        return fields.ToArray();
    }

    public static long? Estimate(DocumentType fmt,bool disc,Dictionary<string,string> values,string[] paths,int runs)
    {
        if (disc) DocumentType.ValidateDisc(Num("Внешний диаметр, мм"),Num("Внутренний диаметр, мм"),Num("Сдвиг X, мм"),Num("Сдвиг Y, мм"));
        decimal Num(string key) => Program.Number(values[key]);
        if (values.ContainsKey("Нахлёст, мм") && Num("Нахлёст, мм") is <0 or >200) throw new ArgumentException("Проверь нахлёст, допустимо 0–200 мм.");
        if (values.ContainsKey("DPI") && (!int.TryParse(values["DPI"],out int dpi) || dpi<=0)) throw new ArgumentException("Укажи положительное целое DPI.");
        if(fmt.Name=="PowerPoint" && !values.ContainsKey("Яркость"))
        {
            if(runs!=1)throw new ArgumentException("Для PDF укажи один экземпляр.");
            if(values["Слайды"].Contains(','))throw new ArgumentException("Укажи один диапазон слайдов.");
            DocumentType.RangeCount(values["Слайды"]);
            return null;
        }
        if (!int.TryParse(values["Яркость"],out int brightness)) throw new ArgumentException("Укажи яркость от −100 до +100.");
        if(fmt==DocumentType.Packed)
        {
            RollOptions.Read(values);
            new Colour(values.GetValueOrDefault("Цветовой профиль","Драйвер"),brightness,Icc:values.GetValueOrDefault("Файл ICC")).Validate();
            if(brightness is < -100 or >100)throw new ArgumentException("Яркость от −100 до +100.");
            return null;
        }
        new Colour(values["Цветовой профиль"],brightness,Icc:values.GetValueOrDefault("Файл ICC")).Validate();
        int? n=fmt.Units==null ? null : DocumentType.RangeCount(values[fmt.Units]);
        if (fmt.Name=="Изображения") n=DocumentType.RangeCount(values["Страницы"]) ??
            (paths.Any(p=>Path.GetExtension(p).ToLowerInvariant() is ".tif" or ".tiff") ? null : 1);
        if (fmt.Name=="Excel" || fmt.Name=="PowerPoint" && values.GetValueOrDefault("Скрытые слайды")!="Включить") n=null;
        if(values.GetValueOrDefault("Масштаб")==Imposition.Custom) Imposition.Scale(values[Imposition.Percent]);
        var arrangement=values.GetValueOrDefault(Imposition.Layout);
        if(Imposition.Tiling(arrangement)) return null;
        if(arrangement==Imposition.Book) return DocumentType.SheetCount(n,paths.Length,runs,2,true);
        int perSide=arrangement==Imposition.Nup?Imposition.PerSide(values["Страниц на стороне"]):int.Parse(values.GetValueOrDefault("Слайдов на стороне","1"));
        bool duplex=values.GetValueOrDefault("Стороны")?.StartsWith("Дуплекс")==true;
        return DocumentType.SheetCount(n,paths.Length,runs,perSide,duplex);
    }
}
