using AIGameEngine.Rendering.View;
using AIGameEngine.Rendering.Server;
using System.Numerics;
using System.Security.Cryptography;
using AIGameEngine.Contracts;
using AIGameEngine.Graphics.D3D12;
using AIGameEngine.Rendering;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.EditorPreview.Host;

/// <summary>
/// 分離されたホストで使う具体的なプレビューセッション。共有 Render Server を 1 つだけ所有し、検証済みの wire DTO のみをプロバイダー境界への入力に変換する。
/// </summary>
public sealed class RenderPreviewRenderSession:IRenderPreviewSession{
    private readonly nint SurfaceHandle;
    private readonly GraphicsDeviceOptions DeviceOptions;
    private readonly string ShaderArtifactPath;
    private RenderServer?Server;
    private RenderPreviewScene CurrentScene;
    private Dictionary<string,int>ObjectIndices;
    /// <summary>ホストが読み込んだスケルタルアセット（ADR-0090）。なければ null。</summary>
    private RenderPreviewSkeletalAsset?Skeletal;
    private RenderPreviewStaticAsset?StaticAsset;
    private readonly List<RenderOverlayVertex>BoneLines=[];
    private RenderOverlayVertex[]OverlayTriangleBuffer=[];
    private RenderOverlayVertex[]OverlayLineBuffer=[];
    private readonly RenderCameraPreview[]CameraPreviewBuffer=
        new RenderCameraPreview[RenderPreviewHostProtocol.MaximumCameraPreviewCount];
    private RenderPreviewCameraDiagnostics[]CameraPreviewDiagnosticsValue=[];
    private int Width;
    private int Height;
    /// <summary>直近のフレームで受け取った照明。ReplaceScene で RenderServer を作り直したあとも、最初に Present するフレームから同じ照明にするため保持する。</summary>
    private RenderPreviewLighting?LastLighting;
    private int AppliedEnvironmentRevision=int.MinValue;

    private RenderPreviewRenderSession(
        nint SurfaceHandle,int Width,int Height,GraphicsDeviceOptions DeviceOptions,
        string ShaderArtifactPath,RenderPreviewScene Scene,RenderServer Server,Dictionary<string,int>ObjectIndices,RenderPreviewSkeletalAsset?Skeletal,RenderPreviewStaticAsset?StaticAsset){
        this.SurfaceHandle=SurfaceHandle;
        this.Width=Width;
        this.Height=Height;
        this.DeviceOptions=DeviceOptions;
        this.ShaderArtifactPath=ShaderArtifactPath;
        this.CurrentScene=Scene;
        this.Server=Server;
        this.ObjectIndices=ObjectIndices;
        this.Skeletal=Skeletal;
        this.StaticAsset=StaticAsset;
    }

    public RenderPreviewAssetSummary?AssetSummary=>this.Skeletal?.Summary;
    public RenderPreviewAssetBounds?StaticBounds=>this.StaticAsset?.Bounds;

    public uint DeviceGeneration=>this.Active.DeviceSnapshot.Generation;
    public ulong CompletedFence=>this.Active.CompletedFence;
    public PixelReadbackResult?LastCapturedFrame=>this.Active.LastCapturedFrame;
    public int ErrorOrWorseMessageCount=>this.Active.ErrorOrWorseMessageCount;
    public string LastFrameHash{get;private set;}=string.Empty;
    public RenderPreviewCameraDiagnostics[]CameraPreviewDiagnostics=>
        this.CameraPreviewDiagnosticsValue;

    private RenderServer Active=>this.Server
        ??throw new ObjectDisposedException(nameof(RenderPreviewRenderSession));

    public static RenderPreviewRenderSession Open(
        RenderPreviewHostRequest Request,GraphicsDeviceOptions?DeviceOptions=null){
        ArgumentNullException.ThrowIfNull(Request);
        string?Error=RenderPreviewHostProtocol.Validate(Request);
        if(Error is not null){throw new ArgumentException(Error,nameof(Request));}
        if(Request.Command!=RenderPreviewHostCommand.Open){
            throw new ArgumentException("A render preview session can only be opened by an Open request.",nameof(Request));
        }
        GraphicsDeviceOptions OwnedOptions=CloneOptions(
            DeviceOptions??GraphicsDeviceOptionsResolver.FromEnvironment());
        RenderServer Server=CreateServer(
            (nint)Request.SurfaceHandle,Request.Width,Request.Height,OwnedOptions,
            Request.ShaderArtifactPath,Request.Scene!,out RenderPreviewSkeletalAsset?Skeletal,out RenderPreviewStaticAsset?StaticAsset);
        return new RenderPreviewRenderSession(
            (nint)Request.SurfaceHandle,Request.Width,Request.Height,OwnedOptions,
            Path.GetFullPath(Request.ShaderArtifactPath),Request.Scene!,Server,
            BuildObjectIndices(Request.Scene!),Skeletal,StaticAsset);
    }

