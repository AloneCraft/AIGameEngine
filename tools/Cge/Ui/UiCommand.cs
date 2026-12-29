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
        Cge ui explain <画面.cgeui> <見た目.cgeuitheme> <部品の名前> <値の道> [--state <状態,...>] [--project <ゲームのフォルダー>]
          値がどのファイルの何行目から来たかを、重ねる順に並べる。負けた値も出す。値の道は color、label.color、decor.名前.points など。
          状態は open、hover、selected、pressed、disabled、closed、on、low。結果は JSON。
        Cge ui build <一覧のファイル> <印のファイル>
          ゲームのビルドが使う。場面の UiScreen に書いた組で調べ、ビルドの誤りの形で書き出す。
        """;
    private static readonly JsonWriterOptions Format=new() { Indented=true,Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping,NewLine="\n" };

    /// <returns>誤りが無ければ 0、あれば 1、引数の誤りは 2。</returns>
    internal static int Run(string[]Arguments,TextWriter Output,TextWriter Error){
        if(Arguments is ["build",var List,var Stamp]&&File.Exists(List)){ return UiBuildCheck.Run(List,Stamp,Output); }
        if(Arguments is ["explain",..]){ return Explain(Arguments,Output,Error); }
        string?Project=null;
        var Files=new List<string>();
        var Wrong="";
        if(Arguments.Length==0||Arguments[0]!="check"){ Wrong="check か、build、一覧のファイル、印のファイルの順に書く。"; }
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

    private static int Explain(string[]Arguments,TextWriter Output,TextWriter Error){
        int Refuse(string What){
            Error.WriteLine(What);
            Error.WriteLine(Usage);
            return 2;
        }
        string?Project=null;
        var Active=UiStates.None;
        var Words=new List<string>();
        for(var Index=1;Index<Arguments.Length;Index++){
            if(Arguments[Index]=="--project"){
                if(++Index>=Arguments.Length||!Directory.Exists(Arguments[Index])){ return Refuse("--project の後に、ゲームのフォルダーを書く。"); }
                Project=Arguments[Index];
            }else if(Arguments[Index]=="--state"){
                if(++Index>=Arguments.Length){ return Refuse("--state の後に、状態を書く。"); }
                foreach(var Name in Arguments[Index].Split(',')){
                    if(!Enum.TryParse<UiStates>(Name,true,out var State)){ return Refuse($"知らない状態「{Name}」。"); }
                    Active|=State;
                }
            }else{
                Words.Add(Arguments[Index]);
            }
        }
        if(Words is not [var ScreenFile,var LookFile,var PartName,var Path_]){ return Refuse("画面、見た目、部品の名前、値の道の順に書く。"); }
        var Problems=new UiProblems();
        UiScreenDocument?Screen=null;
        UiLook?Look=null;
        if(ReadFile(ScreenFile) is { }ScreenBytes){ Screen=UiScreenDocument.Read(ScreenBytes,ScreenFile,Problems); }
        if(ReadFile(LookFile) is { }LookBytes){ Look=UiLook.Read(LookBytes,LookFile,Base=>ReadFile(Path.Combine(Project??ProjectOf(LookFile),Base)),Problems); }
        if(Screen is null||Look is null){ return Refuse("画面か見た目のファイルを読めない。先に ui check で調べる。"); }
        if(Screen.Find(PartName) is not { }Part){ return Refuse($"画面に、部品「{PartName}」が無い。"); }
        var Listed=Look.Explain(UiLookTarget.Of(Part),Active,Path_);
        using var Buffer=new MemoryStream();
        using(var Json=new Utf8JsonWriter(Buffer,Format)){
            Json.WriteStartObject();
            Json.WriteBoolean("ok",true);
            Json.WriteString("command","ui explain");
            Json.WriteString("part",PartName);
            Json.WriteString("path",Path_);
            Json.WriteStartArray("values");
            foreach(var Item in Listed){
                Json.WriteStartObject();
                Json.WriteString("step",Item.Step);
                Json.WriteString("key",Item.Key);
                Json.WriteString("file",Item.Location.FilePath);
                Json.WriteNumber("line",Item.Location.Line);
                Json.WriteString("value",Item.Value);
                Json.WriteBoolean("wins",Item.Wins);
                Json.WriteEndObject();
            }
            Json.WriteEndArray();
            Json.WriteEndObject();
        }
        Output.WriteLine(System.Text.Encoding.UTF8.GetString(Buffer.ToArray()));
        return 0;
    }

    private static int Check(List<string>Files,string?Project,TextWriter Output){
        var Problems=new UiProblems();
        var Screens=new List<UiScreenDocument>();
        var Looks=new List<UiLook>();
        var AllRead=true;
        foreach(var File in Files.Distinct()){
            if(ReadFile(File) is not { }Bytes){
                Problems.Error(UiProblemKind.MissingFile,new(File,1,1),$"ファイル \"{File}\" を読めない。","道と、読む権限を確かめる。");
                AllRead=false;
            }else if(Path.GetExtension(File)==UiScreenDocument.Extension){
                if(UiScreenDocument.Read(Bytes,File,Problems) is { }Screen){ Screens.Add(Screen); }
                else { AllRead=false; }
            }else if(UiLook.Read(Bytes,File,Base=>ReadFile(Path.Combine(Project??ProjectOf(File),Base)),Problems) is { }Look){
                Looks.Add(Look);
            }
        }
        var NotChecked=new List<string> { "型、項目、イベントの名前が C# にあるか（ゲームのビルドが調べる）","言葉の表（@ で始まる字）と、ゲーム中に決まる字" };
        IUiAssets?Assets=null;
        if(Project is not null){ Assets=new UiFolderAssets(Path=>System.IO.Path.Combine(Project,Path)); }
        else { NotChecked.Add("絵、音、字体のファイルがあるかと、使う字が字体にあるか（--project を付けると調べる）"); }
        // 読めない画面があると、その画面にある名前まで「無い」と言ってしまう。
        var Paired=Screens;
        if(!AllRead){ Paired=[]; }
        if(Looks.Count==0||Paired.Count==0){ NotChecked.Add("画面と見た目の組（両方が読めた時だけ調べる）"); }
        foreach(var Look in Looks){ UiLookCheck.Check(Look,Paired,Assets,Problems); }
        Write(Problems,Screens.Count,Looks.Count,Looks.Count*Paired.Count,NotChecked,Output);
        if(Problems.HasErrors){ return 1; }
        return 0;
    }

    internal static ReadOnlyMemory<byte>?ReadFile(string File){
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
}
