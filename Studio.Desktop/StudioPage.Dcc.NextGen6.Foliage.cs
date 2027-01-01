using System.Numerics;
using AIGameEngine.Authoring.Dcc;
using SkiaSharp;

namespace AIGameEngine.Studio;

/// <summary>植物の画面。形と季節を決め、シーンの地面に散らして置く。</summary>
internal sealed partial class DccNextGenSuitePane{
    private DccFoliageRecipe FoliageRecipe=DccFoliageRecipe.CreatePreset("oak","植物");
    private string FoliageKept="";
    private DccFoliageModel? FoliageModel;
    private DccMeshData? FoliageMesh;
    private Vector3[] FoliageTints=[];
    private DccFoliageScatterResult? FoliagePlan;
    private (Matrix4x4 World,DccSceneSolids? Solids) FoliageGround=(Matrix4x4.Identity,null);
    private float FoliageTurn=0.5f;
    private DccRecipeBar? FoliageBar;
    private readonly TextBlock FoliageReport=new(){Foreground=Ui.Brush("UiSub"),FontSize=UiScale.Small,TextWrapping=TextWrapping.Wrap};

    private void ShowFoliage(DccFoliageRecipe Recipe){
        this.FoliageRecipe=Recipe;
        this.FoliageKept=Recipe.ToJson();
        this.FoliageModel=null;
        this.RebuildSideAndRender();
    }

    private void SaveFoliageRecipe(bool Place)=>this.FoliageBar?.Save(Name=>{
        this.FoliageRecipe.Name=Name;
        var Text=this.SaveFoliage(this.FoliageRecipe,Place);
        this.FoliageKept=this.FoliageRecipe.ToJson();
        this.SayCamera(Text);
    });

    /// <summary>同じ名前の森が別の季節で置いてあれば、替えてよいかを尋ねてから置く。</summary>
    private void PlaceFoliage(FrameworkElement Anchor)=>DccRecipeBar.Attempt(this.SayCamera,()=>{
        if(this.FoliageBar!=null){this.FoliageRecipe.Name=this.FoliageBar.AssetName;}
        if(this.SceneText() is {} Scene&&DccFoliageScene.PlacedModel(Scene,this.FoliageRecipe) is {} Old&&Old!=DccFoliageFiles.Of(this.FoliageRecipe).Model){
            DccAsk.Show(Anchor,$"シーンには「{Path.GetFileNameWithoutExtension(Old)}」が置いてあります。{DccFoliageGenerator.NameOf(this.FoliageRecipe.Season)}の姿に替えます。両方置くときは、名前を変えてください。","替える",this.SayCamera,()=>this.SaveFoliageRecipe(Place:true));
            return;
        }
        this.SaveFoliageRecipe(Place:true);
    });

    private void FoliageChanged(bool IsShape){
        this.FoliageBar?.MarkChanged();
        if(IsShape){this.FoliageModel=null;}
        this.FoliagePlan=null;
        this.RenderFoliage();
    }

