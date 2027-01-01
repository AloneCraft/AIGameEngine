using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Xaml.Automation;
using SkiaSharp;

namespace AIGameEngine.Studio;

/// <summary>カメラワークの画面。レンズと軌道を決め、ゲームで流れる演出としてシーンに置く。</summary>
internal sealed partial class DccNextGenSuitePane{
    private static readonly (string Label,string Preset,DccCameraRailKind Kind)[] Rails=[
        ("オービット","orbit",DccCameraRailKind.HeroRevealOrbit),("ボス仰角クレーン","crane",DccCameraRailKind.BossLowAngleCrane),
        ("肩越し会話","dialogue",DccCameraRailKind.DialogueOverShoulder),("パノラマドリー","dolly",DccCameraRailKind.PanoramicDolly)];
    private const string NoSubject="シーンの原点";
    private DccCinematicCameraRecipe CameraRecipe=DccCinematicCameraRecipe.CreatePreset("orbit","カメラワーク");
    private readonly TextBlock CameraReport=new(){Foreground=Ui.Brush("UiSub"),FontSize=UiScale.Small,TextWrapping=TextWrapping.Wrap};
    private DccRecipeBar? CameraBar;
    private Func<string?> SceneText=static ()=>null;

    /// <summary>保存先のゲームと、写す物を選ぶシーンをつなぐ。画面を開くたびに呼ぶ。</summary>
    internal void ConnectCamera(Func<string> GameDirectory,Func<string?> SceneText){
        this.SceneText=SceneText;
        if(this.CameraBar==null){
            // 絵の大きさは、描いた画素数でも変わる。描き直しが続かないように、外の枠の大きさだけを見る。
            ((FrameworkElement)this.CanvasImage.Parent).SizeChanged+=(_,_)=>{
                if(this.ActiveMode==3){this.RenderCamera();}
            };
        }
        this.CameraBar??=new DccRecipeBar("カメラワーク",GameDirectory,DccCinematicCameraRecipe.Folder,DccCinematicCameraRecipe.Suffix,"カメラワーク",Json=>{
            var Read=DccCinematicCameraRecipe.ReadJson(Json);
            DccCinematicCameraEngine.Check(Read);
            this.ShowCamera(Read);
        },()=>this.ShowCamera(DccCinematicCameraRecipe.CreatePreset("orbit","カメラワーク")),this.SayCamera);
    }

    private void SayCamera(string Text){
        this.SummaryText.Text=Text;
        this.Notify(Text);
    }

    private void ShowCamera(DccCinematicCameraRecipe Recipe){
        this.CameraRecipe=Recipe;
        this.RebuildSideAndRender();
    }

    private void SaveCameraRecipe()=>this.CameraBar?.Save(Name=>{
        this.CameraRecipe.Name=Name;
        var (Saved,Where)=this.SaveCamera(this.CameraRecipe);
        this.SummaryText.Text=$"保存しました · {Saved.RelativePath} · {Where}";
        this.Notify($"カメラワークを保存しました · {Saved.RelativePath}");
    });

