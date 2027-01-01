using System.Numerics;
using AIGameEngine.Authoring.Dcc;
using AIGameEngine.Contracts;
using SkiaSharp;

namespace AIGameEngine.Studio;

/// <summary>動線の画面。開いているシーンの当たりから歩ける面を作り、始点から終点へ歩けるかを調べる。</summary>
internal sealed partial class DccNextGenSuitePane{
    private DccLevelFlowRecipe FlowRecipe=DccLevelFlowRecipe.CreateDefault("動線");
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
        this.SidePanel.Children.Add(Ui.Line("floor","動線"));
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
            List<string> Names=["（選んでいない）",..Points.Select(static Point=>$"{Point.Name}（R {Point.Place.X:0.#} F {Point.Place.Z:0.#}）")];
            var At=0;
            for(var Index=0;Index<Points.Count;Index++){if(Points[Index]==Chosen){At=Index+1;}}
            if(At==0&&Missing.Length>0){
                At=Names.Count;
                Names.Add(Missing+"（シーンにない）");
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
        Pick("始点",Start,Shown.StartName,(Id,Name)=>(Shown.StartId,Shown.StartName)=(Id,Name),"歩き始める物");
        Pick("終点",Goal,Shown.GoalName,(Id,Name)=>(Shown.GoalId,Shown.GoalName)=(Id,Name),"着きたい物。選ばなければ、行けない場所だけを調べる");
        this.SidePanel.Children.Add(Fields);
        this.SidePanel.Children.Add(Ui.PrimaryButton("target","開いているシーンを調べる",()=>this.CheckFlow(IsSample:false)));
        this.SidePanel.Children.Add(Card(this.FlowReportPanel));

        var More=new DccFieldGrid();
        void Number(string Label,float Value,double Least,double Most,double Step,Action<float> Put,string Help)=>More.Number(Label,Value,Least,Most,Step,Next=>{Put(Next);this.FlowChanged();},Help);
        More.Wide(Ui.Line("gear","歩く人と、調べ方"));
        Number("体の半径（m）",Shown.WalkerRadiusMeters,0.05,10,0.05,Next=>Shown.WalkerRadiusMeters=Next,"標準のキャラクターは 0.35");
        Number("背の高さ（m）",Shown.WalkerHeightMeters,0.1,30,0.1,Next=>Shown.WalkerHeightMeters=Next,"これより低い天井の下は通れない");
        Number("登れる段差（m）",Shown.WalkerStepMeters,0,10,0.05,Next=>Shown.WalkerStepMeters=Next,"歩いたまま登れる段の高さ");
        Number("登れる坂（度）",Shown.WalkerSlopeDegrees,0,89,1,Next=>Shown.WalkerSlopeDegrees=Next,"これより急な坂は登れない");
        Number("狭いとみなす幅（m）",Shown.NarrowMeters,0,50,0.1,Next=>Shown.NarrowMeters=Next,"道の途中で、これより狭い所を印にする");
        Number("調べる広さ（m）",Shown.AroundMeters,1,2000,10,Next=>Shown.AroundMeters=Next,"始点と終点のまわりの広さ");
        Number("細かさ（m）",Shown.DetailMeters,0.05,2,0.05,Next=>Shown.DetailMeters=Next,"小さいほど細い通り道も見つかるが、時間がかかる");
        this.SidePanel.Children.Add(More);
        this.SidePanel.Children.Add(DccPaneParts.Pairs(
            Ui.Button("spark","見本の迷路を見る",()=>this.CheckFlow(IsSample:true)),
            Ui.Button("floor","歩ける範囲を置く",()=>DccRecipeBar.Attempt(this.SayCamera,()=>{
                if(this.FreshFlow() is not {} Report){throw new InvalidOperationException("先に「開いているシーンを調べる」を押してください。今のシーンと条件の結果がありません。");}
                if(this.FlowBar!=null){this.FlowRecipe.Name=this.FlowBar.AssetName;}
                this.SayCamera(this.PlaceFlow!(this.FlowRecipe,Report));
            }))));
        this.SidePanel.Children.Add(DccPaneParts.Note("「歩ける範囲を置く」は、調べた条件で、敵などが道を探すための範囲をシーンに置きます。"));
        this.ShowFlowReport();
    }