    private void BuildFoliageUi(){
        this.SidePanel.Children.Add(Ui.Line("spark","植物"));
        if(this.FoliageBar!=null){
            this.SidePanel.Children.Add(this.FoliageBar);
            this.FoliageRecipe.Name=this.FoliageBar.AssetName;
        }
        this.ReadFoliageGround();
        Button Sample(string Label,string Preset)=>SampleButton(Label,Made=>this.Swap(Made,this.FoliageRecipe.ToJson()!=this.FoliageKept,()=>{
            this.FoliageBar?.MarkChanged();
            this.ShowFoliage(DccFoliageRecipe.CreatePreset(Preset,this.FoliageRecipe.Name));
        }));
        this.SidePanel.Children.Add(DccPaneParts.Pairs(Sample("見本: 広葉樹","oak"),Sample("見本: 針葉樹","pine"),Sample("見本: 桜","sakura"),Sample("見本: 低木","bush")));
        this.SidePanel.Children.Add(Card(this.FoliageReport));

        var Fields=new DccFieldGrid();
        var Shown=this.FoliageRecipe;
        void Number(string Label,float Value,double Least,double Most,double Step,bool IsShape,Action<float> Put,string Help)=>Fields.Number(Label,Value,Least,Most,Step,Next=>{Put(Next);this.FoliageChanged(IsShape);},Help);
        Fields.Wide(Ui.Line("cube","形"));
        var Kinds=Enum.GetValues<DccFoliageKind>();
        Fields.Choice("種類",[..Kinds.Select(DccFoliageGenerator.NameOf)],Array.IndexOf(Kinds,Shown.Kind),At=>{Shown.Kind=Kinds[At];this.FoliageChanged(IsShape:true);},"木や草の種類");
        var Seasons=Enum.GetValues<DccSeasonKind>();
        Fields.Choice("季節",[..Seasons.Select(DccFoliageGenerator.NameOf)],Array.IndexOf(Seasons,Shown.Season),At=>{Shown.Season=Seasons[At];this.FoliageChanged(IsShape:true);},"葉の色と、葉があるか。季節ごとに別のファイルになる");
        Number("高さ（m）",Shown.HeightMeters,0.3,20,0.1,true,Next=>Shown.HeightMeters=Next,"地面からてっぺんまで");
        Number("葉の広がり（m）",Shown.CanopyRadiusMeters,0.2,8,0.1,true,Next=>Shown.CanopyRadiusMeters=Next,"幹から葉の端まで");
        Number("枝の数",Shown.BranchCount,2,10,1,true,Next=>Shown.BranchCount=(int)Next,"多いほど葉が茂る");
        Number("形の番号",Shown.Seed,0,1_000_000,1,true,Next=>Shown.Seed=(uint)Next,"変えると、形と並びが変わる");
        Fields.Wide(Ui.Line("flow","並べ方"));
        Number("広さの 1 辺（m）",Shown.AreaMeters,0,2000,1,false,Next=>Shown.AreaMeters=Next,"0 なら 1 本だけ置く");
        Number("間（m）",Shown.SpacingMeters,0.2,200,0.1,false,Next=>Shown.SpacingMeters=Next,"隣の木との、およその間");
        Number("密度",Shown.Density,0,1,0.05,false,Next=>Shown.Density=Next,"植える所の割合。1 なら全部の場所に植える");
        Number("大きさのばらつき",Shown.SizeVariation,0,0.9,0.05,false,Next=>Shown.SizeVariation=Next,"0.2 なら、8 割から 12 割の大きさになる");
        Number("植える坂の限り（度）",Shown.MaxSlopeDegrees,0,90,1,false,Next=>Shown.MaxSlopeDegrees=Next,"これより急な坂には植えない");
        Fields.Wide(DccPaneParts.Check("幹を通り抜けられなくする",Shown.TrunkCollision,Next=>{Shown.TrunkCollision=Next;this.FoliageChanged(IsShape:false);}));
        Fields.Wide(Ui.Line("spark","風"));
        Number("風の強さ（m/s）",Shown.WindSpeedMps,0,40,0.5,true,Next=>Shown.WindSpeedMps=Next,"0 なら揺れない");
        Number("風のむら",Shown.WindTurbulence,0,1,0.05,true,Next=>Shown.WindTurbulence=Next,"大きいほど、強くなったり弱くなったりする");
        Number("風の向き（度）",Shown.WindDegrees,-360,360,5,true,Next=>Shown.WindDegrees=Next,"奥（+F）へ吹くのが 0、右（+R）へ吹くのが 90");
        this.SidePanel.Children.Add(Fields);
        var Make=Ui.PrimaryButton("save","保存してシーンに散らす");
        Make.Click+=(_,_)=>this.PlaceFoliage(Make);
        this.SidePanel.Children.Add(Make);
    }

    private void ReadFoliageGround(){
        this.FoliageGround=(Matrix4x4.Identity,null);
        this.FoliagePlan=null;
        if(this.SceneText() is {} Scene){DccRecipeBar.Attempt(this.SayCamera,()=>this.FoliageGround=DccFoliageScene.Ground(Scene,this.FoliageRecipe,this.GameDirectory()));}
    }

    private void TurnFoliage(SKPoint Move){
        this.FoliageTurn-=Move.X*0.01f;
        this.RenderFoliage();
    }

    /// <summary>左に、書き出す物と同じ形と色の木。右に、上から見た並び。</summary>
    private void RenderFoliage(){
        var Plan="";
        if(this.FoliageModel==null){
            this.FoliageModel=DccFoliageGenerator.Generate(this.FoliageRecipe);
            this.JoinFoliage(this.FoliageModel);
        }
        var Model=this.FoliageModel;
        if(this.FoliagePlan==null){
            try{this.FoliagePlan=DccFoliageScatter.Scatter(this.FoliageRecipe,this.FoliageGround.World,this.FoliageGround.Solids);}
            catch(InvalidOperationException Error){Plan=Error.Message;}
        }
        if(this.FoliagePlan!=null){Plan="並び: "+DccFoliageScene.Describe(this.FoliagePlan);}
        this.FoliageReport.Text=Model.Summary+"\n"+Plan;
        this.SummaryText.Text=Model.Summary+" · "+Plan;
        this.Paint((C,Wide,High)=>{
            using var Font=StudioPage.MakeUiFont(12f);
            using var White=new SKPaint{Color=SKColors.White,IsAntialias=true};
            using var Line=new SKPaint{Color=new SKColor(90,84,120),StrokeWidth=1f,IsAntialias=true};
            var Side=Math.Min(Wide*0.42f,High);
            var Left=Wide-Side;
            this.DrawTree(C,Left,High,Font,White,Line);
            C.DrawLine(Left,0,Left,High,Line);
            this.DrawPlan(C,Left,Side,High,Font,White,Line);
        });
    }

