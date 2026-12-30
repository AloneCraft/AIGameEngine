using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Threading;
using AIGameEngine.Contracts;

namespace AIGameEngine.Editor;

internal enum RenderPreviewHostClientState:byte{
    Created,
    Ready,
    Faulted,
    Disposed,
}

internal sealed class RenderPreviewHostException:Exception{
    internal RenderPreviewHostException(
        string Message,bool RequiresFreshSurfaceGeneration,Exception?InnerException=null,
        bool SessionTerminated=true)
        :base(Message,InnerException){
        this.RequiresFreshSurfaceGeneration=RequiresFreshSurfaceGeneration;
        this.SessionTerminated=SessionTerminated;
    }

    internal bool RequiresFreshSurfaceGeneration{get;}
    internal bool SessionTerminated{get;}
}

/// <summary>
/// 分離された Render Server session 1つ分の エディター側 state source。transport の失敗は終端エラーです。異常終了した DXGI 所有プロセスが古い HWND を使用不能にし、新しい swap chain を作れなくなる可能性があるためです。復旧時には新しい client と surface generation の両方を作成します。
/// </summary>
internal sealed class RenderPreviewHostClient:IDisposable{
    private readonly Guid SessionId;
    private readonly Func<RenderPreviewHostRequest,RenderPreviewHostResponse>SendRequest;
    private readonly Action DisposeTransport;
    private readonly Action AbortTransport;
    private ulong Sequence;
    private int TransportDisposed;

    internal RenderPreviewHostClient(
        Guid SessionId,
        Func<RenderPreviewHostRequest,RenderPreviewHostResponse>SendRequest,
        Action DisposeTransport,
        int?ProcessId=null,Action?AbortTransport=null){
        if(SessionId==Guid.Empty){throw new ArgumentException("Session ID is required.",nameof(SessionId));}
        this.ProcessId=ProcessId;
        this.SessionId=SessionId;
        this.SendRequest=SendRequest??throw new ArgumentNullException(nameof(SendRequest));
        this.DisposeTransport=DisposeTransport??throw new ArgumentNullException(nameof(DisposeTransport));
        this.AbortTransport=AbortTransport??this.DisposeTransport;
    }

    internal RenderPreviewHostClientState State{get;private set;}=RenderPreviewHostClientState.Created;

    /// <summary>host プロセス。runtime view の render server も editor world を実行し、その debug pipe を提供します（M0096）。</summary>
    internal int?ProcessId{get;}

    /// <param name="ResponseTimeout">
    /// 1回のリクエストに許される処理時間。runtime view（ADR-0070 B1）はゲームのレベルをロードするため、ゲーム自身の起動と同程度の時間がかかります。省略時は15秒です。
    /// </param>
    internal static RenderPreviewHostClient Start(string HostPath,TimeSpan?ResponseTimeout=null){
        RenderPreviewHostProcessTransport Transport=new(HostPath,ResponseTimeout??TimeSpan.FromSeconds(15));
        try{
            return new RenderPreviewHostClient(
                Guid.NewGuid(),Transport.Send,Transport.Dispose,Transport.ProcessId,Transport.Abort);
        }catch{
            Transport.Dispose();
            throw;
        }
    }

    /// <param name="RuntimeView">ADR-0070 B1：<paramref name="Scene"/> の代わりにビルド済みゲームの world を描画します。</param>
    /// <param name="SceneJson">編集対象シーンのドキュメント。runtime view はその値を適用します。</param>
    internal RenderPreviewHostResponse Open(
        long SurfaceHandle,int Width,int Height,string ShaderArtifactPath,RenderPreviewScene Scene,
        RenderPreviewRuntimeView?RuntimeView=null,string SceneJson=""){
        if(this.State!=RenderPreviewHostClientState.Created){
            throw new InvalidOperationException("Preview client can only be opened once.");
        }
        RenderPreviewHostResponse Response=this.Send(new RenderPreviewHostRequest{
            RequestId=Guid.NewGuid(),
            SessionId=this.SessionId,
            Sequence=++this.Sequence,
            Command=RenderPreviewHostCommand.Open,
            SurfaceHandle=SurfaceHandle,
            Width=Width,
            Height=Height,
            ShaderArtifactPath=ShaderArtifactPath??string.Empty,
            Scene=Scene,
            RuntimeView=RuntimeView,
            SceneJson=SceneJson??string.Empty,
        });
        this.State=RenderPreviewHostClientState.Ready;
        return Response;
    }

