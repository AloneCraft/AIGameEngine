using System.Numerics;
using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using SkiaSharp;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>
/// 3D 造形の画面（粘土、カーブの管、パーツの合体とくり抜き）。種類ごとに別の編集データを持ち、切り替えても消えない。
/// 押した場所と絵は <see cref="DccShapeCamera"/> の同じ式で決めるので、回しても押した所に盛れる。
/// </summary>
internal sealed class DccGeometryPane:UserControl{
    /// <summary>絵を描くときの座標の大きさ。実際の画素数は、画面に出る大きさに合わせる。</summary>
    private const int PictureSize=560;
    private readonly Action<string> Notify;
    private readonly Func<DccShapeRecipe,(DccSavedAssetResult Saved,bool Placed)> SaveToScene;
    private readonly ToggleButton SculptTab,CurveTab,PartsTab,TurnTab;
    private readonly DccRecipeBar SculptBar,CurveBar,PartsBar;
    private readonly Image Preview=new(){Stretch=Stretch.Uniform};
    private readonly Border CanvasHost;
    private readonly StackPanel OptionsPanel=new(){Spacing=UiScale.Gap};
    private readonly TextBlock SummaryText=new(){Foreground=Ui.Brush("UiSub"),TextWrapping=TextWrapping.Wrap};
    private readonly DccViewportEditSession Clay=new(){SculptRadius=0.18f};
    private readonly DccViewportEditSession Tube=new();
    private readonly DccShapeCamera Camera=new();
    private DccShapeRecipe Parts=NewParts();
    private DccShapeKind Current;
    private bool Editing,Turning,Waiting;
    private Vector2 LastPlace;

    internal DccGeometryPane(Action<string> Notify,Func<string> GameDirectory,Func<DccShapeRecipe,(DccSavedAssetResult Saved,bool Placed)> SaveToScene){
        this.Notify=Notify;
        this.SaveToScene=SaveToScene;
        ResetSession(this.Clay,DccViewportEditMode.Sculpt);
        ResetSession(this.Tube,DccViewportEditMode.Curve3D);
        DccRecipeBar Bar(string Label,string Name,DccShapeKind Kind,Action Reset)=>new(Label,GameDirectory,DccShapeRecipe.Folder,DccShapeRecipe.Suffix,Name,Json=>this.Load(Json,Kind),()=>{
            Reset();
            this.Show();
        },Notify);
        this.SculptBar=Bar(T("粘土","Clay","Arcilla","黏土","점토"),"DccSculpt",DccShapeKind.Sculpt,()=>ResetSession(this.Clay,DccViewportEditMode.Sculpt));
        this.CurveBar=Bar(T("カーブ","Curve","Curva","曲线","커브"),"DccCurve",DccShapeKind.Curve,()=>ResetSession(this.Tube,DccViewportEditMode.Curve3D));
        this.PartsBar=Bar(T("パーツ","Parts","Piezas","部件","파츠"),"DccParts",DccShapeKind.Parts,()=>this.Parts=NewParts());

        DccPaneParts.RedrawWhenResized(this.Preview,this.RenderSoon);
        this.SculptTab=DccPaneParts.Toggle("brush",T("粘土","Clay","Arcilla","黏土","점토"),()=>this.SwitchKind(DccShapeKind.Sculpt));
        this.CurveTab=DccPaneParts.Toggle("curve",T("カーブ","Curve","Curva","曲线","커브"),()=>this.SwitchKind(DccShapeKind.Curve));
        this.PartsTab=DccPaneParts.Toggle("cube",T("パーツ合体・くり抜き","Combine / cut parts","Unir / recortar piezas","部件合并・挖空","파츠 합치기·파내기"),()=>this.SwitchKind(DccShapeKind.Parts));
        this.TurnTab=DccPaneParts.Toggle("rotate",T("向きを変える","Rotate view","Girar vista","旋转视角","시점 돌리기"),()=>{});
        this.CanvasHost=new Border{Background=Ui.Brush("UiVoid"),BorderBrush=Ui.Brush("UiHover"),BorderThickness=new Thickness(1),Child=this.Preview};
        AutomationProperties.SetName(this.CanvasHost,T("3D 造形の絵","3D modeling view","Vista de modelado 3D","3D 造型画面","3D 조형 화면"));
        this.CanvasHost.PointerPressed+=this.OnPressed;
        this.CanvasHost.PointerMoved+=this.OnMoved;
        this.CanvasHost.PointerReleased+=(_,Args)=>{
            this.EndDrag();
            this.CanvasHost.ReleasePointerCapture(Args.Pointer);
        };
        this.CanvasHost.PointerCaptureLost+=(_,_)=>this.EndDrag();
        OwnWheel.Mark(this.CanvasHost);
        this.CanvasHost.PointerWheelChanged+=(_,Args)=>{
            this.Camera.Zoom(MathF.Pow(0.9f,Args.GetCurrentPoint(this.CanvasHost).Properties.MouseWheelDelta/120f));
            Args.Handled=true;
            this.RenderSoon();
        };

        this.Content=DccPaneParts.Layout([
            this.SculptTab,this.CurveTab,this.PartsTab,this.TurnTab,
            Ui.Button("back",T("向きを戻す","Reset view","Restablecer vista","还原视角","시점 초기화"),()=>{this.Camera.Reset();this.Render();}),
            Ui.Button("check",T("穴を調べる","Check holes","Revisar agujeros","检查破洞","구멍 검사"),()=>DccRecipeBar.Attempt(Notify,this.CheckMesh)),
            Ui.PrimaryButton("save",T("Assets保存＋配置","Save to Assets + place","Guardar en Assets + colocar","保存到 Assets 并放置","Assets 저장+배치"),this.Save)
        ],this.CanvasHost,this.OptionsPanel,240,this.SummaryText);
        this.SwitchKind(DccShapeKind.Sculpt);
    }