    /// <summary>幹と葉を 1 つの形にまとめ、頂点ごとに色を付ける。奥にある物から塗るには、全部の面を一緒に並べる必要がある。</summary>
    private void JoinFoliage(DccFoliageModel Model){
        var Places=new List<Vector3>();
        var Normals=new List<Vector3>();
        var Corners=new List<int>();
        var Tints=new List<Vector3>();
        for(var Index=0;Index<Model.Parts.Count;Index++){
            var Hex=Model.TrunkColorHex;
            if(Index>0){Hex=Model.LeafColorHex??Hex;}
            var (Red,Green,Blue)=DccAiCommandService.ParseHexColor(Hex);
            var Mesh=Model.Parts[Index].Mesh;
            Corners.AddRange(Mesh.Indices.Select(Corner=>Corner+Places.Count));
            Places.AddRange(Mesh.Positions);
            Normals.AddRange(Mesh.Normals);
            Tints.AddRange(Enumerable.Repeat(new Vector3(Red,Green,Blue)/255f,Mesh.Positions.Length));
        }
        this.FoliageMesh=new(){Positions=[..Places],Normals=[..Normals],Uvs=new Vector2[Places.Count],Indices=[..Corners]};
        this.FoliageTints=[..Tints];
    }

    private void DrawTree(SKCanvas C,float Wide,int High,SKFont Font,SKPaint White,SKPaint Line){
        var Mesh=this.FoliageMesh!;
        var Tall=Mesh.Positions.Max(static Place=>Place.Y);
        var Around=Mesh.Positions.Max(static Place=>new Vector2(Place.X,Place.Z).Length());
        var Scale=Math.Min((High-64f)/Tall,(Wide-90f)/(Around*2f));
        var (Sin,Cos)=MathF.SinCos(this.FoliageTurn);
        var Ground=High-34f;
        SKPoint At(float X,float Y)=>new(Wide*0.5f+20f+X*Scale,Ground-Y*Scale);
        C.DrawLine(0,Ground,Wide,Ground,Line);
        C.Save();
        C.ClipRect(new(0,0,Wide,Ground));
        var Forward=new Vector3(-Sin,0f,-Cos);
        DccMeshPicture.Draw(C,Mesh,default,Forward,Place=>(At(Place.X*Cos-Place.Z*Sin,Place.Y),Vector3.Dot(Place,Forward)),this.FoliageTints);
        C.Restore();
        // 高さの物差し。
        var (Foot,Head)=(At(-Around,0f),At(-Around,Tall));
        var Ruler=Math.Max(34f,Foot.X-14f);
        C.DrawLine(Ruler,Foot.Y,Ruler,Head.Y,White);
        C.DrawLine(Ruler-4,Head.Y,Ruler+4,Head.Y,White);
        C.DrawText($"{Tall:0.0}m",Ruler+6,(Foot.Y+Head.Y)*0.5f,SKTextAlign.Left,Font,White);
        C.DrawText($"{DccFoliageGenerator.NameOf(this.FoliageRecipe.Kind)}（{DccFoliageGenerator.NameOf(this.FoliageRecipe.Season)}） · 引くと回る",12,18,SKTextAlign.Left,Font,White);
        C.DrawText($"風でてっぺんが動く幅 {this.FoliageModel!.MaxWindSwayMeters*100f:0} cm",12,High-10,SKTextAlign.Left,Font,White);
    }

    private void DrawPlan(SKCanvas C,float Left,float Side,int High,SKFont Font,SKPaint White,SKPaint Line){
        C.DrawText("上から見た並び",Left+10,18,SKTextAlign.Left,Font,White);
        var Half=Math.Max(this.FoliageRecipe.AreaMeters*0.5f,this.FoliageRecipe.CanopyRadiusMeters)+this.FoliageRecipe.CanopyRadiusMeters;
        var Scale=(Side-24f)*0.5f/Half;
        var Middle=new SKPoint(Left+Side*0.5f,High*0.5f+8f);
        C.Save();
        C.ClipRect(new(Left+1,24,Left+Side,High));
        using var Frame=new SKPaint{Color=Line.Color,StrokeWidth=1f,Style=SKPaintStyle.Stroke,IsAntialias=true};
        var Edge=this.FoliageRecipe.AreaMeters*0.5f*Scale;
        C.DrawRect(new(Middle.X-Edge,Middle.Y-Edge,Middle.X+Edge,Middle.Y+Edge),Frame);
        var (Red,Green,Blue)=DccAiCommandService.ParseHexColor(this.FoliageModel!.LeafColorHex??this.FoliageModel.TrunkColorHex);
        using var Leaf=new SKPaint{Color=new SKColor(Red,Green,Blue,170),IsAntialias=true};
        foreach(var Spot in this.FoliagePlan?.Spots??[]){
            C.DrawCircle(Middle.X+Spot.Place.X*Scale,Middle.Y-Spot.Place.Z*Scale,Math.Max(1.5f,this.FoliageRecipe.CanopyRadiusMeters*Spot.Scale*Scale),Leaf);
        }
        C.Restore();
        C.DrawText($"1 辺 {this.FoliageRecipe.AreaMeters:0.#}m · {this.FoliagePlan?.Spots.Count??0} 本",Left+10,High-10,SKTextAlign.Left,Font,White);
    }
}
