using System.Numerics;
using AIGameEngine.Authoring.Dcc;
using AIGameEngine.Contracts;
using SkiaSharp;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>動線の画面。開いているシーンの当たりから歩ける面を作り、始点から終点へ歩けるかを調べる。</summary>
internal sealed partial class DccNextGenSuitePane{
    private DccLevelFlowRecipe FlowRecipe=DccLevelFlowRecipe.CreateDefault(T("動線","Flow","Flujo","动线","동선"));
    private DccLevelFlowReport? FlowReport;
    /// <summary>今の結果を出したときの、シーンと条件。どちらかが変われば、古い結果になる。</summary>
    private (string? Scene,string Recipe) FlowChecked;
    private bool IsFlowBusy;
    private DccRecipeBar? FlowBar;
    private readonly StackPanel FlowReportPanel=new(){Spacing=UiScale.Gap};
    private Func<DccLevelFlowRecipe,DccLevelFlowReport,string>? PlaceFlow;

    internal void ConnectFlow(Func<DccLevelFlowRecipe,DccLevelFlowReport,string> Place)=>this.PlaceFlow=Place;

    private void ShowFlow(DccLevelFlowRecipe Recipe){
        this.FlowRecipe=Recipe;
        this.FlowReport=null;
        this.RebuildSideAndRender();
    }

    /// <summary>今のシーンと条件で調べた、本物の結果。なければ null。</summary>
    private DccLevelFlowReport? FreshFlow(){
        if(this.FlowReport is not {IsSample:false} Report||this.FlowChecked!=(this.SceneText(),this.FlowKey())){return null;}
        return Report;
    }

    /// <summary>名前のほかの条件。名前を変えても、調べた結果は変わらない。</summary>
    private string FlowKey(){
        var Copy=DccLevelFlowRecipe.ReadJson(this.FlowRecipe.ToJson());
        Copy.Name="";
        return Copy.ToJson();
    }

    private void SaveFlowRecipe()=>this.FlowBar?.Save(Name=>{
        this.FlowRecipe.Name=Name;
        this.SayCamera(this.SaveFlow(this.FlowRecipe,this.FreshFlow()));
    });

    private void FlowChanged(){
        this.FlowBar?.MarkChanged();
        // 前の条件の結果を、今の結果のように見せない。
        this.FlowReport=null;
        this.ShowFlowReport();
        this.RenderFlow();
    }

