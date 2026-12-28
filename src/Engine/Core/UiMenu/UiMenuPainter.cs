using System.Globalization;
using System.Numerics;
using System.Text.Json;
namespace CSharpGameEngine.Ui;
/// <summary>並べた結果と今の状態から、描く物を作る。描く方法は環境ごとに違うので、ここでは決めない。</summary>
public static class UiMenuPainter {
    /// <param name="Hovered">乗っている部品の <see cref="UiNode.Key"/>。</param>
    /// <param name="Pressed">押している部品の <see cref="UiNode.Key"/>。</param>
    /// <param name="Clock">画面の時間。乱数の引き直しと、動きに使う。</param>
    /// <param name="Motion">動きの控え。呼ぶたびに進む。無ければ、動きが全部終わった姿を描く。</param>
    public static void Paint(UiMenu Menu,UiMenuState At,UiMenuLayout Layout,string Hovered,string Pressed,IUiMeasure Measure,ICollection<UiDraw>Result,UiClock Clock=default,UiMotion?Motion=null){
        ArgumentNullException.ThrowIfNull(Menu);
        ArgumentNullException.ThrowIfNull(Layout);
        ArgumentNullException.ThrowIfNull(Measure);
        ArgumentNullException.ThrowIfNull(Result);
        new Brush(Menu,At,Hovered,Pressed,Measure,Result,Clock,Motion).Paint(Layout);
    }
    /// <summary>後ろの画面の、今の染め方。画面の開閉に合わせて、だんだん掛かる。染めなければ <see langword="null"/>。</summary>
    /// <param name="Motion"><see cref="Paint"/> に渡した物。無ければ、開き切った時の染め方を返す。</param>
    public static UiBackdrop?BackdropOf(UiMenu Menu,UiMotion?Motion=null){
        ArgumentNullException.ThrowIfNull(Menu);
        if(!Menu.IsVisible||Menu.Scene.Backdrop is not { }Whole){ return null; }
        var Now=Whole with { Opacity=Whole.Opacity*(Motion?.Screen.Share??1f) };
        if(Now.Opacity<=0f){ return null; }
        return Now;
    }

    private sealed class Brush(UiMenu Menu,UiMenuState At,string Hovered,string Pressed,IUiMeasure Measure,ICollection<UiDraw>Result,UiClock Clock,UiMotion?Motion) {
        private static readonly Vector4 Black=new(0f,0f,0f,1f);
        /// <summary>入れ物から受け継ぐ、変形と濃さ。</summary>
        private readonly record struct Paper(Matrix3x2 Turn,float Opacity,string Part) {
            internal static readonly Paper Blank=new(Matrix3x2.Identity,1f,"");
            /// <summary>切り抜く形。画面の座標。</summary>
            internal Vector2[][]?Clips { get;init; }
        }
        /// <summary>飾りの形と絵の置き場。<paramref name="Reference"/> があれば、画面のその場所に合わせる。無ければ、部品に付く。</summary>
        /// <param name="Size">部品の大きさ。画面全体の飾りなら、画面の大きさ。</param>
        private readonly record struct Field(Vector2 Place,Vector2 Size,Vector2?Reference=null) {
            /// <summary>書いてある角を、画面の場所に直す。部品では幅と高さを 1 とし、画面全体の飾りでは長さのまま使う。</summary>
            internal Vector2[]Spread(Vector2[]Points){
                var (From,Unit)=(this.Place,this.Size);
                if(this.Reference is { }Share){ (From,Unit)=(this.Size*Share,Vector2.One); }
                return Array.ConvertAll(Points,Point=>From+Point*Unit);
            }
            internal Vector2 PictureAt(Vector2 Picture){
                if(this.Reference is { }Share){ return (this.Size-Picture)*Share; }
                return this.Place;
            }
            /// <summary>多角形の、傾きと大きさの中心。部品に付く物は部品の中央、画面全体の飾りは、形を囲む四角の中央。</summary>
            internal Vector2 CenterOf(Vector2[]?Points){
                if(this.Reference is null||Points is null){ return this.Place+this.Size*0.5f; }
                var Spread=this.Spread(Points);
                return (Spread.Aggregate(Vector2.Min)+Spread.Aggregate(Vector2.Max))*0.5f;
            }
        }
        /// <summary>描く行 1 つ。</summary>
        private sealed record Row(UiBox Box,UiPose Pose,Paper Own,UiActor?Actor=null);

