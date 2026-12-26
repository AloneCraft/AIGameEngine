using System;

namespace CSharpGameEngine.Effects;

/// <summary>
/// どの効果でも同じ計算。変換器がこのソースを 3 つの言語に翻訳する。
/// 1 本のスレッドが 64 個ずつ順に受け持つので、組の中で共有するメモリや、GPU ごとの命令を使わない。
/// 数えて前から足す形にしたので、詰めた後の順番は、いつも元の順番と同じになる。
/// </summary>
internal static class EffectKernels {
    /// <summary>1 本のスレッドが受け持つ数。</summary>
    public const uint Block=64u;
    /// <summary>1 回に数える鍵の幅は 4 ビット。</summary>
    private const uint Digits=16u;
    /// <summary>1 本のスレッドが 0 にする語の数。</summary>
    public const uint ClearBlock=16u;
    /// <summary><c>Args</c> の並び。動かす粒の数、描く粒の数、まとめて描く頂点、板 1 枚を 1 回と数えて描く引数、形ごとの引数、置いた物ごとの頂点。</summary>
    public const uint UpdateArgs=0u;
    public const uint DrawArgs=4u;
    public const uint AllArgs=8u;
    public const uint QuadArgs=12u;
    public const uint MeshArgs=16u;
    /// <summary>1 つの効果が描ける形の種類。</summary>
    public const uint MaximumMeshes=4u;
    public const uint RowArgs=MeshArgs+MaximumMeshes*4u;
    public const uint RowArgWords=4u;
    /// <summary>描く物 1 つの語の数。置き場の後ろに、置いた物ごとの始まりの番号が同じ大きさの行で続く。</summary>
    public const uint SpriteWords=12u;
    /// <summary>行の中で、始まりの番号を書く語（大きさの場所）。</summary>
    public const uint RowStartWord=3u;
    /// <summary>帯の点の、帯の向きと、次の点につなぐかの印。</summary>
    private const uint AlongWord=8u;
    private const uint JoinWord=11u;

    private static uint BlocksOf(uint Count)=>(Count+Block-1u)/Block;

    /// <summary>この刻みで計算する数を決める。</summary>
    public static void Begin(uint Index,in EffectPlan Plan,EffectWords Data,EffectWords Args){
        if(Index>=1u){ return; }
        if(Plan.Fresh!=0u){
            Data[Plan.FromAliveAt]=0u;
            Data[Plan.DroppedAt]=0u;
        }
        var Room=Plan.Capacity-Data[Plan.FromAliveAt];
        var Born=Math.Min(Plan.Born,Room);
        Data[Plan.DroppedAt]=Data[Plan.DroppedAt]+(Plan.Born-Born);
        var Total=Data[Plan.FromAliveAt]+Born;
        Data[Plan.TotalAt]=Total;
        Args[UpdateArgs]=BlocksOf(Total);
        Args[UpdateArgs+1u]=1u;
        Args[UpdateArgs+2u]=1u;
    }

    /// <summary><c>KeysAt</c> から <c>Count</c> 語を 0 にする。</summary>
    public static void ClearCells(uint Index,in EffectPlan Plan,EffectWords Cells){
        if(Index*ClearBlock>=Plan.Count){ return; }
        for(var Offset=0u;Offset<ClearBlock;Offset++){
            if(Index*ClearBlock+Offset<Plan.Count){ Cells[Plan.KeysAt+Index*ClearBlock+Offset]=0u; }
        }
    }
    /// <summary>新しい箱の、前に使った物の値を消す。</summary>
    public static void ClearBox(uint Index,in EffectPlan Plan,EffectWords Data){
        if(Index*ClearBlock>=Plan.Count){ return; }
        for(var Offset=0u;Offset<ClearBlock;Offset++){
            if(Index*ClearBlock+Offset<Plan.Count){ Data[Plan.KeysAt+Index*ClearBlock+Offset]=0u; }
        }
    }

