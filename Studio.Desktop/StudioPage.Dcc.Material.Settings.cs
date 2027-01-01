using System.Numerics;
using AIGameEngine.Authoring.Dcc;
using SkiaSharp;

namespace AIGameEngine.Studio;

internal sealed partial class DccMaterialPane{
    private static readonly (DccMaskSource Mask,string Label)[] Masks=[
        (DccMaskSource.Uniform,"全体"),(DccMaskSource.Curvature,"角（出っ張り）"),(DccMaskSource.AmbientOcclusion,"くぼみ"),(DccMaskSource.UpNormal,"上を向いた面")
    ];
    private static readonly (int Steps,string Label)[] Toons=[(0,"影: なめらか"),(2,"影: トゥーン 2 段"),(3,"影: トゥーン 3 段")];
    private static readonly DccShaderNodeKind[] Addable=[..Enum.GetValues<DccShaderNodeKind>().Where(static Kind=>Kind!=DccShaderNodeKind.MasterOutput)];

    private void RebuildSide(){
        this.Side.Children.Clear();
        this.Side.Children.Add(this.Bar);
        if(this.Current==Subject.Nodes){this.AddNodeSettings();}
        else if(this.Current==Subject.Post){this.AddPostSettings();}
        else{this.AddLayerSettings();}
    }

    private Button Preset(string Label,Action Change)=>Ui.Button("spark",Label,()=>{
        this.Replace(Change);
        this.Bar.MarkChanged();
    });

    private static StackPanel Card()=>new(){Spacing=UiScale.Gap,Background=Ui.Brush("UiCell"),Padding=new Thickness(1)};

    private static string HexOf(Vector3 Color)=>DccColor.ToHex(DccColor.FromLinear(Color));
    private static Vector3 LinearOf(string Hex)=>DccColor.ToLinear(DccColor.Parse(Hex));

    private void AddLayerSettings(){
        var Items=this.Side.Children;
        Items.Add(DccPaneParts.Choice("影の塗り分け",[..Toons.Select(static Toon=>Toon.Label)],Array.FindIndex(Toons,Toon=>Toon.Steps==this.Layers.ToonSteps),Index=>this.Edit(()=>this.Layers.ToonSteps=Toons[Index].Steps)));
        Items.Add(Ui.Button("plus","層を足す",()=>this.Rearrange(()=>this.Layers.Layers.Add(new(
            $"層 {this.Layers.Layers.Count+1}",new Vector3(0.68f,0.34f,0.82f),Roughness:0.45f,Metallic:0f,Vector3.Zero,DccMaskSource.Uniform,Opacity:0.5f)))));
        //上に重なる層ほど、一覧でも上に出す
        for(var Index=this.Layers.Layers.Count-1;Index>=0;Index--){Items.Add(this.LayerCard(Index));}
    }

    private StackPanel LayerCard(int Index){
        var List=this.Layers.Layers;
        var Layer=List[Index];
        void Change(Func<DccMaterialLayer,DccMaterialLayer> Next)=>this.Edit(()=>List[Index]=Next(List[Index]));
        var Box=Card();
        var Head=new Grid{ColumnSpacing=UiScale.Gap};
        Head.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        var Name=new TextBox{Text=Layer.Name};
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(Name,"層の名前 "+(Index+1));
        Name.TextChanged+=(_,_)=>Change(Old=>Old with{Name=Name.Text});
        Head.Children.Add(Name);
        void Tool(string Icon,string Label,Action Work){
            var Made=Ui.IconButton(Icon,$"{Layer.Name}: {Label}",()=>this.Rearrange(Work));
            Head.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
            Grid.SetColumn(Made,Head.ColumnDefinitions.Count-1);
            Head.Children.Add(Made);
        }
        if(Index<List.Count-1){Tool("sort","上へ",()=>(List[Index],List[Index+1])=(List[Index+1],List[Index]));}
        if(List.Count>1){Tool("trash","消す",()=>List.RemoveAt(Index));}
        Box.Children.Add(Head);
        Box.Children.Add(DccPaneParts.Color("色",HexOf(Layer.BaseLinearColor),this.Notify,Hex=>Change(Old=>Old with{BaseLinearColor=LinearOf(Hex)})));
        Box.Children.Add(DccPaneParts.Slider("粗さ",0,1,Layer.Roughness,Value=>Change(Old=>Old with{Roughness=Value})));
        Box.Children.Add(DccPaneParts.Slider("金属らしさ",0,1,Layer.Metallic,Value=>Change(Old=>Old with{Metallic=Value})));
        //光る色は、いちばん強い成分を強さ、残りを色として分けて見せる
        var Strength=MathF.Max(Layer.EmissiveLinear.X,MathF.Max(Layer.EmissiveLinear.Y,Layer.EmissiveLinear.Z));
        var Tint=Vector3.One;
        if(Strength>0f){Tint=Layer.EmissiveLinear/Strength;}
        Box.Children.Add(DccPaneParts.Color("光る色",HexOf(Tint),this.Notify,Hex=>{
            Tint=LinearOf(Hex);
            Change(Old=>Old with{EmissiveLinear=Tint*Strength});
        }));
        Box.Children.Add(DccPaneParts.Slider("光る強さ",0,50,0.1,Strength,Value=>{
            Strength=Value;
            Change(Old=>Old with{EmissiveLinear=Tint*Strength});
        }));
        if(Index==0){return Box;}
        Box.Children.Add(DccPaneParts.Choice("重ねる場所",[..Masks.Select(static Entry=>Entry.Label)],Array.FindIndex(Masks,Entry=>Entry.Mask==Layer.MaskSource),Chosen=>Change(Old=>Old with{MaskSource=Masks[Chosen].Mask})));
        Box.Children.Add(DccPaneParts.Slider("濃さ",0,1,Layer.Opacity,Value=>Change(Old=>Old with{Opacity=Value})));
        return Box;
    }

