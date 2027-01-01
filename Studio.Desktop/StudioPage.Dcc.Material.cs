using System.Numerics;
using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Xaml.Controls.Primitives;
using SkiaSharp;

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
        this.LayerBar=new("材質",GameDirectory,DccMaterialRecipe.Folder,DccMaterialRecipe.Suffix,"DccMaterial",Json=>this.Replace(()=>this.Layers=DccMaterialRecipe.ReadJson(Json)),()=>this.Replace(()=>this.Layers=NewLayers()),Notify);
        this.NodeBar=new("ノードの材質",GameDirectory,DccShaderGraphRecipe.Folder,DccShaderGraphRecipe.Suffix,"DccShader",Json=>this.Replace(()=>this.Graph=DccShaderGraphRecipe.ReadJson(Json)),()=>this.Replace(()=>this.Graph=DccShaderGraphRecipe.CreatePreset("hologram")),Notify);
        this.PostBar=new("画面の仕上げ",GameDirectory,DccPostProcessRecipe.Folder,DccPostProcessRecipe.Suffix,"DccPost",Json=>this.Replace(()=>this.Post=DccPostProcessRecipe.ReadJson(Json)),()=>this.Replace(()=>this.Post=DccPostProcessRecipe.CreatePreset("cinematic")),Notify);
        this.LayerTab=DccPaneParts.Toggle("layers","材質の層",()=>this.SetTabIndex(0));
        this.NodeTab=DccPaneParts.Toggle("flow","ノード図",()=>this.SetTabIndex(1));
        this.PostTab=DccPaneParts.Toggle("spark","画面の仕上げ",()=>this.SetTabIndex(2));
        this.CodeTab=DccPaneParts.Toggle("code","生成コード",()=>this.SetTabIndex(3));
        this.FinishTab=DccPaneParts.Toggle("film","仕上げを重ねて見る",this.RenderSoon);
        this.BackdropButton=Ui.Button("texture","背景: 標準",this.CycleBackdrop);
        this.ApplyButton=Ui.Button("material","保存して、選んだ物に当てる",()=>this.Save(Apply:true));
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
            Ui.PrimaryButton("save","Assets保存",()=>this.Save(Apply:false)),this.ApplyButton
        ],new Border{BorderBrush=Ui.Brush("UiHover"),BorderThickness=new Thickness(1),Child=this.PreviewHost},this.Side,300,this.SummaryText);
        this.SetTabIndex(0);
    }

    private static DccMaterialRecipe NewLayers()=>new(){
        Name="DccMaterial",
        Layers=[
            new("土台の金属",new Vector3(0.32f,0.34f,0.40f),Roughness:0.35f,Metallic:0.85f,Vector3.Zero,DccMaskSource.Uniform,Opacity:1.0f),
            new("角の摩耗",new Vector3(0.84f,0.78f,0.68f),Roughness:0.22f,Metallic:0.95f,Vector3.Zero,DccMaskSource.Curvature,Opacity:0.65f),
            new("上面の苔",new Vector3(0.20f,0.52f,0.24f),Roughness:0.85f,Metallic:0.0f,Vector3.Zero,DccMaskSource.UpNormal,Opacity:0.55f),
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
                var Where="シーンに書きました";
                if(!Placed){Where="シーンを開いていないので、まだ使われていません";}
                this.Tell($"保存しました · {Saved.RelativePath}。{Where}");
                return;
            }
            if(this.Current==Subject.Nodes){
                this.Graph.Name=Name;
                var Saved=this.SaveNodes(this.Graph);
                Material=Saved.SidecarRelativePaths[0];
                this.Tell($"保存しました · {Saved.RelativePath}（ゲームで使うのは {Material}）");
                return;
            }
            this.Layers.Name=Name;
            Material=this.SaveLayers(this.Layers).RelativePath;
            this.Tell("保存しました · "+Material);
        });
        if(Done&&Apply&&Material.Length>0){DccRecipeBar.Attempt(this.Notify,()=>this.Tell(this.ApplyMaterial(Material)));}
    }

    private void Tell(string Text){
        this.SummaryText.Text=Text;
        this.Notify(Text);
    }

    private void CycleBackdrop(){
        this.Backdrop=(MaterialBackdrop)(((int)this.Backdrop+1)%3);
        var Name="標準";
        if(this.Backdrop==MaterialBackdrop.Checker){Name="市松";}
        else if(this.Backdrop==MaterialBackdrop.Dark){Name="暗い単色";}
        Ui.SetLabel(this.BackdropButton,"背景: "+Name);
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
            this.SummaryText.Text="ゲームが使う計算です。値だけを変えても、この文字は変わりません。";
            return;
        }
        if(this.Current==Subject.Nodes){this.RenderNodeGraph();}
        this.RenderSphere(Most);
        if(this.Current==Subject.Nodes){this.SummaryText.Text=$"ノード {this.Graph.Nodes.Count} 個 · つながり {this.Graph.Connections.Count} 本";}
        else if(this.Current==Subject.Post){this.SummaryText.Text="見本は近い見た目です。明るい所のにじみの広がりと、端の色のずれは、ゲームの画面で確かめてください。";}
        else{this.SummaryText.Text=$"層 {this.Layers.Layers.Count} 枚 · 「角」と「くぼみ」は、ゲームでは形の曲がりで決まり、平らな面どうしの角には出ません";}
    });

    private string BuildCode(){
        if(this.Current==Subject.Nodes){return DccShaderGraphCompiler.BuildSurface(this.Graph).Code;}
        if(this.Current==Subject.Post){return DccPostProcessCompiler.BuildScreen(this.Post)?.Code??"// 標準の仕上げだけで表せるので、計算は書き出しません。";}
        if(this.Layers.Layers.Count==1&&this.Layers.Layers[0].MaskSource==DccMaskSource.Uniform){return "// 層が 1 枚だけなので、計算は書き出しません。材質の項目だけで表します。";}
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
