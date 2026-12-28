using System.Reflection;
using System.Runtime.InteropServices.WindowsRuntime;
using AIGameEngine.Authoring;
using AIGameEngine.Studio;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SkiaSharp;

/// <summary>画面の見た目のタブを開いて、値を 1 つ直し、前後の画面写真を撮る。</summary>
internal sealed class UiLookPaneProbe(WorkspaceOptions Options,string Output):Application{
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
                Console.WriteLine("FAIL "+Error);
            }finally{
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
