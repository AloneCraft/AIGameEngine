using System.Numerics;
using System.Runtime.InteropServices;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Numerics;

namespace CSharpGameEngine.Effects;

/// <summary>置いた物の、世界での場所と向き。</summary>
public readonly record struct EffectPose(Logical.Vector3 Place,Vector3 Right,Vector3 Up,Vector3 Forward);

/// <summary>置いた効果 1 つの、CPU の側の記録。</summary>
public sealed class EffectPlacement {
    internal EffectPose Pose;
    internal uint Seed;
    internal float Importance;
    /// <summary>粒を測る固定点。先頭が今の物で、後ろは、前に生まれた粒が残っている間だけ使う。</summary>
    internal readonly List<EffectAnchor>Anchors=[];
    /// <summary>生まれる段ごとの、まだ 1 個に満たない分。1 秒の刻みの数を掛けた値で持つので、割り切れない速さでもずれない。</summary>
    internal float[]Owed=[];
    /// <summary>場面から最後に集めた語。種類と、GPU の行ごとに持つ。</summary>
    internal readonly Dictionary<(Type Source,int Row),uint[]>Gathered=[];
    internal uint NextSerial;
    internal ulong FirstTick;
    internal bool IsSeen;
    /// <summary>立体の格子の箱と、その置き場。箱がなければ負。</summary>
    internal int Slot=-1;
    internal EffectBox Box;
    internal Logical.Vector3 BoxPlace;
    internal uint BoxVersion;
    public int AnchorCount=>this.Anchors.Count;
    /// <summary>今の値の写し。</summary>
    internal EffectPlacement Copy(){
        var Result=new EffectPlacement{ Pose=this.Pose,Seed=this.Seed,Importance=this.Importance,Owed=[..this.Owed],NextSerial=this.NextSerial,FirstTick=this.FirstTick,Slot=this.Slot,Box=this.Box,BoxPlace=this.BoxPlace,BoxVersion=this.BoxVersion };
        Result.Anchors.AddRange(this.Anchors);
        foreach(var (Key,Words) in this.Gathered){ Result.Gathered.Add(Key,Words); }
        return Result;
    }
}

/// <summary>固定点 1 つ。GPU の行 1 つを使う。</summary>
internal readonly record struct EffectAnchor(int Row,Logical.Vector3 Place,ulong LastUse);

/// <summary>
/// 同じ種類の効果を、まとめて GPU の 1 組の計算にする。固定ティックごとに、置いた物の値と生まれる数を集める。
/// ECS の値を読むだけで、GPU の結果は戻さない。
/// </summary>
public sealed class EffectGroup {
    /// <summary>1 フレームに進める刻みの上限。ゲームの固定ティックの上限と同じ。超えた分は捨てて <see cref="SkippedTicks"/> に数える。</summary>
    public const int MaximumTicks=EffectBatch.MaximumTicks;
    /// <summary>置いた物が固定点からこれより離れたら、新しい固定点を使う。離れるほど小数の刻みが粗くなる。</summary>
    private const float AnchorReach=1000f;
    /// <summary>前の固定点を残す刻みの数（1 分）。</summary>
    private const ulong AnchorTicks=3600;
    /// <summary>消えた物の行を、ほかの物に使い回すまでの刻みの数。その間に、残った粒が消える。</summary>
    private const ulong RowRest=EffectSchedule.LongestGap;
    private const int RowHeaderWords=8;
    private const int BirthWords=4;
    /// <summary>状態を持たない粒の、行の見出し。進んだ刻みの数と、1 刻みの秒。</summary>
    private const int TicksWord=5;
    private const int StepWord=6;
    private const int LongestLoop=4095;
    /// <summary>置いた物の番号は、並べ替えの鍵の 16 ビットに入れる。</summary>
    private const int MaximumRows=ushort.MaxValue;

