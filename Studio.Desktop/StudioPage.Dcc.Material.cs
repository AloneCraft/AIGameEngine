using System.Numerics;
using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Xaml.Controls.Primitives;
using SkiaSharp;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>
/// 材質と画面の仕上げの画面。層を重ねる材質、ノードの材質、画面の仕上げを、それぞれ別の編集データとして持つ。
/// 保存するのは、いつも今見ている物になる。
/// </summary>
internal sealed partial class DccMaterialPane:UserControl{
    private enum Subject{Layers,Nodes,Post}
    /// <summary>動かしている間の、球の絵の画素数の上限。1 枚が 0.1 秒を超えないようにする。</summary>
    private const double MovingPixels=1_000_000;
    private const double MostPixels=6_000_000;
    private readonly Action<string> Notify;
    private readonly Func<DccMaterialRecipe,DccSavedAssetResult> SaveLayers;
    private readonly Func<DccShaderGraphRecipe,DccSavedAssetResult> SaveNodes;
    private readonly Func<DccPostProcessRecipe,(DccSavedAssetResult Saved,bool Placed)> SavePost;
    private readonly Func<string,string> ApplyMaterial;
    private readonly DccRecipeBar LayerBar,NodeBar,PostBar;
    private readonly ToggleButton LayerTab,NodeTab,PostTab,CodeTab,FinishTab;
    private readonly Button BackdropButton,ApplyButton;
    private readonly Grid PreviewHost=new();
    private readonly Image SphereImage=new(){Stretch=Stretch.Fill};
    private readonly Image NodeGraphImage=new(){Stretch=Stretch.Fill};
    private readonly Border NodeGraphHost=new();
    private readonly GraphView NodeView=new();
    private Windows.Foundation.Point?NodeDrag;
    private readonly TextBox CodeBox=new(){IsReadOnly=true,AcceptsReturn=true,TextWrapping=TextWrapping.NoWrap};
    private readonly StackPanel Side=new(){Spacing=UiScale.Gap};
    private readonly TextBlock SummaryText=new(){Foreground=Ui.Brush("UiSub"),TextWrapping=TextWrapping.Wrap};
    private DccMaterialRecipe Layers=NewLayers();
    private DccShaderGraphRecipe Graph=DccShaderGraphRecipe.CreatePreset("hologram");
    private DccPostProcessRecipe Post=DccPostProcessRecipe.CreatePreset("cinematic");
    private MaterialBackdrop Backdrop=MaterialBackdrop.Studio;
    private byte[] SpherePixels=[];
    private Subject Current=Subject.Layers;
    /// <summary>画面の仕上げの見本に映す材質。最後に見ていた方。</summary>
    private Subject Surface=Subject.Layers;
    private bool ShowsCode;
    private bool Waiting;
    /// <summary>手が止まったら、画面の画素数で描き直す。</summary>
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer Settled;
    private float PreviewSeconds=0.6f;

