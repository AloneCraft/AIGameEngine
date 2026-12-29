using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

namespace AIGameEngine.EngineProbe;

/// <summary>
/// つながっている Android（PC の上のエミュレーターでもよい）に、組み立てたゲームを入れて動かす。使うのは <c>adb</c> だけ。
/// 相手が 2 つ以上あるときは、環境変数 <c>AIGE_ANDROID_SERIAL</c> で選ぶ。画面の大きさは測る間だけ変え、終わったら元へ戻す。
/// </summary>
internal sealed class AndroidGameApp:IPortableGame{
    private const string Variable="AIGE_ANDROID_SERIAL";
    private readonly string Serial,Package;
    private readonly Stopwatch Since=Stopwatch.StartNew();
    internal bool IsEmulator=>this.Serial.StartsWith("emulator-",StringComparison.Ordinal);
    public string Name=>"Android";
    public IReadOnlyList<string> Lines{
        get{
            if(this.Since.Elapsed>TimeSpan.FromMinutes(15)){throw new TimeoutException("Android 版が終わりません。");}
            var Text=this.Text("logcat","-d","-v","raw");
            if(!this.IsRunning()){throw new InvalidOperationException("Android 版が動いていません。\n"+string.Join('\n',this.Text("logcat","-d","-t","60").Split('\n')));}
            return Text.Split('\n').Select(static Line=>Line.TrimEnd('\r')).ToArray();
        }
    }

    internal AndroidGameApp(string Folder,int Width,int Height,int Density){
        var File=new DirectoryInfo(Folder).EnumerateFiles("*-Signed.apk",SearchOption.AllDirectories).MaxBy(static Item=>Item.LastWriteTimeUtc)??throw new FileNotFoundException("Android 版が組み立てられていません。",Folder);
        this.Package=File.Name[..^"-Signed.apk".Length];
        this.Serial=Found();
        this.Calm();
        try{
            this.Text("install","-r",File.FullName);
            if(this.IsEmulator){
                // 案内と、処理が遅い時の知らせが、ゲームの上に重ならないようにする。
                this.Text("shell","settings put global hide_error_dialogs 1; settings put secure immersive_mode_confirmations confirmed");
            }
            var Now=Regex.Match(this.Text("shell","wm size"),@"Physical size: (\d+)x(\d+)");
            var Size=$"{Width}x{Height}";
            if(int.Parse(Now.Groups[1].Value,CultureInfo.InvariantCulture)<int.Parse(Now.Groups[2].Value,CultureInfo.InvariantCulture)){Size=$"{Height}x{Width}";}
            this.Text("shell",$"wm size {Size}; wm density {Density.ToString(CultureInfo.InvariantCulture)}");
            this.Calm();
            this.Start();
        }catch{
            this.Dispose();
            throw;
        }
    }