    private readonly record struct Birth(EffectPlacement Owner,int Row,int Kind,int Count,uint Serial,int EventAt,bool IsBurst);
    private readonly Dictionary<Entity,EffectPlacement>Placements=[];
    private readonly Queue<(int Row,ulong Tick)>Resting=[];
    private readonly List<Birth>Births=[];
    private readonly List<uint>EventWords=[];
    private readonly List<EffectTick>Ticks=[];
    private readonly List<(EffectPlacement Owner,int Count,int Life)>Loops=[];
    private readonly List<Entity>Gone=[];
    private readonly int BirthKinds;
    private readonly int TickRate;
    /// <summary>生まれる段ごとの、まだ粒にしていない出来事。中身は <c>List&lt;出来事&gt;</c>。</summary>
    private readonly System.Collections.IList?[]Events;
    private uint[]Rows=[];
    private uint[]Shown=[];
    /// <summary>曲線の表。刻みの行で使う物と、描く行で使う物。</summary>
    private readonly EffectTables Tables=new();
    private readonly EffectTables ShownTables=new();
    private Vector3[]Centers=[];
    private int RowCount;
    /// <summary>今までで、いちばん多かった行の数。時刻を戻して行が減っても、GPU には前の粒が残っているので、描く行は減らさない。</summary>
    private int MostRows;
    private bool WasSubmitted;
    private bool IsShowing;
    /// <summary>空いている箱の置き場。</summary>
    private readonly Stack<int>FreeSlots=[];
    private readonly List<EffectBoxPlace>Boxes=[];
    private readonly List<EffectFogPlace>Fogs=[];
    private uint LastBoxVersion;
    /// <summary>時刻を外から決めるときの記録。ふつうの効果では null。</summary>
    private readonly EffectHistory?History;
    private uint Take;
    /// <summary>時刻が遠くへ飛んだときに、1 度に進める刻みの上限。何フレームかに分けて追いつく。</summary>
    private const int MaximumReplay=64;
    /// <summary>最後に合わせた時刻が、前から少しだけ進んだか。止まっているか、飛んだときは、刻みの間を補わない。</summary>
    private bool IsFlowing=true;

    /// <param name="BirthKinds">生まれる段の数。</param>
    /// <param name="TickRate">1 秒の刻みの数。</param>
    /// <param name="HasClock">時刻を <see cref="Aim"/> で決めるか。置く物は 1 つだけにする。</param>
    public EffectGroup(EffectProgram Program,int BirthKinds,int TickRate,bool HasClock=false){
        if(HasClock){ this.History=new(Program); }
        this.Program=Program;
        this.BirthKinds=BirthKinds;
        this.TickRate=TickRate;
        this.Events=new System.Collections.IList?[BirthKinds];
        for(var Slot=(Program.Boxes?.Boxes??0)-1;Slot>=0;Slot--){ this.FreeSlots.Push(Slot); }
    }

    public EffectProgram Program { get; }
    /// <summary>次に集める刻みの番号。1 から始まる。</summary>
    public ulong Tick { get; private set; }=1;
    /// <summary>処理が間に合わずに捨てた刻みの数。</summary>
    public long SkippedTicks { get; private set; }
    public int PlacedCount=>this.Placements.Count;
    /// <summary>描く段ごとの形。形を置かない段では null。</summary>
    internal EffectShape?[]Shapes { get; set; }=[];

    /// <summary>この固定ティックに、値を集めて進める回数。ふつうの効果では、いつも 1。</summary>
    public int Turns { get; private set; }=1;
    /// <summary>時刻を外から決めるときの、CPU の側の記録。</summary>
    internal sealed record Past(ulong Tick,int RowCount,(int Row,ulong Tick)[]Resting,uint LastBoxVersion,int[]FreeSlots,(Entity Entity,EffectPlacement Placed)[]Placements);
    private Past Remember()=>new(this.Tick,this.RowCount,[..this.Resting],this.LastBoxVersion,[..this.FreeSlots],[..this.Placements.Select(static Item=>(Item.Key,Item.Value.Copy()))]);
    private void Recall(Past Past){
        this.Tick=Past.Tick;
        this.RowCount=Past.RowCount;
        this.LastBoxVersion=Past.LastBoxVersion;
        this.Resting.Clear();
        foreach(var Item in Past.Resting){ this.Resting.Enqueue(Item); }
        this.FreeSlots.Clear();
        foreach(var Slot in Past.FreeSlots.Reverse()){ this.FreeSlots.Push(Slot); }
        this.Placements.Clear();
        foreach(var (Entity,Placed) in Past.Placements){ this.Placements.Add(Entity,Placed.Copy()); }
    }

