using System.Runtime.InteropServices.WindowsRuntime;
using AIGameEngine.Authoring;
using AIGameEngine.Studio;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SkiaSharp;
using Windows.System;
using Windows.UI.Input.Preview.Injection;

/// <summary>「ウィンドウ」メニューの「並び」を、メニューから選ぶ、戻す、名前を付けて残す、次の起動で使う、の順に調べる。</summary>
internal sealed class DockPresetProbe(WorkspaceOptions Options,string Output):Application{
    private StudioPage Page=null!;
    private DockHost Docks=null!;

    protected override void OnLaunched(LaunchActivatedEventArgs Args){
        this.Resources.MergedDictionaries.Add(new XamlControlsResources());
        this.Open(this.Check);
    }
    private void Open(Func<Task> Work){
        this.Page=new StudioPage(Options,UiConsistencyExploratoryProbe.GameName,null);
        var Window=new Window{Content=this.Page};
        this.Page.AttachWindow(Window);
        this.Docks=this.Find<DockHost>("Docks");
        this.Page.Loaded+=async (_,_)=>{
            try{
                await this.Settle(600);
                await Work();
            }catch(Exception Error){
                Console.Error.WriteLine(Error);
                await this.Picture("failed");
                Environment.ExitCode=1;
                this.Exit();
            }
        };
        Window.Activate();
    }

