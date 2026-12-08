#if CGE_PLATFORM_BROWSER
using System.Numerics;
using System.Runtime.InteropServices;
using AIGameEngine.Entities;
using AIGameEngine.Engine.Rendering;
using AIGameEngine.Numerics;
using AIGameEngine.Runtime.Animation;
using AIGameEngine.Runtime.Windows;

namespace AIGameEngine.Runtime.Portable;

internal sealed partial class PortableScene {
    private sealed record SkinModel(Part[] Parts);
    private sealed class SkinInstance(string Path,Part[] Parts,SkinGeometry[] Geometry){
        internal readonly string Path=Path;
        internal readonly Part[] Parts=Parts;
        internal readonly SkinGeometry[] Geometry=Geometry;
        internal Matrix4x4[]? PreviousPalette;
    }
    private readonly record struct SkinGeometry(int Slot,int Source);
    private sealed record SkinSource(byte[] Vertices,JointBounds[] JointBounds);
    private readonly record struct JointBounds(int Index,Vector3 Min,Vector3 Max);
    private readonly Dictionary<string,SkinModel> SkinModels=new(StringComparer.Ordinal);
    private readonly Dictionary<Entity,SkinInstance> SkinInstances=[];
    private readonly HashSet<Entity> ActiveSkins=[];
    private readonly List<Entity> InactiveSkins=[];
    private readonly Stack<int> FreeSkinSlots=[];
    private readonly Dictionary<int,uint> SkinnedMeshRevisions=[];
    private readonly Dictionary<int,SkinSource> SkinSources=[];
    private readonly Dictionary<int,(int Source,SkinInstance Instance)> SkinSlots=[];
    private uint SkinRevision;

    internal void AddSkinnedModel(Entity Entity,string PathName,Matrix4x4[]? Palette,EngineHost Host){
        if(string.IsNullOrEmpty(PathName)){return;}
        if(Palette==null){
            this.AddModel(Entity,PathName,Host);
            return;
        }
        if(RuntimeWorldTransform.TryGetCameraRelativeMatrix(Entity,Host.World,Host,out var Relative,out _)!=FixedTransformStatus.Success){return;}
        if(!this.SkinInstances.TryGetValue(Entity,out var Instance)||Instance.Path!=PathName){
            if(Instance!=null){this.ReleaseSkin(Instance);}
            this.SkinInstances[Entity]=Instance=this.CreateSkinInstance(PathName);
        }
        this.ActiveSkins.Add(Entity);
        if(Instance.PreviousPalette==null||!Palette.AsSpan().SequenceEqual(Instance.PreviousPalette)){
            Palette.CopyTo(Instance.PreviousPalette??=new Matrix4x4[Palette.Length],0);
            foreach(var Geometry in Instance.Geometry){this.UpdateSkinBounds(Geometry,Palette);}
        }
        this.Add(Entity,Host,Instance.Parts,Relative);
    }

    private SkinInstance CreateSkinInstance(string PathName){
        if(!this.SkinModels.TryGetValue(PathName,out var Model)){
            var Meshes=new List<StageMeshCreateInfo>();
            var Materials=new List<StageMaterialCreateInfo>();
            var (Placements,_)=StageModelAssets.AppendSkeletal(SkeletalAssetCache.Asset(PathName),Meshes,Materials,Portable:true,PortableTextures:true);
            var MeshSlots=Meshes.Select(Mesh=>{
                var Slot=this.Store(Mesh.Positions,Mesh.Normals,Mesh.Indices);
                if(Mesh.Skin is { } Skin){this.SkinSources.Add(Slot,CreateSkinSource(Mesh,Skin));}
                return Slot;
            }).ToArray();
            var Parts=Placements.Select(Placement=>{
                var Material=Materials[Placement.MaterialIndex];
                var Slot=MeshSlots[Placement.MeshIndex];
                // 素材の UV と接線は元のメッシュの番号で登録する。描画では各個体の変形後の接線を使う（game.js）。
                return new Part(Slot,Placement.LocalTransform,Material.BaseColorFactor,
                    Material.WorldGrid??default,Material.RoughnessFactor,Material.MetallicFactor){
                    Surface=this.RegisterSurface(Slot,Meshes[Placement.MeshIndex],Material)};
            }).ToArray();
            this.SkinModels.Add(PathName,Model=new(Parts));
        }
        var Geometry=new Dictionary<int,SkinGeometry>();
        var DrawParts=new Part[Model.Parts.Length];
        for(int I=0;I<DrawParts.Length;I++){
            var Part=Model.Parts[I];
            int Slot=Part.Mesh;
            if(this.SkinSources.ContainsKey(Slot)){
                if(!Geometry.TryGetValue(Slot,out var Skin)){
                    int SkinSlot;
                    if(this.FreeSkinSlots.TryPop(out var Reused)){
                        SkinSlot=Reused;
                    }else{
                        SkinSlot=this.Geometry.Count;
                    }
                    if(SkinSlot==this.Geometry.Count){
                        this.Geometry.Add([]);this.Receivers.Add(this.Receivers[Slot]);this.Bounds.Add(default);
                    }else{
                        this.Receivers[SkinSlot]=this.Receivers[Slot];
                    }
                    Geometry.Add(Slot,Skin=new(SkinSlot,Slot));
                }
                Slot=Skin.Slot;
            }
            DrawParts[I]=Part with{Mesh=Slot};
        }
        var Instance=new SkinInstance(PathName,DrawParts,[..Geometry.Values]);
        foreach(var Part in Instance.Geometry){this.SkinSlots.Add(Part.Slot,(Part.Source,Instance));}
        return Instance;
    }