    /// <summary>
    /// 効果の時刻を、始めから <paramref name="Target"/> 刻み進んだ所に合わせる。1 度通った刻みは、記録した値で進める。その先は、今の値で進める。
    /// </summary>
    /// <param name="Take">前と違えば、記録を捨てて、始めから進め直す。</param>
    internal void Aim(ulong Target,uint Take=0u){
        var Now=this.Tick-1ul;
        this.IsFlowing=Target>Now&&Target-Now<=MaximumTicks;
        this.Turns=1;
        if(this.Program.IsStill){
            // 粒は番号と時刻だけで決まるので、記録は要らない。
            this.Tick=Math.Max(Target,1ul);
            if(Target==0ul){
                this.Turns=0;
                this.Placements.Clear();
            }
            return;
        }
        if(Take!=this.Take){
            this.Take=Take;
            this.History!.Clear();
            Now=this.Return(Now,0ul);
        }
        if(Target<Now||Target>Now&&this.History!.Last>Now){ Now=this.Return(Now,Target); }
        // 記録のない先。1 度に全部は進めず、何回かの固定ティックに分けて追いつく。
        this.Turns=(int)Math.Min(Target-Now,MaximumReplay);
    }
    /// <summary>記録した刻みを、もう一度進める。戻り値は、たどり着いた刻み。</summary>
    private ulong Return(ulong Now,ulong Target){
        var Again=this.History!.Seek(Now,Target,out var Reached,out var After);
        // 置き場を戻すなら、まだ渡していない刻みは要らない。写しを残す刻みがあるときは、後で使うので進める。
        if((Again.Length==0||Again[0].ReturnTo is not null)&&!this.Ticks.Exists(static Tick=>Tick.KeepAs!=EffectTick.NoSlot)){ this.Ticks.Clear(); }
        this.Ticks.AddRange(Again);
        this.Recall(After??new(1ul,0,[],0u,[..Enumerable.Range(0,this.Program.Boxes?.Boxes??0)],[]));
        return Reached;
    }
    /// <summary>この固定ティックの 1 回分を、集め終えた。</summary>
    public void EndTurn(){
        if(this.History is not null){ this.CommitTick(); }
    }
    /// <summary>この固定ティックに来た出来事を捨てる。</summary>
    internal void ForgetEvents(){
        foreach(var Kept in this.Events){ Kept?.Clear(); }
    }

    /// <summary>この刻みで置いてある物を伝える。伝えなかった物は、刻みの終わりに、粒と一緒に消える。</summary>
    /// <param name="Seed">0 なら、Entity から決める。</param>
    public EffectPlacement?Place(Entity Entity,in EffectPose Pose,uint Seed=0u,float Importance=0f){
        if(Seed==0u){ Seed=((uint)Entity.Index*2654435761u^(uint)Entity.Generation)|1u; }
        if(!this.Placements.TryGetValue(Entity,out var Placed)){
            if(this.TakeRow() is not { } First){ return null; }
            Placed=new(){ Pose=Pose,Seed=Seed,Importance=Importance,Owed=new float[this.BirthKinds],FirstTick=this.Tick };
            if(this.History is not null){ Placed.FirstTick=1ul; }
            Placed.Anchors.Add(new(First,Pose.Place,this.Tick));
            this.Placements.Add(Entity,Placed);
        }
        Placed.Pose=Pose;
        Placed.Seed=Seed;
        Placed.Importance=Importance;
        Placed.IsSeen=true;
        this.MoveAnchor(Placed);
        return Placed;
    }
    private void MoveAnchor(EffectPlacement Placed){
        var Now=Placed.Anchors[0];
        if((Placed.Pose.Place-Now.Place).TryToSingle(out var Away)&&Away.LengthSquared()<=AnchorReach*AnchorReach){
            Placed.Anchors[0]=Now with{ LastUse=this.Tick };
        }else if(this.TakeRow() is { } Row){
            Placed.Anchors.Insert(0,new(Row,Placed.Pose.Place,this.Tick));
        }
        for(var Index=Placed.Anchors.Count-1;Index>0;Index--){
            if(this.Tick-Placed.Anchors[Index].LastUse<AnchorTicks){ break; }
            this.Resting.Enqueue((Placed.Anchors[Index].Row,this.Tick));
            foreach(var Key in Placed.Gathered.Keys.Where(Key=>Key.Row==Placed.Anchors[Index].Row).ToArray()){ Placed.Gathered.Remove(Key); }
            Placed.Anchors.RemoveAt(Index);
        }
    }
    private int?TakeRow(){
        if(this.Resting.TryPeek(out var Rested)&&this.Tick-Rested.Tick>=RowRest){ return this.Resting.Dequeue().Row; }
        if(this.RowCount>=MaximumRows){ return null; }
        this.RowCount++;
        this.MostRows=Math.Max(this.MostRows,this.RowCount);
        var Words=this.RowCount*this.Program.RowWords;
        if(this.Rows.Length<Words){ Array.Resize(ref this.Rows,Math.Max(Words,this.Rows.Length*2)); }
        return this.RowCount-1;
    }

