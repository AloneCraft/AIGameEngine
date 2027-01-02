using System.Security.Cryptography;
using System.Text;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.EngineHarness;

/// <summary>リポジトリ内のパスと、内容の指紋を扱う。</summary>
internal sealed class Repository{
    private static readonly string[] Generated=["bin","obj",".git",".artifacts",".vs",".cge","TestResults"];
    internal string Root{get;}
    internal Repository(string Root){
        this.Root=Path.GetFullPath(Root);
    }

    /// <summary>開始位置から上へたどり、エンジンのルートを見つける。</summary>
    internal static Repository Find(string Start){
        for(var Current=new DirectoryInfo(Path.GetFullPath(Start));Current!=null;Current=Current.Parent){
            if(File.Exists(Path.Combine(Current.FullName,"AIGameEngine.slnx"))){return new(Current.FullName);}
        }
        throw new HarnessException(T("エンジンのルートが見つかりません。--engine PATH で指定してください。","The engine root was not found. Specify it with --engine PATH.","No se encontró la raíz del motor. Indíquela con --engine PATH.","找不到引擎根目录。请用 --engine PATH 指定。","엔진 루트를 찾을 수 없습니다. --engine PATH로 지정하세요."));
    }

    internal string FeatureDirectory(string Name)=>Path.Combine(this.Root,"features",Name);
    internal string TicketPath(string Name)=>Path.Combine(this.FeatureDirectory(Name),"feature.json");
    internal string MutantsPath(string Name)=>Path.Combine(this.FeatureDirectory(Name),"mutants.json");
    internal string FreezePath(string Name)=>Path.Combine(this.FeatureDirectory(Name),"freeze.json");
    internal string AcceptedPath(string Name)=>Path.Combine(this.FeatureDirectory(Name),"accepted.json");
    internal string EvidenceDirectory(string Name)=>Path.Combine(this.Root,".artifacts","features",Name);
    internal string CopyDirectory(string Name)=>Path.Combine(this.Root,".artifacts","harness-work",Name);

    internal FeatureTicket Ticket(string Name){
        FeatureFiles.ValidateName(Name);
        if(!File.Exists(this.TicketPath(Name))){throw new HarnessException(T("機能票がありません。new ","There is no feature ticket. Create it with new ","No hay ficha de función. Créela con new ","没有功能票。可用 new ","기능 티켓이 없습니다. new ")+Name+T(" で作れます。",".","."," 创建。","(으)로 만들 수 있습니다."));}
        var Ticket=FeatureFiles.Read<FeatureTicket>(this.TicketPath(Name));
        FeatureFiles.Validate(Ticket,Name);
        return Ticket;
    }

    internal FeatureMutant[] Mutants(string Name,FeatureTicket Ticket){
        if(!File.Exists(this.MutantsPath(Name))){return [];}
        var Mutants=FeatureFiles.Read<FeatureMutant[]>(this.MutantsPath(Name));
        FeatureFiles.Validate(Mutants,Ticket,this.Expand(Ticket.Frozen.Where(this.Exists)));
        return Mutants;
    }

    internal string Resolve(string Relative){
        var Full=Path.GetFullPath(Path.Combine(this.Root,Relative));
        if(Path.IsPathRooted(Relative)||!Full.StartsWith(this.Root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)){
            throw new HarnessException(T("リポジトリの中の相対パスを指定してください: ","Specify a relative path inside the repository: ","Indique una ruta relativa dentro del repositorio: ","请指定仓库内的相对路径：","저장소 안의 상대 경로를 지정하세요: ")+Relative);
        }
        return Full;
    }

    internal bool Exists(string Relative)=>Path.Exists(this.Resolve(Relative));

    /// <summary>ファイルとフォルダーの指定を、並べ替えたファイルの一覧にする。生成物は除く。</summary>
    internal string[] Expand(IEnumerable<string> Paths){
        var Files=new SortedSet<string>(StringComparer.Ordinal);
        foreach(var Item in Paths){
            var Full=this.Resolve(Item);
            if(File.Exists(Full)){
                Files.Add(this.Relative(Full));
            }else if(Directory.Exists(Full)){
                foreach(var Entry in Directory.EnumerateFiles(Full,"*",SearchOption.AllDirectories)){
                    var Relative=this.Relative(Entry);
                    if(IsContent(Relative)){Files.Add(Relative);}
                }
            }else{
                throw new HarnessException(T("ファイルもフォルダーもありません: ","Neither a file nor a folder exists: ","No existe ningún archivo ni carpeta: ","文件和文件夹都不存在：","파일도 폴더도 없습니다: ")+Item);
            }
        }
        return Files.ToArray();
    }

    //.authoring.lock は、ゲームを開いた道具が置く目印で、中身ではない
    private static bool IsContent(string Relative)=>!Relative.Split('/').Any(Part=>Generated.Contains(Part,StringComparer.OrdinalIgnoreCase))
        &&!Path.GetFileName(Relative).Equals(".authoring.lock",StringComparison.OrdinalIgnoreCase);

    /// <summary>指定がファイルならそれだけ、フォルダーならその中も含むか。</summary>
    internal static bool Covers(string Item,string Relative)=>Relative==Item||Relative.StartsWith(Item.TrimEnd('/')+"/",StringComparison.Ordinal);

    /// <summary>生成物を除く、すべてのファイルの指紋。リンクの先は見ない。</summary>
    internal SortedDictionary<string,string> Everything(){
        var Result=new SortedDictionary<string,string>(StringComparer.Ordinal);
        foreach(var Entry in Directory.EnumerateFiles(this.Root,"*",new EnumerationOptions{RecurseSubdirectories=true,AttributesToSkip=FileAttributes.ReparsePoint})){
            var Relative=this.Relative(Entry);
            if(IsContent(Relative)){Result.Add(Relative,FileHash(Entry));}
        }
        return Result;
    }

    internal SortedDictionary<string,string> Fingerprints(IEnumerable<string> Paths){
        var Result=new SortedDictionary<string,string>(StringComparer.Ordinal);
        foreach(var Item in this.Expand(Paths)){Result.Add(Item,FileHash(this.Resolve(Item)));}
        return Result;
    }

    internal string Fingerprint(IEnumerable<string> Paths)=>Combine(this.Fingerprints(Paths));
    internal static string Combine(IEnumerable<KeyValuePair<string,string>> Files)=>TextHash(string.Join('\n',Files.Select(Item=>Item.Key+" "+Item.Value)));
    internal static string TextHash(string Text)=>Hash(Encoding.UTF8.GetBytes(Text));

    /// <summary>Git の設定で改行が変わっても同じ指紋になるように、CRLF を LF として数える。</summary>
    internal static string FileHash(string FullPath)=>Hash(NormalizeLines(File.ReadAllBytes(FullPath)));

    private static byte[] NormalizeLines(byte[] Bytes){
        var Length=0;
        for(var Index=0;Index<Bytes.Length;Index++){
            if(Bytes[Index]=='\r'&&Index+1<Bytes.Length&&Bytes[Index+1]=='\n'){continue;}
            Bytes[Length++]=Bytes[Index];
        }
        return Bytes[..Length];
    }

    private string Relative(string Full)=>Path.GetRelativePath(this.Root,Full).Replace('\\','/');
    private static string Hash(byte[] Bytes)=>Convert.ToHexStringLower(SHA256.HashData(Bytes));
}
