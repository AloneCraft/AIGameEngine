using AIGameEngine.Contracts;

namespace AIGameEngine.EditorPreview.Host;

public interface IRenderPreviewSession:IDisposable {
    uint DeviceGeneration{get;}
    ulong CompletedFence{get;}
    string LastFrameHash{get;}
    RenderPreviewCameraDiagnostics[]CameraPreviewDiagnostics{get;}
    /// <summary>ランタイムビューでは <paramref name="SceneJson"/> が編集済みシーンのドキュメントとなる。他のセッションは無視する。</summary>
    void ReplaceScene(RenderPreviewScene Scene,string SceneJson);
    /// <summary>ドキュメントによって構造が変更されたため、ビルド時の構造を表示するランタイムビュー (ADR-0070 B1)。</summary>
    bool BuildRequired=>false;
    /// <summary>直前の Render で共有メモリへ書いた画像の大きさ。書いていなければ 0。</summary>
    (int Width,int Height)ImageSize=>default;
    /// <summary>その画像が、何回前の Render の内容か。</summary>
    int ImageAge=>0;
    /// <summary>Spatial デバッグパイプ上のエディターワールドの ID (M0096)。該当するワールドのないセッションでは空。</summary>
    Guid EditorSpatialWorldId=>Guid.Empty;
    /// <summary>ホストが読み込んだスケルタルアセットの要約（ADR-0090）。ない場合は null。</summary>
    RenderPreviewAssetSummary?AssetSummary=>null;
    RenderPreviewAssetBounds?StaticBounds=>null;
    void UpdateFrame(RenderPreviewFrame Frame);
    void Resize(int Width,int Height);
    void Render(bool CaptureForVerification);
}

/// <summary>
/// 分離されたプレビューセッションの所有権とコマンド順序を管理する唯一の情報源。コマンドが失敗した場合、部分適用された状態を保持せず、該当するネイティブセッションを破棄する。
/// </summary>
public sealed class RenderPreviewHostSessionTable:IDisposable {
    private readonly Func<RenderPreviewHostRequest,IRenderPreviewSession>Factory;
    private readonly Dictionary<Guid,Entry>Sessions=[];
    private bool Disposed;

    public RenderPreviewHostSessionTable(
        Func<RenderPreviewHostRequest,IRenderPreviewSession>Factory){
        this.Factory=Factory??throw new ArgumentNullException(nameof(Factory));
    }

