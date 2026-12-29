using System.Reflection;
using System.Security.Cryptography;
using AIGameEngine.Contracts;
using AIGameEngine.SceneAnalysis.Json;

namespace AIGameEngine.EditorPreview.Host;

/// <summary>
/// ADR-0070 B1：プレビューセッションは、ゲーム自身のランタイムを通してビルド済みゲームのワールドを表示する。ゲームアセンブリは独自のアンロード可能コンテキスト（<see cref="GameAssemblies"/>）に読み込むため、その静的データ（コンテンツルート、ランタイムビュー）はこのセッションに属し、次回のビルド時には新しく読み込まれる。ゲームが生成した <c>GeneratedEditorPreviewBridge</c> から <see cref="IRuntimePreviewBridge"/> を 1 回だけ取得し、型安全に操作する。
/// <para>
/// M0096 (ADR-0047)：同じブリッジは、編集済みシーンの第 2 のワールドであるエディターワールドも実行する。<c>[ExecuteInEditor(Realtime=true)]</c> システムは Spatial と Physics のデバッグオーバーレイ用に 15 Hz で tick する。tick と各要求は 1 つのロック内で実行されるため、ブリッジで 2 つの呼び出しが同時に実行されることはない。
/// </para>
/// </summary>
public sealed class RenderPreviewRuntimeSession:IRenderPreviewSession {
    private const string BridgeTypeName="AIGameEngine.Generated.GeneratedEditorPreviewBridge";
    private const string TransformTypeName="AIGameEngine.Entities.Transform";
    private readonly GameAssemblies Context;
    private readonly IRuntimePreviewBridge Bridge;
    private readonly RenderPreviewImage?Image;
    private readonly bool UseImageOutput;
    private RenderPreviewEffects Effects=RenderPreviewEffects.All;
    private (int Width,int Height)Size;
    private Dictionary<string,int>NodeIndexByPath=new(StringComparer.Ordinal){ ["(root)"]=0 };
    /// <summary>最後に適用したドキュメントとそのノードの先行順リスト。ドラッグ時の Transform 上書きの基準となる。</summary>
    private string DocumentText=string.Empty;
    private SceneJsonValue[]DocumentNodes=[];
    private float[]OverlayTriangles=[];
    private float[]OverlayLines=[];
    private int[]Selection=[];
    private RenderPreviewCamera Camera;
    private bool Disposed;
    private readonly object Gate=new();
    private bool EditorWorldStarted;
    private bool EditorWorldActive;
    private Timer?EditorTimer;
    private long EditorTicks;
    /// <summary>ADR-0047：エディターワールドのリアルタイムシステムは 15 Hz で tick する。</summary>
    private static readonly TimeSpan EditorTickPeriod=TimeSpan.FromTicks(TimeSpan.TicksPerSecond/15);

    /// <summary>ビューとともにエディターワールドを実行するか（ビルドにシーンまたはそのブリッジがない場合を除き実行する）。</summary>
    public bool EditorWorldRunning=>this.EditorTimer is not null;

    /// <summary>エディターワールドが実行した 15 Hz の tick 数。</summary>
    public long EditorWorldTicks=>Interlocked.Read(ref this.EditorTicks);

    public Guid EditorSpatialWorldId {
        get {
            lock(this.Gate){
                if(!this.Disposed&&this.EditorWorldStarted){
                    return this.Bridge.EditorSpatialWorldId();
                }
                return Guid.Empty;
            }
        }
    }

    private RenderPreviewRuntimeSession(
        GameAssemblies Context,
        IRuntimePreviewBridge Bridge,
        RenderPreviewCamera Camera,
        RenderPreviewImage?Image,
        bool UseImageOutput,
        (int Width,int Height)Size){
        this.Context=Context;
        this.Bridge=Bridge;
        this.Camera=Camera;
        this.Image=Image;
        this.UseImageOutput=UseImageOutput;
        this.Size=Size;
    }

    public uint DeviceGeneration=>1u;
    public ulong CompletedFence { get;private set; }
    public string LastFrameHash { get;private set; }=string.Empty;
    public RenderPreviewCameraDiagnostics[]CameraPreviewDiagnostics=>[];
    public bool BuildRequired { get;private set; }
    public (int Width,int Height)ImageSize { get;private set; }
    public int ImageAge { get;private set; }

