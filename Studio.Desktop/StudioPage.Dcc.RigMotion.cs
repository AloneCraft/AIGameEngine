using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Xaml.Automation;

namespace AIGameEngine.Studio;

/// <summary>待機・歩き・走り・攻撃を動かし、切り替えの時間と足音を決める画面。</summary>
internal sealed partial class DccRigPane{
    private static readonly (string Label,DccMotionStateKind Kind)[] Motions=[("待機",DccMotionStateKind.Idle),("歩き",DccMotionStateKind.Walk),("走り",DccMotionStateKind.Run),("攻撃",DccMotionStateKind.Attack)];
    private static readonly string[] GroundLabels=["石","金属","草"];

    private DccLocomotionGraph Graph=DccLocomotionGraph.CreateDefault();
    private DccRecipeBar MotionBar=null!;
    private ComboBox MotionModelBox=null!,FromBox=null!,ToBox=null!,GroundBox=null!;
    private CheckBox GroundingBox=null!;
    private Slider BlendSlider=null!,StepVolume=null!;
    private string[] MotionModels=[""];
    private (DccMotionStateKind Next,DateTime At)? Trial;

    private void BuildMotionPanel(){
        this.MotionBar=new("動き",this.GameDirectory,"Assets/Motions",".locomotion.json","HeroLocomotion",Json=>this.UseGraph(DccLocomotionGraph.ReadJson(Json)),()=>this.UseGraph(DccLocomotionGraph.CreateDefault()),this.Notify);
        this.MotionModelBox=DccPaneParts.Choices("動かすキャラクター",[SampleName],Index=>this.ChangeMotion(()=>{
            this.Graph.Model=this.MotionModels[Index];
            this.ShowTab();
        }));
        this.FromBox=DccPaneParts.Choices("切り替える前の動き",Motions.Select(static Entry=>Entry.Label),_=>this.ShowBlend());
        this.ToBox=DccPaneParts.Choices("切り替えた後の動き",Motions.Select(static Entry=>Entry.Label),_=>this.ShowBlend());
        this.ShowValues(()=>this.ToBox.SelectedIndex=1);
        this.GroundBox=DccPaneParts.Choices("足音の地面材質",GroundLabels,Index=>this.ChangeMotion(()=>this.Graph.GroundMaterialTag=DccLocomotionGraph.GroundMaterials[Index]));
        this.GroundingBox=DccPaneParts.Check("足を地面に合わせる",true,On=>this.ChangeMotion(()=>this.Graph.FootGroundingEnabled=On));
        foreach(var Item in new UIElement[]{
            Ui.Line("run","動き"),this.MotionBar,
            DccPaneParts.Note("動かすキャラクター"),this.MotionModelBox,
            MotionButtons(Kind=>{
                this.Trial=null;
                this.Session.RequestState(Kind);
                this.SummaryText.Text=$"{LabelOf(Kind)}を試しています。";
            }),
            this.GroundingBox,
            Ui.Line("motion","切り替えの時間"),
            Pair(this.FromBox,this.ToBox),
            DccPaneParts.Slider("切り替えにかける時間（秒）",0.02,1,0.16,Value=>this.ChangeMotion(()=>{
                var (From,To)=this.ChosenPair();
                if(From!=To){this.Graph.SetBlendDuration(From,To,(float)Value);}
            }),out this.BlendSlider),
            Ui.Button("run","この切り替えを見る",()=>{
                var (From,To)=this.ChosenPair();
                if(From==To){
                    this.Report("前と後に、違う動きを選んでください。");
                    return;
                }
                this.Session.RequestState(From);
                // 攻撃は 1 回で終わるので、振っている間に切り替える。
                this.Trial=(To,DateTime.UtcNow.AddSeconds(From==DccMotionStateKind.Attack?0.35:1.1));
                this.SummaryText.Text=$"{LabelOf(From)} → {LabelOf(To)}：{this.Graph.GetBlendDuration(From,To):0.00} 秒で切り替えます。";
            }),
            Ui.Line("sound","足音"),this.GroundBox,
            DccPaneParts.Slider("足音の大きさ",0,1,this.Graph.FootstepVolume,Value=>this.ChangeMotion(()=>this.Graph.FootstepVolume=(float)Value),out this.StepVolume),
            Ui.Button("sound","足音を聞く",()=>DccRecipeBar.Attempt(this.Report,this.HearStep))
        }){this.MotionPanel.Children.Add(Item);}
    }