    /// <summary>この刻みの、置いた物の値。</summary>
    public EffectFrame FrameOf(EffectPlacement Placed,int Anchor){
        var Used=Placed.Anchors[Anchor];
        if(!(Placed.Pose.Place-Used.Place).TryToSingle(out var Origin)){ Origin=Vector3.Zero; }
        var Passed=this.Tick-Placed.FirstTick;
        var Rate=(ulong)this.TickRate;
        return new(){
            Step=1f/this.TickRate,Time=Passed/Rate+Passed%Rate/(float)Rate,Origin=Origin,
            Right=Placed.Pose.Right,Up=Placed.Pose.Up,Forward=Placed.Pose.Forward,Anchor=Used.Place
        };
    }
    private EffectWriter Open(uint[]Target,EffectTables Tables,EffectPlacement Placed,int Anchor,Vector3 Center,out EffectFrame Frame){
        var Used=Placed.Anchors[Anchor];
        Frame=this.FrameOf(Placed,Anchor);
        var Row=Target.AsSpan(Used.Row*this.Program.RowWords,this.Program.RowWords);
        Row[0]=1u;
        Row[1]=Placed.Seed;
        var Header=new EffectWriter(Row[2..]);
        Header.Write(Center-Frame.Origin);
        return new(Row[RowHeaderWords..],Tables);
    }
    /// <summary>この刻みの行を書く。<see cref="EffectPlacement.AnchorCount"/> の全部に書く。</summary>
    public EffectWriter Row(EffectPlacement Placed,int Anchor,out EffectFrame Frame)=>this.Open(this.Rows,this.Tables,Placed,Anchor,Vector3.Zero,out Frame);

    /// <summary>この刻みの、立体の格子の箱。<see cref="Row"/> で行を書いた後に呼ぶ。箱の置き場が空いていなければ、箱はできない。</summary>
    public void Box(EffectPlacement Placed,Vector3 Size,int Resolution){
        if(EffectBox.Of(Vector3.Zero,Size,Resolution,this.Program.Boxes!.Cells) is not { } Box){
            this.CloseBox(Placed);
            return;
        }
        var Moved=Vector3.Zero;
        var IsNew=Placed.Slot<0;
        if(IsNew){
            if(!this.FreeSlots.TryPop(out Placed.Slot)){
                Placed.Slot=-1;
                return;
            }
        }else if((Placed.Pose.Place-Placed.BoxPlace).TryToSingle(out Moved)){
            // 箱より遠くへ動いたら、残せる煙はない。
            var Away=Vector3.Abs(Moved)-Size;
            IsNew=Away.X>=0f||Away.Y>=0f||Away.Z>=0f||Box.Counts!=Placed.Box.Counts;
        }else{
            IsNew=true;
        }
        if(IsNew){
            Moved=Vector3.Zero;
            Placed.BoxVersion=++this.LastBoxVersion;
        }
        Placed.Box=Box;
        Placed.BoxPlace=Placed.Pose.Place;
        this.WriteBox(this.Rows,Placed,Moved);
        this.Boxes.Add(PlaceOf(Placed));
    }
    private void CloseBox(EffectPlacement Placed){
        if(Placed.Slot<0){ return; }
        this.FreeSlots.Push(Placed.Slot);
        Placed.Slot=-1;
    }
    private static EffectBoxPlace PlaceOf(EffectPlacement Placed)=>new(Placed.Anchors[0].Row,Placed.Slot,Placed.Box.CountR,Placed.Box.CountU,Placed.Box.CountF,Placed.BoxVersion);
    private void WriteBox(uint[]Target,EffectPlacement Placed,Vector3 Moved){
        for(var Anchor=0;Anchor<Placed.AnchorCount;Anchor++){
            var End=(Placed.Anchors[Anchor].Row+1)*this.Program.RowWords;
            (Placed.Box with{ Center=this.FrameOf(Placed,Anchor).Origin,Moved=Moved }).Write(Target.AsSpan(End-EffectBox.Words,EffectBox.Words),Placed.Slot);
        }
    }