    private void BuildCameraUi(){
        this.SidePanel.Children.Add(Ui.Line("video","カメラワーク"));
        if(this.CameraBar!=null){this.SidePanel.Children.Add(this.CameraBar);}
        // 見本は、軌道とレンズの組をまとめて入れる。名前と写す物は変えない。
        (string,Action) Sample(int Index)=>(Rails[Index].Label,()=>{
            var Next=DccCinematicCameraRecipe.CreatePreset(Rails[Index].Preset,this.CameraRecipe.Name);
            Next.SubjectName=this.CameraRecipe.SubjectName;
            this.CameraBar?.MarkChanged();
            this.ShowCamera(Next);
        });
        this.SidePanel.Children.Add(Make2ColButtons(Sample(0),Sample(1)));
        this.SidePanel.Children.Add(Make2ColButtons(Sample(2),Sample(3)));

        var Fields=new Grid{ColumnSpacing=UiScale.Gap,RowSpacing=UiScale.Gap};
        Fields.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        Fields.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        void Field(string Label,FrameworkElement Input,string Help){
            Fields.RowDefinitions.Add(new(){Height=GridLength.Auto});
            var Text=new TextBlock{Text=Label,Foreground=Ui.Brush("UiSub"),FontSize=UiScale.Small,VerticalAlignment=VerticalAlignment.Center};
            AutomationProperties.SetName(Input,Label);
            ToolTipService.SetToolTip(Input,Help);
            Grid.SetRow(Text,Fields.RowDefinitions.Count-1);
            Grid.SetRow(Input,Fields.RowDefinitions.Count-1);
            Grid.SetColumn(Input,1);
            Fields.Children.Add(Text);
            Fields.Children.Add(Input);
        }
        NumberBox Number(string Label,double Value,double Least,double Most,double Step,Action<DccCinematicCameraRecipe,float> Put,string Help){
            var Box=DccAsk.Number(Math.Round(Value,3),Least,Most,Step,Next=>{
                Put(this.CameraRecipe,(float)Next);
                this.CameraChanged();
            });
            Field(Label,Box,Help);
            return Box;
        }
        var Shown=this.CameraRecipe;
        var Subject=new ComboBox{HorizontalAlignment=HorizontalAlignment.Stretch};
        Subject.Items.Add(NoSubject);
        if(this.SceneText() is {} Scene){
            DccRecipeBar.Attempt(this.SayCamera,()=>{
                foreach(var Target in DccTimelineScene.Targets(Scene)){if(!Target.IsCamera){Subject.Items.Add(Target.Name);}}
            });
        }
        if(Shown.SubjectName.Length>0&&!Subject.Items.Contains(Shown.SubjectName)){Subject.Items.Add(Shown.SubjectName);}
        Subject.SelectedIndex=Math.Max(0,Subject.Items.IndexOf(Shown.SubjectName));
        Subject.SelectionChanged+=(_,_)=>{
            this.CameraRecipe.SubjectName="";
            if(Subject.SelectedIndex>0){this.CameraRecipe.SubjectName=(string)Subject.SelectedItem;}
            this.CameraChanged();
        };
        Field("写す物",Subject,"シーンの中の物。足元の場所と向きに、軌道を合わせる");
        var Rail=new ComboBox{HorizontalAlignment=HorizontalAlignment.Stretch};
        foreach(var (Label,_,_) in Rails){Rail.Items.Add(Label);}
        Rail.SelectedIndex=Array.FindIndex(Rails,Entry=>Entry.Kind==Shown.RailKind);
        Rail.SelectionChanged+=(_,_)=>{
            this.CameraRecipe.RailKind=Rails[Rail.SelectedIndex].Kind;
            this.CameraChanged();
        };
        Field("軌道の種類",Rail,"カメラの動き方");
        Number("軌道の大きさ（倍）",Shown.RailScale,0.05,100,0.1,static (Recipe,Value)=>Recipe.RailScale=Value,"大きな物を写すときに広げる");
        Number("長さ（秒）",Shown.DurationSeconds,0.1,600,0.5,static (Recipe,Value)=>Recipe.DurationSeconds=Value,"軌道を動き終わるまでの時間");
        Number("焦点距離（mm）",Shown.FocalLengthMm,8,400,5,static (Recipe,Value)=>Recipe.FocalLengthMm=Value,"大きいほど狭い範囲を大きく写す");
        Number("F 値",Shown.ApertureFStop,0.7,32,0.1,static (Recipe,Value)=>Recipe.ApertureFStop=Value,"小さいほど、前と後ろがぼける");
        var Focus=Number("ピントの距離（m）",Shown.FocusDistanceMeters,0.1,10000,0.1,static (Recipe,Value)=>Recipe.FocusDistanceMeters=Value,"カメラからこの距離の物がはっきり写る");
        var Match=Ui.Button("target","ピントを写す物に合わせる",()=>Focus.Value=Math.Round(DccCinematicCameraEngine.Evaluate(this.CameraRecipe).RailPoints.Average(static Point=>Point.DistanceMeters),2));
        Fields.RowDefinitions.Add(new(){Height=GridLength.Auto});
        Grid.SetRow(Match,Fields.RowDefinitions.Count-1);
        Grid.SetColumnSpan(Match,2);
        Fields.Children.Add(Match);
        Number("画面の横の位置",Shown.SubjectScreenX,0,1,0.05,static (Recipe,Value)=>Recipe.SubjectScreenX=Value,"写す物を置く場所。左端が 0、右端が 1");
        Number("画面の縦の位置",Shown.SubjectScreenY,0,1,0.05,static (Recipe,Value)=>Recipe.SubjectScreenY=Value,"写す物を置く場所。上端が 0、下端が 1");
        Number("手ぶれ（度）",Shown.HandheldShakeAmount,0,10,0.05,static (Recipe,Value)=>Recipe.HandheldShakeAmount=Value,"0 なら揺れない");
        Number("最も低い高さ（m）",Shown.CollisionGuardRadiusMeters,0,100,0.05,static (Recipe,Value)=>Recipe.CollisionGuardRadiusMeters=Value,"写す物の足元から、これより下にカメラを下げない");
        this.SidePanel.Children.Add(Fields);
        this.SidePanel.Children.Add(new Border{Background=Ui.Brush("UiCell"),Padding=new Thickness(1),Child=this.CameraReport});
    }

