using AIGameEngine.Rendering.Server;
using System.Numerics;
using AIGameEngine.Audio;
using AIGameEngine.Contracts;
using AIGameEngine.Entities;
using AIGameEngine.Input;
using AIGameEngine.Numerics;
using AIGameEngine.Rendering;
using AIGameEngine.Rendering.View;
using AIGameEngine.Runtime.Physics;
using AIGameEngine.Runtime.Simulation;
using AIGameEngine.World;
using RenderCamera=AIGameEngine.Rendering.View.RenderCamera;
using EcsWorld=AIGameEngine.Entities.World;

namespace AIGameEngine.Runtime.Windows;

public sealed partial class EngineHost{
    /// <summary>
    /// ホスト自身のウィンドウではなく、<paramref name="Handle"/>へ描画する。
    /// 最初のフレームより前に呼び出すこと。以後、レベルはこのサーフェスへ読み込まれ、入力は読み取られない。
    /// </summary>
    public void UseExternalSurface(nint Handle,int Width,int Height,bool UseWarp=false){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        if(Handle==0){throw new ArgumentException("The surface handle is null.",nameof(Handle));}
        if(this.Window is not null||this.Renderer is not null){
            throw new InvalidOperationException("The external surface must be set before the level loads.");
        }
        this.ExternalSurface=new ExternalRenderSurface(Handle,Width,Height,UseWarp,null);
    }

    /// <summary>プラットフォーム固有のデバイス設定オブジェクトを渡して外部サーフェスへ描画する。</summary>
    public void UseExternalSurface(nint Handle,int Width,int Height,object DeviceOptions){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        ArgumentNullException.ThrowIfNull(DeviceOptions);
        if(Handle==0){throw new ArgumentException("The surface handle is null.",nameof(Handle));}
        if(this.Window is not null||this.Renderer is not null){
            throw new InvalidOperationException("The external surface must be set before the level loads.");
        }
        this.ExternalSurface=new ExternalRenderSurface(Handle,Width,Height,null,DeviceOptions);
    }

    public void ResizeExternalSurface(int Width,int Height){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        if(this.ExternalSurface is not {}Surface){
            throw new InvalidOperationException("The host does not render into an external surface.");
        }
        this.ExternalSurface=Surface with{Width=Width,Height=Height};
        this.Renderer?.Resize(Width,Height);
    }

    public void SetEditorCamera(in EditorCameraPose Camera){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        this.EditorCamera=Camera;
    }

    public void ClearEditorCamera()=>this.EditorCamera=null;

    /// <summary>編集画面で見せる効果を選ぶ。シーンの Component は変えない。</summary>
    public void SetEditorEffects(AIGameEngine.Contracts.RenderPreviewEffects Effects){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        this.EditorEffects=Effects;
    }

    /// <summary>
    /// 毎コマの画素を、すき間のない RGBA で <paramref name="Destination"/> へ書く。入りきらない大きさのコマは例外にする。
    /// 書き込み先は、このホストを破棄するまで有効でなければならない。
    /// </summary>
    public unsafe void SetEditorImage(nint Destination,long Capacity){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        this.EditorFrameReader=(Pixels,Width,Height,RowPitch,FramesAgo)=>{
            var Row=Width*4;
            if((long)Row*Height>Capacity){throw new InvalidOperationException("The frame does not fit in the editor image.");}
            if(Row==RowPitch){
                Pixels[..(Row*Height)].CopyTo(new Span<byte>((byte*)Destination,Row*Height));
            }else{
                for(var Y=0;Y<Height;Y++){
                    Pixels.Slice(Y*RowPitch,Row).CopyTo(new Span<byte>((byte*)Destination+(long)Y*Row,Row));
                }
            }
            this.EditorImageAge=FramesAgo;
        };
        if(this.Renderer is {}Renderer){Renderer.FrameReader=this.EditorFrameReader;}
    }
    private int EditorImageAge=-1;
    /// <summary>前に呼んでから書いた画像が、何回前に描いたコマか。書いていなければ -1（レベルを読み込む前、最初のコマ、大きさを変えた直後）。</summary>
    public int TakeEditorImageAge(){
        var Age=this.EditorImageAge;
        this.EditorImageAge=-1;
        return Age;
    }

