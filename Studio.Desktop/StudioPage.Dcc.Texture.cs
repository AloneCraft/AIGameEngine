using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Xaml.Controls.Primitives;
using SkiaSharp;

namespace AIGameEngine.Studio;

/// <summary>継ぎ目のない画像と、9 分割の枠。色・法線・粗さの画像と、それを使う材質（枠なら画面の見た目）を書き出す。</summary>
internal sealed class DccTextureEditor:UserControl{
    private static readonly int[] Sizes=[32,64,128,256,512,1024];
    private readonly Action<string> Notify;
    private readonly Func<DccTextureStudioRecipe,DccGeneratedTextureSet,DccSavedAssetResult> SaveTexture;
    private readonly Func<string,string> ApplyMaterial;
    private readonly DccRecipeBar Bar;
    private readonly Image Preview=new(){Stretch=Stretch.Uniform};
    private readonly StackPanel Side=new(){Spacing=UiScale.Gap};
    private readonly TextBlock SummaryText=new(){Foreground=Ui.Brush("UiSub"),TextWrapping=TextWrapping.Wrap};
    private DccTextureStudioRecipe Recipe=DccTextureStudioRecipe.CreatePreset("stone");
    private bool Waiting;

    internal DccTextureEditor(Action<string> Notify,Func<string> GameDirectory,Func<DccTextureStudioRecipe,DccGeneratedTextureSet,DccSavedAssetResult> SaveTexture,Func<string,string> ApplyMaterial,Action OpenDots){
        this.Notify=Notify;
        this.SaveTexture=SaveTexture;
        this.ApplyMaterial=ApplyMaterial;
        this.Bar=new("画像",GameDirectory,DccTextureStudioRecipe.Folder,DccTextureStudioRecipe.Suffix,"DccTexture",Json=>this.Show(DccTextureStudioRecipe.ReadJson(Json)),()=>this.Show(DccTextureStudioRecipe.CreatePreset("stone")),Notify);
        ToggleButton Here=null!;
        Here=DccPaneParts.Toggle("layers","画像・法線・9-Slice",()=>Here.IsChecked=true);
        Here.IsChecked=true;
        this.Content=DccPaneParts.Layout([
            Ui.Button("palette","ドット絵",OpenDots),
            Here,
            Ui.PrimaryButton("save","Assets保存",()=>this.Save(Apply:false)),
            Ui.Button("material","保存して、選んだ物に当てる",()=>this.Save(Apply:true))
        ],new Border{Background=Ui.Brush("UiVoid"),BorderBrush=Ui.Brush("UiHover"),BorderThickness=new Thickness(1),Child=this.Preview},this.Side,250,this.SummaryText);
        DccPaneParts.RedrawWhenResized(this.Preview,this.RenderSoon);
        this.Show(this.Recipe);
    }

    private void Show(DccTextureStudioRecipe Next){
        this.Recipe=Next;
        this.RebuildSide();
        DccRecipeBar.Attempt(this.Notify,this.Render);
    }

    private void Edit(Action Work){
        Work();
        this.Bar.MarkChanged();
        this.RenderSoon();
    }

