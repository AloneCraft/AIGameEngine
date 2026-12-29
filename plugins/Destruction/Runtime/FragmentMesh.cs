using System.Numerics;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Rendering.Server;
using CSharpGameEngine.Runtime.Physics;
namespace CSharpGameEngine.Runtime.Windows;
/// <summary>
/// ベイク済みの事前破砕アセットに含まれる破片を描画する（ADR-0078/M0113）。破片はメッシュの一部で、破片自身のEntityの
/// <see cref="Transform"/>（中心位置と、乗っているボディの回転）に従って配置する。Destructionプラグインが破片ごとにEntityを作成して移動させ、
/// レンダラーはEntityの生成／破棄に合わせてオブジェクトを追加／除去する（M0105）。ソース表面にある破片の三角形には<see cref="OuterColor"/>、
/// Voronoiの切断面には<see cref="InteriorColor"/>を使う（UEの内側マテリアルスロット）。
/// </summary>
public struct FragmentMesh {
    /// <summary>コンテンツルート内のアセット（例：<c>Assets/Destruction/Crate.cgefracture</c>）。</summary>
    public string AssetPath;
    public int Fragment;
    /// <summary>外側表面の線形RGB。</summary>
    public Vector3 OuterColor;
    /// <summary>切断面の線形RGB。</summary>
    public Vector3 InteriorColor;
    /// <summary>
    /// 破片の見た目に使うモデル。形を持つノードを名前の順に並べ、<see cref="Fragment"/> 番目のノードを描く。空なら、アセットの当たりの形を色だけで描く。
    /// </summary>
    public string?ModelPath;
    /// <summary>モデルの材質の番号の順に、<see cref="MeshMaterials.Paths"/> と同じ書き方で並べた材質。空ならモデルの材質のまま。</summary>
    public string?Materials;
}
/// <summary>ADR-0078/M0113：<see cref="FragmentMesh"/>を持ち、まだ描画されていないEntityに、レンダラーオブジェクトを割り当てる。</summary>
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(CameraOriginSync))]
[RunsBefore(typeof(TransformSync))]
public struct FragmentMeshBind:ISystem {
    public void Update(Entity Entity,ref Transform Transform,ref FragmentMesh Mesh,EngineHost Host,ref State State){
        if(Host.Roster is not { } Roster){ return; }
        Roster.GetOrCreateExtension(static ()=>new FragmentMeshRenderExtension()).BindFragmentMesh(Roster,Entity,in Transform,in Mesh,Host,ref State);
    }
}
/// <summary>モデルで描く破片の材質を替える。</summary>
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(TransformSync))]
[RunsBefore(typeof(Present))]
public struct FragmentMaterialsSync:ISystem {
    public void Update(Entity Entity,in FragmentMesh Mesh,SurfaceTextures Textures,EngineHost Host,ref State State){
        if(string.IsNullOrEmpty(Mesh.Materials)||string.IsNullOrEmpty(Mesh.ModelPath)||Host.Roster is not{ }Roster||Host.Renderer is not{ }Renderer||!Host.HasRenderObjects(Entity)){ return; }
        Roster.GetOrCreateExtension(static ()=>new FragmentMeshRenderExtension()).ApplyFragmentSurfaces(Roster,Entity,in Mesh,Textures,Renderer,Host);
    }
}
/// <summary><see cref="RenderRoster"/> 上で <see cref="FragmentMesh"/> の描画キャッシュとバインドを管理する拡張。</summary>
internal sealed class FragmentMeshRenderExtension {
    private readonly Dictionary<(string Path,int Fragment),StageSceneDataBuilder.AssetObject[]>FragmentObjects=new();
    private readonly Dictionary<(Vector3 Outer,Vector3 Interior),(int Outer,int Interior)>FragmentMaterials=new();
    /// <summary>モデルの、破片ごとの部分。形を持つノードを名前の順に並べた物。</summary>
    private readonly Dictionary<string,StageSceneDataBuilder.AssetObject[][]>FragmentModels=new(StringComparer.Ordinal);
    private readonly Dictionary<(string Model,int Fragment,string Materials),string>FragmentPaths=[];

