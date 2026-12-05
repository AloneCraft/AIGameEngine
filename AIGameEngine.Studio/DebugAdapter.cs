using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
namespace AIGameEngine.Studio;
internal sealed class DebugAdapter:IDisposable{
    private readonly Process Adapter;
    private readonly CancellationTokenSource Lifetime=new();
    private readonly SemaphoreSlim Output=new(1);
    private readonly ConcurrentDictionary<int,TaskCompletionSource<JsonElement>>Pending=new();
    private readonly TaskCompletionSource Initialized=new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Task Reader;
    private int Sequence;
    private int Disposed;
    public event Action<JsonElement>?Event;
    public event Action<Exception?>?Ended;
    public DebugAdapter(string Executable){
        var Start=new ProcessStartInfo(Executable){
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,
            RedirectStandardError=true
        };
        Start.ArgumentList.Add("--interpreter=vscode");
        this.Adapter=Process.Start(Start)??throw new IOException("デバッガーを起動できません。");
        _=this.Adapter.StandardError.ReadToEndAsync(this.Lifetime.Token);
        this.Reader=this.Read();
    }
    public async Task Launch(string Assembly,IReadOnlyDictionary<string,int[]>Breakpoints,CancellationToken Token){
        await this.Request("initialize",new{
            clientID="aigameengine-studio",adapterID="coreclr",pathFormat="path",linesStartAt1=true,columnsStartAt1=true
        },Token).ConfigureAwait(false);
        var Started=this.Request("launch",new{program=Assembly,cwd=Path.GetDirectoryName(Assembly),stopAtEntry=false},Token);
        await this.Initialized.Task.WaitAsync(TimeSpan.FromSeconds(15),Token).ConfigureAwait(false);
        foreach(var(PathName,Lines)in Breakpoints){
            await this.Request("setBreakpoints",new{
                source=new{path=PathName},breakpoints=Lines.Select(Line=>new{line=Line}).ToArray()
            },Token).ConfigureAwait(false);
        }
        await this.Request("configurationDone",new{},Token).ConfigureAwait(false);
        await Started.ConfigureAwait(false);
    }
    public async Task<JsonElement>Request(string Command,object Arguments,CancellationToken Token){
        var Key=Interlocked.Increment(ref this.Sequence);
        var Completion=new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var Deadline=CancellationTokenSource.CreateLinkedTokenSource(Token,this.Lifetime.Token);
        Deadline.CancelAfter(TimeSpan.FromSeconds(15));
        this.Pending[Key]=Completion;
        try{
            var Body=JsonSerializer.SerializeToUtf8Bytes(new{seq=Key,type="request",command=Command,arguments=Arguments});
            var Header=Encoding.ASCII.GetBytes($"Content-Length: {Body.Length.ToString(CultureInfo.InvariantCulture)}\r\n\r\n");
            await this.Output.WaitAsync(Deadline.Token).ConfigureAwait(false);
            try{
                var Stream=this.Adapter.StandardInput.BaseStream;
                await Stream.WriteAsync(Header,Deadline.Token).ConfigureAwait(false);
                await Stream.WriteAsync(Body,Deadline.Token).ConfigureAwait(false);
                await Stream.FlushAsync(Deadline.Token).ConfigureAwait(false);
            }finally{this.Output.Release();}
            return await Completion.Task.WaitAsync(Deadline.Token).ConfigureAwait(false);
        }catch(OperationCanceledException)when(!Token.IsCancellationRequested&&!this.Lifetime.IsCancellationRequested){
            throw new TimeoutException($"デバッガーの {Command} が応答しませんでした。");
        }finally{this.Pending.TryRemove(Key,out _);}
    }
    private async Task Read(){
        Exception?Failure=null;
        var Token=this.Lifetime.Token;
        try{
            using var Stream=new BufferedStream(this.Adapter.StandardOutput.BaseStream);
            while(await ReadMessage(Stream,Token).ConfigureAwait(false)is{}Message){
                var Type=Message.GetProperty("type").GetString();
                if(Type=="event"){
                    if(Message.GetProperty("event").GetString()=="initialized"){this.Initialized.TrySetResult();}
                    this.Event?.Invoke(Message);
                }else if(Type=="response"&&this.Pending.TryGetValue(Message.GetProperty("request_seq").GetInt32(),out var Completion)){
                    if(Message.GetProperty("success").GetBoolean()){Completion.TrySetResult(Message);}else{string?選んだ値;
                    if(Message.TryGetProperty("message",out var Error)){
                        選んだ値=Error.GetString();
                    }else{
                        選んだ値="デバッガーの要求に失敗しました。";
                    }
                    Completion.TrySetException(new InvalidOperationException(
                        選んだ値));}
                }
            }
        }catch(OperationCanceledException)when(Token.IsCancellationRequested){}catch(Exception Error){if(!Token.IsCancellationRequested){Failure=Error;}}finally{
            var Error=Failure??new EndOfStreamException("デバッガーの接続が終了しました。");
            this.Initialized.TrySetException(Error);
            foreach(var Request in this.Pending.Values){Request.TrySetException(Error);}
            this.Ended?.Invoke(Failure);
        }
    }
    private static async Task<JsonElement?>ReadMessage(Stream Stream,CancellationToken Token){
        var Header=new byte[4096];
        var Count=0;
        while(Count<Header.Length){
            if(await Stream.ReadAsync(Header.AsMemory(Count,1),Token).ConfigureAwait(false)==0){
                if(Count==0){return null;}
                throw new EndOfStreamException();
            }
            Count++;
            if(Count>=4&&Header.AsSpan(Count-4,4).SequenceEqual("\r\n\r\n"u8)){
                var LengthHeader=Encoding.ASCII.GetString(Header,0,Count)
                    .Split("\r\n").FirstOrDefault(Line=>Line.StartsWith("Content-Length:",StringComparison.OrdinalIgnoreCase));
                if(LengthHeader==null||!int.TryParse(LengthHeader.AsSpan(15),NumberStyles.Integer,CultureInfo.InvariantCulture,out var Size)
                    ||Size is<1 or>16777216){throw new InvalidDataException("デバッガーのメッセージ長が無効です。");}
                var Body=new byte[Size];
                await Stream.ReadExactlyAsync(Body,Token).ConfigureAwait(false);
                using var Document=JsonDocument.Parse(Body);
                return Document.RootElement.Clone();
            }
        }
        throw new InvalidDataException("デバッガーのヘッダーが長すぎます。");
    }
    public void Dispose(){
        if(Interlocked.Exchange(ref this.Disposed,1)!=0){return;}
        this.Lifetime.Cancel();
        try{if(!this.Adapter.HasExited){this.Adapter.Kill(entireProcessTree:true);}}catch(InvalidOperationException){}finally{this.Adapter.Dispose();}
    }
}