    internal IRuntimeWindow EnsureWindow(in AppHost App){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        return this.Window??=RuntimePlatformRegistry.Current.CreateWindow(
            App.Title,App.Width,App.Height,Visible:this.Automation is null,
            // 自動実行では、スクリプトで指定されたキー（CGE_AUTOMATION_INPUT）だけで操作する。
            IgnoreDeviceInput:this.Automation is not null);
    }

    /// <summary>
    /// ウィンドウのメッセージと入力を1フレーム分処理する。最初のフレームではウィンドウを作るだけにする。
    /// 外部描画先(ADR-0070 B1)では、描画先と入力はエディターが持つので何もしない。ゲームを終えるべきときは false。
    /// </summary>
    internal bool PumpPlatformEvents(in AppHost App){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        if(this.IsPortable){
            this.Input.ProcessEvents(this.PortableControls.Drain());
            this.ScreenLayers.Resize(this.PortableControls.Surface.Width,this.PortableControls.Surface.Height);
            return !RuntimePlatformRegistry.Current.IsCloseRequested();
        }
        if(this.ExternalSurface is not null){return true;}
        if(!this.LiveSyncChecked){
            this.LiveSyncChecked=true;
            this.LiveSync=LiveSyncClient.TryStart();
        }
        this.LiveSync?.Step(this.WorldStorage);
        if(this.Window is null){
            this.EnsureWindow(App);
            return true;
        }
        var Window=this.Window;
        if(App.CaptureMouse&&this.Automation is null&&!Window.IsMouseCaptured){
            Window.SetMouseCaptured(true);
        }
        Window.PumpEvents();
        this.Automation?.ApplyInput(Window);
        this.Input.ProcessEvents(Window.DrainInputEvents());
        return !Window.IsClosed;
    }

    /// <summary>レベルを描く先(ホストのウィンドウか、エディターの外部描画先)があるか。無いうちはレベルを読み込まない。</summary>
    internal bool HasRenderSurface=>!this.IsPortable&&(this.ExternalSurface is not null||this.Window is not null);

    /// <summary>
    /// 描画先(<see cref="HasRenderSurface"/>)へ描くレンダラーを作り、このホストの持ち物にする。ホストのウィンドウなら、
    /// ウィンドウの大きさが変わったときにレンダラーも合わせる。
    /// </summary>
    internal RenderServer CreateLevelRenderer(string ShaderArtifactPath,
        IReadOnlyList<StageMeshCreateInfo>Meshes,IReadOnlyList<StageMaterialCreateInfo>Materials,IReadOnlyList<StageObjectCreateInfo>Objects){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        if(this.IsPortable){
            throw new PlatformNotSupportedException("This target presents ECS meshes through PortableScene.");
        }
        var Window=this.Window;
        var Renderer=this.ExternalSurface is {}Surface
            ?RuntimePlatformRegistry.Current.CreateRenderer(Surface.Handle,Surface.Width,Surface.Height,Surface.UseWarp,Surface.DeviceOptions,
                ShaderArtifactPath,Meshes,Materials,Objects)
            :Window is not null
                ?RuntimePlatformRegistry.Current.CreateRenderer(Window.Handle,Window.ClientWidth,Window.ClientHeight,null,null,
                    ShaderArtifactPath,Meshes,Materials,Objects)
                :throw new InvalidOperationException("The host has no surface to render into.");
        this.OwnRenderer(Renderer);
        if(Window is not null&&this.ExternalSurface is null){
            Window.Resized+=(Width,Height)=>Renderer.Resize(Width,Height);
        }
        return Renderer;
    }

