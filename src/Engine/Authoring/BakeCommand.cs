using System.Diagnostics;
using System.Text;

namespace AIGameEngine.Authoring;

/// <summary>
/// シーンからデータを作る命令。普通のビルドが、成功したときに <c>plugins/*/*.plugin.items</c> の工程で書き残す。
/// 道具の復元とビルドを確かめ直すだけで、作る仕事より長くかかるので、シーンだけが変わったときは、これを直接行う。
/// </summary>
internal sealed class BakeCommand{
    private readonly string Tool;
    private readonly string Module;
    /// <summary>作ったものを置く、中間のフォルダー。</summary>
    private readonly string Folder;
    /// <summary>道具が、シーンの一覧を書いたファイルを受け取る。偽なら、シーンを 1 つずつ渡す。</summary>
    private readonly bool TakesList;
    private readonly string[] Rest;
    private BakeCommand(string Tool,string Module,string Folder,bool TakesList,string[] Rest)=>(this.Tool,this.Module,this.Folder,this.TakesList,this.Rest)=(Tool,Module,Folder,TakesList,Rest);

    /// <summary>残してある命令。なければ null。古い SDK で作るゲームには、いつもない。</summary>
    /// <param name="Built">ビルドしたゲームの dll があるフォルダー。中間のフォルダーは、<c>obj</c> の下の同じ場所にある。</param>
    /// <param name="Target">作る工程の名前。<c>CgeCookNavigation</c> なら、フォルダーは <c>cge-navigation</c>。</param>
    internal static BakeCommand? Read(string Game,string Built,string Target){
        var Place=Path.GetRelativePath(Path.Combine(Game,"bin"),Built);
        if(Place.StartsWith("..",StringComparison.Ordinal)){return null;}
        var Folder=Path.GetFullPath(Path.Combine(Game,"obj",Place,"cge-"+Target["CgeCook".Length..].ToLowerInvariant()));
        string[] Lines;
        try{Lines=File.ReadAllLines(Folder+".command.txt");}
        catch(Exception Error)when(Error is IOException or UnauthorizedAccessException){return null;}
        // フォルダーは中身ごと消すので、決まった場所でなければ使わない。
        if(Lines is not [var Tool,var Module,var Made,"each" or "list",..var Rest]||!File.Exists(Tool)||!File.Exists(Module)
            ||!Path.TrimEndingDirectorySeparator(Path.GetFullPath(Made)).Equals(Folder,StringComparison.OrdinalIgnoreCase)){return null;}
        return new(Tool,Module,Folder,Lines[3]=="list",Rest);
    }
    internal IEnumerable<string> Made=>Directory.EnumerateFiles(this.Folder,"*",SearchOption.AllDirectories);
    internal async Task<BuildResult> Run(string Game,string Part,CancellationToken Token){
        // 普通のビルドは、この印より新しいシーンがなければ作り直さない。途中で止まっても次に作り直すように、消しておく。
        File.Delete(this.Folder+".stamp");
        if(Directory.Exists(this.Folder)){Directory.Delete(this.Folder,recursive:true);}
        Directory.CreateDirectory(this.Folder);
        var Inputs=Scenes(Game,Part);
        if(this.TakesList){
            var List=this.Folder+".scenes.txt";
            await File.WriteAllLinesAsync(List,Inputs,Token);
            Inputs=["@"+List];
        }
        var Said="";
        foreach(var Input in Inputs){
            var Ended=await this.Cook(Game,Input,Token);
            Said+=Ended.Output;
            if(Ended.ExitCode!=0){return new(Ended.ExitCode,Said);}
        }
        return new(0,Said);
    }
    /// <summary>1 つのシーンか一覧を作る命令。</summary>
    internal string[] Arguments(string Input)=>[this.Tool,"--cook","cook",this.Module,Input,this.Folder,..this.Rest];
    private async Task<BuildResult> Cook(string Game,string Input,CancellationToken Token){
        var Info=new ProcessStartInfo("dotnet"){WorkingDirectory=Game,UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8,CreateNoWindow=true};
        foreach(var Arg in this.Arguments(Input)){Info.ArgumentList.Add(Arg);}
        using var Child=ChildProcess.Start(Info,Token,out var Stopping);
        using var Registered=Stopping;
        var (Out,Error)=(Child.StandardOutput.ReadToEndAsync(CancellationToken.None),Child.StandardError.ReadToEndAsync(CancellationToken.None));
        try{await Child.WaitForExitAsync(Token);}
        catch(OperationCanceledException){
            if(!Child.HasExited){Child.Kill(true);}
            await Child.WaitForExitAsync(CancellationToken.None);
            throw;
        }
        return new(Child.ExitCode,await Out+await Error);
    }
    /// <summary>部品を持つシーンと、ほかのシーンを置いているシーン。選び方は <c>plugins/*/*.plugin.items</c> と同じ。</summary>
    internal static string[] Scenes(string Game,string Part){
        var Folder=Path.Combine(Game,"Scenes");
        if(!Directory.Exists(Folder)){return [];}
        var All=Directory.EnumerateFiles(Folder,"*.json",SearchOption.AllDirectories).Order(StringComparer.OrdinalIgnoreCase).Select(Item=>(Path:Item,Text:File.ReadAllText(Item))).ToArray();
        bool Has((string Path,string Text) Item)=>Item.Text.Contains(Part,StringComparison.Ordinal);
        return [..All.Where(Has).Concat(All.Where(Item=>!Has(Item)&&Item.Text.Contains("\"scene\"",StringComparison.Ordinal))).Select(Item=>Item.Path)];
    }
}