    /// <summary>プロセスを残したまま、新しいゲームに替える。失敗しても前のゲームは動き続け、続けて使える。</summary>
    internal RenderPreviewHostResponse Swap(int Width,int Height,string ShaderArtifactPath,RenderPreviewScene Scene,RenderPreviewRuntimeView RuntimeView,string SceneJson){
        this.EnsureReady();
        return this.Send(new RenderPreviewHostRequest{
            RequestId=Guid.NewGuid(),
            SessionId=this.SessionId,
            Sequence=++this.Sequence,
            Command=RenderPreviewHostCommand.Swap,
            Width=Width,
            Height=Height,
            ShaderArtifactPath=ShaderArtifactPath,
            Scene=Scene,
            RuntimeView=RuntimeView,
            SceneJson=SceneJson,
        },responseFailureIsTerminal:false);
    }

    internal RenderPreviewHostResponse ReplaceScene(RenderPreviewScene Scene,string SceneJson=""){
        this.EnsureReady();
        return this.Send(new RenderPreviewHostRequest{
            RequestId=Guid.NewGuid(),
            SessionId=this.SessionId,
            Sequence=++this.Sequence,
            Command=RenderPreviewHostCommand.ReplaceScene,
            Scene=Scene,
            SceneJson=SceneJson??string.Empty,
        });
    }

    internal RenderPreviewHostResponse Resize(int Width,int Height){
        this.EnsureReady();
        return this.Send(new RenderPreviewHostRequest{
            RequestId=Guid.NewGuid(),
            SessionId=this.SessionId,
            Sequence=++this.Sequence,
            Command=RenderPreviewHostCommand.Resize,
            Width=Width,
            Height=Height,
        });
    }

    internal RenderPreviewHostResponse UpdateFrame(RenderPreviewFrame Frame){
        this.EnsureReady();
        return this.Send(new RenderPreviewHostRequest{
            RequestId=Guid.NewGuid(),
            SessionId=this.SessionId,
            Sequence=++this.Sequence,
            Command=RenderPreviewHostCommand.UpdateFrame,
            Frame=Frame,
        });
    }

    /// <summary>1 コマ描く。<paramref name="frame"/> を渡すと、同じ往復でカメラなどを更新してから描く。</summary>
    internal RenderPreviewHostResponse Render(bool captureForVerification,RenderPreviewFrame?frame=null){
        this.EnsureReady();
        return this.Send(new RenderPreviewHostRequest{
            RequestId=Guid.NewGuid(),
            SessionId=this.SessionId,
            Sequence=++this.Sequence,
            Command=RenderPreviewHostCommand.Render,
            CaptureForVerification=captureForVerification,
            Frame=frame,
        });
    }

    internal void Close(){
        if(this.State==RenderPreviewHostClientState.Disposed){return;}
        if(this.State==RenderPreviewHostClientState.Ready){
            try{
                this.Send(new RenderPreviewHostRequest{
                    RequestId=Guid.NewGuid(),
                    SessionId=this.SessionId,
                    Sequence=++this.Sequence,
                    Command=RenderPreviewHostCommand.Close,
                });
            }catch(RenderPreviewHostException){
                // 終端状態はすでに記録されています。破棄時には子プロセスを解放する必要があります。
            }
        }
        this.State=RenderPreviewHostClientState.Disposed;
        this.ReleaseTransport();
    }

    public void Dispose()=>this.Close();
    /// <summary>別スレッドの送信が完了しない場合に、所有するホストだけを停止する。以後 Close は送信しない。</summary>
    internal void Abort(){
        this.State=RenderPreviewHostClientState.Faulted;
        this.ReleaseTransport(Abort:true);
    }