    internal void AttachRenderer(RenderServer Renderer,in RenderCamera Camera,
        in FixedAffineTransform CameraFrameLocalOrigin,ReferenceFrameId CameraFrame){
        this.OwnRenderer(Renderer);
        if(!this.FrameSnapshot.Contains(CameraFrame)){
            throw new InvalidOperationException($"The camera reference frame is not active: {CameraFrame}.");
        }
        this.RenderCamera=Camera;
        this.SetCameraPose(CameraFrameLocalOrigin,CameraFrame);
    }

    internal void OwnRenderer(RenderServer Renderer){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        ArgumentNullException.ThrowIfNull(Renderer);
        if(this.Renderer is not null&&!ReferenceEquals(this.Renderer,Renderer)){
            Renderer.Dispose();
            throw new InvalidOperationException("EngineHost already owns a renderer.");
        }
        // ADR-0078/M0111：アダプターの既定のスケーラビリティを使う（GPUではLumen、WARPではプローブボリューム）。CGE_SCALABILITY_GI／_REFLECTIONSで個別に指定可能。
        Renderer.Scalability=RenderScalabilityResolver.FromEnvironment(Renderer.IsWarp);
        Renderer.LumenVisualization=RenderScalabilityResolver.VisualizationFromEnvironment();
        if(this.EditorFrameReader is {}Reader){Renderer.FrameReader=Reader;}
        this.Renderer=Renderer;
    }

    /// <summary>描画に使う位置を点の幅にそろえる格子。カメラをそろえないときは null。</summary>
    internal PixelGrid?CameraPixelGrid{get;private set;}

    internal void SetCameraPose(in FixedAffineTransform CameraFrameLocalOrigin,ReferenceFrameId CameraFrame,PixelGrid?PixelGrid=null){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        if(!this.FrameSnapshot.Contains(CameraFrame)){
            throw new InvalidOperationException($"The camera reference frame is not active: {CameraFrame}.");
        }
        this.CameraFrameLocalOrigin=CameraFrameLocalOrigin;
        this.CameraFrame=CameraFrame;
        this.CameraPixelGrid=PixelGrid;
        this.HasCameraPose=true;
    }

    /// <summary>
    /// ワールド空間グリッドを持つマテリアルを記録する。レンダラーがカメラ相対空間で処理する場合も、
    /// 毎フレーム、線をワールド格子に沿わせられる。
    /// </summary>
    internal void RegisterWorldGridMaterials(IReadOnlyList<StageMaterialCreateInfo>Materials){
        this.WorldGridMaterials=[];
        this.AppendWorldGridMaterials(0,Materials);
    }

    /// <summary>レベル読み込み後にレンダラーへ追加されたマテリアルについても同様に記録する（M0105）。<paramref name="FirstIndex"/>は追加された最初のマテリアルのインデックス。</summary>
    internal void AppendWorldGridMaterials(int FirstIndex,IReadOnlyList<StageMaterialCreateInfo>Materials){
        List<(int,LogicalScalar)>Grids=[.. this.WorldGridMaterials];
        for(var Index=0;Index<Materials.Count;Index++){
            if(Materials[Index].WorldGrid is{AnchorToObject:false}Grid&&LogicalScalar.TryFromSingle(Grid.GridSizeMeters,out var CellMeters)&&CellMeters>LogicalScalar.Zero){
                Grids.Add((FirstIndex+Index,CellMeters));
            }
        }
        this.WorldGridMaterials=[.. Grids];
    }

    /// <summary>
    /// 1グリッドセルに対する位置の剰余を選択した数値型で求め、[0, cell]の範囲のfloatへ投影する。
    /// 固定小数点では、世界の位置全体をfloatへ投影する前にセル内へ縮めて精度を保つ。
    /// </summary>
    internal static float ReduceToGridCell(LogicalScalar Position,LogicalScalar CellMeters){
        var Remainder=Position%CellMeters;
        if(Remainder<LogicalScalar.Zero){
            Remainder+=CellMeters;
        }
        Remainder.TryToSingle(out var Reduced);
        return Reduced;
    }

