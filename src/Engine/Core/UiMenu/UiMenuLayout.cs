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
    /// <summary>入れ物の中の、何行目か。まとまりなら、中の最初の行。</summary>
    internal int Row { get;init; }
    /// <summary>入れ物の中の、見えている何行目か。まとまりの中の行も通して数える。まとまりなら、中の最初の行。</summary>
    internal int Order { get;private set; }
    /// <summary>行の順を、上から決める。</summary>
    internal int Count(int From){
        this.Order=From;
        if(this.Kind is not (UiKind.Screen or UiKind.Menu or UiKind.Group)){ return From+1; }
        foreach(var Child in this.Children){ From=Child.Count(From); }
        return From;
    }
    internal UiStyle Style { get;init; }=null!;
    /// <summary>
    /// 傾きと大きさ。自分の物と、入れ物の物を合わせてある。<see cref="Place"/> と <see cref="Size"/> は、これをかける前の場所。
    /// 状態の無い値だけで決まるので、時間では動かない。
    /// </summary>
    public Matrix3x2 Turn { get;internal set; }=Matrix3x2.Identity;
    /// <summary>自分の傾きと大きさを、中央を中心にかけ、その後で入れ物の物をかける。</summary>
    internal static Matrix3x2 TurnOf(Vector2 Center,float Tilt,float Scale,Vector2 Shift,in Matrix3x2 Outer){
        if(Tilt==0f&&Scale==1f){
            if(Shift==Vector2.Zero){ return Outer; }
            return UiMath.Multiply(Matrix3x2.CreateTranslation(Shift),in Outer);
        }
        return UiMath.Multiply(UiMath.Around(Center,Tilt,Scale,Shift),in Outer);
    }
    /// <summary>自分と、中の部品の傾きを決める。</summary>
    internal void Settle(in Matrix3x2 Outer){
        this.Turn=TurnOf(this.Center,this.Style.TiltAt(this.Row),this.Style.ScaleAt(this.Row),Vector2.Zero,in Outer);
        foreach(var Child in this.Children){ Child.Settle(this.Turn); }
    }
    internal Vector2 Center=>this.Place+this.Size*0.5f;
    /// <summary>画面の点を、傾ける前の場所へ戻す。大きさが 0 の部品には、どの点も入らない。</summary>
    private bool ToLocal(Vector2 Point,out Vector2 Local){
        Local=Point;
        if(this.Turn.IsIdentity){ return true; }
        if(!Matrix3x2.Invert(this.Turn,out var Back)){ return false; }
        Local=UiMath.Transform(Point,Back);
        return true;
    }
    /// <summary>中の部品を並べる向き。</summary>
    internal bool IsRow { get;init; }
    /// <summary>前と後ろに、送ると見える行がある。</summary>
    internal bool HasBefore { get;init; }
    internal bool HasAfter { get;init; }
    internal UiBox?Bar=>this.Children.FirstOrDefault(static Part=>Part.Inner==UiLookTable.Bar);
    /// <summary>帯の左端を 0、右端を 1 とした場所。端より外は、端とみなす。</summary>
    internal float BarShareAt(Vector2 Point){
        if(this.Bar is not { Size.X:>0f }Bar||!Bar.ToLocal(Point,out var Local)){ return 0f; }
        return Math.Clamp((Local.X-Bar.Place.X)/Bar.Size.X,0f,1f);
    }
    /// <summary>帯の左端から右端までの間か。</summary>
    internal bool IsAlongBar(Vector2 Point)=>this.Bar is { }Bar&&Bar.ToLocal(Point,out var Local)&&Local.X>=Bar.Place.X&&Local.X<=Bar.Place.X+Bar.Size.X;
    /// <summary>押せる場所に入っているか。</summary>
    public bool Holds(Vector2 Point)=>this.ToLocal(Point,out var Local)&&Local.X>=this.Place.X&&Local.Y>=this.Place.Y&&Local.X<this.Place.X+this.Size.X&&Local.Y<this.Place.Y+this.Size.Y;
    /// <summary>広さが足りている向きに、縁の外で受け取る長さ。指で押す場所の長さに対する割合。約 7 mm の指なら、約 1 mm になる。</summary>
    private const float Slip=0.125f;
    /// <summary>
    /// 縦と横を、画面での長さが <paramref name="Reach"/> になるまで両側へ広げた四角に入っているか。足りている向きも、指の場所のずれの分だけは広げる。
    /// 入っていれば、元の四角の縁までの、画面での距離を返す。
    /// </summary>
    internal float?NearnessTo(Vector2 Point,float Reach){
        if(this.Size.X<=0f||this.Size.Y<=0f||!this.ToLocal(Point,out var Local)){ return null; }
        // 傾けた向きごとの、画面での長さの倍率。
        var Zoom=new Vector2(new Vector2(this.Turn.M11,this.Turn.M12).Length(),new Vector2(this.Turn.M21,this.Turn.M22).Length());
        var Far=Vector2.Abs(Local-this.Center)*Zoom;
        var Half=this.Size*0.5f*Zoom;
        var Wide=Vector2.Max(Half+new Vector2(Reach*Slip),new Vector2(Reach*0.5f));
        if(Far.X>Wide.X||Far.Y>Wide.Y){ return null; }
        return Vector2.Max(Far-Half,Vector2.Zero).Length();
    }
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
        foreach(var Layer in Layers){
            Layer.Count(0);
            this.Index(Layer);
        }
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
                        var Below=Screen.Y-UiMath.Transform(Row.Place+new Vector2(0f,Row.Size.Y),Row.Turn).Y-Offset.Y;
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
            else if(Row is not null&&Submenu=="below"){ Place=UiMath.Transform(Row.Place+new Vector2(0f,Row.Size.Y),Row.Turn); }
            else if(Row is not null&&Submenu=="beside"){ Place=UiMath.Transform(Row.Place+new Vector2(Row.Size.X,0f),Row.Turn); }
            Place=Vector2.Max(Vector2.Min(Place+Offset,Screen-Size),Vector2.Zero);
            if(Submenu=="replace"){ Layers.RemoveAt(Layers.Count-1); }
            Layers.Add(Settled(Flow.Arrange(Surface,Place,Size)));
        }
        return new(Screen,Layers,Made(Menu,At,Flow,Layers[^1],Opened));
    }
    private static UiBox Outermost(UiFlowLayout Flow,UiFlowNode Surface){
        var Size=Flow.SizeOf(Surface);
        return Settled(Flow.Arrange(Surface,Flow.Anchor(Surface.Style.Place??"top-left",Size)+Surface.Style.Offset(0),Size));
    }
    private static UiBox Settled(UiBox Layer){
        Layer.Settle(Matrix3x2.Identity);
        return Layer;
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
            Box.Place=UiMath.Transform(new Vector2(Row.Place.X,Row.Place.Y+Row.Size.Y*0.5f),Row.Turn)-new Vector2(0f,Box.Size.Y*0.5f)+Cursor.Offset(0);
            Result.Add(Box);
        }
        foreach(var Box in Result){ Box.Settle(Matrix3x2.Identity); }
        return Result;
    }

    /// <summary>名前か <see cref="UiNode.Key"/> の部品。入れ子のメニューなら、親の中の 1 行。繰り返しの部品を名前だけで聞くと、見えている最初の行。見えていなければ <see langword="null"/>。</summary>
    public UiBox?Row(string Name)=>this.Rows.GetValueOrDefault(Name);
    /// <summary>開いているメニューの中身。</summary>
    public UiBox?Surface(string Menu)=>this.Layers.FirstOrDefault(Layer=>Layer.Part!.Name==Menu);
    public UiBox?Made(UiKind Kind)=>this.Mades.FirstOrDefault(Box=>Box.Kind==Kind);
    public UiMenuHit HitAt(Vector2 Point,float Reach=0f){
        var Direct=this.DirectHitAt(Point);
        if(Direct.Box is not null||Reach<=0f){ return Direct; }
        // 指の下に押せる物が無い。一番手前のメニューから、広げた四角の中で、縁が近い物を探す。
        var IsFront=true;
        for(var Index=this.Layers.Count-1;Index>=0;Index--){
            var Layer=this.Layers[Index];
            UiBox?Best=null;
            var Least=(Edge:float.PositiveInfinity,Center:float.PositiveInfinity);
            void Try(UiBox Box){
                if(Box.NearnessTo(Point,Reach) is not { }Edge){ return; }
                var Far=(Edge,Center:Vector2.DistanceSquared(UiMath.Transform(Box.Center,Box.Turn),Point));
                if(Far.CompareTo(Least)>0){ return; }
                Least=Far;
                Best=Box;
            }
            void Look(UiBox Owner){
                foreach(var Child in Owner.Children){
                    if(Child.Kind==UiKind.Group){ Look(Child); }
                    if(Child.Part is { IsPressable:true }){ Try(Child); }
                }
            }
            if(IsFront&&this.Made(UiKind.Back) is { }Back){ Try(Back); }
            IsFront=false;
            Look(Layer);
            if(Best is not null){ return new(Best,true,BarAt(Best,Point)); }
            // 面の上なら、その裏のメニューへは届かない。
            if(IsOnSurfaceOf(Layer,Point)){ return Direct; }
        }
        return Direct;
    }
    /// <summary>画面そのものは、部品の間に何も描かないので、部品の上だけを面とみなす。</summary>
    private static bool IsOnSurfaceOf(UiBox Layer,Vector2 Point){
        if(Layer.Kind==UiKind.Menu&&Layer.Holds(Point)){ return true; }
        foreach(var Child in Layer.Children){
            if(Child.Holds(Point)||(Child.Kind==UiKind.Group&&IsOnSurfaceOf(Child,Point))){ return true; }
        }
        return false;
    }
    private UiMenuHit DirectHitAt(Vector2 Point){
        if(this.Made(UiKind.Back) is { }Back&&Back.Holds(Point)){ return new(Back,true,null); }
        for(var Index=this.Layers.Count-1;Index>=0;Index--){
            var Layer=this.Layers[Index];
            UiBox?Best=null;
            var Least=float.PositiveInfinity;
            void Look(UiBox Owner){
                foreach(var Child in Owner.Children){
                    if(Child.Kind==UiKind.Group){ Look(Child); }
                    if(!Child.Holds(Point)){ continue; }
                    var Far=Vector2.DistanceSquared(UiMath.Transform(Child.Center,Child.Turn),Point);
                    if(!Child.Part!.IsPressable||Far>Least){ continue; }
                    Least=Far;
                    Best=Child;
                }
            }
            Look(Layer);
            if(Best is not null){ return new(Best,true,BarAt(Best,Point)); }
            if(IsOnSurfaceOf(Layer,Point)){ return new(null,true,null); }
        }
        return new(null,false,null);
    }
    private static float?BarAt(UiBox Row,Vector2 Point){
        if(Row.Kind!=UiKind.Slider||!Row.IsAlongBar(Point)){ return null; }
        return Row.BarShareAt(Point);
    }
}
