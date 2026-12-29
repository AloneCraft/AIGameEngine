using System.Numerics;
using CSharpGameEngine.Ui;
namespace CSharpGameEngine.Tests;
/// <summary>画面 1 枚を、1/60 秒ずつ動かす。入力から絵までを、ゲームと同じ順で通す。</summary>
internal sealed class UiMotionRig{
    internal const float Tick=1f/60f;
    /// <summary>段階 5 の合格条件の画面。検査役のゲームと同じファイルを使う。</summary>
    internal static readonly string CutMoves=File.ReadAllText(Path.Combine(Samples.Repository,"tests","UiMenuProbe","Assets","動き","切り抜き動き.cgeuitheme"));
    internal static UiMenu Cut()=>new(Samples.Screen(Samples.Text("メニュー.cgeui")),Samples.Look(CutMoves,UiShapeSamples.CutLook));
    /// <summary>縦に並ぶ 3 つの項目。1 つ目と 3 つ目は下位を持つ。</summary>
    internal static readonly string Three=UiMenuSamples.InMenu(string.Join(",",UiMenuSamples.Submenu("甲",UiMenuSamples.Item("甲1"),UiMenuSamples.Item("甲2")),UiMenuSamples.Item("乙"),UiMenuSamples.Submenu("丙",UiMenuSamples.Item("丙1"))));

    private readonly IUiMeasure Measure;
    private readonly UiMenuControl Control=new();
    private UiMenuLayout?Shown;
    private long Microseconds;
    /// <summary>最後に描いた時刻。</summary>
    internal UiClock Clock { get;private set; }
    internal UiMenu Menu { get; }
    internal UiMotion Motion { get; }
    internal UiMenuState At;
    internal List<UiDraw>Draws { get;private set; }=[];
    /// <summary>まだ受け取っていない音も含めて、鳴らした音の全部。</summary>
    internal List<string>Sounds { get; }=[];
    internal UiMotionRig(UiMenu Menu,bool IsStill=false,bool IsOpened=false,IUiMeasure?Measure=null){
        this.Menu=Menu;
        this.Measure=Measure??UiMenuSamples.Measure;
        this.Motion=new(IsOpened){ IsStill=IsStill };
        this.Control.Restart(default);
    }
    /// <param name="Rules">項目は高さ 40、幅 200。</param>
    internal static UiMotionRig Of(string Rules,string Clips="{}",string?Screen=null,bool IsStill=false)=>new(new(Samples.Screen(Screen??Three),Samples.Look($$"""{"schema":"cge-ui-theme/2","rules":{"menu":{},"item":{"height":40,"width":200,"fill":"#FFFFFF"}{{Rules}}},"clips":{{Clips}}}""")),IsStill);
    /// <summary>1 フレーム進めて、描く。</summary>
    internal List<UiDraw>Frame(UiMenuInput Now=default,float Seconds=Tick){
        if(!this.Motion.IsClosing){
            this.At=this.Control.Step(this.Menu,this.At,in Now,Seconds,this.Shown,[]);
            if(this.Control.Chose.Length>0){ this.Motion.Choose(this.Control.Chose); }
            foreach(var Key in this.Control.Activated){ this.Motion.Activate(Key); }
            this.Shown=UiMenuLayout.Create(this.Menu,this.At,UiShapeSamples.Wide,this.Measure,this.Control.Scroll);
        }
        this.Draws=[];
        this.Clock=new(this.Microseconds,0,this.Motion.IsStill);
        UiMenuPainter.Paint(this.Menu,this.At,this.Shown!,this.Control.Hovered,this.Control.Pressed,this.Measure,this.Draws,this.Clock,this.Motion);
        this.Microseconds+=UiClock.From(Seconds);
        this.Sounds.AddRange(this.Motion.Sounds);
        this.Motion.Sounds.Clear();
        return this.Draws;
    }
    internal void Frames(int Count){
        for(var Index=0;Index<Count;Index++){ this.Frame(); }
    }
    internal UiMenuLayout Layout=>this.Shown!;
    internal static readonly UiMenuInput Down=new(MoveY:1f),Up=new(MoveY:-1f),Submit=new(Submit:true),Cancel=new(Cancel:true);
    /// <summary>部品の面の、左上の場所。描いていなければ <see langword="null"/>。</summary>
    internal Vector2?PlaceOf(string Part)=>this.FaceOf(Part) is { }Draw?Vector2.Transform(Draw.Place,Draw.Turn??Matrix3x2.Identity):null;
    internal UiDraw?FaceOf(string Part)=>this.All(Part,UiDrawKind.Fill).Select(static Draw=>(UiDraw?)Draw).FirstOrDefault();
    internal UiDraw?TextOf(string Part)=>this.All(Part,UiDrawKind.Text).Select(static Draw=>(UiDraw?)Draw).FirstOrDefault();
    internal IEnumerable<UiDraw>All(string Part,UiDrawKind Kind)=>this.Draws.Where(Draw=>Draw.Part==Part&&Draw.Kind==Kind);
    /// <summary>面の濃さ。描いていなければ 0。</summary>
    internal float OpacityOf(string Part)=>this.FaceOf(Part)?.Color.W??0f;
}