    private static string LabelOf(DccMotionStateKind Kind)=>Motions.First(Entry=>Entry.Kind==Kind).Label;

    private (DccMotionStateKind From,DccMotionStateKind To) ChosenPair()=>(Motions[this.FromBox.SelectedIndex].Kind,Motions[this.ToBox.SelectedIndex].Kind);

    private static Grid Pair(FrameworkElement Left,FrameworkElement Right){
        var Row=new Grid{ColumnSpacing=UiScale.Gap};
        foreach(var (Item,Column) in new[]{(Left,0),(Right,1)}){
            Row.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
            Item.MinWidth=0;
            Item.HorizontalAlignment=HorizontalAlignment.Stretch;
            Grid.SetColumn(Item,Column);
            Row.Children.Add(Item);
        }
        return Row;
    }

    private static StackPanel MotionButtons(Action<DccMotionStateKind> Play,string Purpose=""){
        var Rows=new StackPanel{Spacing=UiScale.Gap};
        foreach(var Two in Motions.Chunk(2)){
            Button Make((string Label,DccMotionStateKind Kind) Entry){
                var Icon="motion";
                if(Entry.Kind==DccMotionStateKind.Attack){Icon="target";}
                var Result=Ui.Button(Icon,Entry.Label,()=>Play(Entry.Kind));
                AutomationProperties.SetName(Result,Entry.Label+Purpose);
                return Result;
            }
            Rows.Children.Add(Pair(Make(Two[0]),Make(Two[1])));
        }
        return Rows;
    }

    private void UseGraph(DccLocomotionGraph Next){
        this.Graph=Next;
        this.ShowValues(()=>{
            this.GroundBox.SelectedIndex=Array.IndexOf(DccLocomotionGraph.GroundMaterials,Next.GroundMaterialTag);
            this.GroundingBox.IsChecked=Next.FootGroundingEnabled;
            this.StepVolume.Value=Next.FootstepVolume;
        });
        this.ShowBlend();
        this.ShowTab();
    }

    private void ShowBlend(){
        if(this.BlendSlider==null){return;}
        var (From,To)=this.ChosenPair();
        this.BlendSlider.IsEnabled=From!=To;
        if(From!=To){this.ShowValues(()=>this.BlendSlider.Value=this.Graph.GetBlendDuration(From,To));}
    }

    private void ShowMotion(){
        this.Trial=null;
        this.Session=new(this.Graph);
        this.MotionModels=this.FillModels(this.MotionModelBox,this.Graph.Model,WithBones:true);
        this.UseModel(DccAssetBridge.ReadCharacter(this.GameDirectory(),this.Graph.Model));
        if(!this.Figure!.CanMove){
            this.Report("このモデルの骨には、動きを付けられません。「自動リグ」で骨を付けたモデルを選んでください。");
            return;
        }
        this.SummaryText.Text="動きのボタンを押すと、切り替わります。";
    }

    private void ChangeMotion(Action Work){
        if(this.Showing){return;}
        this.MotionBar.MarkChanged();
        Work();
    }

    private void ContinueTrial(){
        if(this.Trial is not {} Waiting||DateTime.UtcNow<Waiting.At){return;}
        this.Trial=null;
        this.Session.RequestState(Waiting.Next);
    }

    private void HearStep(){
        var Pcm=DccLocomotionPreviewSession.SynthesizeFootstep(this.Graph.GroundMaterialTag,6.5f);
        for(var Index=0;Index<Pcm.Length;Index++){Pcm[Index]*=this.Graph.FootstepVolume;}
        StudioAudio.Preview(Pcm,DccAudioSynthEngine.DefaultSampleRate,Loop:false);
    }

    private void SaveMotionNow(bool Place)=>this.MotionBar.Save(Name=>{
        this.Graph.Name=Name;
        this.Report(DccPaneParts.SavedText(this.SaveMotion(this.Graph,Place),Place));
    });
}
