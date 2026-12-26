using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace AIGameEngine.Authoring;

/// <summary>
/// ゲームの設定が、決まったフォルダーの外から取り込むファイルの場所を調べる。
/// 今あるファイルだけを見ると、後から増えたものに気づけないので、設定に書いてある場所を読む。書き方が複雑なものは、MSBuild の答えで補う。
/// </summary>
internal sealed class ProjectSources(string Game,Func<string,bool> InEngine) {
    /// <summary>取り込むファイルを書ける項目。</summary>
    internal static readonly string[] Items=["None","Content","EmbeddedResource","AdditionalFiles","CgeTileSource","Compile","Reference","ProjectReference"];
    /// <summary>SDK とパッケージの置き場。中身は版で決まるので、調べない。</summary>
    internal static readonly string[] Roots=["NetCoreRoot","NuGetPackageRoot"];
    private readonly Dictionary<(string Folder,string Extension),bool> Found=[];
    private readonly HashSet<string> Seen=new(StringComparer.OrdinalIgnoreCase);

    /// <summary>ゲームと上のフォルダーの設定に、ファイルを取り込む項目か、ほかの設定の読み込みがあるか。なければ、MSBuild に尋ねなくてよい。</summary>
    internal bool NeedAsking()=>new DirectoryInfo(Game).EnumerateFiles().Select(File=>File.FullName).Concat(BuildFreshness.ParentSettings(Game))
        .Where(PathName=>Path.GetExtension(PathName).ToLowerInvariant() is ".csproj" or ".props" or ".targets"&&!InEngine(PathName)).Any(PathName=>{
            var Text=File.ReadAllText(PathName);
            return Regex.IsMatch(Text,$@"<({string.Join('|',Items)})\b[^>]*\b(Include|Update)\s*=")||Regex.Matches(Text,@"<Import\b[^>]*>").Any(Import=>{
                var From=Regex.Match(Import.Value,"""\bProject\s*=\s*"([^"]*)""").Groups[1].Value;
                // SDK と、ゲームの直下にある設定と、エンジンの設定は、ほかの入力で見ている。
                return !Regex.IsMatch(Import.Value,@"\bSdk\s*=")&&From.IndexOfAny(['/','\\','$'])>=0&&!Regex.IsMatch(From,@"\bCSharpGameEngine\.Game\.(props|targets)$",RegexOptions.IgnoreCase);
            });
        });