    /// <summary>1 秒あたりの数で生む。端数は次の刻みへ回す。</summary>
    public void Emit(EffectPlacement Placed,int Kind,float PerSecond){
        var Owed=Placed.Owed[Kind]+MathF.Max(PerSecond,0f);
        if(!float.IsFinite(Owed)){ Owed=0f; }
        var Whole=MathF.Floor(Owed/this.TickRate);
        Placed.Owed[Kind]=MathF.Max(Owed-Whole*this.TickRate,0f);
        this.Add(Placed,Kind,(int)MathF.Min(Whole,this.Program.Capacity),0,false);
    }
    /// <summary>置いた刻みにだけ、まとめて生む。</summary>
    public void Burst(EffectPlacement Placed,int Kind,int Count){
        if(Placed.FirstTick==this.Tick){ this.Add(Placed,Kind,Count,0,true); }
    }
    /// <summary>出来事を、次に値を集めるまでためる。</summary>
    public void Hear<T>(int Kind,in T Event) where T:struct {
        if(this.Events[Kind] is not List<T>Kept){
            Kept=[];
            this.Events[Kind]=Kept;
        }
        Kept.Add(Event);
    }
    /// <summary>たまっている出来事。置いてある物の全部が、同じ出来事を受ける。</summary>
    public ReadOnlySpan<T>Heard<T>(int Kind) where T:struct {
        if(this.Events[Kind] is List<T>Kept){ return CollectionsMarshal.AsSpan(Kept); }
        return [];
    }
    /// <summary>出来事 1 件から生む。返した書き手に、出来事の値を書く。</summary>
    public EffectWriter React(EffectPlacement Placed,int Kind,int Count,int Words,out EffectFrame Frame){
        var At=this.EventWords.Count;
        CollectionsMarshal.SetCount(this.EventWords,At+Words);
        Frame=this.FrameOf(Placed,0);
        this.Add(Placed,Kind,Count,At,false);
        return new(CollectionsMarshal.AsSpan(this.EventWords)[At..],this.Tables);
    }
    private void Add(EffectPlacement Placed,int Kind,int Count,int EventAt,bool IsBurst){
        Count=Math.Clamp(Count,0,this.Program.Capacity);
        if(Count==0){ return; }
        this.Births.Add(new(Placed,Placed.Anchors[0].Row,Kind,Count,Placed.NextSerial,EventAt,IsBurst));
        Placed.NextSerial=unchecked(Placed.NextSerial+(uint)Count);
    }

