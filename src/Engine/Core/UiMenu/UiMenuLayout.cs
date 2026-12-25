using System.Numerics;
namespace CSharpGameEngine.Ui;
/// <summary>字と絵の大きさを測る。環境ごとに渡す。</summary>
public interface IUiMeasure {
    Vector2 Text(string Font,string Text,float Size);
    /// <summary>絵の画素の大きさ。読めなければ 0。</summary>
    Vector2 Image(string Path);
}
/// <summary>長い一覧を、何行送って見せているか。メニューの名前ごとに覚える。いつでも作り直せる。</summary>
public sealed class UiMenuScroll {
    /// <summary>一番上に見せる行の番号。</summary>
    public Dictionary<string,int>First { get; }=new(StringComparer.Ordinal);
    /// <summary>選んでいる行が見えるように送る。車輪で送っている間は false。</summary>
    public bool FollowsSelection { get;set; }=true;
}
/// <summary>並べた部品 1 つ。</summary>
public sealed class UiBox {
    /// <summary>元の部品。エンジンが作る部品なら <see langword="null"/>。</summary>
    public UiNode?Node { get;internal init; }
    public UiPart?Part=>this.Node?.Part;
    /// <summary>入れ子のメニューを開く行は、<see cref="UiKind.Item"/> になる。</summary>
    public UiKind Kind { get;internal init; }
    /// <summary>項目の中の部品なら、<c>label</c> などの名前。部品そのものなら空。</summary>
    public string Inner { get;internal init; }="";
    public Vector2 Place { get;internal set; }
    public Vector2 Size { get;internal set; }
    public IReadOnlyList<UiBox>Children { get;internal set; }=[];
    /// <summary>出す字。折り返した所には改行が入る。</summary>
    public string Text { get;internal set; }="";
    /// <summary>中の部品を並べる向き。</summary>
    internal bool IsRow { get;init; }
    /// <summary>前と後ろに、送ると見える行がある。</summary>
    internal bool HasBefore { get;init; }
    internal bool HasAfter { get;init; }
    internal UiBox?Bar=>this.Children.FirstOrDefault(static Part=>Part.Inner==UiLookTable.Bar);
    /// <summary>帯の左端を 0、右端を 1 とした場所。端より外は、端とみなす。</summary>
    internal float BarShareAt(float X){
        if(this.Bar is not { Size.X:>0f }Bar){ return 0f; }
        return Math.Clamp((X-Bar.Place.X)/Bar.Size.X,0f,1f);
    }
    internal bool Holds(Vector2 Point)=>Point.X>=this.Place.X&&Point.Y>=this.Place.Y&&Point.X<this.Place.X+this.Size.X&&Point.Y<this.Place.Y+this.Size.Y;
}
/// <summary>押した場所に何があるか。</summary>
/// <param name="Box">押せる行か、<c>back</c>。無ければ <see langword="null"/>。</param>
/// <param name="IsOnSurface">行が無くても、画面の部品の面の上なら true。</param>
/// <param name="BarShare"><c>slider</c> の帯の上なら、左端を 0、右端を 1 とした場所。帯の外なら <see langword="null"/>。</param>
public readonly record struct UiMenuHit(UiBox?Box,bool IsOnSurface,float?BarShare);
/// <summary>画面 1 つを並べた結果。状態の無い値だけで決まるので、選んでも、押しても、場所は変わらない。</summary>
public sealed class UiMenuLayout {
    private readonly Dictionary<string,UiBox>Rows=new(StringComparer.Ordinal);
    private UiMenuLayout(Vector2 Screen,IReadOnlyList<UiBox>Layers,IReadOnlyList<UiBox>Mades){
        this.Screen=Screen;
        this.Layers=Layers;
        this.Mades=Mades;
        foreach(var Layer in Layers){ this.Index(Layer); }
    }
    private void Index(UiBox Owner){
        foreach(var Child in Owner.Children){
            if(Child.Node is not { }Node||Child.Inner.Length>0){ continue; }
            this.Rows[Node.Key]=Child;
            // 繰り返しの部品を名前だけで聞かれたら、最初の行を答える。
            this.Rows.TryAdd(Node.Name,Child);
            if(Child.Kind==UiKind.Group){ this.Index(Child); }
        }
    }
    public Vector2 Screen { get; }
    /// <summary>奥から順の、入れ物。先頭は画面そのもので、その後に、見えているメニューが外側から並ぶ。</summary>
    public IReadOnlyList<UiBox>Layers { get; }
    /// <summary>エンジンが作る部品。奥から順に並べる。</summary>
    public IReadOnlyList<UiBox>Mades { get; }

