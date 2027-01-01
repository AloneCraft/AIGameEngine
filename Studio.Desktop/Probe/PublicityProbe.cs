using AIGameEngine.Studio;
using System.Reflection;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Media;
using SkiaSharp;

/// <summary>
/// 実際のゲームの画面から、広報の看板と予告映像を書き出す。大きさ、中身、動きを調べる。
/// 渡したフォルダーには、ビルドできるゲームが 1 つ要る。窓は出さない。ゲームの Exports/Release に絵を書く。
/// </summary>
internal sealed class PublicityProbe(AIGameEngine.Authoring.WorkspaceOptions Options,string ScenePath):Application{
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
        await Task.Delay(1500);
        typeof(StudioPage).GetMethod("OpenDccWorkspace",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(this.Page,["release.package"]);
        await Task.Delay(500);
        var (Sheet,Status)=(Find<DockHost>("Docks").ContentOf(this.Page.LatestPane!),Find<TextBlock>("Status"));
        All(Sheet).OfType<TextBox>().Single(static Box=>Box.Text.Length==0).Text="門の先へ、灯りを運ぼう";
        // 欄の知らせは、少し後に届く
        await Task.Delay(200);
        Press(Named<Button>(Sheet,"素材を書き出す"));
        var Started=DateTime.UtcNow;
        while(!Status.Text.Contains("書き出しました",StringComparison.Ordinal)){
            if(Status.Text.Contains("せん",StringComparison.Ordinal)||DateTime.UtcNow-Started>TimeSpan.FromMinutes(8)){throw new InvalidDataException(Status.Text);}
            await Task.Delay(200);
        }
        Console.WriteLine($"{(DateTime.UtcNow-Started).TotalSeconds:0} 秒 · {Status.Text}");
        var Folder=Directory.GetDirectories(Path.Combine(Directory.GetDirectories(Options.Games).Single(),"Exports","Release")).Order(StringComparer.Ordinal).Last();
        foreach(var (Name,Width,Height) in new[]{("看板.png",1920,1080),("看板_小.png",1280,720)}){
            using var Cover=SKBitmap.Decode(Path.Combine(Folder,Name));
            if((Cover.Width,Cover.Height)!=(Width,Height)){throw new InvalidDataException($"{Name} の大きさが {Cover.Width}×{Cover.Height} です。");}
        }
        var Frames=Directory.GetFiles(Path.Combine(Folder,"予告"),"*.png",SearchOption.AllDirectories).Order(StringComparer.Ordinal).ToArray();
        var Spreads=Frames.Append(Path.Combine(Folder,"看板.png")).Append(Path.Combine(Folder,"看板_小.png")).Select(Spread).ToArray();
        var Kinds=Frames.Select(static Entry=>Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(Entry)))).Distinct().Count();
        Console.WriteLine($"予告 {Frames.Length} 枚、違う絵 {Kinds} 種類、明るさの幅 {Spreads.Min()}～{Spreads.Max()}");
        if(Spreads.Min()<20||Kinds<Frames.Length/2){throw new InvalidDataException("何も写っていない絵か、動かない映像です。");}
        Console.WriteLine(Folder);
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