    private DccViewportEditSession? Session{get{
        if(this.Current==DccShapeKind.Sculpt){return this.Clay;}
        if(this.Current==DccShapeKind.Curve){return this.Tube;}
        return null;
    }}

    private DccRecipeBar Bar{get{
        if(this.Current==DccShapeKind.Sculpt){return this.SculptBar;}
        if(this.Current==DccShapeKind.Curve){return this.CurveBar;}
        return this.PartsBar;
    }}

    internal void SetMode(string ToolId){
        if(ToolId=="geo.curve"){this.SwitchKind(DccShapeKind.Curve);}
        else if(ToolId=="geo.csg"){this.SwitchKind(DccShapeKind.Parts);}
        else{this.SwitchKind(DccShapeKind.Sculpt);}
    }

    private static DccShapeRecipe NewParts()=>new(){Name="DccParts",Kind=DccShapeKind.Parts,Anchor=new(0f,0.48f,0f)};

    /// <summary>床の上に載る高さから始める。</summary>
    private static void ResetSession(DccViewportEditSession Session,DccViewportEditMode Mode){
        Session.SetMode(Mode);
        Session.ResetCurrentMode();
        Session.AnchorOrigin=new(0f,0.65f,0f);
    }

    private void SwitchKind(DccShapeKind Next){
        this.Current=Next;
        this.Show();
    }

    private void Load(string Json,DccShapeKind Kind){
        var Recipe=DccShapeRecipe.ReadJson(Json);
        if(Recipe.Kind!=Kind){
            var Where=T("粘土","Clay","Arcilla","黏土","점토");
            if(Recipe.Kind==DccShapeKind.Curve){Where=T("カーブ","Curve","Curva","曲线","커브");}
            else if(Recipe.Kind==DccShapeKind.Parts){Where=T("パーツ合体・くり抜き","Combine / cut parts","Unir / recortar piezas","部件合并・挖空","파츠 합치기·파내기");}
            throw new InvalidOperationException(T($"「{Recipe.Name}」は「{Where}」で作った形です。「{Where}」に切り替えて開いてください。",$"“{Recipe.Name}” was made with “{Where}”. Switch to “{Where}” and open it.",$"«{Recipe.Name}» se hizo con «{Where}». Cambia a «{Where}» y ábrelo.",$"“{Recipe.Name}”是用“{Where}”制作的形状。请切换到“{Where}”后打开。",$"“{Recipe.Name}”은(는) “{Where}”(으)로 만든 형태입니다. “{Where}”(으)로 바꿔 여세요."));
        }
        if(Kind==DccShapeKind.Parts){this.Parts=Recipe;}
        else if(Kind==DccShapeKind.Curve){this.Tube.Open(Recipe);}
        else{this.Clay.Open(Recipe);}
        this.Show();
    }

    private void Show(){
        this.SculptTab.IsChecked=this.Current==DccShapeKind.Sculpt;
        this.CurveTab.IsChecked=this.Current==DccShapeKind.Curve;
        this.PartsTab.IsChecked=this.Current==DccShapeKind.Parts;
        this.RebuildOptions();
        this.Render();
    }

