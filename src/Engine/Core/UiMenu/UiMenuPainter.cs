using System.Numerics;
using System.Text.Json;
namespace CSharpGameEngine.Ui;
public enum UiDrawKind:byte { Fill,Text,Image }
/// <summary>描く物 1 つ。先の物ほど奥にある。</summary>
/// <param name="Source">字なら字体、絵なら絵の道。</param>
/// <param name="Color">0〜1 の sRGB。</param>
/// <param name="Cut">絵のうち使う範囲。左、上、幅、高さを画素で書く。全部なら 0。</param>
public readonly record struct UiDraw(UiDrawKind Kind,Vector2 Place,Vector2 Size,Vector4 Color,string Source="",string Text="",float FontSize=0f,Vector4 Cut=default);
/// <summary>並べた結果と今の状態から、描く物を作る。描く方法は環境ごとに違うので、ここでは決めない。</summary>
public static class UiMenuPainter {
    /// <summary>まだ描けない値の名前。ui.shapes、ui.motion、ui.scene で描けるようにする。</summary>
    private static readonly HashSet<string>Later=new(StringComparer.Ordinal) { "tilt","scale","points","outline","spacing","letters","decor","motion","loss" };

    /// <param name="Hovered">乗っている部品の <see cref="UiNode.Key"/>。</param>
    /// <param name="Pressed">押している部品の <see cref="UiNode.Key"/>。</param>
    public static void Paint(UiMenu Menu,UiMenuState At,UiMenuLayout Layout,string Hovered,string Pressed,IUiMeasure Measure,ICollection<UiDraw>Result){
        ArgumentNullException.ThrowIfNull(Menu);
        ArgumentNullException.ThrowIfNull(Layout);
        ArgumentNullException.ThrowIfNull(Measure);
        ArgumentNullException.ThrowIfNull(Result);
        new Brush(Menu,At,Hovered,Pressed,Measure,Result).Paint(Layout);
    }
    /// <summary>見た目に書いてあるが、まだ描けない値の名前。</summary>
    public static IReadOnlyList<string>NotDrawn(UiLook Look){
        ArgumentNullException.ThrowIfNull(Look);
        var Found=new SortedSet<string>(StringComparer.Ordinal);
        foreach(var (Path,Value) in Look.Rules.SelectMany(static Rule=>Rule.Values)){
            if(Array.Find(Path.Split('.'),Later.Contains) is { }Name){
                Found.Add(Name);
                continue;
            }
            foreach(var Item in Value.Json.Items.Prepend(Value.Json)){
                if(Item.Kind==JsonValueKind.Object){ Found.UnionWith(Item.Members.Select(static Member=>Member.Name)); }
            }
        }
        var Written=Look.Written;
        if(Written.Scene.Values.Count+Written.Scene.Decors.Count>0){ Found.Add("scene"); }
        if(Written.Views.Count>0){ Found.Add("views"); }
        if(Written.Backdrop.Values.Count>0){ Found.Add("backdrop"); }
        if(Written.Words.Count>0){ Found.Add("words"); }
        if(Written.Clips.Count>0){ Found.Add("clips"); }
        return [.. Found];
    }

    private struct Brush(UiMenu Menu,UiMenuState At,string Hovered,string Pressed,IUiMeasure Measure,ICollection<UiDraw>Result) {
        /// <summary>入れ物から受け継ぐ、ずれと濃さ。</summary>
        private readonly record struct Above(Vector2 Shift,float Opacity) {
            internal Above With(UiStyle Style)=>new(this.Shift+Style.Shift,this.Opacity*Style.Opacity);
        }

        /// <summary>選んでいる部品の <see cref="UiNode.Key"/>。</summary>
        private string Chosen="";
        internal void Paint(UiMenuLayout Layout){
            var Opened=Menu.Opened(At).Select(static Node=>Node.Key).ToHashSet(StringComparer.Ordinal);
            this.Chosen=Menu.Chosen(At)?.Key??"";
            foreach(var Layer in Layout.Layers){
                var IsDeepest=ReferenceEquals(Layer,Layout.Layers[^1]);
                var States=UiStates.None;
                if(Layer.Kind==UiKind.Menu&&!IsDeepest){ States=UiStates.Open; }
                var Style=Menu.StyleOf(Layer.Part!,States);
                var Own=new Above(Vector2.Zero,1f).With(Style);
                // 1 行ずつ「面、字」と描くと、隣の行の字が面に隠れる。先に面を全部描く。
                this.Surface(Layer,Style,Own);
                this.Faces(Layer,Own,Opened,IsDeepest);
                this.Contents(Layer,Own,Opened,IsDeepest);
                this.Marks(Layer,Own);
            }
            foreach(var Box in Layout.Mades){ this.Made(Box); }
        }

