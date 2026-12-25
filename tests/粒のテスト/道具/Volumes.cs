using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using CSharpGameEngine.Entities;

namespace CSharpGameEngine.Effects.Tests {
    internal sealed partial class Stage {
        internal Entity Add(in Transform Transform,in Steam Effect)=>this.World.Create(Transform,Effect);
        internal Entity Add(in Transform Transform,in Slab Effect)=>this.World.Create(Transform,Effect);
        internal Entity Add(in Transform Transform,in Smoke Effect)=>this.World.Create(Transform,Effect);
        internal Entity Add(in Transform Transform,in SmokeSource Source)=>this.World.Create(Transform,Source);
    }
    /// <summary>立体の格子を持つ効果を置けるようにする。</summary>
    [SystemPhase(SystemPhase.FixedSimulation)]
    internal struct VolumeKinds:IWorldSystem {
        public void Update(in State State){ }
        public void Spawn(ref Transform Transform,ref Steam Effect){ }
        public void Spawn(ref Transform Transform,ref Slab Effect){ }
        public void Spawn(ref Transform Transform,ref Smoke Effect){ }
        public void Spawn(ref Transform Transform,ref SmokeSource Source){ }
    }
    /// <summary>試験が決めた太陽。</summary>
    [SystemPhase(SystemPhase.PostPhysics)]
    [RunsAfter(typeof(EffectSceneBegin))]
    [RunsBefore(typeof(EffectSceneReady))]
    internal struct Sky:IWorldSystem {
        [ThreadStatic]internal static EffectSun?Sun;
        public void Update(EffectServer Effects,in State State){
            if(Sun is { } Item){ Effects.Scene.Put(in Item); }
        }
    }

    /// <summary>立体の格子を、同じ C# の段で、CPU の上で 1 目ずつ動かす。</summary>
    internal sealed class CpuVolume<T>(EffectBox Box) where T:unmanaged {
        internal delegate void Step(ref T Cell,in EffectVolume<T>Around,in EffectCell Here);
        internal delegate TResult Look<TResult>(in T Cell,in EffectVolume<T>Around,in EffectCell Here);
        internal EffectBox Box { get; set; }=Box;
        internal T[]Cells { get; private set; }=new T[Box.Count];
        internal EffectVolume<T>Around=>new(this.Box,this.Cells);
        private EffectCell At(int Index,int Turn)=>this.Box.Cell(Index%this.Box.CountR,Index/this.Box.CountR%this.Box.CountU,Index/(this.Box.CountR*this.Box.CountU),Turn);
        /// <summary>どの目も、書く前の値を読む。</summary>
        internal void Run(Step Step,int Turns=1){
            for(var Turn=0;Turn<Turns;Turn++){
                var Before=this.Around;
                var Next=(T[])this.Cells.Clone();
                Parallel.For(0,Next.Length,Index=>Step(ref Next[Index],in Before,this.At(Index,Turn)));
                this.Cells=Next;
            }
        }
        /// <summary>市松の片方ずつを、書いてすぐ読む。</summary>
        internal void RunCheckerboard(Step Step,int Turns){
            var Around=this.Around;
            for(var Turn=0;Turn<Turns;Turn++){
                Parallel.For(0,this.Cells.Length,Index=>{
                    var Here=this.At(Index,Turn);
                    if((Here.R+Here.U+Here.F+Turn)%2==0){ Step(ref this.Cells[Index],in Around,in Here); }
                });
            }
        }
        internal TResult[]Show<TResult>(Look<TResult>Look){
            var Around=this.Around;
            return [..Enumerable.Range(0,this.Cells.Length).Select(Index=>Look(in this.Cells[Index],in Around,this.At(Index,0)))];
        }
    }