    /// <summary>1 つのプロジェクトについて MSBuild に尋ねる。分からなければ null。</summary>
    /// <param name="Properties">値を知りたい名前。<see cref="Items"/> の項目は、いつも答える。</param>
    /// <returns><c>-getItem</c> と <c>-getProperty</c> の答えと、<c>-preprocess</c> が書いた文字。後のものには、読み込んだ設定の場所が 1 行ずつ入っている。</returns>
    internal delegate Task<(JsonElement Answer,string Expanded)?> Question(string Project,string[] Properties);
    /// <summary>プロジェクトと、参照するプロジェクトが取り込む場所。分からなければ null。</summary>
    internal async Task<BuildFreshness.Source[]?> Find(string Project,Question Ask){
        this.Refer(Project);
        while(this.Left.TryDequeue(out var Now)){
            var Names=Used(await File.ReadAllTextAsync(Now)).Concat(Roots).ToHashSet(StringComparer.OrdinalIgnoreCase);
            for(var Asked=0;Asked<Names.Count;){
                Asked=Names.Count;
                if(await Ask(Now,[..Names]) is not { } Told){return null;}
                // 読み込んだ設定が別の値を使っていれば、もう一度尋ねる。
                this.Read(Now,Told.Answer,Told.Expanded,Names);
            }
        }
        return [..this.Found.Select(Item=>new BuildFreshness.Source(Item.Key.Folder,Item.Value,Item.Key.Extension))];
    }
    private readonly Queue<string> Left=[];
    private const string Here="MSBuildThisFileDirectory";
    private static IEnumerable<string> Used(string Text)=>Regex.Matches(Text,@"\$\((\w+)\)").Select(Match=>Match.Groups[1].Value).Where(Name=>!Name.Equals(Here,StringComparison.OrdinalIgnoreCase));
    private void Read(string Project,JsonElement Answer,string Expanded,HashSet<string> Names){
        var Folder=Path.GetDirectoryName(Project)!;
        var IsGame=Folder.Equals(Path.TrimEndingDirectorySeparator(Game),StringComparison.OrdinalIgnoreCase);
        var Values=Answer.GetProperty("Properties").EnumerateObject().ToDictionary(Item=>Item.Name,Item=>Item.Value.GetString()??"",StringComparer.OrdinalIgnoreCase);
        var Known=Roots.Select(Name=>Values[Name]).Where(Place=>Place.Length>0).Append(Path.Combine(Folder,"obj")).ToArray();
        var Settings=Expanded.Split('\n').Select(Line=>Line.Trim()).Where(Line=>Path.IsPathFullyQualified(Line)&&!Known.Any(Place=>Inside(Line,Place))&&!InEngine(Line)&&File.Exists(Line)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var Parents=BuildFreshness.ParentSettings(Game).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach(var Setting in Settings){
            if(!Parents.Contains(Setting)&&!(IsGame&&Folder.Equals(Path.GetDirectoryName(Setting),StringComparison.OrdinalIgnoreCase))){this.AddFile(Setting,Code:false);}
            this.ReadSetting(Setting,Folder,Values,Names);
        }
        foreach(var Group in Answer.GetProperty("Items").EnumerateObject()){
            // 参照するプロジェクトは、SDK が自動で入れるファイルも見る。ゲームのものは、ほかの入力で見ている。
            var Automatic=!IsGame&&(Group.Name is "Compile" or "Content" or "EmbeddedResource" or "AdditionalFiles");
            foreach(var Item in Group.Value.EnumerateArray()){
                string Value(string Name)=>Item.TryGetProperty(Name,out var Text)?Text.GetString()??"":"";
                if(!(Automatic||Settings.Contains(Value("DefiningProjectFullPath")))||(Group.Name=="None"&&!Copies(Value("CopyToOutputDirectory")))){continue;}
                var PathName=Value("FullPath");
                if(Group.Name=="Reference"){
                    if(Value("HintPath").Length==0){continue;}
                    PathName=Path.GetFullPath(Value("HintPath"),Folder);
                }
                if(Known.Any(Place=>Inside(PathName,Place))){continue;}
                if(Group.Name=="ProjectReference"){this.Refer(PathName);}
                else{this.AddFile(PathName,Group.Name=="Compile");}
            }
        }
        if(IsGame){return;}
        this.AddFile(Project,Code:false);
        foreach(var Extension in new[]{".cs",".resx"}){this.Add(Folder,Deep:true,Extension,Code:false);}
    }
    private static bool Copies(string? How)=>How is {Length:>0} and not "Never";
    private void ReadSetting(string Setting,string Folder,Dictionary<string,string> Values,HashSet<string> Names){
        XDocument Text;
        try{Text=XDocument.Load(Setting);}
        // MSBuild が読めたのなら、途中で書き換わった。その変更で、次のビルドになる。
        catch(Exception Error)when(Error is XmlException or IOException or UnauthorizedAccessException){return;}
        foreach(var Element in Text.Descendants().Where(Element=>Items.Contains(Element.Name.LocalName))){
            string? Value(string Name)=>(string?)Element.Attribute(Name)??Element.Elements().FirstOrDefault(Child=>Child.Name.LocalName==Name)?.Value;
            var Kind=Element.Name.LocalName;
            var Written=(string?)Element.Attribute("Include")??(string?)Element.Attribute("Update");
            if(Kind=="Reference"){Written=Value("HintPath");}
            if(Written==null||(Kind=="None"&&!Copies(Value("CopyToOutputDirectory")))){continue;}
            foreach(var Part in Written.Split(';',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries)){
                Names.UnionWith(Used(Part));
                this.ReadPart(Regex.Replace(Part,@"\$\((\w+)\)",Match=>{
                    var Name=Match.Groups[1].Value;
                    if(Name.Equals(Here,StringComparison.OrdinalIgnoreCase)){return Path.GetDirectoryName(Setting)+"/";}
                    return Values.GetValueOrDefault(Name,Match.Value);
                }),Kind,Folder);
            }
        }
    }
    private void ReadPart(string Written,string Kind,string Folder){
        // 計算やほかの項目を使う書き方は、MSBuild の答えにある、今のファイルの場所だけを見る。
        if(Written.IndexOfAny(['$','@','%'])>=0){return;}
        var Part=Written.Replace('\\','/');
        var Star=Part.IndexOfAny(['*','?']);
        if(Star<0){
            var PathName=Path.GetFullPath(Part,Folder);
            if(Kind=="ProjectReference"){this.Refer(PathName);}
            else{this.AddFile(PathName,Kind=="Compile");}
            return;
        }
        var Head=Part[..(Part.LastIndexOf('/',Star)+1)];
        var Extension=Path.GetExtension(Part);
        if(Extension.IndexOfAny(['*','?'])>=0){Extension="";}
        this.Add(Path.GetFullPath(Head.Length>0?Head:".",Folder),Part.Contains("**",StringComparison.Ordinal)||Part.IndexOf('/',Star)>=0,Extension,Kind=="Compile");
    }
    /// <summary>ゲームか、参照するプロジェクトを、これから調べる。</summary>
    private void Refer(string Project){
        if(!InEngine(Project)&&File.Exists(Project)&&this.Seen.Add(Project)){this.Left.Enqueue(Project);}
    }
    private void AddFile(string PathName,bool Code){
        if(Path.GetDirectoryName(PathName) is { } Folder){this.Add(Folder,Deep:false,Path.GetExtension(PathName),Code);}
    }
    private void Add(string Folder,bool Deep,string Extension,bool Code){
        Folder=Path.TrimEndingDirectorySeparator(Folder);
        if(Watched(Game,Path.Combine(Folder,"_"+Extension),Code)||InEngine(Path.Combine(Folder,"_"+Extension))){return;}
        this.Found[(Folder,Extension)]=this.Found.GetValueOrDefault((Folder,Extension))||Deep;
    }
    /// <summary>ゲームの決まったフォルダーにあり、ほかの入力で見ているか。</summary>
    internal static bool Watched(string Game,string PathName,bool Code){
        if(!Inside(PathName,Game)){return false;}
        var Parts=Path.GetRelativePath(Game,PathName).Split(Path.DirectorySeparatorChar);
        return Parts.Length>1&&(Parts[0].ToLowerInvariant() is "assets" or "scenes" or "plugins" or "properties" or "bin" or "obj"||Parts[0].StartsWith('.'))||Code;
    }
    internal static bool Inside(string PathName,string Folder)=>PathName.StartsWith(Path.TrimEndingDirectorySeparator(Folder)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);
}