        /// <summary>選んでいる部品の <see cref="UiNode.Key"/>。</summary>
        private string Chosen="";
        private string[]Opened=[];
        /// <summary>描いている入れ物。エンジンが作る部品を描く間は <see langword="null"/>。</summary>
        private UiStage?Stage;
        /// <summary>絵を出さず、きっかけだけを調べている。</summary>
        private bool IsHidden;
        internal void Paint(UiMenuLayout Layout){
            var Mades=Layout.Mades;
            IReadOnlyList<UiStage>Stages;
            if(Motion is { IsClosing:false } or null){
                this.Opened=[.. Menu.Opened(At).Select(static Node=>Node.Key)];
                this.Chosen=Menu.Chosen(At)?.Key??"";
            }
            if(Motion is null){
                Stages=[.. Layout.Layers.Select(static (Box,Depth)=>new UiStage(Box,Depth))];
            }else{
                Motion.Begin(Menu,Layout,this.Opened,Clock);
                (Stages,Mades)=(Motion.Stages,Motion.Mades);
            }
            this.Prepare(Layout);
            this.Scene(false);
            var Deepest=Layout.Layers.LastOrDefault();
            foreach(var Next in Stages){
                this.Stage=Next;
                this.IsHidden=Motion is { IsGone:true }||Next.IsHidden||Next.Own is { IsGone:true };
                var Layer=Next.Box;
                var IsDeepest=ReferenceEquals(Layer,Deepest);
                var States=UiStates.None;
                if(Layer.Kind==UiKind.Menu&&!IsDeepest){ States=UiStates.Open; }
                var Surface=this.Enter(Layer,Menu.LayersOf(Layer.Part!),Layer.Part,Layer.Kind,States,Paper.Blank);
                var Rows=new List<Row>();
                this.Gather(Layer,Surface.Own,IsDeepest,Rows);
                // 1 行ずつ「面、字」と描くと、隣の行の字が面に隠れる。先に面を全部描く。
                this.Surface(Surface);
                this.Decors(Surface,false);
                foreach(var Item in Rows){
                    if(Item.Box.Kind==UiKind.Group){ this.Face(Item); }
                    else { this.Surface(Item); }
                }
                this.Separators(Layer,Rows);
                foreach(var Item in Rows){ this.Decors(Item,false); }
                foreach(var Item in Rows){ this.Content(Item); }
                foreach(var Item in Rows){ this.Decors(Item,true); }
                this.Decors(Surface,true);
                this.Marks(Layer,Surface.Own,Rows);
            }
            this.Stage=null;
            this.IsHidden=Motion is { IsGone:true };
            foreach(var Box in Mades){ this.Made(Box); }
            this.Scene(true);
            Motion?.End(this.Opened);
        }

        // ---- 画面全体の飾り ----