    /// <summary>集めた値を 1 刻みにまとめる。</summary>
    public void CommitTick(){
        this.RemoveGone();
        if(this.Program.IsStill){
            // 粒は番号と時刻から作るので、刻みの計算はない。
            this.Tick++;
            foreach(var Placed in this.Placements.Values){ Placed.IsSeen=false; }
            return;
        }
        // 足りないときは、大切な物の粒から生まれる。
        var Ordered=this.Births.Where(static Item=>Item.Owner.IsSeen).OrderByDescending(static Item=>Item.Owner.Importance).ToArray();
        var RowWords=this.RowCount*this.Program.RowWords;
        var BirthsAt=RowWords;
        var EventsAt=BirthsAt+Ordered.Length*BirthWords;
        var TablesAt=EventsAt+this.EventWords.Count;
        var Given=new uint[Math.Max(TablesAt+this.Tables.Count,4)];
        this.Rows.AsSpan(0,RowWords).CopyTo(Given);
        this.EventWords.CopyTo(Given,EventsAt);
        this.Tables.CopyTo(Given,TablesAt);
        var Born=0;
        for(var Index=0;Index<Ordered.Length;Index++){
            var Item=Ordered[Index];
            var Record=Given.AsSpan(BirthsAt+Index*BirthWords,BirthWords);
            Record[0]=(uint)Born;
            Record[1]=(uint)Item.Row;
            Record[2]=Item.Serial;
            Record[3]=(uint)Item.Kind|(uint)(EventsAt+Item.EventAt)<<4;
            Born=Math.Min(Born+Item.Count,this.Program.Capacity);
        }
        var Made=new EffectTick{ Number=this.Tick,Step=1f/this.TickRate,Rows=this.RowCount,BirthsAt=BirthsAt,Births=Ordered.Length,Born=Born,TablesAt=TablesAt,Given=Given,Boxes=[..this.Boxes],
            Bursts=[..Ordered.Where(static Item=>Item.IsBurst).Select(static Item=>new EffectBurst(Item.Row,Item.Owner.Seed,Item.Serial,Item.Kind,Item.Count))] };
        this.Tick++;
        this.Births.Clear();
        this.EventWords.Clear();
        this.Boxes.Clear();
        this.Tables.Clear();
        this.ForgetEvents();
        this.Rows.AsSpan(0,RowWords).Clear();
        foreach(var Placed in this.Placements.Values){ Placed.IsSeen=false; }
        if(this.History is not null){
            this.Ticks.Add(this.History.Add(Made,this.Remember()));
            return;
        }
        this.Ticks.Add(Made);
        this.SkippedTicks+=EffectBatch.Fit(this.Program,this.Ticks);
    }
    private void RemoveGone(){
        this.Gone.Clear();
        foreach(var (Entity,Placed) in this.Placements){
            if(!Placed.IsSeen){ this.Gone.Add(Entity); }
        }
        foreach(var Entity in this.Gone){
            this.Placements.Remove(Entity,out var Placed);
            this.CloseBox(Placed!);
            foreach(var Anchor in Placed!.Anchors){ this.Resting.Enqueue((Anchor.Row,this.Tick)); }
        }
    }

