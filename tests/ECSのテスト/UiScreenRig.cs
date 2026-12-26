using CSharpGameEngine.Generated;
using CSharpGameEngine.Runtime.Simulation;
using CSharpGameEngine.Runtime.Windows;
namespace CSharpGameEngine.Entities.Tests;
/// <summary>画面が出した知らせを、出た順に残す。知らせを受けるゲームの System の代わり。</summary>
public struct UiSignalLog(){
    public string Text="";
}
/// <summary>
/// 画面の試験で作る Entity の形を宣言する。画面の処理は、ほかの試験の System より早い時期に動く。
/// <see cref="TestSystem"/> が決めた番号（<c>Archetype0</c>～<c>Archetype2</c>）を動かさないように、先に同じ順で宣言する。
/// </summary>
[SystemPhase(SystemPhase.FrameInput)]
[RunsBefore(typeof(UiScreenBegin))]
internal struct UiScreenSpawn:ISystem {
    public void Spawn(ref Position Position){}
    public void Spawn(ref Position Position,ref Velocity Velocity){}
    public void Spawn(ref Position Position,ref Parent Parent){}
    public void Spawn(ref UiInput Input,ref UiSignalLog Log){}
    public void Spawn(ref UiScreen Screen,ref Parent Parent){}
}
[SystemPhase(SystemPhase.FrameInput)]
[RunsAfter(typeof(UiScreenWriteback))]
internal struct UiSignalLogger:ISystem {
    public bool Update(ref UiSignalLog Log,UiScreens Screens){
        if(Screens.Signals.Count==0){ return false; }
        foreach(var (Screen,Signal) in Screens.Signals){ Log.Text+=$"{Screen.Id}:{Signal.Part.Name}={Signal.Value};"; }
        return true;
    }
}
/// <summary>1 フレームずつ進める、1 つの World。画面には何も出さない。</summary>
internal sealed class UiScreenRig:IDisposable {
    internal const string Menu="Assets/UI/メニュー.cgeui",Standard="Assets/UI/標準.cgeuitheme";
    internal State State=new(new World()){ Enabled=true };
    private GeneratedSystemSet Systems;
    private FixedTickScheduler Scheduler=new(60,8);
    internal Entity Input;
    /// <param name="WithInput">読み直す先のように、中身を後から入れる World なら false。</param>
    internal UiScreenRig(bool WithInput=true){
        this.State.SetSimulationTiming(0,60,SystemPhase.FixedSimulation);
        if(WithInput){ this.Input=this.State.World.Create(new UiInput(),new UiSignalLog()); }
    }
    internal Entity Show(string Screen=Menu,string Look=Standard,int Layer=100,bool Open=true)=>this.State.World.Create(new UiScreen{ Screen=Screen,Look=Look,Open=Open,Layer=Layer });
    /// <summary>1/60 秒を 1 フレーム進める。</summary>
    internal void Frame(UiInput?Now=null){
        this.State.World.TrySetComponent(this.Input,Now??new());
        GeneratedGameLoop.RunFrame(ref this.State,ref this.Systems,ref this.Scheduler,1,60);
    }
    /// <summary>押して、離す。</summary>
    internal void Press(UiInput Now){
        this.Frame(Now);
        this.Frame();
    }
    internal UiScreen this[Entity Entity]{
        get{
            Assert.True(this.State.World.TryGetComponent(Entity,out UiScreen Screen));
            return Screen;
        }
    }
    internal (string Path,string Selected)At(Entity Entity)=>(this[Entity].Path,this[Entity].Selected);
    internal void Set(Entity Entity,Func<UiScreen,UiScreen>Change)=>this.State.World.TrySetComponent(Entity,Change(this[Entity]));
    internal string Signals{
        get{
            Assert.True(this.State.World.TryGetComponent(this.Input,out UiSignalLog Log));
            return Log.Text;
        }
    }
    public void Dispose()=>GeneratedGameLoop.Shutdown(ref this.State,ref this.Systems);
}
/// <summary>試験の間だけある、画面と見た目のファイル。</summary>
internal sealed class UiScreenFiles:IDisposable {
    private readonly string Folder=Directory.CreateTempSubdirectory("ui-screen-").FullName;
    internal string Look=>this.Write("見た目.cgeuitheme","""{"schema":"cge-ui-theme/2","rules":{"menu":{},"item":{"font":"Assets/Fonts/NotoSansJP.cgefont"},"text":{"font":"Assets/Fonts/NotoSansJP.cgefont"}}}""");
    internal string Write(string Name,string Text){
        var Path=System.IO.Path.Combine(this.Folder,Name);
        File.WriteAllText(Path,Text);
        return Path;
    }
    internal string Screen(string Name,bool Pause,params string[]Items)=>this.Write(Name+".cgeui",$$"""
        {"schema":"cge-ui/1","kind":"screen","name":"{{Name}}","pause":{{(Pause?"true":"false")}},"cancel":"閉じる","children":[{{string.Join(",",Items.Select(Item=>$$"""{"kind":"item","name":"{{Item}}","text":"{{Item}}","action":"押す"}"""))}}{{(Items.Length==0?"""{"kind":"text","name":"文","text":"文"}""":"")}}]}
        """);
    public void Dispose()=>Directory.Delete(this.Folder,true);
}