    internal void BindFragmentMesh(RenderRoster Roster,Entity Source,in Transform Transform,in FragmentMesh Mesh,EngineHost Host,ref State State){
        if(Roster.IsBound(Source)||Host.Renderer is not{ }Renderer){ return; }
        if(string.IsNullOrEmpty(Mesh.AssetPath)){ return; }
        var FullPath=ContentRoot.Resolve(Mesh.AssetPath);
        if(Roster.HasFailedAsset(FullPath)){ return; }
        if(!string.IsNullOrEmpty(Mesh.ModelPath)){
            this.BindFragmentModel(Roster,Source,in Transform,in Mesh,FullPath,Renderer,Host,ref State);
            return;
        }
        if(!this.FragmentObjects.TryGetValue((FullPath,Mesh.Fragment),out var Objects)){
            if(!PrefractureAssetCache.TryGet(FullPath,out var Asset,out var Error)){
                Roster.RecordAssetFailure(FullPath,Error);
                return;
            }
            if((uint)Mesh.Fragment>=(uint)Asset.Fragments.Count){
                var Key=$"{FullPath}#{Mesh.Fragment}";
                if(!Roster.HasFailedAsset(Key)){ Roster.RecordAssetFailure(Key,$"The prefracture asset '{FullPath}' has no fragment {Mesh.Fragment}."); }
                return;
            }
            if(!this.FragmentMaterials.TryGetValue((Mesh.OuterColor,Mesh.InteriorColor),out var Materials)){
                if(Renderer.FreeMaterialSlots<2){
                    Roster.RecordAssetFailure(FullPath,"The renderer has no room for the materials of a fragment.");
                    return;
                }
                StageMaterialCreateInfo Outer=new(){ BaseColorFactor=new Vector4(Mesh.OuterColor,1f),RoughnessFactor=0.8f,MetallicFactor=0f };
                StageMaterialCreateInfo Interior=new(){ BaseColorFactor=new Vector4(Mesh.InteriorColor,1f),RoughnessFactor=0.95f,MetallicFactor=0f };
                Materials=(Renderer.AddMaterial(Outer),Renderer.AddMaterial(Interior));
                Roster.RegisterEmissiveMaterial(Materials.Outer,Outer);
                Roster.RegisterEmissiveMaterial(Materials.Interior,Interior);
                this.FragmentMaterials.Add((Mesh.OuterColor,Mesh.InteriorColor),Materials);
            }
            List<StageSceneDataBuilder.AssetObject>Made=[];
            foreach(var Slot in (ReadOnlySpan<byte>)[FractureMesh.OuterSlot,FractureMesh.InteriorSlot]){
                if(FragmentMeshBuilder.Build(Asset,Mesh.Fragment,Slot) is not { }Part){ continue; }
                var MeshIndex=Renderer.AddMesh(Part);
                int MaterialIndex;
                if(Slot==FractureMesh.OuterSlot){ MaterialIndex=Materials.Outer; } else { MaterialIndex=Materials.Interior; }
                Made.Add(new StageSceneDataBuilder.AssetObject(MeshIndex,MaterialIndex,Matrix4x4.Identity));
            }
            Objects=[.. Made];
            this.FragmentObjects.Add((FullPath,Mesh.Fragment),Objects);
        }
        Roster.BindObjects(Source,in Transform,Objects,Renderer,Host,ref State);
    }

    private StageSceneDataBuilder.AssetObject[]FragmentParts(RenderRoster Roster,string ModelPath,int Fragment){
        if(!this.FragmentModels.TryGetValue(ModelPath,out var Nodes)){
            if(!Roster.TryGetCachedStaticAssetObjects(ModelPath,out var ModelObjects)){ return []; }
            Nodes=[.. ModelObjects.GroupBy(static Object=>Object.Node??string.Empty,StringComparer.Ordinal).OrderBy(static Group=>Group.Key,StringComparer.Ordinal).Select(static Group=>Group.ToArray())];
            this.FragmentModels.Add(ModelPath,Nodes);
        }
        if((uint)Fragment>=(uint)Nodes.Length){ return []; }
        return Nodes[Fragment];
    }

    private void BindFragmentModel(RenderRoster Roster,Entity Source,in Transform Transform,in FragmentMesh Mesh,string FullPath,RenderServer Renderer,EngineHost Host,ref State State){
        var ModelPath=ContentRoot.Resolve(Mesh.ModelPath!);
        if(!Roster.TryGetStaticAssetObjects(ModelPath,Renderer,Host,out _)){ return; }
        if(!PrefractureAssetCache.TryGet(FullPath,out var Asset,out var Error)){
            Roster.RecordAssetFailure(FullPath,Error);
            return;
        }
        var Parts=this.FragmentParts(Roster,ModelPath,Mesh.Fragment);
        if(Parts.Length==0||(uint)Mesh.Fragment>=(uint)Asset.Fragments.Count||!Asset.Fragments[Mesh.Fragment].LocalCenter.TryToSingle(out var Center)){
            var Key=$"{ModelPath}#{Mesh.Fragment}";
            if(!Roster.HasFailedAsset(Key)){ Roster.RecordAssetFailure(Key,$"The model '{ModelPath}' has no node for the fragment {Mesh.Fragment}."); }
            return;
        }
        // モデルの頂点は壊れる物の座標なので、破片の中心を原点に直す。
        var ToCenter=Matrix4x4.CreateTranslation(-Center);
        Roster.BindObjects(Source,in Transform,[.. Parts.Select(Part=>Part with { LocalTransform=Part.LocalTransform*ToCenter })],Renderer,Host,ref State);
    }