    private void AddNodeSettings(){
        var Items=this.Side.Children;
        Items.Add(DccPaneParts.Pairs(
            this.Preset("ホログラム",()=>this.Graph=DccShaderGraphRecipe.CreatePreset("hologram")),
            this.Preset("溶岩マグマ",()=>this.Graph=DccShaderGraphRecipe.CreatePreset("lava")),
            this.Preset("波紋水面",()=>this.Graph=DccShaderGraphRecipe.CreatePreset("water")),
            this.Preset("トゥーン石",()=>this.Graph=DccShaderGraphRecipe.CreatePreset("toon"))));
        Items.Add(DccPaneParts.Slider("見本の時刻（秒）",0,10,this.PreviewSeconds,Value=>{this.PreviewSeconds=Value;this.RenderSoon();}));
        Items.Add(DccPaneParts.Slider("光の倍率",0,10,this.Graph.EmissiveBoost,Value=>this.Edit(()=>this.Graph.EmissiveBoost=Value)));
        Items.Add(DccPaneParts.Slider("粗さ",0.02,1,this.Graph.BaseRoughness,Value=>this.Edit(()=>this.Graph.BaseRoughness=Value)));
        Items.Add(DccPaneParts.Slider("金属らしさ",0,1,this.Graph.BaseMetallic,Value=>this.Edit(()=>this.Graph.BaseMetallic=Value)));
        var Add=Ui.Button("plus","ノードを足す");
        Add.Click+=(_,_)=>{
            var Panel=new StackPanel{Spacing=UiScale.Gap};
            var Popup=Ui.Flyout(Panel);
            foreach(var Kind in Addable){
                Panel.Children.Add(Ui.Button("flow",DccShaderGraphRecipe.TitleOf(Kind),()=>{
                    Popup.Hide();
                    this.Rearrange(()=>this.Graph.AddNode(Kind));
                }));
            }
            Popup.ShowAt(Add);
        };
        Items.Add(Add);
        foreach(var Node in Enumerable.Reverse(this.Graph.Nodes)){Items.Add(this.NodeCard(Node));}
    }

