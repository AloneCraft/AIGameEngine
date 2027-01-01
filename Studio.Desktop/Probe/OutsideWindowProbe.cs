using System.Runtime.InteropServices.WindowsRuntime;
using AIGameEngine.Authoring;
using AIGameEngine.Studio;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using SkiaSharp;
using Windows.UI.Input.Preview.Injection;

/// <summary>タブを独立した窓にする、中で操作する、閉じて戻す、次の起動で同じ場所に出す、を調べる。入力は奪わない。</summary>
internal sealed class OutsideWindowProbe(WorkspaceOptions Options,string Output,bool Native):Application{
    private Window Window=null!;
    private StudioPage Page=null!;
    private DockHost Docks=null!;

    protected override void OnLaunched(LaunchActivatedEventArgs Args){
        this.Resources.MergedDictionaries.Add(new XamlControlsResources());
        this.Open(async ()=>{
            await this.Check();
            Console.WriteLine("独立した窓を確認しました。出力先: "+Output);
            this.Exit();
        });
    }
    private void Open(Func<Task> Work){
        if(Native){QuietWindow.Run(()=>this.OpenPage(Work));}else{this.OpenPage(Work);}
    }
    private void OpenPage(Func<Task> Work){
        this.Page=new StudioPage(Options,UiConsistencyExploratoryProbe.GameName,null);
        this.Window=new Window{Content=this.Page};
        this.Page.AttachWindow(this.Window);
        this.Docks=(DockHost)this.Page.FindName("Docks");
        this.Page.Loaded+=async (_,_)=>{
            try{
                await this.Settle(600);
                await Work();
            }catch(Exception Error){
                Console.Error.WriteLine(Error);
                Environment.ExitCode=1;
                this.Exit();
            }
        };
        if(Native){
            this.Window.AppWindow.Resize(new(){Width=1280,Height=800});
            this.Window.AppWindow.Show(false);
        }else{this.Window.Activate();}
    }

