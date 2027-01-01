using AIGameEngine.Studio;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Media;
using SkiaSharp;

/// <summary>
/// 実際のゲームで、保存した演出を画面から開き、動画を書き出す。絵が枚数だけでき、中身があり、時刻で変わることを調べる。
/// 渡したフォルダーには、ビルドできるゲームが 1 つと、保存した演出が要る。窓は出さない。ゲームの Exports に絵を書く。
/// </summary>
internal sealed class TimelineVideoProbe(AIGameEngine.Authoring.WorkspaceOptions Options,string ScenePath):Application{
    private Window? Window;
    private StudioPage Page=null!;

    protected override void OnLaunched(LaunchActivatedEventArgs Args){
        this.Resources.MergedDictionaries.Add(new XamlControlsResources());
        this.Page=new StudioPage(Options);
        this.Window=new Window{Content=this.Page};
        this.Page.Loaded+=async (_,_)=>{
            try{
                await this.Check();
            }catch(Exception Error){
                Console.Error.WriteLine(Error);
                Environment.ExitCode=1;
            }finally{
                this.Page.Stop();
                this.Exit();
            }
        };
        this.Window.Activate();
    }

    private async Task Check(){
        T Find<T>(string Name)where T:FrameworkElement=>(T)this.Page.FindName(Name);
        Find<CheckBox>("Audio").IsChecked=false;
        await Task.Delay(300);
        this.Page.OpenFile(ScenePath);
        await Task.Delay(300);
        Press(Find<FrameworkElement>("TimelineTab"));
        await Task.Delay(300);
        Press(Named<Button>(Find<Border>("TimelineNameHost"),"演出を開く"));
        await Task.Delay(300);
        var Popup=VisualTreeHelper.GetOpenPopupsForXamlRoot(this.Page.XamlRoot).First(static Entry=>Entry.Child!=null);
        Press(All(Popup.Child).OfType<Button>().First());
        await Task.Delay(300);
        Find<ComboBox>("TimelineSizeBox").SelectedIndex=0;
        var Summary=Find<TextBlock>("TimelineSummary");
        Press(Find<Button>("TimelineWriteFilesButton"));
        var Started=DateTime.UtcNow;
        while(!Summary.Text.Contains("書き出しました",StringComparison.Ordinal)){
            if(Summary.Text.Contains("せん",StringComparison.Ordinal)||DateTime.UtcNow-Started>TimeSpan.FromMinutes(8)){throw new InvalidDataException(Summary.Text+" / "+Find<TextBlock>("Status").Text);}
            await Task.Delay(200);
        }
        Console.WriteLine($"{(DateTime.UtcNow-Started).TotalSeconds:0} 秒 · {Summary.Text}");
        var Exports=Path.Combine(Directory.GetDirectories(Options.Games).Single(),"Exports");
        var Frames=Directory.GetFiles(Path.Combine(Directory.GetDirectories(Exports).Order(StringComparer.Ordinal).Last(),"frames"),"*.png").Order(StringComparer.Ordinal).ToArray();
        var Spreads=Frames.Select(Spread).ToArray();
        Console.WriteLine($"{Frames.Length} 枚、明るさの幅 {Spreads.Min()}～{Spreads.Max()}、違う絵 {Frames.Select(static Entry=>Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(Entry)))).Distinct().Count()} 種類");
        if(Spreads.Min()<20){throw new InvalidDataException("何も写っていない絵があります: "+Frames[Array.IndexOf(Spreads,Spreads.Min())]);}
        Console.WriteLine(Path.GetDirectoryName(Frames[0]));
    }

    /// <summary>絵の中で、いちばん明るい所と暗い所の差。</summary>
    private static int Spread(string PathName){
        using var Image=SKBitmap.Decode(PathName);
        var (Low,High)=(255,0);
        for(var Y=0;Y<Image.Height;Y+=4){
            for(var X=0;X<Image.Width;X+=4){
                int Green=Image.GetPixel(X,Y).Green;
                (Low,High)=(Math.Min(Low,Green),Math.Max(High,Green));
            }
        }
        return High-Low;
    }

    private static void Press(FrameworkElement Target){
        var Peer=Microsoft.UI.Xaml.Automation.Peers.FrameworkElementAutomationPeer.CreatePeerForElement(Target);
        if(Peer is Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider Invoke){Invoke.Invoke();}
        else{((Microsoft.UI.Xaml.Automation.Provider.IToggleProvider)Peer).Toggle();}
    }

    private static T Named<T>(DependencyObject Root,string Name)where T:FrameworkElement=>All(Root).OfType<T>().Single(Entry=>AutomationProperties.GetName(Entry)==Name);

    private static IEnumerable<DependencyObject> All(DependencyObject Root){
        yield return Root;
        for(var Index=0;Index<VisualTreeHelper.GetChildrenCount(Root);Index++){
            foreach(var Item in All(VisualTreeHelper.GetChild(Root,Index))){yield return Item;}
        }
    }
}
