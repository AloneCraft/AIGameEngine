using System.Text.Json;
using CSharpGameEngine.Core;
namespace CSharpGameEngine.Ui.Cli;
/// <summary>
/// <c>Cge ui build</c>：ゲームのビルドの途中で、画面と見た目を全部調べる。型とイベントの名前は、同じビルドのソース生成器が調べる。
/// 画面と見た目の組は、場面の <c>UiScreen</c> から決める。C# だけで作る組は分からないので、画面と見た目を別々に調べる。
/// </summary>
internal static class UiBuildCheck {
    private const string ScreenType="CSharpGameEngine.Runtime.Windows.UiScreen",Code="CGEUI001",AssetsFolder="Assets/";
    private static readonly JsonDocumentOptions SceneFormat=new() { CommentHandling=JsonCommentHandling.Skip,AllowTrailingCommas=true };

    /// <param name="List">1 行に 1 つ、<c>ゲームの中の道|ファイルの場所</c> を書いた一覧。</param>
    /// <param name="Stamp">誤りも警告も無い時にだけ作るファイル。ビルドは、これが新しければ調べ直さない。</param>
    /// <returns>誤りが無ければ 0、あれば 1。</returns>
    internal static int Run(string List,string Stamp,TextWriter Output){
        // Windows のファイルは大文字と小文字を分けないが、ほかの環境では分ける。違う書き方は「無い」にする。
        var Files=new SortedDictionary<string,string>(StringComparer.Ordinal);
        foreach(var Line in File.ReadAllLines(List)){
            var Bar=Line.IndexOf('|');
            if(Bar>0&&ServedAt(Line[..Bar]) is { }Served){ Files.TryAdd(Served,Line[(Bar+1)..]); }
        }
        var Problems=new UiProblems();
        var Screens=new Dictionary<string,UiScreenDocument>(StringComparer.Ordinal);
        var Broken=false;
        foreach(var (Path,Place) in Files.Where(static File=>File.Key.EndsWith(UiScreenDocument.Extension,StringComparison.Ordinal))){
            if(UiCommand.ReadFile(Place) is { }Bytes&&UiScreenDocument.Read(Bytes,Place,Problems) is { }Screen){ Screens.Add(Path,Screen); }
            else { Broken=true; }
        }
        var Pairs=new HashSet<(string Screen,string Look)>();
        foreach(var (Path,Place) in Files){
            if(Path.StartsWith("Scenes/",StringComparison.OrdinalIgnoreCase)&&UiCommand.ReadFile(Place) is { }Bytes){ AddPairs(Bytes,Pairs); }
        }
        ReadOnlyMemory<byte>?ReadServed(string Path){
            if(!Files.TryGetValue(Path,out var Found)){ return null; }
            return UiCommand.ReadFile(Found);
        }
        var Assets=new UiFolderAssets(Path=>Files.GetValueOrDefault(Path));
        foreach(var (Path,Place) in Files.Where(static File=>File.Key.EndsWith(UiLook.Extension,StringComparison.Ordinal))){
            var Used=Pairs.Where(Pair=>Pair.Look==Path&&Screens.ContainsKey(Pair.Screen)).Select(Pair=>Screens[Pair.Screen]).ToArray();
            if(UiCommand.ReadFile(Place) is not { }Bytes){ continue; }
            if(UiOldLook.Find(Bytes,Place) is { }Schema){
                // 前の形式は、画面ファイルを使わないゲームの物なので、当てた時だけ誤りにする。
                if(Used.Length>0){ Problems.Error(UiProblemKind.WrongSchema,Schema,$"前の形式 {UiTheme.Schema} は、画面ファイルに当てられない。",$"{UiLook.Schema} で書き直す。{UiTheme.Schema} は UiKit だけが読む。"); }
                continue;
            }
            if(UiLook.Read(Bytes,Place,ReadServed,Problems) is not { }Look){ continue; }
            // 読めない画面があると、その画面にある名前まで「無い」と言ってしまう。
            if(Broken){ Used=[]; }
            // 土台の見た目を何枚もの画面で使うと、組にした画面に無い名前が普通に出てくる。どの画面にも無い名前だけを誤りにする。
            UiLookCheck.Check(Look,Used,Assets,Problems,[.. Screens.Values.Except(Used)]);
        }
        foreach(var Problem in Problems.Items){
            var Level="error";
            if(Problem.Severity!=DiagnosticSeverity.Error){ Level="warning"; }
            Output.WriteLine($"{Problem.Location.FilePath}({Problem.Location.Line},{Problem.Location.Column}): {Level} {Code}: {OneLine(Problem.Message)} {OneLine(Problem.Fix)}");
        }
        if(Problems.HasErrors){ return 1; }
        if(Problems.Items.Count==0){ File.WriteAllText(Stamp,""); }
        return 0;
    }
    /// <summary>
    /// ゲームが読む時の道。素材でなければ <see langword="null"/>。ゲームのフォルダーの外から借りた素材は、<c>Assets/</c> から後ろを使う。
    /// 中にある物は、<c>publish/Assets/</c> のような古い写しかもしれないので、<c>Assets/</c> か <c>Scenes/</c> で始まる物だけを使う。
    /// </summary>
    private static string?ServedAt(string Written){
        var Path=Written.Replace('\\','/');
        if(Path.StartsWith(AssetsFolder,StringComparison.Ordinal)||Path.StartsWith("Scenes/",StringComparison.OrdinalIgnoreCase)){ return Path; }
        if(!Path.StartsWith("../",StringComparison.Ordinal)&&!System.IO.Path.IsPathRooted(Path)){ return null; }
        var At=Path.LastIndexOf("/"+AssetsFolder,StringComparison.Ordinal);
        if(At<0){ return null; }
        return Path[(At+1)..];
    }
    private static string OneLine(string Text)=>Text.ReplaceLineEndings(" ");
    private static void AddPairs(ReadOnlyMemory<byte>Scene,HashSet<(string Screen,string Look)>Pairs){
        if(Scene.Span.StartsWith(new byte[]{0xEF,0xBB,0xBF})){ Scene=Scene[3..]; }
        try{
            using var Json=JsonDocument.Parse(Scene,SceneFormat);
            Look(Json.RootElement);
        }catch(JsonException){
            // 壊れた場面は、ソース生成器が知らせる。
        }
        void Look(JsonElement Node){
            if(Node.ValueKind==JsonValueKind.Array){
                foreach(var Item in Node.EnumerateArray()){ Look(Item); }
            }
            if(Node.ValueKind!=JsonValueKind.Object){ return; }
            if(Read(Node,"type")==ScreenType&&Node.TryGetProperty("members",out var Members)&&Members.ValueKind==JsonValueKind.Object){
                Pairs.Add((Read(Members,"Screen"),Read(Members,"Look")));
            }
            foreach(var Member in Node.EnumerateObject()){ Look(Member.Value); }
        }
        static string Read(JsonElement Node,string Name){
            if(Node.TryGetProperty(Name,out var Found)&&Found.ValueKind==JsonValueKind.String){ return Found.GetString()!; }
            return "";
        }
    }
}