    private async Task Check(){
        var Main=this.Page.XamlRoot!;
        // 本物の窓では、利用者のマウスを動かさない。画面なしでは窓の場所が全部同じなので、外の窓がないうちに調べる。
        if(!Native){await this.DragOut();}

        // 詳細を外へ出しても、中身は同じ物のまま使える。
        this.Find<ListView>("Nodes").SelectedIndex=1;
        await this.Settle();
        var Detail=this.Docks.ContentOf("details");
        var Cards=this.Find<StackPanel>("ComponentCards").Children.Count;
        Require(Cards>0,"詳細に何も出ません。");
        this.Docks.Detach("details");
        await this.Settle(300);
        Require(Detail.XamlRoot!=Main&&Detail.ActualWidth>100&&Detail.ActualHeight>100,$"詳細が独立した窓になりません。 {Detail.ActualWidth}x{Detail.ActualHeight}");
        Require(this.Find<StackPanel>("ComponentCards").Children.Count==Cards,"外へ出すと、詳細の中身が消えます。");
        await this.Picture(this.Docks.OutsideRoots.Single(),"outside-detail");
        await this.Picture(this.Page,"outside-main");
        // 外へ出した後で選び直しても、外の窓の中身が替わる。
        this.Find<ListView>("Nodes").SelectedIndex=2;
        await this.Settle();
        var Mixed=Descendants(Detail).OfType<FrameworkElement>().Where(Item=>Item.XamlRoot==Main).ToArray();
        Require(Mixed.Length==0,"選び直すと、別の窓を覚えた部品が混ざります。 "+string.Join(" ",Mixed.Take(12).Select(Item=>$"{Item.GetType().Name}:{Item.Name}")));

        // 3D 画面の道具の一覧は、3D 画面のある窓に開く。
        this.Docks.Detach("viewport");
        await this.Settle(900);
        var Viewport=this.Docks.ContentOf("viewport");
        Require(Viewport.XamlRoot!=Main&&this.Docks.OutsideRoots.Count()==2,"3D 画面が独立した窓になりません。");
        this.Press(this.Find<Button>("CameraButton"));
        await this.Settle();
        var (Layer,Menu)=(this.Find<Grid>("MenuLayer"),this.Find<FrameworkElement>("CameraMenu"));
        Require(Layer.XamlRoot==Viewport.XamlRoot&&Menu.ActualWidth>50,"カメラの一覧が、3D 画面の窓に開きません。");
        await this.Picture(this.Docks.WindowOf(Viewport)!.Root,"outside-viewport");
        this.Press(this.Find<Button>("ShowButton"));
        await this.Settle();
        this.Press(this.Find<ToggleButton>("LightViewButton"));
        await this.Settle();
        Require(!this.Find<CheckBox>("EffectFog").IsEnabled,"外の窓の「表示」の一覧が、選んだ描き方に合いません。");
        this.Press(this.Find<Button>("FindButton"));
        await this.Settle();
        Require(this.Find<Grid>("FindSheet").Visibility==Visibility.Visible,"外の窓を使った後、「探す」が開きません。");
        this.Call("CloseSheets");
        // 一覧を開いたまま窓を閉じても、一覧は元の場所へ戻る。
        this.Press(this.Find<Button>("CameraButton"));
        await this.Settle();
        this.Docks.Hide("viewport");
        await this.Settle(300);
        Require(Layer.XamlRoot==Main&&Layer.Visibility==Visibility.Collapsed,"窓を閉じると、一覧の置き場所がなくなります。");
        Require(Viewport.Parent==this.Docks&&Viewport.Visibility==Visibility.Collapsed,"閉じた 3D 画面が Studio に戻りません。");
        this.Page.ShowPane("viewport");
        await this.Settle(300);
        Require(this.Docks.IsOutside("viewport"),"閉じた窓を開き直すと、前の場所に出ません。");

        // 道具の窓は、外へ出しても作りかけが残る。
        this.Call("OpenDccWorkspace","geo.sculpt");
        await this.Settle(300);
        var Tool=(ContentControl)this.Docks.ContentOf("tool.geo");
        var Made=Tool.Content;
        Require(Tool.XamlRoot==Main&&Made!=null&&Tool.ActualWidth>300,"道具の窓が、中央のタブに開きません。");
        this.Docks.Detach("tool.geo");
        await this.Settle(300);
        Require(Tool.Content==Made&&Tool.ActualWidth>300&&Tool.XamlRoot!=Main&&this.Docks.OutsideRoots.Count()==3,"道具の窓が独立しません。");
        await this.Picture(this.Docks.WindowOf(Tool)!.Root,"outside-tool");

        // 選ぶ欄の一覧は、その欄のある窓に開く。
        this.Call("OpenPane","profile");
        this.Docks.Detach("profile");
        await this.Settle(300);
        var Choice=this.Find<ComboBox>("ProfileLevelBox");
        Choice.IsDropDownOpen=true;
        await this.Settle(300);
        Require(Popups(Choice.XamlRoot!)>0&&Choice.XamlRoot!=Main&&Popups(Main)==0,"一覧が、外の窓に開きません。");
        Choice.IsDropDownOpen=false;
        await this.Settle(300);
        await this.Picture(this.Docks.WindowOf(Choice)!.Root,"outside-profile");
        this.Docks.Hide("profile");
        await this.Settle(200);

        // 作業中は、外の窓も使えない。
        var Work=this.Find<FrameworkElement>("WorkArea") as Control;
        Work!.IsEnabled=false;
        await this.Settle();
        Require(this.Docks.OutsideRoots.Cast<Control>().All(static Root=>!Root.IsEnabled),"作業中に、外の窓を操作できます。");
        Work.IsEnabled=true;
        await this.Settle();
        Require(this.Docks.OutsideRoots.Cast<Control>().All(static Root=>Root.IsEnabled),"作業が済んでも、外の窓が使えません。");

        // ホームも切り離せる。閉じると、元の場所へ戻る。
        var Home=this.Find<FrameworkElement>("Home");
        var HomeParent=Home.Parent;
        this.Docks.Detach("home");
        await this.Settle(300);
        Require(Home.XamlRoot!=Main&&Home.ActualWidth>100&&this.Find<FrameworkElement>("LevelArea").Visibility==Visibility.Visible,"ホームが独立しません。");
        await this.Picture(this.Docks.WindowOf(Home)!.Root,"outside-home");
        this.Docks.Hide("home");
        await this.Settle(300);
        Require(Home.Parent==HomeParent&&Home.Visibility==Visibility.Collapsed,"閉じたホームが、元の場所へ戻りません。");
        this.Press(this.Find<ToggleButton>("HomeTab"));
        await this.Settle();
        Require(Home.Visibility==Visibility.Visible&&Home.ActualWidth>100,"切り離したことのあるホームが、開きません。");
        this.Press(this.Find<ToggleButton>("LevelTab"));
        await this.Settle();

        // 文字の大きさは、外の窓も変わる。
        var Scale=typeof(StudioPage).Assembly.GetType("AIGameEngine.Studio.UiScale",true)!.GetMethod("Set",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic)!;
        Scale.Invoke(null,[150]);
        await this.Settle(400);
        await this.Picture(this.Docks.WindowOf(Detail)!.Root,"outside-detail-150");
        Scale.Invoke(null,[100]);
        await this.Settle(300);

        // Studio を閉じて開き直すと、同じ窓が同じ場所に出る。
        var Before=this.Docks.Layout.ToJson();
        this.Page.CloseOutside();
        this.Page.Stop();
        Require(!this.Docks.OutsideRoots.Any(),"Studio を閉じても、外の窓が残ります。");
        var Old=this.Window;
        var Done=new TaskCompletionSource();
        this.Open(async ()=>{
            Require(this.Docks.Layout.ToJson()==Before,"窓の並びが、次の起動に残りません。");
            Require(this.Docks.OutsideRoots.Count()==3,$"次の起動で、外の窓が戻りません。 {this.Docks.OutsideRoots.Count()}");
            Require(((ContentControl)this.Docks.ContentOf("tool.geo")).Content is UserControl or Grid or Panel or ContentControl,"次の起動で、道具の窓が空です。");
            await this.Picture(this.Docks.WindowOf(this.Docks.ContentOf("tool.geo"))!.Root,"outside-restored");
            this.Page.UsePreset("standard");
            await this.Settle(300);
            Require(!this.Docks.OutsideRoots.Any()&&this.Docks.ContentOf("details").XamlRoot==this.Page.XamlRoot,"初めの並びに戻しても、外の窓が残ります。");
            this.Page.Stop();
            Done.SetResult();
        });
        await Done.Task;
        if(!Native){Old.Close();}
    }

