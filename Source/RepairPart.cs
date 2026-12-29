namespace Audion.Print;

// Coordinates are relative to the saved layout, including any seam overlap.
// A clockwise 90° turn puts the original bottom at the start of the roll width.
internal record RepairPart(string Title,Box Region,Strip Strip,int Index)
{
    public static RepairPart From(Sheet sheet,Variant layout,int index)
    {
        var part=layout.Parts[index];
        return From(sheet,part,layout.Rotated,index,layout.Parts.Length,layout.Scale,layout.Across);
    }
    internal static RepairPart From(Sheet sheet,Strip part,bool rotated,int index,int count,decimal scale,decimal across)
    {
        if(index<0 || index>=count || scale<=0 || part.Start<0 || part.End>across || part.End<=part.Start)
            throw new InvalidDataException("Неверные границы полосы в журнале.");
        var bounds=sheet.Bounds;
        decimal a=part.Start/scale,b=part.End/scale;
        var region=rotated
            ?bounds with {Y=Math.Max(bounds.Y,bounds.Bottom-b),Bottom=bounds.Bottom-a}
            :bounds with {X=bounds.X+a,Right=Math.Min(bounds.Right,bounds.X+b)};
        var title=count==1?"Весь лист":index==0?rotated?"Нижняя":"Левая":
            index==count-1?rotated?"Верхняя":"Правая":"Средняя";
        return new(title,region,part,index);
    }
    public static async Task CheckOriginal(Sheet sheet)
    {
        if(!File.Exists(sheet.File))throw new IOException("Исходный WOR недоступен. Проверь, не был ли он перемещён.");
        var same=await Task.Run(()=>Workspace.Read(sheet.File).Any(s=>s.Id==sheet.Id && s.Bounds==sheet.Bounds));
        if(!same)throw new IOException("WOR изменился. Для допечатки нужен прежний рабочий набор.");
    }
}