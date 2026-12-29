namespace Audion.Print;

static class ColourChecks
{
    public static void Run(Action<bool,string> test)
    {
        static JobIcc Job(string name,string? file=null,string? input=null,string? intent=null)=>
            JobIcc.Create(new(){["Цветовой профиль"]=name,["Файл ICC"]=file??"",
                [JobIcc.Input]=input??"",[JobIcc.Intent]=intent??JobIcc.Intents[0]})!;
        static bool Fails(Action check)
        {
            try {check();return false;}
            catch(Exception e) when(e is InvalidDataException or IOException or ArgumentException){return true;}
        }
        test(JobIcc.Create(new())==null,"ICC off by default");
        using var srgb=Job("sRGB");
        byte[] source=[4,70,220,119,245,37,0,255,0,255,0,255,0,0,0,0];
        var dest=source.ToArray();
        srgb.Bind().Apply(dest,4);
        test(dest.SequenceEqual(source),"sRGB fallback preserves BGRA and alpha");
        test(Fails(()=>srgb.Bind(cmyk:true)),"no implicit CMYK assignment");
        test(Fails(()=>srgb.Bind([1,2,3])),"damaged embedded ICC");
        test(Fails(()=>Job("Свой ICC","missing-icc-test.icm")),"missing custom ICC");
        test(Fails(()=>Job("sRGB",intent:"other")),"invalid rendering intent");
        foreach(var method in JobIcc.Intents)
        {
            using var pipe=Job("Исходный",intent:method);
            pipe.Bind(pdf:true).Apply(dest,4);
            test(dest.SequenceEqual(source),"PDF sRGB "+method);
        }
        string swop=JobIcc.Standard(JobIcc.Swop);
        // Optional WORK check. Adobe profiles are never bundled or required for the build.
        if(!File.Exists(swop))return;
        using var proof=Job("CMYK");
        using var custom=Job("Свой ICC",swop);
        var a=source.ToArray();var b=source.ToArray();
        proof.Bind().Apply(a,4);custom.Bind().Apply(b,4);
        test(a.SequenceEqual(b) && !a.SequenceEqual(source) && a[3]==119,"named and custom SWOP proofs match");
        using var assigned=Job("sRGB",input:swop);
        test(Fails(()=>assigned.Bind()),"reject assignment of CMYK to RGB");
        test(Fails(()=>assigned.Bind(pdf:true)),"no profile reassignment of PDF");
        string file=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")+".tif");
        try
        {
            var bytes=File.ReadAllBytes(swop);
            byte[] ConvertTiff(JobIcc colour,bool embedded)
            {
                // One uncompressed CMYK strip, with or without TIFF tag 34675.
                using(var writer=new BinaryWriter(File.Create(file)))
                {
                    int tags=embedded?11:10, bits=8+2+12*tags+4, pixels=bits+8;
                    writer.Write((ushort)0x4949);writer.Write((ushort)42);writer.Write(8);
                    writer.Write((ushort)tags);
                    void Tag(ushort id,ushort type,int count,int value)
                    {writer.Write(id);writer.Write(type);writer.Write(count);writer.Write(value);}
                    Tag(256,4,1,4);Tag(257,4,1,1);Tag(258,3,4,bits);Tag(259,3,1,1);
                    Tag(262,3,1,5);Tag(273,4,1,pixels);Tag(277,3,1,4);Tag(278,4,1,1);
                    Tag(279,4,1,16);Tag(284,3,1,1);
                    if(embedded)Tag(34675,7,bytes.Length,pixels+16);
                    writer.Write(0);writer.Write(0x0008000800080008L);
                    writer.Write(source);
                    if(embedded)writer.Write(bytes);
                }
                using var pages=new WicPages(file,150,colour);
                pages.Select(1);
                byte[] rgb=new byte[320*70*4];
                pages.Band(new(0,0,320,70,false,1),0,70,rgb);
                return rgb;
            }
            var tagged=ConvertTiff(srgb,true);
            var manual=ConvertTiff(assigned,false);
            test(tagged.SequenceEqual(manual) && tagged.Distinct().Count()>10,"CMYK raw conversion before WIC resize");
        }
        finally {File.Delete(file);}
    }
}