    private RenderPreviewHostResponse Send(
        RenderPreviewHostRequest Request,bool responseFailureIsTerminal=true){
        try{
            RenderPreviewHostResponse Response=this.SendRequest(Request)
                ??throw new InvalidOperationException("Preview host returned no response.");
            if(Response.ProtocolVersion!=RenderPreviewHostProtocol.CurrentVersion
                ||Response.RequestId!=Request.RequestId
                ||Response.SessionId!=Request.SessionId
                ||Response.Sequence!=Request.Sequence){
                throw new RenderPreviewHostException(
                    "Preview host response correlation failed.",
                    RequiresFreshSurfaceGeneration:true);
            }
            if(Response.State!=RenderPreviewHostResultState.Succeeded){
                bool Fresh=Response.State is RenderPreviewHostResultState.HostCrashed;
                bool Terminal=responseFailureIsTerminal||Fresh
                    ||Response.State is not RenderPreviewHostResultState.Failed;
                throw new RenderPreviewHostException(
                    $"{Response.DiagnosticCode}: {Response.Message}",Fresh,
                    InnerException:null,SessionTerminated:Terminal);
            }
            return Response;
        }catch(RenderPreviewHostException Error){
            if(Error.SessionTerminated){this.Fault();}
            throw;
        }catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            this.Fault();
            throw new RenderPreviewHostException(
                $"Preview host transport failed: {Error.Message}",
                RequiresFreshSurfaceGeneration:true,Error);
        }
    }

    private void EnsureReady(){
        if(this.State!=RenderPreviewHostClientState.Ready){
            throw new InvalidOperationException($"Preview client is not ready: {this.State}.");
        }
    }

    private void Fault(){
        this.State=RenderPreviewHostClientState.Faulted;
        this.ReleaseTransport();
    }

    private void ReleaseTransport(bool Abort=false){
        if(Abort){
            Interlocked.Exchange(ref this.TransportDisposed,1);
            this.AbortTransport();
            return;
        }
        if(Interlocked.Exchange(ref this.TransportDisposed,1)==0){this.DisposeTransport();}
    }
}

internal static class PreviewHostProcessStartInfo{
    internal static ProcessStartInfo Create(
        string HostPath,string HostArguments,string?WorkingDirectory=null,
        int?ParentProcessId=null){
        if(string.IsNullOrWhiteSpace(HostPath)||!File.Exists(HostPath)){
            throw new FileNotFoundException("Render Preview Host was not found.",HostPath);
        }
        int OwnerProcessId;
        if(ParentProcessId is {}ExplicitOwner){
            OwnerProcessId=ExplicitOwner;
        }else{
            using Process CurrentProcess=Process.GetCurrentProcess();
            OwnerProcessId=CurrentProcess.Id;
        }
        if(OwnerProcessId<=0){
            throw new ArgumentOutOfRangeException(nameof(ParentProcessId));
        }
        string FullPath=Path.GetFullPath(HostPath);
        bool IsDll=string.Equals(
            Path.GetExtension(FullPath),".dll",StringComparison.OrdinalIgnoreCase);
        string OwnedArguments=$"{HostArguments} --parent-process-id {OwnerProcessId}";
        return new ProcessStartInfo(
            IsDll?"dotnet":FullPath,
            IsDll?$"{Quote(FullPath)} {OwnedArguments}":OwnedArguments){
            UseShellExecute=false,
            CreateNoWindow=true,
            WorkingDirectory=string.IsNullOrWhiteSpace(WorkingDirectory)
                ?Path.GetDirectoryName(FullPath)??Environment.CurrentDirectory
                :Path.GetFullPath(WorkingDirectory),
        };
    }

    internal static bool IsStudioHost(string HostPath)=>
        string.Equals(Path.GetFileNameWithoutExtension(HostPath),"Studio.Desktop",StringComparison.OrdinalIgnoreCase);

    internal static string Quote(string Value)=>
        string.Concat((char)34,Value,(char)34);
}

