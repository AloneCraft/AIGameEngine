using System.Numerics;

namespace CSharpGameEngine.Effects;

/// <summary>環境ごとの実行役が持つ操作。計算 1 つごとに、前の書き込みが終わるのを待つ。</summary>
public interface IEffectCommands {
    /// <summary>この後の計算が <c>Given</c> として読む語。</summary>
    void UseGiven(ReadOnlySpan<uint>Words);
    /// <summary>この後の計算が <c>Drawn</c> として書く置き場の番号。</summary>
    void UseDrawn(int Drawing);
    void Run(EffectKernel Kernel,in EffectPlan Plan,uint Groups);
    /// <summary>組の数を、<c>Args</c> の語から読む。</summary>
    void RunIndirect(EffectKernel Kernel,in EffectPlan Plan,uint ArgsWord);
    /// <summary><c>Data</c> の置き場を、番号の付いた写しに取っておく。</summary>
    void Keep(int Slot)=>throw new NotSupportedException();
    /// <summary><see cref="Keep"/> で取った写しを、<c>Data</c> の置き場へ戻す。</summary>
    void Return(int Slot)=>throw new NotSupportedException();
}

/// <summary>置き場ごとの語の数。置いた物の数が増えたときに作り直すのは、<c>Cells</c>、<c>Drawn</c>、<c>Args</c> だけでよい。</summary>
public readonly struct EffectSizes(EffectProgram Program,int Rows) {
    private const uint Block=EffectKernels.Block;
    /// <summary>数の見出し。生きている数が 2 つ、この刻みの数、生まれなかった数。</summary>
    private const uint StateWords=8u;
    /// <summary>描く物 1 つの語の数。</summary>
    public const uint SpriteWords=EffectKernels.SpriteWords;
    /// <summary>まとめて描くときの、間接の引数の場所。</summary>
    public const uint AllArgs=EffectKernels.AllArgs;
    /// <summary>板 1 枚を 1 回と数えて、まとめて描くときの、間接の引数の場所。</summary>
    public const uint QuadArgs=EffectKernels.QuadArgs;
    /// <summary>形を置いて描くときの、間接の引数の場所。</summary>
    /// <param name="Drawing">描く段の番号。</param>
    public static uint MeshArgs(EffectProgram Program,int Drawing)=>EffectKernels.MeshArgs+4u*(uint)Program.Drawings.Take(Drawing).Count(static Item=>Item.Look==EffectLook.Mesh);
    /// <summary>1 つの効果が、形を置いて描ける段の数。</summary>
    public const int MaximumMeshes=(int)EffectKernels.MaximumMeshes;
    /// <summary>置いた物 1 つだけを描くときの、間接の引数の場所。</summary>
    public static uint RowArgs(int Row)=>EffectKernels.RowArgs+(uint)Row*EffectKernels.RowArgWords;
    private static uint BlocksOf(uint Count)=>(Count+Block-1u)/Block;
    public uint Capacity=>(uint)Program.Capacity;
    public uint ListsAt=>2u*(uint)Program.Stride*this.Capacity;
    public uint StateAt=>this.ListsAt+2u*this.Capacity;
    public uint SumsAt=>this.StateAt+StateWords;
    public bool IsSorted=>Array.Exists(Program.Drawings,static Drawing=>Drawing.SortKey is not null);
    public uint KeysAt {
        get {
            var Counts=BlocksOf(this.Capacity);
            if(this.IsSorted){ Counts*=16u; }
            return this.SumsAt+Counts+BlocksOf(Counts);
        }
    }
    /// <summary>立体の格子の置き場の先頭。粒の置き場の後ろに続く。</summary>
    public uint BoxesAt {
        get {
            if(this.IsSorted){ return this.KeysAt+4u*this.Capacity; }
            return this.KeysAt;
        }
    }
    /// <summary>箱 1 つの、刻みをまたいで残す語の数と、刻みごとに 0 に戻す語の数。</summary>
    public uint BoxWords=>PerBox(Program.Boxes?.Words??0);
    public uint BoxSums=>PerBox(Program.Boxes?.Sums??0);
    private uint PerBox(int Words)=>(uint)(Program.Boxes?.Cells??0)*(uint)Words;
    private uint BoxCount=>(uint)(Program.Boxes?.Boxes??0);
    public uint DataWords=>this.BoxesAt+this.BoxWords*this.BoxCount;
    /// <summary>粒と粒の格子の先頭。立体の格子の合計が、先に並ぶ。</summary>
    public uint CellsAt=>this.BoxSums*this.BoxCount;
    /// <summary>使わない置き場も、空にはできない。</summary>
    public uint CellWords=>Math.Max(this.CellsAt+(uint)Program.CellWords*(uint)Rows,4u);
    /// <summary>描く煙の目 1 つの語の数。</summary>
    public const uint FogWords=2u;
    /// <summary>描く段 1 つの置き場の語の数。</summary>
    public uint DrawnWordsOf(int Drawing){
        if(Program.Drawings[Drawing].IsVolume){ return this.PerBox((int)FogWords)*this.BoxCount; }
        return (this.Capacity+(uint)Rows)*EffectKernels.SpriteWords;
    }
    /// <summary>いちばん大きい <see cref="DrawnWordsOf"/>。</summary>
    public uint DrawnWords {
        get {
            var Most=(this.Capacity+(uint)Rows)*EffectKernels.SpriteWords;
            for(var Drawing=0;Drawing<Program.Drawings.Length;Drawing++){ Most=Math.Max(Most,this.DrawnWordsOf(Drawing)); }
            return Most;
        }
    }
    public uint ArgWords=>EffectKernels.RowArgs+(uint)Rows*EffectKernels.RowArgWords;
}