    /// <summary>描く行は描画の側へ渡すので、フレームごとに新しく作る。</summary>
    private void BeginShow(){
        var Words=this.MostRows*this.Program.RowWords;
        this.IsShowing=true;
        this.Shown=new uint[Math.Max(Words,4)];
        this.Centers=new Vector3[this.MostRows];
    }
    /// <summary>まだ刻みを進めていない物は null。</summary>
    public EffectPlacement?Find(Entity Entity){
        this.Placements.TryGetValue(Entity,out var Placed);
        return Placed;
    }
    /// <summary>描くときの行を書く。止まっている間に値を変えても、すぐ絵に出る。</summary>
    /// <param name="Center">描画空間での、置いた物の場所。</param>
    public EffectWriter Show(EffectPlacement Placed,int Anchor,Vector3 Center,out EffectFrame Frame){
        if(!this.IsShowing){ this.BeginShow(); }
        this.Centers[Placed.Anchors[Anchor].Row]=Center;
        return this.Open(this.Shown,this.ShownTables,Placed,Anchor,Center,out Frame);
    }
    /// <summary>描くときの箱。<see cref="Show"/> の後に呼ぶ。大きさは、最後の刻みの物を使う。</summary>
    public void ShowBox(EffectPlacement Placed){
        if(Placed.Slot>=0&&this.IsShowing){ this.WriteBox(this.Shown,Placed,Vector3.Zero); }
    }
    /// <summary>煙か水を描く。<see cref="ShowBox"/> の後に呼ぶ。</summary>
    /// <param name="Drawing">描く段の番号。</param>
    /// <param name="Color">煙や水の反射率。</param>
    /// <param name="Strength">煙では、いちばん熱い所の明るさ（nit）。水では、1 m あたりの濁り。</param>
    public void Fog(EffectPlacement Placed,int Drawing,Vector3 Color,float Strength){
        if(Placed.Slot<0||!this.IsShowing){ return; }
        this.Fogs.Add(new(PlaceOf(Placed),Drawing,this.Centers[Placed.Anchors[0].Row],Placed.Box.Size,Vector3.Max(Color,Vector3.Zero),MathF.Max(Strength,0f)));
    }
    /// <summary>状態を持たない粒を出す。<see cref="Show"/> の後に呼ぶ。</summary>
    /// <param name="Life">粒 1 つの寿命（秒）。</param>
    public void Loop(EffectPlacement Placed,int Count,float Life){
        Count=Math.Clamp(Count,0,this.Program.Capacity);
        if(Count==0||!this.IsShowing){ return; }
        var Ticks=1;
        if(float.IsFinite(Life)){ Ticks=(int)Math.Clamp(MathF.Round(Life*this.TickRate),1f,LongestLoop); }
        var Row=this.Shown.AsSpan(Placed.Anchors[0].Row*this.Program.RowWords,RowHeaderWords);
        Row[TicksWord]=unchecked((uint)(this.Tick-Placed.FirstTick));
        Row[StepWord]=BitConverter.SingleToUInt32Bits(1f/this.TickRate);
        this.Loops.Add((Placed,Count,Ticks));
    }
    /// <summary>置いた物ごとの記録を、行と曲線の表の後ろに足す。足りないときは、大切な物の粒を先に出す。</summary>
    private (int At,int Count,int Total)WriteLoops(){
        var At=this.Shown.Length;
        var Total=0;
        var Records=0;
        Array.Resize(ref this.Shown,At+this.Loops.Count*BirthWords);
        foreach(var (Owner,Asked,Life) in this.Loops.OrderByDescending(static Item=>Item.Owner.Importance).ThenBy(static Item=>Item.Owner.Anchors[0].Row)){
            var Count=Math.Min(Asked,this.Program.Capacity-Total);
            if(Count==0){ break; }
            var Record=this.Shown.AsSpan(At+Records*BirthWords,BirthWords);
            Record[0]=(uint)Total;
            Record[1]=(uint)Owner.Anchors[0].Row;
            Record[2]=(uint)Count;
            Record[3]=(uint)Life;
            Total+=Count;
            Records++;
        }
        this.Loops.Clear();
        return (At,Records,Total);
    }
    /// <summary>描画の側へ渡す仕事。渡す物がなければ null。</summary>
    public EffectWork?Submit(float Alpha){
        // 全部なくなった後も、1 度だけ渡して、残った粒を消す。
        // 時刻を外から決める効果は、見えない間も、写しを残すために渡し続ける。
        if(this.Placements.Count==0&&!this.WasSubmitted&&this.History is null){
            this.Ticks.Clear();
            return null;
        }
        this.WasSubmitted=this.Placements.Count>0;
        if(!this.IsShowing){ this.BeginShow(); }
        this.IsShowing=false;
        if(this.ShownTables.Count>0){
            // 表は、いつも行のすぐ後ろに置く。
            var TablesAt=this.MostRows*this.Program.RowWords;
            Array.Resize(ref this.Shown,TablesAt+this.ShownTables.Count);
            this.ShownTables.CopyTo(this.Shown,TablesAt);
            this.ShownTables.Clear();
        }
        var (BirthsAt,Births,Born)=(0,0,0);
        if(this.Program.IsStill){ (BirthsAt,Births,Born)=this.WriteLoops(); }
        object?Owner=null;
        var Given=this.Ticks.Count;
        if(this.History is not null){
            Owner=this;
            Given=Math.Min(Given,MaximumReplay);
            if(!this.IsFlowing||Given<this.Ticks.Count){ Alpha=1f; }
        }
        EffectWork Work=new(){ Program=this.Program,Owner=Owner,Ticks=[..this.Ticks.Take(Given)],Rows=this.Shown,RowCount=this.MostRows,Alpha=Alpha,Centers=this.Centers,BirthsAt=BirthsAt,Births=Births,Born=Born,Shapes=this.Shapes,Fogs=[..this.Fogs] };
        this.Ticks.RemoveRange(0,Given);
        this.Fogs.Clear();
        return Work;
    }
}
