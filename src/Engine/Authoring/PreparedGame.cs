using System.Buffers.Binary;
using System.Diagnostics;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring;

/// <summary>
/// 「実行」のために裏で起動しておくプロセス。ゲームを渡すとすぐに始まり、窓は普通の実行と同じように別に出る。
/// 使わずに <see cref="Dispose"/> すると終わる。始めた後のゲームは、Studio を閉じても動き続ける。
/// 動かす側は <c>tools/EditorPreview.Host/GameRunner.cs</c>。
/// </summary>
public sealed class PreparedGame:IDisposable{
    private readonly Process Child;
    private readonly string AssemblyPath;
    private readonly string Written;
    private bool Started;
    public int ProcessId=>this.Child.Id;
    /// <summary>ゲームが終わるまでに書いた、誤りの文字。Studio が先に閉じても、ゲームは続く。</summary>
    public Task<string> Errors{get;}
    private PreparedGame(Process Child,string AssemblyPath){
        (this.Child,this.AssemblyPath,this.Written)=(Child,AssemblyPath,new GameVersion(AssemblyPath,null).BuiltStamp());
        this.Errors=Ends(Child.StandardError);
    }

    /// <summary>最初と最後に残す、文字の数。</summary>
    internal const int KeptEnd=64*1024;
    /// <summary>
    /// 終わりまで読み、最初と最後だけを残す。毎コマ注意を書くゲームを長く動かしても、メモリが増え続けない。
    /// 読むのを止めると、相手が書く所で止まってしまう。
    /// </summary>
    internal static async Task<string> Ends(TextReader From){
        var (Part,Head,Tail)=(new char[4096],new System.Text.StringBuilder(),new System.Text.StringBuilder());
        var Cut=0L;
        while(await From.ReadAsync(Part) is >0 and var Count){
            var First=Math.Min(Count,KeptEnd-Head.Length);
            Head.Append(Part,0,First);
            Tail.Append(Part,First,Count-First);
            if(Tail.Length>=KeptEnd*2){
                Cut+=Tail.Length-KeptEnd;
                Tail.Remove(0,Tail.Length-KeptEnd);
            }
        }
        if(Tail.Length>KeptEnd){
            Cut+=Tail.Length-KeptEnd;
            Tail.Remove(0,Tail.Length-KeptEnd);
        }
        if(Cut>0){Head.AppendLine().Append(T("（途中の ","("," (","（省略了中间的 ","(중간의 ")).Append(Cut).AppendLine(T(" 文字を省きました）"," characters omitted)"," caracteres omitidos)"," 个字符）","자를 생략했습니다)"));}
        return Head.Append(Tail).ToString();
    }

    /// <param name="Host">EditorPreview.Host.dll の場所。</param>
    /// <param name="AssemblyPath">ビルドしたゲームの dll。</param>
    /// <param name="Configure">環境変数などを足す。試験で使う。</param>
    /// <param name="Warm">作ってある版を裏で少し描いておく。その版が終わらない処理を持つときは、描かずに始める。</param>
    public static PreparedGame Start(string Host,string AssemblyPath,Action<ProcessStartInfo>? Configure=null,bool Warm=true){
        var Folder=Path.GetDirectoryName(AssemblyPath)!;
        var Info=new ProcessStartInfo("dotnet"){WorkingDirectory=Path.GetDirectoryName(Host)!,UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardError=true,StandardErrorEncoding=System.Text.Encoding.UTF8};
        // GC やスレッド数など、起動の時に決まる設定は、ゲームのものを使う。
        var Prefix=string.Equals(Path.GetFileNameWithoutExtension(Host),"Studio.Desktop",StringComparison.OrdinalIgnoreCase)
            ?new[]{"exec","--runtimeconfig",Path.ChangeExtension(AssemblyPath,".runtimeconfig.json"),Host,"--preview-host","--run-game",Folder,Path.GetFileName(AssemblyPath)}
            :new[]{"exec","--runtimeconfig",Path.ChangeExtension(AssemblyPath,".runtimeconfig.json"),Host,"--run-game",Folder,Path.GetFileName(AssemblyPath)};
        foreach(var Item in Prefix){Info.ArgumentList.Add(Item);}
        if(!Warm){Info.ArgumentList.Add("--cold");}
        // 違いだけで届いた版（LiveDelta）を当てられるようにする。.NET が起動の時にだけ見る。
        Info.Environment["DOTNET_MODIFIABLE_ASSEMBLIES"]="debug";
        Configure?.Invoke(Info);
        return new(Process.Start(Info)??throw new IOException(T("ゲームを起動できません。","Cannot start the game.","No se puede iniciar el juego.","无法启动游戏。","게임을 시작할 수 없습니다.")),AssemblyPath);
    }
    /// <summary>まだ使えるか。普通のビルドをした後は、参照する dll が替わっているので使わない。</summary>
    public bool Fits(GameVersion Version)=>!this.Started&&!this.Child.HasExited&&Version.AssemblyPath==this.AssemblyPath&&Version.BuiltStamp()==this.Written;

    /// <summary>この番号で終わったら、準備の描画が終わらず、渡したゲームを始めていない。準備をしないプロセスで始め直す。</summary>
    public const int NeverReady=3071;
    /// <summary>この番号で終わったら、違いだけの版（<see cref="LiveDelta"/>）を当てられず、ゲームを始めていない。全体を作った版で始め直す。</summary>
    public const int NeedsWhole=3072;
    /// <summary>ゲームを始める。戻ったプロセスは、呼び出し側が片付ける。相手が読むのを待つので、画面のスレッドを止めないように別の所で書く。</summary>
    public async Task<Process> Run(GameVersion Version){
        this.Started=true;
        try{await Task.Run(()=>this.Send(Version)).WaitAsync(SendLimit);}
        catch(Exception Error)when(Error is IOException or TimeoutException){
            this.Started=false;
            this.Dispose();
            throw new IOException(T("ゲームを始められません。もう一度実行してください。","Cannot begin the game. Run it again.","No se puede empezar el juego. Vuelva a ejecutarlo.","无法开始游戏。请重新运行。","게임을 시작할 수 없습니다. 다시 실행하세요."),Error);
        }
        return this.Child;
    }
    private static readonly TimeSpan SendLimit=TimeSpan.FromSeconds(30);
    private void Send(GameVersion Version){
        byte[][] Parts=[Version.Code?.Assembly??[],Version.Code?.Symbols??[],Version.Code?.Delta?.Metadata??[],Version.Code?.Delta?.Code??[],Version.Code?.Delta?.Symbols??[]];
        var Lengths=new byte[Parts.Length*sizeof(int)];
        for(var Index=0;Index<Parts.Length;Index++){BinaryPrimitives.WriteInt32LittleEndian(Lengths.AsSpan(Index*sizeof(int)),Parts[Index].Length);}
        var To=this.Child.StandardInput.BaseStream;
        To.Write(Lengths);
        foreach(var Part in Parts){To.Write(Part);}
        To.Flush();
    }
    public void Dispose(){
        if(this.Started){return;}
        try{if(!this.Child.HasExited){this.Child.Kill();}}
        catch(Exception Error)when(Error is InvalidOperationException or System.ComponentModel.Win32Exception){Trace.WriteLine(Error.Message);}
        this.Child.Dispose();
    }
}
