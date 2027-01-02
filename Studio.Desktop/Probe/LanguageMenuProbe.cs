using System.Runtime.InteropServices.WindowsRuntime;
using AIGameEngine.Authoring;
using AIGameEngine.Contracts;
using AIGameEngine.Studio;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SkiaSharp;

/// <summary>表示言語を、メニューから順に選んで画面を撮る。選んだ言語が設定に残ることも確かめる。</summary>
internal sealed class LanguageMenuProbe(WorkspaceOptions Options,string Output):Application{
    private StudioPage Page=null!;
    private Window Shown=null!;

    protected override void OnLaunched(LaunchActivatedEventArgs Args){
        this.Resources.MergedDictionaries.Add(new XamlControlsResources());
        this.Shown=new Window();
        this.Open();
        this.Shown.Activate();
        this.Page.Loaded+=async (_,_)=>{
            try{
                await this.Check();
                Console.WriteLine("言語の切り替えが成功。画面: "+Output);
            }catch(Exception Error){
                Console.Error.WriteLine(Error);
                Environment.ExitCode=1;
            }
            this.Exit();
        };
    }
    /// <summary>次の起動と同じように、設定の言語を読んでから画面を作る。</summary>
    private void Open(){
        UiText.Current=StudioSettings.Language;
        this.Page=new StudioPage(Options,UiConsistencyExploratoryProbe.GameName,null);
        this.Shown.Content=this.Page;
        this.Page.AttachWindow(this.Shown);
        this.Page.LanguageChanged+=()=>{
            this.Page.DetachWindow();
            this.Page.Stop();
            this.Open();
        };
    }

    private async Task Check(){
        await this.Settle(800);
        await this.Picture("start");
        foreach(var Language in new[]{UiLanguage.English,UiLanguage.Spanish,UiLanguage.Chinese,UiLanguage.Korean,UiLanguage.Japanese}){
            var Before=UiText.Current;
            this.Press(this.Find<Button>("LanguageButton"));
            await this.Settle();
            await this.Picture("menu-in-"+UiText.Code(Before));
            var Menu=this.Find<StackPanel>("LanguageMenu");
            this.Press(Menu.Children.OfType<Button>().Single(Item=>AutomationProperties.GetName(Item)==UiText.NativeName(Language)));
            await this.Settle(800);
            Require(UiText.Current==Language&&StudioSettings.Language==Language,$"{Language} が選ばれていないか、設定に残っていません。");
            await this.Picture("screen-"+UiText.Code(Language));
            this.Press(this.Find<Button>("FileMenuButton"));
            await this.Settle();
            await this.Picture("file-"+UiText.Code(Language));
        }
    }

    private T Find<T>(string Name) where T:FrameworkElement=>this.Page.FindName(Name) as T??throw new InvalidDataException(Name+" がありません。");
    private void Press(Button Target)=>((IInvokeProvider)new ButtonAutomationPeer(Target).GetPattern(PatternInterface.Invoke)!).Invoke();
    private async Task Settle(int Ms=200){
        await Task.Delay(Ms);
        this.Page.UpdateLayout();
        await Task.Delay(100);
    }
    private static void Require(bool Condition,string Message){
        if(!Condition){throw new InvalidDataException(Message);}
    }
    private async Task Picture(string Name){
        var Bitmap=new RenderTargetBitmap();
        await Bitmap.RenderAsync(this.Page);
        using var Image=SKImage.FromPixelCopy(new SKImageInfo(Bitmap.PixelWidth,Bitmap.PixelHeight,SKColorType.Bgra8888,SKAlphaType.Premul),(await Bitmap.GetPixelsAsync()).ToArray());
        using var Png=Image.Encode(SKEncodedImageFormat.Png,100);
        File.WriteAllBytes(Path.Combine(Output,Name+".png"),Png.ToArray());
    }
}
