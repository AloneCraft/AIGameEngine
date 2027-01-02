using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Xaml.Controls.Primitives;
using SkiaSharp;
using static AIGameEngine.Contracts.UiText;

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
        this.Bar=new(T("画像","Image","Imagen","图像","이미지"),GameDirectory,DccTextureStudioRecipe.Folder,DccTextureStudioRecipe.Suffix,"DccTexture",Json=>this.Show(DccTextureStudioRecipe.ReadJson(Json)),()=>this.Show(DccTextureStudioRecipe.CreatePreset("stone")),Notify);
        ToggleButton Here=null!;
        Here=DccPaneParts.Toggle("layers",T("画像・法線・9-Slice","Image / normal / 9-Slice","Imagen / normales / 9-Slice","图像·法线·9-Slice","이미지·노멀·9-Slice"),()=>Here.IsChecked=true);
        Here.IsChecked=true;
        this.Content=DccPaneParts.Layout([
            Ui.Button("palette",T("ドット絵","Pixel art","Pixel art","像素画","도트 그림"),OpenDots),
            Here,
            Ui.PrimaryButton("save",T("Assets保存","Save to Assets","Guardar en Assets","保存到 Assets","Assets에 저장"),()=>this.Save(Apply:false)),
            Ui.Button("material",T("保存して、選んだ物に当てる","Save and apply to selection","Guardar y aplicar a la selección","保存并应用到所选","저장하고 선택한 것에 적용"),()=>this.Save(Apply:true))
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
        Items.Add(DccPaneParts.Pairs(Preset(T("石畳タイル","Stone tiles","Baldosas de piedra","石板地砖","돌바닥 타일"),"stone"),Preset(T("木目ボード","Wood board","Tablero de madera","木纹板","나뭇결 판"),"wood"),Preset(T("草原タイル","Grass tiles","Baldosas de hierba","草地地砖","초원 타일"),"grass"),Preset(T("9-Slice UI枠","9-Slice UI frame","Marco UI 9-Slice","9-Slice UI 框","9-Slice UI 틀"),"nineslice")));
        Items.Add(DccPaneParts.Color(T("明るい色","Light color","Color claro","亮色","밝은 색"),this.Recipe.PrimaryHex,this.Notify,Hex=>this.Edit(()=>this.Recipe.PrimaryHex=Hex)));
        Items.Add(DccPaneParts.Color(T("暗い色","Dark color","Color oscuro","暗色","어두운 색"),this.Recipe.SecondaryHex,this.Notify,Hex=>this.Edit(()=>this.Recipe.SecondaryHex=Hex)));
        Items.Add(DccPaneParts.Choice(T("画像の大きさ","Image size","Tamaño de imagen","图像大小","이미지 크기"),[..Sizes.Select(static Size=>T($"{Size}×{Size} 画素",$"{Size}×{Size} px",$"{Size}×{Size} px",$"{Size}×{Size} 像素",$"{Size}×{Size} 픽셀"))],Array.IndexOf(Sizes,this.Recipe.Resolution),Index=>this.Edit(()=>this.Recipe.Resolution=Sizes[Index])));
        Items.Add(DccPaneParts.Slider(T("凹凸の強さ","Bump strength","Fuerza del relieve","凹凸强度","요철 세기"),0,6,this.Recipe.NormalStrength,Value=>this.Edit(()=>this.Recipe.NormalStrength=Value)));
        Items.Add(DccPaneParts.Slider(T("粗さ","Roughness","Rugosidad","粗糙度","거칠기"),0.02,1,this.Recipe.BaseRoughness,Value=>this.Edit(()=>this.Recipe.BaseRoughness=Value)));
        if(this.Recipe.Kind==DccTextureKind.OrnateUiNineSlice){
            Items.Add(DccPaneParts.Slider(T("伸ばさない四隅の幅","Fixed corner width","Ancho de esquinas fijas","不拉伸的四角宽度","늘리지 않는 모서리 폭"),4,28,1,this.Recipe.Slice,Value=>this.Edit(()=>this.Recipe.Slice=(int)MathF.Round(Value))));
            Items.Add(DccPaneParts.Note(T("枠は Assets/Ui の .cgeuitheme に書き出します。画面の見た目の base にこのファイルを書くと、メニューの枠になります。左は枠の絵、右は法線です。","The frame is written to a .cgeuitheme in Assets/Ui. Set this file as the base of a screen's look to frame menus. Left: frame image; right: normals.","El marco se guarda como .cgeuitheme en Assets/Ui. Úselo como base del aspecto de una pantalla para enmarcar menús. Izquierda: marco; derecha: normales.","边框导出为 Assets/Ui 中的 .cgeuitheme。在界面外观的 base 中指定该文件即成为菜单边框。左为边框图，右为法线。","틀은 Assets/Ui의 .cgeuitheme로 씁니다. 화면 모양의 base에 이 파일을 쓰면 메뉴 틀이 됩니다. 왼쪽은 틀, 오른쪽은 노멀입니다.")));
        }else{
            Items.Add(DccPaneParts.Note(T("左は 2×2 に並べた絵、右は法線です。保存すると、色・法線・粗さの画像と、3 枚をまとめた材質を書き出します。","Left: 2×2 tiled image; right: normals. Saving writes color, normal and roughness images and a material combining them.","Izquierda: imagen en 2×2; derecha: normales. Al guardar se escriben color, normales, rugosidad y un material que los une.","左为 2×2 平铺图，右为法线。保存时导出颜色、法线、粗糙度图像以及合并三者的材质。","왼쪽은 2×2로 놓은 그림, 오른쪽은 노멀입니다. 저장하면 색·노멀·거칠기 이미지와 이를 묶은 머티리얼을 씁니다.")));
        }
    }

    private void Save(bool Apply){
        var Material="";
        var IsFrame=this.Recipe.Kind==DccTextureKind.OrnateUiNineSlice;
        if(Apply&&IsFrame){
            this.Notify(T("枠は画面に使う物なので、シーンの物には当てられません。「Assets保存」を使ってください。","Frames are for screens and can't be applied to scene objects. Use “Save to Assets”.","Los marcos son para pantallas y no se aplican a objetos. Use «Guardar en Assets».","边框用于界面，不能应用到场景物体。请用“保存到 Assets”。","틀은 화면용이라 씬 물체에 적용할 수 없습니다. ‘Assets에 저장’을 쓰세요."));
            return;
        }
        var Done=this.Bar.Save(Name=>{
            this.Recipe.Name=Name;
            var Saved=this.SaveTexture(this.Recipe,DccTextureStudioEngine.Generate(this.Recipe));
            Material=Saved.SidecarRelativePaths[^1];
            this.Tell(T($"保存しました · {Saved.RelativePath}（ゲームで使うのは {Material}）",$"Saved · {Saved.RelativePath} (the game uses {Material})",$"Guardado · {Saved.RelativePath} (el juego usa {Material})",$"已保存 · {Saved.RelativePath}（游戏使用 {Material}）",$"저장했습니다 · {Saved.RelativePath}(게임에서 쓰는 것은 {Material})"));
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
