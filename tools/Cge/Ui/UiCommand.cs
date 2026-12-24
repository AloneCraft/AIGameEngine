using System.Text.Encodings.Web;
using System.Text.Json;
using CSharpGameEngine.Core;
using CSharpGameEngine.Rendering;
namespace CSharpGameEngine.Ui.Cli;
/// <summary><c>Cge ui check</c>：画面ファイルと見た目ファイルの書き間違いを調べ、JSON を 1 つ返す。</summary>
internal static class UiCommand {
    internal const string Usage="""
        使い方: Cge ui check <画面.cgeui か 見た目.cgeuitheme>... [--project <ゲームのフォルダー>]
          渡した見た目を、渡した画面の全部に当てて調べる。どの画面にも無い名前だけを誤りにするので、同じ見た目を使う画面は一緒に渡す。
          --project を付けると、Assets/ の絵、音、字体のファイルがあるかと、使う字が字体にあるかも調べる。
          結果は JSON。誤りが無ければ 0、あれば 1、引数の誤りは 2 で終わる。
        """;
    private static readonly JsonWriterOptions Format=new() { Indented=true,Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping,NewLine="\n" };

    /// <returns>誤りが無ければ 0、あれば 1、引数の誤りは 2。</returns>
    internal static int Run(string[]Arguments,TextWriter Output,TextWriter Error){
        string?Project=null;
        var Files=new List<string>();
        var Wrong="";
        if(Arguments.Length==0||Arguments[0]!="check"){ Wrong="使えるコマンドは check だけ。"; }
        for(var Index=1;Index<Arguments.Length&&Wrong.Length==0;Index++){
            if(Arguments[Index]=="--project"){
                Index++;
                if(Index<Arguments.Length&&Directory.Exists(Arguments[Index])){ Project=Arguments[Index]; }
                else { Wrong="--project の後に、ゲームのフォルダーを書く。"; }
            }else if(Path.GetExtension(Arguments[Index]) is UiScreenDocument.Extension or UiLook.Extension){
                Files.Add(Arguments[Index]);
            }else{
                Wrong=$"分からない引数「{Arguments[Index]}」。";
            }
        }
        if(Wrong.Length==0&&Files.Count==0){ Wrong="調べるファイルが無い。"; }
        if(Wrong.Length>0){
            Error.WriteLine(Wrong);
            Error.WriteLine(Usage);
            return 2;
        }
        return Check(Files,Project,Output);
    }

    private static int Check(List<string>Files,string?Project,TextWriter Output){
        var Problems=new UiProblems();
        var Screens=new List<UiScreenDocument>();
        var Looks=new List<UiLook>();
        var Old=new List<SourceLocation>();
        var AllRead=true;
        foreach(var File in Files.Distinct()){
            if(ReadFile(File) is not { }Bytes){
                Problems.Error(UiProblemKind.MissingFile,new(File,1,1),$"ファイル \"{File}\" を読めない。","道と、読む権限を確かめる。");
                AllRead=false;
            }else if(Path.GetExtension(File)==UiScreenDocument.Extension){
                if(UiScreenDocument.Read(Bytes,File,Problems) is { }Screen){ Screens.Add(Screen); }
                else { AllRead=false; }
            }else if(UiOldLook.Find(Bytes,File) is { }Schema){
                UiOldLook.Check(Bytes,File,Problems);
                Old.Add(Schema);
            }else if(UiLook.Read(Bytes,File,Base=>ReadFile(Path.Combine(Project??ProjectOf(File),Base)),Problems) is { }Look){
                Looks.Add(Look);
            }
        }
        if(Screens.Count>0){
            foreach(var Location in Old){ Problems.Error(UiProblemKind.WrongSchema,Location,$"前の形式 {UiTheme.Schema} は、画面ファイルに当てられない。",$"{UiLook.Schema} で書き直す。{UiTheme.Schema} は UiKit だけが読む。"); }
        }
        var NotChecked=new List<string> { "型、項目、イベントの名前が C# にあるか（段階 3 でソース生成器が調べる）","言葉の表（@ で始まる字）と、ゲーム中に決まる字" };
        IUiAssets?Assets=null;
        if(Project is not null){ Assets=new FolderAssets(Project); }
        else { NotChecked.Add("絵、音、字体のファイルがあるかと、使う字が字体にあるか（--project を付けると調べる）"); }
        // 読めない画面があると、その画面にある名前まで「無い」と言ってしまう。
        var Paired=Screens;
        if(!AllRead){ Paired=[]; }
        if(Looks.Count==0||Paired.Count==0){ NotChecked.Add("画面と見た目の組（両方が読めた時だけ調べる）"); }
        foreach(var Look in Looks){ UiLookCheck.Check(Look,Paired,Assets,Problems); }
        Write(Problems,Screens.Count,Looks.Count+Old.Count,Looks.Count*Paired.Count,NotChecked,Output);
        if(Problems.HasErrors){ return 1; }
        return 0;
    }

