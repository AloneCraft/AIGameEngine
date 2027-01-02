using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.Authoring;

public sealed partial class GameChangeReview:IDisposable{
    private readonly GameWorkspace Original;
    private readonly string Name;
    private readonly Dictionary<string,Document> Baseline;
    public WorkspaceOptions Options{get;}

    /// <param name="Stage">作業コピーの置き場。<see cref="NewStage"/> で先に決めておけば、写す前から場所を伝えられる。</param>
    public GameChangeReview(WorkspaceOptions Options,GameWorkspace Original,string Name,string? Stage=null){
        // 写した先からは、デモが参照するエンジンのソースが見つからず、ビルドできない。
        if(Original.IsDemo(Name)){throw new InvalidOperationException(T("デモは AI での変更に対応していません。","The demo does not support changes by AI.","La demo no admite cambios por IA.","演示不支持用 AI 修改。","데모는 AI 변경을 지원하지 않습니다."));}
        this.Original=Original;
        this.Name=Name;
        this.Baseline=Original.Inspect(Name).Files.ToDictionary(P=>P,P=>Original.Read(Name,P),StringComparer.Ordinal);
        Stage??=NewStage(Original);
        this.Options=Options with{Games=Stage};
        var Source=Original.GameDirectory(Name);
        var Destination=Path.Combine(Stage,Name);
        Directory.CreateDirectory(Destination);
        try{
            foreach(var FileName in new[]{"game.json",Name+".csproj","Directory.Build.props","Directory.Build.targets",
                "global.json",".aige.local.props","NuGet.Config"}){
                var PathName=Path.Combine(Source,FileName);
                if(File.Exists(PathName)){File.Copy(PathName,Path.Combine(Destination,FileName));}
            }
            var Copy=this.Options.Open();
            foreach(var Doc in this.Baseline.Values){
                Copy.Save(Name,Doc.Path,Doc.Text,"new");
            }
            this.CopyAssets(Source);
        }catch{
            this.Dispose();
            throw;
        }
    }

    internal static string NewStage(GameWorkspace Original)=>Path.Combine(Original.GamesRoot,StagePrefix+Guid.NewGuid().ToString("N"));

    public (Document Before,string After)[] Changes(){
        var Review=this.Options.Open();
        var ReviewPaths=Review.Inspect(this.Name).Files;
        if(this.Baseline.Keys.Except(ReviewPaths,StringComparer.Ordinal).FirstOrDefault() is {} Removed){
            throw new IOException(T("AI の提案にファイル削除が含まれています。 ","The AI proposal includes file deletion. ","La propuesta de la IA incluye eliminar archivos. ","AI 的提案包含删除文件。","AI의 제안에 파일 삭제가 포함되어 있습니다. ")+Removed);
        }
        return ReviewPaths.Select(PathName=>(
                Before:this.Baseline.GetValueOrDefault(PathName)??new Document(PathName,"","new"),
                After:Review.Read(this.Name,PathName).Text))
            .Where(C=>C.Before.Revision=="new"||C.Before.Text!=C.After).ToArray();
    }

    public void Apply(IReadOnlyList<(Document Before,string After)> Changes){
        foreach(var (Before,After) in Changes){
            if(ChangeDescription.IsScene(Before.Path)){SceneEditing.ValidateEntityIds(Before with{Text=After});}
        }
        this.Original.SaveChanges(this.Name,Changes);
    }

    /// <summary>作業コピーを消す。止めた直後の AI のプロセスがまだ使っていることがあるので、1 秒ほどやり直す。</summary>
    public void Dispose()=>DeleteStage(this.Options.Games);
    internal static void DeleteStage(string Stage){
        for(var Retry=20;Directory.Exists(Stage);Retry--){
            try{Directory.Delete(Stage,true);return;}
            catch(Exception Error)when(Retry>0&&Error is (IOException or UnauthorizedAccessException)){Thread.Sleep(50);}
        }
    }
}
