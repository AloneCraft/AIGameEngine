using System.Numerics;
using AIGameEngine.Entities;
using AIGameEngine.Engine.Core.Geometry;
using AIGameEngine.Engine.Rendering;
using AIGameEngine.Numerics;
using AIGameEngine.Engine.Rendering.Server;
#if CGE_PLATFORM_ANDROID || CGE_PLATFORM_BROWSER
using AIGameEngine.Runtime.Portable;
#endif
namespace AIGameEngine.Runtime.Windows;
/// <summary>直接の子にある MetaballEmitter の場を一枚の動的なメッシュとして表示する。</summary>
[SceneComponentOrder(SceneComponentCategory.Rendering,2)]
public struct MetaballSurface(){
    public float Threshold=.3f;
    public int Resolution=28;
}
/// <summary>同じ親の MetaballSurface に場を加える。中心には自身のローカル Transform.Position を使う。</summary>
[SceneComponentOrder(SceneComponentCategory.Rendering,3)]
public struct MetaballEmitter(){
    public float Radius=1f;
    public float Strength=1f;
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(CameraOriginSync))]
internal struct MetaballBegin:IWorldSystem{
    public void Update(EngineHost Host,ref State State)=>Host.Metaballs.Begin(Host,State.World);
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(MetaballBegin))]
internal struct MetaballCollect:ISystem{
    public void Update(Entity Entity,in Transform Transform,in MetaballEmitter Emitter,in Parent<MetaballSurface>Surface,EngineHost Host){
        if(Transform.Position.TryToSingle(out var Center)){
            Host.Metaballs.Collect(Surface.Entity,Entity,new MetaballSource(Center,Emitter.Radius,Emitter.Strength));
        }
    }
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(MetaballCollect))]
internal struct MetaballDraw:ISystem{
    public void Update(Entity Entity,in MetaballSurface Surface,EngineHost Host)=>Host.Metaballs.Draw(Entity,Surface,Host);
}
internal sealed class MetaballDrawing{
    private sealed class Entry{
        internal readonly List<(Entity Entity,MetaballSource Source)>Sources=[];
        internal MetaballSource[]Previous=[];
        internal float Threshold;
        internal int Resolution;
        internal ProceduralMeshData?Mesh;
        internal int Object=-1;
        internal int Slot=-1;
        internal bool PendingUpload;
#if CGE_PLATFORM_ANDROID || CGE_PLATFORM_BROWSER
        internal uint Revision;
#endif
    }
    private readonly Dictionary<Entity,Entry>Entries=[];
    private readonly List<Entity>Removed=[];
    private readonly Stack<int>FreeSlots=new();
    private RenderServer?Renderer;
#if !CGE_PLATFORM_ANDROID && !CGE_PLATFORM_BROWSER
    private int Material=-1;
#endif
    internal void Begin(EngineHost Host,AIGameEngine.Entities.World World){
        if(!ReferenceEquals(this.Renderer,Host.Renderer)){
            this.Renderer=Host.Renderer;
#if !CGE_PLATFORM_ANDROID && !CGE_PLATFORM_BROWSER
            this.Material=-1;
#endif
            this.FreeSlots.Clear();
            foreach(var Entry in this.Entries.Values){Entry.Object=Entry.Slot=-1;Entry.PendingUpload=true;}
        }
        foreach(var(Owner,Entry)in this.Entries){
            Entry.Sources.Clear();
            if(!World.IsAlive(Owner)||!World.TryGetComponent(Owner,out MetaballSurface _)){
                if(Entry.Object>=0){
                    this.Renderer?.RemoveObject(Entry.Object);
                    Host.UnregisterRenderObject(Owner,Entry.Object);
                }
                if(Entry.Slot>=0){this.FreeSlots.Push(Entry.Slot);}
                this.Removed.Add(Owner);
            }
        }
        foreach(var Owner in this.Removed){this.Entries.Remove(Owner);}
        this.Removed.Clear();
    }
    internal void Collect(Entity Owner,Entity Emitter,MetaballSource Source){
        if(!this.Entries.TryGetValue(Owner,out var Entry)){this.Entries.Add(Owner,Entry=new());}
        Entry.Sources.Add((Emitter,Source));
    }
    internal void Draw(Entity Owner,in MetaballSurface Surface,EngineHost Host){
        if(!this.Entries.TryGetValue(Owner,out var Entry)){return;}
        Entry.Sources.Sort(static(A,B)=>A.Entity.Index.CompareTo(B.Entity.Index));
        var Changed=Entry.Threshold!=Surface.Threshold||Entry.Resolution!=Surface.Resolution||Entry.Previous.Length!=Entry.Sources.Count;
        for(int I=0;I<Entry.Sources.Count&&!Changed;I++){Changed=Entry.Previous[I]!=Entry.Sources[I].Source;}
        if(Changed){
            Entry.Threshold=Surface.Threshold;
            Entry.Resolution=Surface.Resolution;
            if(Entry.Previous.Length!=Entry.Sources.Count){Entry.Previous=new MetaballSource[Entry.Sources.Count];}
            for(int I=0;I<Entry.Previous.Length;I++){Entry.Previous[I]=Entry.Sources[I].Source;}
            Entry.Mesh=MetaballMesher.Build(Entry.Previous,Surface.Threshold,Surface.Resolution);
            Entry.PendingUpload=true;
        }
        var Hidden=VirtualObjectVisibility.IsHidden(Owner,Host.World);
#if CGE_PLATFORM_ANDROID || CGE_PLATFORM_BROWSER
        if(Entry.Mesh is not{ }PortableMesh||PortableMesh.Indices.Length==0||Hidden){return;}
        if(Entry.PendingUpload){
            if(Entry.Slot<0&&this.FreeSlots.TryPop(out int Reuse)){Entry.Slot=Reuse;}
            Entry.Slot=Host.PortableScene.UpdateMetaball(PortableMesh,Entry.Slot,out Entry.Revision);
            Entry.PendingUpload=false;
        }
        Host.PortableScene.AddMetaball(Owner,Host,Entry.Slot,Entry.Revision);
#else
        if(this.Renderer is not{}Renderer){return;}
        if(Entry.Mesh is not{}Mesh||Mesh.Indices.Length==0||Hidden||
            RuntimeWorldTransform.TryGetCameraRelativeMatrix(Owner,Host.World,Host,out var Relative,out _)!=FixedTransformStatus.Success){
            if(Entry.Object>=0){Renderer.SetObjectVisibility(Entry.Object,false,false);}
            return;
        }
        if(this.Material<0){
            if(Renderer.FreeMaterialSlots==0){return;}
            this.Material=Renderer.AddMaterial(new StageMaterialCreateInfo{BaseColorFactor=new(.08f,.55f,.43f,1f),RoughnessFactor=.42f,MetallicFactor=0f});
        }
        if(Entry.Slot<0){
            var Input=MeshInput(Mesh);
            if(this.FreeSlots.TryPop(out var Reuse)){
                Renderer.ReplaceMesh(Reuse,Input);
                Entry.Slot=Reuse;
            }else{Entry.Slot=Renderer.AddMesh(Input);}
            Entry.PendingUpload=false;
        }else if(Entry.PendingUpload){
            Renderer.ReplaceMesh(Entry.Slot,MeshInput(Mesh));
            Entry.PendingUpload=false;
        }
        if(Entry.Object<0){
            Entry.Object=Renderer.AddObject(Entry.Slot,this.Material);
            if(Entry.Object<0){return;}
            Host.RegisterRenderObject(Owner,Entry.Object);
        }
        var HasVisibility=Host.World.TryGetComponent(Owner,out MeshVisibility Visibility);
        Renderer.SetObjectTransform(Entry.Object,Relative);
        Renderer.SetObjectVisibility(Entry.Object,!HasVisibility||Visibility.VisibleToCamera,!HasVisibility||Visibility.CastsShadow);
#endif
    }
    private static StageMeshCreateInfo MeshInput(in ProceduralMeshData Mesh){
        var Uvs=new Vector2[Mesh.Positions.Length];
        var Tangents=new Vector4[Mesh.Positions.Length];
        for(int I=0;I<Uvs.Length;I++){
            var Normal=Mesh.Normals[I];
            Vector3 Side;
            if(MathF.Abs(Normal.Y)<.99f){
                Side=Vector3.UnitY;
            }else{
                Side=Vector3.UnitX;
            }
            Tangents[I]=new(Vector3.Normalize(Vector3.Cross(Side,Normal)),1f);
            Uvs[I]=new(Mesh.Positions[I].X,Mesh.Positions[I].Z);
        }
        return new(){Positions=Mesh.Positions,Normals=Mesh.Normals,Tangents=Tangents,Uvs=Uvs,Indices=Mesh.Indices};
    }
}
