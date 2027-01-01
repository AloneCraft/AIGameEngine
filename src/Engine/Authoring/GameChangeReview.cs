namespace AIGameEngine.Authoring;

public sealed partial class GameChangeReview:IDisposable{
    private readonly GameWorkspace Original;
    private readonly string Name;
    private readonly Dictionary<string,Document> Baseline;
    public WorkspaceOptions Options{get;}

    public GameChangeReview(WorkspaceOptions Options,GameWorkspace Original,string Name){
        // 写した先からは、デモが参照するエンジンのソースが見つからず、ビルドできない。
        if(Original.IsDemo(Name)){throw new InvalidOperationException("デモは AI での変更に対応していません。");}
        this.Original=Original;
        this.Name=Name;
        this.Baseline=Original.Inspect(Name).Files.ToDictionary(P=>P,P=>Original.Read(Name,P),StringComparer.Ordinal);
        var Stage=Path.Combine(Original.GamesRoot,StagePrefix+Guid.NewGuid().ToString("N"));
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

    public (Document Before,string After)[] Changes(){
        var Review=this.Options.Open();
        var ReviewPaths=Review.Inspect(this.Name).Files;
        if(this.Baseline.Keys.Except(ReviewPaths,StringComparer.Ordinal).FirstOrDefault() is {} Removed){
            throw new IOException("AI の提案にファイル削除が含まれています。 "+Removed);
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
    public void Dispose(){
        for(var Retry=20;Directory.Exists(this.Options.Games);Retry--){
            try{Directory.Delete(this.Options.Games,true);return;}
            catch(Exception Error)when(Retry>0&&Error is (IOException or UnauthorizedAccessException)){Thread.Sleep(50);}
        }
    }
}
