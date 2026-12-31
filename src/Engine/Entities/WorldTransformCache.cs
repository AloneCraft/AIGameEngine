using System.Collections.Generic;
using AIGameEngine.Contracts;
using AIGameEngine.Entities;
using EcsWorld=AIGameEngine.Entities.World;

namespace AIGameEngine.Runtime.Windows;

/// <summary>
/// たくさんの Entity のワールド変換を、毎フレーム続けて求めるための控え。正本は ECS で、答えは
/// <see cref="WorldTransform.TryResolveWorld(Entity,EcsWorld,out FixedAffineTransform,out ReferenceFrameId)"/> と同じ。
/// フレームごとに、自分と祖先の <see cref="Transform"/> と <see cref="Parent"/> を 1 度ずつ読み直し、前と違う所から下だけを計算し直す。
/// <see cref="BeginFrame"/> から次の <see cref="BeginFrame"/> までは、読んだ値が変わらないことを前提にする。
/// </summary>
internal sealed class WorldTransformCache{
    /// <summary>この数までは、使わなくなった控えを片付けない。</summary>
    private const int KeptEntries=256;

    private sealed class Entry{
        /// <summary>最後に ECS と見比べたフレーム。</summary>
        public long Frame;
        /// <summary>今のフレームで答えが求まっている。計算の途中と、求められないときは false。</summary>
        public bool Usable;
        /// <summary><see cref="World"/> を求めたことがある。</summary>
        public bool Computed;
        public Transform Local;
        public Entity Parent;
        public bool HasParent;
        /// <summary>答えが変わるたびに変わる番号。子は、これで親の変化を知る。</summary>
        public long Version;
        public long ParentVersion;
        public FixedAffineTransform World;
        public ReferenceFrameId ReferenceFrame=ReferenceFrameId.Root;
        public bool HasReferenceFrame;
    }

    private readonly Dictionary<Entity,Entry>Entries=[];
    private EcsWorld?World;
    private long Frame=1;
    private long LastVersion;
    private int Checked;

    internal int Count=>this.Entries.Count;
    /// <summary>行列を計算した回数。</summary>
    internal long Computations=>this.LastVersion;

    internal void BeginFrame(){
        if(this.Entries.Count>KeptEntries&&this.Entries.Count>this.Checked*2){
            foreach(var (Entity,Entry) in this.Entries){
                if(Entry.Frame!=this.Frame){this.Entries.Remove(Entity);}
            }
        }
        this.Frame++;
        this.Checked=0;
    }

    internal FixedTransformResolveStatus TryResolveWorld(Entity Entity,EcsWorld EcsWorld,out FixedAffineTransform World,out ReferenceFrameId Frame){
        if(!ReferenceEquals(this.World,EcsWorld)){
            this.Entries.Clear();
            this.World=EcsWorld;
        }
        if(this.Resolve(Entity,EcsWorld) is {}Entry&&Entry.ReferenceFrame.IsValid){
            World=Entry.World;
            Frame=Entry.ReferenceFrame;
            return FixedTransformResolveStatus.Success;
        }
        // 求められない理由は、控えを使わない計算に答えさせる。
        return WorldTransform.TryResolveWorld(Entity,EcsWorld,out World,out Frame);
    }

    private Entry?Resolve(Entity Entity,EcsWorld EcsWorld){
        if(!this.Entries.TryGetValue(Entity,out var Entry)){
            this.Entries.Add(Entity,Entry=new());
        }
        if(Entry.Frame==this.Frame){
            // 親をたどって自分に戻ったときも、Usable が false なのでここで終わる。
            if(Entry.Usable){return Entry;}
            return null;
        }
        Entry.Frame=this.Frame;
        Entry.Usable=false;
        this.Checked++;
        if(!WorldTransform.TryGetLocalTransform(Entity,EcsWorld,out Transform Local,out var HasTransform)){return null;}
        var HasParent=EcsWorld.TryGetComponent(Entity,out Parent Parent);
        Entry?Above=null;
        if(HasParent){
            Above=this.Resolve(Parent.Value,EcsWorld);
            if(Above is null){return null;}
        }
        Entry.HasReferenceFrame=HasTransform;
        Entry.ReferenceFrame=Local.Frame;
        if(Above is {HasReferenceFrame:true}){
            if(HasTransform&&Above.ReferenceFrame!=Local.Frame){return null;}
            Entry.HasReferenceFrame=true;
            Entry.ReferenceFrame=Above.ReferenceFrame;
        }
        var ParentVersion=Above?.Version??0;
        if(!Entry.Computed||Entry.HasParent!=HasParent||Entry.Parent!=Parent.Value||Entry.ParentVersion!=ParentVersion||!SamePlace(Entry.Local,Local)){
            Entry.Computed=false;
            if(FixedAffineTransform.TryFromTransform(Local,out var Result)!=FixedTransformStatus.Success){return null;}
            if(Above is not null&&FixedAffineTransform.TryMultiply(Result,Above.World,out Result)!=FixedTransformStatus.Success){return null;}
            Entry.World=Result;
            Entry.Local=Local;
            Entry.HasParent=HasParent;
            Entry.Parent=Parent.Value;
            Entry.ParentVersion=ParentVersion;
            Entry.Version=++this.LastVersion;
            Entry.Computed=true;
        }
        Entry.Usable=true;
        return Entry;
    }

    private static bool SamePlace(in Transform Left,in Transform Right)=>
        Left.Position==Right.Position&&Left.Rotation==Right.Rotation&&Left.Scale==Right.Scale;
}