        private Vector2 Screen;
        private string View="";
        private UiActor?SceneActor;
        /// <summary>場面の姿を決めるメニューを選ぶ。閉じる間は替えない。</summary>
        private void Prepare(UiMenuLayout Layout){
            this.Screen=Layout.Screen;
            if(Menu.Scene.Decors.Count==0||!Menu.IsVisible){ return; }
            if(Motion is not { IsClosing:true }){ this.View=Menu.Opened(At)[^1].Part.Name; }
            if(Motion is null){ return; }
            if(!Motion.IsClosing){ Motion.Deepest=this.View; }
            this.View=Motion.Deepest;
            this.SceneActor=Motion.Enter(UiKind.Screen,"scene.",UiStates.None,null,0,[],null);
        }
        private void Scene(bool IsFront){
            this.IsHidden=Motion is { IsGone:true };
            if(!Menu.IsVisible){ return; }
            var Dice=Menu.SceneDiceOf(Clock);
            foreach(var (Name,Layers) in Menu.Scene.Decors){
                if(Layers.IsFront!=IsFront){ continue; }
                this.Scene(Name,Layers,Dice,new(Vector2.Zero,this.Screen,UiFlowLayout.ShareOf(Layers.Base?.Place??"top-left")),Paper.Blank);
            }
        }
        private void Scene(string Name,UiLayers Layers,UiDice Dice,Field Field,Paper Outer){
            var Written=Menu.Scene.ViewOf(this.View,Name,Layers);
            var Pose=new UiPose(Written??Layers,UiStates.None,Dice,0,null,true);
            var Look=UiDecorLook.Of(in Pose);
            if(this.SceneActor is { }Actor){
                var View="";
                if(Written is not null){ View=this.View; }
                Look=Actor.SceneOf(Layers).Follow(Motion!,View,in Look,(Written??Layers).Base?.Motion??UiMotionTime.None);
                if(Layers.Closed is { }Closed){
                    var Away=Actor.ClosedAt(Layers.Coming);
                    if(Away>=1f){ return; }
                    Look=Look.Toward(Closed,Dice,Away);
                }
            }
            var Own=this.Draw(in Look,Dice,Field,Outer with { Part=Name },Layers,this.SceneActor);
            foreach(var (Child,Inside) in Layers.Children){ this.Scene(Child,Inside,Dice,Field,Own); }
        }
        /// <summary>飾り 1 つの、形と絵を描く。</summary>
        /// <returns>中の飾りが受け継ぐ、変形と濃さと切り抜き。</returns>
        private Paper Draw(in UiDecorLook Look,UiDice Dice,Field Field,in Paper Outer,UiLayers Layers,UiActor?Actor){
            var Center=Field.CenterOf(Look.Points??Look.Clip);
            var (Place,Size,Cut)=(Vector2.Zero,Vector2.Zero,Vector4.Zero);
            if(Look.Source.Length>0){
                Size=Measure.Image(Look.Source);
                if(Look.Frames is { }Frames){
                    Cut=Frames.CutOf(Actor?.FrameOf(Layers,Frames,Look.Source)??Frames.Resting,Size);
                    Size=new(Cut.Z,Cut.W);
                }
                Place=Field.PictureAt(Size);
                Center=Place+Size*0.5f;
            }
            var Own=Outer with { Turn=UiBox.TurnOf(Center,Look.Tilt,Look.Scale,Look.Shift,Outer.Turn),Opacity=Outer.Opacity*Look.Opacity };
            if(Look.Clip is { }Hole){
                var Turn=Own.Turn;
                Own=Own with { Clips=[.. Outer.Clips??[],Array.ConvertAll(Field.Spread(Hole),Point=>UiMath.Transform(Point,in Turn))] };
            }
            var Color=Vector4.One;
            if(Look.Points is { }Points){
                if(Look.Jitter is { }Jitter){ Points=Shaken(Points,Jitter,Dice); }
                this.Shape(Field.Spread(Points),Look.Fill,in Own,UiRank.Decor);
            }else{
                // 形が無ければ、色は絵に掛ける。
                Color=Look.Fill;
            }
            this.Image(Place,Size,Look.Source,in Own,Cut,UiRank.Decor,Color);
            return Own;
        }
        /// <summary>部品の今の姿を決め、入れ物の変形と濃さに重ねる。</summary>
        private Row Enter(UiBox Box,UiLayers Layers,UiPart?Part,UiKind Kind,UiStates States,in Paper Outer){
            UiActor?Actor=null;
            if(Motion is not null){
                var Key=Box.Node?.Key??UiNames.Of(Kind);
                if(Box.Kind==UiKind.Back){ Key=UiMenuControl.BackName; }
                if(Motion.IsClosing||this.Stage is { IsLeaving:true }){ States=Motion.LastOf(Kind,Key)|UiStates.Closed; }
                Actor=Motion.Enter(Kind,Key,States,this.Stage,Box.Order,Menu.ClipsOf(Part,Kind),Box.Node);
            }
            var Pose=new UiPose(Layers,States,Menu.DiceOf(Part,Kind,Box.Node?.Row,Clock),Box.Row,Actor);
            return new(Box,Pose,Over(Box,in Pose,in Outer,Part?.Name??UiNames.Of(Kind)),Actor);
        }
        private static Paper Over(UiBox Box,in UiPose Pose,in Paper Outer,string Part){
            // 並べる時に足した分は、もう場所に入っている。状態で変わった分だけを、ここで足す。
            var Laid=Box.Style.Offset(Box.Row);
            var Shift=Pose.Shift+new Vector2(Pose.Number(static Layer=>Layer.X,Laid.X),Pose.Number(static Layer=>Layer.Y,Laid.Y))-Laid;
            var Turn=UiBox.TurnOf(Box.Center,Pose.Tilt,Pose.Scale,Shift,Outer.Turn);
            return new(Turn,Outer.Opacity*Pose.Opacity,Part);
        }
        private void Gather(UiBox Owner,in Paper Outer,bool IsDeepest,List<Row>Rows){
            foreach(var Box in Owner.Children){
                var Part=Box.Part!;
                var Item=this.Enter(Box,Menu.RowLayersOf(Part),Part,UiMenu.RowKindOf(Part),this.StatesOf(Box,IsDeepest),in Outer);
                if(!Item.Pose.IsShown){ continue; }
                Rows.Add(Item);
                if(Box.Kind==UiKind.Group){ this.Gather(Box,Item.Own,IsDeepest,Rows); }
            }
        }

        /// <summary>行の今の状態。</summary>
        private UiStates StatesOf(UiBox Row,bool IsDeepest){
            var Node=Row.Node!;
            var Part=Node.Part;
            if(Row.Kind==UiKind.Gauge){
                if(Node.Range is { }Range&&Range.Share<=Row.Style.Low){ return UiStates.Low; }
                return UiStates.None;
            }
            if(!Part.IsPressable){ return UiStates.None; }
            var States=UiStates.None;
            if(Row.Kind==UiKind.Toggle&&Node.IsOn==true){ States|=UiStates.On; }
            if(Part.Kind==UiKind.Menu&&Array.IndexOf(this.Opened,Node.Key)>=0){ States|=UiStates.Open; }
            if(Node.Key==Hovered){ States|=UiStates.Hover; }
            if(IsDeepest&&Node.Key==this.Chosen){ States|=UiStates.Selected; }
            if(Node.Key==Pressed){ States|=UiStates.Pressed; }
            if(!Node.IsEnabled){ States|=UiStates.Disabled; }
            return States;
        }

