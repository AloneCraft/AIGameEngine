namespace AIGameEngine.Authoring;
public sealed record WorkspaceOptions(string Engine,string Games,string?Assets){
    public static WorkspaceOptions Parse(string[]Args){
        var DirectoryInfo=new DirectoryInfo(AppContext.BaseDirectory);
        while(DirectoryInfo!=null&&!File.Exists(Path.Combine(DirectoryInfo.FullName,"AIGameEngine.slnx"))){DirectoryInfo=DirectoryInfo.Parent;}
        string?Read(string Key){
            var Index=Array.IndexOf(Args,Key);
            if(Index<0){
                return null;
            }else{
                return Path.GetFullPath(Args.ElementAtOrDefault(Index+1)??throw new ArgumentException(Key));
            }
        }
        var Engine=Read("--engine")??DirectoryInfo?.FullName??Directory.GetCurrentDirectory();
        var Games=Read("--games")??Path.Combine(Engine,"Games");
        var Settings=Path.Combine(Games,".asset-library");
        var Candidate=Path.Combine(Directory.GetParent(Engine)?.FullName??Engine,"CSharpGameEngine","Templates");
        var Assets=Read("--assets")??Environment.GetEnvironmentVariable("AIGE_TEMPLATE_ASSETS");
        if(Assets==null&&File.Exists(Settings)){Assets=File.ReadAllText(Settings);}
        if(Assets==null&&Directory.Exists(Candidate)){Assets=Candidate;}
        return new(Engine,Games,Assets);
    }
    public GameWorkspace Open()=>new(this.Engine,this.Games,this.Assets);
}