    private readonly List<RenderSceneCapture>SceneCaptures=[];
    private bool SceneCapturesSubmitted;
    /// <summary>このフレームに、別のカメラの絵を画像へ描く。</summary>
    internal void AddSceneCapture(in RenderSceneCapture Capture)=>this.SceneCaptures.Add(Capture);
    /// <summary>このフレーム用の観測者インセットをキューに入れる（M0099）。レンダラーの最大数を超えるプレビューは破棄する。</summary>
    internal void AddRadialObserverPreview(in RenderCameraPreview Preview){
        if(this.RadialObserverPreviewCount<this.RadialObserverPreviews.Length){
            this.RadialObserverPreviews[this.RadialObserverPreviewCount++]=Preview;
        }
    }

    /// <summary>アセット作成したEntityのメッシュがどのレンダラーオブジェクトになったかを記録し、エディターの選択に使う。</summary>
    internal void RegisterRenderObject(Entity Source,int ObjectIndex){
        if(!this.RenderObjectsBySource.TryGetValue(Source,out var Objects)){
            this.RenderObjectsBySource[Source]=Objects=[];
        }
        Objects.Add(ObjectIndex);
    }

    /// <summary><paramref name="Source"/>のレンダラーオブジェクト1つの描画を停止する（M0105）。Entityが破棄されたか、メッシュがなくなった場合に呼び出す。</summary>
    internal void ReleaseRenderObject(Entity Source,int ObjectIndex){
        if(this.Roster is{}Roster){
            Roster.Release(Source,ObjectIndex,this);
        }else{
            this.Renderer?.RemoveObject(ObjectIndex);
            this.UnregisterRenderObject(Source,ObjectIndex);
        }
    }

    /// <summary><paramref name="Source"/>がどのレンダラーオブジェクトを所有していたか忘れる。オブジェクトの描画が停止された場合に使う（M0105）。</summary>
    internal void UnregisterRenderObject(Entity Source,int ObjectIndex){
        if(!this.RenderObjectsBySource.TryGetValue(Source,out var Objects)){return;}
        Objects.Remove(ObjectIndex);
        if(Objects.Count==0){this.RenderObjectsBySource.Remove(Source);}
    }

    /// <summary>ADR-0070 B1：Scene Designerで選択したEntityに対応するレンダラーオブジェクトをハイライトする。</summary>
    public void SetEditorSelection(IReadOnlyCollection<Entity>Selected){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        ArgumentNullException.ThrowIfNull(Selected);
        if(this.Renderer is not {}Renderer){return;}
        foreach(var (Source,Objects) in this.RenderObjectsBySource){
            var Weight=Selected.Contains(Source)?1f:0f;
            foreach(var Object in Objects){Renderer.SetObjectSelectionWeight(Object,Weight);}
        }
    }

    /// <summary>ADR-0070 B1：カメラ相対の描画空間でScene Designerのギズモを表す。</summary>
    public void SetEditorOverlay(ReadOnlySpan<AIGameEngine.Rendering.RenderOverlayVertex>Triangles,ReadOnlySpan<AIGameEngine.Rendering.RenderOverlayVertex>Lines){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        this.Renderer?.SetOverlay(Triangles,Lines);
    }

    /// <summary>スケルタルメッシュのEntityがスキニングするレンダラーメッシュを記録する（ADR-0066）。</summary>
    internal void RegisterSkinnedMeshes(Entity Entity,int[]MeshIndices)=>this.SkinnedMeshIndices[Entity]=MeshIndices;
    internal bool TryGetSkinnedMeshes(Entity Entity,out int[]MeshIndices)=>this.SkinnedMeshIndices.TryGetValue(Entity,out MeshIndices!);
    /// <summary>スケルタルメッシュのEntityがスキニングしていたレンダラーメッシュを忘れる（M0107）。Entityが消え、メッシュは登録一覧のプールへ戻る。</summary>
    internal void UnregisterSkinnedMeshes(Entity Entity)=>this.SkinnedMeshIndices.Remove(Entity);
    /// <summary><paramref name="Source"/>に属するレンダラーオブジェクトがまだあるかどうか。</summary>
    /// <summary><paramref name="Source"/> の描画物の番号。無ければ空。</summary>
    internal IReadOnlyList<int>RenderObjectsOf(Entity Source)=>this.RenderObjectsBySource.TryGetValue(Source,out var Objects)?Objects:[];
    internal bool HasRenderObjects(Entity Source)=>this.RenderObjectsBySource.ContainsKey(Source);