        // ---- 足す ----

        private void Add(UiDraw Draw,in Paper Own){
            if(this.IsHidden){ return; }
            Draw=Draw with { Color=Draw.Color with { W=Draw.Color.W*Own.Opacity },LineColor=Draw.LineColor with { W=Draw.LineColor.W*Own.Opacity },Part=Own.Part };
            if((Draw.Color.W<=0f&&Draw.LineColor.W<=0f)||Draw.Size.X<=0f||Draw.Size.Y<=0f){ return; }
            if(!Own.Turn.IsIdentity){ Draw=Draw with { Turn=Own.Turn }; }
            if(Own.Clips is { }Clips){ Draw=Draw with { Clips=Clips }; }
            Result.Add(Draw);
        }
        private void Fill(Vector2 Place,Vector2 Size,Vector4 Color,in Paper Own,UiRank Rank=UiRank.Surface)=>this.Add(new(UiDrawKind.Fill,Place,Size,Color){ Rank=Rank },in Own);
        /// <param name="Points">画面の座標。</param>
        /// <param name="Width">あれば、面ではなく縁だけを描く。</param>
        private void Shape(Vector2[]Points,Vector4 Color,in Paper Own,UiRank Rank,float Width=0f){
            var Least=Points.Aggregate(Vector2.Min);
            this.Add(new(UiDrawKind.Fill,Least,Vector2.Max(Points.Aggregate(Vector2.Max)-Least,new(float.Epsilon)),Color){ Points=Points,LineWidth=Width,Rank=Rank },in Own);
        }
        private void Image(Vector2 Place,Vector2 Size,string Source,in Paper Own,Vector4 Cut=default,UiRank Rank=UiRank.Letter,Vector4?Color=null){
            if(Source.Length>0){ this.Add(new(UiDrawKind.Image,Place,Size,Color??Vector4.One,Source,Cut:Cut){ Rank=Rank },in Own); }
        }
        /// <summary>部品の幅と高さを 1 とした角を、画面の場所に直す。</summary>
        private static Vector2[]Spread(UiBox Box,Vector2[]Points)=>Array.ConvertAll(Points,Point=>Box.Place+Point*Box.Size);

        // ---- 面 ----