    /// <summary><paramref name="Request"/> のランタイムビューを開く。要求にはそのビューを含める必要がある（<see cref="RenderPreviewHostRequest.RuntimeView"/> を参照）。</summary>
    public static RenderPreviewRuntimeSession Open(RenderPreviewHostRequest Request){
        ArgumentNullException.ThrowIfNull(Request);
        string?Error=RenderPreviewHostProtocol.Validate(Request);
        if(Error is not null){ throw new ArgumentException(Error,nameof(Request)); }
        return OpenUnchecked(Request);
    }

    /// <summary>シーンの名前が空なら、ゲームが最初に始めるシーンだけを開く。</summary>
    internal static RenderPreviewRuntimeSession OpenUnchecked(RenderPreviewHostRequest Request){
        RenderPreviewRuntimeView View=Request.RuntimeView
            ??throw new ArgumentException("The request does not ask for a runtime view.",nameof(Request));
        string AssemblyPath=Path.GetFullPath(View.AssemblyPath);
        string ContentDirectory;
        if(string.IsNullOrWhiteSpace(View.ContentDirectory)){
            ContentDirectory=Path.GetFullPath(Path.GetDirectoryName(AssemblyPath)!);
        }else{
            ContentDirectory=Path.GetFullPath(View.ContentDirectory);
        }
        GameAssemblies Context=GameAssemblies.Load(View,AssemblyPath);
        RenderPreviewImage?Image=null;
        try {
            IRuntimePreviewBridge Bridge=CreateBridge(Context);
            if(!Bridge.HasRuntimeView){
                throw new InvalidOperationException("The game build has no EngineHost runtime view; build it with this engine version.");
            }
            GraphicsKeeper.Keep(View.UseWarp);
            var ToImage=View.ImageName.Length>0;
            if(ToImage){ Image=new RenderPreviewImage(View.ImageName,Request.Width,Request.Height); }
            RenderPreviewRuntimeSession Session=new(Context,Bridge,Request.Scene!.Camera!,Image,ToImage,(Request.Width,Request.Height));
            string?SceneName=null;
            if(View.SceneName.Length>0){ SceneName=View.SceneName; }
            nint Surface;
            if(Image is not null){ Surface=Image.Handle; }else{ Surface=(nint)Request.SurfaceHandle; }
            if(!Bridge.InitializeRuntimeView(SceneName,ContentDirectory,Surface,Request.Width,Request.Height,View.UseWarp)){
                throw new InvalidOperationException($"The game build does not contain the scene '{View.SceneName}'; build the project to show it.");
            }
            if(ToImage&&Image is not null){
                Bridge.SetRuntimeViewImage(Image.Pixels,RenderPreviewImage.Capacity);
            }
            if(Request.SceneJson.Length>0){ Session.ApplySceneDocument(Request.SceneJson); }
            if(SceneName is not null){ Session.StartEditorWorld(SceneName); }
            return Session;
        } catch {
            Image?.Dispose();
            Context.Unload();
            throw;
        }
    }

    private static IRuntimePreviewBridge CreateBridge(GameAssemblies Context){
        Type BridgeType=Context.Game.GetType(BridgeTypeName,throwOnError:false)
            ??throw new InvalidOperationException("The game build has no Scene Designer runtime view; build it with this engine version.");
        MethodInfo Factory=BridgeType.GetMethod("CreateBridge",BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public)
            ??throw new InvalidOperationException("The game build's runtime view has no CreateBridge; build it with this engine version.");
        try {
            if(Factory.Invoke(null,null) is IRuntimePreviewBridge Bridge){
                return Bridge;
            }
            throw new InvalidOperationException("The game build's runtime view returned an incompatible bridge contract.");
        } catch(TargetInvocationException Error)when(Error.InnerException is not null){
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(Error.InnerException).Throw();
            throw;
        }
    }

