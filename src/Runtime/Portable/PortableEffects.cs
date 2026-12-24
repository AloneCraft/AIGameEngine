using System.Numerics;

namespace CSharpGameEngine.Effects;

/// <summary>粒を描くときの、画面と光。向きと位置は、どれもカメラから見た値。</summary>
/// <param name="View">カメラを原点にした世界の向きから、カメラの向きへ直す行列。</param>
/// <param name="Lens">横と縦の倍率、近い面、遠い面。</param>
/// <param name="Exposure">光の粒に掛ける明るさ。<paramref name="Sun"/> と <paramref name="Ambient"/> には、もう掛かっている。</param>
internal readonly record struct EffectView(Matrix4x4 View,Vector4 Lens,bool IsParallel,Vector3 TowardLight,Vector3 Sun,Vector3 Ambient,float Exposure);

/// <summary>
/// ブラウザーと Android で共通の、効果の進め方。計算の順番は <see cref="EffectSchedule"/> が決め、命令の出し方は派生クラスが決める。
/// ほかに透ける物を描かない環境なので、奥を隠す粒は、置いた物で分けずに全部まとめて奥から並べる。
/// </summary>
internal abstract class PortableEffects:IEffectCommands {
    /// <summary>効果 1 種類の、GPU の置き場。</summary>
    internal sealed class Storage(object Key,EffectProgram Program,int Id) {
        /// <summary><see cref="EffectWork.Key"/>。</summary>
        internal object Key { get; }=Key;
        internal EffectProgram Program { get; }=Program;
        internal int Id { get; }=Id;
        internal EffectSchedule Schedule { get; }=new(Program,IsMerged:true);
        /// <summary>置いた物をいくつまで入れられるか。0 なら、まだ置き場がない。</summary>
        internal int Rows;
        internal bool IsUsed;
    }
    /// <summary>描く物 1 つ。</summary>
    /// <param name="ArgsWord">描く数がある、引数の置き場の語の番号。</param>
    /// <param name="Shape">粒ごとに置く形。ほかの描き方では null。</param>
    /// <param name="Fog">煙の箱。ほかの描き方では null。</param>
    internal readonly record struct Shown(Storage Storage,int Drawing,EffectLook Look,float Distance,uint ArgsWord,EffectShape?Shape,EffectFogPlace?Fog=null);

    private readonly Dictionary<object,Storage>Storages=[];
    private readonly List<Shown>Drawings=[];
    private int NextId=1;
    /// <summary>命令を出している間の、効果。</summary>
    protected Storage Current { get; private set; }=null!;

    /// <summary>この環境で動かせる効果か。</summary>
    protected virtual bool CanRun(EffectProgram Program)=>true;
    /// <summary><see cref="Current"/> の置き場をつなぐ。</summary>
    /// <param name="IsNew">粒の置き場も作るか。</param>
    /// <param name="IsGrown">置いた物の数で大きさが変わる置き場を、作り直すか。前の中身は要らない。</param>
    protected abstract void Open(in EffectSizes Sizes,bool IsNew,bool IsGrown);
    protected abstract void Close(Storage Storage);
    public abstract void UseGiven(ReadOnlySpan<uint>Words);
    public abstract void UseDrawn(int Drawing);
    public abstract void Run(EffectKernel Kernel,in EffectPlan Plan,uint Groups);
    public abstract void RunIndirect(EffectKernel Kernel,in EffectPlan Plan,uint ArgsWord);
    public abstract void Keep(int Slot);
    public abstract void Return(int Slot);
    /// <summary>描く物を書く。</summary>
    protected virtual void Prepare(EffectWork Work)=>this.Current.Schedule.Draw(this,Work,Vector3.Zero);

    /// <summary>刻みを進め、描く物を書く。戻り値は、奥から順の、描く物の一覧。次に呼ぶまで使える。</summary>
    /// <param name="Batch">効果が 1 つもなければ null。</param>
    internal IReadOnlyList<Shown>Record(EffectBatch?Batch){
        foreach(var Storage in this.Storages.Values){ Storage.IsUsed=false; }
        this.Drawings.Clear();
        if(Batch is not null){
            var Advances=Batch.Take();
            foreach(var Work in Batch.Works){
                if(this.CanRun(Work.Program)){ this.Record(Work,Advances); }
            }
        }
        foreach(var Storage in this.Storages.Values.Where(static Item=>!Item.IsUsed).ToArray()){
            this.Storages.Remove(Storage.Key);
            this.Close(Storage);
        }
        this.Drawings.Sort(static (Left,Right)=>Right.Distance.CompareTo(Left.Distance));
        return this.Drawings;
    }
    private void Record(EffectWork Work,bool Advances){
        var Program=Work.Program;
        if(!this.Storages.TryGetValue(Work.Key,out var Storage)){
            Storage=new(Work.Key,Program,this.NextId++);
            this.Storages.Add(Work.Key,Storage);
        }
        this.Current=Storage;
        Storage.IsUsed=true;
        var Rows=Math.Max(Work.RowCount,1);
        if(Advances){
            foreach(var Tick in Work.Ticks){ Rows=Math.Max(Rows,Tick.Rows); }
        }
        var IsNew=Storage.Rows==0;
        var IsGrown=Rows>Storage.Rows;
        if(IsGrown){ Storage.Rows=(int)BitOperations.RoundUpToPowerOf2((uint)Math.Max(Rows,4)); }
        this.Open(new EffectSizes(Program,Storage.Rows),IsNew,IsGrown);
        if(Advances){
            foreach(var Tick in Work.Ticks){ Storage.Schedule.Advance(this,Tick); }
        }
        if(!Storage.Schedule.HasStarted){ return; }
        var Middle=Vector3.Zero;
        var Count=0;
        for(var Row=0;Row<Work.RowCount;Row++){
            if(Work.Rows[Row*Program.RowWords]==0u){ continue; }
            Middle+=Work.Centers[Row];
            Count++;
        }
        if(Count==0){ return; }
        this.Prepare(Work);
        for(var Index=0;Index<Program.Drawings.Length;Index++){
            var Look=Program.Drawings[Index].Look;
            var ArgsWord=EffectSizes.QuadArgs;
            EffectShape?Shape=null;
            if(Program.Drawings[Index].IsVolume){
                foreach(var Fog in Work.Fogs){
                    if(Fog.Drawing==Index&&Storage.Schedule.Holds(Fog.Box)){ this.Drawings.Add(new(Storage,Index,Look,Fog.Center.Length(),0u,null,Fog)); }
                }
                continue;
            }
            if(Look==EffectLook.Mesh){
                if(Index>=Work.Shapes.Length||Work.Shapes[Index] is not { } Found){ continue; }
                Shape=Found;
                ArgsWord=EffectSizes.MeshArgs(Program,Index);
            }
            this.Drawings.Add(new(Storage,Index,Look,Middle.Length()/Count,ArgsWord,Shape));
        }
    }
    /// <summary>GPU の置き場がなくなったときに、記録だけを捨てる。</summary>
    protected void Forget()=>this.Storages.Clear();
}