    /// <param name="At"><see cref="UiMenu.Settle"/> で直した状態。</param>
    /// <param name="Scroll">送った行数の控え。選んでいる行が見える所まで、ここで送る。無ければ、先頭から見せる。</param>
    public static UiMenuLayout Create(UiMenu Menu,UiMenuState At,Vector2 Screen,IUiMeasure Measure,UiMenuScroll?Scroll=null){
        ArgumentNullException.ThrowIfNull(Menu);
        ArgumentNullException.ThrowIfNull(Measure);
        if(!Menu.IsVisible){ return new(Screen,[],[]); }
        var Flow=new UiFlowLayout(Menu,Screen,Measure);
        var Kept=Scroll??new();
        var Opened=Menu.Opened(At);
        var Layers=new List<UiBox>();
        // 部品だけの画面は送らない。menu の無い、押せる物のある画面は、画面そのものが 1 つのメニューになる。
        if(Opened[0].Kind==UiKind.Menu){ Layers.Add(Outermost(Flow,Flow.Build(Menu.Root))); }
        if(Opened[0].IsGone){ return new(Screen,Layers,[]); }
        for(var Depth=0;Depth<Opened.Count;Depth++){
            var Surface=Flow.Build(Opened[Depth]);
            var Style=Surface.Style;
            var Offset=Style.Offset(0);
            UiBox?Row=null;
            var Submenu="";
            var Room=Flow.RoomAt(Style.Place??"top-left",Offset);
            if(Depth>0){
                Row=Find(Layers[^1],Opened[Depth].Key);
                Submenu=Menu.StyleOf(Opened[Depth-1].Part).Submenu;
                if(Style.Place is null){
                    // 内側へ戻すので、画面の全部を使える。帯の下に出る一覧だけは、帯を隠さない長さにする。下が狭ければ、上へ戻す。
                    Room=Screen;
                    if(Submenu=="below"&&!Style.IsRow&&Row is not null){
                        var Below=Screen.Y-Row.Place.Y-Row.Size.Y-Offset.Y;
                        if(Below>=Screen.Y*0.5f){ Room.Y=Below; }
                    }
                }
            }
            if(Menu.HasPressable){
                // 外側のメニューは、開いている行がいつも見えていないと、下位の出る場所が決まらない。
                var Name=Opened[Depth].Name;
                var Wanted=-1;
                if(Depth+1<Opened.Count){ Wanted=Surface.IndexOf(Opened[Depth+1].Key); }
                else if(Kept.FollowsSelection){ Wanted=Surface.IndexOf(Menu.Chosen(At)?.Key??""); }
                Kept.First[Name]=Flow.Fit(Surface,Kept.First.GetValueOrDefault(Name),Wanted,UiFlowLayout.Along(Room,Style.IsRow));
            }
            if(Depth==0){
                Layers.Add(Outermost(Flow,Surface));
                continue;
            }
            var Parent=Layers[^1];
            var Size=Flow.SizeOf(Surface);
            var Place=Parent.Place;
            if(Style.Place is not null){ Place=Flow.Anchor(Style.Place,Size); }
            else if(Row is not null&&Submenu=="below"){ Place=Row.Place+new Vector2(0f,Row.Size.Y); }
            else if(Row is not null&&Submenu=="beside"){ Place=Row.Place+new Vector2(Row.Size.X,0f); }
            Place=Vector2.Max(Vector2.Min(Place+Offset,Screen-Size),Vector2.Zero);
            if(Submenu=="replace"){ Layers.RemoveAt(Layers.Count-1); }
            Layers.Add(Flow.Arrange(Surface,Place,Size));
        }
        return new(Screen,Layers,Made(Menu,At,Flow,Layers[^1],Opened));
    }
    private static UiBox Outermost(UiFlowLayout Flow,UiFlowNode Surface){
        var Size=Flow.SizeOf(Surface);
        return Flow.Arrange(Surface,Flow.Anchor(Surface.Style.Place??"top-left",Size)+Surface.Style.Offset(0),Size);
    }
    private static UiBox?Find(UiBox Owner,string Key){
        foreach(var Child in Owner.Children){
            if(Child.Inner.Length>0){ continue; }
            if(Child.Node?.Key==Key){ return Child; }
            if(Child.Kind==UiKind.Group&&Find(Child,Key) is { }Found){ return Found; }
        }
        return null;
    }
    private static List<UiBox>Made(UiMenu Menu,UiMenuState At,UiFlowLayout Flow,UiBox Deepest,IReadOnlyList<UiNode>Opened){
        var Result=new List<UiBox>();
        void Write(UiKind Kind,string Text){
            if(Menu.MadeStyleOf(Kind) is not { }Style||(Text.Length==0&&Style.Height is null&&!Style.IsFullHeight)){ return; }
            Result.Add(Flow.Made(Kind,Style,Text));
        }
        Write(UiKind.Title,Opened[^1].TextOf("text"));
        var Chosen=Menu.Chosen(At);
        var Help="";
        if(Chosen is not null){ Help=Chosen.TextOf("help"); }
        Write(UiKind.HelpLine,Help);
        if(Menu.TakesInput&&Menu.MadeStyleOf(UiKind.Back) is { }Back){ Result.Add(Flow.Mark(UiKind.Back,Back)); }
        if(Chosen is not null&&Find(Deepest,Chosen.Key) is { }Row&&Menu.MadeStyleOf(UiKind.Cursor) is { }Cursor){
            var Box=Flow.Mark(UiKind.Cursor,Cursor);
            Box.Place=new Vector2(Row.Place.X,Row.Place.Y+(Row.Size.Y-Box.Size.Y)*0.5f)+Cursor.Offset(0);
            Result.Add(Box);
        }
        return Result;
    }