        /// <summary>行の今の状態。</summary>
        private UiStates StatesOf(UiBox Row,HashSet<string>Opened,bool IsDeepest){
            var Node=Row.Node!;
            var Part=Node.Part;
            if(Row.Kind==UiKind.Gauge){
                if(Node.Range is { }Range&&Range.Share<=Menu.StyleOf(Part).Low){ return UiStates.Low; }
                return UiStates.None;
            }
            if(!Part.IsPressable){ return UiStates.None; }
            var Result=UiStates.None;
            if(Row.Kind==UiKind.Toggle&&Node.IsOn==true){ Result|=UiStates.On; }
            if(Part.Kind==UiKind.Menu&&Opened.Contains(Node.Key)){ Result|=UiStates.Open; }
            if(Node.Key==Hovered){ Result|=UiStates.Hover; }
            if(IsDeepest&&Node.Key==this.Chosen){ Result|=UiStates.Selected; }
            if(Node.Key==Pressed){ Result|=UiStates.Pressed; }
            if(!Node.IsEnabled){ Result|=UiStates.Disabled; }
            return Result;
        }

        // ---- 面 ----

        private void Faces(UiBox Owner,Above Outer,HashSet<string>Opened,bool IsDeepest){
            foreach(var Box in Owner.Children){
                var Style=Menu.RowStyleOf(Box.Part!,this.StatesOf(Box,Opened,IsDeepest));
                var Own=Outer.With(Style);
                if(Box.Kind==UiKind.Group){
                    this.Face(Box,Style,Own);
                    this.Faces(Box,Own,Opened,IsDeepest);
                }else{
                    this.Surface(Box,Style,Own);
                }
            }
            this.Separators(Owner,Outer);
        }
        /// <summary>部品の色と枠の絵と縁。</summary>
        private void Surface(UiBox Box,UiStyle Style,Above Own){
            this.Face(Box,Style,Own);
            if(Style.LineWidth<=0f){ return; }
            var Width=Math.Min(Style.LineWidth,Math.Min(Box.Size.X,Box.Size.Y)*0.5f);
            var Side=new Vector2(Width,Box.Size.Y-Width*2f);
            this.Fill(Box.Place,new(Box.Size.X,Width),Style.LineColor,Own);
            this.Fill(Box.Place+new Vector2(0f,Box.Size.Y-Width),new(Box.Size.X,Width),Style.LineColor,Own);
            this.Fill(Box.Place+new Vector2(0f,Width),Side,Style.LineColor,Own);
            this.Fill(Box.Place+new Vector2(Box.Size.X-Width,Width),Side,Style.LineColor,Own);
        }
        private void Face(UiBox Box,UiStyle Style,Above Own){
            if(Style.Fill is { }Color){ this.Fill(Box.Place,Box.Size,Color,Own); }
            this.Frame(Box.Place,Box.Size,Style,Own);
        }
        private void Fill(Vector2 Place,Vector2 Size,Vector4 Color,Above Own)=>this.Add(new(UiDrawKind.Fill,Place+Own.Shift,Size,Faded(Color,Own)));
        private static Vector4 Faded(Vector4 Color,Above Own)=>Color with { W=Color.W*Own.Opacity };
        private void Add(UiDraw Draw){
            if(Draw.Color.W>0f&&Draw.Size.X>0f&&Draw.Size.Y>0f){ Result.Add(Draw); }
        }
        private void Image(Vector2 Place,Vector2 Size,string Source,Above Own,Vector4 Cut=default)=>this.Add(new(UiDrawKind.Image,Place+Own.Shift,Size,Faded(Vector4.One,Own),Source,Cut:Cut));
        /// <summary>枠の絵。四隅は伸ばさず、辺と中だけを伸ばす。</summary>
        private void Frame(Vector2 Place,Vector2 Size,UiStyle Style,Above Own){
            if(Style.Face.Length==0){ return; }
            var Picture=Measure.Image(Style.Face);
            if(Picture.X<=0f||Picture.Y<=0f){ return; }
            var Slice=Math.Min(Style.Slice,Math.Min(Picture.X,Picture.Y)*0.5f);
            if(Slice<=0f){
                this.Image(Place,Size,Style.Face,Own);
                return;
            }
            var Edge=Math.Min(Slice,Math.Min(Size.X,Size.Y)*0.5f);
            ReadOnlySpan<float>FromX=[0f,Slice,Picture.X-Slice,Picture.X],FromY=[0f,Slice,Picture.Y-Slice,Picture.Y];
            ReadOnlySpan<float>ToX=[0f,Edge,Size.X-Edge,Size.X],ToY=[0f,Edge,Size.Y-Edge,Size.Y];
            for(var Row=0;Row<3;Row++){
                for(var Column=0;Column<3;Column++){
                    var Cut=new Vector4(FromX[Column],FromY[Row],FromX[Column+1]-FromX[Column],FromY[Row+1]-FromY[Row]);
                    if(Cut.Z<=0f||Cut.W<=0f){ continue; }
                    this.Image(Place+new Vector2(ToX[Column],ToY[Row]),new(ToX[Column+1]-ToX[Column],ToY[Row+1]-ToY[Row]),Style.Face,Own,Cut);
                }
            }
        }
        /// <summary>まとまりの区切り線。隣がある側の、境の中央に引く。</summary>
        private void Separators(UiBox Owner,Above Outer){
            var Rows=Owner.Children.Where(static Box=>Box.Kind!=UiKind.Group||Box.Children.Count>0).ToArray();
            for(var Index=0;Index<Rows.Length;Index++){
                if(Rows[Index].Kind!=UiKind.Group){ continue; }
                var Style=Menu.StyleOf(Rows[Index].Part!);
                if(Style.LineWidth<=0f){ continue; }
                if(Index>0){ this.Separator(Owner,Rows[Index-1],Rows[Index],Rows[Index],Style,Outer); }
                // 次も線のあるまとまりなら、次の物が引く。
                if(Index+1<Rows.Length&&!(Rows[Index+1].Kind==UiKind.Group&&Menu.StyleOf(Rows[Index+1].Part!).LineWidth>0f)){ this.Separator(Owner,Rows[Index],Rows[Index+1],Rows[Index],Style,Outer); }
            }
        }
        private void Separator(UiBox Owner,UiBox Before,UiBox After,UiBox Group,UiStyle Style,Above Outer){
            var Width=Style.LineWidth;
            if(Owner.IsRow){
                var X=(Before.Place.X+Before.Size.X+After.Place.X-Width)*0.5f;
                this.Fill(new(MathF.Floor(X+0.5f),Group.Place.Y),new(Width,Group.Size.Y),Style.LineColor,Outer.With(Style));
                return;
            }
            var Y=(Before.Place.Y+Before.Size.Y+After.Place.Y-Width)*0.5f;
            this.Fill(new(Group.Place.X,MathF.Floor(Y+0.5f)),new(Group.Size.X,Width),Style.LineColor,Outer.With(Style));
        }

