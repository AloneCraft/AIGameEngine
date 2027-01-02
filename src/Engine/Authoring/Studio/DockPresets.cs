using AIGameEngine.Contracts;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.Studio;

/// <summary>名前の付いた窓の並び。</summary>
/// <param name="Id">保存に使うので、後から変えない。作者が作った並びは <see cref="DockPresets.MineId"/> で作る。</param>
internal sealed record DockPreset(string Id,string Title,string Icon,DockLayout Layout){
    internal bool IsMine=>this.Id.StartsWith(DockPresets.MinePrefix,StringComparison.Ordinal);
}

/// <summary>初めから用意する並びと、作者が作った並びの決まり。窓の名前は、画面の側の名前と同じ物を使う。</summary>
internal static class DockPresets{
    internal const string MinePrefix="my:";
    private const string View="viewport",Timeline="timeline",Source="source",Outliner="outliner",Details="details",Chat="ai",
        Files="content",Log="log",Map="map",Profile="profile",Shape="tool.geo",Material="tool.mat",World="tool.world",Rig="tool.rig";

    private static DockPreset[]? Made;
    private static UiLanguage MadeIn;
    internal static DockPreset Standard=>BuiltIn[0];
    /// <summary>名前は表示言語で変わる。同じ言語の間は、同じ物を返す。</summary>
    internal static DockPreset[] BuiltIn{
        get{
            if(Made==null||MadeIn!=UiText.Current){(Made,MadeIn)=(Build(),UiText.Current);}
            return Made;
        }
    }

    private static DockPreset[] Build()=>[
        new("standard",T("標準","Standard","Estándar","标准","표준"),"panel",Of(Columns(1,
            Rows(.79,Tabs(.62,View,Timeline,Source),Tabs(.38,Files,Log)),
            Rows(.21,Tabs(.44,Outliner),Tabs(.56,Details,Chat))))),
        new("shape",T("造形と材質","Modeling and materials","Modelado y materiales","造型与材质","조형과 재질"),"brush",Of(Columns(1,
            Rows(.8,Columns(.7,Tabs(.5,Shape,Material),Tabs(.5,View)),Tabs(.3,Files)),
            Tabs(.2,Details)))),
        new("motion",T("動きと演出","Motion and sequences","Movimiento y secuencias","动作与演出","동작과 연출"),"film",Of(Rows(1,
            Columns(.62,Tabs(.74,View,Source),Rows(.26,Tabs(.4,Outliner),Tabs(.6,Details,Rig))),
            Tabs(.38,Timeline)))),
        new("code",T("コード","Code","Código","代码","코드"),"code",Of(Columns(1,
            Rows(.64,Tabs(.74,Source),Tabs(.26,Log)),
            Rows(.36,Tabs(.5,View),Tabs(.5,Chat))))),
        new("world",T("地形と地図","Terrain and maps","Terreno y mapas","地形与地图","지형과 지도"),"floor",Of(Columns(1,
            Rows(.66,Columns(.72,Tabs(.5,View),Tabs(.5,Map)),Tabs(.28,Files)),
            Rows(.34,Tabs(.62,World),Tabs(.38,Details))))),
        new("run",T("実行と調整","Run and tune","Ejecutar y ajustar","运行与调整","실행과 조정"),"gauge",Of(Columns(1,
            Rows(.72,Tabs(.74,View,Source),Tabs(.26,Log)),
            Rows(.28,Tabs(.5,Profile),Tabs(.5,Details))))),
    ];

    private static DockLayout Of(DockNode Root)=>new(Root,[]);
    private static DockTabs Tabs(double Weight,params string[] Panes)=>new(Weight,Panes,Panes[0]);
    private static DockSplit Columns(double Weight,params DockNode[] Children)=>new(Weight,true,Children);
    private static DockSplit Rows(double Weight,params DockNode[] Children)=>new(Weight,false,Children);

    internal static string MineId(string Title)=>MinePrefix+Title;
    /// <summary>並びの名前として使えないときに、その理由を返す。使えるなら null。</summary>
    /// <param name="Others">作者が作った、ほかの並びの名前。</param>
    internal static string? Problem(string Title,IEnumerable<string> Others){
        if(string.IsNullOrWhiteSpace(Title)){return T("並びの名前を入力してください。","Enter a layout name.","Escriba un nombre de diseño.","请输入布局名称。","배치 이름을 입력하세요.");}
        if(BuiltIn.Any(Item=>Item.Title==Title)||Others.Contains(Title,StringComparer.Ordinal)){return T($"「{Title}」はもうあります。",$"“{Title}” already exists.",$"«{Title}» ya existe.",$"“{Title}”已存在。",$"‘{Title}’은(는) 이미 있습니다.");}
        return null;
    }
    private static string NumberedTitle(int Number)=>T($"自分の並び {Number}",$"My layout {Number}",$"Mi diseño {Number}",$"我的布局 {Number}",$"내 배치 {Number}");
    /// <summary>まだ使っていない名前。</summary>
    internal static string FreeTitle(IReadOnlyCollection<string> Others){
        var Number=1;
        while(Others.Contains(NumberedTitle(Number),StringComparer.Ordinal)){Number++;}
        return NumberedTitle(Number);
    }

    /// <summary>
    /// この並びにない窓を、どこに開くかを決める並び。<paramref name="Middle"/> のうち足りない物を、中央の場所のタブに加える。
    /// 中央は、<paramref name="Middle"/> の窓がある最も広い場所。ビューポートを隠さないように、ビューポートだけの場所は後回しにする。
    /// </summary>
    internal static DockLayout Guide(DockLayout Layout,IReadOnlyList<string> Middle){
        var Goal=Areas(Layout.Root,1).Where(Place=>Place.Tabs.Panes.Any(Middle.Contains))
            .OrderBy(static Place=>Place.Tabs.Panes is [View]).ThenByDescending(static Place=>Place.Area).Select(static Place=>Place.Tabs).FirstOrDefault();
        if(Goal==null){return Layout;}
        return Layout with{Root=Add(Layout.Root!)};
        DockNode Add(DockNode Node)=>Node switch{
            DockTabs Tabs when ReferenceEquals(Tabs,Goal)=>Tabs with{Panes=[..Tabs.Panes,..Middle.Where(Pane=>!Layout.Contains(Pane))]},
            DockSplit Split=>Split with{Children=[..Split.Children.Select(Add)]},
            _=>Node,
        };
    }
    private static IEnumerable<(DockTabs Tabs,double Area)> Areas(DockNode? Node,double Area)=>Node switch{
        DockTabs Tabs=>[(Tabs,Area)],
        DockSplit Split=>Split.Children.SelectMany(Child=>Areas(Child,Area*Child.Weight/Split.Children.Sum(static Item=>Item.Weight))),
        _=>[],
    };
}