        /// <summary>部品の色と枠の絵と縁。</summary>
        private void Surface(Row Item){
            this.Face(Item);
            var (Box,Pose,Own,_)=Item;
            var Width=Pose.Number(static Layer=>Layer.LineWidth,0f);
            if(Width<=0f){ return; }
            var Color=Pose.ColorFrom(static Layer=>Layer.LineColor,Vector4.One);
            if(Pose.Points is { }Points){
                this.Shape(Spread(Box,Points),Color,in Own,UiRank.Surface,Width);
                return;
            }
            this.Outline(Box.Place,Box.Size,Width,Color,in Own,UiRank.Surface);
        }
        private void Outline(Vector2 Place,Vector2 Size,float Width,Vector4 Color,in Paper Own,UiRank Rank){
            Width=Math.Min(Width,Math.Min(Size.X,Size.Y)*0.5f);
            var Side=new Vector2(Width,Size.Y-Width*2f);
            this.Fill(Place,new(Size.X,Width),Color,in Own,Rank);
            this.Fill(Place+new Vector2(0f,Size.Y-Width),new(Size.X,Width),Color,in Own,Rank);
            this.Fill(Place+new Vector2(0f,Width),Side,Color,in Own,Rank);
            this.Fill(Place+new Vector2(Size.X-Width,Width),Side,Color,in Own,Rank);
        }
        private void Face(Row Item){
            var (Box,Pose,Own,_)=Item;
            if(Pose.Fill is { }Color){
                if(Pose.Points is { }Points){ this.Shape(Spread(Box,Points),Color,in Own,UiRank.Surface); }
                else { this.Fill(Box.Place,Box.Size,Color,in Own); }
            }
            this.Frame(Box.Place,Box.Size,in Pose,in Own);
        }
        /// <summary>枠の絵。四隅は伸ばさず、辺と中だけを伸ばす。</summary>
        private void Frame(Vector2 Place,Vector2 Size,in UiPose Pose,in Paper Own){
            var Source=Pose.Word(static Layer=>Layer.Face,"");
            if(Source.Length==0){ return; }
            var Picture=Measure.Image(Source);
            if(Picture.X<=0f||Picture.Y<=0f){ return; }
            var Slice=Math.Min(Pose.Number(static Layer=>Layer.Slice,0f),Math.Min(Picture.X,Picture.Y)*0.5f);
            if(Slice<=0f){
                this.Image(Place,Size,Source,in Own,Rank:UiRank.Surface);
                return;
            }
            var Edge=Math.Min(Slice,Math.Min(Size.X,Size.Y)*0.5f);
            ReadOnlySpan<float>FromX=[0f,Slice,Picture.X-Slice,Picture.X],FromY=[0f,Slice,Picture.Y-Slice,Picture.Y];
            ReadOnlySpan<float>ToX=[0f,Edge,Size.X-Edge,Size.X],ToY=[0f,Edge,Size.Y-Edge,Size.Y];
            for(var Line=0;Line<3;Line++){
                for(var Column=0;Column<3;Column++){
                    var Cut=new Vector4(FromX[Column],FromY[Line],FromX[Column+1]-FromX[Column],FromY[Line+1]-FromY[Line]);
                    if(Cut.Z<=0f||Cut.W<=0f){ continue; }
                    this.Image(Place+new Vector2(ToX[Column],ToY[Line]),new(ToX[Column+1]-ToX[Column],ToY[Line+1]-ToY[Line]),Source,in Own,Cut,UiRank.Surface);
                }
            }
        }
        /// <summary>まとまりの区切り線。隣がある側の、境の中央に引く。</summary>
        private void Separators(UiBox Owner,List<Row>Rows){
            var Boxes=Owner.Children.Where(static Box=>Box.Kind!=UiKind.Group||Box.Children.Count>0).ToArray();
            for(var Index=0;Index<Boxes.Length;Index++){
                if(Boxes[Index].Kind!=UiKind.Group||Rows.Find(Item=>ReferenceEquals(Item.Box,Boxes[Index])) is not { }Group){ continue; }
                this.Separators(Boxes[Index],Rows);
                if(WidthOf(Boxes[Index])<=0f){ continue; }
                if(Index>0){ this.Separator(Owner,Boxes[Index-1],Boxes[Index],Group); }
                // 次も線のあるまとまりなら、次の物が引く。
                if(Index+1<Boxes.Length&&WidthOf(Boxes[Index+1])<=0f){ this.Separator(Owner,Boxes[Index],Boxes[Index+1],Group); }
            }
            float WidthOf(UiBox Box){
                if(Box.Kind!=UiKind.Group||Rows.Find(Item=>ReferenceEquals(Item.Box,Box)) is not { }Item){ return 0f; }
                return Item.Pose.Number(static Layer=>Layer.LineWidth,0f);
            }
        }
        private void Separator(UiBox Owner,UiBox Before,UiBox After,Row Item){
            var (Group,Pose,Own,_)=Item;
            var Width=Pose.Number(static Layer=>Layer.LineWidth,0f);
            var Color=Pose.ColorFrom(static Layer=>Layer.LineColor,Vector4.One);
            if(Owner.IsRow){
                var X=(Before.Place.X+Before.Size.X+After.Place.X-Width)*0.5f;
                this.Fill(new(MathF.Floor(X+0.5f),Group.Place.Y),new(Width,Group.Size.Y),Color,in Own);
                return;
            }
            var Y=(Before.Place.Y+Before.Size.Y+After.Place.Y-Width)*0.5f;
            this.Fill(new(Group.Place.X,MathF.Floor(Y+0.5f)),new(Group.Size.X,Width),Color,in Own);
        }

        // ---- 飾り ----

        private void Decors(Row Item,bool IsFront){
            foreach(var (_,Layers) in Item.Pose.Layers.Decors){
                if(Layers.IsFront==IsFront){ this.Decor(new(Item.Box.Place,Item.Box.Size),Item.Pose.Decor(Layers),Item.Own,1f,Item.Actor); }
            }
        }
        /// <param name="Around">入れた飾りが、どれだけ出ているか。</param>
        private void Decor(Field Field,UiPose Pose,Paper Outer,float Around,UiActor?Actor){
            if(Pose.Presence<=0f){ return; }
            // 出ていない時の姿があれば、そこから動かす。無ければ、濃さで出す。入れた飾りが薄い分は、もう掛かっている。
            if(Pose.Layers.Closed is null){ Outer=Outer with { Opacity=Outer.Opacity*Math.Min(1f,Pose.Presence/Around) }; }
            var Look=UiDecorLook.Of(in Pose);
            var Own=this.Draw(in Look,Pose.Dice,Field,Outer,Pose.Layers,Actor);
            foreach(var (_,Inside) in Pose.Layers.Children){ this.Decor(Field,Pose.Decor(Inside),Own,Pose.Presence,Actor); }
        }
        /// <summary>角を 1 つずつ、縦と横に別々に揺らす。</summary>
        private static Vector2[]Shaken(Vector2[]Points,UiNumber Jitter,UiDice Dice){
            var Shaken=new Vector2[Points.Length];
            for(var Index=0;Index<Points.Length;Index++){
                Shaken[Index]=Points[Index]+new Vector2(Jitter.At(Dice.At(Index*2)),Jitter.At(Dice.At(Index*2+1)));
            }
            return Shaken;
        }

        // ---- 中身 ----

