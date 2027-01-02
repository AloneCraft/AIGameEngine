using System.Numerics;
using AIGameEngine.Authoring.Dcc;
using SkiaSharp;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>植物の画面。形と季節を決め、シーンの地面に散らして置く。</summary>
internal sealed partial class DccNextGenSuitePane{
    private DccFoliageRecipe FoliageRecipe=DccFoliageRecipe.CreatePreset("oak",T("植物","Plants","Plantas","植物","식물"));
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
            DccAsk.Show(Anchor,T($"シーンには「{Path.GetFileNameWithoutExtension(Old)}」が置いてあります。{DccFoliageGenerator.NameOf(this.FoliageRecipe.Season)}の姿に替えます。両方置くときは、名前を変えてください。",$"The scene has “{Path.GetFileNameWithoutExtension(Old)}” placed. It will be changed to the {DccFoliageGenerator.NameOf(this.FoliageRecipe.Season)} look. To keep both, change the name.",$"La escena tiene «{Path.GetFileNameWithoutExtension(Old)}». Se cambiará al aspecto de {DccFoliageGenerator.NameOf(this.FoliageRecipe.Season)}. Para tener ambos, cambie el nombre.",$"场景中放有“{Path.GetFileNameWithoutExtension(Old)}”。将替换为{DccFoliageGenerator.NameOf(this.FoliageRecipe.Season)}的样子。要两者都放，请改名。",$"씬에 ‘{Path.GetFileNameWithoutExtension(Old)}’이(가) 있습니다. {DccFoliageGenerator.NameOf(this.FoliageRecipe.Season)} 모습으로 바꿉니다. 둘 다 두려면 이름을 바꾸세요."),T("替える","Replace","Cambiar","替换","바꾸기"),this.SayCamera,()=>this.SaveFoliageRecipe(Place:true));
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
        this.SidePanel.Children.Add(Ui.Line("spark",T("植物","Plant","Planta","植物","식물")));
        if(this.FoliageBar!=null){
            this.SidePanel.Children.Add(this.FoliageBar);
            this.FoliageRecipe.Name=this.FoliageBar.AssetName;
        }
        this.ReadFoliageGround();
        Button Sample(string Label,string Preset)=>SampleButton(Label,Made=>this.Swap(Made,this.FoliageRecipe.ToJson()!=this.FoliageKept,()=>{
            this.FoliageBar?.MarkChanged();
            this.ShowFoliage(DccFoliageRecipe.CreatePreset(Preset,this.FoliageRecipe.Name));
        }));
        this.SidePanel.Children.Add(DccPaneParts.Pairs(Sample(T("見本: 広葉樹","Sample: Broadleaf","Ejemplo: frondoso","示例：阔叶树","예시: 활엽수"),"oak"),Sample(T("見本: 針葉樹","Sample: Conifer","Ejemplo: conífera","示例：针叶树","예시: 침엽수"),"pine"),Sample(T("見本: 桜","Sample: Sakura","Ejemplo: cerezo","示例：樱花","예시: 벚나무"),"sakura"),Sample(T("見本: 低木","Sample: Shrub","Ejemplo: arbusto","示例：灌木","예시: 관목"),"bush")));
        this.SidePanel.Children.Add(Card(this.FoliageReport));