    private static bool IsAlive(in EffectPlan Plan,uint Row,EffectWords Data){
        var Age=BitConverter.UInt32BitsToSingle(Data[Plan.ToAt+Plan.AgeWord*Plan.Capacity+Row]);
        var Life=BitConverter.UInt32BitsToSingle(Data[Plan.ToAt+Plan.LifeWord*Plan.Capacity+Row]);
        return Age<Life;
    }
    /// <summary>生きている粒を、64 個ごとに数える。</summary>
    public static void CountAlive(uint Index,in EffectPlan Plan,EffectWords Data){
        var Total=Data[Plan.TotalAt];
        if(Index>=BlocksOf(Total)){ return; }
        var Sum=0u;
        for(var Offset=0u;Offset<Block;Offset++){
            var Row=Index*Block+Offset;
            if(Row<Total&&IsAlive(in Plan,Row,Data)){ Sum++; }
        }
        Data[Plan.SumsAt+Index]=Sum;
    }
    /// <summary>生きている粒の番号を、順番を変えずに詰める。</summary>
    public static void ListAlive(uint Index,in EffectPlan Plan,EffectWords Data){
        var Total=Data[Plan.TotalAt];
        if(Index>=BlocksOf(Total)){ return; }
        var At=Data[Plan.SumsAt+Index];
        for(var Offset=0u;Offset<Block;Offset++){
            var Row=Index*Block+Offset;
            if(Row<Total&&IsAlive(in Plan,Row,Data)){
                Data[Plan.ToListAt+At]=Row;
                At++;
            }
        }
    }

    /// <summary>64 個ずつの和を、もう一段まとめる。<c>Count</c> が 0 なら粒の一覧、1 なら並べ替えの数を足す。</summary>
    private static uint SumCount(in EffectPlan Plan,EffectWords Data){
        if(Plan.Count==0u){ return BlocksOf(Data[Plan.TotalAt]); }
        return BlocksOf(Data[Plan.ToAliveAt])*Digits;
    }
    private static uint SumCapacity(in EffectPlan Plan){
        if(Plan.Count==0u){ return BlocksOf(Plan.Capacity); }
        return BlocksOf(Plan.Capacity)*Digits;
    }
    public static void GroupSums(uint Index,in EffectPlan Plan,EffectWords Data){
        var Length=SumCount(in Plan,Data);
        if(Index>=BlocksOf(Length)){ return; }
        var Sum=0u;
        for(var Offset=0u;Offset<Block;Offset++){
            var Item=Index*Block+Offset;
            if(Item<Length){ Sum+=Data[Plan.SumsAt+Item]; }
        }
        Data[Plan.SumsAt+SumCapacity(in Plan)+Index]=Sum;
    }
    /// <summary>数を、自分より前の合計に置き換える。一覧のときは、最後に長さも書く。</summary>
    public static void SpreadSums(uint Index,in EffectPlan Plan,EffectWords Data){
        var Length=SumCount(in Plan,Data);
        var Groups=BlocksOf(Length);
        if(Index>=Math.Max(Groups,1u)){ return; }
        var Sum=0u;
        for(var Before=0u;Before<Math.Min(Index,65535u);Before++){ Sum+=Data[Plan.SumsAt+SumCapacity(in Plan)+Before]; }
        for(var Offset=0u;Offset<Block;Offset++){
            var Item=Index*Block+Offset;
            if(Item<Length){
                var Here=Data[Plan.SumsAt+Item];
                Data[Plan.SumsAt+Item]=Sum;
                Sum+=Here;
            }
        }
        if(Plan.Count==0u&&Index+1u>=Groups){ Data[Plan.ToAliveAt]=Sum; }
    }

    /// <summary>描く数を、間接の呼び出しの引数に直す。</summary>
    public static void Measure(uint Index,in EffectPlan Plan,EffectWords Data,EffectWords Args){
        if(Index>=1u){ return; }
        // 状態を持たない粒は、一覧の代わりに CPU が数を決める。
        if(Plan.Still!=0u){ Data[Plan.ToAliveAt]=Plan.Born; }
        var Alive=Data[Plan.ToAliveAt];
        Args[DrawArgs]=BlocksOf(Alive);
        Args[DrawArgs+1u]=1u;
        Args[DrawArgs+2u]=1u;
        Args[AllArgs]=Alive*6u;
        Args[AllArgs+1u]=1u;
        Args[AllArgs+2u]=0u;
        Args[AllArgs+3u]=0u;
        Args[QuadArgs]=6u;
        Args[QuadArgs+1u]=Alive;
        Args[QuadArgs+2u]=0u;
        Args[QuadArgs+3u]=0u;
    }

