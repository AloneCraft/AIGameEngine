using AIGameEngine.Authoring.Dcc;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>骨の無いモデルに、骨と重みを付ける画面。</summary>
internal sealed partial class DccRigPane{
    private DccRigRecipe Rig=DccRigRecipe.CreateDefault();
    private DccRecipeBar RigBar=null!;
    private ComboBox RigModelBox=null!;
    private CheckBox FacesBackBox=null!;
    private Slider RigHeight=null!,HipSlider=null!,ShoulderSlider=null!,NeckSlider=null!,SharpSlider=null!;
    private string[] RigModels=[""];
    private DateTime? RigChangedAt;
    private bool RigBuilding,Walking;

    private void BuildRigPanel(){
        this.RigBar=new(T("骨付け","Rigging","Rigging","骨骼绑定","리깅"),this.GameDirectory,"Assets/Characters",".rig.json","Hero",Json=>this.UseRig(DccRigRecipe.ReadJson(Json)),()=>this.UseRig(DccRigRecipe.CreateDefault()),this.Notify);
        this.RigModelBox=DccPaneParts.Choices(T("骨を付けるモデル","Model to rig","Modelo a riggear","要绑定骨骼的模型","뼈를 붙일 모델"),[SampleName],Index=>{
            if(!this.Showing){this.ChooseRigModel(this.RigModels[Index]);}
        });
        this.FacesBackBox=DccPaneParts.Check(T("正面が逆を向いている","Front faces backwards","El frente mira al revés","正面朝向相反","정면이 반대를 향함"),false,On=>this.ChangeRig(()=>this.Rig.FacesBack=On));
        StackPanel Ratio(string Label,double Low,double High,double Value,Action<float> Set,out Slider Slider)=>
            DccPaneParts.Slider(Label,Low,High,Value,Next=>this.ChangeRig(()=>Set((float)Next)),out Slider);
        foreach(var Item in new UIElement[]{
            Ui.Line("rig",T("骨を付ける","Rig","Añadir huesos","绑定骨骼","뼈 붙이기")),this.RigBar,
            DccPaneParts.Note(T("骨を付けるモデル","Model to rig","Modelo a riggear","要绑定骨骼的模型","뼈를 붙일 모델")),this.RigModelBox,
            Ui.Button("folder",T("ほかの GLB を選ぶ","Choose another GLB","Elegir otro GLB","选择其他 GLB","다른 GLB 선택"),()=>this.PickModel(Path=>{
                this.ChooseRigModel(Path);
                this.RigModels=this.FillModels(this.RigModelBox,Path,WithBones:false);
            })),
            this.FacesBackBox,
            Ratio(T("仕上がりの身長（m。0 は元のまま）","Final height (m; 0 keeps original)","Altura final (m; 0 = original)","成品身高（m，0 为保持原样）","완성 키(m. 0은 원래대로)"),0,3,0,Value=>this.Rig.HeightMeters=Value,out this.RigHeight),
            Ratio(T("脚の付け根の高さ","Hip joint height","Altura de la cadera","腿根高度","다리 시작 높이"),0.3,0.7,0.5,Value=>this.Rig.HipRatio=Value,out this.HipSlider),
            Ratio(T("肩の高さ","Shoulder height","Altura de hombros","肩部高度","어깨 높이"),0.55,0.95,0.81,Value=>{
                this.Rig.ShoulderRatio=Value;
                if(this.Rig.NeckRatio<Value){this.ShowValues(()=>this.NeckSlider.Value=this.Rig.NeckRatio=Value);}
            },out this.ShoulderSlider),
            Ratio(T("首の高さ","Neck height","Altura del cuello","颈部高度","목 높이"),0.55,0.97,0.86,Value=>{
                this.Rig.NeckRatio=Value;
                if(this.Rig.ShoulderRatio>Value){this.ShowValues(()=>this.ShoulderSlider.Value=this.Rig.ShoulderRatio=Math.Min(Value,0.95f));}
            },out this.NeckSlider),
            Ratio(T("関節の折れ方（大きいほど、はっきり）","Joint sharpness (higher is crisper)","Flexión articular (más = más marcada)","关节弯折方式（越大越分明）","관절 꺾임(클수록 뚜렷)"),1,6,2,Value=>this.Rig.Sharpness=Value,out this.SharpSlider),
            DccPaneParts.Check(T("歩かせて確かめる","Check by walking","Probar caminando","走动检查","걷게 해서 확인"),false,On=>{
                this.Walking=On;
                if(On){this.StartWalking();}else{this.ShowTab();}
            }),
            DccPaneParts.Note(T("高さは、身長を 1 としたときの割合です。線が腕や脚の中を通るように合わせてください。絵は、引くと回り、ホイールで近づきます。","Heights are ratios of body height (=1). Adjust so the lines run inside the arms and legs. Drag the view to rotate; wheel to zoom.","Las alturas son proporciones de la estatura (=1). Ajusta para que las líneas pasen por dentro de brazos y piernas. Arrastra para girar; rueda para acercar.","高度为以身高为 1 的比例。请调整使线穿过手臂和腿内部。拖动画面旋转，滚轮拉近。","높이는 키를 1로 한 비율입니다. 선이 팔과 다리 안을 지나도록 맞추세요. 그림은 끌면 회전하고 휠로 가까워집니다."))
        }){this.RigPanel.Children.Add(Item);}
    }

