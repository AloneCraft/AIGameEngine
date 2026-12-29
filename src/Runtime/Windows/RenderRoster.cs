using CSharpGameEngine.Rendering.Server;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Rendering.Pipeline;
using System.Numerics;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Physics;
namespace CSharpGameEngine.Runtime.Windows;
/// <summary>
/// ADR-0078/M0105：描画オブジェクトをEntityに追従させる。<see cref="LevelLoad"/>では引き続き、レベル読み込み時に存在するEntityからレンダラーを構築する。
/// その後はこれを使って、レンダラーのオブジェクトをワールド内のEntityと同期させる。<see cref="StaticMesh"/>または<see cref="PrimitiveMesh"/>を取得したEntity
///（新規生成、またはメッシュを持つ形状へ変更した場合）には描画オブジェクトを追加する。破棄された場合、またはメッシュを失った場合は描画を止める
///（Renderableラッパーが<see cref="Release"/>を呼び出す）。まだEntityに使われていないメッシュアセットは、最初にバインドされた際に読み込んでGPUへ送るため1フレームかかる。
/// 後から生成された<see cref="CSharpGameEngine.Runtime.Animation.SkeletalMesh"/>（M0107：再出現したキャラクター）には、アセットのスキニング済みメッシュと
/// マテリアルの独自コピーを作成し、レンダラーのスキニングパスへ追加する。最初の1回はGPU待ちが発生する。Entity破棄後はコピーをプールへ戻し、
/// 同じアセットを使う次のEntityで再利用するため、何度再出現させてもレンダラーが増え続けない。
/// 追従対象外の変更は、既に描画中のEntityに対する<see cref="StaticMesh.AssetPath"/>の変更。
/// </summary>
internal sealed partial class RenderRoster {
    private readonly Dictionary<string,StageSceneDataBuilder.AssetTemplate>StaticAssets;
    private readonly Dictionary<PrimitiveType,int>PrimitiveMeshes;
    private readonly Dictionary<PrimitiveType,StageMeshCreateInfo>PrimitiveShapes=[];
    private readonly Dictionary<(Vector4 Color,float Roughness,float Metallic,Vector3 Emissive),int>PrimitiveMaterials;
    private int DefaultPrimitiveMaterial;
    private readonly HashSet<Entity>Bound=[];
    private readonly Dictionary<int,StageMeshCreateInfo>EmissiveMeshes=[];
    /// <summary>
    /// 光る材質の番号と発光。番号は描画サーバーが返した値を使う。地形などは材質を直接足すので、並び順から番号を決めない。
    /// </summary>
    private readonly Dictionary<int,(Vector3 Nits,float LuminanceScale)>MaterialEmission=[];
    private readonly HashSet<string>FailedAssets=new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string>DiagnosticList=[];
    private readonly Dictionary<Entity,StageSceneDataBuilder.SkeletalInstance>SkeletalOwners=[];
    private readonly Dictionary<string,List<StageSceneDataBuilder.SkeletalInstance>>FreeSkeletal=new(StringComparer.OrdinalIgnoreCase);
    private bool ReportedHeadroom;
    private RenderRoster(StageSceneDataBuilder Scene){
        this.StaticAssets=new(Scene.StaticAssets,StringComparer.OrdinalIgnoreCase);
        this.PrimitiveMeshes=new(Scene.PrimitiveMeshIndices);
        this.DefaultPrimitiveMaterial=Scene.PrimitiveMaterialIndex;
        this.PrimitiveMaterials=new(Scene.PrimitiveMaterials);
        foreach(var (Type,MeshIndex) in Scene.PrimitiveMeshIndices){
            this.PrimitiveShapes.Add(Type,Scene.Meshes[MeshIndex]);
        }
        var MaterialIndex=0;
        foreach(var Material in Scene.Materials){
            this.NoteMaterial(MaterialIndex++,Material);
        }
        for(var Index=0;Index<Scene.Objects.Length;Index++){
            this.NoteEmissiveMesh(Scene.Objects[Index].MeshIndex,Scene.Objects[Index].MaterialIndex,Scene.Meshes[Scene.Objects[Index].MeshIndex]);
        }
        foreach(var Source in Scene.SourceEntities){
            this.Bound.Add(Source);
        }
        foreach(var Instance in Scene.SkeletalInstances){
            this.SkeletalOwners[Instance.Entity]=Instance;
        }
    }
    /// <summary>読み込み直後のレベルの登録一覧。<paramref name="Scene"/>がオブジェクト化したEntityはすべてバインド済みとして扱う。</summary>
    internal static RenderRoster FromScene(StageSceneDataBuilder Scene)=>new(Scene);
    /// <summary>Entityのバインド時に発生した問題（アセットの読み込み失敗、空き領域不足など）。ログとテスト用に1行ずつ記録する。</summary>
    internal IReadOnlyList<string>Diagnostics=>this.DiagnosticList;
    /// <summary>レンダラーの余裕がなく、追加できなかったオブジェクト数。</summary>
    internal int DroppedObjects { get;private set;}
    internal bool IsBound(Entity Source)=>this.Bound.Contains(Source);
    internal static (Vector3 Nits,float LuminanceScale)EmissionOf(in StageMaterialCreateInfo Material)=>(
        Material.EmissiveNits!=Vector3.Zero?Material.EmissiveNits:Material.EmissiveFactor*100f,
        Material.EmissiveTextureLuminanceScale);
    internal static bool IsEmissive(Vector3 Nits)=>Nits.X>0f||Nits.Y>0f||Nits.Z>0f;
    /// <summary>
    /// 発光メッシュが周囲も照らすかどうか（ライトパッチ）。<see cref="MeshEmissive"/>を持つメッシュ（ADR-0078/M0109。ブレーキライトのようにゲーム実行中に
    /// 発光の強さを変更するもの）は表面だけが光る。その発光はフレームごとに変化し、大きなメッシュの一部に過ぎないためである。
    /// </summary>
    internal static bool LightsTheScene(Entity Source,in CSharpGameEngine.Entities.World World)=>!World.TryGetComponent(Source,out MeshEmissive _);
    /// <summary>
    /// メッシュの形からライトパッチを作れるかどうか。スキンのあるメッシュ（キャラクター）は作らず、表面だけが光る。
    /// パッチはバインド姿勢の頂点から作るので、骨で動く体の形とずれ、そのうえ動くたびに全三角形から作り直すことになるためである
    /// （FirstPerson の Manny 2 体で 1 フレームが約 4 倍に延びた）。
    /// </summary>
    internal static bool HasLightPatchShape(in StageMeshCreateInfo Mesh)=>Mesh.Skin is null;
    /// <summary>Entityがまだ描画対象を持つかどうか。生存しており、メッシュコンポーネントがある。</summary>
    internal static bool IsDrawnSource(Entity Source,CSharpGameEngine.Entities.World World)=>
        World.IsAlive(Source)
        &&(World.TryGetComponent(Source,out StaticMesh _)
            ||World.TryGetComponent(Source,out PrimitiveMesh _)
            ||World.TryGetComponent(Source,out CSharpGameEngine.Runtime.Animation.SkeletalMesh _)
            ||World.TryGetComponent(Source,out FragmentMesh _)
            ||World.TryGetComponent(Source,out InstancedMesh _)
            ||World.TryGetComponent(Source,out PlacedMeshes _)
            ||World.TryGetComponent(Source,out WorldText _)
            ||World.TryGetComponent(Source,out SplineMesh _)
            ||World.TryGetComponent(Source,out BentMesh _)
            ||World.TryGetComponent(Source,out Hair _)
            ||World.TryGetComponent(Source,out Cloth _)
            ||World.TryGetComponent(Source,out WaterSurface _)
            ||World.TryGetComponent(Source,out WaterFlow _)
            ||World.TryGetComponent(Source,out Trail _)
            ||World.TryGetComponent(Source,out Sprite _)
            ||World.TryGetComponent(Source,out TileMap _)
            ||World.TryGetComponent(Source,out ProceduralMesh _)
            ||World.TryGetComponent(Source,out MovingMesh _)
            ||World.TryGetComponent(Source,out MovingModels _));
    private readonly Dictionary<Entity,int>GeneratedOwners=[];
    /// <summary>プラグインの部品から作った形。<see cref="IsDrawnSource"/> の一覧にはない部品なので、まだ付いているかを、渡された関数で調べる。</summary>
    private readonly Dictionary<Entity,Func<Entity,CSharpGameEngine.Entities.World,bool>>PluginOwners=[];
    internal bool IsDrawnByPlugin(Entity Source,CSharpGameEngine.Entities.World World)=>World.IsAlive(Source)&&this.PluginOwners.TryGetValue(Source,out var HasPart)&&HasPart(Source,World);
    /// <summary>描かなくなった、部品から作った形の番号。次に作る形で使い直す。</summary>
    private readonly Stack<int>FreeGenerated=[];
    /// <summary><see cref="SurfaceMaterial"/> を付けた Entity が使う材質。値を後から変えるので、ほかの Entity とは共有しない。消えた Entity の材質は使い回す。</summary>
    private readonly Dictionary<Entity,int>SurfaceOwners=[];
    private readonly Stack<int>FreeSurfaces=[];
    internal void SetSurface(Entity Source,StageMaterialCreateInfo Material,RenderServer Renderer){
        if(!this.SurfaceOwners.TryGetValue(Source,out var Index)&&!this.FreeSurfaces.TryPop(out Index)){
            this.SurfaceOwners.Add(Source,Renderer.AddMaterial(Material));
            return;
        }
        this.SurfaceOwners[Source]=Index;
        Renderer.SetMaterial(Index,Material);
    }
    internal void ApplySurface(Entity Source,RenderServer Renderer,EngineHost Host){
        if(!this.SurfaceOwners.TryGetValue(Source,out var Material)){ return; }
        foreach(var Object in Host.RenderObjectsOf(Source)){
            if(Renderer.ObjectMaterial(Object)!=Material){ Renderer.SetObjectMaterial(Object,Material); }
        }
    }
    /// <summary>材質の素材を、描画器の材質の番号に直した物。同じ素材は、いくつの物に使っても 1 つを共有する。</summary>
    private readonly Dictionary<string,(int Index,int CaptureVersion)>SharedSurfaces=new(StringComparer.Ordinal);
    private readonly Dictionary<string,string[]>SurfaceLists=new(StringComparer.Ordinal);
    /// <summary><see cref="PlacedMeshes"/> が 1 か所に置く部分の数。同じ部分の並びが、置いた数だけ繰り返される。</summary>
    private readonly Dictionary<Entity,int>PlacedParts=[];
    /// <summary>置いた物ごとの材質の値（<see cref="PlacedMeshes.ValuesPath"/>）。何番目の並びが、どの組の値を使うか。</summary>
    private readonly record struct PlacedValues(int[]Groups,string[]Values);
    private readonly Dictionary<Entity,PlacedValues>PlacedValuesOf=[];
    /// <summary><see cref="MeshMaterials"/> のとおりに、形の部分ごとの材質を替える。</summary>
    internal void ApplySurfaces(Entity Source,string Paths,SurfaceTextures Textures,RenderServer Renderer,EngineHost Host){
        string[]?Slots;
        if(Paths.Contains(MeshMaterials.Override)){
            // 値を毎フレーム変えることがあるので、並びを貯めない。
            if(!this.OwnLists.TryGetValue(Source,out var Own)||Own.Paths!=Paths){ this.OwnLists[Source]=Own=(Paths,Paths.Split(MeshMaterials.Separator)); }
            Slots=Own.Slots;
        } else if(!this.SurfaceLists.TryGetValue(Paths,out Slots)){ this.SurfaceLists.Add(Paths,Slots=Paths.Split(MeshMaterials.Separator)); }
        var Objects=Host.RenderObjectsOf(Source);
        if(!this.PlacedParts.TryGetValue(Source,out var Parts)){ Parts=Objects.Count; }
        var HasValues=this.PlacedValuesOf.TryGetValue(Source,out var Placed);
        for(var Index=0;Index<Objects.Count;Index++){
            var Part=Index%Parts;
            if(Part>=Slots.Length||Slots[Part].Length==0){ continue; }
            var Slot=Slots[Part];
            var Own=Part;
            if(HasValues&&Placed.Groups[Index/Parts] is var Group&&Placed.Values[Group].Length>0){
                Slot=MeshMaterials.With(Slot,Placed.Values[Group]);
                Own+=(Group+1)*Parts;
            }
            var Material=Slot.Contains(MeshMaterials.Override)?this.OwnSurface(Source,Own,Slot,Textures,Renderer):this.SharedSurface(Slot,Textures,Renderer);
            if(Material>=0&&Renderer.ObjectMaterial(Objects[Index])!=Material){ Renderer.SetObjectMaterial(Objects[Index],Material); }
        }
    }
    /// <summary>値を書き加えた部分だけが使う材質。消えた Entity の材質は使い回す。</summary>
    private readonly Dictionary<Entity,Dictionary<int,(int Index,string Shown,int CaptureVersion)>>OwnSurfaces=[];
    private readonly Dictionary<Entity,(string Paths,string[]Slots)>OwnLists=[];
    private int OwnSurface(Entity Source,int Part,string Slot,SurfaceTextures Textures,RenderServer Renderer){
        if(!this.OwnSurfaces.TryGetValue(Source,out var Parts)){ this.OwnSurfaces.Add(Source,Parts=[]); }
        var Found=Parts.TryGetValue(Part,out var Known);
        if(Found&&Known.Shown==Slot&&Known.CaptureVersion==Textures.CaptureVersion){ return Known.Index; }
        if(Textures.Slot(Slot) is not{ }Surface){ return -1; }
        var Index=Known.Index;
        var Material=Textures.ToStage(in Surface);
        if(!Found&&!this.FreeSurfaces.TryPop(out Index)){ Index=Renderer.AddMaterial(Material); } else { Renderer.SetMaterial(Index,Material); }
        Parts[Part]=(Index,Slot,Textures.CaptureVersion);
        return Index;
    }
    private int SharedSurface(string Path,SurfaceTextures Textures,RenderServer Renderer){
        var Found=this.SharedSurfaces.TryGetValue(Path,out var Known);
        if(Found&&(Known.Index<0||Known.CaptureVersion==Textures.CaptureVersion)){ return Known.Index; }
        var Index=-1;
        if(Textures.Surface(Path) is{ }Surface){
            if(!Found){
                Index=Renderer.AddMaterial(Textures.ToStage(in Surface));
            } else {
                Index=Known.Index;
                if(Textures.UsesCapture(in Surface)){ Renderer.SetMaterial(Index,Textures.ToStage(in Surface)); }
            }
        }
        this.SharedSurfaces[Path]=(Index,Textures.CaptureVersion);
        return Index;
    }
    /// <summary><see cref="SetGeneratedMesh"/> で作った形の、頂点だけを替える。索引と頂点の数は変えない。追加の値は、空なら前のまま。
    /// <paramref name="Earlier"/> と <paramref name="KeepsOrder"/> は、頂点の動きをぶれにするとき（<see cref="RenderServer.SetMeshVertices"/>）。</summary>
    internal bool SetGeneratedVertices(Entity Source,ReadOnlySpan<StageDynamicVertex>Vertices,RenderServer Renderer,ReadOnlySpan<StageVertexExtra>Extras=default,ReadOnlySpan<Vector3>Earlier=default,bool KeepsOrder=false){
        if(!this.GeneratedOwners.TryGetValue(Source,out var MeshIndex)){ return false; }
        Renderer.SetMeshVertices(MeshIndex,Vertices,Extras,Earlier,KeepsOrder);
        return true;
    }
    /// <summary>
    /// 部品の値から作った形（<see cref="WorldText"/>、<see cref="SplineMesh"/>）を Entity に割り当てる。2 回目からは形だけを差し替える。
    /// まだ描けないとき（カメラの前など）は false を返すので、次のフレームにもう一度呼ぶ。
    /// </summary>
    /// <param name="HasPart">プラグインの部品から作るときに渡す、その部品がまだ付いているかを調べる関数。外れたら、描くのをやめる。</param>
    internal bool SetGeneratedMesh(Entity Source,in Transform Transform,StageMeshCreateInfo Mesh,EngineHost Host,ref State State,Func<Entity,CSharpGameEngine.Entities.World,bool>?HasPart=null){
        if(Host.Renderer is not { } Renderer){ return false; }
        if(this.GeneratedOwners.TryGetValue(Source,out var MeshIndex)){
            Renderer.ReplaceMesh(MeshIndex,Mesh);
            return true;
        }
        // 別のメッシュの部品も付いている Entity は、先に割り当てた形だけを描く。
        if(this.Bound.Contains(Source)){ return true; }
        if(!State.World.TryGetComponent(Source,out PrimitiveMaterial Material)){ Material=new(); }
        if(!this.TryGetPrimitiveMaterial(Material,Renderer,out var MaterialIndex)){ return false; }
        if(this.FreeGenerated.TryPop(out MeshIndex)){ Renderer.ReplaceMesh(MeshIndex,Mesh); } else { MeshIndex=Renderer.AddMesh(Mesh); }
        this.BindObjects(Source,in Transform,[new StageSceneDataBuilder.AssetObject(MeshIndex,MaterialIndex,Matrix4x4.Identity)],Renderer,Host,ref State);
        if(!this.Bound.Contains(Source)){
            this.FreeGenerated.Push(MeshIndex);
            return false;
        }
        this.GeneratedOwners.Add(Source,MeshIndex);
        if(HasPart is not null){ this.PluginOwners[Source]=HasPart; }
        return true;
    }
    private readonly Dictionary<(string Path,int Fragment),StageSceneDataBuilder.AssetObject[]>FragmentObjects=new();
    private readonly Dictionary<(Vector3 Outer,Vector3 Interior),(int Outer,int Interior)>FragmentMaterials=new();
    /// <summary>
    /// ADR-0078/M0113：<see cref="FragmentMesh"/>を持つEntityにオブジェクトを割り当てる。破片の外側と切断面の三角形を2つのメッシュとして扱う
    ///（アセット内の各破片につき一度作成）。色の組ごとに単色マテリアルを2つ用意する。アセットを読み込めない場合は一度だけ報告し、描画しない。
    /// </summary>
    internal void BindFragmentMesh(Entity Source,in Transform Transform,in FragmentMesh Mesh,EngineHost Host,ref State State){
        if(this.Bound.Contains(Source)||Host.Renderer is not{ }Renderer){ return; }
        if(string.IsNullOrEmpty(Mesh.AssetPath)){ return; }
        var FullPath=ContentRoot.Resolve(Mesh.AssetPath);
        if(this.FailedAssets.Contains(FullPath)){ return; }
        if(!string.IsNullOrEmpty(Mesh.ModelPath)){
            this.BindFragmentModel(Source,in Transform,in Mesh,FullPath,Renderer,Host,ref State);
            return;
        }
        if(!this.FragmentObjects.TryGetValue((FullPath,Mesh.Fragment),out var Objects)){
            if(!PrefractureAssetCache.TryGet(FullPath,out var Asset,out var Error)){
                this.Fail(FullPath,Error);
                return;
            }
            if((uint)Mesh.Fragment>=(uint)Asset.Fragments.Count){
                var Key=$"{FullPath}#{Mesh.Fragment}";
                if(!this.FailedAssets.Contains(Key)){ this.Fail(Key,$"The prefracture asset '{FullPath}' has no fragment {Mesh.Fragment}."); }
                return;
            }
            if(!this.FragmentMaterials.TryGetValue((Mesh.OuterColor,Mesh.InteriorColor),out var Materials)){
                if(Renderer.FreeMaterialSlots<2){
                    this.Fail(FullPath,"The renderer has no room for the materials of a fragment.");
                    return;
                }
                StageMaterialCreateInfo Outer=new(){ BaseColorFactor=new Vector4(Mesh.OuterColor,1f),RoughnessFactor=0.8f,MetallicFactor=0f };
                StageMaterialCreateInfo Interior=new(){ BaseColorFactor=new Vector4(Mesh.InteriorColor,1f),RoughnessFactor=0.95f,MetallicFactor=0f };
                Materials=(Renderer.AddMaterial(Outer),Renderer.AddMaterial(Interior));
                this.NoteMaterial(Materials.Outer,Outer);
                this.NoteMaterial(Materials.Interior,Interior);
                this.FragmentMaterials.Add((Mesh.OuterColor,Mesh.InteriorColor),Materials);
            }
            List<StageSceneDataBuilder.AssetObject>Made=[];
            foreach(var Slot in (ReadOnlySpan<byte>)[FractureMesh.OuterSlot,FractureMesh.InteriorSlot]){
                if(FragmentMeshBuilder.Build(Asset,Mesh.Fragment,Slot) is not { }Part){ continue; }
                var MeshIndex=Renderer.AddMesh(Part);
                Made.Add(new StageSceneDataBuilder.AssetObject(MeshIndex,Slot==FractureMesh.OuterSlot?Materials.Outer:Materials.Interior,Matrix4x4.Identity));
            }
            Objects=[.. Made];
            this.FragmentObjects.Add((FullPath,Mesh.Fragment),Objects);
        }
        this.BindObjects(Source,in Transform,Objects,Renderer,Host,ref State);
    }
    /// <summary>モデルの、破片ごとの部分。形を持つノードを名前の順に並べた物。</summary>
    private readonly Dictionary<string,StageSceneDataBuilder.AssetObject[][]>FragmentModels=new(StringComparer.Ordinal);
    private StageSceneDataBuilder.AssetObject[]FragmentParts(string ModelPath,int Fragment){
        if(!this.FragmentModels.TryGetValue(ModelPath,out var Nodes)){
            if(!this.StaticAssets.TryGetValue(ModelPath,out var Model)){ return []; }
            Nodes=[.. Model.Objects.GroupBy(static Object=>Object.Node??string.Empty,StringComparer.Ordinal).OrderBy(static Group=>Group.Key,StringComparer.Ordinal).Select(static Group=>Group.ToArray())];
            this.FragmentModels.Add(ModelPath,Nodes);
        }
        if((uint)Fragment>=(uint)Nodes.Length){ return []; }
        return Nodes[Fragment];
    }
    private void BindFragmentModel(Entity Source,in Transform Transform,in FragmentMesh Mesh,string FullPath,RenderServer Renderer,EngineHost Host,ref State State){
        var ModelPath=ContentRoot.Resolve(Mesh.ModelPath!);
        if(!this.TryGetStaticAsset(ModelPath,Renderer,Host,out _)){ return; }
        if(!PrefractureAssetCache.TryGet(FullPath,out var Asset,out var Error)){
            this.Fail(FullPath,Error);
            return;
        }
        var Parts=this.FragmentParts(ModelPath,Mesh.Fragment);
        if(Parts.Length==0||(uint)Mesh.Fragment>=(uint)Asset.Fragments.Count||!Asset.Fragments[Mesh.Fragment].LocalCenter.TryToSingle(out var Center)){
            var Key=$"{ModelPath}#{Mesh.Fragment}";
            if(!this.FailedAssets.Contains(Key)){ this.Fail(Key,$"The model '{ModelPath}' has no node for the fragment {Mesh.Fragment}."); }
            return;
        }
        // モデルの頂点は壊れる物の座標なので、破片の中心を原点に直す。
        var ToCenter=Matrix4x4.CreateTranslation(-Center);
        this.BindObjects(Source,in Transform,[.. Parts.Select(Part=>Part with { LocalTransform=Part.LocalTransform*ToCenter })],Renderer,Host,ref State);
    }
    private readonly Dictionary<(string Model,int Fragment,string Materials),string>FragmentPaths=[];
    internal void ApplyFragmentSurfaces(Entity Source,in FragmentMesh Mesh,SurfaceTextures Textures,RenderServer Renderer,EngineHost Host){
        var Key=(Mesh.ModelPath!,Mesh.Fragment,Mesh.Materials!);
        if(!this.FragmentPaths.TryGetValue(Key,out var Paths)){
            var Slots=Mesh.Materials!.Split(MeshMaterials.Separator);
            Paths=string.Join(MeshMaterials.Separator,this.FragmentParts(ContentRoot.Resolve(Mesh.ModelPath!),Mesh.Fragment).Select(Part=>Slots.ElementAtOrDefault(Part.Slot)??string.Empty));
            this.FragmentPaths.Add(Key,Paths);
        }
        this.ApplySurfaces(Source,Paths,Textures,Renderer,Host);
    }
    private void NoteMaterial(int MaterialIndex,in StageMaterialCreateInfo Material){
        var Emission=EmissionOf(Material);
        if(IsEmissive(Emission.Nits)){ this.MaterialEmission[MaterialIndex]=Emission; }
    }
    private void NoteEmissiveMesh(int MeshIndex,int MaterialIndex,StageMeshCreateInfo Mesh){
        if(this.MaterialEmission.ContainsKey(MaterialIndex)&&HasLightPatchShape(Mesh)){
            this.EmissiveMeshes.TryAdd(MeshIndex,Mesh);
        }
    }
    /// <summary>毎フレーム、発光オブジェクトのライトパッチを送信するラッパー。読み込み時と後からオブジェクトをバインドするたびに作成する。</summary>
    internal static EmissiveMeshLighting NewEmissiveLighting(Entity Source,int ObjectIndex,StageMeshCreateInfo Mesh,(Vector3 Nits,float LuminanceScale)Emission,
        Matrix4x4 MeshLocalTransform,Matrix4x4 CameraRelativeWorld,FixedTransformResolveStatus ResolveStatus)=>new(){
        Mesh=Mesh,
        EmissiveNits=Emission.Nits,
        EmissiveTextureLuminanceScale=Emission.LuminanceScale,
        SourceEntity=Source,
        HasSourceEntity=true,
        ObjectIndex=ObjectIndex,
        MeshLocalTransform=MeshLocalTransform,
        LastCameraRelativeWorld=CameraRelativeWorld,
        RangeMeters=20f,
        CastsShadows=true,
        ShadowPriority=0,
        ShadowBiasMeters=0.005f,
        HasLastCameraRelativeWorld=true,
        LastTransformStatus=FixedTransformStatus.Success,
        LastWorldResolveStatus=ResolveStatus,
    };
    internal void BindStaticMesh(Entity Source,in Transform Transform,in StaticMesh Mesh,EngineHost Host,ref State State){
        if(this.Bound.Contains(Source)||Host.Renderer is not{ }Renderer){ return; }
        if(string.IsNullOrEmpty(Mesh.AssetPath)){
            this.Fail(string.Empty,$"A StaticMesh on {Source} names no asset.");
            return;
        }
        var FullPath=ContentRoot.Resolve(Mesh.AssetPath);
        if(!this.TryGetStaticAsset(FullPath,Renderer,Host,out var Asset)){ return; }
        this.BindObjects(Source,in Transform,Asset.Objects,Renderer,Host,ref State);
    }
    /// <summary>1 つの頂点バッファにまとめて描く大きさの上限。これを超える形は、物体を 1 つずつ足して、同じ形を共有する。</summary>
    private const long PlacedVertexLimit=1_000_000;
    /// <summary>
    /// これより大きい物（囲む球の半径、m）を含む並びは、まとめて描かない。まとめた形は距離場を持てず、光の跳ね返りにも、光をさえぎる物にもならないため。
    /// 小さな物は、もともと距離場の升目より細かく、間接光にほとんど効かない。
    /// </summary>
    private const float PlacedMergeRadius=0.5f;
    private static bool IsSmall(StageMeshInstance[]Places,StageSceneDataBuilder.AssetObject[]Parts,RenderServer Renderer){
        var Size=0f;
        foreach(var Part in Parts){
            foreach(var Position in Renderer.MeshSource(Part.MeshIndex).Positions){ Size=Math.Max(Size,Position.LengthSquared()); }
        }
        var Scale=Places.Max(static Place=>Math.Max(MathF.Abs(Place.Scale.X),Math.Max(MathF.Abs(Place.Scale.Y),MathF.Abs(Place.Scale.Z))));
        return MathF.Sqrt(Size)*Scale<=PlacedMergeRadius;
    }
    private readonly Dictionary<(string Asset,string Placements,string Values),(StageSceneDataBuilder.AssetObject[]Objects,PlacedValues Values)>PlacedObjects=new();
    internal void BindPlacedMeshes(Entity Source,in Transform Transform,in PlacedMeshes Mesh,EngineHost Host,ref State State){
        if(this.Bound.Contains(Source)||Host.Renderer is not{ }Renderer){ return; }
        var Key=(Mesh.AssetPath??"",Mesh.PlacementsPath??"",Mesh.ValuesPath??"");
        if(!this.PlacedObjects.TryGetValue(Key,out var Made)){
            Made=this.LoadPlacedMeshes(Key.Item1,Key.Item2,Key.Item3,Renderer,Host);
            this.PlacedObjects.Add(Key,Made);
        }
        if(Made.Objects.Length==0){ return; }
        this.BindObjects(Source,in Transform,Made.Objects,Renderer,Host,ref State);
        if(!this.Bound.Contains(Source)){ return; }
        this.PlacedParts[Source]=this.StaticAssets.TryGetValue(ContentRoot.Resolve(Key.Item1),out var Asset)?Asset.Objects.Length:Made.Objects.Length;
        if(Made.Values.Values is not null){ this.PlacedValuesOf[Source]=Made.Values; }
    }
    private (StageSceneDataBuilder.AssetObject[],PlacedValues)LoadPlacedMeshes(string AssetPath,string PlacementsPath,string ValuesPath,RenderServer Renderer,EngineHost Host){
        if(AssetPath.Length==0||PlacementsPath.Length==0){
            this.DiagnosticList.Add("A PlacedMeshes component needs both an asset and a placement file.");
            return ([],default);
        }
        StageMeshInstance[]Places;
        string[]?Values=null;
        try {
            Places=PlacedMeshes.Read(GameFiles.Read(PlacementsPath)??throw new FileNotFoundException("The file was not found."));
            if(ValuesPath.Length>0){ Values=PlacedMeshes.ReadValues(GameFiles.Read(ValuesPath)??throw new FileNotFoundException($"The value file '{ValuesPath}' was not found."),Places.Length); }
        } catch(Exception Error) when(Error is InvalidDataException or IOException or UnauthorizedAccessException){
            this.DiagnosticList.Add($"The placement file '{PlacementsPath}' could not be read: {Error.Message}");
            return ([],default);
        }
        if(Places.Length==0||!this.TryGetStaticAsset(ContentRoot.Resolve(AssetPath),Renderer,Host,out var Asset)){ return ([],default); }
        if(Values is null){ return (this.PlaceObjects(Places,Asset.Objects,Renderer),default); }
        // 材質の値が同じ物をまとめる。まとめた数だけ描く回数が増えるので、1 つずつには分けない。
        var Groups=Places.Zip(Values).GroupBy(static Pair=>Pair.Second,static Pair=>Pair.First,StringComparer.Ordinal).ToArray();
        List<StageSceneDataBuilder.AssetObject>Objects=[];
        List<int>GroupOf=[];
        for(var Group=0;Group<Groups.Length;Group++){
            var Made=this.PlaceObjects([.. Groups[Group]],Asset.Objects,Renderer);
            Objects.AddRange(Made);
            GroupOf.AddRange(Enumerable.Repeat(Group,Made.Length/Asset.Objects.Length));
        }
        return ([.. Objects],new([.. GroupOf],[.. Groups.Select(static Group=>Group.Key)]));
    }
    private StageSceneDataBuilder.AssetObject[]PlaceObjects(StageMeshInstance[]Places,StageSceneDataBuilder.AssetObject[]Parts,RenderServer Renderer){
        var Vertices=Parts.Sum(Object=>(long)Renderer.MeshSource(Object.MeshIndex).Positions.Count);
        if(Vertices*Places.Length<=PlacedVertexLimit&&Places.Length<=StageInstancingCreateInfo.InstanceLimit&&Parts.All(static Object=>Object.LocalTransform.IsIdentity)
            &&IsSmall(Places,Parts,Renderer)){
            return [.. Parts.Select(Object=>{
                var Whole=Renderer.AddMesh(Renderer.MeshSource(Object.MeshIndex) with { VirtualGeometry=null,DistanceField=null,Morphs=null,Instancing=new StageInstancingCreateInfo { MaximumInstances=Places.Length } });
                Renderer.SetMeshInstances(Whole,Places);
                return new StageSceneDataBuilder.AssetObject(Whole,Object.MaterialIndex,Matrix4x4.Identity);
            })];
        }
        return [.. Places.SelectMany(Place=>{
            var Local=Matrix4x4.CreateScale(Place.Scale)*Matrix4x4.CreateFromQuaternion(Place.Rotation)*Matrix4x4.CreateTranslation(Place.Position);
            return Parts.Select(Object=>Object with { LocalTransform=Object.LocalTransform*Local });
        })];
    }
    /// <summary><see cref="MovingModels"/> が描く、部分ごとのメッシュ。描かなくなった物は、同じ模型の次の群れが使い直す。</summary>
    private readonly Dictionary<Entity,(ModelCrowd Crowd,StageSceneDataBuilder.AssetObject[]Parts)>CrowdOwners=[];
    private readonly Dictionary<(string Path,int Capacity,bool HasPieces),Stack<StageSceneDataBuilder.AssetObject[]>>FreeCrowds=[];
    /// <summary>群れの置き方を次のフレームから替える。まだ描けないときと、模型が読めないときは false。</summary>
    internal bool SetCrowd(Entity Source,in Transform Transform,ModelCrowd Crowd,EngineHost Host,ref State State){
        if(Host.Renderer is not{ }Renderer){ return false; }
        if(!this.CrowdOwners.TryGetValue(Source,out var Owned)){
            if(this.Bound.Contains(Source)||!this.TryGetStaticAsset(ContentRoot.Resolve(Crowd.AssetPath),Renderer,Host,out var Asset)){ return false; }
            if(this.FreeCrowds.TryGetValue(CrowdKey(Crowd),out var Free)&&Free.TryPop(out var Parts)){ Owned=(Crowd,Parts); } else {
                Owned=(Crowd,[.. Asset.Objects.Select(Object=>new StageSceneDataBuilder.AssetObject(Renderer.AddMesh(CrowdMesh(Renderer.MeshSource(Object.MeshIndex),Object.LocalTransform,Crowd)),Object.MaterialIndex,Matrix4x4.Identity))]);
            }
            this.BindObjects(Source,in Transform,Owned.Parts,Renderer,Host,ref State);
            if(!this.Bound.Contains(Source)){
                this.KeepCrowd(Owned.Crowd,Owned.Parts);
                return false;
            }
            this.CrowdOwners.Add(Source,Owned);
        }else if(!ReferenceEquals(Owned.Crowd,Crowd)){
            if(CrowdKey(Owned.Crowd)!=CrowdKey(Crowd)){ throw new InvalidOperationException("The crowd of an entity can only be exchanged for one of the same model and size."); }
            this.CrowdOwners[Source]=Owned=(Crowd,Owned.Parts);
        }
        var Pieces=Span<StageMeshPiece>.Empty;
        if(Crowd.HasPieces){ Pieces=Crowd.Pieces.AsSpan(0,Crowd.Count); }
        foreach(var Part in Owned.Parts){ Renderer.SetMeshInstances(Part.MeshIndex,Crowd.Instances.AsSpan(0,Crowd.Count),Pieces); }
        return true;
    }
    private static (string,int,bool)CrowdKey(ModelCrowd Crowd)=>(Crowd.AssetPath,Crowd.Instances.Length,Crowd.HasPieces);
    private void KeepCrowd(ModelCrowd Crowd,StageSceneDataBuilder.AssetObject[]Parts){
        if(!this.FreeCrowds.TryGetValue(CrowdKey(Crowd),out var Free)){ this.FreeCrowds.Add(CrowdKey(Crowd),Free=[]); }
        Free.Push(Parts);
    }
    /// <summary>群れにする 1 部分。模型の中での置き方は、頂点へ入れておく。</summary>
    private static StageMeshCreateInfo CrowdMesh(StageMeshCreateInfo Mesh,Matrix4x4 Local,ModelCrowd Crowd){
        Mesh=Mesh with { VirtualGeometry=null,DistanceField=null,Morphs=null,Instancing=new(){ MaximumInstances=Crowd.Instances.Length,HasPieces=Crowd.HasPieces } };
        if(Local.IsIdentity){ return Mesh; }
        if(!Matrix4x4.Invert(Local,out var Inverse)){ Inverse=Matrix4x4.Identity; }
        var ForNormals=Matrix4x4.Transpose(Inverse);
        static Vector3 Unit(Vector3 Value,Vector3 Other){
            if(Value.LengthSquared() is >1e-20f and var Squared){ return Value/MathF.Sqrt(Squared); }
            return Other;
        }
        var Flip=1f;
        var Indices=Mesh.Indices;
        if(Local.GetDeterminant()<0f){
            Flip=-1f;
            Indices=[.. Mesh.Indices.Chunk(3).SelectMany(static Corner=>new[]{ Corner[0],Corner[2],Corner[1] })];
        }
        return Mesh with {
            Positions=[.. Mesh.Positions.Select(Value=>Vector3.Transform(Value,Local))],
            Normals=[.. Mesh.Normals.Select(Value=>Unit(Vector3.TransformNormal(Value,ForNormals),Value))],
            Tangents=[.. Mesh.Tangents.Select(Value=>new Vector4(Unit(Vector3.TransformNormal(new(Value.X,Value.Y,Value.Z),Local),new(Value.X,Value.Y,Value.Z)),Value.W*Flip))],
            Indices=Indices,
        };
    }
    /// <summary>まとめて描くメッシュと、その材質をレンダラーへ足す（<see cref="InstancedMeshes.Add"/>）。</summary>
    internal (int Mesh,int Material)AddInstancedMesh(StageMeshCreateInfo Mesh,StageMaterialCreateInfo Material,RenderServer Renderer,EngineHost Host){
        if(Renderer.FreeMaterialSlots<1){
            throw new InvalidOperationException("The renderer has no room for the material of an instanced mesh.");
        }
        var MeshIndex=Renderer.AddMesh(Mesh);
        var MaterialIndex=Renderer.AddMaterial(Material);
        this.NoteMaterial(MaterialIndex,Material);
        Host.AppendWorldGridMaterials(MaterialIndex,[Material]);
        return (MeshIndex,MaterialIndex);
    }
    internal void BindInstancedMesh(Entity Source,in Transform Transform,int MeshIndex,int MaterialIndex,EngineHost Host,ref State State){
        if(this.Bound.Contains(Source)||Host.Renderer is not{ }Renderer){ return; }
        this.BindObjects(Source,in Transform,[new StageSceneDataBuilder.AssetObject(MeshIndex,MaterialIndex,Matrix4x4.Identity)],Renderer,Host,ref State);
    }
    internal void BindPrimitiveMesh(Entity Source,in Transform Transform,in PrimitiveMesh Mesh,EngineHost Host,ref State State){
        if(this.Bound.Contains(Source)||Host.Renderer is not{ }Renderer){ return; }
        if(!this.TryGetPrimitive(Mesh.Type,Renderer,out var MeshIndex,out var MaterialIndex)){ return; }
        if(State.World.TryGetComponent(Source,out PrimitiveMaterial Custom)){
            if(!this.TryGetPrimitiveMaterial(Custom,Renderer,out MaterialIndex)){ return; }
            this.NoteEmissiveMesh(MeshIndex,MaterialIndex,this.PrimitiveShapes[Mesh.Type]);
        }
        this.BindObjects(Source,in Transform,[new StageSceneDataBuilder.AssetObject(MeshIndex,MaterialIndex,Matrix4x4.Identity)],Renderer,Host,ref State);
    }
    /// <summary>
    /// <see cref="CSharpGameEngine.Runtime.Animation.SkeletalMesh"/>を持ち、まだ描画されていないEntityにレンダラーオブジェクトを割り当てる（M0107）。
    /// 過去に同じアセットのEntityが返却したメッシュ／マテリアルのコピーを使うか、新しいコピーを作ってレンダラーへ追加する。
    /// </summary>
    internal void BindSkeletalMesh(Entity Source,in Transform Transform,in CSharpGameEngine.Runtime.Animation.SkeletalMesh Mesh,EngineHost Host,ref State State){
        if(this.Bound.Contains(Source)||Host.Renderer is not{ }Renderer){ return; }
        if(string.IsNullOrEmpty(Mesh.AssetPath)){
            // フレームごとではなく、Entityごとに一度だけ通知する。
            var NoAsset=$"skeletal-without-asset:{Source}";
            if(!this.FailedAssets.Contains(NoAsset)){
                this.Fail(NoAsset,$"A SkeletalMesh on {Source} names no asset.");
            }
            return;
        }
        var FullPath=CSharpGameEngine.Runtime.Animation.SkeletalAssetCache.ResolvePath(Mesh.AssetPath);
        if(this.FailedAssets.Contains(FullPath)){ return; }
        var Reused=this.FreeSkeletal.TryGetValue(FullPath,out var Pool)&&Pool.Count>0;
        StageSceneDataBuilder.SkeletalInstance?Instance;
        if(Reused){
            Instance=Pool![^1];
            Pool.RemoveAt(Pool.Count-1);
        } else {
            Instance=this.AddSkeletalInstance(FullPath,Mesh.AssetPath,Renderer,Host);
            if(Instance is null){ return; }
        }
        this.BindObjects(Source,in Transform,Instance.Template.Objects,Renderer,Host,ref State);
        if(!this.Bound.Contains(Source)){
            // まだ描画場所がない、または空きがない場合は、次の試行までコピーを保留する。
            if(!this.FreeSkeletal.TryGetValue(FullPath,out Pool)){
                this.FreeSkeletal[FullPath]=Pool=[];
            }
            Pool.Add(Instance);
            return;
        }
        this.SkeletalOwners[Source]=Instance with { Entity=Source };
        Host.RegisterSkinnedMeshes(Source,Instance.SkinnedMeshIndices);
        if(Reused){
            // コピーには前の所有者の姿勢が残っているため、アニメーターが書き込むまではバインド姿勢から新しいEntityを開始する。
            var Identity=Enumerable.Repeat(Matrix4x4.Identity,CSharpGameEngine.Runtime.Animation.SkeletalAssetCache.Skeleton(Mesh.AssetPath).JointCount).ToArray();
            foreach(var MeshIndex in Instance.SkinnedMeshIndices){
                Renderer.SetSkinPalette(MeshIndex,Identity);
            }
        }
    }
    /// <summary>スケルタルアセットのメッシュとマテリアルを新しくコピーしてレンダラーへ追加する。読み込めない場合、または領域に収まらない場合は診断とともにnull。</summary>
    private StageSceneDataBuilder.SkeletalInstance?AddSkeletalInstance(string FullPath,string AssetPath,RenderServer Renderer,EngineHost Host){
        List<StageMeshCreateInfo>Meshes=[];
        List<StageMaterialCreateInfo>Materials=[];
        StageSceneDataBuilder.AssetTemplate Template;
        int[]Skinned;
        try {
            (Template,Skinned)=StageSceneDataBuilder.LoadSkeletalAsset(AssetPath,Meshes,Materials);
        } catch(Exception Error) when(Error is InvalidOperationException or InvalidDataException or IOException or ArgumentException or UnauthorizedAccessException){
            this.Fail(FullPath,Error.Message);
            return null;
        }
        if(Renderer.FreeMaterialSlots<Materials.Count){
            this.Fail(FullPath,$"The renderer has no room for the {Materials.Count} materials of '{FullPath}'.");
            return null;
        }
        var MeshBase=Renderer.MeshCount;
        var MaterialBase=Renderer.MaterialCount;
        foreach(var Mesh in Meshes){
            Renderer.AddMesh(Mesh);
        }
        foreach(var Material in Materials){
            this.NoteMaterial(Renderer.AddMaterial(Material),Material);
        }
        Host.AppendWorldGridMaterials(MaterialBase,Materials);
        var Objects=Template.Objects.Select(Object=>new StageSceneDataBuilder.AssetObject(MeshBase+Object.MeshIndex,MaterialBase+Object.MaterialIndex,Object.LocalTransform)).ToArray();
        foreach(var Object in Template.Objects){
            this.NoteEmissiveMesh(MeshBase+Object.MeshIndex,MaterialBase+Object.MaterialIndex,Meshes[Object.MeshIndex]);
        }
        return new StageSceneDataBuilder.SkeletalInstance(default,FullPath,new StageSceneDataBuilder.AssetTemplate(Objects),[.. Skinned.Select(Index=>MeshBase+Index)]);
    }
    /// <summary><paramref name="Source"/>のオブジェクト1つの描画を停止する。後からEntityにメッシュが追加された場合は、再びバインドできる。</summary>
    internal void Release(Entity Source,int ObjectIndex,EngineHost Host){
        if(ObjectIndex>=0&&Host.Renderer is{ } Renderer){
            Renderer.RemoveObject(ObjectIndex);
        }
        Host.UnregisterRenderObject(Source,ObjectIndex);
        this.Bound.Remove(Source);
        this.PlacedParts.Remove(Source);
        this.PlacedValuesOf.Remove(Source);
        if(this.GeneratedOwners.Remove(Source,out var Generated)){ this.FreeGenerated.Push(Generated); }
        this.PluginOwners.Remove(Source);
        if(this.CrowdOwners.Remove(Source,out var Crowd)){ this.KeepCrowd(Crowd.Crowd,Crowd.Parts); }
        this.ReleaseBentMesh(Source);
        if(!Host.HasRenderObjects(Source)&&this.OwnSurfaces.Remove(Source,out var Parts)){
            foreach(var (Index,_,_) in Parts.Values){ this.FreeSurfaces.Push(Index); }
            this.OwnLists.Remove(Source);
        }
        if(!Host.HasRenderObjects(Source)&&this.SurfaceOwners.Remove(Source,out var Surface)){ this.FreeSurfaces.Push(Surface); }
        if(this.SkeletalOwners.TryGetValue(Source,out var Owner)&&!Host.HasRenderObjects(Source)){
            // スケルタルEntityの最後のオブジェクトを破棄する。メッシュとマテリアルは次の同アセットEntity用に保持する。
            this.SkeletalOwners.Remove(Source);
            Host.UnregisterSkinnedMeshes(Source);
            if(!this.FreeSkeletal.TryGetValue(Owner.FullPath,out var Pool)){
                this.FreeSkeletal[Owner.FullPath]=Pool=[];
            }
            Pool.Add(Owner);
        }
    }
    private void BindObjects(Entity Source,in Transform Transform,ReadOnlySpan<StageSceneDataBuilder.AssetObject>Objects,RenderServer Renderer,EngineHost Host,ref State State){
        // 描画領域がないとオブジェクトはカメラ位置に描画されてしまうため、次のフレームにEntityを再試行する。
        if(RuntimeWorldTransform.TryGetCameraRelativeMatrix(Source,State.World,Host,out var CameraRelative,out var ResolveStatus)!=FixedTransformStatus.Success){ return; }
        var Added=0;
        foreach(var Object in Objects){
            var Index=Renderer.AddObject(Object.MeshIndex,Object.MaterialIndex);
            if(Index<0){
                this.DroppedObjects++;
                if(!this.ReportedHeadroom){
                    this.ReportedHeadroom=true;
                    this.DiagnosticList.Add("The renderer has no room for more objects added after the level loaded; the rest are not drawn.");
                }
                continue;
            }
            Renderer.SetObjectTransform(Index,Object.LocalTransform*CameraRelative);
            Host.RegisterRenderObject(Source,Index);
            State.World.CreateDeferred(Transform,new Renderable {
                ObjectIndex=Index,
                SourceEntity=Source,
                HasSourceEntity=true,
                MeshLocalTransform=Object.LocalTransform,
                HasMeshLocalTransform=true,
                LastCameraRelativeWorld=CameraRelative,
                HasLastCameraRelativeWorld=true,
                LastTransformStatus=FixedTransformStatus.Success,
                LastWorldResolveStatus=ResolveStatus,
            });
            if(this.MaterialEmission.TryGetValue(Object.MaterialIndex,out var Emission)&&LightsTheScene(Source,State.World)&&this.EmissiveMeshes.TryGetValue(Object.MeshIndex,out var EmissiveMesh)){
                State.World.CreateDeferred(Transform,NewEmissiveLighting(Source,Index,EmissiveMesh,Emission,Object.LocalTransform,CameraRelative,ResolveStatus));
            }
            Added++;
        }
        if(Added>0){ this.Bound.Add(Source); }
    }
    private bool TryGetStaticAsset(string FullPath,RenderServer Renderer,EngineHost Host,out StageSceneDataBuilder.AssetTemplate Asset){
        if(this.StaticAssets.TryGetValue(FullPath,out Asset!)){ return true; }
        if(this.FailedAssets.Contains(FullPath)){ return false; }
        List<StageMeshCreateInfo>Meshes=[];
        List<StageMaterialCreateInfo>Materials=[];
        StageSceneDataBuilder.AssetTemplate Loaded;
        try {
            Loaded=StageSceneDataBuilder.LoadAsset(FullPath,Meshes,Materials);
        } catch(Exception Error) when(Error is InvalidOperationException or InvalidDataException or IOException){
            this.Fail(FullPath,Error.Message);
            return false;
        }
        if(Meshes.Any(Mesh=>Mesh.Skin is not null)){
            this.Fail(FullPath,$"The StaticMesh '{FullPath}' has a skinned mesh, which cannot be added after the level loaded.");
            return false;
        }
        if(Renderer.FreeMaterialSlots<Materials.Count){
            this.Fail(FullPath,$"The renderer has no room for the {Materials.Count} materials of '{FullPath}'.");
            return false;
        }
        var MeshBase=Renderer.MeshCount;
        var MaterialBase=Renderer.MaterialCount;
        foreach(var Mesh in Meshes){
            Renderer.AddMesh(Mesh);
        }
        foreach(var Material in Materials){
            this.NoteMaterial(Renderer.AddMaterial(Material),Material);
        }
        Host.AppendWorldGridMaterials(MaterialBase,Materials);
        Asset=new StageSceneDataBuilder.AssetTemplate([.. Loaded.Objects.Select(Object=>Object with { MeshIndex=MeshBase+Object.MeshIndex,MaterialIndex=MaterialBase+Object.MaterialIndex })]);
        foreach(var Object in Loaded.Objects){
            this.NoteEmissiveMesh(MeshBase+Object.MeshIndex,MaterialBase+Object.MaterialIndex,Meshes[Object.MeshIndex]);
        }
        this.StaticAssets.Add(FullPath,Asset);
        return true;
    }
    private bool TryGetPrimitive(PrimitiveType Type,RenderServer Renderer,out int MeshIndex,out int MaterialIndex){
        MaterialIndex=this.DefaultPrimitiveMaterial;
        if(this.PrimitiveMeshes.TryGetValue(Type,out MeshIndex)&&MaterialIndex>=0){ return true; }
        var Key="primitive:"+Type;
        if(this.FailedAssets.Contains(Key)){ return false; }
        if(!Enum.IsDefined(Type)){
            this.Fail(Key,$"The PrimitiveMesh type {(int)Type} is not a known primitive.");
            return false;
        }
        var (Meshes,Materials,_)=PrimitiveRoster.Build([Type],0,0);
        if(MaterialIndex<0){
            if(Renderer.FreeMaterialSlots<1){
                this.Fail(Key,"The renderer has no room for the primitive material.");
                return false;
            }
            MaterialIndex=Renderer.AddMaterial(Materials[0]);
            this.DefaultPrimitiveMaterial=MaterialIndex;
            this.NoteMaterial(MaterialIndex,Materials[0]);
        }
        MeshIndex=Renderer.AddMesh(Meshes[0]);
        this.PrimitiveMeshes.Add(Type,MeshIndex);
        this.PrimitiveShapes.Add(Type,Meshes[0]);
        return true;
    }
    /// <summary>同じ値の材質は 1 つを共有する。空きが無ければ一度だけ報告し、描画しない。</summary>
    private bool TryGetPrimitiveMaterial(in PrimitiveMaterial Custom,RenderServer Renderer,out int MaterialIndex){
        var Material=Custom.ToStage();
        var Key=PrimitiveMaterial.KeyOf(Material);
        if(this.PrimitiveMaterials.TryGetValue(Key,out MaterialIndex)){ return true; }
        if(Renderer.FreeMaterialSlots<1){
            const string Full="primitive-material";
            if(!this.FailedAssets.Contains(Full)){ this.Fail(Full,"The renderer has no room for the material of a primitive."); }
            return false;
        }
        MaterialIndex=Renderer.AddMaterial(Material);
        this.NoteMaterial(MaterialIndex,Material);
        this.PrimitiveMaterials.Add(Key,MaterialIndex);
        return true;
    }
    private void Fail(string Key,string Message){
        this.FailedAssets.Add(Key);
        this.DiagnosticList.Add(Message);
    }
}