    public void ReplaceScene(RenderPreviewScene Scene,string SceneJson){
        ArgumentNullException.ThrowIfNull(Scene);
        RenderPreviewHostRequest ValidationRequest=new(){
            RequestId=Guid.NewGuid(),
            SessionId=Guid.NewGuid(),
            Sequence=1,
            Command=RenderPreviewHostCommand.Open,
            SurfaceHandle=this.SurfaceHandle,
            Width=this.Width,
            Height=this.Height,
            ShaderArtifactPath=this.ShaderArtifactPath,
            Scene=Scene,
        };
        string?Error=RenderPreviewHostProtocol.Validate(ValidationRequest);
        if(Error is not null){throw new ArgumentException(Error,nameof(Scene));}

        Dictionary<string,int>ReplacementIndices=BuildObjectIndices(Scene);
        RenderServer Prior=this.Active;
        try{
            this.InstallScene(Scene,Prior);
        }catch(Exception Failure)when(this.Server is null){
            try{
                this.InstallScene(this.CurrentScene,null);
            }catch(global::System.Exception Recovery)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Recovery)){
                throw new AggregateException(T("プレビューの切り替えと元のシーンの復元に失敗しました。","Failed to switch the preview and to restore the original scene.","Falló el cambio de vista previa y la restauración de la escena original.","切换预览和恢复原场景失败。","미리보기 전환과 원래 장면 복원에 실패했습니다."),Failure,Recovery);
            }
            throw;
        }
        this.CurrentScene=Scene;
        this.ObjectIndices=ReplacementIndices;
    }

    private void InstallScene(RenderPreviewScene Scene,RenderServer?Prior){
        RenderServer Replacement=CreateServer(
            this.SurfaceHandle,this.Width,this.Height,this.DeviceOptions,
            this.ShaderArtifactPath,Scene,out var Skeletal,out var StaticAsset,this.Skeletal,this.StaticAsset,()=>{
                // 同じ HWND に二つのスワップチェーンは作れない。素材の準備が済むまで旧描画を維持する。
                this.Server=null;
                Prior?.Dispose();
            });
        try{
            if(this.LastLighting is{}Lighting){RenderPreviewLightingApplier.Apply(Replacement,Lighting,ApplyEnvironment:true);}
            Replacement.RenderFrame(CaptureForVerification:false);
        }catch{
            Replacement.Dispose();
            throw;
        }
        this.Server=Replacement;
        this.Skeletal=Skeletal;
        this.StaticAsset=StaticAsset;
        this.LastFrameHash=string.Empty;
        this.CameraPreviewDiagnosticsValue=[];
        this.AppliedEnvironmentRevision=this.LastLighting?.EnvironmentRevision??int.MinValue;
    }

    public void UpdateFrame(RenderPreviewFrame Frame){
        ArgumentNullException.ThrowIfNull(Frame);
        RenderPreviewHostRequest ValidationRequest=new(){
            RequestId=Guid.NewGuid(),
            SessionId=Guid.NewGuid(),
            Sequence=1,
            Command=RenderPreviewHostCommand.UpdateFrame,
            Frame=Frame,
        };
        string?Error=RenderPreviewHostProtocol.Validate(ValidationRequest);
        if(Error is not null){throw new ArgumentException(Error,nameof(Frame));}
        if(Frame.Objects.Length!=this.ObjectIndices.Count){
            throw new InvalidOperationException(
                $"Frame contains {Frame.Objects.Length} objects; session roster contains {this.ObjectIndices.Count}.");
        }
        RenderServer Active=this.Active;
        SetView(Active,Frame.Camera!);
        if(Frame.Lighting is{}Lighting){
            RenderPreviewLightingApplier.Apply(Active,Lighting,Lighting.EnvironmentRevision!=this.AppliedEnvironmentRevision);
            this.AppliedEnvironmentRevision=Lighting.EnvironmentRevision;
            this.LastLighting=Lighting;
        }
        Active.SetPresentationMode(Frame.PresentationMode switch{
            RenderPreviewPresentationMode.Lit=>RenderPresentationMode.Lit,
            RenderPreviewPresentationMode.BaseColor=>RenderPresentationMode.BaseColor,
            RenderPreviewPresentationMode.Normal=>RenderPresentationMode.Normal,
            RenderPreviewPresentationMode.Wireframe=>RenderPresentationMode.Wireframe,
            _=>throw new ArgumentOutOfRangeException(nameof(Frame)),
        });
        foreach(RenderPreviewObjectTransform Object in Frame.Objects){
            if(!this.ObjectIndices.TryGetValue(Object.ObjectId,out int ObjectIndex)){
                throw new InvalidOperationException($"Frame object is not in the session roster: {Object.ObjectId}.");
            }
            Active.SetObjectTransform(ObjectIndex,ToMatrix(Object.World));
            Active.SetObjectSelectionWeight(ObjectIndex,Object.SelectionWeight);
        }
        ConvertOverlay(Frame.OverlayTriangles,ref this.OverlayTriangleBuffer);
        ConvertOverlay(Frame.OverlayLines,ref this.OverlayLineBuffer);
        int LineCount=Frame.OverlayLines.Length;
        if(this.Skeletal is{}Asset){
            this.BoneLines.Clear();
            Asset.Apply(Active,Frame,this.BoneLines);
            int Room=Math.Max(0,StageRenderer.MaxOverlayVertices-LineCount)&~1;
            int Extra=Math.Min(this.BoneLines.Count,Room);
            if(this.OverlayLineBuffer.Length<LineCount+Extra){
                Array.Resize(ref this.OverlayLineBuffer,LineCount+Extra);
            }
            for(int Index=0;Index<Extra;Index++){
                this.OverlayLineBuffer[LineCount+Index]=this.BoneLines[Index];
            }
            LineCount+=Extra;
        }
        Active.SetOverlay(
            this.OverlayTriangleBuffer.AsSpan(0,Frame.OverlayTriangles.Length),
            this.OverlayLineBuffer.AsSpan(0,LineCount));
        for(int Index=0;Index<Frame.CameraPreviews.Length;Index++){
            RenderPreviewCameraPass Source=Frame.CameraPreviews[Index];
            int ExcludedObjectIndex=-1;
            if(Source.ExcludedObjectId.Length>0
                &&!this.ObjectIndices.TryGetValue(
                    Source.ExcludedObjectId,out ExcludedObjectIndex)){
                throw new InvalidOperationException(
                    $"Camera preview excluded object is not in the session roster: {Source.ExcludedObjectId}.");
            }
            this.CameraPreviewBuffer[Index]=CameraPreview(Source,ExcludedObjectIndex);
        }
        Active.SetCameraPreviews(
            this.CameraPreviewBuffer.AsSpan(0,Frame.CameraPreviews.Length));
        RenderCameraPreviewDiagnostics[]Diagnostics=
            Active.GetCameraPreviewDiagnostics();
        if(this.CameraPreviewDiagnosticsValue.Length!=Diagnostics.Length){
            this.CameraPreviewDiagnosticsValue=
                new RenderPreviewCameraDiagnostics[Diagnostics.Length];
        }
        for(int Index=0;Index<Diagnostics.Length;Index++){
            RenderCameraPreviewDiagnostics Source=Diagnostics[Index];
            this.CameraPreviewDiagnosticsValue[Index]=
                new RenderPreviewCameraDiagnostics{
                    SceneObjectCount=Source.SceneObjectCount,
                    FrustumCandidateCount=Source.FrustumCandidateCount,
                    DrawCallCount=Source.DrawCallCount,
                    ViewProjectionHash=Source.ViewProjectionHash,
                };
        }
        this.LastFrameHash=string.Empty;
    }

    public void Resize(int Width,int Height){
        this.Active.Resize(Width,Height);
        this.Width=Width;
        this.Height=Height;
        this.LastFrameHash=string.Empty;
    }

    public void Render(bool CaptureForVerification){
        this.Active.RenderFrame(CaptureForVerification);
        if(CaptureForVerification&&this.Active.LastCapturedFrame is {}Frame){
            this.LastFrameHash=Convert.ToHexString(SHA256.HashData(Frame.Pixels));
        }
    }

    public void RenderForVerification()=>this.Render(CaptureForVerification:true);

    public void Dispose(){
        RenderServer?Owned=Interlocked.Exchange(ref this.Server,null);
        Owned?.Dispose();
    }

    private static RenderServer CreateServer(
        nint SurfaceHandle,int Width,int Height,GraphicsDeviceOptions DeviceOptions,
        string ShaderArtifactPath,RenderPreviewScene Scene,out RenderPreviewSkeletalAsset?Skeletal,out RenderPreviewStaticAsset?StaticAsset,RenderPreviewSkeletalAsset?Reusable=null,RenderPreviewStaticAsset?ReusableStatic=null,Action?BeforeCreate=null){
        Skeletal=null;
        StaticAsset=null;
        bool EmptyScene=Scene.Objects.Length==0&&Scene.Asset is null&&string.IsNullOrEmpty(Scene.StaticAssetPath);
        StageMeshCreateInfo[]Meshes=EmptyScene
            ?[CreateEmptySentinelMesh()]
            :new StageMeshCreateInfo[Scene.Meshes.Length];
        StageMaterialCreateInfo[]Materials=EmptyScene
            ?[new StageMaterialCreateInfo{
                BaseColorFactor=Vector4.Zero,
                RoughnessFactor=1f,
                MetallicFactor=0f,
            }]
            :new StageMaterialCreateInfo[Scene.Materials.Length];
        StageObjectCreateInfo[]Objects=EmptyScene
            ?[new StageObjectCreateInfo{MeshIndex=0,MaterialIndex=0}]
            :new StageObjectCreateInfo[Scene.Objects.Length];
        if(!EmptyScene){
            for(int Index=0;Index<Meshes.Length;Index++){
                Meshes[Index]=ConvertMesh(Scene.Meshes[Index]);
            }
            for(int Index=0;Index<Materials.Length;Index++){
                RenderPreviewMaterial Source=Scene.Materials[Index];
                float[]Color=Source.BaseColor;
                Materials[Index]=new StageMaterialCreateInfo{
                    BaseColorFactor=new Vector4(
                        Color[0],Color[1],Color[2],Color[3]),
                    RoughnessFactor=Source.Roughness,
                    MetallicFactor=Source.Metallic,
                    WorldGrid=Source.WorldGrid is{}Grid
                        ?new StageWorldGrid(Grid.GridSizeMeters,Grid.SubGridDivisions,Grid.WireHalfWidth,
                            new Vector3(Grid.GridColor[0],Grid.GridColor[1],Grid.GridColor[2]),
                            new Vector3(Grid.SubGridColor[0],Grid.SubGridColor[1],Grid.SubGridColor[2]),Grid.AnchorToObject)
                        :null,
                };
            }
            for(int Index=0;Index<Objects.Length;Index++){
                RenderPreviewObject Source=Scene.Objects[Index];
                Objects[Index]=new StageObjectCreateInfo{
                    MeshIndex=Source.MeshIndex,
                    MaterialIndex=Source.MaterialIndex,
                };
            }
        }

        if(Scene.Asset is{}Asset){
            // 明示分の後ろへ、ホストが読み込んだスケルタルアセットのメッシュ・マテリアル・オブジェクトを足す（ADR-0090）。
            List<StageMeshCreateInfo>MeshList=[.. Meshes];
            List<StageMaterialCreateInfo>MaterialList=[.. Materials];
            Skeletal=Reusable is not null&&Reusable.Matches(Asset)
                ?Reusable.AppendTo(MeshList,MaterialList)
                :RenderPreviewSkeletalAsset.Load(Asset,MeshList,MaterialList);
            List<StageObjectCreateInfo>ObjectList=[.. Objects];
            foreach(var Placement in Skeletal.ObjectPlacements){
                ObjectList.Add(new StageObjectCreateInfo{MeshIndex=Placement.MeshIndex,MaterialIndex=Placement.MaterialIndex});
            }
            Meshes=[.. MeshList];
            Materials=[.. MaterialList];
            Objects=[.. ObjectList];
        }
        if(!string.IsNullOrEmpty(Scene.StaticAssetPath)){
            List<StageMeshCreateInfo>MeshList=[.. Meshes];
            List<StageMaterialCreateInfo>MaterialList=[.. Materials];
            StaticAsset=ReusableStatic is not null&&ReusableStatic.Matches(Scene.StaticModel)
                ?ReusableStatic.AppendTo(MeshList,MaterialList)
                :RenderPreviewStaticAsset.Load(Scene.StaticModel,MeshList,MaterialList);
            List<StageObjectCreateInfo>ObjectList=[.. Objects];
            foreach(var Placement in StaticAsset.ObjectPlacements){
                ObjectList.Add(new StageObjectCreateInfo{MeshIndex=Placement.MeshIndex,MaterialIndex=Placement.MaterialIndex});
            }
            Meshes=[.. MeshList];Materials=[.. MaterialList];Objects=[.. ObjectList];
        }

        BeforeCreate?.Invoke();
        RenderServer Server=D3D12RenderServer.Create(
            SurfaceHandle,Width,Height,DeviceOptions,ShaderArtifactPath,
            Meshes,Materials,Objects);
        try{
            SetView(Server,Scene.Camera!);
            Server.SetAmbientLight(new Vector3(0.4f));
            Server.SetDirectionalLight(new AIGameEngine.Rendering.DirectionalLightSubmission(Vector3.Normalize(new Vector3(-0.4f,-0.8f,-0.5f)),new AIGameEngine.Lighting.LinearLightColor(1f,1f,1f),new AIGameEngine.Lighting.Illuminance(2.5f),new AIGameEngine.Lighting.LightShadowSettings(0,new AIGameEngine.Lighting.ShadowBias(0.0015f))));
            for(int Index=0;Index<Scene.Objects.Length;Index++){
                Server.SetObjectTransform(Index,ToMatrix(Scene.Objects[Index].World));
            }
            if(Skeletal is not null){
                int Base=Scene.Objects.Length;
                int PlacementIndex=0;
                foreach(var Placement in Skeletal.ObjectPlacements){
                    Server.SetObjectTransform(Base+PlacementIndex++,Placement.LocalTransform);
                }
                Skeletal.Apply(Server,new RenderPreviewFrame(),[]);
            }
            if(StaticAsset is not null){
                var Index=Scene.Objects.Length;
                foreach(var Placement in StaticAsset.ObjectPlacements){Server.SetObjectTransform(Index++,Placement.LocalTransform);}
            }
            return Server;
        }catch{
            Server.Dispose();
            throw;
        }
    }

    /// <summary>透視と正投影のそれぞれに対応した対数深度を設定する。</summary>
    private static void SetView(RenderServer Server,RenderPreviewCamera Camera){
        Matrix4x4 ViewProjection=ToMatrix(Camera.ViewProjection);
        Vector3 Position=ToVector3(Camera.Position);
        if(RadialDepthProjection.IsPerspective(ViewProjection)){
            Server.SetViewProjection(ViewProjection,Position,
                new RadialViewParameters(Camera.FovYRadians,Camera.NearZ,Camera.FarZ,Camera.RadialTransitionMeters));
        }else{
            Server.SetViewProjection(ViewProjection,Position);
        }
    }

    /// <summary>カメラのサムネイル。放射シーンカメラでは放射深度を書き込む（矩形でアスペクト比を設定）。</summary>
    private static RenderCameraPreview CameraPreview(RenderPreviewCameraPass Source,int ExcludedObjectIndex){
        RenderPreviewCamera Camera=Source.Camera!;
        Matrix4x4 ViewProjection=ToMatrix(Camera.ViewProjection);
        Vector3 Position=ToVector3(Camera.Position);
        if(!RadialDepthProjection.IsPerspective(ViewProjection)){
            return new RenderCameraPreview(Source.X,Source.Y,Source.Width,Source.Height,ViewProjection,Position,RenderViewDepth.ForOrthographic(ViewProjection),ExcludedObjectIndex);
        }
        if(!RadialDepthCurve.TryCreate(Camera.RadialTransitionMeters,out var Curve)
            ||!RadialDepthProjection.TryCreate(Curve,Camera.NearZ,Camera.FarZ,Camera.FovYRadians,Source.Width/(float)Source.Height,out var Projection)){
            throw new ArgumentException("A radial camera preview needs a valid field of view, clip range and transition length.",nameof(Source));
        }
        return new RenderCameraPreview(Source.X,Source.Y,Source.Width,Source.Height,ViewProjection,Position,RenderViewDepth.ForPerspective(Projection,ConservativeRasterDepth:false),ExcludedObjectIndex);
    }

    /// <summary>アクティブな Render Server（例：深度バッファー）へのテスト専用アクセス。</summary>
    internal RenderServer ActiveServerForTesting=>this.Active;

    private static StageMeshCreateInfo CreateEmptySentinelMesh()=>new(){
        Positions=[Vector3.Zero,Vector3.Zero,Vector3.Zero],
        Normals=[Vector3.UnitY,Vector3.UnitY,Vector3.UnitY],
        Tangents=[
            new Vector4(Vector3.UnitX,1f),
            new Vector4(Vector3.UnitX,1f),
            new Vector4(Vector3.UnitX,1f),
        ],
        Uvs=[Vector2.Zero,Vector2.Zero,Vector2.Zero],
        Indices=[0,1,2],
    };

    private static StageMeshCreateInfo ConvertMesh(RenderPreviewMesh Source){
        int VertexCount=Source.Positions.Length/3;
        Vector3[]Positions=new Vector3[VertexCount];
        Vector3[]Normals=new Vector3[VertexCount];
        Vector4[]Tangents=new Vector4[VertexCount];
        Vector2[]Uvs=new Vector2[VertexCount];
        for(int Index=0;Index<VertexCount;Index++){
            Positions[Index]=Vector3From(Source.Positions,Index);
            Vector3 Normal=Vector3From(Source.Normals,Index);
            Normals[Index]=Normal;
            Vector3 Axis=MathF.Abs(Normal.Y)<0.999f?Vector3.UnitY:Vector3.UnitX;
            Vector3 Tangent=Vector3.Normalize(Vector3.Cross(Axis,Normal));
            Tangents[Index]=new Vector4(Tangent,1f);
        }
        return new StageMeshCreateInfo{
            Positions=Positions,
            Normals=Normals,
            Tangents=Tangents,
            Uvs=Uvs,
            Indices=[..Source.Indices],
        };
    }

    private static Vector3 Vector3From(float[]Values,int Index){
        int Offset=Index*3;
        return new Vector3(Values[Offset],Values[Offset+1],Values[Offset+2]);
    }

    private static void ConvertOverlay(
        RenderPreviewOverlayVertex[]Source,ref RenderOverlayVertex[]Destination){
        if(Destination.Length<Source.Length){
            Array.Resize(ref Destination,Source.Length);
        }
        for(int Index=0;Index<Source.Length;Index++){
            RenderPreviewOverlayVertex Vertex=Source[Index];
            Destination[Index]=new RenderOverlayVertex(
                new Vector3(
                    Vertex.Position[0],Vertex.Position[1],Vertex.Position[2]),
                new Vector4(
                    Vertex.Color[0],Vertex.Color[1],Vertex.Color[2],Vertex.Color[3]));
        }
    }

    private static Matrix4x4 ToMatrix(RenderPreviewMatrix4x4 Source){
        float[]V=Source.Values;
        return new Matrix4x4(
            V[0],V[1],V[2],V[3],
            V[4],V[5],V[6],V[7],
            V[8],V[9],V[10],V[11],
            V[12],V[13],V[14],V[15]);
    }

    private static Vector3 ToVector3(float[]Values)=>
        new(Values[0],Values[1],Values[2]);

    private static GraphicsDeviceOptions CloneOptions(GraphicsDeviceOptions Source)=>new(){
        UseWarp=Source.UseWarp,
        EnableDebugLayer=Source.EnableDebugLayer,
        EnableGpuBasedValidation=Source.EnableGpuBasedValidation,
    };

    private static Dictionary<string,int>BuildObjectIndices(RenderPreviewScene Scene){
        Dictionary<string,int>Result=new(StringComparer.Ordinal);
        for(int Index=0;Index<Scene.Objects.Length;Index++){
            Result.Add(Scene.Objects[Index].ObjectId,Index);
        }
        return Result;
    }
}