    /// <summary>形 1 つの、まとめて描く引数。<c>Count</c> が何番目の形か、<c>Shift</c> がその頂点の数。</summary>
    public static void MeasureMesh(uint Index,in EffectPlan Plan,EffectWords Data,EffectWords Args){
        if(Index>=1u){ return; }
        var At=MeshArgs+Plan.Count*4u;
        Args[At]=Plan.Shift;
        Args[At+1u]=Data[Plan.ToAliveAt];
        Args[At+2u]=0u;
        Args[At+3u]=0u;
    }
    /// <summary>線ごとに並べた点に、帯の向きと、次の点につなぐかの印を付ける。場所は書き換えないので、隣を同時に読んでよい。</summary>
    public static void JoinRibbons(uint Index,in EffectPlan Plan,EffectWords Data,EffectWords Drawn){
        var Alive=Data[Plan.ToAliveAt];
        if(Index>=Alive){ return; }
        var Line=Data[Plan.KeysAt+Index];
        var Before=Index;
        var After=Index;
        if(Index>0u){
            if(Data[Plan.KeysAt+Index-1u]==Line){ Before=Index-1u; }
        }
        if(Index+1u<Alive){
            if(Data[Plan.KeysAt+Index+1u]==Line){ After=Index+1u; }
        }
        for(var Axis=0u;Axis<3u;Axis++){
            var Along=BitConverter.UInt32BitsToSingle(Drawn[After*SpriteWords+Axis])-BitConverter.UInt32BitsToSingle(Drawn[Before*SpriteWords+Axis]);
            Drawn[Index*SpriteWords+AlongWord+Axis]=BitConverter.SingleToUInt32Bits(Along);
        }
        // 小さい整数のビットは、float として読むと 0 にされることがあるので、float で書く。
        Drawn[Index*SpriteWords+JoinWord]=BitConverter.SingleToUInt32Bits((float)(After-Index));
    }

    /// <summary>4 ビットの数字 16 種類の数。64 個までなので、8 ビットずつ詰められる。</summary>
    private struct Tally {
        public uint A;
        public uint B;
        public uint C;
        public uint D;
        public readonly uint Of(uint Digit){
            var Part=this.A;
            if(Digit>=12u){ Part=this.D; }else if(Digit>=8u){ Part=this.C; }else if(Digit>=4u){ Part=this.B; }
            return Part>>(int)((Digit&3u)*8u)&255u;
        }
        public void Add(uint Digit){
            var One=1u<<(int)((Digit&3u)*8u);
            if(Digit>=12u){ this.D+=One; }else if(Digit>=8u){ this.C+=One; }else if(Digit>=4u){ this.B+=One; }else{ this.A+=One; }
        }
    }
    public static void CountDigits(uint Index,in EffectPlan Plan,EffectWords Data){
        var Alive=Data[Plan.ToAliveAt];
        var Blocks=BlocksOf(Alive);
        if(Index>=Blocks){ return; }
        var Seen=default(Tally);
        for(var Offset=0u;Offset<Block;Offset++){
            var Item=Index*Block+Offset;
            if(Item<Alive){ Seen.Add(Data[Plan.KeysAt+Item]>>(int)Plan.Shift&15u); }
        }
        for(var Digit=0u;Digit<Digits;Digit++){ Data[Plan.SumsAt+Digit*Blocks+Index]=Seen.Of(Digit); }
    }
    public static void MoveDigits(uint Index,in EffectPlan Plan,EffectWords Data){
        var Alive=Data[Plan.ToAliveAt];
        var Blocks=BlocksOf(Alive);
        if(Index>=Blocks){ return; }
        var Seen=default(Tally);
        for(var Offset=0u;Offset<Block;Offset++){
            var Item=Index*Block+Offset;
            if(Item>=Alive){ continue; }
            var Key=Data[Plan.KeysAt+Item];
            var Digit=Key>>(int)Plan.Shift&15u;
            var At=Data[Plan.SumsAt+Digit*Blocks+Index]+Seen.Of(Digit);
            Seen.Add(Digit);
            Data[Plan.SortedAt+At]=Key;
            Data[Plan.SortedAt+Plan.Capacity+At]=Data[Plan.KeysAt+Plan.Capacity+Item];
        }
    }
    /// <summary>並べた後の、置いた物ごとの始まりと数。鍵の上の 16 ビットが置いた物の番号である。</summary>
    public static void FindRows(uint Index,in EffectPlan Plan,EffectWords Data,EffectWords Drawn,EffectWords Args){
        if(Index>=Plan.Rows){ return; }
        var Start=FirstOf(Index,in Plan,Data);
        var End=FirstOf(Index+1u,in Plan,Data);
        Drawn[(Plan.Capacity+Index)*SpriteWords+RowStartWord]=Start;
        var At=RowArgs+Index*RowArgWords;
        Args[At]=(End-Start)*6u;
        Args[At+1u]=1u;
        Args[At+2u]=0u;
        Args[At+3u]=0u;
    }
    private static uint FirstOf(uint Owner,in EffectPlan Plan,EffectWords Data){
        var Low=0u;
        var High=Data[Plan.ToAliveAt];
        for(var Turn=0;Turn<21;Turn++){
            if(Low>=High){ break; }
            var Middle=(Low+High)>>1;
            if(Data[Plan.KeysAt+Middle]>>16<Owner){ Low=Middle+1u; }else{ High=Middle; }
        }
        return Low;
    }
}