    private StackPanel NodeCard(DccShaderNode Node){
        var Box=Card();
        var Head=new Grid{ColumnSpacing=UiScale.Gap};
        Head.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        Head.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        Head.Children.Add(Ui.Line("flow",Node.Title,Node.Id));
        if(Node.Kind!=DccShaderNodeKind.MasterOutput){
            var Remove=Ui.IconButton("trash",$"{Node.Title}（{Node.Id}）を消す",()=>this.Rearrange(()=>this.Graph.RemoveNode(Node.Id)));
            Grid.SetColumn(Remove,1);
            Head.Children.Add(Remove);
        }
        Box.Children.Add(Head);
        foreach(var Input in DccShaderGraphRecipe.InputsOf(Node.Kind)){Box.Children.Add(this.InputRow(Node,Input));}
        void First(string Label)=>Box.Children.Add(DccPaneParts.Color(Label,HexOf(new(Node.R,Node.G,Node.B)),this.Notify,Hex=>this.Edit(()=>{
            var Linear=LinearOf(Hex);
            (Node.R,Node.G,Node.B)=(Linear.X,Linear.Y,Linear.Z);
        })));
        void Second(string Label)=>Box.Children.Add(DccPaneParts.Color(Label,HexOf(new(Node.SecondaryR,Node.SecondaryG,Node.SecondaryB)),this.Notify,Hex=>this.Edit(()=>{
            var Linear=LinearOf(Hex);
            (Node.SecondaryR,Node.SecondaryG,Node.SecondaryB)=(Linear.X,Linear.Y,Linear.Z);
        })));
        void A(string Label,double Min,double Max)=>Box.Children.Add(DccPaneParts.Slider(Label,Min,Max,Node.ParamA,Value=>this.Edit(()=>Node.ParamA=Value)));
        void B(string Label,double Min,double Max)=>Box.Children.Add(DccPaneParts.Slider(Label,Min,Max,Node.ParamB,Value=>this.Edit(()=>Node.ParamB=Value)));
        bool Free(string Input)=>this.Graph.SourceOf(Node.Id,Input)==null;
        switch(Node.Kind){
            case DccShaderNodeKind.ColorConstant:
                First("色");
                break;
            case DccShaderNodeKind.TimeScroll:
                A("横へ流れる速さ",-2,2);
                B("縦へ流れる速さ",-2,2);
                break;
            case DccShaderNodeKind.SimplexNoise:
                A("細かさ",0.2,30);
                Box.Children.Add(DccPaneParts.Check("細かい模様も重ねる",Node.ParamB>=2f,Value=>this.Edit(()=>{
                    Node.ParamB=1f;
                    if(Value){Node.ParamB=2f;}
                })));
                break;
            case DccShaderNodeKind.Fresnel:
                First("色");
                A("縁の細さ",0.2,8);
                B("強さ",0,10);
                break;
            case DccShaderNodeKind.GradientRamp:
                First("0 の色");
                Second("1 の色");
                break;
            case DccShaderNodeKind.Multiply:
                if(Free("A")){First("A の色");}
                if(Free("B")){A("B の数",0,10);}
                break;
            case DccShaderNodeKind.Add:
                if(Free("A")){First("A の色");}
                if(Free("B")){Second("B の色");}
                break;
            case DccShaderNodeKind.Lerp:
                if(Free("A")){First("A の色");}
                if(Free("B")){Second("B の色");}
                if(Free("Factor")){A("混ぜる割合",0,1);}
                break;
            default:
                break;
        }
        return Box;
    }

    private Grid InputRow(DccShaderNode Node,string Input){
        var Sources=this.Graph.Nodes.Where(Other=>Other.Id!=Node.Id&&Other.Kind!=DccShaderNodeKind.MasterOutput).ToArray();
        var Chosen=1+Array.FindIndex(Sources,Other=>Other.Id==this.Graph.SourceOf(Node.Id,Input));
        var Row=new Grid{ColumnSpacing=UiScale.Gap};
        Row.ColumnDefinitions.Add(new(){Width=new GridLength(UiScale.Size(72))});
        Row.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        Row.Children.Add(new TextBlock{Text=LabelOf(Input),Foreground=Ui.Brush("UiSub"),FontSize=UiScale.Small,VerticalAlignment=VerticalAlignment.Center});
        var Box=DccPaneParts.Choice($"{Node.Title}（{Node.Id}）の{LabelOf(Input)}",["つながない",..Sources.Select(static Other=>$"{Other.Title}（{Other.Id}）")],Chosen,Index=>{
            string? From=null;
            if(Index>0){From=Sources[Index-1].Id;}
            if(!this.TryConnect(Node.Id,Input,From)){this.DispatcherQueue.TryEnqueue(this.RebuildSide);}
        });
        Grid.SetColumn(Box,1);
        Row.Children.Add(Box);
        return Row;
    }

    private bool TryConnect(string To,string Input,string? From){
        var Done=false;
        this.Rearrange(()=>{
            this.Graph.Connect(To,Input,From);
            Done=true;
        });
        return Done;
    }

    private static string LabelOf(string Input){
        if(Input=="BaseColor"){return "色";}
        if(Input=="Emissive"){return "光";}
        if(Input=="Roughness"){return "粗さ";}
        if(Input=="Metallic"){return "金属らしさ";}
        if(Input=="Factor"){return "割合";}
        if(Input=="UV"){return "位置";}
        return Input;
    }