    private static ReadOnlyMemory<byte>?ReadFile(string File){
        try { return System.IO.File.ReadAllBytes(File); }
        catch(Exception Failure) when(Failure is IOException or UnauthorizedAccessException){ return null; }
    }
    /// <summary>ファイルの道の中の <c>Assets</c> を入れているフォルダー。無ければ、ファイルと同じフォルダー。</summary>
    private static string ProjectOf(string File){
        var Folder=new DirectoryInfo(Path.GetDirectoryName(Path.GetFullPath(File))!);
        for(var Now=Folder;Now is not null;Now=Now.Parent){
            if(Now is { Name:"Assets",Parent:{ }Project }){ return Project.FullName; }
        }
        return Folder.FullName;
    }

    private static void Write(UiProblems Problems,int Screens,int Looks,int Pairs,List<string>NotChecked,TextWriter Output){
        using var Buffer=new MemoryStream();
        using(var Json=new Utf8JsonWriter(Buffer,Format)){
            Json.WriteStartObject();
            Json.WriteBoolean("ok",!Problems.HasErrors);
            Json.WriteString("command","ui check");
            Json.WriteNumber("screens",Screens);
            Json.WriteNumber("looks",Looks);
            Json.WriteNumber("pairs",Pairs);
            Json.WriteStartArray("problems");
            foreach(var Problem in Problems.Items){
                Json.WriteStartObject();
                Json.WriteString("severity",Problem.Severity.ToString());
                Json.WriteString("kind",Problem.Kind.ToString());
                Json.WriteString("file",Problem.Location.FilePath);
                Json.WriteNumber("line",Problem.Location.Line);
                Json.WriteNumber("column",Problem.Location.Column);
                Json.WriteString("message",Problem.Message);
                Json.WriteString("fix",Problem.Fix);
                Json.WriteEndObject();
            }
            Json.WriteEndArray();
            Json.WriteStartArray("notChecked");
            foreach(var Item in NotChecked){ Json.WriteStringValue(Item); }
            Json.WriteEndArray();
            Json.WriteEndObject();
        }
        Output.WriteLine(System.Text.Encoding.UTF8.GetString(Buffer.ToArray()));
    }

    /// <summary>ゲームのフォルダーの素材。</summary>
    private sealed class FolderAssets(string Project):IUiAssets {
        private readonly Dictionary<string,UiFontFacts?>Fonts=new(StringComparer.Ordinal);
        public bool Exists(string Path)=>File.Exists(System.IO.Path.Combine(Project,Path));
        public UiFontFacts?Font(string Path){
            if(this.Fonts.TryGetValue(Path,out var Known)){ return Known; }
            UiFontFacts?Facts=null;
            if(ReadFile(System.IO.Path.Combine(Project,Path)) is { }Bytes){
                try {
                    var Atlas=FontAtlas.Parse(Bytes.Span);
                    Facts=new(Atlas.SpreadEm,Letter=>Atlas.TryGetGlyph(Letter,out _));
                } catch(Exception Failure) when(Failure is ArgumentException or FormatException){
                    // null を返すと、検査が「読めない字体」として知らせる。
                }
            }
            this.Fonts.Add(Path,Facts);
            return Facts;
        }
    }
}
