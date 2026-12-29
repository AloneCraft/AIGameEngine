using System.Globalization;
using System.Numerics;
namespace AIGameEngine.Ui;
public static partial class UiMenuPainter {
    private sealed partial class Brush {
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
