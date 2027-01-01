using AIGameEngine.Authoring;
using Microsoft.UI.Xaml.Input;

namespace AIGameEngine.Studio;

/// <summary>「ツール」の画面を、種類ごとに 1 枚の窓にする。並べることも、Studio の外へ出すこともできる。</summary>
public sealed partial class StudioPage{
    private const string ToolPrefix="tool.";
    /// <param name="Id">道具の番号の、点より前の部分。窓の配置の保存にも使うので、後から変えない。</param>
    /// <param name="First">前に開いていた窓を、次の起動で戻すときに見せる道具。</param>
    private sealed record ToolKind(string Id,string Title,string Icon,string First);
    private static readonly ToolKind[] ToolKinds=[
        new("geo","3D 造形","brush","geo.sculpt"),new("pixel","ドット絵・背景の絵","palette","pixel.brush"),new("mat","材質","layers","mat.layer-add"),
        new("world","地形・建築","floor","world.sculpt"),new("rig","骨・動き・見た目","rig","rig.autorig"),new("audio","音","sound","audio.piano-roll"),
        new("vfx","効果","spark","vfx.particles"),new("feel","手触り","target","feel.director"),new("lookdev","空と天候","sky","lookdev.director"),
        new("ui","画面と言葉","panel","ui.hud"),new("capture","演技・会話","video","capture.performance"),new("nextgen","遊びと品質","flow","nextgen.quest"),
        new("release","公開とバランス","export","release.package"),new("style","世界観","palette","style.director"),new("optimize","最適化・依存","cube","optimize.report"),
        new("history","履歴","clock","history.multiverse"),new("external","外部生成","ai","external.generate"),
    ];
    private readonly Dictionary<string,ContentControl> ToolHosts=new(StringComparer.Ordinal);

    private static bool IsToolPane(string Pane)=>Pane.StartsWith(ToolPrefix,StringComparison.Ordinal);
    private static string ToolPaneOf(string ToolId){
        var Id=ToolId.Split('.')[0];
        return ToolPrefix+(ToolKinds.Any(Kind=>Kind.Id==Id)?Id:throw new ArgumentException($"「{ToolId}」という道具はありません。"));
    }

    private void AddToolPanes(){
        foreach(var Kind in ToolKinds){
            var Host=new ContentControl{IsTabStop=false,Background=Ui.Brush("UiVoid"),HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};
            DockHost.SetPane(Host,ToolPrefix+Kind.Id);
            DockHost.SetTitle(Host,Kind.Title);
            DockHost.SetIcon(Host,Kind.Icon);
            this.ToolHosts.Add(ToolPrefix+Kind.Id,Host);
            this.Docks.Children.Add(Host);
        }
    }
    private string PutTool(string Pane,string ToolId){
        var (Content,Title)=this.MakeDccWorkspace(ToolId);
        this.ToolHosts[Pane].Content=Content;
        return Title;
    }
    /// <summary>前から開いていた窓が見えたとき、まだ中身がなければ作る。</summary>
    private void FillToolPane(string Pane){
        var Host=this.ToolHosts[Pane];
        if(Host.Content is not (null or TextBlock)){return;}
        if(this.Game==null){
            Host.Content=Ui.Text("ゲームを開くと使えます。",Quiet:true);
            return;
        }
        this.PutTool(Pane,ToolKinds.Single(Kind=>ToolPrefix+Kind.Id==Pane).First);
    }
    private void ClearToolPanes(){
        foreach(var Host in this.ToolHosts.Values){Host.Content=null;}
        this.ShowToolLook(null);
    }

    private bool InPane(string Pane)=>this.PaneShown(Pane)&&Contains(this.Docks.ContentOf(Pane),this.FocusedElement());
    /// <summary>入力先が、地図か道具の窓の中にある。シーンのキー操作は使わない。</summary>
    private bool InToolPane=>this.InPane(MapTabPane)||this.ToolHosts.Keys.Any(this.InPane);

    // ---- Studio の外へ出した窓 ----

    /// <summary>確認の小窓を出す先。いま使っている窓の上に出す。</summary>
    private XamlRoot DialogRoot=>this.Docks.FrontRoot??this.XamlRoot!;
    private Panel? MenuHome;
    private int MenuPlace;

    private void ConnectOutside(){
        this.Docks.WindowMade+=Window=>{
            Window.Root.PreviewKeyDown+=this.ShellKeyDown;
            Window.Root.PreviewKeyDown+=this.Docks.StopDrag;
            Window.Root.AddHandler(KeyDownEvent,new KeyEventHandler(this.ShellKeyFallback),handledEventsToo:true);
            Window.Root.AddHandler(PointerWheelChangedEvent,new PointerEventHandler(this.ShellWheel),true);
        };
        this.Docks.WindowLeaving+=Window=>{
            if(this.MenuLayer.Parent==Window.Cover){
                this.CloseMenus();
                this.MoveMenuLayer(this.MenuHome!);
            }
        };
        // 作業中と、Studio の上に確認を出している間は、外の窓も止める。
        this.WorkArea.IsEnabledChanged+=(_,_)=>this.ShowUsable();
        foreach(var Layer in new[]{this.ReviewLayer,this.MapAskLayer}){Layer.RegisterPropertyChangedCallback(VisibilityProperty,(_,_)=>this.ShowUsable());}
    }
    internal void CloseOutside()=>this.Docks.CloseWindows();
    private void ShowUsable()=>this.Docks.SetUsable(this.WorkArea.IsEnabled&&this.ReviewLayer.Visibility==Visibility.Collapsed&&this.MapAskLayer.Visibility==Visibility.Collapsed);

    /// <summary>部品が載っている窓の、一番上の層。</summary>
    private Grid CoverOf(FrameworkElement Item)=>this.Docks.WindowOf(Item)?.Cover??this.Root;
    /// <summary>メニューの層を、開く元の部品と同じ窓へ移す。</summary>
    private Grid PlaceMenuLayer(FrameworkElement Anchor){
        var Cover=this.CoverOf(Anchor);
        this.MenuHome??=(Panel)this.MenuLayer.Parent;
        this.MoveMenuLayer(Cover==this.Root?this.MenuHome:Cover);
        return Cover;
    }
    private void MoveMenuLayer(Panel Goal){
        var Here=(Panel)this.MenuLayer.Parent;
        if(Here==Goal){return;}
        if(Here==this.MenuHome){this.MenuPlace=Here.Children.IndexOf(this.MenuLayer);}
        Here.Children.Remove(this.MenuLayer);
        if(Goal==this.MenuHome){Goal.Children.Insert(this.MenuPlace,this.MenuLayer);}else{Goal.Children.Add(this.MenuLayer);}
        Grid.SetRowSpan(this.MenuLayer,Goal==this.MenuHome?1:2);
        DockWindow.Settle(this.MenuLayer,Goal.XamlRoot);
    }
}
