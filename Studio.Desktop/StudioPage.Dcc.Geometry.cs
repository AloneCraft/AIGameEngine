using System.Numerics;
using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using SkiaSharp;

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
        this.SculptBar=Bar("粘土","DccSculpt",DccShapeKind.Sculpt,()=>ResetSession(this.Clay,DccViewportEditMode.Sculpt));
        this.CurveBar=Bar("カーブ","DccCurve",DccShapeKind.Curve,()=>ResetSession(this.Tube,DccViewportEditMode.Curve3D));
        this.PartsBar=Bar("パーツ","DccParts",DccShapeKind.Parts,()=>this.Parts=NewParts());

        DccPaneParts.RedrawWhenResized(this.Preview,this.RenderSoon);
        this.SculptTab=DccPaneParts.Toggle("brush","粘土",()=>this.SwitchKind(DccShapeKind.Sculpt));
        this.CurveTab=DccPaneParts.Toggle("curve","カーブ",()=>this.SwitchKind(DccShapeKind.Curve));
        this.PartsTab=DccPaneParts.Toggle("cube","パーツ合体・くり抜き",()=>this.SwitchKind(DccShapeKind.Parts));
        this.TurnTab=DccPaneParts.Toggle("rotate","向きを変える",()=>{});
        this.CanvasHost=new Border{Background=Ui.Brush("UiVoid"),BorderBrush=Ui.Brush("UiHover"),BorderThickness=new Thickness(1),Child=this.Preview};
        AutomationProperties.SetName(this.CanvasHost,"3D 造形の絵");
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
            Ui.Button("back","向きを戻す",()=>{this.Camera.Reset();this.Render();}),
            Ui.Button("check","穴を調べる",()=>DccRecipeBar.Attempt(Notify,this.CheckMesh)),
            Ui.PrimaryButton("save","Assets保存＋配置",this.Save)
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
            var Where="粘土";
            if(Recipe.Kind==DccShapeKind.Curve){Where="カーブ";}
            else if(Recipe.Kind==DccShapeKind.Parts){Where="パーツ合体・くり抜き";}
            throw new InvalidOperationException($"「{Recipe.Name}」は「{Where}」で作った形です。「{Where}」に切り替えて開いてください。");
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
            Items.Add(DccPaneParts.Check("削る（オフで盛る）",this.Clay.SculptSubtract,Value=>this.Clay.SculptSubtract=Value));
            Items.Add(DccPaneParts.Slider("太さ (m)",0.05,0.5,this.Clay.SculptRadius,Value=>this.Clay.SculptRadius=Value));
            Items.Add(DccPaneParts.Slider("強さ",0.05,1,this.Clay.SculptStrength,Value=>this.Clay.SculptStrength=Value));
            Items.Add(Ui.Button("undo","1 つ戻す",()=>{
                if(this.Clay.UndoStrokes()){this.Edited();}
                else{this.Notify("戻せる跡はありません。");}
            }));
            Items.Add(DccPaneParts.Note("形を押すか、なぞると、そこに盛ります。右ドラッグで向きを変え、ホイールで拡大します。"));
        }else if(this.Current==DccShapeKind.Curve){
            Items.Add(DccPaneParts.Slider("管の太さ (m)",0.03,0.35,this.Tube.CurveRadius,Value=>{this.Tube.CurveRadius=Value;this.Edited();}));
            Items.Add(Ui.Button("trash","選んだ点を消す",()=>{
                if(this.Tube.RemoveCurvePoint()){this.Edited();}
                else{this.Notify("管には 2 つの点が要ります。これ以上は消せません。");}
            }));
            Items.Add(DccPaneParts.Note("黄色の点をドラッグで動かします。何もない所を押すと、点を足します。選んでいなければ、最後の点を消します。"));
        }else{
            foreach(var (Icon,Label,Operation) in new[]{("cube","なめらかに合体",DccShapeOperation.Smooth),("plus","合体",DccShapeOperation.Union),("minus","くり抜き",DccShapeOperation.Subtract)}){
                var Choice=DccPaneParts.Toggle(Icon,Label,()=>{
                    this.Parts.Operation=Operation;
                    this.Edited();
                    this.RebuildOptions();
                });
                Choice.IsChecked=this.Parts.Operation==Operation;
                Items.Add(Choice);
            }
            Items.Add(DccPaneParts.Slider("球の横の位置 (m)",-0.7,0.7,this.Parts.PartOffset,Value=>{this.Parts.PartOffset=Value;this.Edited();}));
            Items.Add(DccPaneParts.Slider("つなぎ目のなめらかさ (m)",0.02,0.5,this.Parts.PartBlend,Value=>{this.Parts.PartBlend=Value;this.Edited();}));
            Items.Add(DccPaneParts.Note("ドラッグで向きを変えます。"));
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
                if(this.Clay.SculptStrokes.Count>=DccViewportEditSession.MaxStrokes){this.Notify($"跡は {DccViewportEditSession.MaxStrokes} 個までです。保存して、別の形に分けてください。");}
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
        var Text=$"保存しました · {Saved.SidecarRelativePaths[0]}";
        if(Placed){Text+="。当たり付きでシーンに置きました";}
        else{Text+="。シーンを開いていないので、まだ置いていません";}
        this.SummaryText.Text=Text;
        this.Notify(Text);
    });

    private void CheckMesh(){
        var Mesh=this.Shape(this.Bar.AssetName).BuildMesh();
        var Check=Mesh.ValidateManifold();
        var Found="穴はありません";
        if(!Check.IsClosedManifold){Found=$"開いた縁が {Check.OpenEdgeCount} 本、3 枚以上が重なる縁が {Check.NonManifoldEdgeCount} 本あります";}
        this.SummaryText.Text=$"{Found}（頂点 {Mesh.Positions.Length}、三角形 {Mesh.TriangleCount}）";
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
        else{this.SummaryText.Text=$"パーツ · 箱と球 · 球の横の位置 {this.Parts.PartOffset:0.00} m";}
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