    private void CameraChanged(){
        this.CameraBar?.MarkChanged();
        this.RenderCamera();
    }

    /// <summary>左に、写す物が画面のどこを通るか。右に、上から見た軌道を描く。</summary>
    private void RenderCamera(){
        var Eval=DccCinematicCameraEngine.Evaluate(this.CameraRecipe,48);
        const int W=480,H=270,Side=200;
        using var Bmp=DccPreview.Bitmap(this.CanvasImage,W+Side,H);
        using var C=DccPreview.Canvas(Bmp,W+Side);
        C.Clear(new SKColor(22,20,34));
        using var Font=StudioPage.MakeUiFont(12f);
        using var TextP=new SKPaint{Color=SKColors.White,IsAntialias=true};
        using var GuideP=new SKPaint{Color=new SKColor(154,108,255,150),StrokeWidth=1.2f};
        using var PathP=new SKPaint{Color=new SKColor(255,212,102),StrokeWidth=2f,IsAntialias=true,Style=SKPaintStyle.Stroke};
        using var StartP=new SKPaint{Color=new SKColor(112,214,162),IsAntialias=true};
        using var EndP=new SKPaint{Color=new SKColor(255,138,138),IsAntialias=true};
        using var BlurP=new SKPaint{Color=new SKColor(96,214,255,90),IsAntialias=true};
        C.DrawLine(W/3f,0,W/3f,H,GuideP);
        C.DrawLine(W*2f/3f,0,W*2f/3f,H,GuideP);
        C.DrawLine(0,H/3f,W,H/3f,GuideP);
        C.DrawLine(0,H*2f/3f,W,H*2f/3f,GuideP);
        // とても遠い点が、どれだけ大きくぼけるか。画面の高さに対する割合をそのまま描く。
        C.DrawCircle(W*0.85f,H*0.2f,Math.Clamp(Eval.BokehBlurStrength*H*0.5f,1f,H*0.5f),BlurP);
        C.Save();
        C.ClipRect(new(0,0,W,H));
        DrawWay([..Eval.RailPoints.Select(static Point=>new SKPoint(Point.Screen.X*W,Point.Screen.Y*H))]);
        C.Restore();
        C.DrawText($"{this.CameraRecipe.FocalLengthMm:0}mm · F{this.CameraRecipe.ApertureFStop:0.0} · 縦の画角 {Eval.VerticalFovDegrees:0.0}°",12,22,SKTextAlign.Left,Font,TextP);
        C.DrawText("線: 写す物が通る場所　水色: 遠い点のぼけ",12,H-10,SKTextAlign.Left,Font,TextP);

        C.DrawLine(W,0,W,H,GuideP);
        var Reach=Math.Max(0.5f,Eval.RailPoints.Max(static Point=>Math.Max(MathF.Abs(Point.Position.X),MathF.Abs(Point.Position.Z))))*1.2f;
        SKPoint Above(float R,float F)=>new(W+Side*0.5f+R/Reach*Side*0.5f,H*0.5f-F/Reach*Side*0.5f);
        C.DrawCircle(Above(0f,0f),4f,TextP);
        DrawWay([..Eval.RailPoints.Select(Point=>Above(Point.Position.X,Point.Position.Z))]);
        C.DrawText("上から見た軌道（緑→赤）",W+8,22,SKTextAlign.Left,Font,TextP);

        this.CanvasImage.Source=StudioPage.ToBitmap(Bmp);
        this.CameraReport.Text=Eval.Summary;
        this.SummaryText.Text=Eval.Summary;

        void DrawWay(SKPoint[] Points){
            using var Builder=new SKPathBuilder();
            Builder.MoveTo(Points[0]);
            foreach(var Point in Points.AsSpan(1)){Builder.LineTo(Point);}
            using var Way=Builder.Detach();
            C.DrawPath(Way,PathP);
            C.DrawCircle(Points[0],5f,StartP);
            C.DrawCircle(Points[^1],5f,EndP);
        }
    }
}