    private void BuildFlowUi(){
        this.SidePanel.Children.Add(Ui.Line("floor",T("動線","Path","Ruta","动线","동선")));
        if(this.FlowBar!=null){this.SidePanel.Children.Add(this.FlowBar);}
        DccSceneSolids? Scene=null;
        if(this.SceneText() is {} Text){
            DccRecipeBar.Attempt(this.SayCamera,()=>{
                Scene=DccSceneSolids.Read(Text,this.GameDirectory());
                this.FlowRecipe.Guess(Scene);
            });
        }
        var Fields=new DccFieldGrid();
        void Pick(string Label,DccScenePoint? Chosen,string Missing,Action<string,string> Put,string Help){
            var Points=Scene?.Points??[];
            List<string> Names=[T("（選んでいない）","(not selected)","(sin elegir)","（未选择）","(선택 안 함)"),..Points.Select(static Point=>T($"{Point.Name}（R {Point.Place.X:0.#} F {Point.Place.Z:0.#}）",$"{Point.Name} (R {Point.Place.X:0.#} F {Point.Place.Z:0.#})",$"{Point.Name} (R {Point.Place.X:0.#} F {Point.Place.Z:0.#})",$"{Point.Name}（R {Point.Place.X:0.#} F {Point.Place.Z:0.#}）",$"{Point.Name} (R {Point.Place.X:0.#} F {Point.Place.Z:0.#})"))];
            var At=0;
            for(var Index=0;Index<Points.Count;Index++){if(Points[Index]==Chosen){At=Index+1;}}
            if(At==0&&Missing.Length>0){
                At=Names.Count;
                Names.Add(Missing+T("（シーンにない）"," (not in scene)"," (no está en la escena)","（场景中没有）","(씬에 없음)"));
            }
            Fields.Choice(Label,Names,At,Next=>{
                if(Next>Points.Count){return;}
                if(Next==0){Put("","");}
                else{Put(Points[Next-1].Id,Points[Next-1].Name);}
                this.FlowChanged();
            },Help);
        }
        var Shown=this.FlowRecipe;
        DccScenePoint? Start=null,Goal=null;
        if(Scene!=null){(Start,Goal)=(Shown.StartIn(Scene),Shown.GoalIn(Scene));}
        Pick(T("始点","Start","Inicio","起点","시작점"),Start,Shown.StartName,(Id,Name)=>(Shown.StartId,Shown.StartName)=(Id,Name),T("歩き始める物","Object that starts walking","Objeto que empieza a andar","开始行走的对象","걷기 시작하는 대상"));
        Pick(T("終点","Goal","Meta","终点","도착점"),Goal,Shown.GoalName,(Id,Name)=>(Shown.GoalId,Shown.GoalName)=(Id,Name),T("着きたい物。選ばなければ、行けない場所だけを調べる","Object to reach. If none, only unreachable places are checked","Objeto de destino. Sin elegir, solo se buscan zonas inaccesibles","要到达的对象。不选则只检查无法到达的地方","도착할 대상. 고르지 않으면 갈 수 없는 곳만 확인"));
        this.SidePanel.Children.Add(Fields);
        this.SidePanel.Children.Add(Ui.PrimaryButton("target",T("開いているシーンを調べる","Check open scene","Analizar escena abierta","检查当前场景","열린 씬 확인"),()=>this.CheckFlow(IsSample:false)));
        this.SidePanel.Children.Add(Card(this.FlowReportPanel));

        var More=new DccFieldGrid();
        void Number(string Label,float Value,double Least,double Most,double Step,Action<float> Put,string Help)=>More.Number(Label,Value,Least,Most,Step,Next=>{Put(Next);this.FlowChanged();},Help);
        More.Wide(Ui.Line("gear",T("歩く人と、調べ方","Walker and check settings","Caminante y análisis","行走者与检查方式","걷는 사람과 확인 방법")));
        Number(T("体の半径（m）","Body radius (m)","Radio del cuerpo (m)","身体半径（m）","몸 반지름(m)"),Shown.WalkerRadiusMeters,0.05,10,0.05,Next=>Shown.WalkerRadiusMeters=Next,T("標準のキャラクターは 0.35","Standard character is 0.35","El personaje estándar es 0,35","标准角色为 0.35","표준 캐릭터는 0.35"));
        Number(T("背の高さ（m）","Height (m)","Altura (m)","身高（m）","키(m)"),Shown.WalkerHeightMeters,0.1,30,0.1,Next=>Shown.WalkerHeightMeters=Next,T("これより低い天井の下は通れない","Cannot pass under lower ceilings","No pasa bajo techos más bajos","无法从更低的天花板下通过","이보다 낮은 천장 아래는 지나갈 수 없음"));
        Number(T("登れる段差（m）","Step height (m)","Escalón (m)","可跨台阶（m）","오를 수 있는 단차(m)"),Shown.WalkerStepMeters,0,10,0.05,Next=>Shown.WalkerStepMeters=Next,T("歩いたまま登れる段の高さ","Height of steps walkable","Altura de escalón que sube andando","可直接走上的台阶高度","걸어서 오를 수 있는 단 높이"));
        Number(T("登れる坂（度）","Max slope (deg)","Pendiente máx. (°)","可爬坡度（度）","오를 수 있는 경사(도)"),Shown.WalkerSlopeDegrees,0,89,1,Next=>Shown.WalkerSlopeDegrees=Next,T("これより急な坂は登れない","Cannot climb steeper slopes","No sube pendientes mayores","更陡的坡无法攀登","이보다 가파른 경사는 오를 수 없음"));
        Number(T("狭いとみなす幅（m）","Narrow width (m)","Ancho estrecho (m)","狭窄宽度（m）","좁다고 볼 폭(m)"),Shown.NarrowMeters,0,50,0.1,Next=>Shown.NarrowMeters=Next,T("道の途中で、これより狭い所を印にする","Marks places along the path narrower than this","Marca los puntos del camino más estrechos","路径中比此更窄处会标记","길 중간에 이보다 좁은 곳을 표시"));
        Number(T("調べる広さ（m）","Area size (m)","Área analizada (m)","检查范围（m）","확인 범위(m)"),Shown.AroundMeters,1,2000,10,Next=>Shown.AroundMeters=Next,T("始点と終点のまわりの広さ","Area around start and goal","Área alrededor de inicio y meta","起点和终点周围的范围","시작점과 도착점 주변 범위"));
        Number(T("細かさ（m）","Detail (m)","Detalle (m)","精细度（m）","세밀도(m)"),Shown.DetailMeters,0.05,2,0.05,Next=>Shown.DetailMeters=Next,T("小さいほど細い通り道も見つかるが、時間がかかる","Smaller finds narrower paths but takes longer","Menor encuentra pasos más estrechos, pero tarda más","越小越能发现窄路，但耗时更长","작을수록 좁은 길도 찾지만 오래 걸림"));
        this.SidePanel.Children.Add(More);
        this.SidePanel.Children.Add(DccPaneParts.Pairs(
            Ui.Button("spark",T("見本の迷路を見る","View sample maze","Ver laberinto de ejemplo","查看示例迷宫","예제 미로 보기"),()=>this.CheckFlow(IsSample:true)),
            Ui.Button("floor",T("歩ける範囲を置く","Place walkable area","Colocar área transitable","放置可行走范围","걷기 범위 놓기"),()=>DccRecipeBar.Attempt(this.SayCamera,()=>{
                if(this.FreshFlow() is not {} Report){throw new InvalidOperationException(T("先に「開いているシーンを調べる」を押してください。今のシーンと条件の結果がありません。","Press \"Check open scene\" first. There is no result for the current scene and settings.","Pulsa antes «Analizar escena abierta». No hay resultado para la escena y ajustes actuales.","请先点击“检查当前场景”。没有当前场景和条件的结果。","먼저 \"열린 씬 확인\"을 누르세요. 지금 씬과 조건의 결과가 없습니다."));}
                if(this.FlowBar!=null){this.FlowRecipe.Name=this.FlowBar.AssetName;}
                this.SayCamera(this.PlaceFlow!(this.FlowRecipe,Report));
            }))));
        this.SidePanel.Children.Add(DccPaneParts.Note(T("「歩ける範囲を置く」は、調べた条件で、敵などが道を探すための範囲をシーンに置きます。","\"Place walkable area\" adds to the scene an area where enemies and others find paths, using the checked settings.","«Colocar área transitable» añade a la escena, con los ajustes analizados, un área para que enemigos u otros busquen camino.","“放置可行走范围”会按检查条件，在场景中放置供敌人等寻路的范围。","\"걷기 범위 놓기\"는 확인한 조건으로 적 등이 길을 찾을 범위를 씬에 놓습니다.")));
        this.ShowFlowReport();
    }