    private void AddPostSettings(){
        var Items=this.Side.Children;
        Items.Add(DccPaneParts.Pairs(
            this.Preset("シネマHDR",()=>this.Post=DccPostProcessRecipe.CreatePreset("cinematic")),
            this.Preset("サイバー",()=>this.Post=DccPostProcessRecipe.CreatePreset("cyber")),
            this.Preset("レトロCRT",()=>this.Post=DccPostProcessRecipe.CreatePreset("retro")),
            this.Preset("暖色幻想",()=>this.Post=DccPostProcessRecipe.CreatePreset("warm"))));
        void Add(string Label,double Min,double Max,double Value,Action<float> Change)=>Items.Add(DccPaneParts.Slider(Label,Min,Max,Value,Next=>this.Edit(()=>Change(Next))));
        Add("明るさ（EV）",-3,3,this.Post.ExposureEv,Value=>this.Post.ExposureEv=Value);
        Add("光のにじみ",0,1.5,this.Post.BloomIntensity,Value=>this.Post.BloomIntensity=Value);
        Add("周りの暗さ",0,1,this.Post.VignetteIntensity,Value=>this.Post.VignetteIntensity=Value);
        Add("端の色のずれ",0,1,this.Post.ChromaticAberration,Value=>this.Post.ChromaticAberration=Value);
        Add("走査線",0,1,this.Post.ScanlineIntensity,Value=>this.Post.ScanlineIntensity=Value);
        Add("色温度（右が暖かい）",-1,1,this.Post.ColorTemp,Value=>this.Post.ColorTemp=Value);
        Add("鮮やかさ",0,2,this.Post.Saturation,Value=>this.Post.Saturation=Value);
        Add("明暗の差",0.5,2,this.Post.Contrast,Value=>this.Post.Contrast=Value);
        Items.Add(DccPaneParts.Choice("明るい色の収め方",["映画のように収める","そのまま（古い式）","色を段に分ける"],(int)this.Post.TonemapMode,Index=>this.Edit(()=>this.Post.TonemapMode=(DccPostTonemapMode)Index)));
        Items.Add(DccPaneParts.Note("保存すると、シーンの PostProcessVolume に書きます。走査線と色の段は、Windows のゲームでだけ出ます。"));
    }

    /// <summary>ホイールで拡大、ドラッグで移動、ダブルクリックで全体の表示に戻す。</summary>
    private void WatchNodeGraph(){
        var Host=this.NodeGraphHost;
        Host.Background=Ui.Brush("UiVoid");
        OwnWheel.Mark(Host);
        ToolTipService.SetToolTip(Host,"ホイールで拡大、ドラッグで移動、ダブルクリックで全体を表示");
        Host.SizeChanged+=(_,_)=>this.RenderNodeGraph();
        Host.PointerWheelChanged+=(_,Args)=>{
            var Point=Args.GetCurrentPoint(Host);
            this.NodeView.ZoomAt((float)Point.Position.X,(float)Point.Position.Y,Point.Properties.MouseWheelDelta/120f);
            Args.Handled=true;
            this.RenderNodeGraph();
        };
        Host.PointerPressed+=(_,Args)=>{
            this.NodeDrag=Args.GetCurrentPoint(Host).Position;
            Host.CapturePointer(Args.Pointer);
        };
        Host.PointerMoved+=(_,Args)=>{
            if(this.NodeDrag is not{} From){return;}
            var To=Args.GetCurrentPoint(Host).Position;
            if(To==From){return;}
            this.NodeDrag=To;
            this.NodeView.Pan((float)(To.X-From.X),(float)(To.Y-From.Y));
            this.RenderNodeGraph();
        };
        Host.PointerReleased+=(_,Args)=>{
            this.NodeDrag=null;
            Host.ReleasePointerCapture(Args.Pointer);
        };
        Host.PointerCaptureLost+=(_,_)=>this.NodeDrag=null;
        Host.DoubleTapped+=(_,_)=>{
            this.NodeView.Reset();
            this.RenderNodeGraph();
        };
    }