    private async Task Check(){
        Require(!this.Find<Button>("ResetPresetButton").IsEnabled&&!this.Find<Button>("PreviousDocksButton").IsEnabled,"初めの並びなのに、戻す操作が使えます。");
        var Rebuilt=0;
        this.Docks.ContentOf("viewport").Unloaded+=(_,_)=>Rebuilt++;
        // 用意した並びを、メニューから順に選ぶ。
        foreach(var Title in new[]{"造形と材質","動きと演出","コード","地形と地図","実行と調整","標準"}){
            await this.Choose(Title);
            var Small=this.Docks.ShownContents.Where(static Item=>Item.ActualWidth<200||Item.ActualHeight<100).Select(static Item=>Item.Name).ToArray();
            Require(Small.Length==0&&this.Docks.IsShown("viewport"),$"「{Title}」で、窓が小さすぎます。 "+string.Join(" ",Small));
            Require(this.Label("PresetsButton")=="並び："+Title,"選んだ並びの名前が出ません。 "+this.Label("PresetsButton"));
            await this.Picture("preset-"+Title);
        }
        Require(Rebuilt==0,"並びを替えると、3D 画面が作り直されます。");

        // 道具の作りかけは、並びを替えて隠れても残る。
        await this.Choose("造形と材質");
        var Tool=(ContentControl)this.Docks.ContentOf("tool.geo");
        var Made=Tool.Content;
        Require(Made is not null,"造形の道具が空です。");
        await this.Choose("コード");
        await this.Choose("造形と材質");
        Require(Tool.Content==Made,"並びを替えると、道具の作りかけが消えます。");

        // 変えると「変更あり」になり、初めの形に戻せる。戻した後で、ひとつ前にも戻せる。
        this.Docks.Hide("details");
        await this.Settle();
        Require(this.Label("PresetsButton").EndsWith("（変更あり）",StringComparison.Ordinal),"並びを変えても「変更あり」が出ません。");
        await this.Press("ResetPresetButton");
        Require(this.Docks.IsShown("details")&&this.Label("PresetsButton")=="並び：造形と材質","初めの形に戻りません。");
        await this.Press("PreviousDocksButton");
        Require(!this.Docks.Layout.Contains("details"),"ひとつ前の並びに戻りません。");
        await this.Press("PreviousDocksButton");
        Require(this.Docks.IsShown("details"),"もう一度戻しても、戻す前になりません。");

        // 外へ出した窓を、まとめて中へ戻す。
        this.Docks.Detach("details");
        this.Docks.Detach("tool.mat");
        await this.Settle(300);
        await this.Press("BringInButton");
        Require(!this.Docks.HasOutside&&this.Docks.Layout.Contains("details")&&this.Docks.Layout.Contains("tool.mat"),"外の窓が中へ戻りません。");
        Require(!this.Find<Button>("BringInButton").IsEnabled,"外の窓がないのに、戻す操作が使えます。");

        // 矢印だけで、並びの一覧へ入って戻れる。
        await this.Press("WindowMenuButton");
        this.Find<Button>("PresetsButton").Focus(FocusState.Keyboard);
        var Hand=InputInjector.TryCreate()??throw new InvalidOperationException("試験用の入力を作れません。");
        await this.Key(Hand,VirtualKey.Right);
        Require(this.Focused()=="造形と材質","右矢印で、選んでいる並びへ移りません。 "+this.Focused());
        await this.Picture("preset-menu");
        await this.Key(Hand,VirtualKey.Left);
        Require(this.Focused().StartsWith("並び：",StringComparison.Ordinal),"左矢印で、元の段へ戻りません。 "+this.Focused());
        await this.Key(Hand,VirtualKey.Escape);

        // 名前を付けて残す。小窓から入力する。
        this.Docks.Detach("log");
        await this.Settle(300);
        await this.Press("SavePresetButton");
        await this.Settle(400);
        var Dialog=this.Dialog();
        var Name=Descendants(Dialog).OfType<TextBox>().Single();
        Require(Name.Text=="自分の並び 1","保存の名前の初めの値が違います。 "+Name.Text);
        Name.Text="標準";
        await this.Answer(Dialog);
        Require(this.Popups.Any(),"用意した並びと同じ名前で保存できます。");
        await this.Picture(Dialog,"preset-save");
        Name.Text="夜の作業";
        await this.Answer(Dialog);
        await this.Settle(400);
        Require(this.Label("PresetsButton")=="並び：夜の作業","保存した並びが選ばれません。 "+this.Label("PresetsButton"));
        await this.Choose("標準");
        Require(!this.Docks.HasOutside,"標準に戻しても、外の窓が残ります。");
        await this.Choose("夜の作業");
        Require(this.Docks.IsOutside("log"),"保存した並びの、外の窓が出ません。");

        // 整理の小窓で、名前を変える。
        await this.Press("EditPresetsButton");
        await this.Settle(400);
        Dialog=this.Dialog();
        await this.Picture(Dialog,"preset-edit");
        Descendants(Dialog).OfType<TextBox>().Single().Text="朝の作業";
        await this.Answer(Dialog);
        await this.Settle(400);
        Require(this.Label("PresetsButton")=="並び：朝の作業","並びの名前が変わりません。 "+this.Label("PresetsButton"));

        // 次の起動でも、選んだ並びと作者の並びが残る。
        this.Page.CloseOutside();
        this.Page.Stop();
        this.Open(async ()=>{
            Require(this.Label("PresetsButton")=="並び：朝の作業"&&this.Docks.IsOutside("log"),"次の起動に、選んだ並びが残りません。 "+this.Label("PresetsButton"));
            // 選んでいる並びを消すと「標準」に移る。窓は動かない。
            await this.Press("EditPresetsButton");
            await this.Settle(400);
            var Last=this.Dialog();
            var Delete=Descendants(Last).OfType<CheckBox>().Single(static Item=>AutomationProperties.GetName(Item)=="削除");
            ((IToggleProvider)new CheckBoxAutomationPeer(Delete)).Toggle();
            await this.Answer(Last);
            await this.Settle(400);
            Require(this.Label("PresetsButton")=="並び：標準（変更あり）"&&this.Docks.IsOutside("log")&&!this.Find<Button>("EditPresetsButton").IsEnabled,"消した並びが残ります。 "+this.Label("PresetsButton"));
            this.Page.CloseOutside();
            this.Page.Stop();
            Console.WriteLine("窓の並びの選択、戻す操作、保存を確認しました。出力先: "+Output);
            this.Exit();
        });
    }

