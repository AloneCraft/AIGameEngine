using System.Net;
using System.Reflection;
using System.Runtime.InteropServices.WindowsRuntime;
using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;
using AIGameEngine.Studio;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SkiaSharp;

/// <summary>画面（UI/HUD）、言葉、見やすさ、外部生成の道具を、実際の Studio の中で開いて動かす。窓は出さず、外へも送らない。</summary>
internal sealed class DccUiPanesProbe(WorkspaceOptions Options,string Output):Application{
    private const string Game="UiPanes";
    private const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
    private StudioPage Page=null!;
    private string Folder=>Path.Combine(Options.Games,Game);

    internal static void Prepare(GameWorkspace Workspace)=>Workspace.Create(Game,"TopDown");

    protected override void OnLaunched(LaunchActivatedEventArgs Args){
        this.Resources.MergedDictionaries.Add(new XamlControlsResources());
        this.Page=new StudioPage(Options);
        var Window=new Window{Content=this.Page};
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
        Window.Activate();
    }

    private async Task Run(){
        this.Page.FindName("Audio").As<CheckBox>().IsChecked=false;
        await Until(()=>Member(this.Page,"OpenScenePath") is string,"シーンが開かない");
        await this.Settle();
        var Ui=await this.Open<DccUiHudPane>("ui.hud");
        await this.CheckWords(Ui);
        await this.CheckScreen(Ui);
        await this.CheckSight();
        await this.CheckGeneration();
    }
    private async Task<T> Open<T>(string Tool) where T:FrameworkElement{
        typeof(StudioPage).GetMethod("OpenDccWorkspace",Hidden)!.Invoke(this.Page,[Tool]);
        await this.Settle();
        return Descendants(this.Page).OfType<T>().First();
    }

    private async Task CheckWords(DccUiHudPane Ui){
        Ui.SetLocalizationMode(true);
        await this.Settle();
        var Pane=Descendants(Ui).OfType<DccLocalizationPane>().First();
        Named<TextBox>(Pane,"ja").Text="旅をはじめる";
        await this.Settle();
        Check(Pane.HasEdits,"文を打つと、編集したことになる");
        await this.Save("words",Pane);
        Call(Pane,"Save");
        await this.Settle();
        var Table=File.ReadAllText(Path.Combine(this.Folder,"Assets/Text/GameStrings.json"));
        Check(Table.Contains("旅をはじめる",StringComparison.Ordinal)&&!Pane.HasEdits,"言葉の表が、ゲームの読む形で保存される");
        Check(this.SceneText().Contains("TextLanguage",StringComparison.Ordinal),"遊ぶ言語を決める物がシーンに入る");
    }