    private void RebuildOptions(){
        var Items=this.OptionsPanel.Children;
        Items.Clear();
        Items.Add(this.Bar);
        if(this.Current==DccShapeKind.Sculpt){
            Items.Add(DccPaneParts.Check(T("削る（オフで盛る）","Carve (off: build up)","Tallar (no: añadir)","削减（关闭则堆叠）","깎기(끄면 쌓기)"),this.Clay.SculptSubtract,Value=>this.Clay.SculptSubtract=Value));
            Items.Add(DccPaneParts.Slider(T("太さ (m)","Size (m)","Grosor (m)","粗细 (m)","굵기 (m)"),0.05,0.5,this.Clay.SculptRadius,Value=>this.Clay.SculptRadius=Value));
            Items.Add(DccPaneParts.Slider(T("強さ","Strength","Fuerza","强度","세기"),0.05,1,this.Clay.SculptStrength,Value=>this.Clay.SculptStrength=Value));
            Items.Add(Ui.Button("undo",T("1 つ戻す","Undo one","Deshacer uno","撤销一步","하나 되돌리기"),()=>{
                if(this.Clay.UndoStrokes()){this.Edited();}
                else{this.Notify(T("戻せる跡はありません。","No strokes left to undo.","No quedan trazos que deshacer.","没有可撤销的笔画。","되돌릴 획이 없습니다."));}
            }));
            Items.Add(DccPaneParts.Note(T("形を押すか、なぞると、そこに盛ります。右ドラッグで向きを変え、ホイールで拡大します。","Click or stroke the shape to add clay there. Right-drag to rotate, wheel to zoom.","Pulsa o traza sobre la forma para añadir. Arrastra con el botón derecho para girar y usa la rueda para zoom.","点击或涂抹形状即可在该处堆叠。右键拖动旋转，滚轮缩放。","형태를 누르거나 문지르면 그곳에 쌓습니다. 오른쪽 드래그로 회전, 휠로 확대합니다.")));
        }else if(this.Current==DccShapeKind.Curve){
            Items.Add(DccPaneParts.Slider(T("管の太さ (m)","Tube thickness (m)","Grosor del tubo (m)","管道粗细 (m)","관 굵기 (m)"),0.03,0.35,this.Tube.CurveRadius,Value=>{this.Tube.CurveRadius=Value;this.Edited();}));
            Items.Add(Ui.Button("trash",T("選んだ点を消す","Delete selected point","Borrar punto elegido","删除所选点","선택한 점 지우기"),()=>{
                if(this.Tube.RemoveCurvePoint()){this.Edited();}
                else{this.Notify(T("管には 2 つの点が要ります。これ以上は消せません。","A tube needs 2 points. No more can be deleted.","Un tubo necesita 2 puntos. No se pueden borrar más.","管道需要 2 个点，无法继续删除。","관에는 점 2개가 필요합니다. 더 지울 수 없습니다."));}
            }));
            Items.Add(DccPaneParts.Note(T("黄色の点をドラッグで動かします。何もない所を押すと、点を足します。選んでいなければ、最後の点を消します。","Drag the yellow points to move them. Click empty space to add a point. With none selected, the last point is deleted.","Arrastra los puntos amarillos para moverlos. Pulsa en un hueco para añadir uno. Sin selección, se borra el último.","拖动黄点可移动。点击空白处添加点。未选择时删除最后一点。","노란 점을 끌어 옮깁니다. 빈 곳을 누르면 점을 추가합니다. 선택이 없으면 마지막 점을 지웁니다.")));
        }else{
            foreach(var (Icon,Label,Operation) in new[]{("cube",T("なめらかに合体","Smooth union","Unión suave","平滑合并","부드럽게 합치기"),DccShapeOperation.Smooth),("plus",T("合体","Union","Unión","合并","합치기"),DccShapeOperation.Union),("minus",T("くり抜き","Subtract","Recortar","挖空","파내기"),DccShapeOperation.Subtract)}){
                var Choice=DccPaneParts.Toggle(Icon,Label,()=>{
                    this.Parts.Operation=Operation;
                    this.Edited();
                    this.RebuildOptions();
                });
                Choice.IsChecked=this.Parts.Operation==Operation;
                Items.Add(Choice);
            }
            Items.Add(DccPaneParts.Slider(T("球の横の位置 (m)","Sphere X position (m)","Posición X de la esfera (m)","球体横向位置 (m)","구의 가로 위치 (m)"),-0.7,0.7,this.Parts.PartOffset,Value=>{this.Parts.PartOffset=Value;this.Edited();}));
            Items.Add(DccPaneParts.Slider(T("つなぎ目のなめらかさ (m)","Seam smoothness (m)","Suavidad de la unión (m)","接缝平滑度 (m)","이음새 부드러움 (m)"),0.02,0.5,this.Parts.PartBlend,Value=>{this.Parts.PartBlend=Value;this.Edited();}));
            Items.Add(DccPaneParts.Note(T("ドラッグで向きを変えます。","Drag to rotate the view.","Arrastra para girar la vista.","拖动可旋转视角。","드래그하면 시점이 돌아갑니다.")));
        }
    }