    /// <summary>広いシーンでは時間がかかるので、画面を止めずに調べる。</summary>
    private async void CheckFlow(bool IsSample){
        if(this.IsFlowBusy){return;}
        var Scene=this.SceneText();
        if(!IsSample&&Scene==null){
            this.SayCamera("シーンを開いてから調べてください。");
            return;
        }
        var Recipe=DccLevelFlowRecipe.ReadJson(this.FlowRecipe.ToJson());
        var (Key,Directory)=(this.FlowKey(),this.GameDirectory());
        this.IsFlowBusy=true;
        this.SayCamera("歩ける面を調べています…");
        try{
            var Report=await Task.Run(()=>{
                if(IsSample){return DccLevelFlowAnalyzer.AnalyzeSample();}
                return DccLevelFlowAnalyzer.Analyze(Recipe,DccSceneSolids.Read(Scene!,Directory));
            });
            // 調べている間に条件を変えていたら、結果を出さない。
            if(Key!=this.FlowKey()){
                this.SayCamera("調べている間に条件が変わりました。もう一度調べてください。");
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
            this.FlowReportPanel.Children.Add(Ui.Line("eye","まだ調べていません"));
            return;
        }
        var (Icon,Title)=("eye","終点なし");
        if(Report.Answer==DccFlowAnswer.Reached){(Icon,Title)=("ok","歩いて着けます");}
        if(Report.Answer==DccFlowAnswer.NotReached){(Icon,Title)=("error","歩いて着けません");}
        if(Report.IsSample){Title="見本の迷路 · "+Title;}
        else if(this.FreshFlow()==null){Title="古い結果 · "+Title+"（シーンが変わりました）";}
        this.FlowReportPanel.Children.Add(Ui.Line(Icon,Title));
        this.FlowReportPanel.Children.Add(DccPaneParts.Note(Report.Summary));
        foreach(var Note in Report.Notes){this.FlowReportPanel.Children.Add(DccPaneParts.Note("注意: "+Note));}
        foreach(var Narrow in Report.Narrows.Take(8)){this.FlowReportPanel.Children.Add(DccPaneParts.Note($"狭い所 幅 {Narrow.WidthMeters:0.00}m · R {Narrow.Place.X:0.0} F {Narrow.Place.Z:0.0}"));}
        foreach(var Island in Report.Islands.Where(static Island=>!Island.IsRaised).Take(8)){this.FlowReportPanel.Children.Add(DccPaneParts.Note($"行けない場所 {Island.AreaSquareMeters:0.0}m² · R {Island.Place.X:0.0} F {Island.Place.Z:0.0}"));}
    }

    /// <summary>上から見た図。上が奥（+F）、右が +R。</summary>
    private void RenderFlow()=>this.Paint((C,Wide,High)=>{
        using var Font=StudioPage.MakeUiFont(12f);
        using var White=new SKPaint{Color=SKColors.White,IsAntialias=true};
        if(this.FlowReport is not {} Report||Report.Squares.Count==0){
            C.DrawText("「開いているシーンを調べる」を押すと、歩ける所をここに描きます",12,22,SKTextAlign.Left,Font,White);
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
        foreach(var Narrow in Report.Narrows){Mark(Narrow.Place,new(255,196,74),$"幅 {Narrow.WidthMeters:0.0}m");}
        foreach(var Island in Report.Islands.Where(static Island=>!Island.IsRaised)){Mark(Island.Place,new(255,110,110),"行けない");}
        Mark(Report.Start,new(112,214,255),"始点");
        if(Report.Goal is {} Goal){Mark(Goal,new(190,160,255),"終点");}

        var Bar=MathF.Pow(10f,MathF.Floor(MathF.Log10(Math.Max(1f,(Wide-Edge*2)/Scale*0.5f))));
        C.DrawLine(12,High-14,12+Bar*Scale,High-14,White);
        C.DrawText($"{Bar:0}m",12,High-20,SKTextAlign.Left,Font,White);
        C.DrawText("緑: 歩いて行ける　赤: 床はあるが行けない　灰: 高くて登れない　白線: 道",12,18,SKTextAlign.Left,Font,White);
        if(Report.IsSample){
            using var Large=StudioPage.MakeUiFont(28f);
            using var Gold=new SKPaint{Color=new SKColor(255,212,102),IsAntialias=true};
            C.DrawText("見本（あなたのシーンではありません）",Wide*0.5f,High-24,SKTextAlign.Center,Large,Gold);
        }
    });
}
