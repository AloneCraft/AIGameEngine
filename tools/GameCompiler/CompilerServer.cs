using Microsoft.CodeAnalysis.Text;

namespace AIGameEngine.Compiler;

/// <summary>1 つのゲームのコンパイラーを持ち続け、変わったファイルだけを読み直して、頼まれるたびにアセンブリを返す。</summary>
internal sealed class CompilerServer:IDisposable {
    private readonly record struct Stamp(DateTime Written,long Length);
    private CompilerCommandLine? Line;
    private IncrementalGameCompiler? Compiler;
    private string Settings="";
    private Dictionary<string,Stamp> Stamps=new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string,Stamp> FixedStamps=new(StringComparer.OrdinalIgnoreCase);
    /// <summary>保存していない編集を最後に渡したファイル。渡されなくなったら、ファイルから読み直す。</summary>
    private HashSet<string> Overridden=new(StringComparer.OrdinalIgnoreCase);
    private GameCompileResult? Last;

    /// <summary>作った結果と、今回新しく作ったか。入力が前と同じなら、前の結果を返す。</summary>
    internal (GameCompileResult Result,bool Fresh) Compile(CompileRequest Request,CancellationToken Token){
        this.Open(Request);
        var Compiler=this.Compiler!;
        var Unsaved=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach(var (Path,Text) in Request.Unsaved){Unsaved[System.IO.Path.GetFullPath(Path,Request.Directory)]=Text;}
        var Changed=false;
        foreach(var Path in this.Line!.Sources){
            if(this.Next(Path,Unsaved) is { } Read){Changed|=Compiler.SetSource(Path,Read());}
        }
        foreach(var Path in this.Line.AdditionalFiles){
            if(this.Next(Path,Unsaved) is { } Read){Changed|=Compiler.SetAdditional(Path,Read);}
        }
        this.Overridden=[..Unsaved.Keys];
        if(!Changed&&this.Last is { } Same){return (Same,false);}
        this.Last=null;
        this.Last=Compiler.Compile(Token);
        return (this.Last,true);
    }
    internal Task<System.Collections.Immutable.ImmutableArray<GameDiagnostic>> Check(CancellationToken Token)=>this.Compiler!.Analyze(Token);

    /// <summary>中身が変わったかもしれないファイルの、読み方。変わっていなければ null。</summary>
    private Func<SourceText>? Next(string Path,Dictionary<string,string> Unsaved){
        if(Unsaved.TryGetValue(Path,out var Text)){
            this.Stamps.Remove(Path);
            return ()=>SourceText.From(Text,System.Text.Encoding.UTF8);
        }
        var Now=StampOf(Path);
        if(!this.Overridden.Contains(Path)&&this.Stamps.TryGetValue(Path,out var Before)&&Before==Now){return null;}
        this.Stamps[Path]=Now;
        return ()=>CompilerCommandLine.ReadText(Path);
    }
    private static Stamp StampOf(string Path){
        var Info=new FileInfo(Path);
        return Info.Exists?new(Info.LastWriteTimeUtc,Info.Length):default;
    }

    private void Open(CompileRequest Request){
        var Lines=File.ReadAllLines(Request.CommandLine);
        var Next=new CompilerCommandLine(Lines,Request.Directory,Request.ResourcesFrom);
        // ファイルの一覧を除いた残りが同じなら、読み込んだ参照と生成器を使い続ける。
        var Files=new HashSet<string>([..Next.Sources,..Next.AdditionalFiles],StringComparer.OrdinalIgnoreCase);
        var Settings=string.Join('\n',Lines.Where(Item=>!Item.StartsWith("/additionalfile:",StringComparison.Ordinal)
            &&(Item.StartsWith('/')||!Files.Contains(System.IO.Path.GetFullPath(Item.Trim('"'),Request.Directory)))).Prepend(Request.Directory).Prepend(Request.ResourcesFrom));
        var Fixed=Next.FixedInputs.Distinct(StringComparer.OrdinalIgnoreCase).ToDictionary(Path=>Path,StampOf,StringComparer.OrdinalIgnoreCase);
        var Keep=this.Compiler!=null&&Settings==this.Settings&&Fixed.Count==this.FixedStamps.Count&&Fixed.All(Item=>this.FixedStamps.TryGetValue(Item.Key,out var Old)&&Old==Item.Value);
        if(!Keep){
            this.Dispose();
            this.Compiler=Next.Create();
            (this.Settings,this.FixedStamps)=(Settings,Fixed);
            this.Line=Next;
        }else if(this.Line!.Sources.SequenceEqual(Next.Sources)&&this.Line.AdditionalFiles.SequenceEqual(Next.AdditionalFiles)){
            return;
        }else{
            Next.KeepAnalyzersOf(this.Line);
            this.Line=Next;
        }
        this.Last=null;
        var Known=this.Stamps;
        this.Stamps=new(StringComparer.OrdinalIgnoreCase);
        foreach(var Path in Files){this.Stamps[Path]=Keep&&Known.TryGetValue(Path,out var Old)?Old:StampOf(Path);}
        this.Compiler!.SetFiles(Next.Sources,Next.AdditionalFiles,CompilerCommandLine.ReadText);
    }
    public void Dispose(){
        this.Line?.Dispose();
        (this.Line,this.Compiler,this.Last)=(null,null,null);
        this.Stamps.Clear();
        this.Overridden.Clear();
    }
}
