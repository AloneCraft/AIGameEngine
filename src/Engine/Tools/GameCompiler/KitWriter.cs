using System.Collections.Immutable;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Compiler;

/// <summary>
/// 発行したブラウザー用の土台と、普通のビルドがコンパイラーへ渡す引数から、<see cref="KitIndex"/> の束を作る。
/// 束の中のゲームの dll は、違いを当てられるように、ここで最適化せずに作り直す。
/// </summary>
public static class KitWriter{
    /// <summary>縮めても大きさがほとんど変わらない物は、読むのが速いようにそのまま置く。</summary>
    private const double WorthPacking=.9;

    /// <summary>別のプロセスとして呼ばれたとき。引数は、コンパイラーの引数のファイル、ゲーム、エンジン、発行した wwwroot、束を置くフォルダー、残りはシーンから別のデータを作る部品の名前。</summary>
    internal static int Run(string[] Arguments){
        Console.OutputEncoding=new UTF8Encoding(false);
        if(Arguments is not [var Lines,var Game,var Engine,var Pages,var To,..var Baked]){
            Console.Error.WriteLine(T("束を作るための引数が足りません。","Not enough arguments to make the bundle.","Faltan argumentos para crear el paquete.","生成包的参数不足。","번들을 만들 인수가 부족합니다."));
            return 2;
        }
        var Failed=false;
        foreach(var Item in Write(File.ReadAllLines(Lines),Game,Engine,Pages,Baked,To).Where(Item=>Item.IsError)){
            Failed=true;
            Console.Error.WriteLine(Item);
        }
        if(Failed){return 1;}
        return 0;
    }