    private T Find<T>(string Name) where T:FrameworkElement{
        const System.Reflection.BindingFlags Any=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Public;
        return (T)(typeof(StudioPage).GetProperty(Name,Any)?.GetValue(this.Page)??typeof(StudioPage).GetField(Name,Any)?.GetValue(this.Page)??throw new InvalidDataException(Name+" がありません。"));
    }
    private string Label(string Name)=>AutomationProperties.GetName(this.Find<Button>(Name));
    private string Focused()=>FocusManager.GetFocusedElement(this.Page.XamlRoot!) is FrameworkElement Item?AutomationProperties.GetName(Item):"なし";
    private async Task Choose(string Title){
        await this.Press("WindowMenuButton");
        await this.Press("PresetsButton");
        Require(this.Find<FrameworkElement>("PresetPage").ActualWidth>100,"「並び」を押しても、一覧が出ません。");
        Invoke(this.Find<StackPanel>("PresetList").Children.OfType<Button>().Single(Item=>AutomationProperties.GetName(Item)==Title));
        await this.Settle(500);
        Require(this.Find<FrameworkElement>("MenuLayer").Visibility==Visibility.Collapsed,"並びを選んでも、メニューが閉じません。");
    }
    private async Task Press(string Name){
        Invoke(this.Find<Button>(Name));
        await this.Settle();
    }
    private async Task Key(InputInjector Hand,VirtualKey Key){
        Hand.InjectKeyboardInput([new(){VirtualKey=(ushort)Key}]);
        Hand.InjectKeyboardInput([new(){VirtualKey=(ushort)Key,KeyOptions=InjectedInputKeyOptions.KeyUp}]);
        await this.Settle();
    }
    /// <summary>小窓は、いま使っている窓に出る。画面なしでは、外へ出した窓が使っている窓のままになる。</summary>
    private IEnumerable<Microsoft.UI.Xaml.Controls.Primitives.Popup> Popups=>this.Docks.OutsideRoots.Select(static Root=>Root.XamlRoot).Append(this.Page.XamlRoot)
        .SelectMany(static Root=>VisualTreeHelper.GetOpenPopupsForXamlRoot(Root!));
    private ContentDialog Dialog()=>this.Popups
        .Select(static Popup=>Popup.Child).SelectMany(static Child=>Descendants(Child).Prepend((DependencyObject)Child)).OfType<ContentDialog>().First();
    private async Task Answer(ContentDialog Dialog){
        Invoke(Descendants(Dialog).OfType<Button>().Single(static Item=>Item.Name=="PrimaryButton"));
        await this.Settle();
    }
    private static void Invoke(Button Target)=>((IInvokeProvider)new ButtonAutomationPeer(Target)).Invoke();
    /// <summary>小窓のボタンは形の中にあるので、見た目の木をたどる。</summary>
    private static IEnumerable<DependencyObject> Descendants(DependencyObject Root)=>Enumerable.Range(0,VisualTreeHelper.GetChildrenCount(Root))
        .Select(Index=>VisualTreeHelper.GetChild(Root,Index)).SelectMany(static Child=>Descendants(Child).Prepend(Child));
    private async Task Settle(int Ms=120){
        await Task.Delay(Ms);
        this.Page.UpdateLayout();
        await Task.Delay(40);
    }
    private static void Require(bool Condition,string Message){
        if(!Condition){throw new InvalidDataException(Message);}
    }
    private Task Picture(string Name)=>this.Picture(this.Page,Name);
    private async Task Picture(FrameworkElement Target,string Name){
        var Bitmap=new RenderTargetBitmap();
        await Bitmap.RenderAsync(Target);
        using var Image=SKImage.FromPixelCopy(new SKImageInfo(Bitmap.PixelWidth,Bitmap.PixelHeight,SKColorType.Bgra8888,SKAlphaType.Premul),(await Bitmap.GetPixelsAsync()).ToArray());
        using var Png=Image.Encode(SKEncodedImageFormat.Png,100);
        File.WriteAllBytes(Path.Combine(Output,Name+".png"),Png.ToArray());
    }
}
