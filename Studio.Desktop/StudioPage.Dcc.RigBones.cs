using AIGameEngine.Authoring.Dcc;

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
        this.RigBar=new("骨付け",this.GameDirectory,"Assets/Characters",".rig.json","Hero",Json=>this.UseRig(DccRigRecipe.ReadJson(Json)),()=>this.UseRig(DccRigRecipe.CreateDefault()),this.Notify);
        this.RigModelBox=DccPaneParts.Choices("骨を付けるモデル",[SampleName],Index=>{
            if(!this.Showing){this.ChooseRigModel(this.RigModels[Index]);}
        });
        this.FacesBackBox=DccPaneParts.Check("正面が逆を向いている",false,On=>this.ChangeRig(()=>this.Rig.FacesBack=On));
        StackPanel Ratio(string Label,double Low,double High,double Value,Action<float> Set,out Slider Slider)=>
            DccPaneParts.Slider(Label,Low,High,Value,Next=>this.ChangeRig(()=>Set((float)Next)),out Slider);
        foreach(var Item in new UIElement[]{
            Ui.Line("rig","骨を付ける"),this.RigBar,
            DccPaneParts.Note("骨を付けるモデル"),this.RigModelBox,
            Ui.Button("folder","ほかの GLB を選ぶ",()=>this.PickModel(Path=>{
                this.ChooseRigModel(Path);
                this.RigModels=this.FillModels(this.RigModelBox,Path,WithBones:false);
            })),
            this.FacesBackBox,
            Ratio("仕上がりの身長（m。0 は元のまま）",0,3,0,Value=>this.Rig.HeightMeters=Value,out this.RigHeight),
            Ratio("脚の付け根の高さ",0.3,0.7,0.5,Value=>this.Rig.HipRatio=Value,out this.HipSlider),
            Ratio("肩の高さ",0.55,0.95,0.81,Value=>{
                this.Rig.ShoulderRatio=Value;
                if(this.Rig.NeckRatio<Value){this.ShowValues(()=>this.NeckSlider.Value=this.Rig.NeckRatio=Value);}
            },out this.ShoulderSlider),
            Ratio("首の高さ",0.55,0.97,0.86,Value=>{
                this.Rig.NeckRatio=Value;
                if(this.Rig.ShoulderRatio>Value){this.ShowValues(()=>this.ShoulderSlider.Value=this.Rig.ShoulderRatio=Math.Min(Value,0.95f));}
            },out this.NeckSlider),
            Ratio("関節の折れ方（大きいほど、はっきり）",1,6,2,Value=>this.Rig.Sharpness=Value,out this.SharpSlider),
            DccPaneParts.Check("歩かせて確かめる",false,On=>{
                this.Walking=On;
                if(On){this.StartWalking();}else{this.ShowTab();}
            }),
            DccPaneParts.Note("高さは、身長を 1 としたときの割合です。線が腕や脚の中を通るように合わせてください。絵は、引くと回り、ホイールで近づきます。")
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
        this.SummaryText.Text="骨を付けています…";
    }

    private void ChooseRigModel(string Path)=>this.ChangeRig(()=>this.Rig.SourceModel=Path);

    private void ChangeRig(Action Work){
        if(this.Showing){return;}
        Work();
        this.RigBar.MarkChanged();
        this.RigChangedAt=DateTime.UtcNow;
        this.SummaryText.Text="骨を付け直しています…";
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