    private void Edited(){
        this.Bar.MarkChanged();
        this.RenderSoon();
    }

    private bool TryPlace(PointerRoutedEventArgs Args,out Vector2 Place){
        var At=Args.GetCurrentPoint(this.CanvasHost).Position;
        var Inside=DccCanvasFit.TryLocate((float)At.X,(float)At.Y,(float)this.CanvasHost.ActualWidth,(float)this.CanvasHost.ActualHeight,1,1,out var Found);
        Place=new(Found.X,Found.Y);
        return Inside;
    }

    private void OnPressed(object Sender,PointerRoutedEventArgs Args){
        if(!this.TryPlace(Args,out var Place)){return;}
        this.LastPlace=Place;
        this.Turning=this.Session==null||this.TurnTab.IsChecked==true||Args.GetCurrentPoint(this.CanvasHost).Properties.IsRightButtonPressed;
        if(!this.Turning){
            var (Origin,Direction)=this.Camera.Ray(Place.X,Place.Y);
            if(!this.Session!.TryBeginPointer(Origin,Direction,this.Camera.Forward)){
                if(this.Clay.SculptStrokes.Count>=DccViewportEditSession.MaxStrokes){this.Notify(T($"跡は {DccViewportEditSession.MaxStrokes} 個までです。保存して、別の形に分けてください。",$"Up to {DccViewportEditSession.MaxStrokes} strokes. Save and split into another shape.",$"Máximo {DccViewportEditSession.MaxStrokes} trazos. Guarda y divide en otra forma.",$"笔画最多 {DccViewportEditSession.MaxStrokes} 个。请保存后分成另一个形状。",$"획은 {DccViewportEditSession.MaxStrokes}개까지입니다. 저장하고 다른 형태로 나누세요."));}
                return;
            }
            this.Editing=true;
            this.Edited();
        }
        this.CanvasHost.CapturePointer(Args.Pointer);
    }

    private void OnMoved(object Sender,PointerRoutedEventArgs Args){
        if(!this.Editing&&!this.Turning||!this.TryPlace(Args,out var Place)){return;}
        if(this.Turning){
            this.Camera.Turn(Place.X-this.LastPlace.X,Place.Y-this.LastPlace.Y);
            this.LastPlace=Place;
            this.RenderSoon();
            return;
        }
        var (Origin,Direction)=this.Camera.Ray(Place.X,Place.Y);
        if(this.Session?.TryMovePointer(Origin,Direction)==true){this.Edited();}
    }

    private void EndDrag(){
        this.Session?.EndPointer();
        this.Editing=false;
        this.Turning=false;
    }

    private DccShapeRecipe Shape(string Name){
        if(this.Session is {} Session){return Session.ToShape(Name);}
        this.Parts.Name=Name;
        return this.Parts;
    }

    private void Save()=>this.Bar.Save(Name=>{
        var (Saved,Placed)=this.SaveToScene(this.Shape(Name));
        var Text=T($"保存しました · {Saved.SidecarRelativePaths[0]}",$"Saved · {Saved.SidecarRelativePaths[0]}",$"Guardado · {Saved.SidecarRelativePaths[0]}",$"已保存 · {Saved.SidecarRelativePaths[0]}",$"저장했습니다 · {Saved.SidecarRelativePaths[0]}");
        if(Placed){Text+=T("。当たり付きでシーンに置きました",". Placed in the scene with collision",". Colocado en la escena con colisión","。已带碰撞体放入场景",". 충돌 판정과 함께 씬에 놓았습니다");}
        else{Text+=T("。シーンを開いていないので、まだ置いていません",". Not placed yet because no scene is open",". Aún sin colocar: no hay escena abierta","。未打开场景，尚未放置",". 씬이 열려 있지 않아 아직 놓지 않았습니다");}
        this.SummaryText.Text=Text;
        this.Notify(Text);
    });