    private async Task CheckScreen(DccUiHudPane Pane){
        Pane.SetLocalizationMode(false);
        await this.Settle();
        var Picture=Descendants(Pane).OfType<Image>().First();
        Check(Picture.Source is WriteableBitmap Shown&&Shown.PixelWidth>=Picture.ActualWidth*0.99,"下見の絵が、画面の画素数で描かれる（絵 "+((WriteableBitmap)Picture.Source).PixelWidth+"、表示 "+Picture.ActualWidth.ToString("0")+"）");
        Call(Pane,"AddPart","item");
        await this.Settle();
        Named<TextBox>(Pane,"文字").Text="遊び方";
        Named<TextBox>(Pane,"下へのずれ").Text="330";
        await this.Settle();
        await this.Save("screen",Pane);
        var Recipe=(DccUiHudRecipe)Field(Pane,"Recipe")!;
        Check(Recipe.Elements[^1] is {Text:"遊び方",Y:330f},"足した部品を、欄で直せる");
        Named<TextBox>(Pane,"字の色").Text="#12";
        await this.Settle();
        Check(((DccUiHudView)Field(Pane,"Shown")!).Boxes.Count>0,"色を打つ途中でも、下見が消えない");
        Call(Pane,"Undo");
        await this.Settle();
        Recipe=(DccUiHudRecipe)Field(Pane,"Recipe")!;
        Check(Recipe.Elements[^1].TextHex!="#12"&&Recipe.Elements[^1].Text=="遊び方","元に戻すと、1 つ前の編集に戻る");
        var Parts=Recipe.Elements.Count;
        Call(Pane,"RemoveSelected");
        Call(Pane,"Undo");
        Check(((DccUiHudRecipe)Field(Pane,"Recipe")!).Elements.Count==Parts,"消した部品を戻せる");
        Call(Pane,"Save",Pane,false);
        await this.Settle();
        Console.WriteLine("知らせ: "+((TextBlock)Field(Pane,"SummaryText")!).Text);
        Check(File.Exists(Path.Combine(this.Folder,"Assets/Ui/TitleScreen.cgeui"))&&!Pane.HasUnsaved,"画面が保存される");
        Check(this.SceneText().Contains("Assets/Ui/TitleScreen.cgeui",StringComparison.Ordinal),"画面がシーンに置かれる");
        await this.Save("saved",Pane);
        var Look=Path.Combine(this.Folder,"Assets/Ui/TitleScreen.cgeuitheme");
        File.AppendAllText(Look,"\n");
        Call(Pane,"Save",Pane,false);
        Check(File.ReadAllText(Look).EndsWith("\n\n",StringComparison.Ordinal),"道具の外で直した見た目は、確かめずに上書きしない");
        Call(Pane,"Save",Pane,true);
        Check(!File.ReadAllText(Look).EndsWith("\n\n",StringComparison.Ordinal),"捨てると選べば、書き直せる");
    }

    private async Task CheckSight(){
        // 読みにくい字の画面を、わざと作る。
        var Recipe=DccUiHudRecipe.CreatePreset(DccUiPreset.TitleScreen,"Faint");
        foreach(var Element in Recipe.Elements){(Element.TextHex,Element.FillHex)=("#8A8A8A","#909090");}
        DccAssetBridge.SaveUiHudAsset(this.Folder,Recipe,DccUiHudEngine.SynthesizeUiSounds(Recipe),Options.Engine);
        await this.Open<DccNextGenSuitePane>("nextgen.a11y");
        var Pane=Descendants(this.Page).OfType<DccAccessibilityPane>().First();
        await Pane.Check();
        await this.Settle();
        var Summary=Descendants(Pane).OfType<TextBlock>().Last().Text;
        Check(Summary.Contains("要改善",StringComparison.Ordinal)&&!Summary.Contains("要改善 0 件",StringComparison.Ordinal),"ゲームの画面の読みにくい字が見つかる："+Summary);
        await this.Save("sight",Pane);
        await Pane.Plan();
        await this.Settle();
        await this.Save("plan",Pane);
        var Before=File.ReadAllText(Path.Combine(this.Folder,"Assets/Ui/Faint.cgeuitheme"));
        var Apply=Descendants(Pane).OfType<Button>().First(static Item=>AutomationProperties.GetName(Item)=="この内容で直す");
        ((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)new Microsoft.UI.Xaml.Automation.Peers.ButtonAutomationPeer(Apply)).Invoke();
        await Until(()=>Descendants(Pane).OfType<TextBlock>().Last().Text.Contains("要改善 0 件",StringComparison.Ordinal),"直した後も要改善が残る");
        Check(File.ReadAllText(Path.Combine(this.Folder,"Assets/Ui/Faint.cgeuitheme"))!=Before,"直した結果がゲームのファイルに入る");
    }