    private void RenderNodeGraph(){
        const int CardWidth=146;
        const int CardHeight=72;
        const double MostPixels=4_000_000;
        var Nodes=this.Graph.Nodes;
        var Wide=this.NodeGraphHost.ActualWidth;
        var High=this.NodeGraphHost.ActualHeight;
        // まだ配置されていないときは、大きさが決まってから描き直す。
        if(Wide<1||High<1){return;}
        this.NodeView.Fit(Nodes.Max(static Node=>Node.X)+CardWidth+40,Nodes.Max(static Node=>Node.Y)+CardHeight+40,(float)Wide,(float)High);
        var Raster=Math.Min(this.XamlRoot?.RasterizationScale??1,Math.Sqrt(MostPixels/(Wide*High)));
        using var Bitmap=new SKBitmap(new SKImageInfo(Math.Max(1,(int)Math.Round(Wide*Raster)),Math.Max(1,(int)Math.Round(High*Raster)),SKColorType.Bgra8888,SKAlphaType.Premul));
        using var Canvas=new SKCanvas(Bitmap);
        Canvas.Clear(new SKColor(18,16,24));
        Canvas.Scale((float)Raster);
        Canvas.Translate(this.NodeView.X,this.NodeView.Y);
        Canvas.Scale(this.NodeView.Zoom);
        using var Wire=new SKPaint{Color=new SKColor(154,108,255,220),StrokeWidth=2.6f,IsAntialias=true,Style=SKPaintStyle.Stroke};
        var ById=Nodes.ToDictionary(static Node=>Node.Id,StringComparer.Ordinal);
        float PinOf(DccShaderNode Node,string Input){
            var Inputs=DccShaderGraphRecipe.InputsOf(Node.Kind);
            var Row=0;
            while(Row<Inputs.Count-1&&!string.Equals(Inputs[Row],Input,StringComparison.OrdinalIgnoreCase)){Row++;}
            return Node.Y+32+Row*11;
        }
        foreach(var Line in this.Graph.Connections){
            if(!ById.TryGetValue(Line.FromNodeId,out var From)||!ById.TryGetValue(Line.ToNodeId,out var To)){continue;}
            var (StartX,StartY,EndX,EndY)=(From.X+CardWidth,From.Y+34,To.X,PinOf(To,Line.ToInput));
            using var Builder=new SKPathBuilder();
            Builder.MoveTo(new SKPoint(StartX,StartY));
            Builder.CubicTo((StartX+EndX)*0.5f,StartY,(StartX+EndX)*0.5f,EndY,EndX,EndY);
            using var Path=Builder.Detach();
            Canvas.DrawPath(Path,Wire);
        }
        using var Fill=new SKPaint{IsAntialias=true};
        using var Edge=new SKPaint{Color=new SKColor(122,92,224),StrokeWidth=1.6f,IsAntialias=true,Style=SKPaintStyle.Stroke};
        using var TitleFont=StudioPage.MakeUiFont(13);
        using var SmallFont=StudioPage.MakeUiFont(10);
        foreach(var Node in Nodes){
            var Card=new SKRect(Node.X,Node.Y,Node.X+CardWidth,Node.Y+CardHeight);
            Fill.Color=new SKColor(30,27,42);
            Canvas.DrawRoundRect(Card,8,8,Fill);
            Fill.Color=new SKColor(72,48,140);
            Canvas.DrawRoundRect(new SKRect(Node.X,Node.Y,Node.X+CardWidth,Node.Y+24),8,8,Fill);
            Canvas.DrawRoundRect(Card,8,8,Edge);
            Fill.Color=SKColors.White;
            Canvas.DrawText(Node.Title,Node.X+10,Node.Y+16,SKTextAlign.Left,TitleFont,Fill);
            Canvas.DrawText(Node.Id,Node.X+CardWidth-10,Node.Y+CardHeight-8,SKTextAlign.Right,SmallFont,Fill);
            foreach(var Input in DccShaderGraphRecipe.InputsOf(Node.Kind)){
                var Y=PinOf(Node,Input);
                Fill.Color=new SKColor(190,184,214);
                Canvas.DrawText(LabelOf(Input),Node.X+10,Y+4,SKTextAlign.Left,SmallFont,Fill);
                Fill.Color=new SKColor(96,214,255);
                Canvas.DrawCircle(Node.X,Y,4f,Fill);
            }
            if(Node.Kind!=DccShaderNodeKind.MasterOutput){Canvas.DrawCircle(Node.X+CardWidth,Node.Y+34,4.5f,Fill);}
        }
        Canvas.Flush();
        this.NodeGraphImage.Source=StudioPage.ToBitmap(Bitmap);
    }
}