    /// <param name="Lines">コンパイラーの引数。1 行に 1 つ。</param>
    /// <param name="Game">ゲームのフォルダー。</param>
    /// <param name="Engine">エンジンのフォルダー。</param>
    /// <param name="Pages">発行した <c>wwwroot</c>。</param>
    /// <param name="Baked">シーンから別のデータを作る部品の名前。</param>
    /// <param name="To">束を置くフォルダー。</param>
    public static IReadOnlyList<GameDiagnostic> Write(IEnumerable<string> Lines,string Game,string Engine,string Pages,IEnumerable<string> Baked,string To){
        Game=Path.GetFullPath(Game);
        var Arguments=CSharpCommandLineParser.Default.Parse(Lines.Where(Line=>Line.Length>0),Game,sdkDirectory:null);
        var Bad=Arguments.Errors.FirstOrDefault(Error=>Error.Severity==DiagnosticSeverity.Error);
        if(Bad!=null){throw new InvalidDataException(T("コンパイルの設定を読めません。","Cannot read the compile settings. ","No se puede leer la configuración de compilación. ","无法读取编译设置。","컴파일 설정을 읽을 수 없습니다. ")+Bad.GetMessage());}
        var Name=Arguments.CompilationName??Path.GetFileNameWithoutExtension(Arguments.OutputFileName)??throw new InvalidDataException(T("コンパイルの設定に、作る dll の名前がありません。","The compile settings have no name for the dll to create.","La configuración de compilación no indica el nombre del dll que hay que crear.","编译设置中没有要生成的 dll 名称。","컴파일 설정에 만들 dll의 이름이 없습니다."));
        string Full(string Item)=>Path.GetFullPath(Item,Game);
        var Places=new KitPlaces(Game,Engine);
        Directory.CreateDirectory(To);
        // 途中で止まったときに、前の束と新しい束が混ざらないようにする。目次は最後に書く。
        File.Delete(Path.Combine(To,"kit.json"));
        using var Bin=new FileStream(Path.Combine(To,"kit.bin"),FileMode.Create,FileAccess.ReadWrite);
        var Contents=new Dictionary<string,byte[]>(StringComparer.Ordinal);
        KitEntry Add(string Called,byte[] Bytes){
            var Packed=Pack(Bytes);
            var Small=Packed.Length<Bytes.Length*WorthPacking;
            if(!Small){Packed=Bytes;}
            var Entry=new KitEntry(Called,Bin.Position,Packed.Length,Small);
            Bin.Write(Packed);
            return Entry;
        }
        KitEntry AddFile(string From){
            var Called=Places.Name(From);
            var Bytes=File.ReadAllBytes(From);
            Contents[Called]=Bytes;
            return Add(Called,Bytes);
        }
        KitEntry AddText(string From){
            var Called=Places.Name(From);
            var Text=CompilerCommandLine.ReadText(From).ToString();
            Contents[Called]=Encoding.UTF8.GetBytes(Text);
            return Add(Called,Contents[Called]);
        }
        KitEntry NameOnly(string From)=>new(Places.Name(From),0,0,false);

        KitEntry[] References=[..Arguments.MetadataReferences.Select(Item=>AddFile(Full(Item.Reference)))];
        var (Files,Steps)=GeneratorFiles(Arguments.AnalyzerReferences.Select(Item=>Full(Item.FilePath)));
        KitEntry[] Generators=[..Files.Select(AddFile)];
        KitEntry[] Settings=[..Arguments.AnalyzerConfigPaths.Select(From=>{
            Contents[Places.Name(From)]=Encoding.UTF8.GetBytes(Places.Replace(File.ReadAllText(From)));
            return Add(Places.Name(From),Contents[Places.Name(From)]);
        })];
        KitEntry[] Sources=[..Arguments.SourceFiles.Select(Item=>Item.Path).Distinct(StringComparer.OrdinalIgnoreCase).Select(AddText)];
        // 絵や形は名前だけを使う。
        KitEntry[] Additional=[..Arguments.AdditionalFiles.Select(Item=>Item.Path).Distinct(StringComparer.OrdinalIgnoreCase).Select(From=>{
            if(IsText(From)){return AddText(From);}
            return NameOnly(From);
        })];
        string[] Options=[..Lines.Select(Line=>Line.Trim('\uFEFF')).Where(Line=>Line.StartsWith('/')&&!NamesFile.IsMatch(Line)).Select(Line=>"-"+Line[1..])];
        var Published=Path.Combine(Pages,"_framework",Name+".dll");
        var Kit=new KitIndex(KitIndex.CurrentVersion,Name,[],Options,References,Generators,Steps,Settings,Sources,Additional,[..FilesOf(Game)],
            [..Baked.Where(Part=>Additional.Any(Item=>Item.Size>0&&Encoding.UTF8.GetString(Contents[Item.Name]).Contains(Part,StringComparison.Ordinal)))]);
        var Loader=new AssemblyLoadContext("束の生成器",isCollectible:true);
        GameCompileResult Made;
        try{
            var Compiler=KitCompiler.Create(Kit,Item=>Contents[Item.Name],Images=>Load(Loader,[..Images]),KitCompiler.KeptResources(File.ReadAllBytes(Published)),
                Path=>SourceText.From(Contents.TryGetValue(Path,out var Bytes)?Encoding.UTF8.GetString(Bytes):"",Encoding.UTF8),Parallel:true);
            Made=Compiler.Compile();
        }finally{Loader.Unload();}
        if(!Made.Succeeded){return Made.Diagnostics;}
        var Patch=File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,PatchFile));
        var Entries=new List<KitEntry>{Add("_framework/"+PatchFile,Patch)};
        foreach(var From in new DirectoryInfo(Pages).EnumerateFiles("*",SearchOption.AllDirectories).OrderBy(File=>File.FullName,StringComparer.Ordinal)){
            var Relative=Path.GetRelativePath(Pages,From.FullName).Replace('\\','/');
            byte[] Bytes;
            if(Relative=="_framework/"+Name+".dll"){Bytes=Made.Assembly;}
            else if(Relative=="_framework/dotnet.js"){Bytes=Encoding.UTF8.GetBytes(StartFile(File.ReadAllText(From.FullName),Name,Made.Assembly,Patch));}
            else{Bytes=File.ReadAllBytes(From.FullName);}
            Entries.Add(Add(Relative,Bytes));
        }
        Bin.Flush();
        File.WriteAllText(Path.Combine(To,"kit.json"),(Kit with{Pages=[..Entries]}).Write());
        return Made.Diagnostics;
    }
    /// <summary>名前がファイルを指す引数。束では、別に持つか、使わない。</summary>
    private static readonly Regex NamesFile=new("^/(reference|r|analyzer|a|additionalfile|analyzerconfig|out|refout|pdb|doc|resource|res|linkresource|keyfile|generatedfilesout|errorlog|sourcelink|embed|ruleset|win32icon|win32manifest|win32res|pathmap|lib|noconfig)([:+-]|$)",RegexOptions.IgnoreCase);
    private static bool IsText(string Name)=>Path.GetExtension(Name).ToLowerInvariant() is not (".glb" or ".gltf" or ".fbx" or ".wav" or ".png" or ".jpg" or ".jpeg" or ".hdr" or ".dds" or ".cgefont" or ".cgemap" or ".cgetileset");
    /// <summary>生成器のある dll と、それが使う dll、生成器の型。警告だけを出す dll は、束を大きくするだけなので入れない。</summary>
    private static (string[] Files,KitGenerator[] Steps) GeneratorFiles(IEnumerable<string> Paths){
        var Every=Paths.ToArray();
        var Loader=new AssemblyLoadContext("束に入れる物を選ぶ",isCollectible:true);
        try{
            var Loaded=Load(Loader,[..Every.Select(File.ReadAllBytes)]).ToArray();
            var Wanted=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void Want(Assembly Item){
                if(!Wanted.Add(Item.GetName().Name!)){return;}
                foreach(var Used in Item.GetReferencedAssemblies()){
                    if(Loaded.FirstOrDefault(Other=>Other.GetName().Name==Used.Name) is {} Next){Want(Next);}
                }
            }
            KitGenerator[] Steps=[..Loaded.SelectMany(Item=>KitCompiler.Found(Item).Select(Type=>new KitGenerator(Item.GetName().Name!,Type)))];
            foreach(var Item in Loaded){
                if(Steps.Any(Step=>Step.Assembly==Item.GetName().Name)){Want(Item);}
            }
            return ([..Every.Where((_,Index)=>Wanted.Contains(Loaded[Index].GetName().Name!))],Steps);
        }finally{Loader.Unload();}
    }
    private static IEnumerable<Assembly> Load(AssemblyLoadContext Into,byte[][] Files){
        Into.Resolving+=static(Context,Name)=>Context.Assemblies.FirstOrDefault(Item=>Item.GetName().Name==Name.Name);
        return [..Files.Select(Bytes=>Into.LoadFromStream(new MemoryStream(Bytes)))];
    }
    /// <summary>
    /// 起動の一覧を、束の dll に合わせる。読み込む側は、dll の中身を一覧の印と比べる。
    /// 違いを当てる働きは、発行の設定では切れているので入れる。
    /// </summary>
    internal static string StartFile(string Text,string Name,byte[] Assembly,byte[] Patch){
        const string Begin="/*json-start*/",End="/*json-end*/";
        var (From,To)=(Text.IndexOf(Begin,StringComparison.Ordinal),Text.IndexOf(End,StringComparison.Ordinal));
        if(From<0||To<From){throw new InvalidDataException(T("発行したブラウザー版の、起動の一覧の形が違います。","The startup list of the published browser version has an unexpected format.","La lista de arranque de la versión publicada para navegador tiene un formato inesperado.","已发布浏览器版的启动清单格式不符。","발행한 브라우저 버전의 시작 목록 형식이 다릅니다."));}
        From+=Begin.Length;
        var Start=JsonNode.Parse(Text[From..To])!;
        var Listed=Start["resources"]!["assembly"]!.AsArray();
        var Game=Listed.FirstOrDefault(Item=>(string?)Item!["virtualPath"]==Name+".dll")??throw new InvalidDataException(T("発行したブラウザー版の一覧に、ゲームの dll がありません。","The file list of the published browser version has no game dll.","La lista de la versión publicada para navegador no contiene el dll del juego.","已发布浏览器版的清单中没有游戏 dll。","발행한 브라우저 버전의 목록에 게임 dll이 없습니다."));
        Game["hash"]=Mark(Assembly);
        Listed.Add(new JsonObject{["virtualPath"]=PatchFile,["name"]=PatchFile,["hash"]=Mark(Patch)});
        Start["runtimeConfig"]!["runtimeOptions"]!["configProperties"]!["System.Reflection.Metadata.MetadataUpdater.IsSupported"]=true;
        return Text[..From]+Start.ToJsonString()+Text[To..];
    }
    /// <summary>変わったメソッドだけを当てる dll（tools/BrowserLiveUpdate）。</summary>
    private const string PatchFile="AIGameEngine.LiveUpdate.dll";
    private static string Mark(byte[] Bytes)=>"sha256-"+Convert.ToBase64String(SHA256.HashData(Bytes));
    private static byte[] Pack(byte[] Bytes){
        using var Into=new MemoryStream();
        using(var Zip=new GZipStream(Into,CompressionLevel.Optimal)){Zip.Write(Bytes);}
        return Into.ToArray();
    }
    /// <summary>ブラウザーが、後で変わったかを調べるファイル。作業用のフォルダーと、この PC だけの設定は、取り込みでも飛ばす。</summary>
    private static IEnumerable<KitFile> FilesOf(string Game){
        IEnumerable<FileInfo> Visit(DirectoryInfo Folder)=>Folder.EnumerateFiles()
            .Where(Item=>Item.Name.ToLowerInvariant() is not (".aige.local.props" or ".authoring.lock")).Concat(Folder.EnumerateDirectories()
            .Where(Item=>Item.Name.ToLowerInvariant() is not (".git" or ".vs" or ".cge" or "bin" or "obj")).SelectMany(Visit));
        return Visit(new(Game)).Select(Item=>new KitFile(Path.GetRelativePath(Game,Item.FullName).Replace('\\','/'),Item.Length,Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Item.FullName)))))
            .OrderBy(Item=>Item.Path,StringComparer.Ordinal);
    }
}
/// <summary>この PC の場所を、束の中の名前に置き換える。</summary>
internal sealed class KitPlaces{
    private readonly List<(string From,string To)> Roots=[];
    private readonly Dictionary<string,string> Others=new(StringComparer.OrdinalIgnoreCase);
    internal KitPlaces(string Game,string Engine){
        this.Roots.Add((Slashes(Path.GetFullPath(Game)).TrimEnd('/'),"/game"));
        this.Roots.Add((Slashes(Path.GetFullPath(Engine)).TrimEnd('/'),"/engine"));
        // 長いほうから比べる。ゲームは、エンジンのフォルダーの中にあることがある。
        this.Roots.Sort(static(A,B)=>B.From.Length-A.From.Length);
    }
    private static string Slashes(string Path)=>Path.Replace('\\','/');
    internal string Name(string PathName){
        var Full=Slashes(Path.GetFullPath(PathName));
        foreach(var (From,To) in this.Roots){
            if(Full.StartsWith(From+"/",StringComparison.OrdinalIgnoreCase)){return To+Full[From.Length..];}
        }
        // テンプレートの素材は、生成器が Assets より下の名前を使う。ほかは、名前だけが要る。
        var Cut=Full.IndexOf("/Assets/",StringComparison.OrdinalIgnoreCase);
        if(Cut<0){Cut=Full.LastIndexOf('/');}
        return this.Outside(Full[..Cut])+Full[Cut..];
    }
    private string Outside(string Folder){
        if(!this.Others.TryGetValue(Folder,out var Known)){this.Others.Add(Folder,Known="/outside/"+(this.Others.Count+1).ToString(System.Globalization.CultureInfo.InvariantCulture));}
        return Known;
    }
    /// <summary>設定の文字の中にある場所を置き換える。</summary>
    internal string Replace(string Text)=>Regex.Replace(Text,@"[A-Za-z]:[\\/][^\r\n;|\]""]*",Match=>{
        var Full=Slashes(Match.Value);
        var Bare=Full.TrimEnd('/',' ');
        if(this.Roots.Any(Item=>Bare.Equals(Item.From,StringComparison.OrdinalIgnoreCase))){return this.Roots.First(Item=>Bare.Equals(Item.From,StringComparison.OrdinalIgnoreCase)).To+Full[Bare.Length..];}
        foreach(var (From,To) in this.Roots){
            if(Full.StartsWith(From+"/",StringComparison.OrdinalIgnoreCase)){return To+Full[From.Length..];}
        }
        return this.Outside(Bare)+Full[Bare.Length..];
    });
}
