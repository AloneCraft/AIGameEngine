#if CGE_PLATFORM_ANDROID
using System.Numerics;
using AIGameEngine.Entities;
using AIGameEngine.Engine.Rendering;
using AIGameEngine.Numerics;
using AIGameEngine.Runtime.Android;
using AIGameEngine.Runtime.Animation;
using AIGameEngine.Runtime.Windows;

namespace AIGameEngine.Runtime.Portable;

internal sealed partial class PortableScene {
    private sealed record AndroidSkinModel(Part[] Parts,Dictionary<int,StageSkinCreateInfo> Skins);
    private sealed record AndroidSkinInstance(string Path,AndroidSkinModel Model,Dictionary<int,AndroidSkinMesh> Meshes);

    private readonly Dictionary<string,AndroidSkinModel> AndroidSkinModels=new(StringComparer.Ordinal);
    private readonly Dictionary<Entity,AndroidSkinInstance> AndroidSkins=[];
    private readonly HashSet<Entity> ActiveAndroidSkins=[];
    private readonly List<Entity> InactiveAndroidSkins=[];
    private uint AndroidSkinRevision;

    internal void AddSkinnedModel(Entity Entity,string Path,Matrix4x4[]? Palette,EngineHost Host){
        if(string.IsNullOrEmpty(Path)){return;}
        if(Palette==null){this.AddModel(Entity,Path,Host);return;}
        if(RuntimeWorldTransform.TryGetCameraRelativeMatrix(Entity,Host.World,Host,out var Relative,out _)!=FixedTransformStatus.Success){return;}
        if(!this.AndroidSkins.TryGetValue(Entity,out var Instance)||Instance.Path!=Path){
            var Model=this.LoadAndroidSkinModel(Path);
            var Meshes=new Dictionary<int,AndroidSkinMesh>();
            foreach(var (Index,Skin) in Model.Skins){Meshes.Add(Index,new(this.Mesh(Index),Skin));}
            this.AndroidSkins[Entity]=Instance=new(Path,Model,Meshes);
        }
        this.ActiveAndroidSkins.Add(Entity);
        this.Add(Entity,Host,Instance.Model.Parts,Relative,Instance,Palette);
    }

    private AndroidSkinModel LoadAndroidSkinModel(string Path){
        if(this.AndroidSkinModels.TryGetValue(Path,out var Cached)){return Cached;}
        var Meshes=new List<StageMeshCreateInfo>();
        var Materials=new List<StageMaterialCreateInfo>();
        var (Placements,_)=StageModelAssets.AppendSkeletal(SkeletalAssetCache.Asset(Path),Meshes,Materials,Portable:true);
        var Skins=new Dictionary<int,StageSkinCreateInfo>();
        var Slots=Meshes.Select(Mesh=>{
            int Slot=this.Store(Mesh.Positions,Mesh.Normals,Mesh.Indices);
            if(Mesh.Skin is { } Skin){Skins.Add(Slot,Skin);}
            return Slot;
        }).ToArray();
        var Parts=Placements.Select(Placement=>{
            var Material=Materials[Placement.MaterialIndex];
            return new Part(Slots[Placement.MeshIndex],Placement.LocalTransform,Material.BaseColorFactor,
                Material.WorldGrid??default,Material.RoughnessFactor,Material.MetallicFactor);
        }).ToArray();
        var Model=new AndroidSkinModel(Parts,Skins);
        this.AndroidSkinModels.Add(Path,Model);
        return Model;
    }

    private uint NextAndroidSkinRevision(){
        if(++this.AndroidSkinRevision==0){this.AndroidSkinRevision++;}
        return this.AndroidSkinRevision;
    }

    private void RetireAndroidSkins(){
        foreach(var Entity in this.AndroidSkins.Keys){
            if(!this.ActiveAndroidSkins.Contains(Entity)){this.InactiveAndroidSkins.Add(Entity);}
        }
        foreach(var Entity in this.InactiveAndroidSkins){this.AndroidSkins.Remove(Entity);}
        this.InactiveAndroidSkins.Clear();
        this.ActiveAndroidSkins.Clear();
    }

    internal AndroidIndexedMesh AndroidGeometry(PortableDraw Draw)=>Draw.Procedural?.Geometry??Draw.SkinPose?.Geometry??this.Mesh(Draw.Mesh);
    internal object AndroidMeshIdentity(PortableDraw Draw)=>(object?)Draw.Procedural??(object?)Draw.SkinPose?.MeshIdentity??this.Mesh(Draw.Mesh);
}
#endif
