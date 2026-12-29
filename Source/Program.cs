using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;
using Avalonia.Styling;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Encodings.Web;
namespace Audion.Print;

public static class Program
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };
    public static string Local => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "Local"));
    public static string Default => Path.Combine(Local, "raduzhny.json");
    public static int InitPage;
    internal static string? CatalogFilter;
    internal static string? ExpandDevice;
    internal static bool CatalogShot;
    internal static bool HistoryShot;
    internal static int? RepeatShot;
    internal static bool PaperShot;
    public static string? Shot;
    internal static string[]? PrintShot;
    public static string? Input;
    internal static PrintDraft? InitialDraft;
    public static Request Load(string file)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(file));
        var root = doc.RootElement;
        if (root.TryGetProperty("input", out var input))
        {
            if (root.GetProperty("schema").GetInt32() is not (1 or 2)) throw new InvalidDataException("Неизвестная версия плана");
            root = input;
        }
        var request = root.Deserialize<Request>(Json) ?? throw new InvalidDataException("Пустой запрос");
        string folder = Path.GetDirectoryName(Path.GetFullPath(file))!;
        return request with { Files = request.Files.Select(f => Path.GetFullPath(f, folder)).ToArray() };
    }
    public static Sheet[] Read(Request req)
    {
        var all = req.Files.SelectMany(Workspace.Read).ToArray();
        if (req.ReportIds == null) return all;
        var picked = all.Where(s => req.ReportIds.Contains(s.Id)).ToArray();
        if (!picked.Select(s => s.Id).SequenceEqual(req.ReportIds))
            throw new InvalidDataException("WOR изменился или недоступен. Откройте исходные документы повторно.");
        return picked;
    }
    static void Emit(object o) => Console.WriteLine(JsonSerializer.Serialize(o, Json));
    public static decimal Number(string s) => decimal.Parse(s.Replace(',', '.'), NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);

    [STAThread]
    public static int Main(string[] args)
    {
        CultureInfo.CurrentCulture = new CultureInfo("ru-RU");
        Console.OutputEncoding = new UTF8Encoding(false);
        try
        {
            switch (args.FirstOrDefault())
            {
                case "--office-worker": Emit(OfficeWorker.Run());return 0;
                case "help": Emit(new {commands=Automation.Commands}); return 0;
                case "describe" when args.Length<=2: Emit(Automation.Describe(args.ElementAtOrDefault(1))); return 0;
                case "devices" when args.Length==1:
                    var equipment=Automation.EquipmentNow();
                    Emit(new {equipment,primary=DefaultPrinter.Current(),queues=Automation.Queues().Select(q=>new {
                        q.Name,q.Active,q.Status,count=q.Live().Count,q.Driver,q.Version,q.Port,q.Ip })}); return 0;
                case "profiles" when args.Length==2: Emit(Automation.Profiles(args[1])); return 0;
                case "prepare" when args.Length is 2 or 3: Emit(Automation.Prepare(args[1],args.ElementAtOrDefault(2))); return 0;
                case "--paper-shot" when args.Length==3:
                    PaperShot=true; Shot=args[2]; goto case "gui-draft";
                case "--draft-shot" when args.Length==3:
                    Shot=args[2]; goto case "gui-draft";
                case "gui-draft":
                    if(args.Length!=2 && Shot==null) throw new ArgumentException("gui-draft <задание.json>");
                    InitialDraft=Materials.Read<PrintDraft?>(args[1],null)??throw new IOException("Не найден черновик.");
                    InitialDraft.Validate(); break;
                case "document-preview" or "colour-proof" when args.Length is 3 or 5:
                    Emit(Automation.Preview(args[1],args[2],args.Length==5?int.Parse(args[3]):1,args.Length==5?int.Parse(args[4]):1,args[0]=="colour-proof")); return 0;
                case "visualize" when args.Length is 2 or 3: Emit(Automation.Visualize(args[1],args.ElementAtOrDefault(2))); return 0;
                case "stats" or "history" when args.Length is 1 or 3: Emit(JournalReport.Run(args)); return 0;
                case null: case "gui": Input = args.ElementAtOrDefault(1); break;
                case "--map-shot" when args.Length is 3 or 4:
                    if(args.Length==4)RepeatShot=int.Parse(args[3]);
                    InitPage=5; goto case "--snapshot";
                case "--a1-shot": InitPage = 4; goto case "--snapshot";
                case "--stats-shot": InitPage = 1; goto case "--snapshot";
                case "--queue-shot": InitPage = 2; goto case "--snapshot";
                case "--history-shot": HistoryShot=true; InitPage = 1; goto case "--snapshot";
                case "--catalog-shot": CatalogShot=true; CatalogFilter=args.ElementAtOrDefault(2); Shot=args[1]; InitPage=3; break;
                case "--setup-shot":
                    InitPage=3;
                    if(args.Length<=2 || args[2].EndsWith(".json",StringComparison.OrdinalIgnoreCase))goto case "--snapshot";
                    Shot=args[1]; ExpandDevice=args[2]; break;
                case "--print-shot" when args.Length is 4 or 5:
                    Shot = args[1]; PrintShot = args[2..]; break;
                case "a1-send" when args.Length == 3 && args[2] == "--confirm-02-A1-HP7100L":
                    var submitted = ControlA1.Run(args[1]).GetAwaiter().GetResult();
                    Emit(submitted); return submitted.JobId == null ? 4 : 0;
                case "a1-right-proof" when args.Length == 2:
                    Emit(RightA1.Output(args[1], false).GetAwaiter().GetResult()); return 0;
                case "a1-right-send" when args.Length == 3 && args[2] == "--confirm-02-A1-HP7100R-1067":
                    Emit(RightA1.Output(args[1], true).GetAwaiter().GetResult()); return 0;
                case "a1-right-check" when args.Length == 1:
                    Emit(RightA1.Prepare().GetAwaiter().GetResult()); return 0;
                case "a1-status" when args.Length == 1:
                    Emit(new { reserved = ControlA1.Reserved, attempt = ControlA1.LastAttempt() }); return 0;
                case "a1-check" when args.Length == 1:
                    Emit(ControlA1.Run().GetAwaiter().GetResult()); return 0;
                case "hp-mode-check" when args.Length == 1:
                    Emit(RightA1.TestModes().GetAwaiter().GetResult()); return 0;
                case "driver-check":
                    var queue = QueueInfo.Read().GetAwaiter().GetResult().Single(q => q.Active && q.Name == args[1]);
                    Emit(new DriverProfiles(queue).Inspect()); return 0;
                case "paper" when args.Length<=2:
                    var paperQueues=Automation.Queues().Where(q=>KyoceraPaper.Supported(q) &&
                        (args.Length==1 || q.Name.Equals(args[1],StringComparison.OrdinalIgnoreCase))).ToArray();
                    if(args.Length==2 && paperQueues.Length==0)throw new ArgumentException("Нет такой очереди Kyocera KX.");
                    Emit(Task.WhenAll(paperQueues.Select(q=>Task.Run(()=>{
                        var rows=Probe.ForQueue(q).Paper??[];
                        return new {q.Name,place=SupplyAlert.Place(q.Name),q.Active,available=rows.Length>0,paper=rows};
                    }))).GetAwaiter().GetResult());return 0;
                case "supplies":
                    var devices = QueueInfo.Read().GetAwaiter().GetResult().Where(q => q.Ip != null).ToArray();
                    var supplies=Task.WhenAll(devices.Select(async q=>{
                        var levels=await q.Levels();
                        return new {q.Name,q.Version,place=SupplyAlert.Place(q.Name),levels,alert=SupplyAlert.For(q,levels)};
                    })).GetAwaiter().GetResult();
                    Emit(supplies); return 0;
                case "--snapshot": Shot = args[1]; Input = args.ElementAtOrDefault(2); break;
                case "catalog": Emit(PrinterCatalog.Read());return 0;
                case "catalog-refresh": Emit(PrinterCatalog.Discover(true).GetAwaiter().GetResult());return 0;
                case "server-queue": Emit(ServerQueue.Read().GetAwaiter().GetResult());return 0;
                case "device-queue": Emit(DeviceQueue.All(Automation.Queues()).GetAwaiter().GetResult());return 0;
                case "queue": Emit(QueueInfo.Read().GetAwaiter().GetResult().Select(q=>q.Live())); return 0;
                case "rolls":
                    var plotters = QueueInfo.Read().GetAwaiter().GetResult().Where(q => q.Active && q.Name is "HP 7100 L" or "HP 7100 R");
                    Emit(Task.WhenAll(plotters.Select(async q => new { q.Name, Rolls = await HpMedia.Read(q) })).GetAwaiter().GetResult()); return 0;
                case "widths":
                    var widths = Probe.Both().Select(q => new { q.Name, Widths = q.Widths() }).ToArray();
                    Emit(widths); return widths.All(x => x.Widths.Take(3).All(w => w.Error == null)) ? 0 : 3;
                case "printers":
                    var data = Probe.Both(args.Length switch
                    {
                        1 => null,
                        4 => new(int.Parse(args[1]), "Проверка", (double)Number(args[2]), (double)Number(args[3])),
                        _ => throw new ArgumentException("printers [код ширина_мм длина_мм]")
                    });
                    Emit(data); return data.All(x => x.Match) ? 0 : 3;
                case "mapinfo-repeat" when args.Length==2:
                    Emit(MapRepeat.Inspect(args[1])); return 0;
                case "mapinfo-strips" when args.Length==2:
                    var stripInput=Load(args[1]);
                    Emit(new {calculationOnly=true,strips=MapStrip.From(Layout.Solve(stripInput,Read(stripInput)))}); return 0;
                case "mapinfo-proof" when args.Length is 2 or 3:
                    Emit(MapRun.Proof(args[1],args.ElementAtOrDefault(2)).GetAwaiter().GetResult()); return 0;
                case "capacity":
                case "check":
                case "plan":
                    Request req = args.Length switch
                    {
                        1 => Load(Default),
                        2 when args[1].EndsWith(".json", StringComparison.OrdinalIgnoreCase) => Load(args[1]),
                        _ => new Request { Files = args[1..].Select(Path.GetFullPath).ToArray() }
                    };
                    var sheets = Read(req);
                    if (args[0] == "capacity") { Emit(Layout.HowMany(req, sheets)); return 0; }
                    var plan = Layout.Solve(req with { ReportIds = sheets.Select(s => s.Id).ToArray() }, sheets);
                    if (args[0] == "plan") Emit(plan);
                    else Emit(new
                    {
                        plan.Schema,
                        plan.CalculationOnly,
                        plan.Fits,
                        plan.StockConfirmed,
                        plan.WidthChecks,
                        plan.Usage,
                        plan.Prepare,
                        plan.Estimate,
                        plan.LongPairs,
                        plan.SuggestHelper,
                        plan.Warnings,
                        sheets = plan.Sheets.Select(s => new { s.Sheet.Name, s.Sheet.Layout, s.Sheet.Bounds, s.Sheet.Outside, choices = s.Choices.Length })
                    });
                    return plan.Fits ? 0 : 3;
                case "presentation-pdf" when args.Length==3:
                    var slides=Materials.Read<PrintDraft?>(args[1],null)??throw new IOException("Не найден черновик.");
                    Emit(new {saved=PresentationPdf.Export(slides,args[2]).GetAwaiter().GetResult()}); return 0;
                case "document-proof" when args.Length==4 && args[2]=="--side" && int.TryParse(args[3],out var sideNumber) && sideNumber>0:
                    Emit(DocumentEngine.Proof(args[1],false,sideNumber-1).GetAwaiter().GetResult());return 0;
                case "document-proof" when args.Length == 2 || args.Length==3 && args[2]=="--check-forms":
                    Emit(DocumentEngine.Proof(args[1],args.Length==3).GetAwaiter().GetResult()); return 0;
                case "self-test" when args.Length is 3 or 4 && args[1]=="--office-output":
                    Emit(DocumentEngine.CheckOfficeOutput(args[2],args.Length==4?int.Parse(args[3])-1:null).GetAwaiter().GetResult()); return 0;
                case "self-test": Emit(Checks.Run()); return 0;
                default: throw new ArgumentException("Проверь команду и аргументы. "+Automation.Commands);
            }
            return AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont()
                .StartWithClassicDesktopLifetime([]);
        }
        catch (Exception e) { Emit(new { error = e.Message }); return 2; }
    }
}

public class App : Application
{
    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        using var stream = typeof(App).Assembly.GetManifestResourceStream("app.ico")!;
        Styles.Add(new Style(s => s.Is<Window>())
        {
            Setters = { new Setter(Window.IconProperty, new WindowIcon(stream)) }
        });
        RequestedThemeVariant = ThemeVariant.Dark;
    }
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime d)
            d.MainWindow = new PlannerWindow();
        base.OnFrameworkInitializationCompleted();
    }
}