    /// <summary>起動の直後は、中の OS が忙しく、アプリを入れると OS ごと止まることがある。待っている仕事が減るまで待つ。</summary>
    private void Calm(){
        for(var Wait=Stopwatch.StartNew();Wait.Elapsed<TimeSpan.FromMinutes(4);Thread.Sleep(5000)){
            var Words=this.Text("shell","service check window; cat /proc/loadavg").Split('\n');
            if(Words[0].Contains(": found",StringComparison.Ordinal)&&double.Parse(Words[1].Split(' ')[0],CultureInfo.InvariantCulture)<3){return;}
        }
    }
    /// <summary>前の記録を消して、始めから動かす。</summary>
    internal void Start(){
        this.Text("shell","am force-stop "+this.Package);
        this.Text("logcat","-c");
        this.Resume();
    }
    /// <summary>前に出す。動いていれば、そのまま続ける。遅い環境では、頼んでから動き始めるまでに間があるので、それも待つ。</summary>
    internal void Resume(){
        this.Text("shell",$"monkey -p {this.Package} -c android.intent.category.LAUNCHER 1");
        for(var Wait=Stopwatch.StartNew();Wait.Elapsed<TimeSpan.FromMinutes(2)&&!this.IsRunning();Thread.Sleep(500)){}
    }
    private bool IsRunning()=>this.Text("shell","pidof "+this.Package+" || true").Trim().Length>0;
    /// <summary>ゲームを動かしたまま、描く側の置き場を全部失わせる（tests/UiPortableProbe/LostSurface.cs）。</summary>
    internal void LoseSurface()=>this.Text("shell",$"am broadcast -n {this.Package}/uiportableprobe.LoseSurface");
    internal void Home(){
        this.Text("shell","input keyevent HOME");
        this.Rest();
        this.Text("logcat","-c");
    }
    public byte[] Shot(){
        this.Uncovered();
        return this.Bytes("exec-out","screencap","-p");
    }
    /// <summary>
    /// アプリを開いた直後、Android は、始まりの絵か、閉じる直前の絵の写しを、アプリの上に見せる。消えるまで待つ。写しは、止まった絵と見分けがつかない。
    /// 消えた後も名前だけが残ることがあるので、実際に重ねている物の一覧で見る。
    /// </summary>
    private void Uncovered(){
        for(var Wait=Stopwatch.StartNew();this.Text("shell","dumpsys SurfaceFlinger | grep -E 'Output Layer .*(SnapshotStartingWindow|Splash Screen)' || true").Trim() is {Length:>0} Cover;Thread.Sleep(500)){
            if(Wait.Elapsed>TimeSpan.FromMinutes(2)){throw new TimeoutException("アプリの上の絵が消えません。"+Cover);}
        }
    }
    public void Rest()=>Thread.Sleep(2000);
    public void Touch(int X,int Y)=>this.Press("touchscreen",X,Y);
    public void Click(int X,int Y)=>this.Press("mouse",X,Y);
    /// <summary>遅い環境でも 1 フレームは押されているように、長めに押す。</summary>
    private void Press(string Source,int X,int Y){
        this.Text("shell",string.Create(CultureInfo.InvariantCulture,$"input {Source} swipe {X} {Y} {X} {Y} 1500"));
        this.Rest();
    }
    public void Dispose(){
        // 元へ戻せなかった事で、先に起きた誤りを隠さない。
        try{this.Text("shell",$"am force-stop {this.Package}; wm size reset; wm density reset");}
        catch(Exception Error) when(Error is InvalidOperationException or TimeoutException){Console.WriteLine("画面の大きさを元へ戻せませんでした。"+Error.Message);}
    }

    private static string Found(){
        var Names=System.Text.Encoding.UTF8.GetString(Run(["devices"])).Split('\n').Select(static Line=>Line.Trim().Split('\t')).Where(static Words=>Words is [_,"device"]).Select(static Words=>Words[0]).ToArray();
        if(Environment.GetEnvironmentVariable(Variable) is {Length:>0} Given){
            if(!Names.Contains(Given)){throw new InvalidOperationException($"{Variable} の {Given} がつながっていません。");}
            return Given;
        }
        if(Names is not [var Only]){throw new InvalidOperationException($"動かす Android を 1 つに決められません。つながっている数 {Names.Length}。エミュレーターを起動するか、{Variable} で選んでください。");}
        return Only;
    }
    private string Text(params string[] Words)=>System.Text.Encoding.UTF8.GetString(this.Bytes(Words));
    private byte[] Bytes(params string[] Words)=>Run(["-s",this.Serial,..Words]);
    private static byte[] Run(string[] Words){
        var Info=new ProcessStartInfo("adb"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var Word in Words){Info.ArgumentList.Add(Word);}
        using var Child=Process.Start(Info)!;
        var Errors=Child.StandardError.ReadToEndAsync();
        using var Output=new MemoryStream();
        var Reading=Child.StandardOutput.BaseStream.CopyToAsync(Output);
        if(!Child.WaitForExit(TimeSpan.FromMinutes(4))){
            Child.Kill();
            throw new TimeoutException("adb が終わりません。"+string.Join(' ',Words));
        }
        // adb のサーバーが出力をつかんだまま残ることがあるので、終わりを待つ時間を決める。
        Reading.Wait(TimeSpan.FromSeconds(10));
        if(Child.ExitCode!=0){throw new InvalidOperationException($"adb {string.Join(' ',Words)}\n{Errors.Result}\n{System.Text.Encoding.UTF8.GetString(Output.ToArray())}");}
        return Output.ToArray();
    }
}
