using System.Reflection;
using System.Diagnostics;
using Windows.Foundation;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.Json.Nodes;
using AIGameEngine.Authoring;
using AIGameEngine.Studio;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SkiaSharp;

/// <summary>画面の見た目のタブを開いて、値を 1 つ直し、前後の画面写真を撮る。</summary>
internal sealed class UiLookPaneProbe(WorkspaceOptions Options,string Output,string? Measure):Application{
    private static int Checked;
    private static readonly List<string> Failures=[];
    internal const string Game="灯守の旅";
    private Window? Window;
    private StudioPage Page=null!;

    internal static void Prepare(string Engine,string Games){
        var From=Path.Combine(Engine,"Games",Game);
        foreach(var File_ in Directory.EnumerateFiles(From,"*",SearchOption.AllDirectories)){
            var Relative=Path.GetRelativePath(From,File_);
            if(Relative.Split(Path.DirectorySeparatorChar).Any(static Part=>Part is "bin" or "obj")){continue;}
            var To=Path.Combine(Games,Game,Relative);
            Directory.CreateDirectory(Path.GetDirectoryName(To)!);
            File.Copy(File_,To,true);
        }
        // 速さを測る、100 行の一覧。全部が見えるように、行を低くする。
        var Rows=string.Join(",",Enumerable.Range(0,100).Select(static Index=>$$"""{"kind":"item","name":"行{{Index}}","text":"道具その{{Index}}","value":{{Index}},"action":"使う"}"""));
        File.WriteAllText(Path.Combine(Games,Game,"Assets/UI/百行.cgeui"),$$"""{"schema":"cge-ui/1","kind":"screen","name":"百行","children":[{"kind":"menu","name":"外","children":[{{Rows}}]}]}""");
        File.WriteAllText(Path.Combine(Games,Game,"Assets/UI/百行.cgeuitheme"),"""{"schema":"cge-ui-theme/2","rules":{"menu":{"width":600,"padding":4,"fill":"#F9F9F9"},"item":{"height":10,"size":8,"font":"Assets/Fonts/NotoSansJP.cgefont","color":"#1A1A1A","parts":["label","value"],"label":{"grow":1},"fill":"#DDDDDD","points":[[0,0],[1,0],[1,1],[0,1]]}}}""");
        File.WriteAllText(Path.Combine(Games,Game,"Assets/UI/試し.cgeuitheme"),"""
        {
          "schema": "cge-ui-theme/2",
          "base": "Assets/UI/灯守.cgeuitheme",
          "rules": {
            "item:closed": { "opacity": 0, "motion": { "time": 0.08, "delay": 0.3 } }
          },
          "clips": {
            "選んだ瞬間": {
              "on": "item:selected", "length": 0.1,
              "tracks": [
                { "target": "label", "property": "color", "keys": [[0, "#E60012"], [0.1, null]] }
              ]
            }
          }
        }
        """.ReplaceLineEndings("\n"));
    }

