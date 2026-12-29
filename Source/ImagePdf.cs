using System.IO.Compression;
using System.Text;
using System.Globalization;

namespace Audion.Print;

// One image XObject per page. Byte lengths use indirect objects so the encoder can stream.
internal static class ImagePdf
{
    static bool CanCopyJpeg(Stream file, PageSize size)
    {
        file.Position=0;
        int Word() => file.ReadByte()*256+file.ReadByte();
        if (Word()!=0xffd8) return false;
        while (file.Position<file.Length && file.ReadByte()==255)
        {
            int marker=file.ReadByte();
            while(marker==255) marker=file.ReadByte();
            int n=Word();
            if(n<2 || marker is -1 or 0xda or 0xd9) break;
            if(marker is 0xc0 or 0xc1 or 0xc2)
                return file.ReadByte()==8 && Word()==size.PixelsY && Word()==size.PixelsX && file.ReadByte()==3;
            if(marker==0xe2) return false; // embedded colour data requires separate handling
            file.Position+=n-2;
        }
        return false;
    }

    public static void Write(FileStream output, FileStream original,WicPages source,int[] selection,CancellationToken stop)
    {
        var offsets=new List<long>{0};
        void Text(string text)=>output.Write(Encoding.ASCII.GetBytes(text));
        void Object(string text)
        {
            offsets.Add(output.Position);
            Text($"{offsets.Count-1} 0 obj\n{text}\n");
        }
        Text("%PDF-1.5\n");
        Object("<< /Type /Catalog /Pages 2 0 R >>\nendobj");
        string kids=string.Join(' ',Enumerable.Range(0,selection.Length).Select(i=>$"{3+4*i} 0 R"));
        Object($"<< /Type /Pages /Count {selection.Length} /Kids [{kids}] >>\nendobj");
        foreach(int number in selection)
        {
            stop.ThrowIfCancellationRequested();
            var s=source.Select(number);
            int w=s.PixelsX,h=s.PixelsY, id=offsets.Count;
            if(!(s.MmX>0 && s.MmY>0) || Math.Max(s.MmX,s.MmY)>5080)
                throw new InvalidDataException("Для стороны длиннее 5080 мм выбери вывод «Напрямую» или задай DPI.");
            string x=(s.MmX*72/25.4).ToString("0.######",CultureInfo.InvariantCulture);
            string y=(s.MmY*72/25.4).ToString("0.######",CultureInfo.InvariantCulture);
            Object($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {x} {y}] /Resources << /XObject << /Im {id+2} 0 R >> >> /Contents {id+1} 0 R >>\nendobj");
            string draw=$"q {x} 0 0 {y} 0 0 cm /Im Do Q\n";
            Object($"<< /Length {draw.Length} >>\nstream\n{draw}endstream\nendobj");
            bool jpeg=!source.Managed && source.Count==1 && source.Upright && CanCopyJpeg(original,s);
            Object($"<< /Type /XObject /Subtype /Image /Width {w} /Height {h} /BitsPerComponent 8 /ColorSpace /DeviceRGB /Filter /{(jpeg?"DCT":"Flate")}Decode /Length {id+3} 0 R >>\nstream");
            long start=output.Position;
            if(jpeg)
            {
                original.Position=0;
                original.CopyTo(output);
            }
            else
            {
                using var zip=new ZLibStream(output,CompressionLevel.Fastest,true);
                var natural=new Placement(0,0,w,h,false,1);
                DocumentEngine.Bands(source,natural,0,stop,(bytes,_,rows)=>
                {
                    for(int i=0,j=0;i<rows*w*4;i+=4)
                    {
                        byte blue=bytes[i], green=bytes[i+1], red=bytes[i+2];
                        bytes[j++]=red; bytes[j++]=green; bytes[j++]=blue;
                    }
                    zip.Write(bytes,0,rows*w*3);
                });
            }
            long length=output.Position-start;
            Text("\nendstream\nendobj\n");
            Object($"{length}\nendobj");
        }
        long xref=output.Position;
        if(xref>=10000000000L) throw new IOException("Слишком большой временный PDF. Выбери прямой вывод.");
        Text($"xref\n0 {offsets.Count}\n0000000000 65535 f \n");
        foreach(var offset in offsets.Skip(1)) Text($"{offset:D10} 00000 n \n");
        Text($"trailer\n<< /Size {offsets.Count} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        output.Flush(); output.Position=0;
    }
}