    public RenderPreviewHostResponse Handle(RenderPreviewHostRequest Request){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        ArgumentNullException.ThrowIfNull(Request);
        string?ValidationError=RenderPreviewHostProtocol.Validate(Request);
        if(ValidationError is not null){
            return Failure(
                Request,
                Request.ProtocolVersion==RenderPreviewHostProtocol.CurrentVersion
                    ?RenderPreviewHostResultState.Failed
                    :RenderPreviewHostResultState.VersionMismatch,
                Request.ProtocolVersion==RenderPreviewHostProtocol.CurrentVersion
                    ?"PREVIEW_REQUEST_INVALID"
                    :"PREVIEW_VERSION_MISMATCH",
                ValidationError);
        }

        if(Request.Command==RenderPreviewHostCommand.Open){
            return this.Open(Request);
        }
        if(!this.Sessions.TryGetValue(Request.SessionId,out Entry?Current)){
            return Failure(Request,RenderPreviewHostResultState.SessionNotFound,
                "PREVIEW_SESSION_NOT_FOUND","The preview session does not exist.");
        }
        if(Request.Sequence!=Current.LastSequence+1){
            return Failure(Request,RenderPreviewHostResultState.StaleSequence,
                "PREVIEW_SEQUENCE_INVALID",
                $"Expected sequence {Current.LastSequence+1}, received {Request.Sequence}.",
                Current.Session);
        }

        if(Request.Command==RenderPreviewHostCommand.Swap){
            Current.LastSequence=Request.Sequence;
            return this.Swap(Request,Current);
        }

        try {
            switch(Request.Command){
                case RenderPreviewHostCommand.ReplaceScene:
                    Current.Session.ReplaceScene(Request.Scene!,Request.SceneJson);
                    break;
                case RenderPreviewHostCommand.UpdateFrame:
                    Current.Session.UpdateFrame(Request.Frame!);
                    break;
                case RenderPreviewHostCommand.Resize:
                    Current.Session.Resize(Request.Width,Request.Height);
                    break;
                case RenderPreviewHostCommand.Render:
                    if(Request.Frame is not null){ Current.Session.UpdateFrame(Request.Frame); }
                    Current.Session.Render(Request.CaptureForVerification);
                    break;
                case RenderPreviewHostCommand.Close:
                    uint Generation=Current.Session.DeviceGeneration;
                    ulong Fence=Current.Session.CompletedFence;
                    this.Sessions.Remove(Request.SessionId);
                    Current.Session.Dispose();
                    return Success(Request,Generation,Fence);
                default:
                    throw new InvalidOperationException($"Unsupported preview command {Request.Command}.");
            }
            Current.LastSequence=Request.Sequence;
            return Success(Request,Current.Session);
        } catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            this.Sessions.Remove(Request.SessionId);
            try { Current.Session.Dispose(); } catch(global::System.Exception CaughtFailure)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(CaughtFailure)) { }
            return Failure(Request,RenderPreviewHostResultState.Failed,
                "PREVIEW_COMMAND_FAILED",Error.Message);
        }
    }

    public void Dispose(){
        if(this.Disposed){ return; }
        this.Disposed=true;
        foreach(Entry Entry in this.Sessions.Values){
            try { Entry.Session.Dispose(); } catch(global::System.Exception CaughtFailure)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(CaughtFailure)) { }
        }
        this.Sessions.Clear();
    }

    /// <summary>新しい方が始められたときだけ替える。始められなければ、前のセッションをそのまま続ける。</summary>
    private RenderPreviewHostResponse Swap(RenderPreviewHostRequest Request,Entry Current){
        IRenderPreviewSession?Next=null;
        try {
            Next=this.Factory(Request)
                ??throw new InvalidOperationException("Preview session factory returned null.");
            // レベルの読み込みと最初のシステムは、描くときに初めて動く。ここまで済むまで、前のセッションを捨てない。
            Next.Render(CaptureForVerification:false);
        } catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            try { Next?.Dispose(); }
            catch(global::System.Exception Later)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Later)){ Console.Error.WriteLine($"The new game did not shut down: {Later.Message}"); }
            return Failure(Request,RenderPreviewHostResultState.Failed,"PREVIEW_SWAP_FAILED",Error.Message,Current.Session);
        }
        var Old=Current.Session;
        Current.Session=Next;
        try { Old.Dispose(); }
        catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){ Console.Error.WriteLine($"The previous game did not shut down: {Error.Message}"); }
        return Success(Request,Next);
    }

    private RenderPreviewHostResponse Open(RenderPreviewHostRequest Request){
        if(Request.Sequence!=1){
            return Failure(Request,RenderPreviewHostResultState.StaleSequence,
                "PREVIEW_SEQUENCE_INVALID","Open must use sequence 1.");
        }
        if(this.Sessions.ContainsKey(Request.SessionId)){
            return Failure(Request,RenderPreviewHostResultState.Failed,
                "PREVIEW_SESSION_EXISTS","The preview session already exists.");
        }

        IRenderPreviewSession?Session=null;
        try {
            Session=this.Factory(Request)
                ??throw new InvalidOperationException("Preview session factory returned null.");
            this.Sessions.Add(Request.SessionId,new Entry(Session,Request.Sequence));
            return Success(Request,Session);
        } catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            try { Session?.Dispose(); } catch(global::System.Exception CaughtFailure)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(CaughtFailure)) { }
            return Failure(Request,RenderPreviewHostResultState.Failed,
                "PREVIEW_OPEN_FAILED",Error.Message);
        }
    }

    private static RenderPreviewHostResponse Success(
        RenderPreviewHostRequest Request,IRenderPreviewSession Session)=>new(){
            RequestId=Request.RequestId,
            SessionId=Request.SessionId,
            Sequence=Request.Sequence,
            State=RenderPreviewHostResultState.Succeeded,
            DeviceGeneration=Session.DeviceGeneration,
            CompletedFence=Session.CompletedFence,
            FrameHash=Session.LastFrameHash,
            CameraPreviews=Session.CameraPreviewDiagnostics,
            BuildRequired=Session.BuildRequired,
            ImageWidth=Session.ImageSize.Width,
            ImageHeight=Session.ImageSize.Height,
            ImageAge=Session.ImageAge,
            UnreleasedGames=GameAssemblies.Unreleased,
            EditorSpatialWorldId=Session.EditorSpatialWorldId,
            AssetSummary=Session.AssetSummary,
            StaticBounds=Session.StaticBounds,
        };

    private static RenderPreviewHostResponse Success(
        RenderPreviewHostRequest Request,uint Generation,ulong Fence)=>new(){
            RequestId=Request.RequestId,
            SessionId=Request.SessionId,
            Sequence=Request.Sequence,
            State=RenderPreviewHostResultState.Succeeded,
            DeviceGeneration=Generation,
            CompletedFence=Fence,
            FrameHash=string.Empty,
        };

    private static RenderPreviewHostResponse Failure(
        RenderPreviewHostRequest Request,RenderPreviewHostResultState State,
        string Code,string Message,IRenderPreviewSession?Session=null)=>new(){
            RequestId=Request.RequestId,
            SessionId=Request.SessionId,
            Sequence=Request.Sequence,
            State=State,
            DeviceGeneration=Session?.DeviceGeneration??0,
            CompletedFence=Session?.CompletedFence??0,
            FrameHash=Session?.LastFrameHash??string.Empty,
            CameraPreviews=Session?.CameraPreviewDiagnostics??[],
            DiagnosticCode=Code,
            Message=Message??string.Empty,
        };

    private sealed class Entry(IRenderPreviewSession Session,ulong LastSequence) {
        public IRenderPreviewSession Session{get;set;}=Session;
        public ulong LastSequence{get;set;}=LastSequence;
    }
}
