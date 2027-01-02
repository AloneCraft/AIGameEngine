using AIGameEngine.Contracts;
using System.Numerics;
using AIGameEngine.Authoring.Dcc;
using SkiaSharp;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

internal sealed partial class DccMaterialPane{
    private static (DccMaskSource Mask,string Label)[] Masks=>[
        (DccMaskSource.Uniform,T("全体","Whole","Todo","整体","전체")),(DccMaskSource.Curvature,T("角（出っ張り）","Edges (convex)","Aristas (salientes)","棱角（凸起）","모서리(돌출)")),(DccMaskSource.AmbientOcclusion,T("くぼみ","Crevices","Huecos","凹陷","오목한 곳")),(DccMaskSource.UpNormal,T("上を向いた面","Upward faces","Caras hacia arriba","朝上的面","위를 향한 면"))
    ];
    private static (int Steps,string Label)[] Toons=>[(0,T("影: なめらか","Shade: smooth","Sombra: suave","阴影：平滑","음영: 부드럽게")),(2,T("影: トゥーン 2 段","Shade: toon, 2 steps","Sombra: toon, 2 tonos","阴影：卡通 2 阶","음영: 툰 2단")),(3,T("影: トゥーン 3 段","Shade: toon, 3 steps","Sombra: toon, 3 tonos","阴影：卡通 3 阶","음영: 툰 3단"))];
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
        Items.Add(DccPaneParts.Choice(T("影の塗り分け","Shading steps","Tonos de sombra","阴影分阶","음영 단계"),[..Toons.Select(static Toon=>Toon.Label)],Array.FindIndex(Toons,Toon=>Toon.Steps==this.Layers.ToonSteps),Index=>this.Edit(()=>this.Layers.ToonSteps=Toons[Index].Steps)));
        Items.Add(Ui.Button("plus",T("層を足す","Add layer","Añadir capa","添加层","레이어 추가"),()=>this.Rearrange(()=>this.Layers.Layers.Add(new(
            T($"層 {this.Layers.Layers.Count+1}",$"Layer {this.Layers.Layers.Count+1}",$"Capa {this.Layers.Layers.Count+1}",$"图层 {this.Layers.Layers.Count+1}",$"레이어 {this.Layers.Layers.Count+1}"),new Vector3(0.68f,0.34f,0.82f),Roughness:0.45f,Metallic:0f,Vector3.Zero,DccMaskSource.Uniform,Opacity:0.5f)))));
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
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(Name,T("層の名前 ","Layer name ","Nombre de capa ","层名称 ","레이어 이름 ")+(Index+1));
        Name.TextChanged+=(_,_)=>Change(Old=>Old with{Name=Name.Text});
        Head.Children.Add(Name);
        void Tool(string Icon,string Label,Action Work){
            var Made=Ui.IconButton(Icon,$"{Layer.Name}: {Label}",()=>this.Rearrange(Work));
            Head.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
            Grid.SetColumn(Made,Head.ColumnDefinitions.Count-1);
            Head.Children.Add(Made);
        }
        if(Index<List.Count-1){Tool("sort",T("上へ","Move up","Subir","上移","위로"),()=>(List[Index],List[Index+1])=(List[Index+1],List[Index]));}
        if(List.Count>1){Tool("trash",T("消す","Delete","Borrar","删除","삭제"),()=>List.RemoveAt(Index));}
        Box.Children.Add(Head);
        Box.Children.Add(DccPaneParts.Color(T("色","Color","Color","颜色","색"),HexOf(Layer.BaseLinearColor),this.Notify,Hex=>Change(Old=>Old with{BaseLinearColor=LinearOf(Hex)})));
        Box.Children.Add(DccPaneParts.Slider(T("粗さ","Roughness","Rugosidad","粗糙度","거칠기"),0,1,Layer.Roughness,Value=>Change(Old=>Old with{Roughness=Value})));
        Box.Children.Add(DccPaneParts.Slider(T("金属らしさ","Metallic","Metalicidad","金属度","금속성"),0,1,Layer.Metallic,Value=>Change(Old=>Old with{Metallic=Value})));
        //光る色は、いちばん強い成分を強さ、残りを色として分けて見せる
        var Strength=MathF.Max(Layer.EmissiveLinear.X,MathF.Max(Layer.EmissiveLinear.Y,Layer.EmissiveLinear.Z));
        var Tint=Vector3.One;
        if(Strength>0f){Tint=Layer.EmissiveLinear/Strength;}
        Box.Children.Add(DccPaneParts.Color(T("光る色","Emissive color","Color emisivo","发光颜色","발광 색"),HexOf(Tint),this.Notify,Hex=>{
            Tint=LinearOf(Hex);
            Change(Old=>Old with{EmissiveLinear=Tint*Strength});
        }));
        Box.Children.Add(DccPaneParts.Slider(T("光る強さ","Emissive strength","Intensidad emisiva","发光强度","발광 세기"),0,50,0.1,Strength,Value=>{
            Strength=Value;
            Change(Old=>Old with{EmissiveLinear=Tint*Strength});
        }));
        if(Index==0){return Box;}
        Box.Children.Add(DccPaneParts.Choice(T("重ねる場所","Mask","Dónde aplicar","叠加位置","적용 위치"),[..Masks.Select(static Entry=>Entry.Label)],Array.FindIndex(Masks,Entry=>Entry.Mask==Layer.MaskSource),Chosen=>Change(Old=>Old with{MaskSource=Masks[Chosen].Mask})));
        Box.Children.Add(DccPaneParts.Slider(T("濃さ","Opacity","Opacidad","浓度","농도"),0,1,Layer.Opacity,Value=>Change(Old=>Old with{Opacity=Value})));
        return Box;
    }

    private void AddNodeSettings(){
        var Items=this.Side.Children;
        Items.Add(DccPaneParts.Pairs(
            this.Preset(T("ホログラム","Hologram","Holograma","全息","홀로그램"),()=>this.Graph=DccShaderGraphRecipe.CreatePreset("hologram")),
            this.Preset(T("溶岩マグマ","Lava","Lava","熔岩","용암"),()=>this.Graph=DccShaderGraphRecipe.CreatePreset("lava")),
            this.Preset(T("波紋水面","Rippled water","Agua con ondas","波纹水面","물결 수면"),()=>this.Graph=DccShaderGraphRecipe.CreatePreset("water")),
            this.Preset(T("トゥーン石","Toon stone","Piedra toon","卡通石头","툰 돌"),()=>this.Graph=DccShaderGraphRecipe.CreatePreset("toon"))));
        Items.Add(DccPaneParts.Slider(T("見本の時刻（秒）","Preview time (s)","Tiempo de muestra (s)","预览时间（秒）","미리보기 시각(초)"),0,10,this.PreviewSeconds,Value=>{this.PreviewSeconds=Value;this.RenderSoon();}));
        Items.Add(DccPaneParts.Slider(T("光の倍率","Emissive boost","Refuerzo de emisión","发光倍率","발광 배율"),0,10,this.Graph.EmissiveBoost,Value=>this.Edit(()=>this.Graph.EmissiveBoost=Value)));
        Items.Add(DccPaneParts.Slider(T("粗さ","Roughness","Rugosidad","粗糙度","거칠기"),0.02,1,this.Graph.BaseRoughness,Value=>this.Edit(()=>this.Graph.BaseRoughness=Value)));
        Items.Add(DccPaneParts.Slider(T("金属らしさ","Metallic","Metalicidad","金属度","금속성"),0,1,this.Graph.BaseMetallic,Value=>this.Edit(()=>this.Graph.BaseMetallic=Value)));
        var Add=Ui.Button("plus",T("ノードを足す","Add node","Añadir nodo","添加节点","노드 추가"));
        Add.Click+=(_,_)=>{
            var Panel=new StackPanel{Spacing=UiScale.Gap};
            var Popup=Ui.Flyout(Panel);
            foreach(var Kind in Addable){
                Panel.Children.Add(Ui.Button("flow",DccShaderGraphRecipe.NameOf(Kind),()=>{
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
        Head.Children.Add(Ui.Line("flow",DccShaderGraphRecipe.DisplayTitle(Node),Node.Id));
        if(Node.Kind!=DccShaderNodeKind.MasterOutput){
            var Remove=Ui.IconButton("trash",T($"{DccShaderGraphRecipe.DisplayTitle(Node)}（{Node.Id}）を消す",$"Delete {DccShaderGraphRecipe.DisplayTitle(Node)} ({Node.Id})",$"Borrar {DccShaderGraphRecipe.DisplayTitle(Node)} ({Node.Id})",$"删除 {DccShaderGraphRecipe.DisplayTitle(Node)}（{Node.Id}）",$"{DccShaderGraphRecipe.DisplayTitle(Node)}({Node.Id}) 삭제"),()=>this.Rearrange(()=>this.Graph.RemoveNode(Node.Id)));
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
                First(T("色","Color","Color","颜色","색"));
                break;
            case DccShaderNodeKind.TimeScroll:
                A(T("横へ流れる速さ","Horizontal scroll speed","Velocidad horizontal","横向流动速度","가로 흐름 속도"),-2,2);
                B(T("縦へ流れる速さ","Vertical scroll speed","Velocidad vertical","纵向流动速度","세로 흐름 속도"),-2,2);
                break;
            case DccShaderNodeKind.SimplexNoise:
                A(T("細かさ","Scale","Detalle","细密度","세밀도"),0.2,30);
                Box.Children.Add(DccPaneParts.Check(T("細かい模様も重ねる","Add fine detail","Añadir detalle fino","叠加细纹理","미세 무늬 겹치기"),Node.ParamB>=2f,Value=>this.Edit(()=>{
                    Node.ParamB=1f;
                    if(Value){Node.ParamB=2f;}
                })));
                break;
            case DccShaderNodeKind.Fresnel:
                First(T("色","Color","Color","颜色","색"));
                A(T("縁の細さ","Rim thinness","Finura del borde","边缘细度","가장자리 얇기"),0.2,8);
                B(T("強さ","Strength","Intensidad","强度","세기"),0,10);
                break;
            case DccShaderNodeKind.GradientRamp:
                First(T("0 の色","Color at 0","Color en 0","0 处颜色","0의 색"));
                Second(T("1 の色","Color at 1","Color en 1","1 处颜色","1의 색"));
                break;
            case DccShaderNodeKind.Multiply:
                if(Free("A")){First(T("A の色","Color A","Color A","A 的颜色","A 색"));}
                if(Free("B")){A(T("B の数","Value B","Valor B","B 的数值","B 값"),0,10);}
                break;
            case DccShaderNodeKind.Add:
                if(Free("A")){First(T("A の色","Color A","Color A","A 的颜色","A 색"));}
                if(Free("B")){Second(T("B の色","Color B","Color B","B 的颜色","B 색"));}
                break;
            case DccShaderNodeKind.Lerp:
                if(Free("A")){First(T("A の色","Color A","Color A","A 的颜色","A 색"));}
                if(Free("B")){Second(T("B の色","Color B","Color B","B 的颜色","B 색"));}
                if(Free("Factor")){A(T("混ぜる割合","Blend factor","Proporción de mezcla","混合比例","혼합 비율"),0,1);}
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
        var Box=DccPaneParts.Choice(T($"{DccShaderGraphRecipe.DisplayTitle(Node)}（{Node.Id}）の{LabelOf(Input)}",$"{DccShaderGraphRecipe.DisplayTitle(Node)} ({Node.Id}): {LabelOf(Input)}",$"{DccShaderGraphRecipe.DisplayTitle(Node)} ({Node.Id}): {LabelOf(Input)}",$"{DccShaderGraphRecipe.DisplayTitle(Node)}（{Node.Id}）的{LabelOf(Input)}",$"{DccShaderGraphRecipe.DisplayTitle(Node)}({Node.Id})의 {LabelOf(Input)}"),[T("つながない","Not connected","Sin conectar","不连接","연결 안 함"),..Sources.Select(static Other=>T($"{Other.Title}（{Other.Id}）",$"{Other.Title} ({Other.Id})",$"{Other.Title} ({Other.Id})",$"{Other.Title}（{Other.Id}）",$"{Other.Title}({Other.Id})"))],Chosen,Index=>{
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
        if(UiText.ApiNames){return Input;}
        if(Input=="BaseColor"){return T("色","Color","Color","颜色","색");}
        if(Input=="Emissive"){return T("光","Emissive","Emisión","发光","발광");}
        if(Input=="Roughness"){return T("粗さ","Roughness","Rugosidad","粗糙度","거칠기");}
        if(Input=="Metallic"){return T("金属らしさ","Metallic","Metalicidad","金属度","금속성");}
        if(Input=="Factor"){return T("割合","Factor","Factor","比例","비율");}
        if(Input=="UV"){return T("位置","UV","UV","位置","위치");}
        return Input;
    }

    private void AddPostSettings(){
        var Items=this.Side.Children;
        Items.Add(DccPaneParts.Pairs(
            this.Preset(T("シネマHDR","Cinema HDR","Cine HDR","电影 HDR","시네마 HDR"),()=>this.Post=DccPostProcessRecipe.CreatePreset("cinematic")),
            this.Preset(T("サイバー","Cyber","Ciber","赛博","사이버"),()=>this.Post=DccPostProcessRecipe.CreatePreset("cyber")),
            this.Preset(T("レトロCRT","Retro CRT","CRT retro","复古 CRT","레트로 CRT"),()=>this.Post=DccPostProcessRecipe.CreatePreset("retro")),
            this.Preset(T("暖色幻想","Warm fantasy","Fantasía cálida","暖色幻想","따뜻한 환상"),()=>this.Post=DccPostProcessRecipe.CreatePreset("warm"))));
        void Add(string Label,double Min,double Max,double Value,Action<float> Change)=>Items.Add(DccPaneParts.Slider(Label,Min,Max,Value,Next=>this.Edit(()=>Change(Next))));
        Add(T("明るさ（EV）","Exposure (EV)","Exposición (EV)","亮度（EV）","밝기(EV)"),-3,3,this.Post.ExposureEv,Value=>this.Post.ExposureEv=Value);
        Add(T("光のにじみ","Bloom","Resplandor","光晕","블룸"),0,1.5,this.Post.BloomIntensity,Value=>this.Post.BloomIntensity=Value);
        Add(T("周りの暗さ","Vignette","Viñeta","暗角","비네트"),0,1,this.Post.VignetteIntensity,Value=>this.Post.VignetteIntensity=Value);
        Add(T("端の色のずれ","Chromatic aberration","Aberración cromática","色差","색수차"),0,1,this.Post.ChromaticAberration,Value=>this.Post.ChromaticAberration=Value);
        Add(T("走査線","Scanlines","Líneas de barrido","扫描线","스캔라인"),0,1,this.Post.ScanlineIntensity,Value=>this.Post.ScanlineIntensity=Value);
        Add(T("色温度（右が暖かい）","Color temperature (right is warmer)","Temperatura de color (derecha: cálida)","色温（右侧偏暖）","색온도(오른쪽이 따뜻함)"),-1,1,this.Post.ColorTemp,Value=>this.Post.ColorTemp=Value);
        Add(T("鮮やかさ","Saturation","Saturación","饱和度","채도"),0,2,this.Post.Saturation,Value=>this.Post.Saturation=Value);
        Add(T("明暗の差","Contrast","Contraste","对比度","대비"),0.5,2,this.Post.Contrast,Value=>this.Post.Contrast=Value);
        Items.Add(DccPaneParts.Choice(T("明るい色の収め方","Tone mapping","Mapeo de tonos","色调映射","톤 매핑"),[T("映画のように収める","Filmic","Cinematográfico","电影式","영화식"),T("そのまま（古い式）","As is (old formula)","Sin cambios (fórmula antigua)","原样（旧公式）","그대로(구식)"),T("色を段に分ける","Posterize","Posterizar","色阶分层","색 단계 나누기")],(int)this.Post.TonemapMode,Index=>this.Edit(()=>this.Post.TonemapMode=(DccPostTonemapMode)Index)));
        Items.Add(DccPaneParts.Note(T("保存すると、シーンの PostProcessVolume に書きます。走査線と色の段は、Windows のゲームでだけ出ます。","Saving writes to the scene's PostProcessVolume. Scanlines and posterizing appear only in Windows games.","Al guardar se escribe en el PostProcessVolume de la escena. Las líneas de barrido y la posterización solo se ven en juegos de Windows.","保存时写入场景的 PostProcessVolume。扫描线和色阶只在 Windows 游戏中显示。","저장하면 씬의 PostProcessVolume에 씁니다. 스캔라인과 색 단계는 Windows 게임에서만 표시됩니다.")));
    }

    /// <summary>ホイールで拡大、ドラッグで移動、ダブルクリックで全体の表示に戻す。</summary>
    private void WatchNodeGraph(){
        var Host=this.NodeGraphHost;
        Host.Background=Ui.Brush("UiVoid");
        OwnWheel.Mark(Host);
        ToolTipService.SetToolTip(Host,T("ホイールで拡大、ドラッグで移動、ダブルクリックで全体を表示","Wheel to zoom, drag to pan, double-click to fit","Rueda: zoom; arrastrar: mover; doble clic: ver todo","滚轮缩放，拖动平移，双击显示全部","휠로 확대, 드래그로 이동, 더블클릭으로 전체 보기"));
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
            Canvas.DrawText(DccShaderGraphRecipe.DisplayTitle(Node),Node.X+10,Node.Y+16,SKTextAlign.Left,TitleFont,Fill);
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