    /// <summary>
    /// <paramref name="SceneName"/> のエディターワールドを開始する。失敗した場合はワールドなしでビューを動かし続ける。オーバーレイはデータ元を失うが、画像表示には影響しない。
    /// </summary>
    private void StartEditorWorld(string?SceneName){
        try {
            if(!this.Bridge.InitializeEditorWorld(SceneName)){ return; }
        } catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            Console.Error.WriteLine($"The editor world did not start: {Error.Message}");
            return;
        }
        this.EditorWorldStarted=true;
        this.EditorWorldActive=true;
        this.EditorTimer=new Timer(this.TickEditorWorld,null,EditorTickPeriod,EditorTickPeriod);
    }

    private void TickEditorWorld(object?_){
        // Periodic callbacks must not occupy the pool while rendering awaits asynchronous content I/O.
        if(!Monitor.TryEnter(this.Gate)){ return; }
        try {
            if(this.Disposed||!this.EditorWorldActive){ return; }
            try {
                this.Bridge.TickEditorWorldRealtime();
                Interlocked.Increment(ref this.EditorTicks);
            } catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
                // 障害状態になったエディターワールドは tick を停止するが、ビューは動作を続ける。
                Console.Error.WriteLine($"The editor world stopped: {Error.Message}");
                this.EditorWorldActive=false;
            }
        } finally { Monitor.Exit(this.Gate); }
    }

    /// <summary>
    /// 実行中のワールドへ編集済みドキュメントの値を適用する。ワールドの構造はビルド時のまま維持する。ビルドに存在しないノードやコンポーネントがあれば <see cref="BuildRequired"/> を設定し、その値の適用は次回のビルドまで待つ。読み取り不能なドキュメントの場合は何も変更しない。
    /// </summary>
    public void ReplaceScene(RenderPreviewScene Scene,string SceneJson){
        lock(this.Gate){
            if(SceneJson.Length>0){ this.ApplySceneDocument(SceneJson); }
        }
    }

    private void ApplySceneDocument(string SceneJson){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        SceneJsonValue[]Nodes;
        try {
            var Document=SceneJsonReader.Parse(SceneJson);
            Nodes=[.. PreOrder(Document.Get("root")
                ??throw new SceneJsonException("The scene document has no root.",0))];
        } catch(SceneJsonException){
            return;
        }
        SceneJsonValue?RootNode=null;
        if(Nodes.Length>0){ RootNode=Nodes[0]; }
        this.NodeIndexByPath=NodePaths(RootNode);
        this.DocumentText=SceneJson;
        this.DocumentNodes=Nodes;
        var Stale=Nodes.Length!=this.Bridge.RuntimeViewNodeCount();
        for(var Index=0;Index<Nodes.Length&&!Stale;Index++){
            foreach(var Component in Nodes[Index].Get("components")?.Items??[]){
                var TypeName=Component.Get("type")?.Text??string.Empty;
                if(this.FindType(TypeName) is not { }Type){
                    Stale=true;
                    break;
                }
                object Value;
                try {
                    Value=SceneJsonRuntimeValues.Component(Type,Component.Get("members")??SceneJsonReader.Parse("{}"),Type.Name,this.Bridge.ParseRuntimeLogicalScalar);
                } catch(InvalidOperationException){
                    // ジェネレーターはドキュメントのエラーを報告する。ビューは最後に正常だった値を維持する。
                    continue;
                }
                if(!this.Bridge.TrySetRuntimeViewComponent(Index,Value)){
                    Stale=true;
                    break;
                }
            }
        }
        this.BuildRequired=Stale;
    }

    /// <summary>ゲームビルドから見たコンポーネント型。ゲーム独自のコンテキストに読み込まれたアセンブリから取得する。</summary>
    private Type?FindType(string FullName)=>SceneJsonRuntimeValues.FindType(this.Context.All,FullName);

    /// <summary>デザイナーのノードパス（"(root)"、"0"、"0/1"）を先行順インデックスへ対応付けたもの。</summary>
    private static Dictionary<string,int>NodePaths(SceneJsonValue?Root){
        Dictionary<string,int>Paths=new(StringComparer.Ordinal);
        void Visit(SceneJsonValue Node,string Path){
            string Key;
            if(Path.Length==0){ Key="(root)"; }else{ Key=Path; }
            Paths[Key]=Paths.Count;
            var Children=Node.Get("children")?.Items??[];
            for(var Index=0;Index<Children.Count;Index++){
                string ChildPath;
                if(Path.Length==0){ ChildPath=Index.ToString(System.Globalization.CultureInfo.InvariantCulture); }
                else{ ChildPath=Path+"/"+Index.ToString(System.Globalization.CultureInfo.InvariantCulture); }
                Visit(Children[Index],ChildPath);
            }
        }
        if(Root is not null){ Visit(Root,string.Empty); }
        return Paths;
    }

    private static IEnumerable<SceneJsonValue>PreOrder(SceneJsonValue Node){
        yield return Node;
        foreach(var Child in Node.Get("children")?.Items??[]){
            foreach(var Descendant in PreOrder(Child)){ yield return Descendant; }
        }
    }

    /// <summary>
    /// Designer のカメラ、ギズモ、選択状態。ランタイムはカメラ基準でレンダリングするため、ワールド空間のギズモはカメラ位置分だけずれる。選択状態はノードパスをドキュメントのノード順へ対応付ける。
    /// </summary>
    public void UpdateFrame(RenderPreviewFrame Frame){
        ArgumentNullException.ThrowIfNull(Frame);
        lock(this.Gate){ this.UpdateFrameLocked(Frame); }
    }

    private void UpdateFrameLocked(RenderPreviewFrame Frame){
        this.Camera=Frame.Camera??throw new ArgumentException("A frame requires a camera.",nameof(Frame));
        this.Effects=Frame.Effects;
        this.OverlayTriangles=CameraRelative(Frame.OverlayTriangles,this.Camera.Position);
        this.OverlayLines=CameraRelative(Frame.OverlayLines,this.Camera.Position);
        List<int>SelectedIndices=[];
        foreach(var Object in Frame.Objects){
            if(Object.SelectionWeight>0f&&this.NodeIndexByPath.TryGetValue(Object.ObjectId,out var Index)&&Index>=0){
                SelectedIndices.Add(Index);
            }
        }
        this.Selection=[.. SelectedIndices.Distinct().Order()];
        this.ApplyTransformOverrides(Frame.TransformOverrides??[]);
        this.LastFrameHash=string.Empty;
    }

    /// <summary>
    /// M0096：ギズモのドラッグで得た Transform を、実行中ワールドのドキュメント上の Transform に適用する。Position、Rotation、Scale だけを置き換え、座標系やその他のメンバーは維持する。ゲームの Presentation システムが、他の値の編集と同様にレンダラーへ伝える。
    /// </summary>
    private void ApplyTransformOverrides(RenderPreviewTransformOverride[]Overrides){
        if(Overrides.Length==0||this.FindType(TransformTypeName) is not { }Type){ return; }
        foreach(var Override in Overrides){
            if(!this.NodeIndexByPath.TryGetValue(Override.ObjectId,out var Index)||Index>=this.DocumentNodes.Length){ continue; }
            var Component=(this.DocumentNodes[Index].Get("components")?.Items??[])
                .FirstOrDefault(static Item=>string.Equals(Item.Get("type")?.Text,TransformTypeName,StringComparison.Ordinal));
            if(Component is null){ continue; }
            object Value;
            try {
                Value=SceneJsonRuntimeValues.Component(Type,this.OverriddenMembers(Component.Get("members"),Override),Type.Name,this.Bridge.ParseRuntimeLogicalScalar);
            } catch(Exception Error)when(Error is InvalidOperationException or SceneJsonException){
                continue;
            }
            this.Bridge.TrySetRuntimeViewComponent(Index,Value);
        }
    }

    private SceneJsonValue OverriddenMembers(SceneJsonValue?Members,RenderPreviewTransformOverride Override){
        static string Number(float Value)=>Value.ToString("R",System.Globalization.CultureInfo.InvariantCulture);
        var Text=new System.Text.StringBuilder("{");
        foreach(var Member in Members?.Properties??[]){
            if(Member.Name is "Position" or "Rotation" or "Scale"){ continue; }
            Text.Append('"').Append(Member.Name).Append("\":").Append(this.DocumentText,Member.Value.Start,Member.Value.End-Member.Value.Start).Append(',');
        }
        Text.Append("\"Position\":{\"R\":").Append(Number(Override.Position[0])).Append(",\"U\":").Append(Number(Override.Position[1])).Append(",\"F\":").Append(Number(Override.Position[2])).Append("},");
        Text.Append("\"Rotation\":{\"R\":").Append(Number(Override.Rotation[0])).Append(",\"U\":").Append(Number(Override.Rotation[1])).Append(",\"F\":").Append(Number(Override.Rotation[2])).Append(",\"W\":").Append(Number(Override.Rotation[3])).Append("},");
        Text.Append("\"Scale\":{\"R\":").Append(Number(Override.Scale[0])).Append(",\"U\":").Append(Number(Override.Scale[1])).Append(",\"F\":").Append(Number(Override.Scale[2])).Append("}}");
        return SceneJsonReader.Parse(Text.ToString());
    }

    private static float[]CameraRelative(RenderPreviewOverlayVertex[]Vertices,float[]Camera){
        var Values=new float[Vertices.Length*7];
        for(var Index=0;Index<Vertices.Length;Index++){
            var At=Index*7;
            Values[At]=Vertices[Index].Position[0]-Camera[0];
            Values[At+1]=Vertices[Index].Position[1]-Camera[1];
            Values[At+2]=Vertices[Index].Position[2]-Camera[2];
            Vertices[Index].Color.AsSpan(0,4).CopyTo(Values.AsSpan(At+3,4));
        }
        return Values;
    }

    public void Resize(int Width,int Height){
        if(Width==0&&Height==0){ return; }
        lock(this.Gate){
            if(this.Image is not null&&(long)Width*Height>RenderPreviewHostProtocol.MaximumImagePixels){
                throw new ArgumentOutOfRangeException(nameof(Width),"The preview image is too large.");
            }
            this.Bridge.ResizeRuntimeView(Width,Height);
            this.Size=(Width,Height);
            this.ImageSize=default;
            this.LastFrameHash=string.Empty;
        }
    }

    public void Render(bool CaptureForVerification){
        lock(this.Gate){ this.RenderLocked(CaptureForVerification); }
    }

    private void RenderLocked(bool CaptureForVerification){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        RenderPreviewCamera Camera=this.Camera;
        // レベルの読み込み前（最初のフレーム）にはレンダラーがまだない。次のフレームで表示される。
        this.Bridge.SetRuntimeViewOverlay(this.OverlayTriangles,this.OverlayLines);
        this.Bridge.SetRuntimeViewSelection(this.Selection);
        if(this.UseImageOutput){ this.Bridge.SetRuntimeViewEffects((int)this.Effects); }
        if(!this.Bridge.RenderRuntimeView(
            Camera.Position[0],Camera.Position[1],Camera.Position[2],
            Camera.Rotation[0],Camera.Rotation[1],Camera.Rotation[2],Camera.Rotation[3],
            Camera.FovYRadians,Camera.NearZ,Camera.FarZ)){
            throw new InvalidOperationException("The game's runtime view stopped.");
        }
        this.CompletedFence++;
        if(this.UseImageOutput){
            var Age=this.Bridge.TakeRuntimeViewImageAge();
            if(Age>=0){
                this.ImageSize=this.Size;
                this.ImageAge=Age;
            }else{
                this.ImageSize=default;
                this.ImageAge=0;
            }
        }
        if(CaptureForVerification){
            byte[]Pixels=this.Bridge.CaptureRuntimeViewPixels()
                ??throw new InvalidOperationException("The game's runtime view has no level to capture.");
            this.LastFrameHash=Convert.ToHexString(SHA256.HashData(Pixels));
        }
    }

    public void Dispose(){
        lock(this.Gate){
            if(this.Disposed){ return; }
            this.Disposed=true;
            this.EditorWorldActive=false;
        }
        // 実行中の tick が終わるのを待つ。Disposed フラグが次の tick を停止する。
        using(var Stopped=new ManualResetEvent(false)){
            if(this.EditorTimer?.Dispose(Stopped)==true){ Stopped.WaitOne(TimeSpan.FromSeconds(5)); }
        }
        lock(this.Gate){
            try {
                if(this.EditorWorldStarted){
                    try { this.Bridge.ShutdownEditorWorld(); } catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){ Console.Error.WriteLine($"The editor world did not shut down: {Error.Message}"); }
                }
                this.Bridge.ShutdownRuntimeView();
            } finally {
                this.Image?.Dispose();
                this.Context.Unload();
            }
        }
    }
}