/// <summary>
/// 効果 1 種類の、計算の順番。環境によらない。GPU の置き場を持つ物 1 つにつき 1 つ作り、置き場を捨てたら一緒に捨てる。
/// </summary>
/// <param name="IsMerged">奥を隠す粒を、置いた物で分けずに、全部まとめて奥から並べるか。ほかに透ける物を描かない環境で使う。</param>
public sealed class EffectSchedule(EffectProgram Program,bool IsMerged=false) {
    private const uint Block=EffectKernels.Block;
    private readonly EffectSizes Sizes=new(Program,0);
    /// <summary>最後に書いた置き場。</summary>
    private uint Bank;
    private uint LastTick;
    /// <summary>描く側が止まっていて、これより多くの刻みを見ていなければ、残った粒を捨てる。その間に、消えた物の行が別の物に使い回されたかもしれない。</summary>
    public const uint LongestGap=16u;
    private float LastStep;
    /// <summary>箱の置き場ごとの、値が入っている箱の番号。</summary>
    private readonly uint[]Versions=new uint[Program.Boxes?.Boxes??0];
    /// <summary>1 刻みに奇数回入れ替わる値が、次に読む側。</summary>
    private uint Side;
    /// <summary>1 刻みでも進めたか。進めるまでは、描く物がない。</summary>
    public bool HasStarted { get; private set; }=Program.IsStill;

    /// <summary>最後の刻みの、置き場の場所。診断と検査に使う。</summary>
    internal EffectPlan Latest=>this.PlanOf(this.Bank^1u,this.Bank,0);

    private static uint GroupsOf(uint Threads)=>(Threads+Block-1u)/Block;
    private EffectPlan PlanOf(uint From,uint To,int Rows){
        var Bank=(uint)Program.Stride*this.Sizes.Capacity;
        return new(){
            Capacity=this.Sizes.Capacity,FromAt=From*Bank,ToAt=To*Bank,
            FromListAt=this.Sizes.ListsAt+From*this.Sizes.Capacity,ToListAt=this.Sizes.ListsAt+To*this.Sizes.Capacity,
            FromAliveAt=this.Sizes.StateAt+From,ToAliveAt=this.Sizes.StateAt+To,TotalAt=this.Sizes.StateAt+2u,DroppedAt=this.Sizes.StateAt+3u,
            SumsAt=this.Sizes.SumsAt,AgeWord=(uint)Program.AgeWord,LifeWord=(uint)Program.LifeWord,OwnerWord=(uint)Program.OwnerWord,
            RowWords=(uint)Program.RowWords,Rows=(uint)Rows,Tick=this.LastTick,Step=this.LastStep,BoxesAt=this.Sizes.BoxesAt,Side=this.Side,
        };
    }

    /// <summary>写しを取ったときの、置き場の外に持つ値。</summary>
    private sealed record Past(uint Bank,uint LastTick,float LastStep,uint Side,uint[]Versions);
    private readonly Dictionary<int,Past>Kept=[];
    private void Return(IEffectCommands Commands,int Slot){
        if(!this.Kept.TryGetValue(Slot,out var Past)){
            // 置き場の始め。中身は、次の刻みが空にする。
            (this.Bank,this.LastTick,this.Side,this.HasStarted)=(0u,0u,0u,false);
            return;
        }
        Commands.Return(Slot);
        (this.Bank,this.LastTick,this.LastStep,this.Side,this.HasStarted)=(Past.Bank,Past.LastTick,Past.LastStep,Past.Side,true);
        Past.Versions.CopyTo(this.Versions,0);
    }

