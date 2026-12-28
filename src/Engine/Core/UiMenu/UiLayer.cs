using System.Numerics;
using System.Text.Json;
namespace CSharpGameEngine.Ui;
/// <summary>動きの速さ。</summary>
/// <param name="Time">かかる秒数。</param>
/// <param name="Delay">始まるまでの秒数。</param>
/// <param name="Each">並び順ごとに足す秒数。</param>
internal sealed record UiMotionTime(float Time,string Ease,float Delay,float Each) {
    internal static readonly UiMotionTime None=new(0f,"linear",0f,0f);
    /// <summary>始まりから数えた、終わるまでの秒数。</summary>
    internal float EndOf(int Order)=>this.Delay+this.Each*Order+this.Time;
    /// <summary>始まりから数えた時刻での、進み具合。</summary>
    internal float At(float Elapsed,int Order=0){
        var Ready=Elapsed-this.Delay-this.Each*Order;
        if(Ready<0f){ return 0f; }
        return UiEase.At(this.Ease,this.StepOf(Ready));
    }
    /// <summary>この秒数で進む割合。</summary>
    internal float StepOf(float Seconds){
        if(this.Time<=0f){ return 1f; }
        return Seconds/this.Time;
    }
}
/// <summary>1 枚に並べた連番の絵の切り方。</summary>
internal sealed record UiFrames(int Columns,int Count,float Rate,bool IsLoop) {
    /// <summary>1 枚目が出てからの秒数で見せる、絵の番号。0 から数える。</summary>
    internal int At(float Elapsed){
        if(Elapsed<=0f){ return 0; }
        // 1 フレームの長さを足し合わせた誤差で、1 枚遅れないようにする。
        var Index=UiMath.Whole(Elapsed*this.Rate+1e-3f);
        if(this.IsLoop){ return Index%this.Count; }
        return Math.Min(Index,this.Count-1);
    }
    /// <summary>動かさない時に見せる絵。繰り返す物は 1 枚目、1 回だけの物は最後の絵。</summary>
    internal int Resting{
        get{
            if(this.IsLoop){ return 0; }
            return this.Count-1;
        }
    }
    /// <summary>その番号の絵の範囲。左、上、幅、高さ。</summary>
    internal Vector4 CutOf(int Index,Vector2 Sheet){
        var Size=Sheet/new Vector2(this.Columns,(this.Count+this.Columns-1)/this.Columns);
        return new(Size.X*(Index%this.Columns),Size.Y*(Index/this.Columns),Size.X,Size.Y);
    }
}
/// <summary>
/// 1 つの相手の、1 つの状態に書いてある値。JSON を毎フレーム読まないように、描く時に使う形へ直して持つ。
/// 項目の中の部品（<c>label</c> など）と飾りも、1 つずつこの形になる。書いていない値は <see langword="null"/>。
/// </summary>
internal sealed class UiLayer {
    private readonly IReadOnlyDictionary<string,UiLookValue>Values;
    private readonly string Prefix;
    internal UiLayer(IReadOnlyDictionary<string,UiLookValue>Values,string Prefix){
        this.Values=Values;
        this.Prefix=Prefix;
        this.X=this.Number("x");
        this.Y=this.Number("y");
        this.Tilt=this.Number("tilt");
        this.Scale=this.Number("scale");
        this.Height=this.Number("height");
        (this.ShiftX,this.ShiftY)=this.Pair("shift");
        this.Opacity=this.Number("opacity");
        this.Fill=this.Color("fill");
        this.LineColor=this.Color("line.color");
        this.LineWidth=this.Number("line.width");
        this.Face=this.Word("face.source");
        this.Slice=this.Number("face.slice");
        this.Font=this.Word("font");
        this.Size=this.Number("size");
        this.TextColor=this.Color("color");
        this.OutlineColor=this.Color("outline.color");
        this.OutlineWidth=this.Number("outline.width");
        this.LineHeight=this.Number("lineHeight");
        this.Spacing=this.Number("spacing");
        if(this.Json("show") is { }Show){ this.IsShown=Show.Kind==JsonValueKind.True; }
        this.Points=this.Corners("points");
        if(this.Json("parts") is { }Parts){ this.Parts=[.. UiLookReader.NamesIn(Parts)]; }
        this.LetterFont=this.Word("letters.font");
        this.LetterTilt=this.Number("letters.tilt");
        this.LetterY=this.Number("letters.y");
        this.LetterScale=this.Number("letters.scale");
        this.LetterLook=this.Word("letters.look");
        this.LetterMotion=this.MotionOf("letters.motion");
        this.Motion=this.MotionOf("motion");
        this.Source=this.Word("source");
        this.IsFront=this.Json("layer")?.Text=="front";
        if(this.Json("order") is { }Order){ this.Order=(int)Order.Number; }
        this.Jitter=UiNumber.ReadSpread(this.Json("jitter"),Prefix+"jitter");
        this.Clip=this.Corners("clip");
        this.Place=this.Json("place")?.Text;
        if(this.Json("frames.columns") is { }Columns&&this.Json("frames.count") is { }Count&&this.Json("frames.rate") is { }Rate){
            this.Frames=new((int)Columns.Number,(int)Count.Number,Rate.Number,this.Json("frames.loop") is not { Kind:JsonValueKind.False });
        }
    }
    /// <summary>並べた後のずれ、傾き、大きさ。行ごとの並びも持てる。</summary>
    internal UiNumber?X { get; }
    internal UiNumber?Y { get; }
    internal UiNumber?Tilt { get; }
    internal UiNumber?Scale { get; }
    /// <summary>並べない部品（<c>loss</c>）だけが使う。</summary>
    internal UiNumber?Height { get; }
    internal UiNumber?ShiftX { get; }
    internal UiNumber?ShiftY { get; }
    internal UiNumber?Opacity { get; }
    internal UiPick<Vector4>?Fill { get; }
    internal UiPick<Vector4>?LineColor { get; }
    internal UiNumber?LineWidth { get; }
    internal UiPick<string>?Face { get; }
    internal UiNumber?Slice { get; }
    internal UiPick<string>?Font { get; }
    internal UiNumber?Size { get; }
    internal UiPick<Vector4>?TextColor { get; }
    internal UiPick<Vector4>?OutlineColor { get; }
    internal UiNumber?OutlineWidth { get; }
    internal UiNumber?LineHeight { get; }
    internal UiNumber?Spacing { get; }
    internal bool?IsShown { get; }
    internal Vector2[]?Points { get; }
    /// <summary>出す、中の部品。</summary>
    internal string[]?Parts { get; }
    internal UiPick<string>?LetterFont { get; }
    internal UiNumber?LetterTilt { get; }
    internal UiNumber?LetterY { get; }
    internal UiNumber?LetterScale { get; }
    internal UiPick<string>?LetterLook { get; }
    internal UiMotionTime?LetterMotion { get; }
    internal bool HasLetters=>this.LetterFont is not null||this.LetterTilt is not null||this.LetterY is not null||this.LetterScale is not null||this.LetterLook is not null||this.LetterMotion is not null;
    internal UiMotionTime?Motion { get; }