    private void UseRig(DccRigRecipe Next){
        this.Rig=Next;
        this.ShowValues(()=>{
            this.FacesBackBox.IsChecked=Next.FacesBack;
            this.RigHeight.Value=Next.HeightMeters;
            this.HipSlider.Value=Next.HipRatio;
            this.ShoulderSlider.Value=Next.ShoulderRatio;
            this.NeckSlider.Value=Next.NeckRatio;
            this.SharpSlider.Value=Next.Sharpness;
        });
        this.ShowTab();
    }

    private void StartWalking(){
        this.Session=new(DccLocomotionGraph.CreateDefault());
        this.Session.RequestState(DccMotionStateKind.Walk);
    }

    private void ShowRig(){
        if(this.Walking){this.StartWalking();}
        this.RigModels=this.FillModels(this.RigModelBox,this.Rig.SourceModel,WithBones:false);
        this.RigChangedAt=DateTime.MinValue;
        this.SummaryText.Text=T("骨を付けています…","Rigging…","Añadiendo huesos…","正在绑定骨骼…","뼈를 붙이는 중…");
    }

    private void ChooseRigModel(string Path)=>this.ChangeRig(()=>this.Rig.SourceModel=Path);

    private void ChangeRig(Action Work){
        if(this.Showing){return;}
        Work();
        this.RigBar.MarkChanged();
        this.RigChangedAt=DateTime.UtcNow;
        this.SummaryText.Text=T("骨を付け直しています…","Re-rigging…","Volviendo a añadir huesos…","正在重新绑定骨骼…","뼈를 다시 붙이는 중…");
    }

    /// <summary>つまみが止まったら、裏で骨を付け直す。頂点の多いモデルでも、画面を止めない。</summary>
    private async void ContinueRig(){
        if(this.RigBuilding||this.RigChangedAt is not {} At||DateTime.UtcNow-At<TimeSpan.FromMilliseconds(250)){return;}
        this.RigChangedAt=null;
        this.RigBuilding=true;
        try{
            var Recipe=DccRigRecipe.ReadJson(this.Rig.ToJson());
            var Folder=this.GameDirectory();
            var Result=await Task.Run(()=>DccAssetBridge.BuildRig(Folder,Recipe));
            if(this.Tab!=0){return;}
            this.UseModel(Result.Model);
            this.SummaryText.Text=Result.Report.Summary;
        }catch(Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            if(this.Tab!=0){return;}
            this.Figure=null;
            this.Dirty=true;
            this.Report(Error.Message);
        }finally{this.RigBuilding=false;}
    }

    private void SaveRigNow(bool Place)=>this.RigBar.Save(Name=>{
        this.Rig.Name=Name;
        var (Saved,Placed,Report)=this.SaveRig(this.Rig,Place);
        this.Report(DccPaneParts.SavedText((Saved,Placed),Place)+" · "+Report.Summary);
    });
}