    /// <summary>
    /// 変形前の頂点（skinning.wgsl の rest）。位置 3、法線 3、関節 8、重み 8、接線 4 の 26 個の float を三角形ごとに展開した順で並べる。
    /// </summary>
    private static SkinSource CreateSkinSource(StageMeshCreateInfo Mesh,StageSkinCreateInfo Skin){
        const int Influences=8,TangentOffset=6+2*Influences,Stride=TangentOffset+4;
        var Data=new float[checked(Mesh.Indices.Count*Stride)];
        var Min=new Vector3[Skin.JointCount+1];
        var Max=new Vector3[Min.Length];
        Array.Fill(Min,new(float.PositiveInfinity));
        Array.Fill(Max,new(float.NegativeInfinity));
        int Offset=0;
        foreach(uint Index in Mesh.Indices){
            var P=Mesh.Positions[(int)Index];var N=Mesh.Normals[(int)Index];
            Data[Offset]=P.X;Data[Offset+1]=P.Y;Data[Offset+2]=P.Z;
            Data[Offset+3]=N.X;Data[Offset+4]=N.Y;Data[Offset+5]=N.Z;
            var T=PortableSurface.Tangent(Mesh,(int)Index);
            Data[Offset+TangentOffset]=T.X;Data[Offset+TangentOffset+1]=T.Y;Data[Offset+TangentOffset+2]=T.Z;Data[Offset+TangentOffset+3]=T.W;
            float Total=0;
            for(int I=0;I<Influences;I++){
                int Joint=Skin.JointIndices[(int)Index*Influences+I];
                float Weight=Skin.Weights[(int)Index*Influences+I];
                Data[Offset+6+I]=Joint;
                Data[Offset+6+Influences+I]=Weight;
                if(Weight<=0){continue;}
                Min[Joint]=Vector3.Min(Min[Joint],P);
                Max[Joint]=Vector3.Max(Max[Joint],P);
                Total+=Weight;
            }
            if(Total==0){
                Min[^1]=Vector3.Min(Min[^1],P);
                Max[^1]=Vector3.Max(Max[^1],P);
            }
            Offset+=Stride;
        }
        var Bounds=new List<JointBounds>();
        for(int I=0;I<Min.Length;I++){
            if(Min[I].X<=Max[I].X){Bounds.Add(new(I==Skin.JointCount?-1:I,Min[I],Max[I]));}
        }
        return new(MemoryMarshal.AsBytes(Data.AsSpan()).ToArray(),[..Bounds]);
    }

    private void UpdateSkinBounds(SkinGeometry Geometry,Matrix4x4[] Palette){
        // 各ジョイントの影響範囲を変換した和集合は、正規化した重みでブレンドする頂点を包む。
        var Min=new Vector3(float.PositiveInfinity);var Max=new Vector3(float.NegativeInfinity);
        foreach(var Joint in this.SkinSources[Geometry.Source].JointBounds){
            var Transform=Joint.Index<0?Matrix4x4.Identity:Palette[Joint.Index];
            var Center=Vector3.Transform((Joint.Min+Joint.Max)*.5f,Transform);
            var Half=(Joint.Max-Joint.Min)*.5f;
            var Extent=Vector3.Abs(new Vector3(Transform.M11,Transform.M12,Transform.M13))*Half.X+
                Vector3.Abs(new Vector3(Transform.M21,Transform.M22,Transform.M23))*Half.Y+
                Vector3.Abs(new Vector3(Transform.M31,Transform.M32,Transform.M33))*Half.Z;
            Min=Vector3.Min(Min,Center-Extent);
            Max=Vector3.Max(Max,Center+Extent);
        }
        if(Min.X<=Max.X){
            this.Bounds[Geometry.Slot]=new((Min+Max)*.5f,(Max-Min)*.5f);
        }else{
            this.Bounds[Geometry.Slot]=default;
        }
        if(++this.SkinRevision==0){this.SkinRevision++;}
        this.SkinnedMeshRevisions[Geometry.Slot]=this.SkinRevision;
    }

    internal int SkinSourceIndex(int Slot){
        if(this.SkinSlots.TryGetValue(Slot,out var Skin)){
            return Skin.Source;
        }else{
            return -1;
        }
    }
    internal byte[] SkinVertices(int Source)=>this.SkinSources[Source].Vertices;
    internal byte[] SkinPose(int Slot){
        var Matrices=this.SkinSlots[Slot].Instance.PreviousPalette!;
        var Data=new float[6+Matrices.Length*16];
        var Box=this.Bounds[Slot];
        Data[0]=Box.Center.X;Data[1]=Box.Center.Y;Data[2]=Box.Center.Z;
        Data[3]=Box.Extent.X;Data[4]=Box.Extent.Y;Data[5]=Box.Extent.Z;
        MemoryMarshal.AsBytes(Matrices.AsSpan()).CopyTo(MemoryMarshal.AsBytes(Data.AsSpan(6)));
        return MemoryMarshal.AsBytes(Data.AsSpan()).ToArray();
    }

    private void ReleaseSkin(SkinInstance Instance){
        foreach(var Geometry in Instance.Geometry){
            this.Receivers[Geometry.Slot]=null!;
            this.SkinnedMeshRevisions.Remove(Geometry.Slot);
            this.SkinSlots.Remove(Geometry.Slot);
            this.FreeSkinSlots.Push(Geometry.Slot);
        }
    }
    private void RetireSkinnedMeshes(){
        foreach(var (Entity,Instance) in this.SkinInstances){
            if(this.ActiveSkins.Contains(Entity)){continue;}
            this.ReleaseSkin(Instance);
            this.InactiveSkins.Add(Entity);
        }
        foreach(var Entity in this.InactiveSkins){this.SkinInstances.Remove(Entity);}
        this.ActiveSkins.Clear();
        this.InactiveSkins.Clear();
    }
}
#endif
