using System.Buffers.Binary;
using System.IO.Compression;
using System.Text.Json.Nodes;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.UnrealImport;
/// <summary>画面の Blueprint（Widget Blueprint）の部品の木を、場面の部品に直す。画面の部品 1 つが、場面の物 1 つになる。</summary>
internal sealed class Widgets(Source Source,Materials Materials){
    internal const string Type=".UE.UE札";
    internal const string BlueprintClass="/Script/UMGEditor.WidgetBlueprint";
    private readonly Dictionary<string,(string Asset,double[] Tint)> Pictures=new(StringComparer.Ordinal);
    /// <summary>画面の動き（WidgetAnimation）の表。鍵は「Blueprint の場所:動きの名前」。</summary>
    private readonly JsonObject Motions=[];
    /// <summary>画面の動きの、1 秒の刻みの数。</summary>
    private const double Ticks=60000;
    internal void Write()=>UnrealImport.Source.Write(Source.AssetFile("Assets/画面の動き.json"),this.Motions);
    internal static IEnumerable<UnrealObject> Animations(UnrealObject Blueprint)=>Blueprint.Children.Where(static Item=>Item.Class=="/Script/UMG.WidgetAnimation");
    private void Animate(string Package,UnrealObject Animation){
        if(Animation.Children.Find(static Item=>Item.Class=="/Script/MovieScene.MovieScene") is not {} Scene){return;}
        IEnumerable<Dictionary<string,string>> List(UnrealObject Item,string Name)=>Item.Properties.Where(Property=>Property.Key.StartsWith(Name+"(",StringComparison.Ordinal)).Select(static Property=>UnrealText.Struct(Property.Value));
        // 部品の置き場（スロット）の値も、部品が持つ。
        var Targets=new Dictionary<string,string>(StringComparer.Ordinal);
        foreach(var Row in List(Animation,"AnimationBindings")){Targets[Row.GetValueOrDefault("AnimationGuid","")]=UnrealText.Unquote(Row.GetValueOrDefault("WidgetName",""));}
        var Lines=new JsonArray();
        foreach(var Row in List(Scene,"ObjectBindings")){
            if(!Targets.TryGetValue(Row.GetValueOrDefault("ObjectGuid",""),out var Target)){continue;}
            foreach(var Reference in UnrealText.Struct(Row.GetValueOrDefault("Tracks")).Values){
                var Name=Last(Reference);
                if(Scene.Children.Find(Item=>Item.Name==Name) is not {} Track){continue;}
                foreach(var Section in Track.Children){
                    var Values=new JsonObject();
                    foreach(var (Key,Text) in Section.Properties){
                        var To=Key switch{
                            "Translation(0)"=>"横","Translation(1)"=>"縦","Scale(0)"=>"横の倍","Scale(1)"=>"縦の倍",
                            "RedCurve"=>"赤","GreenCurve"=>"緑","BlueCurve"=>"青","AlphaCurve"=>"透け","FloatCurve"=>"値",
                            "LeftCurve"=>"左","TopCurve"=>"上","RightCurve"=>"右","BottomCurve"=>"下",_=>"",
                        };
                        if(To.Length>0&&Scaled(Sequences.Curve(Text)) is {} Points){Values[To]=Points;}
                    }
                    if(Values.Count==0){continue;}
                    var Property=UnrealText.Unquote(UnrealText.Struct(Track.Get("PropertyBinding")).GetValueOrDefault("PropertyName",""));
                    var Line=new JsonObject{["部品"]=Target,["名"]=Property,["線"]=Values};
                    var (From,To_)=Sequences.Limits(Section.Get("SectionRange"));
                    if(From is {} Start){Line["始め"]=Start*Sequences.Ticks/Ticks;}
                    if(To_ is {} End){Line["終わり"]=End*Sequences.Ticks/Ticks;}
                    Lines.Add(Line);
                }
            }
        }
        this.Motions[Package+":"+Animation.Name]=new JsonObject{["長さ"]=(Sequences.Limits(Scene.Get("PlaybackRange")).To??0)*Sequences.Ticks/Ticks,["線"]=Lines};
    }
    /// <summary>時間割の刻みで秒に直した曲線を、画面の動きの刻みに合わせる。</summary>
    private static JsonNode? Scaled(JsonNode? Curve){
        if(Curve is not JsonArray Points){return Curve;}
        foreach(var Point in Points){
            double Get(int Index)=>UnrealText.Number(Point![Index]!.ToJsonString(),0);
            Point![0]=Math.Round(Get(0)*Sequences.Ticks/Ticks,6);
            (Point[2],Point[3])=(Number(Get(2)*Ticks/Sequences.Ticks),Number(Get(3)*Ticks/Sequences.Ticks));
        }
        return Curve;
    }
    /// <summary>画面の Blueprint でなければ null。根は画面そのもので、部品の木の根は、その子になる。</summary>
    internal List<Part>? Read(string Package){
        var File_=Source.File(Package,".t3d");
        if(!File.Exists(File_)||Code.Conversion.ClassOf(File_)!=BlueprintClass){return null;}
        var Result=new List<Part>{new(){Name="DefaultSceneRoot",Class="UserWidget",ClassPath="/Script/UMG.UserWidget",HasPlace=true,Card=[]}};
        var Root=UnrealText.Parse(UnrealText.ReadFile(File_)).Children.FirstOrDefault();
        if(Root is null){return Result;}
        foreach(var Animation in Animations(Root)){this.Animate(Package,Animation);}
        var Tree=Root.Children.Find(static Item=>Item.Class=="/Script/UMG.WidgetTree");
        if(Tree is null){return Result;}
        var All=new Dictionary<string,UnrealObject>(StringComparer.Ordinal);
        foreach(var Item in Tree.Children){All.TryAdd(Item.Name,Item);}
        void Visit(string? Name,string Parent,UnrealObject? Slot,int Order){
            if(Name is null||!All.Remove(Name,out var Widget)){return;}
            var Card=this.Card(Widget);
            if(Slot is not null){Place(Slot,Card);}
            if(Order>0){Card["順"]=Order;}
            string? Nested=null;
            var Kind=Widget.Class[(Widget.Class.LastIndexOf('.')+1)..];
            if(!Widget.Class.StartsWith("/Script/",StringComparison.Ordinal)){(Nested,Kind)=(Widget.Class,Source.Package(Widget.Class));}
            Result.Add(new(){Name=Widget.Name,Class=Kind,ClassPath=Widget.Class,HasPlace=true,Parent=Parent,Card=Card,Nested=Nested});
            var Index=0;
            foreach(var (Key,Value) in Widget.Properties.Where(static Pair=>Pair.Key.StartsWith("Slots(",StringComparison.Ordinal))){
                if(Widget.Children.Find(Item=>Item.Name==Last(Value)) is {} Inside){Visit(Last(Inside.Get("Content")),Widget.Name,Inside,Index++);}
            }
        }
        Visit(Last(Tree.Get("RootWidget")),Result[0].Name,null,0);
        return Result;
    }
    /// <summary>部品の名前。図の変数の名前でもある。</summary>
    internal static IEnumerable<string> Names(UnrealObject Blueprint){
        var Tree=Blueprint.Children.Find(static Item=>Item.Class=="/Script/UMG.WidgetTree");
        return Tree?.Children.Select(static Item=>Item.Name)??[];
    }
    /// <summary>「/Script/UMG.Image'WBP:WidgetTree.Crosshair'」の、最後の名前。</summary>
    internal static string? Last(string? Value){
        var Path=UnrealText.Reference(Value);
        return Path?[(Path.LastIndexOfAny([':','.'])+1)..];
    }
    private static JsonNode Number(double Value)=>UnrealImport.Place.Round(Value);
    private static double Part_(Dictionary<string,string> Values,string Name,double Fallback=0)=>UnrealText.Number(Values.GetValueOrDefault(Name),Fallback);
    private static JsonObject Pair(string? Value,double X,double Y){
        var Values=UnrealText.Struct(Value);
        return new(){["X"]=Number(Part_(Values,"X",X)),["Y"]=Number(Part_(Values,"Y",Y))};
    }
    private static JsonObject Color(double[] Value)=>new(){["R"]=Number(Value[0]),["G"]=Number(Value[1]),["B"]=Number(Value[2]),["A"]=Number(Value[3])};
    /// <summary>色。<c>(SpecifiedColor=(…))</c> の形も読む。文字の色を使う決まりのときは白。</summary>
    private static double[] ColorOf(string? Value,double[] Fallback){
        if(Value is null){return Fallback;}
        var Values=UnrealText.Struct(Value);
        if(Values.TryGetValue("SpecifiedColor",out var Inner)){Values=UnrealText.Struct(Inner);}else if(Values.ContainsKey("ColorUseRule")){return [1,1,1,1];}
        return [Part_(Values,"R",Fallback[0]),Part_(Values,"G",Fallback[1]),Part_(Values,"B",Fallback[2]),Part_(Values,"A",Fallback[3])];
    }
    private static double[] Times(double[] A,double[] B)=>[.. A.Zip(B,static (X,Y)=>X*Y)];
    /// <summary>親の中での置き方。値の無い物は、UE の既定。</summary>
    private static void Place(UnrealObject Slot,JsonObject Card){
        var Kind=Slot.Class[(Slot.Class.LastIndexOf('.')+1)..];
        double[] Edges=[0,0,0,0];
        var (Across,Down)=("Fill","Fill");
        switch(Kind){
            case "CanvasPanelSlot":{
                var Layout=UnrealText.Struct(Slot.Get("LayoutData"));
                var Offsets=UnrealText.Struct(Layout.GetValueOrDefault("Offsets"));
                var Anchors=UnrealText.Struct(Layout.GetValueOrDefault("Anchors"));
                Edges=[Part_(Offsets,"Left"),Part_(Offsets,"Top"),Part_(Offsets,"Right",100),Part_(Offsets,"Bottom",30)];
                Card["留め始め"]=Pair(Anchors.GetValueOrDefault("Minimum"),0,0);
                Card["留め終わり"]=Pair(Anchors.GetValueOrDefault("Maximum"),0,0);
                Card["寄せ"]=Pair(Layout.GetValueOrDefault("Alignment"),0,0);
                if(UnrealText.Bool(Slot.Get("bAutoSize"),false)){Card["自動"]=true;}
                if(Slot.Get("ZOrder") is {} Above){Card["重なり"]=(int)UnrealText.Number(Above,0);}
                break;
            }
            case "OverlaySlot":
            case "UniformGridSlot":(Across,Down)=("Left","Top");break;
            case "ButtonSlot":
                Edges=[4,2,4,2];
                (Across,Down)=("Center","Center");
                break;
            case "BorderSlot":Edges=[4,2,4,2];break;
        }
        if(Slot.Get("Padding") is {} Padding){
            var Values=UnrealText.Struct(Padding);
            Edges=[Part_(Values,"Left",Edges[0]),Part_(Values,"Top",Edges[1]),Part_(Values,"Right",Edges[2]),Part_(Values,"Bottom",Edges[3])];
        }
        foreach(var (Name,Value) in new[]{"左","上","右","下"}.Zip(Edges)){
            if(Value!=0){Card[Name]=Number(Value);}
        }
        Card["横"]=(Slot.Get("HorizontalAlignment")??Across).Replace("HAlign_","",StringComparison.Ordinal);
        Card["縦"]=(Slot.Get("VerticalAlignment")??Down).Replace("VAlign_","",StringComparison.Ordinal);
        var Size=UnrealText.Struct(Slot.Get("Size"));
        if(Size.GetValueOrDefault("SizeRule")=="Fill"){Card["伸び"]=Number(Part_(Size,"Value",1));}
        if(Slot.Get("Row") is {} Row){Card["行"]=(int)UnrealText.Number(Row,0);}
        if(Slot.Get("Column") is {} Column){Card["列"]=(int)UnrealText.Number(Column,0);}
    }
    /// <summary>絵（SlateBrush）。大きさと色と画像。</summary>
    private void Brush(string? Value,JsonObject Card,double[] Tint){
        var Values=UnrealText.Struct(Value);
        Card["絵の大きさ"]=Pair(Values.GetValueOrDefault("ImageSize"),32,32);
        var Shade=Times(ColorOf(Values.GetValueOrDefault("TintColor"),[1,1,1,1]),Tint);
        if(Values.GetValueOrDefault("DrawAs")=="NoDrawType"){Shade[3]=0;}
        var (Asset,Own)=this.Picture(Values.GetValueOrDefault("ResourceObject"));
        if(Asset.Length>0){Card["絵"]=Asset;}
        Card["色"]=Color(Times(Shade,Own));
    }
    private void Text(UnrealObject Widget,JsonObject Card,double Size){
        Card["文"]=Code.Graph.LocalizedText(Widget.Get("Text")??"\"\"");
        var Font=UnrealText.Struct(Widget.Get("Font"));
        Card["字"]=Number(Part_(Font,"Size",Size));
        if(Widget.Get("Justification") is {} Side){Card["揃え"]=Side;}
        if(UnrealText.Bool(Widget.Get("AutoWrapText"),false)){Card["折る"]=true;}
        Card["色"]=Color(ColorOf(Widget.Get("ColorAndOpacity"),[1,1,1,1]));
        var Shadow=ColorOf(Widget.Get("ShadowColorAndOpacity"),[0,0,0,0]);
        if(Shadow[3]>0){
            Card["影色"]=Color(Shadow);
            Card["影"]=Pair(Widget.Get("ShadowOffset"),1,1);
        }
    }
    private JsonObject Card(UnrealObject Widget){
        var Card=new JsonObject();
        if(Widget.Get("Visibility") is {} Seen){Card["見え"]=Seen;}
        if(!UnrealText.Bool(Widget.Get("bIsEnabled"),true)){Card["使える"]=false;}
        if(Widget.Get("RenderOpacity") is {} Dim){Card["濃さ"]=Number(UnrealText.Number(Dim,1));}
        if(Widget.Get("RenderTransform") is {} Moved){
            var Values=UnrealText.Struct(Moved);
            Card["ずらす"]=Pair(Values.GetValueOrDefault("Translation"),0,0);
            Card["倍"]=Pair(Values.GetValueOrDefault("Scale"),1,1);
            if(Values.ContainsKey("Shear")||Values.ContainsKey("Angle")){Source.Miss(T("画面：傾けた部品","Widgets: rotated or sheared elements","Widgets: elementos girados o sesgados","控件：倾斜或旋转的元素","위젯: 회전하거나 기울인 요소"));}
        }
        if(Widget.Get("RenderTransformPivot") is {} Center){Card["軸"]=Pair(Center,0.5,0.5);}
        switch(Widget.Class[(Widget.Class.LastIndexOf('.')+1)..]){
            case "TextBlock":
            case "CommonTextBlock":
            case "CommonRichTextBlock":
            case "RichTextBlock":this.Text(Widget,Card,24);break;
            case "CommonNumericTextBlock":
                this.Text(Widget,Card,24);
                Card["値"]=Number(UnrealText.Number(Widget.Get("CurrentNumericValue"),0));
                Card["文"]="";
                break;
            case "EditableText":
            case "EditableTextBox":
                this.Text(Widget,Card,9);
                Card["選び"]=Code.Graph.LocalizedText(Widget.Get("HintText")??"\"\"");
                break;
            case "Image":this.Brush(Widget.Get("Brush"),Card,ColorOf(Widget.Get("ColorAndOpacity"),[1,1,1,1]));break;
            case "Border":
            case "CommonHardwareVisibilityBorder":this.Brush(Widget.Get("Background"),Card,ColorOf(Widget.Get("BrushColor"),[1,1,1,1]));break;
            case "Button":this.Button(Widget,Card);break;
            case "ProgressBar":
                Card["値"]=Number(UnrealText.Number(Widget.Get("Percent"),0));
                Card["色"]=Color(Times(ColorOf(Widget.Get("FillColorAndOpacity"),[1,1,1,1]),[1,0.22,0,1]));
                if(UnrealText.Bool(Widget.Get("bIsMarquee"),false)){Card["入"]=true;}
                break;
            case "Slider":
            case "AnalogSlider":
            case "SpinBox":
                Card["値"]=Number(UnrealText.Number(Widget.Get("Value"),0));
                Card["最小"]=Number(UnrealText.Number(Widget.Get("MinValue"),0));
                Card["最大"]=Number(UnrealText.Number(Widget.Get("MaxValue"),1));
                if(Widget.Get("Orientation")=="Orient_Vertical"){Card["立てる"]=true;}
                break;
            case "CheckBox":
                if(Widget.Get("CheckedState")=="Checked"){Card["入"]=true;}
                break;
            case "ComboBoxString":
                Card["選び"]=string.Join('\n',Widget.Properties.Where(static Pair=>Pair.Key.StartsWith("DefaultOptions(",StringComparison.Ordinal)).Select(static Pair=>UnrealText.Unquote(Pair.Value)));
                Card["文"]=UnrealText.Unquote(Widget.Get("SelectedOption")??"");
                break;
            case "Spacer":Card["絵の大きさ"]=Pair(Widget.Get("Size"),1,1);break;
            case "SizeBox":Card["絵の大きさ"]=new JsonObject{["X"]=Number(UnrealText.Number(Widget.Get("WidthOverride"),0)),["Y"]=Number(UnrealText.Number(Widget.Get("HeightOverride"),0))};break;
            case "WidgetSwitcher":
            case "CommonActivatableWidgetSwitcher":
            case "CommonAnimatedSwitcher":
            case "CommonWidgetCarousel":Card["値"]=Number(UnrealText.Number(Widget.Get("ActiveWidgetIndex"),0));break;
            case "BackgroundBlur":Card["値"]=Number(UnrealText.Number(Widget.Get("BlurStrength"),0));break;
            case "PostBufferUpdate":Card["文"]=Snapshots(Widget);break;
        }
        return Card;
    }
    /// <summary>
    /// 今の画面の絵を写す先（ESlatePostRT）の一覧。1 つは「番号 ぼかしの強さ 写すか」で、「,」で区切る。強さが -1 なら、前の強さのまま。
    /// </summary>
    private static string Snapshots(UnrealObject Widget){
        static string Number(string? Buffer)=>(Buffer??"ESlatePostRT_0").Replace("ESlatePostRT_","",StringComparison.Ordinal);
        var Rows=new List<string>();
        foreach(var (Key,Value) in Widget.Properties){
            if(!Key.StartsWith("UpdateBufferInfos(",StringComparison.Ordinal)){continue;}
            var Info=UnrealText.Struct(Value);
            var Name=Last(Info.GetValueOrDefault("PostParamUpdater"));
            var Changed=Widget.Children.Find(Item=>Item.Name==Name);
            var Strength=-1.0;
            if(Changed is not null){Strength=UnrealText.Number(Changed.Get("GaussianBlurStrength"),10);}
            Rows.Add($"{Number(Info.GetValueOrDefault("BufferToUpdate"))} {Strength.ToString(System.Globalization.CultureInfo.InvariantCulture)} {(UnrealText.Bool(Changed?.Get("bSkipBufferUpdate"),false)?0:1)}");
        }
        if(Rows.Count==0){
            foreach(var (Key,Value) in Widget.Properties){
                if(Key.StartsWith("BuffersToUpdate(",StringComparison.Ordinal)){Rows.Add(Number(Value)+" -1 1");}
            }
        }
        return string.Join(',',Rows);
    }
    /// <summary>ボタンの 4 つの様子。UE の標準の見た目は、灰色の箱。</summary>
    private void Button(UnrealObject Widget,JsonObject Card){
        var Style=UnrealText.Struct(Widget.Get("WidgetStyle"));
        var Back=Times(ColorOf(Widget.Get("BackgroundColor"),[1,1,1,1]),ColorOf(Widget.Get("ColorAndOpacity"),[1,1,1,1]));
        var (Colors,Images)=(new List<string>(),new List<string>());
        foreach(var (State,Gray) in new[]{("Normal",0.495466),("Hovered",0.724268),("Pressed",0.384266),("Disabled",0.203300)}){
            var Look=UnrealText.Struct(Style.GetValueOrDefault(State));
            var Shade=Times(ColorOf(Look.GetValueOrDefault("TintColor"),[Gray,Gray,Gray,1]),Back);
            if(Look.GetValueOrDefault("DrawAs")=="NoDrawType"){Shade[3]=0;}
            var (Asset,Own)=this.Picture(Look.GetValueOrDefault("ResourceObject"));
            Images.Add(Asset);
            Colors.Add(string.Join(' ',Times(Shade,Own).Select(static Item=>Math.Round(Item,5).ToString(System.Globalization.CultureInfo.InvariantCulture))));
        }
        Card["様子の色"]=string.Join(',',Colors);
        if(Images.Exists(static Item=>Item.Length>0)){Card["絵"]=string.Join('|',Images);}
    }
    /// <summary>画面に出す画像。画面用の材質は、絵 1 枚と色の掛け算なら、透け方も入れた 1 枚の画像に焼く。計算の要る物は、材質の素材のまま塗る。</summary>
    private (string Asset,double[] Tint) Picture(string? Reference){
        var Package=Source.Package(UnrealText.Reference(Reference)??"");
        if(Package.Length==0||Package=="None"){return ("",[1,1,1,1]);}
        if(this.Pictures.TryGetValue(Package,out var Known)){return Known;}
        var Result=(Asset:"",Tint:new double[]{1,1,1,1});
        if(File.Exists(Source.File(Package,".png"))){Result.Asset=Source.TextureAsset(Package,"");}else if(this.Bake(Package) is {} Baked){Result=Baked;}else{
            Result.Asset=Materials.Import(Package);
            // 書き出しが無い材質は、白い箱で隠さないように、透けさせる。
            if(Result.Asset.Length==0){Result.Tint=[1,1,1,0];}else{Materials.MarkCanvas(Package);}
        }
        this.Pictures.Add(Package,Result);
        return Result;
    }
    private (string Asset,double[] Tint)? Bake(string Package){
        var File_=Source.File(Package,".t3d");
        if(!File.Exists(File_)){return null;}
        var Every=UnrealText.Parse(UnrealText.ReadFile(File_)).Children.SelectMany(static Item=>Item.All()).ToArray();
        string? Input(string Name)=>Every.Select(Item=>Item.Get(Name)).FirstOrDefault(static Item=>Item is not null);
        UnrealObject? Node(string? Value){
            var Name=Last(UnrealText.Struct(Value).GetValueOrDefault("Expression"));
            return Array.Find(Every,Item=>Item.Name==Name);
        }
        static double? Fixed(UnrealObject Item){
            if(Item.Class is "/Script/Engine.MaterialExpressionConstant" or "/Script/Engine.MaterialExpressionScalarParameter"){return UnrealText.Number(Item.Get("R")??Item.Get("DefaultValue"),0);}
            return null;
        }
        double[] Tint=[1,1,1,1];
        UnrealObject? Picture=null;
        var Simple=true;
        void Visit(UnrealObject? Item){
            switch(Item?.Class){
                case "/Script/Engine.MaterialExpressionTextureSample":
                case "/Script/Engine.MaterialExpressionTextureSampleParameter2D":
                    Simple&=Picture is null||Picture==Item;
                    Picture=Item;
                    break;
                case "/Script/Engine.MaterialExpressionConstant3Vector":
                case "/Script/Engine.MaterialExpressionVectorParameter":Tint=Times(Tint,[.. ColorOf(Item.Get("Constant")??Item.Get("DefaultValue"),[0,0,0,1])[..3],1]);break;
                case "/Script/Engine.MaterialExpressionConstant":
                case "/Script/Engine.MaterialExpressionScalarParameter":{
                    var Value=UnrealText.Number(Item.Get("R")??Item.Get("DefaultValue"),0);
                    Tint=Times(Tint,[Value,Value,Value,1]);
                    break;
                }
                case "/Script/Engine.MaterialExpressionMultiply":
                    Visit(Node(Item.Get("A")));
                    Visit(Node(Item.Get("B")));
                    break;
                default:Simple=false;break;
            }
        }
        Visit(Node(Input("EmissiveColor")));
        var Mask=UnrealText.Struct(Input("Opacity")??Input("OpacityMask"));
        var Cover=Node(Input("Opacity")??Input("OpacityMask"));
        // 透け方に決まった数を掛けている物は、その数を色の A に移す。
        while(Cover?.Class=="/Script/Engine.MaterialExpressionMultiply"){
            var (Left,Right)=(Node(Cover.Get("A")),Node(Cover.Get("B")));
            var (Side,Other,Rest,Factor)=("A","ConstB",Left,Right);
            if(Left is null||Fixed(Left) is not null){(Side,Other,Rest,Factor)=("B","ConstA",Right,Left);}
            var Times_=UnrealText.Number(Cover.Get(Other),1);
            if(Factor is not null){
                if(Fixed(Factor) is not {} Known){return null;}
                Times_=Known;
            }
            Tint=Times(Tint,[1,1,1,Times_]);
            Mask=UnrealText.Struct(Cover.Get(Side));
            Cover=Rest;
        }
        if(Cover is not null&&(Picture??=Cover)!=Cover){Simple=false;}
        if(!Simple||Picture is null){return null;}
        var Image=Source.Package(UnrealText.Reference(Picture.Get("Texture"))??"");
        if(!File.Exists(Source.File(Image,".png"))){return null;}
        // 透け方は、その成分を A に移す。透けない材質は、画像の A を無視する。
        var Channel=-1;
        if(Cover is not null){Channel=(int)Part_(Mask,"OutputIndex") switch{1=>0,2=>1,3=>2,4=>3,_=>0};}
        if(Input("BlendMode")=="BLEND_Additive"){return null;}
        var Asset=Source.Asset(Package,".画面.png");
        WriteCovered(Source.File(Image,".png"),Source.AssetFile(Asset),Channel);
        Source.Write(Source.AssetFile(Source.Asset(Package,AssetTable.PictureFile)),new JsonArray([.. Tint.Select(static Item=>(JsonNode)Item)]));
        return (Asset,Tint);
    }
    /// <summary>8 ビットの RGBA の PNG を読み、A を別の成分で置き換えて書く。</summary>
    private static void WriteCovered(string From,string To,int Channel){
        var Bytes=File.ReadAllBytes(From);
        var (Width,Height)=(BinaryPrimitives.ReadInt32BigEndian(Bytes.AsSpan(16)),BinaryPrimitives.ReadInt32BigEndian(Bytes.AsSpan(20)));
        if(Bytes[24]!=8||Bytes[25]!=6||Bytes[28]!=0){throw new InvalidDataException(From+T("：8 ビットの RGBA ではない PNG",": PNG is not 8-bit RGBA",": el PNG no es RGBA de 8 bits","：PNG 不是 8 位 RGBA",": 8비트 RGBA가 아닌 PNG"));}
        using var Packed=new MemoryStream();
        for(var At=8;At+12<=Bytes.Length;){
            var Length=BinaryPrimitives.ReadInt32BigEndian(Bytes.AsSpan(At));
            if(Bytes.AsSpan(At+4,4).SequenceEqual("IDAT"u8)){Packed.Write(Bytes,At+8,Length);}
            At+=Length+12;
        }
        Packed.Position=0;
        using var Zip=new ZLibStream(Packed,CompressionMode.Decompress);
        var Step=Width*4;
        var Pixels=new byte[Step*Height];
        for(var Y=0;Y<Height;Y++){
            var Filter=Zip.ReadByte();
            var Row=Pixels.AsSpan(Y*Step,Step);
            Zip.ReadExactly(Row);
            for(var X=0;X<Step;X++){
                int Left=0,Up=0,Corner=0;
                if(X>=4){Left=Row[X-4];}
                if(Y>0){Up=Pixels[(Y-1)*Step+X];}
                if(X>=4&&Y>0){Corner=Pixels[(Y-1)*Step+X-4];}
                Row[X]+=Filter switch{1=>(byte)Left,2=>(byte)Up,3=>(byte)((Left+Up)/2),4=>(byte)Paeth(Left,Up,Corner),_=>(byte)0};
            }
        }
        for(var Index=0;Index<Pixels.Length;Index+=4){
            if(Channel<0){Pixels[Index+3]=255;}else{Pixels[Index+3]=Pixels[Index+Channel];}
        }
        using var Output=new MemoryStream();
        FloatImage.WritePng(Output,Width,Height,Pixels);
        Source.WriteBytes(To,Output.ToArray());
    }
    private static int Paeth(int Left,int Up,int Corner){
        var (A,B,C)=(Math.Abs(Up-Corner),Math.Abs(Left-Corner),Math.Abs(Left+Up-2*Corner));
        if(A<=B&&A<=C){return Left;}
        if(B<=C){return Up;}
        return Corner;
    }
}