    internal void ApplyFragmentSurfaces(RenderRoster Roster,Entity Source,in FragmentMesh Mesh,SurfaceTextures Textures,RenderServer Renderer,EngineHost Host){
        var Key=(Mesh.ModelPath!,Mesh.Fragment,Mesh.Materials!);
        if(!this.FragmentPaths.TryGetValue(Key,out var Paths)){
            var Slots=Mesh.Materials!.Split(MeshMaterials.Separator);
            Paths=string.Join(MeshMaterials.Separator,this.FragmentParts(Roster,ContentRoot.Resolve(Mesh.ModelPath!),Mesh.Fragment).Select(Part=>Slots.ElementAtOrDefault(Part.Slot)??string.Empty));
            this.FragmentPaths.Add(Key,Paths);
        }
        Roster.ApplySurfaces(Source,Paths,Textures,Renderer,Host);
    }
}
/// <summary>破片のレンダラーメッシュ。破片のローカル座標系にある、単一マテリアルスロットのフラットシェーディング三角形。</summary>
internal static class FragmentMeshBuilder {
    /// <summary>
    /// <paramref name="Slot"/>に属する三角形。それぞれ独立した3頂点を持ち、外向き巻き順に基づくフラット法線、最初の辺に沿う接線、
    /// 隣り合う破片のテクスチャがつながるようソース座標系の位置を使ったボックス投影UVを含む。スロットに三角形がない場合はnull。
    /// </summary>
    internal static StageMeshCreateInfo?Build(PrefractureAsset Asset,int Fragment,byte Slot){
        var Mesh=Asset.Meshes[Fragment];
        var Center=Asset.Fragments[Fragment].LocalCenter;
        List<Vector3>Positions=[];
        List<Vector3>Normals=[];
        List<Vector4>Tangents=[];
        List<Vector2>Uvs=[];
        List<uint>Indices=[];
        for(var Triangle=0;Triangle<Mesh.Slots.Count;Triangle++){
            if(Mesh.Slots[Triangle]!=Slot){ continue; }
            var A=ToVector(Mesh.Vertices[Mesh.Indices[Triangle*3]]);
            var B=ToVector(Mesh.Vertices[Mesh.Indices[Triangle*3+1]]);
            var C=ToVector(Mesh.Vertices[Mesh.Indices[Triangle*3+2]]);
            var Normal=Vector3.Cross(B-A,C-A);
            if(Normal.LengthSquared()<=1e-20f){ continue; }
            Normal=Vector3.Normalize(Normal);
            var Edge=Vector3.Normalize(B-A);
            var Offset=ToVector(Center);
            foreach(var Point in (ReadOnlySpan<Vector3>)[A,B,C]){
                Indices.Add((uint)Positions.Count);
                Positions.Add(Point);
                Normals.Add(Normal);
                Tangents.Add(new Vector4(Edge,1f));
                Uvs.Add(BoxProjection(Point+Offset,Normal));
            }
        }
        if(Indices.Count==0){ return null; }
        return new StageMeshCreateInfo { Positions=Positions,Normals=Normals,Tangents=Tangents,Uvs=Uvs,Indices=Indices };
    }
    private static Vector3 ToVector(Logical.Vector3 Value){
        if(Value.TryToSingle(out var Result)){ return Result; }
        throw new OverflowException("A fragment vertex does not fit a float.");
    }
    private static Vector2 BoxProjection(Vector3 Point,Vector3 Normal){
        var Absolute=Vector3.Abs(Normal);
        if(Absolute.X>=Absolute.Y&&Absolute.X>=Absolute.Z){ return new Vector2(Point.Z,Point.Y); }
        if(Absolute.Y>=Absolute.Z){ return new Vector2(Point.X,Point.Z); }
        return new Vector2(Point.X,Point.Y);
    }
}