    internal DccMaterialPane(
        Action<string> Notify,
        Func<string> GameDirectory,
        Func<DccMaterialRecipe,DccSavedAssetResult> SaveLayers,
        Func<DccShaderGraphRecipe,DccSavedAssetResult> SaveNodes,
        Func<DccPostProcessRecipe,(DccSavedAssetResult Saved,bool Placed)> SavePost,
        Func<string,string> ApplyMaterial){
        this.Notify=Notify;
        this.SaveLayers=SaveLayers;
        this.SaveNodes=SaveNodes;
        this.SavePost=SavePost;
        this.ApplyMaterial=ApplyMaterial;
        this.LayerBar=new(T("材質","Material","Material","材质","재질"),GameDirectory,DccMaterialRecipe.Folder,DccMaterialRecipe.Suffix,"DccMaterial",Json=>this.Replace(()=>this.Layers=DccMaterialRecipe.ReadJson(Json)),()=>this.Replace(()=>this.Layers=NewLayers()),Notify);
        this.NodeBar=new(T("ノードの材質","Node material","Material de nodos","节点材质","노드 재질"),GameDirectory,DccShaderGraphRecipe.Folder,DccShaderGraphRecipe.Suffix,"DccShader",Json=>this.Replace(()=>this.Graph=DccShaderGraphRecipe.ReadJson(Json)),()=>this.Replace(()=>this.Graph=DccShaderGraphRecipe.CreatePreset("hologram")),Notify);
        this.PostBar=new(T("画面の仕上げ","Screen finish","Acabado de pantalla","画面后期","화면 마무리"),GameDirectory,DccPostProcessRecipe.Folder,DccPostProcessRecipe.Suffix,"DccPost",Json=>this.Replace(()=>this.Post=DccPostProcessRecipe.ReadJson(Json)),()=>this.Replace(()=>this.Post=DccPostProcessRecipe.CreatePreset("cinematic")),Notify);
        this.LayerTab=DccPaneParts.Toggle("layers",T("材質の層","Material layers","Capas","材质层","재질 층"),()=>this.SetTabIndex(0));
        this.NodeTab=DccPaneParts.Toggle("flow",T("ノード図","Node graph","Nodos","节点图","노드 그래프"),()=>this.SetTabIndex(1));
        this.PostTab=DccPaneParts.Toggle("spark",T("画面の仕上げ","Screen finish","Acabado","画面后期","화면 마무리"),()=>this.SetTabIndex(2));
        this.CodeTab=DccPaneParts.Toggle("code",T("生成コード","Generated code","Código generado","生成代码","생성 코드"),()=>this.SetTabIndex(3));
        this.FinishTab=DccPaneParts.Toggle("film",T("仕上げを重ねて見る","Preview with finish","Ver con acabado","叠加后期查看","마무리 겹쳐 보기"),this.RenderSoon);
        this.BackdropButton=Ui.Button("texture",T("背景: 標準","Backdrop: standard","Fondo: estándar","背景：标准","배경: 표준"),this.CycleBackdrop);
        this.ApplyButton=Ui.Button("material",T("保存して、選んだ物に当てる","Save & apply to selection","Guardar y aplicar","保存并应用到所选","저장하고 선택에 적용"),()=>this.Save(Apply:true));
        this.PreviewHost.Background=Ui.Brush("UiVoid");
        this.PreviewHost.RowDefinitions.Add(new());
        this.PreviewHost.RowDefinitions.Add(new());
        this.NodeGraphHost.Child=this.NodeGraphImage;
        this.PreviewHost.Children.Add(this.NodeGraphHost);
        this.WatchNodeGraph();
        this.PreviewHost.Children.Add(this.SphereImage);
        this.PreviewHost.Children.Add(this.CodeBox);
        Grid.SetRow(this.SphereImage,1);
        Grid.SetRowSpan(this.CodeBox,2);
        // 表示する大きさで描く。小さく描いて引き伸ばすと、球の縁が階段状になる。
        this.Settled=this.DispatcherQueue.CreateTimer();
        this.Settled.Interval=TimeSpan.FromMilliseconds(180);
        this.Settled.IsRepeating=false;
        this.Settled.Tick+=(_,_)=>DccRecipeBar.Attempt(Notify,()=>this.RenderSphere(MostPixels));
        this.PreviewHost.SizeChanged+=(_,_)=>this.RenderSoon();
        this.Content=DccPaneParts.Layout([
            this.LayerTab,this.NodeTab,this.PostTab,this.CodeTab,this.FinishTab,this.BackdropButton,
            Ui.PrimaryButton("save",T("Assets保存","Save to Assets","Guardar en Assets","保存到 Assets","Assets 저장"),()=>this.Save(Apply:false)),this.ApplyButton
        ],new Border{BorderBrush=Ui.Brush("UiHover"),BorderThickness=new Thickness(1),Child=this.PreviewHost},this.Side,300,this.SummaryText);
        this.SetTabIndex(0);
    }

