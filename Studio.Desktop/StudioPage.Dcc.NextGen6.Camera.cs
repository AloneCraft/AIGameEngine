using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Xaml.Automation;
using SkiaSharp;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>カメラワークの画面。レンズと軌道を決め、ゲームで流れる演出としてシーンに置く。</summary>
internal sealed partial class DccNextGenSuitePane{
    private static (string Label,string Preset,DccCameraRailKind Kind)[] Rails=>[
        (T("オービット","Orbit","Órbita","环绕","오빗"),"orbit",DccCameraRailKind.HeroRevealOrbit),(T("ボス仰角クレーン","Boss low-angle crane","Grúa contrapicada (jefe)","Boss 仰角摇臂","보스 로우앵글 크레인"),"crane",DccCameraRailKind.BossLowAngleCrane),
        (T("肩越し会話","Over-shoulder talk","Diálogo sobre el hombro","过肩对话","어깨너머 대화"),"dialogue",DccCameraRailKind.DialogueOverShoulder),(T("パノラマドリー","Panoramic dolly","Dolly panorámico","全景推轨","파노라마 돌리"),"dolly",DccCameraRailKind.PanoramicDolly)];
    private static string NoSubject=>T("シーンの原点","Scene origin","Origen de la escena","场景原点","씬 원점");
    private DccCinematicCameraRecipe CameraRecipe=DccCinematicCameraRecipe.CreatePreset("orbit",T("カメラワーク","Camera work","Cámara","运镜","카메라 워크"));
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
        this.CameraBar??=new DccRecipeBar(T("カメラワーク","Camera work","Cámara","运镜","카메라 워크"),GameDirectory,DccCinematicCameraRecipe.Folder,DccCinematicCameraRecipe.Suffix,T("カメラワーク","Camera work","Cámara","运镜","카메라 워크"),Json=>{
            var Read=DccCinematicCameraRecipe.ReadJson(Json);
            DccCinematicCameraEngine.Check(Read);
            this.ShowCamera(Read);
        },()=>this.ShowCamera(DccCinematicCameraRecipe.CreatePreset("orbit",T("カメラワーク","Camera work","Cámara","运镜","카메라 워크"))),this.SayCamera);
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
        this.SummaryText.Text=T($"保存しました · {Saved.RelativePath} · {Where}",$"Saved · {Saved.RelativePath} · {Where}",$"Guardado · {Saved.RelativePath} · {Where}",$"已保存 · {Saved.RelativePath} · {Where}",$"저장했습니다 · {Saved.RelativePath} · {Where}");
        this.Notify(T($"カメラワークを保存しました · {Saved.RelativePath}",$"Camera work saved · {Saved.RelativePath}",$"Cámara guardada · {Saved.RelativePath}",$"已保存运镜 · {Saved.RelativePath}",$"카메라 워크를 저장했습니다 · {Saved.RelativePath}"));
    });

    private void BuildCameraUi(){
        this.SidePanel.Children.Add(Ui.Line("video",T("カメラワーク","Camera work","Cámara","运镜","카메라 워크")));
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
        Field(T("写す物","Subject","Sujeto","拍摄对象","찍을 대상"),Subject,T("シーンの中の物。足元の場所と向きに、軌道を合わせる","Object in the scene. The path follows its feet position and facing.","Objeto de la escena. La trayectoria sigue la posición y orientación de su base.","场景中的物体。轨迹对齐其脚下位置和朝向。","씬 안의 물체. 발밑 위치와 방향에 궤도를 맞춥니다."));
        var Rail=new ComboBox{HorizontalAlignment=HorizontalAlignment.Stretch};
        foreach(var (Label,_,_) in Rails){Rail.Items.Add(Label);}
        Rail.SelectedIndex=Array.FindIndex(Rails,Entry=>Entry.Kind==Shown.RailKind);
        Rail.SelectionChanged+=(_,_)=>{
            this.CameraRecipe.RailKind=Rails[Rail.SelectedIndex].Kind;
            this.CameraChanged();
        };
        Field(T("軌道の種類","Path type","Tipo de trayectoria","轨迹类型","궤도 종류"),Rail,T("カメラの動き方","How the camera moves.","Cómo se mueve la cámara.","摄像机的运动方式。","카메라의 움직임."));
        Number(T("軌道の大きさ（倍）","Path size (×)","Tamaño de trayectoria (×)","轨迹大小（倍）","궤도 크기(배)"),Shown.RailScale,0.05,100,0.1,static (Recipe,Value)=>Recipe.RailScale=Value,T("大きな物を写すときに広げる","Widen for large subjects.","Amplíalo para objetos grandes.","拍摄大物体时放大。","큰 물체를 찍을 때 넓힙니다."));
        Number(T("長さ（秒）","Length (s)","Duración (s)","时长（秒）","길이(초)"),Shown.DurationSeconds,0.1,600,0.5,static (Recipe,Value)=>Recipe.DurationSeconds=Value,T("軌道を動き終わるまでの時間","Time to finish the path.","Tiempo para recorrer la trayectoria.","走完轨迹的时间。","궤도를 다 움직이는 시간."));
        Number(T("焦点距離（mm）","Focal length (mm)","Distancia focal (mm)","焦距（mm）","초점 거리(mm)"),Shown.FocalLengthMm,8,400,5,static (Recipe,Value)=>Recipe.FocalLengthMm=Value,T("大きいほど狭い範囲を大きく写す","Larger values frame a narrower area, larger.","Cuanto mayor, menor área y más grande.","越大，范围越窄、物体越大。","클수록 좁은 범위를 크게 찍습니다."));
        Number(T("F 値","F-number","Número f","光圈 F 值","F 값"),Shown.ApertureFStop,0.7,32,0.1,static (Recipe,Value)=>Recipe.ApertureFStop=Value,T("小さいほど、前と後ろがぼける","Smaller values blur foreground and background.","Cuanto menor, más desenfoque delante y detrás.","越小，前后景越虚化。","작을수록 앞뒤가 흐려집니다."));
        var Focus=Number(T("ピントの距離（m）","Focus distance (m)","Distancia de enfoque (m)","对焦距离（m）","초점 거리(m)"),Shown.FocusDistanceMeters,0.1,10000,0.1,static (Recipe,Value)=>Recipe.FocusDistanceMeters=Value,T("カメラからこの距離の物がはっきり写る","Objects at this distance from the camera are sharp.","Los objetos a esta distancia de la cámara salen nítidos.","距摄像机此距离的物体清晰。","카메라에서 이 거리의 물체가 선명합니다."));
        var Match=Ui.Button("target",T("ピントを写す物に合わせる","Focus on subject","Enfocar al sujeto","对焦到拍摄对象","대상에 초점 맞추기"),()=>Focus.Value=Math.Round(DccCinematicCameraEngine.Evaluate(this.CameraRecipe).RailPoints.Average(static Point=>Point.DistanceMeters),2));
        Fields.RowDefinitions.Add(new(){Height=GridLength.Auto});
        Grid.SetRow(Match,Fields.RowDefinitions.Count-1);
        Grid.SetColumnSpan(Match,2);
        Fields.Children.Add(Match);
        Number(T("画面の横の位置","Horizontal screen position","Posición horizontal","画面横向位置","화면 가로 위치"),Shown.SubjectScreenX,0,1,0.05,static (Recipe,Value)=>Recipe.SubjectScreenX=Value,T("写す物を置く場所。左端が 0、右端が 1","Where the subject sits: 0 = left, 1 = right.","Dónde va el sujeto: 0 izquierda, 1 derecha.","对象位置。左端 0，右端 1。","대상을 둘 위치. 왼쪽 0, 오른쪽 1."));
        Number(T("画面の縦の位置","Vertical screen position","Posición vertical","画面纵向位置","화면 세로 위치"),Shown.SubjectScreenY,0,1,0.05,static (Recipe,Value)=>Recipe.SubjectScreenY=Value,T("写す物を置く場所。上端が 0、下端が 1","Where the subject sits: 0 = top, 1 = bottom.","Dónde va el sujeto: 0 arriba, 1 abajo.","对象位置。上端 0，下端 1。","대상을 둘 위치. 위 0, 아래 1."));
        Number(T("手ぶれ（度）","Handheld shake (deg)","Temblor de mano (°)","手持抖动（度）","손떨림(도)"),Shown.HandheldShakeAmount,0,10,0.05,static (Recipe,Value)=>Recipe.HandheldShakeAmount=Value,T("0 なら揺れない","0 means no shake.","0 = sin temblor.","0 表示不抖动。","0이면 흔들리지 않습니다."));
        Number(T("最も低い高さ（m）","Minimum height (m)","Altura mínima (m)","最低高度（m）","최저 높이(m)"),Shown.CollisionGuardRadiusMeters,0,100,0.05,static (Recipe,Value)=>Recipe.CollisionGuardRadiusMeters=Value,T("写す物の足元から、これより下にカメラを下げない","The camera never goes lower than this above the subject's feet.","La cámara no baja de esta altura sobre la base del sujeto.","摄像机不会低于拍摄对象脚下以上此高度。","대상 발밑에서 이보다 아래로 카메라를 내리지 않습니다."));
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
        C.DrawText(T($"{this.CameraRecipe.FocalLengthMm:0}mm · F{this.CameraRecipe.ApertureFStop:0.0} · 縦の画角 {Eval.VerticalFovDegrees:0.0}°",$"{this.CameraRecipe.FocalLengthMm:0}mm · F{this.CameraRecipe.ApertureFStop:0.0} · vertical FOV {Eval.VerticalFovDegrees:0.0}°",$"{this.CameraRecipe.FocalLengthMm:0}mm · F{this.CameraRecipe.ApertureFStop:0.0} · FOV vertical {Eval.VerticalFovDegrees:0.0}°",$"{this.CameraRecipe.FocalLengthMm:0}mm · F{this.CameraRecipe.ApertureFStop:0.0} · 垂直视角 {Eval.VerticalFovDegrees:0.0}°",$"{this.CameraRecipe.FocalLengthMm:0}mm · F{this.CameraRecipe.ApertureFStop:0.0} · 수직 화각 {Eval.VerticalFovDegrees:0.0}°"),12,22,SKTextAlign.Left,Font,TextP);
        C.DrawText(T("線: 写す物が通る場所　水色: 遠い点のぼけ","Line: subject path  Cyan: blur of far points","Línea: recorrido del sujeto  Cian: desenfoque lejano","线：对象经过处　青色：远点虚化","선: 대상이 지나는 곳　하늘색: 먼 점의 흐림"),12,H-10,SKTextAlign.Left,Font,TextP);

        C.DrawLine(W,0,W,H,GuideP);
        var Reach=Math.Max(0.5f,Eval.RailPoints.Max(static Point=>Math.Max(MathF.Abs(Point.Position.X),MathF.Abs(Point.Position.Z))))*1.2f;
        SKPoint Above(float R,float F)=>new(W+Side*0.5f+R/Reach*Side*0.5f,H*0.5f-F/Reach*Side*0.5f);
        C.DrawCircle(Above(0f,0f),4f,TextP);
        DrawWay([..Eval.RailPoints.Select(Point=>Above(Point.Position.X,Point.Position.Z))]);
        C.DrawText(T("上から見た軌道（緑→赤）","Path from above (green→red)","Trayectoria desde arriba (verde→rojo)","俯视轨迹（绿→红）","위에서 본 궤도(초록→빨강)"),W+8,22,SKTextAlign.Left,Font,TextP);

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