        // ---- 中身 ----

        private void Contents(UiBox Owner,Above Outer,HashSet<string>Opened,bool IsDeepest){
            foreach(var Box in Owner.Children){
                var States=this.StatesOf(Box,Opened,IsDeepest);
                var Style=Menu.RowStyleOf(Box.Part!,States);
                var Own=Outer.With(Style);
                switch(Box.Kind){
                    case UiKind.Group:this.Contents(Box,Own,Opened,IsDeepest);break;
                    case UiKind.Text:this.Text(Box,Menu.StyleOf(Box.Part!),Style,Own);break;
                    case UiKind.Image:{
                        var Source=Box.Node!.Image;
                        if(Source.Length>0){ this.Image(Box.Place+Style.Padding,Box.Size-Style.Padding*2f,Source,Own); }
                        break;
                    }
                    default:this.Inner(Box,Style,Own);break;
                }
            }
        }
        /// <summary>項目の中の部品。状態で <c>parts</c> が変わっても場所は動かさず、出すかどうかだけを変える。</summary>
        private void Inner(UiBox Row,UiStyle Style,Above Outer){
            var Usual=Menu.RowStyleOf(Row.Part!);
            foreach(var Box in Row.Children){
                if(!Style.Shows(Box.Inner)){ continue; }
                var Part=Style[Box.Inner];
                var Own=Outer.With(Part);
                if(Box.Inner==UiLookTable.Bar){
                    this.Bar(Box,Part,Own);
                    continue;
                }
                this.Surface(Box,Part,Own);
                switch(Box.Inner){
                    case UiLookTable.Icon:this.Image(Box.Place+Part.Padding,Box.Size-Part.Padding*2f,Menu.Look.Icon(Row.Part!.Values["icon"].Text),Own);break;
                    case UiLookTable.Arrow:this.Mark(Box,Part,Style.TextColor,Own,UiLookTable.Arrow,ArrowOf(Menu.StyleOf(OwnerOf(Row.Part!)).Submenu));break;
                    case UiLookTable.Value when Row.Kind==UiKind.Toggle&&Box.Text.Length==0:this.Check(Box,Part,Row.Node!.IsOn==true,Own);break;
                    default:this.Text(Box,Usual[Box.Inner],Part,Own);break;
                }
            }
        }
        private static UiPart OwnerOf(UiPart Part)=>Part.Ancestors.First(static Owner=>Owner.Kind is UiKind.Menu or UiKind.Screen);
        private static UiArrow ArrowOf(string Submenu){
            if(Submenu=="below"){ return UiArrow.Down; }
            return UiArrow.Right;
        }
        /// <summary>今の量の所まで塗る帯。</summary>
        private void Bar(UiBox Box,UiStyle Style,Above Own){
            if(Box.Node!.Range is not { }Range){ return; }
            var Size=new Vector2(Box.Size.X*Range.Share,Box.Size.Y);
            if(Style.Fill is { }Color){ this.Fill(Box.Place,Size,Color,Own); }
            if(Size.X>0f){ this.Frame(Box.Place,Size,Style,Own); }
        }
        /// <param name="Usual">場所を決めた、状態の無い見た目。</param>
        private void Text(UiBox Box,UiStyle Usual,UiStyle Style,Above Own){
            var Text=Box.Text;
            if(Box.Node is { }Node&&Box.Inner.Length==0){ Text=UiReveal.Cut(Text,Menu.LettersOf(Node.Part,At)); }
            if(Text.Length==0){ return; }
            var Place=Box.Place+Style.Padding;
            var Size=Box.Size-Style.Padding*2f;
            // 状態で字の大きさが変わっても、押せる場所は動かさない。縦の中央だけをそろえる。
            if(Style.Size!=Usual.Size||Style.Font!=Usual.Font){
                var Changed=Measure.Text(Style.Font,Box.Text,Style.Size);
                Place.Y+=(Size.Y-Changed.Y)*0.5f;
                Size=Changed;
            }
            this.Add(new(UiDrawKind.Text,Place+Own.Shift,Size,Faded(Style.TextColor,Own),Style.Font,Text,Style.Size));
        }
        /// <summary>入り切りの印。</summary>
        private void Check(UiBox Box,UiStyle Style,bool IsOn,Above Own){
            var Side=Math.Min(Box.Size.X,Box.Size.Y)*0.7f;
            var Place=Box.Place+(Box.Size-new Vector2(Side))*0.5f;
            var Width=Math.Max(1f,Side*0.1f);
            var Color=Style.TextColor;
            this.Fill(Place,new(Side,Width),Color,Own);
            this.Fill(Place+new Vector2(0f,Side-Width),new(Side,Width),Color,Own);
            this.Fill(Place+new Vector2(0f,Width),new(Width,Side-Width*2f),Color,Own);
            this.Fill(Place+new Vector2(Side-Width,Width),new(Width,Side-Width*2f),Color,Own);
            if(IsOn){ this.Fill(Place+new Vector2(Width*2.5f),new(Side-Width*5f),Color,Own); }
        }
        /// <summary>エンジンが絵を持つ印。見た目の <c>icons</c> に同じ名前があれば、その絵を使う。</summary>
        private void Mark(UiBox Box,UiStyle Style,Vector4 Color,Above Own,string Name,UiArrow Arrow){
            var Place=Box.Place+Style.Padding;
            var Size=Box.Size-Style.Padding*2f;
            var Picture=Menu.Look.Icon(Name);
            if(Picture.Length>0){ this.Image(Place,Size,Picture,Own); }
            else { this.Triangle(Place+Size*0.5f,Math.Min(Size.X,Size.Y)*0.5f,Arrow,Color,Own); }
        }
        /// <summary>細い四角を重ねた三角。環境ごとの描き方を増やさずに出せる。</summary>
        private void Triangle(Vector2 Center,float Length,UiArrow Arrow,Vector4 Color,Above Own){
            const int Steps=8;
            var Thick=Length*0.5f/Steps;
            for(var Index=0;Index<Steps;Index++){
                // 尖った側から数える。
                var Along=Length*0.25f-Thick*(Index+1);
                var Wide=Length*(Index+0.5f)/Steps;
                var (From,Size)=Arrow switch {
                    UiArrow.Right=>(new Vector2(Along,-Wide*0.5f),new Vector2(Thick,Wide)),
                    UiArrow.Left=>(new Vector2(-Along-Thick,-Wide*0.5f),new Vector2(Thick,Wide)),
                    UiArrow.Down=>(new Vector2(-Wide*0.5f,Along),new Vector2(Wide,Thick)),
                    _=>(new Vector2(-Wide*0.5f,-Along-Thick),new Vector2(Wide,Thick)),
                };
                this.Fill(Center+From,Size,Color,Own);
            }
        }
        /// <summary>送ると見える行がある側の端に出す印。</summary>
        private void Marks(UiBox Layer,Above Own){
            const float Length=16f;
            if(!Layer.HasBefore&&!Layer.HasAfter){ return; }
            var Color=Vector4.One;
            if(Layer.Children.FirstOrDefault(static Box=>Box.Kind!=UiKind.Group) is { }Row){ Color=Menu.RowStyleOf(Row.Part!).TextColor; }
            var Center=Layer.Place+Layer.Size*0.5f;
            var Far=Layer.Size*0.5f-new Vector2(Length*0.5f);
            if(Layer.IsRow){
                if(Layer.HasBefore){ this.Triangle(Center-new Vector2(Far.X,0f),Length,UiArrow.Left,Color,Own); }
                if(Layer.HasAfter){ this.Triangle(Center+new Vector2(Far.X,0f),Length,UiArrow.Right,Color,Own); }
                return;
            }
            if(Layer.HasBefore){ this.Triangle(Center-new Vector2(0f,Far.Y),Length,UiArrow.Up,Color,Own); }
            if(Layer.HasAfter){ this.Triangle(Center+new Vector2(0f,Far.Y),Length,UiArrow.Down,Color,Own); }
        }
        private void Made(UiBox Box){
            var States=UiStates.None;
            if(Box.Kind==UiKind.Back){
                if(Hovered==UiMenuControl.BackName){ States|=UiStates.Hover; }
                if(Pressed==UiMenuControl.BackName){ States|=UiStates.Pressed; }
            }
            if(Menu.MadeStyleOf(Box.Kind,States) is not { }Style||Menu.MadeStyleOf(Box.Kind) is not { }Usual){ return; }
            var Own=new Above(Vector2.Zero,1f).With(Style);
            this.Surface(Box,Style,Own);
            switch(Box.Kind){
                case UiKind.Back:this.Mark(Box,Style,Style.TextColor,Own,"back",UiArrow.Left);break;
                // 選んでいる項目に付く印は、色か枠の絵を書いてあれば、それを印とする。
                case UiKind.Cursor when Style.Fill is null&&Style.Face.Length==0:this.Mark(Box,Style,Style.TextColor,Own,"cursor",UiArrow.Right);break;
                case UiKind.Cursor:break;
                default:this.Text(Box,Usual,Style,Own);break;
            }
        }
    }
}
