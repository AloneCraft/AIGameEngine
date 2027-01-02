using AIGameEngine.Authoring;
using Microsoft.UI.Xaml.Input;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>「ツール」の画面を、種類ごとに 1 枚の窓にする。並べることも、Studio の外へ出すこともできる。</summary>
public sealed partial class StudioPage{
    private const string ToolPrefix="tool.";
    /// <param name="Id">道具の番号の、点より前の部分。窓の配置の保存にも使うので、後から変えない。</param>
    /// <param name="First">前に開いていた窓を、次の起動で戻すときに見せる道具。</param>
    private sealed record ToolKind(string Id,string Title,string Icon,string First);
    private static ToolKind[] ToolKinds=>[
        new("geo",T("3D 造形","3D sculpt","Escultura 3D","3D 造型","3D 조형"),"brush","geo.sculpt"),new("pixel",T("ドット絵・背景の絵","Pixel & background art","Pixel art y fondos","像素画·背景图","도트·배경 그림"),"palette","pixel.brush"),new("mat",T("材質","Material","Material","材质","재질"),"layers","mat.layer-add"),
        new("world",T("地形・建築","Terrain & building","Terreno y arquitectura","地形·建筑","지형·건축"),"floor","world.sculpt"),new("rig",T("骨・動き・見た目","Rig, motion & looks","Huesos, movimiento, aspecto","骨骼·动作·外观","뼈·움직임·외형"),"rig","rig.autorig"),new("audio",T("音","Sound","Sonido","声音","소리"),"sound","audio.piano-roll"),
        new("vfx",T("効果","Effects","Efectos","特效","효과"),"spark","vfx.particles"),new("feel",T("手触り","Game feel","Sensación","手感","손맛"),"target","feel.director"),new("lookdev",T("空と天候","Sky & weather","Cielo y clima","天空与天气","하늘과 날씨"),"sky","lookdev.director"),
        new("ui",T("画面と言葉","UI & text","Pantallas y textos","界面与文字","화면과 글"),"panel","ui.hud"),new("capture",T("演技・会話","Acting & dialogue","Actuación y diálogo","表演·对话","연기·대화"),"video","capture.performance"),new("nextgen",T("遊びと品質","Gameplay & quality","Juego y calidad","玩法与品质","놀이와 품질"),"flow","nextgen.quest"),
        new("release",T("公開とバランス","Release & balance","Publicación y balance","发布与平衡","공개와 밸런스"),"export","release.package"),new("style",T("世界観","World style","Estilo del mundo","世界观","세계관"),"palette","style.director"),new("optimize",T("最適化・依存","Optimize & deps","Optimizar y dependencias","优化·依赖","최적화·의존"),"cube","optimize.report"),
        new("history",T("履歴","History","Historial","历史","기록"),"clock","history.multiverse"),new("external",T("外部生成","External gen","Generación externa","外部生成","외부 생성"),"ai","external.generate"),
    ];
    private readonly Dictionary<string,ContentControl> ToolHosts=new(StringComparer.Ordinal);

    private static bool IsToolPane(string Pane)=>Pane.StartsWith(ToolPrefix,StringComparison.Ordinal);
    private static string ToolPaneOf(string ToolId){
        var Id=ToolId.Split('.')[0];
        return ToolPrefix+(ToolKinds.Any(Kind=>Kind.Id==Id)?Id:throw new ArgumentException(T($"「{ToolId}」という道具はありません。",$"There is no tool \"{ToolId}\".",$"No existe la herramienta «{ToolId}».",$"没有名为“{ToolId}”的工具。",$"\"{ToolId}\"라는 도구가 없습니다.")));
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
            Host.Content=Ui.Text(T("ゲームを開くと使えます。","Open a game to use this.","Abre un juego para usarlo.","打开游戏后即可使用。","게임을 열면 사용할 수 있습니다."),Quiet:true);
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