    /// <summary>1 刻み進める。</summary>
    public void Advance(IEffectCommands Commands,EffectTick Tick){
        if(Tick.ReturnTo is { } Slot){ this.Return(Commands,Slot); }
        this.Step(Commands,Tick);
        if(Tick.KeepAs==EffectTick.NoSlot){ return; }
        Commands.Keep(Tick.KeepAs);
        this.Kept[Tick.KeepAs]=new(this.Bank,this.LastTick,this.LastStep,this.Side,[..this.Versions]);
    }
    private void Step(IEffectCommands Commands,EffectTick Tick){
        var Shared=Program.Shared;
        var Passed=unchecked((uint)Tick.Number-this.LastTick);
        this.LastTick=unchecked((uint)Tick.Number);
        this.LastStep=Tick.Step;
        var Plan=this.PlanOf(this.Bank,this.Bank^1u,Tick.Rows);
        this.Bank^=1u;
        Plan.Born=(uint)Tick.Born;
        Plan.Births=(uint)Tick.Births;
        Plan.BirthsAt=(uint)Tick.BirthsAt;
        Plan.TablesAt=(uint)Tick.TablesAt;
        // 世界を作り直すと番号は 1 に戻るので、進んだ数は大きな数になる。
        if(!this.HasStarted||Passed is 0u or >LongestGap){ Plan.Fresh=1u; }
        this.HasStarted=true;
        Commands.UseGiven(Tick.Given);
        Commands.Run(Shared.Begin,Plan,1u);
        var Cells=(uint)Program.CellWords*(uint)Tick.Rows;
        if(Cells>0u){
            var Clear=Plan;
            Clear.Count=Cells;
            Clear.KeysAt=this.Sizes.CellsAt;
            Commands.Run(Shared.ClearCells,Clear,ClearGroups(Cells));
        }
        if(Plan.Fresh!=0u){ this.Versions.AsSpan().Clear(); }
        foreach(var Box in Tick.Boxes){ this.OpenBox(Commands,in Plan,in Box); }
        for(var Index=0;Index<Program.Updates.Length;Index++){
            var Turns=0;
            if(Index<Program.Turns.Length){ Turns=Program.Turns[Index]; }
            if(Turns==0){
                Commands.RunIndirect(Program.Updates[Index],Plan,EffectKernels.UpdateArgs);
                continue;
            }
            foreach(var Box in Tick.Boxes){ RunBox(Commands,Program.Updates[Index],Plan,in Box,Turns); }
        }
        this.Side^=1u;
        var Blocks=GroupsOf(this.Sizes.Capacity);
        Commands.Run(Shared.CountAlive,Plan,GroupsOf(Blocks));
        this.SumUp(Commands,Plan,Blocks);
        Commands.Run(Shared.ListAlive,Plan,GroupsOf(Blocks));
    }
    private static uint ClearGroups(uint Words)=>GroupsOf((Words+EffectKernels.ClearBlock-1u)/EffectKernels.ClearBlock);
    /// <summary>箱の合計を 0 に戻し、初めて使う箱の値を消す。</summary>
    private void OpenBox(IEffectCommands Commands,in EffectPlan Plan,in EffectBoxPlace Box){
        var Clear=Plan;
        if(this.Sizes.BoxSums>0u){
            Clear.Count=this.Sizes.BoxSums;
            Clear.KeysAt=(uint)Box.Slot*this.Sizes.BoxSums;
            Commands.Run(Program.Shared.ClearCells,Clear,ClearGroups(Clear.Count));
        }
        if(this.Versions[Box.Slot]==Box.Version||this.Sizes.BoxWords==0u){ return; }
        this.Versions[Box.Slot]=Box.Version;
        Clear.Count=this.Sizes.BoxWords;
        Clear.KeysAt=this.Sizes.BoxesAt+(uint)Box.Slot*this.Sizes.BoxWords;
        Commands.Run(Program.Shared.ClearBox,Clear,ClearGroups(Clear.Count));
    }
    private static void RunBox(IEffectCommands Commands,EffectKernel Kernel,EffectPlan Plan,in EffectBoxPlace Box,int Turns){
        Plan.BoxRow=(uint)Box.Row;
        Plan.Count=(uint)Box.Count;
        for(var Turn=0;Turn<Turns;Turn++){
            Plan.Turn=(uint)Turn;
            Commands.Run(Kernel,Plan,GroupsOf(Plan.Count));
        }
    }
    /// <summary>箱の値が、もう計算してあるか。置いてから 1 刻みも進んでいない箱は、描く物がない。</summary>
    public bool Holds(in EffectBoxPlace Box)=>this.HasStarted&&this.Versions[Box.Slot]==Box.Version;

    /// <summary>数の列を、自分より前の合計に置き換える。</summary>
    private void SumUp(IEffectCommands Commands,in EffectPlan Plan,uint Length){
        var Groups=GroupsOf(GroupsOf(Length));
        Commands.Run(Program.Shared.GroupSums,Plan,Groups);
        Commands.Run(Program.Shared.SpreadSums,Plan,Groups);
    }