    // ---- 飾り ----

    internal UiPick<string>?Source { get; }
    internal bool IsFront { get; }
    internal int?Order { get; }
    internal UiNumber?Jitter { get; }
    internal Vector2[]?Clip { get; }
    internal string?Place { get; }
    internal UiFrames?Frames { get; }

    private UiJsonNode?Json(string Name){
        if(this.Values.GetValueOrDefault(this.Prefix+Name) is { IsValid:true }Value){ return Value.Json; }
        return null;
    }
    private UiNumber?Number(string Name)=>UiNumber.Read(this.Json(Name),this.Prefix+Name);
    private (UiNumber?X,UiNumber?Y)Pair(string Name){
        if(this.Json(Name) is not { Items.Count:2 }Json){ return default; }
        return (UiNumber.Read(Json.Items[0],this.Prefix+Name+".0"),UiNumber.Read(Json.Items[1],this.Prefix+Name+".1"));
    }
    private UiPick<string>?Word(string Name)=>UiPick<string>.Read(this.Json(Name),this.Prefix+Name,static Item=>Item.Text);
    private UiPick<Vector4>?Color(string Name)=>UiPick<Vector4>.Read(this.Json(Name),this.Prefix+Name,ColorOf);
    internal static Vector4 ColorOf(UiJsonNode Json){
        var Color=UiColor.Parse(Json.Text);
        return new Vector4(Color.R,Color.G,Color.B,Color.A)/255f;
    }
    private Vector2[]?Corners(string Name)=>CornersOf(this.Json(Name));
    internal static Vector2[]?CornersOf(UiJsonNode?Json){
        if(Json is null){ return null; }
        return [.. Json.Items.Select(static Point=>new Vector2(Point.Items[0].Number,Point.Items[1].Number))];
    }
    private UiMotionTime?MotionOf(string Name){
        float Seconds(string Entry)=>this.Json(Name+"."+Entry)?.Number??0f;
        if(!this.Values.Keys.Any(Path=>Path.StartsWith(this.Prefix+Name+".",StringComparison.Ordinal))){ return null; }
        return new(Seconds("time"),this.Json(Name+".ease")?.Text??"linear",Seconds("delay"),Seconds("each"));
    }
}
/// <summary>
/// 1 つの相手の、全部の状態の値。<see cref="Over"/> は、<see cref="States"/> と同じ順で、弱い状態から並ぶ。
/// 中の部品と飾りも、同じ順の並びを持つ。
/// </summary>
internal sealed class UiLayers {
    private static readonly string[]NoMembers=[];
    private readonly Dictionary<string,UiLayers>Inner=new(StringComparer.Ordinal);
    private readonly Dictionary<UiStates,float[]>Whole=[];
    /// <param name="Base">状態の無い値。</param>
    /// <param name="Over">状態ごとの値。値が 1 つも無い状態は入れない。</param>
    internal UiLayers(UiKind Kind,IReadOnlyDictionary<string,UiLookValue>Base,IReadOnlyList<(UiStates State,IReadOnlyDictionary<string,UiLookValue>Values)>Over):this([.. Over.Select(static Item=>Item.State)],Base,[.. Over.Select(static Item=>Item.Values)],"",null,false){
        string[]Known=UiLookTable.PartsOf(Kind);
        if(Kind==UiKind.Gauge){ Known=[.. Known,UiLookTable.Loss]; }
        foreach(var Name in Known){ this.Inner.Add(Name,new(this.States,Base,[.. Over.Select(static Item=>Item.Values)],Name+".",this,false)); }
        this.UsualParts=[.. UiLookTable.DefaultParts.Intersect(UiLookTable.PartsOf(Kind))];
    }
    private UiLayers(UiStates[]States,IReadOnlyDictionary<string,UiLookValue>Base,IReadOnlyDictionary<string,UiLookValue>[]Over,string Prefix,UiLayers?Owner,bool IsDecor){
        UiLayer?Read(IReadOnlyDictionary<string,UiLookValue>Values){
            if(Prefix.Length>0&&!Values.Keys.Any(Path=>Path.StartsWith(Prefix,StringComparison.Ordinal))){ return null; }
            return new(Values,Prefix);
        }
        this.States=States;
        this.Base=Read(Base);
        this.Over=[.. Over.Select(Read)];
        this.Path=Prefix.TrimEnd('.');
        // 中の部品と飾りは、自分の motion を書いていなければ、入れ物と同じ速さで動く。
        UiMotionTime?Usual=null;
        if(IsDecor){ Usual=this.Base?.Motion; }
        this.Times=[.. States.Select((_,Index)=>this.Over[Index]?.Motion??Usual??Owner?.Times[Index]??UiMotionTime.None)];
        this.Coming=Usual??Owner?.Coming??UiMotionTime.None;
        var Closed=Array.IndexOf(States,UiStates.Closed);
        if(Usual is null&&Closed>=0){ this.Coming=this.Times[Closed]; }
        this.Decors=ReadDecors(Prefix+"decor.",States,Base,Over,this);
        this.Children=ReadDecors(Prefix+"children.",States,Base,Over,this);
        if(IsDecor){ this.Closed=Closing(Prefix+"closed.",Base,Over); }
    }
    /// <summary>飾り 1 つの値だけを読む。場面の飾りに使う。</summary>
    internal static IReadOnlyList<(string Name,UiLayers Layers)>ReadScene(IReadOnlyDictionary<string,UiLookValue>Values)=>ReadDecors("",[],Values,[],null);
    /// <summary>飾り 1 つを、中の飾りを除いて読む。</summary>
    /// <param name="Path">値の道のうち、飾りの所まで。</param>
    internal static UiLayers ReadDecor(IReadOnlyDictionary<string,UiLookValue>Values,string Path)=>new([],Values,[],Path+".",null,true);
    private static UiLayer?Closing(string Prefix,IReadOnlyDictionary<string,UiLookValue>Base,IReadOnlyDictionary<string,UiLookValue>[]Over)=>Over.Append(Base).Where(Values=>Values.Keys.Any(Path=>Path.StartsWith(Prefix,StringComparison.Ordinal))).Select(Values=>new UiLayer(Values,Prefix)).FirstOrDefault();
    private static List<(string Name,UiLayers Layers)>ReadDecors(string Prefix,UiStates[]States,IReadOnlyDictionary<string,UiLookValue>Base,IReadOnlyDictionary<string,UiLookValue>[]Over,UiLayers?Owner){
        var Result=new List<(string Name,UiLayers Layers)>();
        foreach(var Name in Over.Prepend(Base).SelectMany(static Values=>Values.Keys).Where(Path=>Path.StartsWith(Prefix,StringComparison.Ordinal)).Select(Path=>Path[Prefix.Length..].Split('.')[0]).Distinct()){
            Result.Add((Name,new(States,Base,Over,Prefix+Name+".",Owner,true)));
        }
        // 順を状態で変えることはできるが、比べるのは一番強い物とする。
        Result.Sort(static (Left,Right)=>Left.Layers.Order.CompareTo(Right.Layers.Order));
        return Result;
    }
    /// <summary>値が書いてある状態。弱い順。</summary>
    internal UiStates[]States { get; }
    /// <summary>それぞれの状態へ動く速さ。並びは <see cref="States"/> と同じ。</summary>
    internal UiMotionTime[]Times { get; }
    /// <summary>いつもある飾りが、画面の開閉で出入りする速さ。</summary>
    internal UiMotionTime Coming { get; }
    /// <summary>部品の中での道。部品そのものなら空。時間割の相手を探す時に使う。</summary>
    internal string Path { get; }
    internal UiLayer?Base { get; }
    internal UiLayer?[]Over { get; }
    /// <summary>書いてある物の全部。弱い順。</summary>
    internal IEnumerable<UiLayer>All=>this.Over.Prepend(this.Base).OfType<UiLayer>();
    /// <summary><c>order</c> の小さい順の飾り。</summary>
    internal IReadOnlyList<(string Name,UiLayers Layers)>Decors { get; }
    /// <summary>切り抜きの中に入れた飾り。</summary>
    internal IReadOnlyList<(string Name,UiLayers Layers)>Children { get; }
    /// <summary>飾りの、出ていない時の姿。</summary>
    internal UiLayer?Closed { get; }
    /// <summary><c>parts</c> を書かなければ出す、中の部品。</summary>
    internal string[]UsualParts { get; }=NoMembers;
    internal int Order=>this.All.LastOrDefault(static Layer=>Layer.Order is not null)?.Order??0;
    internal bool IsFront=>this.All.Any(static Layer=>Layer.IsFront);
    /// <summary>この状態に入り終わるまでの秒数。中の部品と飾りも入れた、一番長い物。</summary>
    internal float LengthOf(UiStates State,int Order){
        var Result=0f;
        for(var Index=0;Index<this.States.Length;Index++){
            if(this.States[Index]==State&&this.Over[Index] is not null){ Result=Math.Max(Result,this.Times[Index].EndOf(Order)); }
        }
        if(State==UiStates.Closed&&this.Closed is not null&&this.Base is not null){ Result=Math.Max(Result,this.Coming.EndOf(Order)); }
        foreach(var Part in this.Inner.Values){ Result=Math.Max(Result,Part.LengthOf(State,Order)); }
        foreach(var (_,Decor) in this.Decors){ Result=Math.Max(Result,Decor.LengthOf(State,Order)); }
        foreach(var (_,Child) in this.Children){ Result=Math.Max(Result,Child.LengthOf(State,Order)); }
        return Result;
    }
    /// <summary>中の部品。</summary>
    internal UiLayers this[string Part]=>this.Inner[Part];
    internal bool Has(string Part)=>this.Inner.TryGetValue(Part,out var Found)&&Found.All.Any();
    /// <summary>入り切りした後の入り具合。入っていれば 1、いなければ 0。</summary>
    internal float[]WeightsAt(UiStates Active){
        if(this.Whole.TryGetValue(Active,out var Found)){ return Found; }
        var Result=new float[this.States.Length];
        for(var Index=0;Index<Result.Length;Index++){
            if((Active&this.States[Index])!=0){ Result[Index]=1f; }
        }
        this.Whole.Add(Active,Result);
        return Result;
    }
}
/// <summary>
/// 相手 1 つの、今の姿。状態ごとの値を入り具合の分だけ弱い状態から順に近づけ、その後で時間割を当てる。
/// </summary>
internal readonly struct UiPose {
    private readonly float[]Weights;
    /// <summary>今入っている状態。字体や絵のような、混ぜられない値を決める。</summary>
    private readonly UiStates Active;
    private readonly int Row;
    private readonly bool IsDecor;
    /// <summary>動きの控え。無ければ、動きが全部終わった姿になる。</summary>
    private readonly UiActor?Actor;
    /// <summary>飾りが <c>closed</c> の姿に、どれだけ近いか。</summary>
    private readonly float Away;
    internal UiPose(UiLayers Layers,UiStates Active,UiDice Dice,int Row,UiActor?Actor=null,bool IsDecor=false){
        this.Layers=Layers;
        this.Active=Active;
        this.Dice=Dice;
        this.Row=Row;
        this.Actor=Actor;
        this.IsDecor=IsDecor;
        this.Weights=Actor?.WeightsOf(Layers)??Layers.WeightsAt(Active);
        this.Presence=1f;
        if(!IsDecor){ return; }
        if(Layers.Base is null){
            this.Presence=0f;
            for(var Index=0;Index<this.Weights.Length;Index++){
                if(Layers.Over[Index] is not null){ this.Presence=Math.Max(this.Presence,this.Weights[Index]); }
            }
        }else if(Layers.Closed is not null&&Actor is not null){
            this.Presence=1f-Actor.ClosedAt(Layers.Coming);
        }
        if(Layers.Closed is not null){ this.Away=1f-this.Presence; }
    }
    private UiPose(in UiPose From,UiDice Dice){
        this=From;
        this.Dice=Dice;
    }
    internal UiLayers Layers { get; }
    internal UiDice Dice { get; }
    /// <summary>飾りが、どれだけ出ているか。状態の無い鍵に書いてあれば、閉じている間のほかは、いつも 1。</summary>
    internal float Presence { get; }
    internal bool IsClosing=>(this.Active&UiStates.Closed)!=0;
    internal UiPose this[string Part]=>new(this.Layers[Part],this.Active,this.Dice,this.Row,this.Actor);
    internal UiPose With(UiDice Dice)=>new(in this,Dice);
    internal UiPose Decor(UiLayers Decor)=>new(Decor,this.Active,this.Dice,this.Row,this.Actor,true);
    /// <summary>入り具合。飾りでは、最初に出てくる状態の値から始めるので、その分は 1 とする。</summary>
    private float WeightOf(int Index){
        if(!this.IsDecor||this.Layers.Base is not null||this.Weights[Index]<=0f){ return this.Weights[Index]; }
        for(var Before=0;Before<Index;Before++){
            if(this.Layers.Over[Before] is not null&&this.Weights[Before]>0f){ return this.Weights[Index]; }
        }
        return 1f;
    }
    /// <summary>入り切ったら、誤差を残さず <paramref name="To"/> にする。</summary>
    internal static float Mix(float From,float To,float Weight){
        if(Weight>=1f){ return To; }
        return From+(To-From)*Weight;
    }
    internal float Number(Func<UiLayer,UiNumber?>Of,float Usual){
        var Result=Usual;
        if(this.Layers.Base is { }Base&&Of(Base) is { }First){ Result=First.At(this.Dice,this.Row); }
        for(var Index=0;Index<this.Weights.Length;Index++){
            if(this.Weights[Index]<=0f||this.Layers.Over[Index] is not { }Over||Of(Over) is not { }Next){ continue; }
            Result=Mix(Result,Next.At(this.Dice,this.Row),this.WeightOf(Index));
        }
        if(this.Away>0f&&Of(this.Layers.Closed!) is { }Far){ Result=Mix(Result,Far.At(this.Dice,this.Row),this.Away); }
        return Result;
    }

    // ---- 時間割も当てた値 ----

    /// <summary>この相手の、この値を動かしている時間割か。項目の字の色は、中の字の部品の全部に効く。</summary>
    private bool IsFor(UiTrack Track,string Property)=>Track.Property==Property&&(Track.Target==this.Layers.Path||(Property=="color"&&Track.Target.Length==0&&!this.IsDecor));
    private bool IsPlaying=>this.Actor is { Plays.Count:>0 };
    internal Vector2 Shift{
        get{
            var Result=new Vector2(this.Number(static Layer=>Layer.ShiftX,0f),this.Number(static Layer=>Layer.ShiftY,0f));
            if(!this.IsPlaying){ return Result; }
            foreach(var Play in this.Actor!.Plays){
                if(this.IsFor(Play.Track,"shift")){ Result+=Play.Track.Pair(in Play,this.Dice); }
            }
            return Result;
        }
    }
    internal float Tilt{
        get{
            var Result=this.Number(static Layer=>Layer.Tilt,0f);
            if(!this.IsPlaying){ return Result; }
            foreach(var Play in this.Actor!.Plays){
                if(this.IsFor(Play.Track,"tilt")){ Result+=Play.Track.Number(in Play,this.Dice); }
            }
            return Result;
        }
    }
    internal float Scale=>this.Multiplied("scale",this.Number(static Layer=>Layer.Scale,1f));
    /// <summary>濃さ。時間割で 1 より大きくしても、1 までにする。</summary>
    internal float Opacity=>Math.Min(1f,this.Multiplied("opacity",this.Number(static Layer=>Layer.Opacity,1f)));
    private float Multiplied(string Property,float Result){
        if(!this.IsPlaying){ return Result; }
        foreach(var Play in this.Actor!.Plays){
            if(this.IsFor(Play.Track,Property)){ Result*=Play.Track.Number(in Play,this.Dice); }
        }
        return Result;
    }
    private Vector4 Colored(string Property,Vector4 Result){
        if(!this.IsPlaying){ return Result; }
        foreach(var Play in this.Actor!.Plays){
            if(this.IsFor(Play.Track,Property)){ Result=Play.Track.Color(in Play,this.Dice,Result); }
        }
        return Result;
    }
    /// <summary>面の色。書いていない所からは、透明な同じ色から始める。何も書いていなければ <see langword="null"/>。</summary>
    internal Vector4?Fill{
        get{
            var Result=this.Color(static Layer=>Layer.Fill);
            if(!this.IsPlaying){ return Result; }
            foreach(var Play in this.Actor!.Plays){
                if(!this.IsFor(Play.Track,"fill")){ continue; }
                // もとの色が無ければ、相手の色を透明にした物から寄せる。
                var From=Result??Play.Track.Color(in Play,this.Dice,Vector4.One) with { W=0f };
                Result=Play.Track.Color(in Play,this.Dice,From);
            }
            return Result;
        }
    }
    /// <summary>飾りの色。書いていなければ白。</summary>
    internal Vector4 DecorFill=>this.Colored("fill",this.ColorFrom(static Layer=>Layer.Fill,Vector4.One));
    internal Vector4 TextColor=>this.Colored("color",this.ColorFrom(static Layer=>Layer.TextColor,Vector4.One));
    /// <summary>多角形の角。書いていなければ <see langword="null"/>。</summary>
    internal Vector2[]?Points{
        get{
            var Result=this.Corners(static Layer=>Layer.Points);
            if(!this.IsPlaying){ return Result; }
            foreach(var Play in this.Actor!.Plays){
                if(this.IsFor(Play.Track,"points")){ Result=Play.Track.Corners(in Play,Result); }
            }
            return Result;
        }
    }

    /// <summary>切り抜く多角形の角。書いていなければ <see langword="null"/>。</summary>
    internal Vector2[]?Clip=>this.Corners(static Layer=>Layer.Clip);

    // ---- 色と、混ぜられない値 ----

    private Vector4?Color(Func<UiLayer,UiPick<Vector4>?>Of){
        Vector4?Result=null;
        if(this.Layers.Base is { }Base&&Of(Base) is { }First){ Result=First.At(this.Dice); }
        for(var Index=0;Index<this.Weights.Length;Index++){
            if(this.Weights[Index]<=0f||this.Layers.Over[Index] is not { }Over||Of(Over) is not { }Next){ continue; }
            var To=Next.At(this.Dice);
            Result=UiMath.Lerp(Result??To with { W=0f },To,this.WeightOf(Index));
        }
        return Result;
    }
    /// <summary>書いていなければ <paramref name="Usual"/> の色から始める。</summary>
    internal Vector4 ColorFrom(Func<UiLayer,UiPick<Vector4>?>Of,Vector4 Usual){
        var Result=Usual;
        if(this.Layers.Base is { }Base&&Of(Base) is { }First){ Result=First.At(this.Dice); }
        for(var Index=0;Index<this.Weights.Length;Index++){
            if(this.Weights[Index]<=0f||this.Layers.Over[Index] is not { }Over||Of(Over) is not { }Next){ continue; }
            Result=UiMath.Lerp(Result,Next.At(this.Dice),this.WeightOf(Index));
        }
        if(this.Away>0f&&Of(this.Layers.Closed!) is { }Far){ Result=UiMath.Lerp(Result,Far.At(this.Dice),this.Away); }
        return Result;
    }
    /// <summary>混ぜられない値。入っている状態のうち、一番強い物に書いてある値を使う。</summary>
    internal T?Last<T>(Func<UiLayer,T?>Of) where T:class{
        for(var Index=this.Layers.Over.Length-1;Index>=0;Index--){
            if(this.IsOn(Index)&&Of(this.Layers.Over[Index]!) is { }Found){ return Found; }
        }
        if(this.Layers.Base is not { }Base){ return null; }
        return Of(Base);
    }
    /// <summary>出入りの途中の飾りは、状態から外れても、出ている間は同じ絵のままにする。</summary>
    private bool IsOn(int Index)=>this.Layers.Over[Index] is not null&&((this.Active&this.Layers.States[Index])!=0||(this.IsDecor&&this.Layers.Base is null&&this.Weights[Index]>0f));
    internal string Word(Func<UiLayer,UiPick<string>?>Of,string Usual){
        if(this.Last(Of) is not { }Pick){ return Usual; }
        return Pick.At(this.Dice);
    }
    internal bool IsShown{
        get{
            for(var Index=this.Layers.Over.Length-1;Index>=0;Index--){
                if(this.IsOn(Index)&&this.Layers.Over[Index]!.IsShown is { }Found){ return Found; }
            }
            return this.Layers.Base?.IsShown??true;
        }
    }
    /// <summary>その中の部品を出すか。</summary>
    internal bool Shows(string Part){
        if(!this[Part].IsShown){ return false; }
        return (this.Last(static Layer=>Layer.Parts)??this.Layers.UsualParts).Contains(Part);
    }
    /// <summary>点の数が同じなら混ぜ、違えばすぐ替える。</summary>
    private Vector2[]?Corners(Func<UiLayer,Vector2[]?>Of){
        Vector2[]?Result=null;
        if(this.Layers.Base is { }Base){ Result=Of(Base); }
        for(var Index=0;Index<this.Weights.Length;Index++){
            if(this.Weights[Index]<=0f||this.Layers.Over[Index] is not { }Over||Of(Over) is not { }Next){ continue; }
            Result=Mix(Result,Next,this.WeightOf(Index),(this.Active&this.Layers.States[Index])!=0);
        }
        if(this.Away>0f&&Of(this.Layers.Closed!) is { }Far){ Result=Mix(Result,Far,this.Away,false); }
        return Result;
    }
    /// <param name="IsOn">点の数が違う時に、替えた後の形にするか。</param>
    internal static Vector2[]Mix(Vector2[]?From,Vector2[]To,float Weight,bool IsOn){
        if(Weight>=1f){ return To; }
        if(From is null||From.Length!=To.Length){
            if(IsOn||From is null){ return To; }
            return From;
        }
        var Result=new Vector2[To.Length];
        for(var Index=0;Index<To.Length;Index++){ Result[Index]=UiMath.Lerp(From[Index],To[Index],Weight); }
        return Result;
    }
}