    private static DccMaterialRecipe NewLayers()=>new(){
        Name="DccMaterial",
        Layers=[
            new(T("土台の金属","Base metal","Metal base","基底金属","바탕 금속"),new Vector3(0.32f,0.34f,0.40f),Roughness:0.35f,Metallic:0.85f,Vector3.Zero,DccMaskSource.Uniform,Opacity:1.0f),
            new(T("角の摩耗","Edge wear","Desgaste de bordes","边角磨损","모서리 마모"),new Vector3(0.84f,0.78f,0.68f),Roughness:0.22f,Metallic:0.95f,Vector3.Zero,DccMaskSource.Curvature,Opacity:0.65f),
            new(T("上面の苔","Moss on top","Musgo superior","顶面青苔","윗면 이끼"),new Vector3(0.20f,0.52f,0.24f),Roughness:0.85f,Metallic:0.0f,Vector3.Zero,DccMaskSource.UpNormal,Opacity:0.55f),
        ]
    };

    private DccRecipeBar Bar{get{
        if(this.Current==Subject.Nodes){return this.NodeBar;}
        if(this.Current==Subject.Post){return this.PostBar;}
        return this.LayerBar;
    }}

    /// <param name="Index">0 は層、1 はノード図、2 は画面の仕上げ、3 は今見ている物の計算。</param>
    internal void SetTabIndex(int Index){
        this.ShowsCode=Index==3;
        if(Index==0){this.Current=this.Surface=Subject.Layers;}
        else if(Index==1){this.Current=this.Surface=Subject.Nodes;}
        else if(Index==2){this.Current=Subject.Post;}
        this.LayerTab.IsChecked=!this.ShowsCode&&this.Current==Subject.Layers;
        this.NodeTab.IsChecked=!this.ShowsCode&&this.Current==Subject.Nodes;
        this.PostTab.IsChecked=!this.ShowsCode&&this.Current==Subject.Post;
        this.CodeTab.IsChecked=this.ShowsCode;
        this.FinishTab.Visibility=Shown(this.Current!=Subject.Post);
        this.ApplyButton.Visibility=Shown(this.Current!=Subject.Post);
        var HasGraph=!this.ShowsCode&&this.Current==Subject.Nodes;
        this.NodeGraphHost.Visibility=Shown(HasGraph);
        this.SphereImage.Visibility=Shown(!this.ShowsCode);
        this.CodeBox.Visibility=Shown(this.ShowsCode);
        this.PreviewHost.RowDefinitions[0].Height=new GridLength(0);
        if(HasGraph){this.PreviewHost.RowDefinitions[0].Height=new GridLength(1,GridUnitType.Star);}
        this.RebuildSide();
        this.Render();
    }

    private static Visibility Shown(bool Value){
        if(Value){return Visibility.Visible;}
        return Visibility.Collapsed;
    }

    /// <summary>編集データを取り替えて、画面を作り直す。読めなければ、元のデータが残る。</summary>
    private void Replace(Action Change){
        Change();
        this.NodeView.Reset();
        this.RebuildSide();
        this.Render();
    }

    /// <summary>値を 1 つ変える。</summary>
    private void Edit(Action Work){
        Work();
        this.Bar.MarkChanged();
        this.RenderSoon();
    }

    /// <summary>層やノードの数、つながりを変える。右の一覧も作り直す。</summary>
    private void Rearrange(Action Work)=>DccRecipeBar.Attempt(this.Notify,()=>{
        Work();
        this.Bar.MarkChanged();
        this.Render();
        //一覧の中の部品が処理している最中なので、作り直しは後に回す
        this.DispatcherQueue.TryEnqueue(this.RebuildSide);
    });