    private void RenderSoon(){
        if(this.Waiting){return;}
        this.Waiting=this.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,()=>{
            this.Waiting=false;
            DccRecipeBar.Attempt(this.Notify,this.Render);
        });
    }

    private void RebuildSide(){
        var Items=this.Side.Children;
        Items.Clear();
        Items.Add(this.Bar);
        Button Preset(string Label,string Key)=>Ui.Button("spark",Label,()=>{
            this.Show(DccTextureStudioRecipe.CreatePreset(Key));
            this.Bar.MarkChanged();
        });
        Items.Add(DccPaneParts.Pairs(Preset("石畳タイル","stone"),Preset("木目ボード","wood"),Preset("草原タイル","grass"),Preset("9-Slice UI枠","nineslice")));
        Items.Add(DccPaneParts.Color("明るい色",this.Recipe.PrimaryHex,this.Notify,Hex=>this.Edit(()=>this.Recipe.PrimaryHex=Hex)));
        Items.Add(DccPaneParts.Color("暗い色",this.Recipe.SecondaryHex,this.Notify,Hex=>this.Edit(()=>this.Recipe.SecondaryHex=Hex)));
        Items.Add(DccPaneParts.Choice("画像の大きさ",[..Sizes.Select(static Size=>$"{Size}×{Size} 画素")],Array.IndexOf(Sizes,this.Recipe.Resolution),Index=>this.Edit(()=>this.Recipe.Resolution=Sizes[Index])));
        Items.Add(DccPaneParts.Slider("凹凸の強さ",0,6,this.Recipe.NormalStrength,Value=>this.Edit(()=>this.Recipe.NormalStrength=Value)));
        Items.Add(DccPaneParts.Slider("粗さ",0.02,1,this.Recipe.BaseRoughness,Value=>this.Edit(()=>this.Recipe.BaseRoughness=Value)));
        if(this.Recipe.Kind==DccTextureKind.OrnateUiNineSlice){
            Items.Add(DccPaneParts.Slider("伸ばさない四隅の幅",4,28,1,this.Recipe.Slice,Value=>this.Edit(()=>this.Recipe.Slice=(int)MathF.Round(Value))));
            Items.Add(DccPaneParts.Note("枠は Assets/Ui の .cgeuitheme に書き出します。画面の見た目の base にこのファイルを書くと、メニューの枠になります。左は枠の絵、右は法線です。"));
        }else{
            Items.Add(DccPaneParts.Note("左は 2×2 に並べた絵、右は法線です。保存すると、色・法線・粗さの画像と、3 枚をまとめた材質を書き出します。"));
        }
    }

    private void Save(bool Apply){
        var Material="";
        var IsFrame=this.Recipe.Kind==DccTextureKind.OrnateUiNineSlice;
        if(Apply&&IsFrame){
            this.Notify("枠は画面に使う物なので、シーンの物には当てられません。「Assets保存」を使ってください。");
            return;
        }
        var Done=this.Bar.Save(Name=>{
            this.Recipe.Name=Name;
            var Saved=this.SaveTexture(this.Recipe,DccTextureStudioEngine.Generate(this.Recipe));
            Material=Saved.SidecarRelativePaths[^1];
            this.Tell($"保存しました · {Saved.RelativePath}（ゲームで使うのは {Material}）");
        });
        if(Done&&Apply){DccRecipeBar.Attempt(this.Notify,()=>this.Tell(this.ApplyMaterial(Material)));}
    }

    private void Tell(string Text){
        this.SummaryText.Text=Text;
        this.Notify(Text);
    }

    private void Render(){
        var Set=DccTextureStudioEngine.Generate(this.Recipe);
        const int Side=320;
        const int Between=16;
        using var Bitmap=DccPreview.Bitmap(this.Preview,Side*2+Between,Side);
        using var Canvas=DccPreview.Canvas(Bitmap,Side*2+Between);
        Canvas.Clear(SKColors.Transparent);
        //枠は 1 枚、タイルは継ぎ目が見えるように 2×2 で見せる
        var Times=2;
        if(this.Recipe.Kind==DccTextureKind.OrnateUiNineSlice){Times=1;}
        //広げるときは画素の境目を残し、縮めるときは間引かずにならす
        var Sampling=new SKSamplingOptions(SKFilterMode.Nearest);
        if(Set.Width*Times>Bitmap.Height){Sampling=new SKSamplingOptions(SKFilterMode.Linear,SKMipmapMode.Linear);}
        foreach(var (Rgba,Left) in new[]{(Set.AlbedoRgba,0),(Set.NormalRgba,Side+Between)}){
            using var Tile=SKImage.FromPixelCopy(new SKImageInfo(Set.Width,Set.Height,SKColorType.Rgba8888,SKAlphaType.Unpremul),Rgba);
            var Size=Side/Times;
            for(var Index=0;Index<Times*Times;Index++){
                var (X,Y)=(Left+Index%Times*Size,Index/Times*Size);
                Canvas.DrawImage(Tile,new SKRect(X,Y,X+Size,Y+Size),Sampling);
            }
        }
        Canvas.Flush();
        this.Preview.Source=StudioPage.ToBitmap(Bitmap);
        this.SummaryText.Text=Set.Summary;
    }
}
