using System.Buffers.Binary;
using System.Diagnostics;

namespace AIGameEngine.Authoring;

/// <summary>
/// 「実行」のために裏で起動しておくプロセス。ゲームを渡すとすぐに始まり、窓は普通の実行と同じように別に出る。
/// 使わずに <see cref="Dispose"/> すると終わる。始めた後のゲームは、Studio を閉じても動き続ける。
/// 動かす側は <c>tools/EditorPreview.Host/GameRunner.cs</c>。
/// </summary>
public sealed class PreparedGame:IDisposable {
    private readonly Process Child;
    private readonly string AssemblyPath;
    private readonly DateTime Written;
    private bool Started;
    public int ProcessId=>this.Child.Id;
    /// <summary>ゲームが終わるまでに書いた、誤りの文字。Studio が先に閉じても、ゲームは続く。</summary>
    public Task<string> Errors{get;}
    private PreparedGame(Process Child,string AssemblyPath){
        (this.Child,this.AssemblyPath,this.Written)=(Child,AssemblyPath,File.GetLastWriteTimeUtc(AssemblyPath));
        this.Errors=Child.StandardError.ReadToEndAsync();
    }

    /// <param name="Host">EditorPreview.Host.dll の場所。</param>
    /// <param name="AssemblyPath">ビルドしたゲームの dll。</param>
    /// <param name="Configure">環境変数などを足す。試験で使う。</param>
    public static PreparedGame Start(string Host,string AssemblyPath,Action<ProcessStartInfo>? Configure=null){
        var Folder=Path.GetDirectoryName(AssemblyPath)!;
        var Info=new ProcessStartInfo("dotnet"){WorkingDirectory=Path.GetDirectoryName(Host)!,UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardError=true,StandardErrorEncoding=System.Text.Encoding.UTF8};
        // GC やスレッド数など、起動の時に決まる設定は、ゲームのものを使う。
        foreach(var Item in new[]{"exec","--runtimeconfig",Path.ChangeExtension(AssemblyPath,".runtimeconfig.json"),Host,"--run-game",Folder,Path.GetFileName(AssemblyPath)}){Info.ArgumentList.Add(Item);}
        Configure?.Invoke(Info);
        return new(Process.Start(Info)??throw new IOException("ゲームを起動できません。"),AssemblyPath);
    }
    /// <summary>まだ使えるか。普通のビルドをした後は、参照する dll が替わっているので使わない。</summary>
    public bool Fits(GameVersion Version)=>!this.Started&&!this.Child.HasExited&&Version.AssemblyPath==this.AssemblyPath&&File.GetLastWriteTimeUtc(this.AssemblyPath)==this.Written;

    /// <summary>ゲームを始める。戻ったプロセスは、呼び出し側が片付ける。</summary>
    public Process Run(GameVersion Version){
        var (Assembly,Symbols)=(Version.Code?.Assembly??[],Version.Code?.Symbols??[]);
        var Lengths=new byte[8];
        BinaryPrimitives.WriteInt32LittleEndian(Lengths,Assembly.Length);
        BinaryPrimitives.WriteInt32LittleEndian(Lengths.AsSpan(4),Symbols.Length);
        var To=this.Child.StandardInput.BaseStream;
        To.Write(Lengths);
        To.Write(Assembly);
        To.Write(Symbols);
        To.Flush();
        this.Started=true;
        return this.Child;
    }
    public void Dispose(){
        if(this.Started){return;}
        try{if(!this.Child.HasExited){this.Child.Kill();}}
        catch(Exception Error)when(Error is InvalidOperationException or System.ComponentModel.Win32Exception){Trace.WriteLine(Error.Message);}
        this.Child.Dispose();
    }
}