    protected override void OnLaunched(LaunchActivatedEventArgs Args){
        this.Resources.MergedDictionaries.Add(new XamlControlsResources());
        this.Page=new StudioPage(Options);
        this.Window=new Window{Content=this.Page};
        this.Page.Loaded+=async(_,_)=>{
            try{
                await this.Run();
            }catch(Exception Error){
                Environment.ExitCode=1;
                Failures.Add(Error.Message);
                Console.WriteLine("FAIL "+Error);
            }finally{
                this.Report();
                this.Page.Stop();
                this.Exit();
            }
        };
        this.Window.Activate();
    }
    private async Task Run(){
        this.Page.FindName("Audio").As<CheckBox>().IsChecked=false;
        var Tab=this.Page.FindName("LookTab").As<Microsoft.UI.Xaml.Controls.Primitives.ToggleButton>();
        await Until(()=>Tab.Visibility==Visibility.Visible,"画面の見た目のタブが出ない");
        typeof(StudioPage).GetMethod("ShowLook",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(this.Page,[Tab,new RoutedEventArgs()]);
        await this.Settle();
        var Picture=this.Named<Image>("画面の絵");
        this.Named<ComboBox>("映す画面").SelectedItem="Assets/UI/仲間の窓.cgeui";
        this.Named<ComboBox>("直す見た目ファイル").SelectedItem="Assets/UI/灯守.cgeuitheme";
        try{await Until(()=>Picture.Source is not null,"絵が出ない");}finally{Console.WriteLine("知らせ: "+this.Named<TextBlock>("画面の知らせ").Text+" 画面="+this.Named<ComboBox>("映す画面").SelectedItem+" 見た目="+this.Named<ComboBox>("直す見た目ファイル").SelectedItem);await this.Save("state");}
        await this.Idle();
        this.Named<ComboBox>("直す所").SelectedItem="text#名前";
        await this.Settle();
        await this.Save("before");
        this.Named<ComboBox>("直す所").SelectedItem="名前の値";
        await this.Settle();
        var Box=this.Named<TextBox>("名前の値 の 字");
        Box.Focus(FocusState.Programmatic);
        Box.Text="#7FD4FF";
        this.Named<ComboBox>("直す所").Focus(FocusState.Programmatic);
        await this.Settle();
        await this.Idle();
        await this.Settle();
        await this.Save("after");
        Console.WriteLine("知らせ: "+this.Named<TextBlock>("画面の知らせ").Text);
        await this.CheckEditing();
    }
    /// <summary>部品を選ぶ、閉じる前に尋ねる、保存する、元に戻す。</summary>
    private async Task CheckEditing(){
        var Pane=Descendants(this.Page).First(static Item=>Item.GetType().Name=="UiLookPane");
        var LookFile=Path.Combine(Options.Games,Game,"Assets/UI/灯守.cgeuitheme");
        var Before=File.ReadAllText(LookFile);
        Call(Pane,"Select",[typeof(string)],"名前");
        await this.Settle();
        Check((string)this.Named<ComboBox>("直す所").SelectedItem=="text#名前","部品を選ぶと直す所が変わる");
        var Layer=this.Page.FindName("MapAskLayer").As<Grid>();
        Check(!(bool)Call(this.Page,"ConfirmClose",[])!&&Layer.Visibility==Visibility.Visible,"保存していない時は閉じずに尋ねる");
        await this.Save("ask");
        Call(this.Page,"CancelMapAsk",[]);
        Check(Layer.Visibility==Visibility.Collapsed&&File.ReadAllText(LookFile)==Before,"やめると書き込まない");
        Call(Pane,"Save",[]);
        var Saved=File.ReadAllText(LookFile);
        var Changed=Before.Split('\n').Zip(Saved.Split('\n')).Count(static Pair=>Pair.First!=Pair.Second);
        Check(Saved.Contains("#7FD4FF",StringComparison.Ordinal)&&Changed==1&&Before.Split('\n').Length==Saved.Split('\n').Length,"保存で変わるのは直した行だけ（"+Changed+" 行）");
        Call(Pane,"Step",[typeof(Action<CSharpGameEngine.Ui.UiTextDocument>)],(Action<CSharpGameEngine.Ui.UiTextDocument>)(static Document=>Document.Undo()));
        Call(Pane,"Save",[]);
        Check(File.ReadAllText(LookFile)==Before,"元に戻して保存すると元の字になる");
        await this.Idle();
        await this.CheckPoints(Pane);
        await this.CheckView(Pane);
    }
    /// <summary>多角形の点を移す、足す、消す。つまみを引くマウスの操作は、この試験では行わない。</summary>
    private async Task CheckPoints(DependencyObject Pane){
        bool Set(string Member,string Value)=>(bool)Call(Pane,"Set",[typeof(string),typeof(string),typeof(string)],"text#名前",Member,Value)!;
        Check(Set("fill","#203040")&&Set("points","[[0, 0], [1, 0], [0.5, 1]]"),"部品に三角形を書ける");
        await this.Settle();
        this.Named<ComboBox>("点を直す形").SelectedItem="この部品の形";
        await this.Idle();
        Check(this.Has("点 2")&&!this.Has("点 3")&&this.Has("辺 2 に点を足す"),"点と辺のつまみが出る");
        Check((bool)Call(Pane,"MovePoint",[typeof(int),typeof(double),typeof(double)],2,0.25,1.5)!&&this.Text(Pane).Contains("[[0, 0], [1, 0], [0.25, 1.5]]",StringComparison.Ordinal),"点を移すと、その点の字だけ変わる");
        Check((bool)Call(Pane,"InsertPoint",[typeof(int),typeof(double),typeof(double)],3,0.0,1.0)!&&this.Text(Pane).Contains("[0.25, 1.5], [0, 1]]",StringComparison.Ordinal),"点を足せる");
        await this.Idle();
        await this.Save("points");
        Check((bool)Call(Pane,"RemovePoint",[typeof(int)],3)!&&this.Text(Pane).Contains("[[0, 0], [1, 0], [0.25, 1.5]]",StringComparison.Ordinal),"点を消せる");
        Check(!(bool)Call(Pane,"RemovePoint",[typeof(int)],2)!&&this.Text(Pane).Contains("[0.25, 1.5]",StringComparison.Ordinal),"3 点より少なくはできない");
        Call(Pane,"DiscardUnsaved",[]);
        await this.Idle();
    }
    /// <summary>状態、時刻、再生で絵が撮れる。押せる項目がある一覧の画面で確かめる。</summary>
    private async Task CheckView(DependencyObject Pane){
        var Picture=this.Named<Image>("画面の絵");
        this.Named<ComboBox>("映す画面").SelectedItem="Assets/UI/一段目の一覧.cgeui";
        this.Named<ComboBox>("直す見た目ファイル").SelectedItem="Assets/UI/灯守.cgeuitheme";
        await this.Idle();
        await this.Save("list");
        var Parts=(System.Collections.IEnumerable)Pane.GetType().GetField("Parts",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(Pane)!;
        var Items=Parts.Cast<object>().Where(static Item=>Item.ToString()!.Contains("Kind = item",StringComparison.Ordinal)).Select(static Item=>(string)Item.GetType().GetProperty("Name")!.GetValue(Item)!).ToArray();
        Check(Items.Length>1,"一覧の項目が "+Items.Length+" 個ある");
        Call(Pane,"Select",[typeof(string)],Items[1]);
        this.Named<ComboBox>("選んでいる部品の状態").SelectedItem="選んでいる";
        await this.Idle();
        await this.Save("selected");
        this.Named<TextBox>("画面を開いてからの秒数").Text="0.05";
        Call(Pane,"Reshoot",[]);
        await this.Idle();
        await this.Save("time");
        this.Named<TextBox>("画面を開いてからの秒数").Text="";
        this.Named<ComboBox>("選んでいる部品の状態").SelectedItem="ふだん";
        await this.Idle();
        Call(Pane,"Play",[]);
        await this.Idle();
        var Seen=new HashSet<object>(ReferenceEqualityComparer.Instance);
        for(var Index=0;Index<30;Index++){
            if(Picture.Source is { } Source){Seen.Add(Source);}
            await Task.Delay(100);
        }
        Check(Seen.Count>3,"再生で絵が切り替わる（"+Seen.Count+" 枚を見た）");
        await this.CheckMotion(Pane);
        await this.CheckControl(Pane);
        await this.CheckSpeed(Pane);
    }
    /// <summary>状態の差の motion と、時間割の鍵を直す。</summary>
    private async Task CheckMotion(DependencyObject Pane){
        this.Named<ComboBox>("直す見た目ファイル").SelectedItem="Assets/UI/試し.cgeuitheme";
        await this.Idle();
        this.Named<ComboBox>("直す所").SelectedItem="item:closed";
        await this.Settle();
        var Delay=this.Named<TextBox>("item:closed の motion.delay");
        Delay.Focus(FocusState.Programmatic);
        Delay.Text="0.5";
        this.Named<ComboBox>("直す所").Focus(FocusState.Programmatic);
        await this.Settle();
        Check(this.Text(Pane).Contains("\"delay\": 0.5 }",StringComparison.Ordinal),"motion の中の値を 1 つだけ直せる");
        var Parts=(System.Collections.IEnumerable)Pane.GetType().GetField("Parts",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(Pane)!;
        var Item=Parts.Cast<object>().First(static Item=>Item.ToString()!.Contains("Kind = item",StringComparison.Ordinal));
        Call(Pane,"Select",[typeof(string)],(string)Item.GetType().GetProperty("Name")!.GetValue(Item)!);
        this.Named<ComboBox>("直す所").SelectedItem="item:closed";
        await this.Settle();
        Call(Pane,"ShowSource",[typeof(string),typeof(string)],"item:closed","opacity");
        await this.Settle();
        var Sources=this.Named<TextBlock>("値の出どころ").Text;
        Check(Sources.Contains("試し.cgeuitheme",StringComparison.Ordinal)&&Sources.Contains("← 使う値",StringComparison.Ordinal),"出どころにファイルと行と勝った値が出る: "+Sources.ReplaceLineEndings(" / "));
        await this.Save("source");
        this.Named<ComboBox>("直す所").SelectedItem="時間割 選んだ瞬間";
        await this.Settle();
        Check((bool)Call(Pane,"AddKey",[typeof(string),typeof(string),typeof(int),typeof(int)],"時間割 選んだ瞬間","選んだ瞬間",0,0)!&&this.Text(Pane).Contains("[0, \"#E60012\"], [0.05, \"#E60012\"], [0.1, null]",StringComparison.Ordinal),"時間割の鍵を足せる");
        await this.Idle();
        await this.Save("clip");
        Check((bool)Call(Pane,"RemoveKey",[typeof(string),typeof(string),typeof(int),typeof(int)],"時間割 選んだ瞬間","選んだ瞬間",0,1)!&&this.Text(Pane).Contains("[[0, \"#E60012\"], [0.1, null]]",StringComparison.Ordinal),"時間割の鍵を消せる");
        await this.Settle();
        var Time=this.Named<TextBox>("時間割 選んだ瞬間 の 0 番の鍵 1 の時刻");
        Time.Focus(FocusState.Programmatic);
        Time.Text="0.5";
        this.Named<ComboBox>("直す所").Focus(FocusState.Programmatic);
        await this.Settle();
        Check(this.Text(Pane).Contains("[0.1, null]",StringComparison.Ordinal)&&this.Named<TextBlock>("画面の知らせ").Text.Length>0,"長さより後の時刻は断り、理由を出す: "+this.Named<TextBlock>("画面の知らせ").Text);
        Call(Pane,"DiscardUnsaved",[]);
        await this.Idle();
    }
    /// <summary><c>StudioCli</c> が送るのと同じ命令で、部品を選び、値を直し、保存する。</summary>
    private async Task CheckControl(DependencyObject Pane){
        async Task<string> Send(params string[] Args)=>await (Task<string>)Call(this.Page,"RunControl",[typeof(string[])],(object)Args)!;
        var LookFile=Path.Combine(Options.Games,Game,"Assets/UI/試し.cgeuitheme");
        var Listed=(string)this.Named<ComboBox>("直す部品").Items.Cast<object>().First(static Item=>((string)Item).StartsWith("item#",StringComparison.Ordinal));
        await Send("set","直す部品",Listed);
        await Send("set","直す所","item:closed");
        await this.Settle();
        await Send("set","item:closed の opacity","0.5");
        await this.Settle();
        await Send("click","見た目を保存");
        await this.Settle();
        Check(File.ReadAllText(LookFile).Contains("\"opacity\": 0.5",StringComparison.Ordinal),"命令で部品を選び、値を直して保存できる");
        await this.Idle();
    }
    /// <summary>100 行の一覧を映して、点を引く。合格の基準は、実装の前に決めた中央値 16 ミリ秒、最大 33 ミリ秒。</summary>
    private async Task CheckSpeed(DependencyObject Pane){
        this.Named<ComboBox>("映す画面").SelectedItem="Assets/UI/百行.cgeui";
        this.Named<ComboBox>("直す見た目ファイル").SelectedItem="Assets/UI/百行.cgeuitheme";
        var Shooting=Stopwatch.StartNew();
        await this.Idle();
        Console.WriteLine($"100 行の絵を撮り直す時間 {Shooting.Elapsed.TotalSeconds:0.0} 秒（引いている間は撮り直さない）");
        var Listed=(string)this.Named<ComboBox>("直す部品").Items.Cast<object>().First(static Item=>(string)Item=="item#行0");
        this.Named<ComboBox>("直す部品").SelectedItem=Listed;
        this.Named<ComboBox>("直す所").SelectedItem="item";
        await this.Settle();
        this.Named<ComboBox>("点を直す形").SelectedItem="この部品の形";
        await this.Idle();
        this.Page.UpdateLayout();
        var Times=new List<double>();
        for(var Index=0;Index<220;Index++){
            var Start=Stopwatch.GetTimestamp();
            var Moved=(Point?)Call(Pane,"DragPoint",[typeof(int),typeof(Point)],0,new Point(100+Index%50,80+Index%40));
            this.Page.UpdateLayout();
            if(Moved is null){throw new InvalidOperationException("点のつまみがありません。");}
            if(Index>=20){Times.Add(Stopwatch.GetElapsedTime(Start).TotalMilliseconds);}
        }
        Times.Sort();
        var Median=Times[Times.Count/2];
        Check(Median<=16&&Times[^1]<=33,$"100 行の一覧で点を引く間の作り直し: 中央値 {Median:0.00} ミリ秒、最大 {Times[^1]:0.00} ミリ秒");
    }
    private bool Has(string Name)=>Descendants(this.Page).OfType<Border>().Any(Item=>AutomationProperties.GetName(Item)==Name);
    private string Text(DependencyObject Pane){
        var Editing=(CSharpGameEngine.Ui.UiLookEditor)Pane.GetType().GetProperty("Editing",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(Pane)!;
        return System.Text.Encoding.UTF8.GetString(Editing.Document.Current);
    }
    private static object? Call(object Target,string Name,Type[] Types,params object[] Arguments)
        =>Target.GetType().GetMethod(Name,BindingFlags.Instance|BindingFlags.NonPublic,Types)!.Invoke(Target,Arguments);
    private static void Check(bool Passed,string What){
        if(!Passed){throw new InvalidOperationException("不合格: "+What);}
        Checked++;
        Console.WriteLine("合格: "+What);
    }
    /// <summary>機能の検査の道具が読む形で、合格の数と失敗を書く。</summary>
    private void Report(){
        if(Measure is null){return;}
        var Values=new JsonObject{["failures"]=new JsonArray([..Failures.Select(static Item=>(JsonNode?)Item)]),["checked"]=Checked};
        File.WriteAllText(Measure,new JsonObject{["measures"]=Values}.ToJsonString()+"\n");
    }
    /// <summary>撮っている絵がなくなるまで待つ。</summary>
    private async Task Idle(){
        var Pane=Descendants(this.Page).First(static Item=>Item.GetType().Name=="UiLookPane");
        var State=Pane.GetType().GetProperty("IsIdle",BindingFlags.Instance|BindingFlags.NonPublic)!;
        await Until(()=>(bool)State.GetValue(Pane)!,"絵を撮り終わらない");
        await this.Settle();
    }
    private T Named<T>(string Name) where T:FrameworkElement=>Descendants(this.Page).OfType<T>().First(Item=>AutomationProperties.GetName(Item)==Name);
    private static IEnumerable<DependencyObject> Descendants(DependencyObject Root){
        for(var Index=0;Index<VisualTreeHelper.GetChildrenCount(Root);Index++){
            var Child=VisualTreeHelper.GetChild(Root,Index);
            yield return Child;
            foreach(var Item in Descendants(Child)){yield return Item;}
        }
    }
    private async Task Settle(){
        await Task.Delay(100);
        this.Page.UpdateLayout();
        await Task.Delay(100);
    }
    private static async Task Until(Func<bool> Done,string Failure){
        for(var Index=0;Index<1200;Index++){
            if(Done()){return;}
            await Task.Delay(100);
        }
        throw new TimeoutException(Failure);
    }
    private async Task Save(string Name){
        this.Page.UpdateLayout();
        var Bitmap=new RenderTargetBitmap();
        await Bitmap.RenderAsync(this.Page);
        using var Shot=SKImage.FromPixelCopy(new SKImageInfo(Bitmap.PixelWidth,Bitmap.PixelHeight,SKColorType.Bgra8888,SKAlphaType.Premul),(await Bitmap.GetPixelsAsync()).ToArray());
        using var Png=Shot.Encode(SKEncodedImageFormat.Png,100);
        var FileName=Path.Combine(Output,"ui-look-"+Name+".png");
        File.WriteAllBytes(FileName,Png.ToArray());
        Console.WriteLine("画面を保存しました: "+FileName);
    }
}
file static class Cast{
    internal static T As<T>(this object Value) where T:class=>(T)Value;
}