    private async Task CheckGeneration(){
        var Pane=await this.Open<DccExternalGenPane>("external.generate");
        using var Drawn=new SKBitmap(32,32);
        Drawn.Erase(SKColors.SeaGreen);
        using var Png=Drawn.Encode(SKEncodedImageFormat.Png,100);
        var Reply=new SlowReply("{\"data\":[{\"b64_json\":\""+Convert.ToBase64String(Png.ToArray())+"\"}]}");
        var Generator=new DccHttpExternalGenerator(new("HttpExternalAI","https://example.invalid/images","model"),new HttpClient(Reply),static _=>"dummy");
        var Request=new DccExternalGenerationRequest("HttpExternalAI","model","緑の絵","",0.02m,AuthorApproved:true);
        var Work=Pane.Generate(Generator,Request,"green");
        await this.Settle();
        Check(!Work.IsCompleted,"待つ間も画面が動く");
        await this.Save("waiting",Pane);
        Reply.Go.SetResult();
        await Work;
        await this.Settle();
        Check(File.Exists(Path.Combine(this.Folder,"Assets/ExternalAi/green.png")),"受け取った絵がゲームに保存される");
        Check(DccAssetBridge.ReadGenerationLog(this.Folder).Count==1,"記録がゲームに残る");
        await this.Save("received",Pane);
    }
    /// <summary>手元の偽の応答。合図があるまで返さない。</summary>
    private sealed class SlowReply(string Json):HttpMessageHandler{
        internal readonly TaskCompletionSource Go=new(TaskCreationOptions.RunContinuationsAsynchronously);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage Request,CancellationToken Token){
            await this.Go.Task.WaitAsync(Token);
            return new(HttpStatusCode.OK){Content=new StringContent(Json)};
        }
    }

    /// <summary>開いているシーンの、まだ保存していない編集も入った中身。</summary>
    private string SceneText()=>((Document)typeof(StudioPage).GetMethod("SceneForEdit",Hidden)!.Invoke(this.Page,[])!).Text;
    private static object? Member(object Target,string Name)=>Target.GetType().GetField(Name,Hidden)?.GetValue(Target)??Target.GetType().GetProperty(Name,Hidden)?.GetValue(Target);
    private static object? Field(object Target,string Name)=>Target.GetType().GetField(Name,Hidden)!.GetValue(Target);
    private static void Call(object Target,string Name,params object[] Arguments)
        =>Target.GetType().GetMethods(Hidden).First(Method=>Method.Name==Name&&Method.GetParameters().Length==Arguments.Length).Invoke(Target,Arguments);
    private static T Named<T>(DependencyObject Root,string Name) where T:FrameworkElement=>Descendants(Root).OfType<T>().First(Item=>AutomationProperties.GetName(Item)==Name);
    private static IEnumerable<DependencyObject> Descendants(DependencyObject Root){
        for(var Index=0;Index<VisualTreeHelper.GetChildrenCount(Root);Index++){
            var Child=VisualTreeHelper.GetChild(Root,Index);
            yield return Child;
            foreach(var Item in Descendants(Child)){yield return Item;}
        }
    }
    private static void Check(bool Passed,string What){
        if(!Passed){throw new InvalidOperationException("不合格: "+What);}
        Console.WriteLine("合格: "+What);
    }
    private async Task Settle(){
        await Task.Delay(150);
        this.Page.UpdateLayout();
        await Task.Delay(150);
    }
    private static async Task Until(Func<bool> Done,string Failure){
        for(var Index=0;Index<600;Index++){
            if(Done()){return;}
            await Task.Delay(100);
        }
        throw new TimeoutException(Failure);
    }
    private async Task Save(string Name,UIElement Target){
        this.Page.UpdateLayout();
        var Bitmap=new RenderTargetBitmap();
        await Bitmap.RenderAsync(Target);
        using var Shot=SKImage.FromPixelCopy(new SKImageInfo(Bitmap.PixelWidth,Bitmap.PixelHeight,SKColorType.Bgra8888,SKAlphaType.Premul),(await Bitmap.GetPixelsAsync()).ToArray());
        using var Png=Shot.Encode(SKEncodedImageFormat.Png,100);
        var FileName=Path.Combine(Output,"dcc-ui-"+Name+".png");
        File.WriteAllBytes(FileName,Png.ToArray());
        Console.WriteLine("画面を保存しました: "+FileName);
    }
}
file static class Cast{
    internal static T As<T>(this object Value) where T:class=>(T)Value;
}