        private void Content(Row Item){
            var (Box,Pose,Own,Actor)=Item;
            switch(Box.Kind){
                case UiKind.Group:break;
                case UiKind.Text:this.Text(Box,in Pose,in Own,Actor);break;
                case UiKind.Image:this.Image(Box.Place+Box.Style.Padding.Start,Box.Size-Box.Style.Padding.Both,Box.Node!.Image,in Own);break;
                default:this.Inner(Item);break;
            }
        }
        /// <summary>項目の中の部品。状態で <c>parts</c> が変わっても場所は動かさず、出すかどうかだけを変える。</summary>
        private void Inner(Row Item){
            var Color=Item.Pose.TextColor;
            foreach(var Box in Item.Box.Children){
                if(!Item.Pose.Shows(Box.Inner)){ continue; }
                var Pose=Item.Pose[Box.Inner];
                if(Box.Inner==UiLookTable.Bar){
                    this.Bar(Box,Item);
                    continue;
                }
                var Own=Over(Box,in Pose,Item.Own,Item.Own.Part);
                this.Surface(new(Box,Pose,Own));
                var Place=Box.Place+Box.Style.Padding.Start;
                var Size=Box.Size-Box.Style.Padding.Both;
                switch(Box.Inner){
                    case UiLookTable.Icon:this.Image(Place,Size,Menu.Look.Icon(Box.Part!.Values["icon"].Text),in Own);break;
                    case UiLookTable.Arrow:this.Mark(Place,Size,Color,in Own,UiLookTable.Arrow,ArrowOf(Menu.StyleOf(OwnerOf(Box.Part!)).Submenu));break;
                    case UiLookTable.Value when Box.Kind==UiKind.Toggle&&Box.Text.Length==0:this.Check(Box,Pose.TextColor,Box.Node!.IsOn==true,in Own);break;
                    default:this.Text(Box,in Pose,in Own,Item.Actor);break;
                }
            }
        }
        private static UiPart OwnerOf(UiPart Part)=>Part.Ancestors.First(static Owner=>Owner.Kind is UiKind.Menu or UiKind.Screen);
        private static UiArrow ArrowOf(string Submenu){
            if(Submenu=="below"){ return UiArrow.Down; }
            return UiArrow.Right;
        }
        /// <summary>今の量の所まで塗る帯と、減ったばかりの分。</summary>
        private void Bar(UiBox Box,Row Item){
            if(Box.Node!.Range is not { }Range){ return; }
            var Pose=Item.Pose[UiLookTable.Bar];
            var Own=Item.Own;
            var (Now,Before)=(Range.Share,Range.Share);
            var HasLoss=Item.Pose.Layers.Has(UiLookTable.Loss);
            if(Motion is not null&&Item.Actor is { }Actor){
                var Slide=Actor.SlideOf(Pose.Layers);
                Slide.Follow(Motion,new(Now,0f),Now.ToString("R",CultureInfo.InvariantCulture),Pose.Layers.Base?.Motion??UiMotionTime.None);
                if(HasLoss){
                    var Loss=Item.Pose.Layers[UiLookTable.Loss];
                    var Late=Actor.SlideOf(Loss);
                    Late.Follow(Motion,new(Now,0f),Now.ToString("R",CultureInfo.InvariantCulture),Loss.Base?.Motion??UiMotionTime.None);
                    // 増えた時は、減った分が無い。次に減った時は、今見えている長さから縮める。
                    if(Late.Shown.X<=Now){ Late.Set(Slide.Shown); }
                    Before=Late.Shown.X;
                }
                Now=Slide.Shown.X;
            }
            if(HasLoss&&Before>Now){
                var Loss=Item.Pose[UiLookTable.Loss];
                var Height=Loss.Number(static Layer=>Layer.Height,Box.Size.Y);
                this.Band(new(Box.Place.X+Box.Size.X*Now,Box.Place.Y+(Box.Size.Y-Height)*0.5f),new(Box.Size.X*(Before-Now),Height),in Loss,in Own);
            }
            this.Band(Box.Place,new(Box.Size.X*Now,Box.Size.Y),in Pose,in Own);
        }
        private void Band(Vector2 Place,Vector2 Size,in UiPose Pose,in Paper Own){
            if(Size.X<=0f){ return; }
            if(Pose.Fill is { }Color){ this.Fill(Place,Size,Color,in Own); }
            this.Frame(Place,Size,in Pose,in Own);
        }
        private void Text(UiBox Box,in UiPose Pose,in Paper Own,UiActor?Actor){
            var Text=Box.Text;
            var Usual=Box.Style;
            if(Box.Node is { }Node&&Box.Inner.Length==0){
                // 閉じる間は、最後に出ていた所までを出し続ける。
                var Count=Actor?.Letters??int.MaxValue;
                if(!Pose.IsClosing){ Count=Menu.LettersOf(Node.Part,At); }
                if(Actor is not null){ Actor.Letters=Count; }
                Text=UiReveal.Cut(Text,Count);
            }
            if(Text.Length==0){ return; }
            var Font=Pose.Word(static Layer=>Layer.Font,Usual.Font);
            var FontSize=Pose.Number(static Layer=>Layer.Size,Usual.Size);
            var Spacing=Pose.Number(static Layer=>Layer.Spacing,Usual.Spacing);
            var LineHeight=Pose.Number(static Layer=>Layer.LineHeight,Usual.LineHeight);
            var Place=Box.Place+Usual.Padding.Start;
            var Size=Box.Size-Usual.Padding.Both;
            // 状態で字の大きさが変わっても、押せる場所は動かさない。縦の中央だけをそろえる。
            if(FontSize!=Usual.Size||Font!=Usual.Font){
                var Changed=UiText.SizeOf(Measure,Font,Box.Text,FontSize,Spacing,LineHeight);
                Place.Y+=(Size.Y-Changed.Y)*0.5f;
                Size=Changed;
            }
            var Letters=this.LettersOf(Box,in Pose,Text,Font,Actor);
            var Width=Pose.Number(static Layer=>Layer.OutlineWidth,0f);
            var Line=Vector4.Zero;
            if(Width>0f||Letters is not null){ Line=Pose.ColorFrom(static Layer=>Layer.OutlineColor,Black); }
            this.Add(new(UiDrawKind.Text,Place,Size,Pose.TextColor,Font,Text,FontSize){ LineWidth=Width,LineColor=Line,Spacing=Spacing,LineHeight=LineHeight,Letters=Letters,Rank=UiRank.Letter },in Own);
        }
        /// <summary>1 字ごとの指定。手で決めた字は、乱数より先に使う。何も書いていなければ <see langword="null"/>。</summary>
        private List<UiLetter>?LettersOf(UiBox Box,in UiPose Pose,string Text,string Font,UiActor?Actor){
            var Written=Array.Empty<UiLayer>();
            if(Box.Node is { }Node&&(Box.Inner.Length==0||Box.Inner==UiLookTable.Label)&&Menu.WordOf(Node.Part,Node.TextOf("text")) is { }Word){ Written=Menu.LettersOf(Word); }
            if(Written.Length==0&&!Pose.Layers.All.Any(static Layer=>Layer.HasLetters)){ return null; }
            var Count=UiReveal.Count(Text);
            var Letters=new List<UiLetter>(Count);
            var Fonts=Pose.Last(static Layer=>Layer.LetterFont);
            float[]?Shown=null;
            if(Actor is not null&&Pose.Last(static Layer=>Layer.LetterMotion) is { }Motion){ Shown=Actor.LettersOf(Pose.Layers,Text,Motion); }
            var Before="";
            for(var Index=0;Index<Count;Index++){
                var Dice=Pose.Dice.At(Index);
                var Own=Pose.With(Dice);
                var Next="";
                if(Fonts is not null){ Next=Fonts.AfterOther(in Dice,Before); }
                Before=Next;
                var Tilt=Own.Number(static Layer=>Layer.LetterTilt,0f);
                var Y=Own.Number(static Layer=>Layer.LetterY,0f);
                var Scale=Own.Number(static Layer=>Layer.LetterScale,1f);
                var Look=Own.Word(static Layer=>Layer.LetterLook,"");
                if(Index<Written.Length){
                    var Hand=Written[Index];
                    Next=Hand.LetterFont?.At(in Dice)??Next;
                    Tilt=Hand.LetterTilt?.At(in Dice)??Tilt;
                    Y=Hand.LetterY?.At(in Dice)??Y;
                    Scale=Hand.LetterScale?.At(in Dice)??Scale;
                    Look=Hand.LetterLook?.At(in Dice)??Look;
                }
                if(Next==Font){ Next=""; }
                var Opacity=1f;
                if(Shown is not null){ Opacity=Shown[Index]; }
                Letters.Add(new(Next,Scale,Tilt,Y,LookOf(Look),Opacity));
            }
            return Letters;
        }
        private static UiLetterLook LookOf(string Word)=>Word switch {
            "box"=>UiLetterLook.Box,
            "inverted"=>UiLetterLook.Inverted,
            _=>UiLetterLook.Plain,
        };
        /// <summary>入り切りの印。</summary>
        private void Check(UiBox Box,Vector4 Color,bool IsOn,in Paper Own){
            var Side=Math.Min(Box.Size.X,Box.Size.Y)*0.7f;
            var Place=Box.Place+(Box.Size-new Vector2(Side))*0.5f;
            var Width=Math.Max(1f,Side*0.1f);
            this.Outline(Place,new(Side),Width,Color,in Own,UiRank.Letter);
            if(IsOn){ this.Fill(Place+new Vector2(Width*2.5f),new(Side-Width*5f),Color,in Own,UiRank.Letter); }
        }
        /// <summary>エンジンが絵を持つ印。見た目の <c>icons</c> に同じ名前があれば、その絵を使う。</summary>
        private void Mark(Vector2 Place,Vector2 Size,Vector4 Color,in Paper Own,string Name,UiArrow Arrow){
            var Picture=Menu.Look.Icon(Name);
            if(Picture.Length>0){ this.Image(Place,Size,Picture,in Own); }
            else { this.Triangle(Place+Size*0.5f,Math.Min(Size.X,Size.Y)*0.5f,Arrow,Color,in Own); }
        }
        private void Triangle(Vector2 Center,float Length,UiArrow Arrow,Vector4 Color,in Paper Own){
            // 尖った先と、反対側の辺の中央から角まで。
            var (Tip,Side)=Arrow switch {
                UiArrow.Right=>(Vector2.UnitX,Vector2.UnitY),
                UiArrow.Left=>(-Vector2.UnitX,-Vector2.UnitY),
                UiArrow.Down=>(Vector2.UnitY,-Vector2.UnitX),
                _=>(-Vector2.UnitY,Vector2.UnitX),
            };
            Tip*=Length*0.25f;
            Side*=Length*0.5f;
            this.Shape([Center+Tip,Center-Tip+Side,Center-Tip-Side],Color,in Own,UiRank.Letter);
        }
        /// <summary>送ると見える行がある側の端に出す印。見た目の <c>icons</c> に絵があれば、絵の大きさのまま端に付ける。</summary>
        private void Marks(UiBox Layer,in Paper Own,List<Row>Rows){
            if(!Layer.HasBefore&&!Layer.HasAfter){ return; }
            var Color=Vector4.One;
            if(Rows.Find(static Item=>Item.Box.Kind!=UiKind.Group) is { }First){
                Color=new UiPose(First.Pose.Layers,UiStates.None,First.Pose.Dice,0).TextColor;
            }
            var (Before,After,Side)=(UiArrow.Up,UiArrow.Down,Vector2.UnitY);
            if(Layer.IsRow){ (Before,After,Side)=(UiArrow.Left,UiArrow.Right,Vector2.UnitX); }
            if(Layer.HasBefore){ this.EndMark(Layer,-Side,UiLookTable.Before,Before,Color,in Own); }
            if(Layer.HasAfter){ this.EndMark(Layer,Side,UiLookTable.After,After,Color,in Own); }
        }
        /// <param name="Side">入れ物の中央から、印を付ける端への向き。</param>
        private void EndMark(UiBox Layer,Vector2 Side,string Name,UiArrow Arrow,Vector4 Color,in Paper Own){
            const float Length=16f;
            var Picture=Menu.Look.Icon(Name);
            var Size=new Vector2(Length);
            if(Picture.Length>0){ Size=Measure.Image(Picture); }
            var Center=Layer.Center+(Layer.Size-Size)*0.5f*Side;
            if(Picture.Length>0){ this.Image(Center-Size*0.5f,Size,Picture,in Own); }
            else { this.Triangle(Center,Length,Arrow,Color,in Own); }
        }
        private void Made(UiBox Box){
            var States=UiStates.None;
            if(Box.Kind==UiKind.Back){
                if(Hovered==UiMenuControl.BackName){ States|=UiStates.Hover; }
                if(Pressed==UiMenuControl.BackName){ States|=UiStates.Pressed; }
            }
            var Item=this.Enter(Box,Menu.MadeLayersOf(Box.Kind),null,Box.Kind,States,Paper.Blank);
            var (_,Pose,Own,Actor)=Item;
            if(!Pose.IsShown){ return; }
            if(Box.Kind==UiKind.Cursor&&Motion is not null){
                // 前に選んでいた項目の所から滑らせる。
                var Slide=Actor!.SlideOf(Pose.Layers);
                Slide.Follow(Motion,Box.Place,this.Chosen,Pose.Layers.Base?.Motion??UiMotionTime.None);
                Own=Own with { Turn=UiMath.Multiply(Own.Turn,Matrix3x2.CreateTranslation(Slide.Shown-Box.Place)) };
                Item=Item with { Own=Own };
            }
            this.Surface(Item);
            this.Decors(Item,false);
            var Color=Pose.TextColor;
            var Place=Box.Place+Box.Style.Padding.Start;
            var Size=Box.Size-Box.Style.Padding.Both;
            switch(Box.Kind){
                case UiKind.Back:this.Mark(Place,Size,Color,in Own,"back",UiArrow.Left);break;
                // 選んでいる項目に付く印は、色か枠の絵か飾りを書いてあれば、それを印とする。
                case UiKind.Cursor when !Pose.Layers.All.Any(static Layer=>Layer.Fill is not null||Layer.Face is not null)&&Pose.Layers.Decors.Count==0:this.Mark(Place,Size,Color,in Own,"cursor",UiArrow.Right);break;
                case UiKind.Cursor:break;
                default:this.Text(Box,in Pose,in Own,Actor);break;
            }
            this.Decors(Item,true);
        }
    }
}