    /// <summary>描く物を書く。刻みが進まなかったフレームでも呼ぶ。</summary>
    public void Draw(IEffectCommands Commands,ReadOnlySpan<uint>Rows,int RowCount,float Alpha,Vector3 Camera)=>
        this.Draw(Commands,Rows,this.PlanOf(RowCount,Alpha),Camera,[],[]);
    /// <summary>1 フレーム分の仕事の、描く物を書く。状態を持たない粒は、これで描く。</summary>
    public void Draw(IEffectCommands Commands,EffectWork Work,Vector3 Camera)=>this.Draw(Commands,Work.Rows,this.PlanOf(Work),Camera,Work.Shapes,Work.Fogs);
    private EffectPlan PlanOf(int RowCount,float Alpha){
        var Plan=this.PlanOf(this.Bank^1u,this.Bank,RowCount);
        Plan.Alpha=Alpha;
        Plan.TablesAt=Plan.Rows*Plan.RowWords;
        return Plan;
    }
    /// <summary>描く計算に渡す見出し。計算機能のない環境では、これだけで、状態を持たない粒を描ける。</summary>
    public EffectPlan PlanOf(EffectWork Work){
        var Plan=this.PlanOf(Work.RowCount,Work.Alpha);
        if(Program.IsStill){
            Plan.Still=1u;
            Plan.Born=(uint)Work.Born;
            Plan.Births=(uint)Work.Births;
            Plan.BirthsAt=(uint)Work.BirthsAt;
        }
        return Plan;
    }
    private void Draw(IEffectCommands Commands,ReadOnlySpan<uint>Rows,EffectPlan Plan,Vector3 Camera,EffectShape?[]Shapes,EffectFogPlace[]Fogs){
        if(!this.HasStarted){ return; }
        var Shared=Program.Shared;
        if(IsMerged){ Plan.Merged=1u; }
        (Plan.CameraX,Plan.CameraY,Plan.CameraZ)=(Camera.X,Camera.Y,Camera.Z);
        Commands.UseGiven(Rows);
        Commands.Run(Shared.Measure,Plan,1u);
        for(var Index=0;Index<Program.Drawings.Length;Index++){
            var Drawing=Program.Drawings[Index];
            Commands.UseDrawn(Index);
            if(Drawing.IsVolume){
                foreach(var Fog in Fogs){
                    if(Fog.Drawing==Index&&this.Holds(Fog.Box)){ RunBox(Commands,Drawing.Draw,Plan,Fog.Box,1); }
                }
                continue;
            }
            if(Index<Shapes.Length&&Shapes[Index] is { } Shape){
                var Measured=Plan;
                Measured.Count=(EffectSizes.MeshArgs(Program,Index)-EffectKernels.MeshArgs)/4u;
                Measured.Shift=(uint)Shape.Corners;
                Commands.Run(Shared.MeasureMesh,Measured,1u);
            }
            var IsRibbon=Drawing.Look==EffectLook.Ribbon;
            if(Drawing.SortKey is { } SortKey){
                Plan.KeysAt=this.Sizes.KeysAt;
                Commands.RunIndirect(SortKey,Plan,EffectKernels.DrawArgs);
                this.Sort(Commands,ref Plan,IsRibbon||!IsMerged);
                if(!IsRibbon&&!IsMerged){ Commands.Run(Shared.FindRows,Plan,GroupsOf(Plan.Rows)); }
            }
            Commands.RunIndirect(Drawing.Draw,Plan,EffectKernels.DrawArgs);
            if(IsRibbon){ Commands.RunIndirect(Shared.JoinRibbons,Plan,EffectKernels.DrawArgs); }
        }
    }
    /// <summary>距離か線の番号の 16 ビットと、置いた物の番号に要るビットだけを、4 ビットずつ下から並べる。終わると、並んだ列が <c>KeysAt</c> になる。</summary>
    private void Sort(IEffectCommands Commands,ref EffectPlan Plan,bool ByOwner){
        var Shared=Program.Shared;
        Plan.SortedAt=Plan.KeysAt+2u*this.Sizes.Capacity;
        var Bits=16;
        if(ByOwner){ Bits+=32-BitOperations.LeadingZeroCount(Math.Max(Plan.Rows,1u)-1u); }
        var Blocks=GroupsOf(this.Sizes.Capacity);
        // 0 でない数は、足す列が並べ替えの数であることを伝える。
        Plan.Count=1u;
        for(var Shift=0;Shift<Bits;Shift+=4){
            Plan.Shift=(uint)Shift;
            Commands.Run(Shared.CountDigits,Plan,GroupsOf(Blocks));
            this.SumUp(Commands,Plan,Blocks*16u);
            Commands.Run(Shared.MoveDigits,Plan,GroupsOf(Blocks));
            (Plan.KeysAt,Plan.SortedAt)=(Plan.SortedAt,Plan.KeysAt);
        }
        Plan.Count=0u;
    }
}