    private void Save(bool Apply){
        var Material="";
        var Done=this.Bar.Save(Name=>{
            if(this.Current==Subject.Post){
                this.Post.Name=Name;
                var (Saved,Placed)=this.SavePost(this.Post);
                var Where=T("シーンに書きました","Written to the scene","Escrito en la escena","已写入场景","씬에 기록했습니다");
                if(!Placed){Where=T("シーンを開いていないので、まだ使われていません","No scene is open, so not used yet","Sin escena abierta; aún no se usa","未打开场景，尚未使用","씬을 열지 않아 아직 사용되지 않습니다");}
                this.Tell(T($"保存しました · {Saved.RelativePath}。{Where}",$"Saved · {Saved.RelativePath}. {Where}",$"Guardado · {Saved.RelativePath}. {Where}",$"已保存 · {Saved.RelativePath}。{Where}",$"저장했습니다 · {Saved.RelativePath}. {Where}"));
                return;
            }
            if(this.Current==Subject.Nodes){
                this.Graph.Name=Name;
                var Saved=this.SaveNodes(this.Graph);
                Material=Saved.SidecarRelativePaths[0];
                this.Tell(T($"保存しました · {Saved.RelativePath}（ゲームで使うのは {Material}）",$"Saved · {Saved.RelativePath} (the game uses {Material})",$"Guardado · {Saved.RelativePath} (el juego usa {Material})",$"已保存 · {Saved.RelativePath}（游戏使用 {Material}）",$"저장했습니다 · {Saved.RelativePath} (게임에서 쓰는 것은 {Material})"));
                return;
            }
            this.Layers.Name=Name;
            Material=this.SaveLayers(this.Layers).RelativePath;
            this.Tell(T("保存しました · ","Saved · ","Guardado · ","已保存 · ","저장했습니다 · ")+Material);
        });
        if(Done&&Apply&&Material.Length>0){DccRecipeBar.Attempt(this.Notify,()=>this.Tell(this.ApplyMaterial(Material)));}
    }

    private void Tell(string Text){
        this.SummaryText.Text=Text;
        this.Notify(Text);
    }

    private void CycleBackdrop(){
        this.Backdrop=(MaterialBackdrop)(((int)this.Backdrop+1)%3);
        var Name=T("標準","standard","estándar","标准","표준");
        if(this.Backdrop==MaterialBackdrop.Checker){Name=T("市松","checker","damero","棋盘格","체크무늬");}
        else if(this.Backdrop==MaterialBackdrop.Dark){Name=T("暗い単色","plain dark","oscuro liso","深色纯色","어두운 단색");}
        Ui.SetLabel(this.BackdropButton,T("背景: ","Backdrop: ","Fondo: ","背景：","배경: ")+Name);
        this.RenderSoon();
    }

