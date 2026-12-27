using System.Numerics;
using CSharpGameEngine.Authoring;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Numerics;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Rendering.Server;
using CSharpGameEngine.Runtime.Animation;
using CSharpGameEngine.Runtime.Deformable;
using CSharpGameEngine.Runtime.Physics;
namespace CSharpGameEngine.Runtime.Windows;
/// <summary>
/// 骨で動くキャラクターの部品（スカート、袖、髪など）を布として揺らす。<see cref="SkeletalMesh"/> の直接の子に置く。
/// 布にする部品は、モデルのノードの名前で指定する。同じキャラクターの布は、まとめて 1 つに計算するので、部品どうしも重ならない。
/// 布でない部品は体とみなし、骨ごとの太さを自動で測って、布が入らないようにする。<see cref="SoftCollider"/> にも当たる。
/// 見た目だけで、ゲームの状態には影響しない。指定した部品の表情（<see cref="MorphWeight"/>）は使えない。
/// </summary>
[SceneComponentOrder(SceneComponentCategory.Rendering,37)]
public struct SkinnedCloth() {
    /// <summary>布にする部品の名前。<c>|</c> で区切って複数書ける。ノードの名前か、<c>体/primitive2</c> のような続きの名前。</summary>
    public string Parts="";
    /// <summary>付け根を決める骨。空なら、部品のいちばん上を付け根にする。袖は肩の骨を指定する。</summary>
    public string PinJoint="";
    /// <summary>骨に付けたままにする割合（0～1）。付け根に近い方から数える。</summary>
    public float Pinned=0.12f;
    /// <summary>骨の動きからどれだけ離れてよいか。0 で布にしないのと同じ、1 で付け根からの長さまで。</summary>
    public float Looseness=1f;
    /// <summary>伸びにくさと、曲がりにくさ（0～1）。</summary>
    public float Stiffness=1f;
    public float BendStiffness=0.2f;
    /// <summary>揺れが止まる強さ（1 秒あたり）。</summary>
    public float Damping=2f;
    public float Gravity=1f;
    /// <summary>布どうし、布と体の間に保つ厚み（m、モデルの大きさ）。</summary>
    public float Thickness=0.006f;
    /// <summary>同じ部品の中でも、重ならないようにする。</summary>
    public bool SelfContact=true;
    /// <summary>体の太さの倍率。服が体から浮くときは小さく、体が服を突き抜けるときは大きくする。</summary>
    public float BodyScale=1f;
    /// <summary>
    /// 点がこの 2 倍以上ある部品は、この点の数の粗い面を計算し、細かい形はそれに付いて動かす。
    /// 大きくするほど細かく揺れて重くなる。0 なら粗くしない。
    /// </summary>
    public int SimulationPoints=500;
}
/// <summary>1 人のキャラクターの布。</summary>
internal sealed class SkinnedClothState {
    internal readonly List<SkinnedCloth>Wanted=[];
    internal SkinnedCloth[]Built=[];
    internal int[]?Meshes;
    internal CharacterCloth?Cloth;
    /// <summary>布にした部品の、描画側の形の番号と、頂点の書き込み先。</summary>
    internal readonly List<(int Mesh,StageMeshCreateInfo Source,Vector3[]Positions,Vector3[]Normals,Vector4[]Tangents,StageDynamicVertex[]Vertices)>Parts=[];
    internal Matrix4x4[]Identity=[];
    internal FixedAffineTransform Previous;
    internal bool HasPrevious;
    /// <summary>頂点を、モデルの元の形に戻す。布をやめた部品は、また骨で動く。</summary>
    internal void Release(RenderRoster Roster,RenderServer Renderer){
        foreach(var Part in this.Parts){ Roster.RestoreClothedMesh(Part.Mesh,Renderer); }
        this.Parts.Clear();
        this.Cloth=null;
        this.Built=[];
        this.Meshes=null;
        this.HasPrevious=false;
    }
    /// <param name="Meshes">描画側の骨の付いた形の番号。</param>
    /// <param name="Drawn">番号から、描画側の形を返す。</param>
    /// <param name="Report">同じ 1 つ目の値では 1 回だけ出す診断。</param>
    internal void Build(string AssetPath,Skeleton Skeleton,int[]Meshes,Func<int,StageMeshCreateInfo>Drawn,Action<string,string>Report){
        this.Built=[.. this.Wanted];
        this.Meshes=Meshes;
        var Bundle=SkeletalAssetCache.Asset(AssetPath);
        var Named=SkinnedParts.List(Bundle.Model,Index=>Bundle.Meshes[Index].Submeshes.Length);
        if(Named.Count!=Meshes.Length){ return; }
        var Places=BindPlaces(Skeleton,Bundle.Model.Skins[0]);
        List<ClothPart>Parts=[];
        var Claimed=new bool[Meshes.Length];
        foreach(var Settings in this.Built){
            var PinPlace=default(Vector3?);
            if(!string.IsNullOrEmpty(Settings.PinJoint)){
                var Joint=Skeleton.IndexOf(Settings.PinJoint);
                if(Joint<0){
                    Report($"cloth-joint:{AssetPath}:{Settings.PinJoint}",$"The skeleton of '{AssetPath}' has no joint '{Settings.PinJoint}' for SkinnedCloth.");
                    continue;
                }
                PinPlace=Places[Joint];
            }
            var Matched=false;
            foreach(var Candidate in Named){
                if(!SkinnedParts.Matches(in Candidate,Settings.Parts??string.Empty)){ continue; }
                Matched=true;
                if(Claimed[Candidate.Order]){ continue; }
                var Index=Meshes[Candidate.Order];
                var Source=Drawn(Index);
                if(Source.Skin is not { } Skin){ continue; }
                Claimed[Candidate.Order]=true;
                var Count=Source.Positions.Count;
                Parts.Add(new(Source.Positions,Source.Normals,Source.Tangents,[.. Source.Indices.Select(static Value=>checked((int)Value))],Skin.JointIndices,Skin.Weights,
                    new(Settings.Pinned,Settings.Looseness,Settings.Stiffness,Settings.BendStiffness,Settings.Damping,Settings.Gravity,Settings.Thickness,Settings.SelfContact,Settings.BodyScale,Settings.SimulationPoints),PinPlace));
                this.Parts.Add((Index,Source,new Vector3[Count],new Vector3[Count],new Vector4[Count],new StageDynamicVertex[Count]));
            }
            if(!Matched){
                Report($"cloth-part:{AssetPath}:{Settings.Parts}",
                    $"'{AssetPath}' has no skinned part named '{Settings.Parts}' for SkinnedCloth. Parts: {string.Join(", ",Named.SelectMany(static Part=>Part.Names).Distinct())}");
            }
        }
        if(Parts.Count==0){ return; }
        // 布でない部品を体とみなして、骨ごとの太さを測る。
        List<Vector3>Positions=[];List<ushort>Joints=[];List<float>Weights=[];
        for(var Order=0;Order<Meshes.Length;Order++){
            if(Claimed[Order]){ continue; }
            var Source=Drawn(Meshes[Order]);
            if(Source.Skin is not { } Skin){ continue; }
            Positions.AddRange(Source.Positions);
            Joints.AddRange(Skin.JointIndices);
            Weights.AddRange(Skin.Weights);
        }
        var Parents=new int[Skeleton.JointCount];
        for(var Joint=0;Joint<Parents.Length;Joint++){ Parents[Joint]=Skeleton.ParentOf(Joint); }
        this.Cloth=new(Parts,BodyCapsules.Fit(Positions,Joints,Weights,Parents,Places));
        this.Identity=Enumerable.Repeat(Matrix4x4.Identity,Skeleton.JointCount).ToArray();
    }
    /// <summary>布を進めて、<see cref="Parts"/> の頂点を作り直す。布が無ければ false。</summary>
    internal bool Advance(ReadOnlySpan<Matrix4x4>Palette,in Matrix4x4 Moved,Vector3 Down,float Seconds,IReadOnlyList<Capsule>?Extra=null){
        if(this.Cloth is not { } Simulation){ return false; }
        Simulation.Advance(Palette,in Moved,Down,Seconds,Extra);
        for(var Part=0;Part<this.Parts.Count;Part++){
            var (_,Source,Positions,Normals,Tangents,Vertices)=this.Parts[Part];
            Simulation.Write(Part,Positions,Normals,Tangents);
            for(var Vertex=0;Vertex<Vertices.Length;Vertex++){ Vertices[Vertex]=new(Positions[Vertex],Normals[Vertex],Tangents[Vertex],Source.Uvs[Vertex]); }
        }
        return true;
    }
    /// <summary>骨を形に結び付けた時の、骨の場所。形が使わない骨は、静止した姿勢の場所。</summary>
    private static Vector3[]BindPlaces(Skeleton Skeleton,Content.Models.ModelSkinData Skin){
        var Model=new Matrix4x4[Skeleton.JointCount];
        Skeleton.ComputeModel(Skeleton.Rest,Model);
        var Places=Model.Select(static Value=>Value.Translation).ToArray();
        for(var Slot=0;Slot<Skin.JointMap.Length;Slot++){
            if(Matrix4x4.Invert(Skin.InverseBindMatrices[Slot],out var Bind)){ Places[Skin.JointMap[Slot]]=Bind.Translation; }
        }
        return Places;
    }
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(SkeletalMeshSetup))]
[RunsAfter(typeof(SkeletalMeshBind))]
internal struct SkinnedClothBegin:ISystem {
    public void Update(Entity Entity,ref SkeletalMeshRuntime Runtime)=>(Runtime.Cloth??=new()).Wanted.Clear();
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(SkinnedClothBegin))]
internal struct SkinnedClothCollect:ISystem {
    public void Update(in SkinnedCloth Cloth,in Parent<SkeletalMeshRuntime> Owner)=>Owner.Value.Cloth?.Wanted.Add(Cloth);
}
/// <summary>布を進め、頂点を書き込む。骨の行列を送った後で、布の部品の行列だけを単位行列に差し替える。</summary>
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(SkinnedClothCollect))]
[RunsAfter(typeof(SkinnedMeshSync))]
[RunsAfter(typeof(SoftBodiesCollect))]
[RunsAfter(typeof(MorphApply))]
internal struct SkinnedClothUpdate:ISystem {
    public void Update(Entity Entity,in SkeletalMesh Mesh,ref SkeletalMeshRuntime Runtime,SoftBodies Bodies,EngineHost Host,ref State State){
        if(Runtime.Cloth is not { } Cloth||Host.Roster is not { } Roster||Host.Renderer is not { } Renderer){ return; }
        if(Cloth.Wanted.Count==0){
            if(Cloth.Meshes is not null){ Cloth.Release(Roster,Renderer); }
            return;
        }
        if(Runtime.Skeleton is not { } Skeleton||Runtime.Palette is not { } Palette||!Host.TryGetSkinnedMeshes(Entity,out var Meshes)
            ||RuntimeWorldTransform.TryResolveWorld(Entity,State.World,out FixedAffineTransform World,out _)!=FixedTransformResolveStatus.Success
            ||RuntimeWorldTransform.TryGetCameraRelativeMatrix(Entity,State.World,Host,out var View,out _)!=FixedTransformStatus.Success
            ||!Matrix4x4.Invert(View,out var ToLocal)){ return; }
        if(!ReferenceEquals(Cloth.Meshes,Meshes)||!Cloth.Built.AsSpan().SequenceEqual(Cloth.Wanted.ToArray())){
            Cloth.Release(Roster,Renderer);
            try { Cloth.Build(Mesh.AssetPath,Skeleton,Meshes,Renderer.MeshSource,Roster.Report); }
            catch(Exception Failure) when(Failure is InvalidDataException or InvalidOperationException or IOException or ArgumentException){
                Cloth.Parts.Clear();
                Roster.Report($"cloth:{Mesh.AssetPath}",$"SkinnedCloth on '{Mesh.AssetPath}' could not be built: {Failure.Message}");
            }
        }
        if(Cloth.Cloth is null){ return; }
        var Moved=Matrix4x4.Identity;
        if(Cloth.HasPrevious&&!Cloth.Previous.Equals(World)&&!AnimationMath.TryRelative(in Cloth.Previous,in World,out Moved)||Moved.Translation.LengthSquared()>16f){ Moved=Matrix4x4.Identity; }
        Cloth.Previous=World;
        Cloth.HasPrevious=true;
        List<SoftBodies.Body>Near=[];
        Bodies.In(in ToLocal,Near);
        var Scale=Vector3.TransformNormal(Vector3.UnitX,ToLocal).Length();
        var Extra=Near.ConvertAll(Body=>new Capsule(Body.Start,Body.End,Body.Radius*Scale,-1));
        Cloth.Advance(Palette,in Moved,Vector3.TransformNormal(GravityQuery.Visual,ToLocal),Math.Clamp(State.FrameDeltaSeconds,0f,0.1f),Extra);
        foreach(var (Index,_,_,_,_,Vertices) in Cloth.Parts){
            Roster.SetClothedVertices(Index,Vertices,Renderer);
            Renderer.SetSkinPalette(Index,Cloth.Identity);
        }
    }
}