    /// <summary>タブをつかんで、Studio の外で離す。中で離したときは、外へ出さない。</summary>
    private async Task DragOut(){
        var Hand=InputInjector.TryCreate()??throw new InvalidOperationException("試験用の入力を作れません。");
        var (X,Y)=(0,0);
        void Move(double ToX,double ToY){
            Hand.InjectMouseInput([new(){MouseOptions=InjectedInputMouseOptions.Move,DeltaX=(int)ToX-X,DeltaY=(int)ToY-Y}]);
            (X,Y)=((int)ToX,(int)ToY);
        }
        async Task Drag(string Name,double ToX,double ToY){
            var Tab=Name=="HomeTab"?this.Find<ToggleButton>(Name):AssetReferenceProbe.Descendants(this.Docks).OfType<ToggleButton>().Single(Item=>Item.Name==Name);
            var At=Tab.TransformToVisual(this.Page).TransformPoint(new(Math.Min(16,Tab.ActualWidth/2),Tab.ActualHeight/2));
            Move(At.X,At.Y);
            Hand.InjectMouseInput([new(){MouseOptions=InjectedInputMouseOptions.LeftDown}]);
            for(var Step=1;Step<=4;Step++){Move(At.X+(ToX-At.X)*Step/4,At.Y+(ToY-At.Y)*Step/4);}
            await this.Settle();
            Hand.InjectMouseInput([new(){MouseOptions=InjectedInputMouseOptions.LeftUp}]);
            await this.Settle(300);
        }
        // ホームのタブも、つかんで切り離せる。
        await Drag("HomeTab",400,300);
        Require(this.Docks.Layout.FloatOf("home") is {Outside:false}&&this.Find<FrameworkElement>("Home").Parent==this.Docks,"ホームのタブを、レベルの中へ切り離せません。");
        this.Docks.Hide("home");
        await this.Settle();
        await Drag("OutlinerTab",400,8);
        Require(this.Docks.Layout.FloatOf("outliner") is {Outside:false},"Studio の上段で離したタブが、外へ出ます。");
        // 画面なしでは、窓が増えた後はマウスが元の窓へ届かないので、外で離すのは最後に 1 度だけ試す。
        await Drag("OutlinerTab",-60,200);
        Require(this.Docks.IsOutside("outliner"),"タブを Studio の外で離しても、独立した窓になりません。");
        this.Page.UsePreset("standard");
        await this.Settle(300);
    }

    private static int Popups(XamlRoot Root)=>VisualTreeHelper.GetOpenPopupsForXamlRoot(Root).Count;
    private void Call(string Name,params object[] Values)=>typeof(StudioPage)
        .GetMethod(Name,System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic,[..Values.Select(static Value=>Value.GetType())])!.Invoke(this.Page,Values);
    private void Press(ButtonBase Target){
        if(Target is ToggleButton Toggle){((IToggleProvider)new ToggleButtonAutomationPeer(Toggle)).Toggle();}
        else{((IInvokeProvider)new ButtonAutomationPeer((Button)Target)).Invoke();}
    }
    /// <summary>外へ出した部品は、画面の木を下っても見つからないので、フィールドから取る。</summary>
    private T Find<T>(string Name) where T:FrameworkElement{
        const System.Reflection.BindingFlags Any=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Public;
        var Type=typeof(StudioPage);
        return (T)(Type.GetProperty(Name,Any)?.GetValue(this.Page)??Type.GetField(Name,Any)?.GetValue(this.Page)??throw new InvalidDataException(Name+" がありません。"));
    }
    private async Task Settle(int Ms=120){
        await Task.Delay(Ms);
        this.Page.UpdateLayout();
        await Task.Delay(40);
    }
    private static void Require(bool Condition,string Message){
        if(!Condition){throw new InvalidDataException(Message);}
    }
    private static IEnumerable<DependencyObject> Descendants(FrameworkElement Root)=>AssetReferenceProbe.Descendants(Root);
    private async Task Picture(FrameworkElement Target,string Name){
        var Bitmap=new RenderTargetBitmap();
        await Bitmap.RenderAsync(Target);
        using var Image=SKImage.FromPixelCopy(new SKImageInfo(Bitmap.PixelWidth,Bitmap.PixelHeight,SKColorType.Bgra8888,SKAlphaType.Premul),(await Bitmap.GetPixelsAsync()).ToArray());
        using var Png=Image.Encode(SKEncodedImageFormat.Png,100);
        File.WriteAllBytes(Path.Combine(Output,Name+".png"),Png.ToArray());
    }
}