    /// <summary>広いシーンでは時間がかかるので、画面を止めずに調べる。</summary>
    private async void CheckFlow(bool IsSample){
        if(this.IsFlowBusy){return;}
        var Scene=this.SceneText();
        if(!IsSample&&Scene==null){
            this.SayCamera(T("シーンを開いてから調べてください。","Open a scene before checking.","Abre una escena antes de analizar.","请打开场景后再检查。","씬을 연 뒤 확인하세요."));
            return;
        }
        var Recipe=DccLevelFlowRecipe.ReadJson(this.FlowRecipe.ToJson());
        var (Key,Directory)=(this.FlowKey(),this.GameDirectory());
        this.IsFlowBusy=true;
        this.SayCamera(T("歩ける面を調べています…","Checking walkable surfaces…","Analizando superficies transitables…","正在检查可行走面…","걸을 수 있는 면을 확인하는 중…"));
        try{
            var Report=await Task.Run(()=>{
                if(IsSample){return DccLevelFlowAnalyzer.AnalyzeSample();}
                return DccLevelFlowAnalyzer.Analyze(Recipe,DccSceneSolids.Read(Scene!,Directory));
            });
            // 調べている間に条件を変えていたら、結果を出さない。
            if(Key!=this.FlowKey()){
                this.SayCamera(T("調べている間に条件が変わりました。もう一度調べてください。","Settings changed during the check. Run it again.","Los ajustes cambiaron durante el análisis. Vuelve a ejecutarlo.","检查期间条件已改变，请重新检查。","확인하는 동안 조건이 바뀌었습니다. 다시 확인하세요."));
                return;
            }
            (this.FlowReport,this.FlowChecked)=(Report,(Scene,Key));
            if(this.ActiveMode!=2){return;}
            this.ShowFlowReport();
            this.RenderFlow();
            this.SayCamera(Report.Summary);
        }catch(Exception Error)when(!ExceptionGuard.IsFatal(Error)){
            this.FlowReport=null;
            this.SayCamera(Error.Message);
            if(this.ActiveMode==2){
                this.ShowFlowReport();
                this.RenderFlow();
            }
        }finally{this.IsFlowBusy=false;}
    }