    /// <summary>名前か <see cref="UiNode.Key"/> の部品。入れ子のメニューなら、親の中の 1 行。繰り返しの部品を名前だけで聞くと、見えている最初の行。見えていなければ <see langword="null"/>。</summary>
    public UiBox?Row(string Name)=>this.Rows.GetValueOrDefault(Name);
    /// <summary>開いているメニューの中身。</summary>
    public UiBox?Surface(string Menu)=>this.Layers.FirstOrDefault(Layer=>Layer.Part!.Name==Menu);
    public UiBox?Made(UiKind Kind)=>this.Mades.FirstOrDefault(Box=>Box.Kind==Kind);
    public UiMenuHit HitAt(Vector2 Point){
        if(this.Made(UiKind.Back) is { }Back&&Back.Holds(Point)){ return new(Back,true,null); }
        for(var Index=this.Layers.Count-1;Index>=0;Index--){
            var Layer=this.Layers[Index];
            UiBox?Best=null;
            var Least=float.PositiveInfinity;
            var IsOnPart=false;
            void Look(UiBox Owner){
                foreach(var Child in Owner.Children){
                    if(Child.Kind==UiKind.Group){ Look(Child); }
                    if(!Child.Holds(Point)){ continue; }
                    IsOnPart=true;
                    var Far=Vector2.DistanceSquared(Child.Place+Child.Size*0.5f,Point);
                    if(!Child.Part!.IsPressable||Far>Least){ continue; }
                    Least=Far;
                    Best=Child;
                }
            }
            Look(Layer);
            if(Best is not null){ return new(Best,true,BarAt(Best,Point)); }
            // 画面そのものは、部品の間に何も描かないので、部品の上だけを面とみなす。
            if(IsOnPart||(Layer.Kind==UiKind.Menu&&Layer.Holds(Point))){ return new(null,true,null); }
        }
        return new(null,false,null);
    }
    private static float?BarAt(UiBox Row,Vector2 Point){
        if(Row is not { Kind:UiKind.Slider,Bar:{ }Bar }||Point.X<Bar.Place.X||Point.X>Bar.Place.X+Bar.Size.X){ return null; }
        return Row.BarShareAt(Point.X);
    }
}