    internal bool TryGetCameraPose(out FixedAffineTransform Origin,out ReferenceFrameId Frame){
        Origin=this.CameraFrameLocalOrigin;
        Frame=this.CameraFrame;
        return this.HasCameraPose;
    }

    /// <summary>このフレームにPresentation Systemが集めた環境ライティングComponent(ADR-0069)。</summary>
    internal EnvironmentCollection Environment{get;}=new();

    /// <summary>環境変数で要求された自動検証。未設定ならnull(<see cref="RuntimeAutomation"/>)。</summary>
    public RuntimeAutomation?Automation{get;}=RuntimeAutomation.FromEnvironment();

    /// <summary>
    /// 生成されたゲームループが各フレームに渡す経過時間。自動実行では1フレームにつき固定ティックの上限分だけ進める
    ///（60 Hzで8ティック）。そのため、フレーム番号に基づく入力と観測結果はアダプターの描画速度に依存しない。
    /// WARPは十分遅いため毎フレーム上限に達するが、GPUではそうならない。それ以外では実測時間を使う。
    /// </summary>
    public (long ElapsedCounter,long CounterFrequency)FrameTime(long MeasuredElapsedCounter,long CounterFrequency){
        (MeasuredElapsedCounter,CounterFrequency)=RuntimePlatformRegistry.Current.AdjustFrameTime(MeasuredElapsedCounter,CounterFrequency);
        var Time=this.Automation is null
            ?(MeasuredElapsedCounter,CounterFrequency)
            :RuntimeAutomation.FixedFrameTime(this.FixedTicks);
        this.CloudClock.Advance(Time.Item1,Time.Item2);
        this.LastFrameSeconds=Time.Item2>0?(float)Time.Item1/Time.Item2:0f;
        // 移植先は画面を OS から受け取り、エディターと、画面の仕組みの無い環境は、ウィンドウを持たない。
        if(!this.IsPortable&&this.ExternalSurface is null&&RuntimePlatformRegistry.Current is not HeadlessRuntimePlatform){
            this.ScreenWatch.Advance(this.LastFrameSeconds,this.Window is not null,this.Renderer is not null);
        }
        return Time;
    }
    /// <summary>雲の移動に使うゲーム時間（ADR-0078/M0110）。各フレームの経過時間を使うため、自動実行時の雲はどのアダプターでも同じになる。</summary>
    private EnvironmentClock CloudClock;
    private float LastFrameSeconds;
    private ScreenWatch ScreenWatch;

    /// <summary>1フレームを表示する。自動検証が規定フレーム数に達したらfalseを返し、ループ終了を要求する。</summary>
    internal bool Present(){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        if(!this.IsPortable){
            if((this.ExternalSurface is not null||this.Window is {IsMinimized:false})&&this.Renderer is {} Renderer){
                var Measured=AIGameEngine.Execution.FrameRecorder.Enter("(描画の設定)");
                this.SubmitEnvironment(Renderer);
                AIGameEngine.Execution.FrameRecorder.Leave(Measured);
                Measured=AIGameEngine.Execution.FrameRecorder.Enter("(描画)");
                Renderer.RenderFrame(this.Automation?.CapturesNextFrame??false);
                AIGameEngine.Execution.FrameRecorder.Leave(Measured);
                this.Automation?.RecordPresented(Renderer,this.AutomationCameraPosition(),this,this.Sound.FlushedRequests+this.Sound.SourcesPlayed,(this.AudioOutputStorage?.OneShotsStarted??0)+this.Sound.TracksStarted,this.ScreenLayerFingerprint,this.AutomationFocusPosition);
            }
        }else{
            var Frame=this.PortableScene.Submit(this.Environment,this);
            this.Environment.Reset();
            this.AudioOutputStorage?.ReapOneShots();
            RuntimePlatformRegistry.Current.OnPortableFramePresented(Frame);
        }
        return this.Automation is not {Completed:true};
    }