    private void ShowFlowReport(){
        this.FlowReportPanel.Children.Clear();
        if(this.FlowReport is not {} Report){
            this.FlowReportPanel.Children.Add(Ui.Line("eye",T("まだ調べていません","Not checked yet","Aún sin analizar","尚未检查","아직 확인 안 함")));
            return;
        }
        var (Icon,Title)=("eye",T("終点なし","No goal","Sin meta","无终点","도착점 없음"));
        if(Report.Answer==DccFlowAnswer.Reached){(Icon,Title)=("ok",T("歩いて着けます","Reachable on foot","Se puede llegar andando","可以步行到达","걸어서 갈 수 있음"));}
        if(Report.Answer==DccFlowAnswer.NotReached){(Icon,Title)=("error",T("歩いて着けません","Not reachable on foot","No se puede llegar andando","无法步行到达","걸어서 갈 수 없음"));}
        if(Report.IsSample){Title=T("見本の迷路 · ","Sample maze · ","Laberinto de ejemplo · ","示例迷宫 · ","예제 미로 · ")+Title;}
        else if(this.FreshFlow()==null){Title=T("古い結果 · ","Old result · ","Resultado antiguo · ","旧结果 · ","이전 결과 · ")+Title+T("（シーンが変わりました）"," (scene changed)"," (la escena cambió)","（场景已更改）","(씬이 바뀌었습니다)");}
        this.FlowReportPanel.Children.Add(Ui.Line(Icon,Title));
        this.FlowReportPanel.Children.Add(DccPaneParts.Note(Report.Summary));
        foreach(var Note in Report.Notes){this.FlowReportPanel.Children.Add(DccPaneParts.Note(T("注意: ","Note: ","Aviso: ","注意：","주의: ")+Note));}
        foreach(var Narrow in Report.Narrows.Take(8)){this.FlowReportPanel.Children.Add(DccPaneParts.Note(T($"狭い所 幅 {Narrow.WidthMeters:0.00}m · R {Narrow.Place.X:0.0} F {Narrow.Place.Z:0.0}",$"Narrow spot width {Narrow.WidthMeters:0.00}m · R {Narrow.Place.X:0.0} F {Narrow.Place.Z:0.0}",$"Paso estrecho ancho {Narrow.WidthMeters:0.00}m · R {Narrow.Place.X:0.0} F {Narrow.Place.Z:0.0}",$"狭窄处 宽 {Narrow.WidthMeters:0.00}m · R {Narrow.Place.X:0.0} F {Narrow.Place.Z:0.0}",$"좁은 곳 폭 {Narrow.WidthMeters:0.00}m · R {Narrow.Place.X:0.0} F {Narrow.Place.Z:0.0}")));}
        foreach(var Island in Report.Islands.Where(static Island=>!Island.IsRaised).Take(8)){this.FlowReportPanel.Children.Add(DccPaneParts.Note(T($"行けない場所 {Island.AreaSquareMeters:0.0}m² · R {Island.Place.X:0.0} F {Island.Place.Z:0.0}",$"Unreachable area {Island.AreaSquareMeters:0.0}m² · R {Island.Place.X:0.0} F {Island.Place.Z:0.0}",$"Zona inaccesible {Island.AreaSquareMeters:0.0}m² · R {Island.Place.X:0.0} F {Island.Place.Z:0.0}",$"无法到达处 {Island.AreaSquareMeters:0.0}m² · R {Island.Place.X:0.0} F {Island.Place.Z:0.0}",$"갈 수 없는 곳 {Island.AreaSquareMeters:0.0}m² · R {Island.Place.X:0.0} F {Island.Place.Z:0.0}")));}
    }