    private void CheckMesh(){
        var Mesh=this.Shape(this.Bar.AssetName).BuildMesh();
        var Check=Mesh.ValidateManifold();
        var Found=T("穴はありません","No holes","Sin agujeros","没有破洞","구멍 없음");
        if(!Check.IsClosedManifold){Found=T($"開いた縁が {Check.OpenEdgeCount} 本、3 枚以上が重なる縁が {Check.NonManifoldEdgeCount} 本あります",$"{Check.OpenEdgeCount} open edges, {Check.NonManifoldEdgeCount} edges shared by 3 or more faces",$"{Check.OpenEdgeCount} bordes abiertos, {Check.NonManifoldEdgeCount} bordes con 3 o más caras",$"开放边 {Check.OpenEdgeCount} 条，3 面以上重叠边 {Check.NonManifoldEdgeCount} 条",$"열린 가장자리 {Check.OpenEdgeCount}개, 3면 이상 겹친 가장자리 {Check.NonManifoldEdgeCount}개");}
        this.SummaryText.Text=T($"{Found}（頂点 {Mesh.Positions.Length}、三角形 {Mesh.TriangleCount}）",$"{Found} ({Mesh.Positions.Length} vertices, {Mesh.TriangleCount} triangles)",$"{Found} ({Mesh.Positions.Length} vértices, {Mesh.TriangleCount} triángulos)",$"{Found}（顶点 {Mesh.Positions.Length}、三角形 {Mesh.TriangleCount}）",$"{Found}(정점 {Mesh.Positions.Length}, 삼각형 {Mesh.TriangleCount})");
        this.Notify(this.SummaryText.Text);
    }

    /// <summary>続けて動かしている間は、描き直しを 1 回にまとめる。</summary>
    private void RenderSoon(){
        if(this.Waiting){return;}
        this.Waiting=this.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,()=>{
            this.Waiting=false;
            this.Render();
        });
    }

    private void Render(){
        using var Bitmap=DccPreview.Bitmap(this.Preview,PictureSize,PictureSize);
        var Recipe=this.Shape(this.Bar.AssetName);
        this.Camera.Center=Recipe.Anchor;
        DccMeshData? Mesh=null;
        DccRecipeBar.Attempt(this.Notify,()=>Mesh=Recipe.BuildMesh());
        DccMeshPicture.DrawSmooth(Bitmap,Bitmap.Width/(float)PictureSize,Canvas=>this.Draw(Canvas,Mesh,Recipe.Anchor));
        this.Preview.Source=StudioPage.ToBitmap(Bitmap);
        if(this.Session is {} Session){this.SummaryText.Text=Session.BuildSummary();}
        else{this.SummaryText.Text=T($"パーツ · 箱と球 · 球の横の位置 {this.Parts.PartOffset:0.00} m",$"Parts · box and sphere · sphere X {this.Parts.PartOffset:0.00} m",$"Piezas · caja y esfera · X de la esfera {this.Parts.PartOffset:0.00} m",$"部件 · 方块与球 · 球横向位置 {this.Parts.PartOffset:0.00} m",$"파츠 · 상자와 구 · 구의 가로 위치 {this.Parts.PartOffset:0.00} m");}
    }

    private void Draw(SKCanvas Canvas,DccMeshData? Mesh,Vector3 Anchor){
        Canvas.Clear(new SKColor(15,14,20));
        SKPoint Dot(Vector3 World){
            var At=this.Camera.Project(World).At;
            return new(At.X*PictureSize,At.Y*PictureSize);
        }
        using(var Floor=new SKPaint{Color=new SKColor(52,48,66),StrokeWidth=1,IsAntialias=true}){
            for(var Line=-4;Line<=4;Line++){
                Canvas.DrawLine(Dot(new(Line*0.5f,0f,-2f)),Dot(new(Line*0.5f,0f,2f)),Floor);
                Canvas.DrawLine(Dot(new(-2f,0f,Line*0.5f)),Dot(new(2f,0f,Line*0.5f)),Floor);
            }
        }
        if(Mesh is {TriangleCount:>0}){
            DccMeshPicture.Draw(Canvas,Mesh,Anchor,this.Camera.Forward,Point=>{
                var (At,Depth)=this.Camera.Project(Point);
                return (new SKPoint(At.X*PictureSize,At.Y*PictureSize),Depth);
            });
        }
        if(this.Current==DccShapeKind.Curve){
            using var Point=new SKPaint{Color=new SKColor(255,214,102),IsAntialias=true};
            using var Chosen=new SKPaint{Color=SKColors.White,IsAntialias=true};
            var Points=this.Tube.CurveControlPoints;
            for(var Index=0;Index<Points.Count;Index++){
                if(Index==this.Tube.SelectedCurveIndex){Canvas.DrawCircle(Dot(Points[Index]),11f,Chosen);}
                Canvas.DrawCircle(Dot(Points[Index]),8f,Point);
            }
        }
    }
}