    /// <summary>
    /// アクティブカメラがぶら下がるEntity（ADR-0078/M0107。スプリングアームが追従するキャラクター）の位置を、カメラの基準座標系で表す。
    /// 親がいないカメラではnull。キャラクターより遅れて動くカメラはキャラクターの位置を表さなくなったため、自動実行レポートでは両方を記録する。
    /// </summary>
    internal Vector3? AutomationFocusPosition{get;set;}
    /// <summary>描く物のワールド変換の控え。<see cref="TransformSync"/> だけが使う。</summary>
    internal WorldTransformCache RenderTransforms{get;}=new();
    /// <summary>毎フレーム、描く物の位置を求める前に 1 度呼ばれる。</summary>
    internal void SubmitCamera(in RenderCamera Camera){
        this.RenderTransforms.BeginFrame();
        this.Renderer?.SetCamera(Camera);
    }

    private Vector3? AutomationCameraPosition()=>
        this.HasCameraPose&&this.CameraFrameLocalOrigin.M41.TryToSingle(out var R)&&this.CameraFrameLocalOrigin.M42.TryToSingle(out var U)&&this.CameraFrameLocalOrigin.M43.TryToSingle(out var F)
            ?new Vector3(R,U,F):null;

    private (LogicalScalar R,LogicalScalar U,LogicalScalar F)?PreviousOrigin;
    /// <summary>カメラが前のフレームから動いた量[m]。初めてのフレームと、表せないほど遠くへ移ったフレームは NaN。</summary>
    private Vector3 MeasureOriginMove(){
        var Before=this.PreviousOrigin;
        this.PreviousOrigin=null;
        if(!this.HasCameraPose){return new(float.NaN);}
        var Origin=this.CameraFrameLocalOrigin;
        this.PreviousOrigin=(Origin.M41,Origin.M42,Origin.M43);
        if(Before is{}Last&&(Origin.M41-Last.R).TryToSingle(out var R)&&(Origin.M42-Last.U).TryToSingle(out var U)&&(Origin.M43-Last.F).TryToSingle(out var F)){return new(R,U,F);}
        return new(float.NaN);
    }
    private void SubmitEnvironment(RenderServer Renderer){
        var Collected=this.Environment;
        if(this.HasCameraPose&&this.CameraFrameLocalOrigin.M41.TryToSingle(out var CameraR)&&this.CameraFrameLocalOrigin.M43.TryToSingle(out var CameraF)){
            Collected.CameraHorizontalMeters=new Vector2(CameraR,CameraF);
        }
        Collected.CloudSeconds=this.CloudClock.Seconds;
        Collected.OriginMovedMeters=this.MeasureOriginMove();
        // M0110：グローバル距離場のボクセルはワールドグリッドに配置する。カメラを描画空間の原点とする。
        if(Collected.DistanceField is {}Field&&this.HasCameraPose
            &&WorldVoxelGrid.TryLocate(this.CameraFrameLocalOrigin.M41,Field.VoxelSizeMeters,out var VoxelR,out var RemainderR)
            &&WorldVoxelGrid.TryLocate(this.CameraFrameLocalOrigin.M42,Field.VoxelSizeMeters,out var VoxelU,out var RemainderU)
            &&WorldVoxelGrid.TryLocate(this.CameraFrameLocalOrigin.M43,Field.VoxelSizeMeters,out var VoxelF,out var RemainderF)){
            Collected.DistanceFieldOriginVoxel=new LongVector3(VoxelR,VoxelU,VoxelF);
            Collected.DistanceFieldOriginRemainder=new Vector3(RemainderR,RemainderU,RemainderF);
        }
        var Settings=Collected.Build();
        if(!Settings.IsValid){
            Collected.InvalidReason="EnvironmentLightingSettings";
            Settings=EnvironmentLightingSettings.Legacy;
        }
        if(this.EditorEffects!=AIGameEngine.Contracts.RenderPreviewEffects.All){
            Settings=EnvironmentCollection.Limit(Settings,this.EditorEffects);
            // 単純な高さの霧は環境の設定とは別に送られているので、ここで消す。
            if((this.EditorEffects&AIGameEngine.Contracts.RenderPreviewEffects.Fog)==0){Renderer.SetFog(default);}
        }
        Renderer.SetEnvironmentLighting(Settings);
        Renderer.SetMaterialTime(this.CloudClock.Seconds,this.LastFrameSeconds);
        if(this.HasCameraPose&&this.CameraFrameLocalOrigin.M42.TryToSingle(out var Altitude)){
            Renderer.SetCameraAltitude(Altitude);
            // カメラは描画空間の原点なので、描画空間の高さもここから始まる。
            Renderer.SetRenderOriginAltitude(Altitude);
        }
        // M0132: 仮想シャドウの格子は 1,024 m の区画の角に固定する。カメラが描画空間の原点なので、区画の中のカメラの位置が描画の原点のずれになる。
        if(this.HasCameraPose
            &&WorldVoxelGrid.TryLocate(this.CameraFrameLocalOrigin.M41,VirtualShadowAnchor.CellSizeMeters,out var ShadowCellR,out var ShadowOffsetR)
            &&WorldVoxelGrid.TryLocate(this.CameraFrameLocalOrigin.M42,VirtualShadowAnchor.CellSizeMeters,out var ShadowCellU,out var ShadowOffsetU)
            &&WorldVoxelGrid.TryLocate(this.CameraFrameLocalOrigin.M43,VirtualShadowAnchor.CellSizeMeters,out var ShadowCellF,out var ShadowOffsetF)){
            Renderer.SetVirtualShadowAnchor(new VirtualShadowAnchor(ShadowCellR,ShadowCellU,ShadowCellF,new Vector3(ShadowOffsetR,ShadowOffsetU,ShadowOffsetF)));
        }
        if(this.HasCameraPose){
            foreach(var (MaterialIndex,CellMeters) in this.WorldGridMaterials){
                Renderer.SetWorldGridAnchor(MaterialIndex,new Vector3(
                    ReduceToGridCell(this.CameraFrameLocalOrigin.M41,CellMeters),
                    ReduceToGridCell(this.CameraFrameLocalOrigin.M42,CellMeters),
                    ReduceToGridCell(this.CameraFrameLocalOrigin.M43,CellMeters)));
            }
        }
        // M0099：このフレームにキューへ入れた観測者インセット。空リストなら前フレームの値を消去する。エディターが
        // カメラプレビューを所有するため、エディターのビューでは観測者インセットを使わない。
        if(this.EditorCamera is null&&(this.RadialObserverPreviewCount>0||this.RadialObserverPreviewsSubmitted)){
            Renderer.SetCameraPreviews(this.RadialObserverPreviews.AsSpan(0,this.RadialObserverPreviewCount));
            this.RadialObserverPreviewsSubmitted=this.RadialObserverPreviewCount>0;
        }
        this.RadialObserverPreviewCount=0;
        if(this.SceneCaptures.Count>0||this.SceneCapturesSubmitted){
            Renderer.SetSceneCaptures(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(this.SceneCaptures));
            this.SceneCapturesSubmitted=this.SceneCaptures.Count>0;
            this.SceneCaptures.Clear();
        }
        if(Settings.SkyLight is not null&&!Collected.AmbientSubmitted){
            // 平坦なアンビエント項はスカイライトの代用。撮影済みのスカイライトがあれば置き換える。
            Renderer.SetAmbientLight(Vector3.Zero);
        }
        Collected.Reset();
    }
}