    /// <summary>上から見た図。上が奥（+F）、右が +R。</summary>
    private void RenderFlow()=>this.Paint((C,Wide,High)=>{
        using var Font=StudioPage.MakeUiFont(12f);
        using var White=new SKPaint{Color=SKColors.White,IsAntialias=true};
        if(this.FlowReport is not {} Report||Report.Squares.Count==0){
            C.DrawText(T("「開いているシーンを調べる」を押すと、歩ける所をここに描きます","Press \"Check open scene\" to draw walkable places here","Pulsa «Analizar escena abierta» para dibujar aquí las zonas transitables","点击“检查当前场景”后在此绘制可行走处","\"열린 씬 확인\"을 누르면 걸을 수 있는 곳을 여기에 그립니다"),12,22,SKTextAlign.Left,Font,White);
            return;
        }
        const float Edge=30f;
        var Low=new Vector2(Report.Squares.Min(static Square=>Square.MinX),Report.Squares.Min(static Square=>Square.MinZ));
        var Top=new Vector2(Report.Squares.Max(static Square=>Square.MaxX),Report.Squares.Max(static Square=>Square.MaxZ));
        foreach(var Place in new[]{Report.Start,Report.Goal??Report.Start}){
            Low=Vector2.Min(Low,new(Place.X,Place.Z));
            Top=Vector2.Max(Top,new(Place.X,Place.Z));
        }
        var Scale=Math.Min((Wide-Edge*2)/Math.Max(1f,Top.X-Low.X),(High-Edge*2)/Math.Max(1f,Top.Y-Low.Y));
        var Middle=(Low+Top)*0.5f;
        SKPoint At(float X,float Z)=>new(Wide*0.5f+(X-Middle.X)*Scale,High*0.5f-(Z-Middle.Y)*Scale);
        using var Fill=new SKPaint{IsAntialias=false};
        // 上にある床を、後から塗る。
        foreach(var Square in Report.Squares.OrderBy(static Square=>Square.Y)){
            Fill.Color=new(150,62,70);
            if(Square.IsRaised){Fill.Color=new(70,66,84);}
            if(Square.IsReached){Fill.Color=new(52,118,92);}
            var (From,To)=(At(Square.MinX,Square.MaxZ),At(Square.MaxX,Square.MinZ));
            C.DrawRect(new(From.X,From.Y,To.X,To.Y),Fill);
        }
        Fill.IsAntialias=true;
        if(Report.Route.Count>1){
            using var Builder=new SKPathBuilder();
            Builder.MoveTo(At(Report.Route[0].X,Report.Route[0].Z));
            foreach(var Point in Report.Route.Skip(1)){Builder.LineTo(At(Point.X,Point.Z));}
            using var Way=Builder.Detach();
            using var Line=new SKPaint{Color=SKColors.White,StrokeWidth=2.5f,Style=SKPaintStyle.Stroke,IsAntialias=true};
            C.DrawPath(Way,Line);
        }
        void Mark(Vector3 Place,SKColor Color,string Label){
            var Point=At(Place.X,Place.Z);
            Fill.Color=Color;
            C.DrawCircle(Point,5f,Fill);
            C.DrawText(Label,Point.X+8,Point.Y-6,SKTextAlign.Left,Font,White);
        }
        foreach(var Narrow in Report.Narrows){Mark(Narrow.Place,new(255,196,74),T($"幅 {Narrow.WidthMeters:0.0}m",$"Width {Narrow.WidthMeters:0.0}m",$"Ancho {Narrow.WidthMeters:0.0}m",$"宽 {Narrow.WidthMeters:0.0}m",$"폭 {Narrow.WidthMeters:0.0}m"));}
        foreach(var Island in Report.Islands.Where(static Island=>!Island.IsRaised)){Mark(Island.Place,new(255,110,110),T("行けない","Blocked","Inaccesible","无法到达","못 감"));}
        Mark(Report.Start,new(112,214,255),T("始点","Start","Inicio","起点","시작점"));
        if(Report.Goal is {} Goal){Mark(Goal,new(190,160,255),T("終点","Goal","Meta","终点","도착점"));}

        var Bar=MathF.Pow(10f,MathF.Floor(MathF.Log10(Math.Max(1f,(Wide-Edge*2)/Scale*0.5f))));
        C.DrawLine(12,High-14,12+Bar*Scale,High-14,White);
        C.DrawText($"{Bar:0}m",12,High-20,SKTextAlign.Left,Font,White);
        C.DrawText(T("緑: 歩いて行ける　赤: 床はあるが行けない　灰: 高くて登れない　白線: 道","Green: reachable　Red: floor but unreachable　Gray: too high　White line: path","Verde: accesible　Rojo: suelo inaccesible　Gris: demasiado alto　Línea blanca: camino","绿：可走到　红：有地面但到不了　灰：太高爬不上　白线：路径","녹색: 걸어갈 수 있음　빨강: 바닥은 있으나 못 감　회색: 높아서 못 오름　흰 선: 길"),12,18,SKTextAlign.Left,Font,White);
        if(Report.IsSample){
            using var Large=StudioPage.MakeUiFont(28f);
            using var Gold=new SKPaint{Color=new SKColor(255,212,102),IsAntialias=true};
            C.DrawText(T("見本（あなたのシーンではありません）","Sample (not your scene)","Ejemplo (no es tu escena)","示例（不是你的场景）","예제(당신의 씬이 아님)"),Wide*0.5f,High-24,SKTextAlign.Center,Large,Gold);
        }
    });
}