internal sealed class RenderPreviewHostProcessTransport:IDisposable{
    private readonly string PipeName=$"AIGameEngine.Preview.{Guid.NewGuid():N}";
    private readonly Process Process;
    private int Disposed;
    private int StopStarted;
    private readonly ManualResetEventSlim StopCompleted=new(initialState:false);
    private Exception?StopFailure;
    private bool ConnectedOnce;
    private readonly TimeSpan ResponseTimeout;

    internal RenderPreviewHostProcessTransport(string HostPath,TimeSpan ResponseTimeout){
        this.ResponseTimeout=ResponseTimeout;
        string Mode=PreviewHostProcessStartInfo.IsStudioHost(HostPath)?"--preview-host ":"";
        ProcessStartInfo StartInfo=PreviewHostProcessStartInfo.Create(
            HostPath,$"{Mode}--render-server {PreviewHostProcessStartInfo.Quote(this.PipeName)}");
        this.Process=Process.Start(StartInfo)
            ??throw new InvalidOperationException("Render Preview Host did not start.");
    }

    internal int ProcessId=>this.Process.Id;

    internal RenderPreviewHostResponse Send(RenderPreviewHostRequest Request){
        if(Volatile.Read(ref this.Disposed)!=0){throw new ObjectDisposedException(nameof(RenderPreviewHostProcessTransport));}
        using NamedPipeClientStream Pipe=new(
            ".",this.PipeName,PipeDirection.InOut,PipeOptions.Asynchronous);
        Connect(Pipe,this.Process,this.ConnectedOnce?TimeSpan.FromSeconds(2):TimeSpan.FromSeconds(10));
        this.ConnectedOnce=true;
        using var Limit=new CancellationTokenSource(this.ResponseTimeout);
        AIGameEngine.Bridge.Hosting.BridgeWireMessage.WriteAsync(Pipe,Request,Limit.Token).GetAwaiter().GetResult();
        return AIGameEngine.Bridge.Hosting.BridgeWireMessage.ReadAsync<RenderPreviewHostResponse>(Pipe,Limit.Token).GetAwaiter().GetResult();
    }

    public void Dispose()=>this.Stop(Abort:false);
    internal void Abort()=>this.Stop(Abort:true);
    private void Stop(bool Abort){
        Volatile.Write(ref this.Disposed,1);
        if(Interlocked.CompareExchange(ref this.StopStarted,1,0)!=0){
            if(!this.StopCompleted.Wait(TimeSpan.FromSeconds(12))){
                throw new TimeoutException("Preview host termination did not complete.");
            }
            if(this.StopFailure is not null){throw new IOException("Preview host termination failed.",this.StopFailure);}
            return;
        }
        try{
            if(!this.Process.HasExited&&(Abort||!this.Process.WaitForExit(1_000))){
                this.Process.Kill();
                // GPU の記憶を OS が片付け終わるまで、プロセスは残る。混んでいると 1 秒を超える。
                if(!this.Process.WaitForExit(10_000)){
                    throw new TimeoutException("Preview host did not exit after termination.");
                }
            }
        }catch(InvalidOperationException Error){
            bool Exited;
            try{Exited=this.Process.HasExited;}
            catch(InvalidOperationException){Exited=false;}
            if(!Exited){
                this.StopFailure=Error;
                throw new IOException("Preview host termination could not be verified.",Error);
            }
        }catch(Exception Error){
            this.StopFailure=Error;
            throw;
        }finally{
            this.Process.Dispose();
            this.StopCompleted.Set();
        }
    }

    private static void Connect(NamedPipeClientStream Pipe,Process Process,TimeSpan Timeout){
        DateTime Deadline=DateTime.UtcNow+Timeout;
        while(true){
            if(Process.HasExited){
                throw new IOException($"Render Preview Host exited with code {Process.ExitCode}.");
            }
            try{
                Pipe.Connect(100);
                return;
            }catch(TimeoutException)when(DateTime.UtcNow<Deadline){
                Thread.Sleep(25);
            }
        }
    }
}