    /// <summary>GPU の置き場から、立体の格子の値を読む。</summary>
    internal static class VolumeGpu {
        private const int DataSlot=1,CellsSlot=2,DrawnSlot=3;
        [UnsafeAccessor(UnsafeAccessorKind.Method,Name="Read")]private static extern uint[]Read(EffectGpu Gpu,int Slot);
        [UnsafeAccessor(UnsafeAccessorKind.Field,Name="Schedule")]private static extern ref EffectSchedule ScheduleOf(EffectGpu Gpu);

        /// <summary>箱 1 つの、目の値 1 つ。目の番号の順。</summary>
        /// <param name="Values">目の小数の値の、語の数と、1 刻みに入れ替わる回数。宣言した順。</param>
        /// <param name="Which"><paramref name="Values"/> の何番目か。</param>
        /// <param name="Ticks">進めた刻みの数。</param>
        internal static float[]Real(EffectGpu Gpu,EffectWork Work,int Slot,(int Words,int Swaps)[]Values,int Which,int Ticks){
            var Program=Work.Program;
            var Cells=Program.Boxes!.Cells;
            var Box=Work.Ticks[^1].Boxes.Single(Item=>Item.Slot==Slot);
            static int Kept((int Words,int Swaps)Item)=>Item.Words*(Item.Swaps>0?2:1);
            Assert.Equal(Values.Sum(Kept),Program.Boxes.Words);
            var (Words,Swaps)=Values[Which];
            var Start=(long)new EffectSizes(Program,0).BoxesAt+((long)Slot*Program.Boxes.Words+Values.Take(Which).Sum(Kept))*Cells;
            if(Swaps%2==1&&Ticks%2==1){ Start+=Words*Cells; }
            return MemoryMarshal.Cast<uint,float>(Read(Gpu,DataSlot).AsSpan((int)Start,Box.Count*Words)).ToArray();
        }
        /// <summary>粒が足した合計。</summary>
        internal static int[]Sums(EffectGpu Gpu,EffectWork Work,int Slot,int Which){
            var Boxes=Work.Program.Boxes!;
            var Box=Work.Ticks[^1].Boxes.Single(Item=>Item.Slot==Slot);
            return MemoryMarshal.Cast<uint,int>(Read(Gpu,CellsSlot).AsSpan((Slot*Boxes.Sums+Which)*Boxes.Cells,Box.Count)).ToArray();
        }
        /// <summary>描く煙の、濃さ、熱さ、光の届き方。</summary>
        internal static Vector3[]Fog(EffectGpu Gpu,EffectWork Work,int Which=0){
            ScheduleOf(Gpu).Draw(new Only(Gpu,Work.Fogs[Which].Drawing),Work,Vector3.Zero);
            var Fog=Work.Fogs[Which];
            var Halves=MemoryMarshal.Cast<uint,Half>(Read(Gpu,DrawnSlot).AsSpan((int)Fog.DrawnAt(Work.Program),Fog.Box.Count*2)).ToArray();
            return [..Enumerable.Range(0,Fog.Box.Count).Select(Index=>new Vector3((float)Halves[Index*4],(float)Halves[Index*4+1],(float)Halves[Index*4+2]))];
        }
        /// <summary>試験の置き場は、描く段で 1 つだけなので、選んだ段の計算だけを通す。</summary>
        private sealed class Only(EffectGpu Gpu,int Drawing):IEffectCommands {
            private bool IsOpen=true;
            public void UseGiven(ReadOnlySpan<uint>Words)=>Gpu.UseGiven(Words);
            public void UseDrawn(int Next)=>this.IsOpen=Next==Drawing;
            public void Run(EffectKernel Kernel,in EffectPlan Plan,uint Groups){
                if(this.IsOpen){ Gpu.Run(Kernel,in Plan,Groups); }
            }
            public void RunIndirect(EffectKernel Kernel,in EffectPlan Plan,uint ArgsWord){
                if(this.IsOpen){ Gpu.RunIndirect(Kernel,in Plan,ArgsWord); }
            }
        }
    }
}