        var Fields=new DccFieldGrid();
        var Shown=this.FoliageRecipe;
        void Number(string Label,float Value,double Least,double Most,double Step,bool IsShape,Action<float> Put,string Help)=>Fields.Number(Label,Value,Least,Most,Step,Next=>{Put(Next);this.FoliageChanged(IsShape);},Help);
        Fields.Wide(Ui.Line("cube",T("形","Shape","Forma","形状","모양")));
        var Kinds=Enum.GetValues<DccFoliageKind>();
        Fields.Choice(T("種類","Type","Tipo","种类","종류"),[..Kinds.Select(DccFoliageGenerator.NameOf)],Array.IndexOf(Kinds,Shown.Kind),At=>{Shown.Kind=Kinds[At];this.FoliageChanged(IsShape:true);},T("木や草の種類","Type of tree or grass","Tipo de árbol o hierba","树或草的种类","나무나 풀의 종류"));
        var Seasons=Enum.GetValues<DccSeasonKind>();
        Fields.Choice(T("季節","Season","Estación","季节","계절"),[..Seasons.Select(DccFoliageGenerator.NameOf)],Array.IndexOf(Seasons,Shown.Season),At=>{Shown.Season=Seasons[At];this.FoliageChanged(IsShape:true);},T("葉の色と、葉があるか。季節ごとに別のファイルになる","Leaf color and presence. Each season is saved as a separate file","Color y presencia de hojas. Cada estación es un archivo aparte","叶色与有无叶子。各季节保存为不同文件","잎 색과 잎 유무. 계절마다 다른 파일이 됨"));
        Number(T("高さ（m）","Height (m)","Altura (m)","高度（m）","높이(m)"),Shown.HeightMeters,0.3,20,0.1,true,Next=>Shown.HeightMeters=Next,T("地面からてっぺんまで","From ground to top","Del suelo a la copa","从地面到顶端","땅에서 꼭대기까지"));
        Number(T("葉の広がり（m）","Canopy radius (m)","Radio de copa (m)","枝叶半径（m）","잎 퍼짐(m)"),Shown.CanopyRadiusMeters,0.2,8,0.1,true,Next=>Shown.CanopyRadiusMeters=Next,T("幹から葉の端まで","From trunk to leaf edge","Del tronco al borde de las hojas","从树干到叶缘","줄기에서 잎 끝까지"));
        Number(T("枝の数","Branches","Ramas","树枝数","가지 수"),Shown.BranchCount,2,10,1,true,Next=>Shown.BranchCount=(int)Next,T("多いほど葉が茂る","More means denser foliage","Más ramas, más follaje","越多枝叶越茂密","많을수록 잎이 무성"));
        Number(T("形の番号","Shape seed","Semilla de forma","形状编号","모양 번호"),Shown.Seed,0,1_000_000,1,true,Next=>Shown.Seed=(uint)Next,T("変えると、形と並びが変わる","Changing it changes shape and layout","Al cambiarla cambian forma y disposición","改变后形状和排列会变","바꾸면 모양과 배치가 바뀜"));
        Fields.Wide(Ui.Line("flow",T("並べ方","Layout","Disposición","排布","배치")));
        Number(T("広さの 1 辺（m）","Area side (m)","Lado del área (m)","范围边长（m）","넓이 한 변(m)"),Shown.AreaMeters,0,2000,1,false,Next=>Shown.AreaMeters=Next,T("0 なら 1 本だけ置く","0 places a single one","Con 0 se coloca solo uno","0 表示只放一棵","0이면 하나만 배치"));
        Number(T("間（m）","Spacing (m)","Separación (m)","间距（m）","간격(m)"),Shown.SpacingMeters,0.2,200,0.1,false,Next=>Shown.SpacingMeters=Next,T("隣の木との、およその間","Approximate distance to neighboring trees","Distancia aproximada entre árboles","与相邻树木的大致间距","옆 나무와의 대략적인 간격"));
        Number(T("密度","Density","Densidad","密度","밀도"),Shown.Density,0,1,0.05,false,Next=>Shown.Density=Next,T("植える所の割合。1 なら全部の場所に植える","Share of spots planted. 1 plants everywhere","Proporción de puntos plantados. 1 = todos","种植位置的比例。1 表示全部种植","심는 곳의 비율. 1이면 모든 곳"));
        Number(T("大きさのばらつき","Size variation","Variación de tamaño","大小差异","크기 편차"),Shown.SizeVariation,0,0.9,0.05,false,Next=>Shown.SizeVariation=Next,T("0.2 なら、8 割から 12 割の大きさになる","0.2 gives sizes from 80% to 120%","Con 0.2, tamaños del 80 % al 120 %","0.2 表示大小为 8 成到 12 成","0.2면 80%~120% 크기"));
        Number(T("植える坂の限り（度）","Max planting slope (deg)","Pendiente máxima (°)","种植坡度上限（度）","심는 경사 한계(도)"),Shown.MaxSlopeDegrees,0,90,1,false,Next=>Shown.MaxSlopeDegrees=Next,T("これより急な坂には植えない","Not planted on steeper slopes","No se planta en pendientes mayores","更陡的坡上不种","이보다 가파른 경사에는 심지 않음"));
        Fields.Wide(DccPaneParts.Check(T("幹を通り抜けられなくする","Make trunks solid","Troncos sólidos","树干不可穿过","줄기 통과 불가"),Shown.TrunkCollision,Next=>{Shown.TrunkCollision=Next;this.FoliageChanged(IsShape:false);}));
        Fields.Wide(Ui.Line("spark",T("風","Wind","Viento","风","바람")));
        Number(T("風の強さ（m/s）","Wind speed (m/s)","Velocidad del viento (m/s)","风速（m/s）","바람 세기(m/s)"),Shown.WindSpeedMps,0,40,0.5,true,Next=>Shown.WindSpeedMps=Next,T("0 なら揺れない","0 means no sway","Con 0 no se mueve","0 表示不摇动","0이면 흔들리지 않음"));
        Number(T("風のむら","Turbulence","Turbulencia","风的变化","바람 불규칙"),Shown.WindTurbulence,0,1,0.05,true,Next=>Shown.WindTurbulence=Next,T("大きいほど、強くなったり弱くなったりする","Higher makes it gust stronger and weaker","Cuanto más alto, más cambia de fuerza","越大风力忽强忽弱越明显","클수록 세졌다 약해졌다 함"));
        Number(T("風の向き（度）","Wind direction (deg)","Dirección del viento (°)","风向（度）","바람 방향(도)"),Shown.WindDegrees,-360,360,5,true,Next=>Shown.WindDegrees=Next,T("奥（+F）へ吹くのが 0、右（+R）へ吹くのが 90","0 blows away (+F), 90 blows right (+R)","0 sopla al fondo (+F), 90 a la derecha (+R)","吹向远处（+F）为 0，向右（+R）为 90","안쪽(+F)으로 불면 0, 오른쪽(+R)은 90"));
        this.SidePanel.Children.Add(Fields);
        var Make=Ui.PrimaryButton("save",T("保存してシーンに散らす","Save and scatter in scene","Guardar y esparcir en escena","保存并散布到场景","저장하고 씬에 흩뿌리기"));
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
        if(this.FoliagePlan!=null){Plan=T("並び: ","Layout: ","Disposición: ","排布：","배치: ")+DccFoliageScene.Describe(this.FoliagePlan);}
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
        C.DrawText(T($"{DccFoliageGenerator.NameOf(this.FoliageRecipe.Kind)}（{DccFoliageGenerator.NameOf(this.FoliageRecipe.Season)}） · 引くと回る",$"{DccFoliageGenerator.NameOf(this.FoliageRecipe.Kind)} ({DccFoliageGenerator.NameOf(this.FoliageRecipe.Season)}) · drag to rotate",$"{DccFoliageGenerator.NameOf(this.FoliageRecipe.Kind)} ({DccFoliageGenerator.NameOf(this.FoliageRecipe.Season)}) · arrastre para girar",$"{DccFoliageGenerator.NameOf(this.FoliageRecipe.Kind)}（{DccFoliageGenerator.NameOf(this.FoliageRecipe.Season)}） · 拖动旋转",$"{DccFoliageGenerator.NameOf(this.FoliageRecipe.Kind)}({DccFoliageGenerator.NameOf(this.FoliageRecipe.Season)}) · 끌면 회전"),12,18,SKTextAlign.Left,Font,White);
        C.DrawText(T($"風でてっぺんが動く幅 {this.FoliageModel!.MaxWindSwayMeters*100f:0} cm",$"Top sway from wind: {this.FoliageModel!.MaxWindSwayMeters*100f:0} cm",$"Vaivén de la copa: {this.FoliageModel!.MaxWindSwayMeters*100f:0} cm",$"风使顶端摆动 {this.FoliageModel!.MaxWindSwayMeters*100f:0} cm",$"바람에 꼭대기가 흔들리는 폭 {this.FoliageModel!.MaxWindSwayMeters*100f:0} cm"),12,High-10,SKTextAlign.Left,Font,White);
    }

    private void DrawPlan(SKCanvas C,float Left,float Side,int High,SKFont Font,SKPaint White,SKPaint Line){
        C.DrawText(T("上から見た並び","Layout from above","Vista desde arriba","俯视排布","위에서 본 배치"),Left+10,18,SKTextAlign.Left,Font,White);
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
        C.DrawText(T($"1 辺 {this.FoliageRecipe.AreaMeters:0.#}m · {this.FoliagePlan?.Spots.Count??0} 本",$"Side {this.FoliageRecipe.AreaMeters:0.#}m · {this.FoliagePlan?.Spots.Count??0}",$"Lado {this.FoliageRecipe.AreaMeters:0.#} m · {this.FoliagePlan?.Spots.Count??0}",$"边长 {this.FoliageRecipe.AreaMeters:0.#}m · {this.FoliagePlan?.Spots.Count??0} 棵",$"한 변 {this.FoliageRecipe.AreaMeters:0.#}m · {this.FoliagePlan?.Spots.Count??0}그루"),Left+10,High-10,SKTextAlign.Left,Font,White);
    }
}