    private void RenderSoon(){
        if(this.Waiting){return;}
        this.Waiting=this.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,()=>{
            this.Waiting=false;
            this.Render(MovingPixels);
        });
    }

    private void Render(double Most=MostPixels)=>DccRecipeBar.Attempt(this.Notify,()=>{
        if(this.ShowsCode){
            this.CodeBox.Text=this.BuildCode();
            this.SummaryText.Text=T("ゲームが使う計算です。値だけを変えても、この文字は変わりません。","This is the calculation the game uses. Changing only values does not change this text.","Este es el cálculo que usa el juego. Cambiar solo valores no cambia este texto.","这是游戏使用的计算。只改数值时此文本不变。","게임이 사용하는 계산입니다. 값만 바꿔서는 이 글자가 바뀌지 않습니다.");
            return;
        }
        if(this.Current==Subject.Nodes){this.RenderNodeGraph();}
        this.RenderSphere(Most);
        if(this.Current==Subject.Nodes){this.SummaryText.Text=T($"ノード {this.Graph.Nodes.Count} 個 · つながり {this.Graph.Connections.Count} 本",$"{this.Graph.Nodes.Count} nodes · {this.Graph.Connections.Count} connections",$"{this.Graph.Nodes.Count} nodos · {this.Graph.Connections.Count} conexiones",$"节点 {this.Graph.Nodes.Count} 个 · 连接 {this.Graph.Connections.Count} 条",$"노드 {this.Graph.Nodes.Count}개 · 연결 {this.Graph.Connections.Count}개");}
        else if(this.Current==Subject.Post){this.SummaryText.Text=T("見本は近い見た目です。明るい所のにじみの広がりと、端の色のずれは、ゲームの画面で確かめてください。","The preview is approximate. Check bloom spread and edge color shift in the game view.","La vista previa es aproximada. Comprueba el halo y la aberración de color en el juego.","预览仅为近似效果。泛光扩散和边缘色散请在游戏画面中确认。","미리보기는 비슷한 모양입니다. 밝은 곳의 번짐과 가장자리 색 어긋남은 게임 화면에서 확인하세요.");}
        else{this.SummaryText.Text=T($"層 {this.Layers.Layers.Count} 枚 · 「角」と「くぼみ」は、ゲームでは形の曲がりで決まり、平らな面どうしの角には出ません",$"{this.Layers.Layers.Count} layers · \"Edges\" and \"cavities\" follow mesh curvature in game and do not appear at edges between flat faces",$"{this.Layers.Layers.Count} capas · «Aristas» y «huecos» dependen de la curvatura en el juego y no aparecen entre caras planas",$"{this.Layers.Layers.Count} 层 · 游戏中“棱角”和“凹陷”由形状弯曲决定，平面之间的棱角不会出现",$"층 {this.Layers.Layers.Count}개 · \"모서리\"와 \"오목한 곳\"은 게임에서 형태의 굽음으로 정해지며 평면끼리의 모서리에는 나타나지 않습니다");}
    });

    private string BuildCode(){
        if(this.Current==Subject.Nodes){return DccShaderGraphCompiler.BuildSurface(this.Graph).Code;}
        if(this.Current==Subject.Post){return DccPostProcessCompiler.BuildScreen(this.Post)?.Code??T("// 標準の仕上げだけで表せるので、計算は書き出しません。","// The standard finish can express this, so no calculation is generated.","// El acabado estándar basta; no se genera cálculo.","// 仅用标准后期即可表现，不生成计算代码。","// 표준 마무리만으로 표현할 수 있어 계산은 만들지 않습니다.");}
        if(this.Layers.Layers.Count==1&&this.Layers.Layers[0].MaskSource==DccMaskSource.Uniform){return T("// 層が 1 枚だけなので、計算は書き出しません。材質の項目だけで表します。","// Only one layer, so no calculation is generated; material fields express it.","// Solo hay una capa; no se genera cálculo. Se expresa con las propiedades del material.","// 只有 1 层，不生成计算代码，仅用材质项目表现。","// 층이 하나뿐이라 계산은 만들지 않고 재질 항목만으로 표현합니다.");}
        return DccMaterialCompiler.BuildSurface(this.Layers).Code;
    }

    private void RenderSphere(double Most){
        this.Settled.Stop();
        if(this.ShowsCode){return;}
        var Scale=this.XamlRoot?.RasterizationScale??1;
        var Width=this.PreviewHost.ActualWidth*Scale;
        var Height=this.PreviewHost.ActualHeight*Scale;
        if(this.Current==Subject.Nodes){Height*=0.5;}
        // まだ配置されていないときは、仮の大きさで描く。
        if(Width<1||Height<1){(Width,Height)=(260,260);}
        var Shrink=Math.Min(1,Math.Sqrt(Most/(Width*Height)));
        if(Shrink<1&&Most<MostPixels){this.Settled.Start();}
        var (W,H)=(Math.Max(1,(int)Math.Round(Width*Shrink)),Math.Max(1,(int)Math.Round(Height*Shrink)));
        if(this.SpherePixels.Length!=W*H*4){this.SpherePixels=new byte[W*H*4];}
        Func<DccSurfaceSample,Vector2,DccEvaluatedSurface>? Nodes=null;
        if(this.Surface==Subject.Nodes){
            var Prepared=DccShaderGraphCompiler.Prepare(this.Graph);
            var Seconds=this.PreviewSeconds;
            Nodes=(Sample,Uv)=>Prepared(new DccShaderSample(Uv,Sample.WorldNormal,Vector3.UnitZ,Seconds));
        }
        Func<Vector3,Vector2,int,Vector3>? Finish=null;
        if(this.Current==Subject.Post||this.FinishTab.IsChecked==true){
            var Look=this.Post;
            Finish=(Linear,Uv,_)=>DccPostProcessCompiler.ApplyCpuPixel(Look,Linear,Uv.X,Uv.Y,(int)(Uv.Y*DccPostProcessCompiler.ScanlineRows),W/(float)H);
        }
        MaterialPreviewImage.Render(this.Layers,this.Backdrop,W,H,this.SpherePixels,Nodes,Finish);
        using var Bitmap=new SKBitmap(new SKImageInfo(W,H,SKColorType.Bgra8888,SKAlphaType.Premul));
        this.SpherePixels.CopyTo(Bitmap.GetPixelSpan());
        this.SphereImage.Source=StudioPage.ToBitmap(Bitmap);
    }
}
