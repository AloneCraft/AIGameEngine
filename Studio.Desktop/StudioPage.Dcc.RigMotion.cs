using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Xaml.Automation;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>待機・歩き・走り・攻撃を動かし、切り替えの時間と足音を決める画面。</summary>
internal sealed partial class DccRigPane{
    private static (string Label,DccMotionStateKind Kind)[] Motions=>[(T("待機","Idle","Reposo","待机","대기"),DccMotionStateKind.Idle),(T("歩き","Walk","Caminar","行走","걷기"),DccMotionStateKind.Walk),(T("走り","Run","Correr","奔跑","달리기"),DccMotionStateKind.Run),(T("攻撃","Attack","Ataque","攻击","공격"),DccMotionStateKind.Attack)];
    private static string[] GroundLabels=>[T("石","Stone","Piedra","石头","돌"),T("金属","Metal","Metal","金属","금속"),T("草","Grass","Hierba","草","풀")];

    private DccLocomotionGraph Graph=DccLocomotionGraph.CreateDefault();
    private DccRecipeBar MotionBar=null!;
    private ComboBox MotionModelBox=null!,FromBox=null!,ToBox=null!,GroundBox=null!;
    private CheckBox GroundingBox=null!;
    private Slider BlendSlider=null!,StepVolume=null!;
    private string[] MotionModels=[""];
    private (DccMotionStateKind Next,DateTime At)? Trial;

    private void BuildMotionPanel(){
        this.MotionBar=new(T("動き","Motion","Movimiento","动作","움직임"),this.GameDirectory,"Assets/Motions",".locomotion.json","HeroLocomotion",Json=>this.UseGraph(DccLocomotionGraph.ReadJson(Json)),()=>this.UseGraph(DccLocomotionGraph.CreateDefault()),this.Notify);
        this.MotionModelBox=DccPaneParts.Choices(T("動かすキャラクター","Character to animate","Personaje","要驱动的角色","움직일 캐릭터"),[SampleName],Index=>this.ChangeMotion(()=>{
            this.Graph.Model=this.MotionModels[Index];
            this.ShowTab();
        }));
        this.FromBox=DccPaneParts.Choices(T("切り替える前の動き","Motion before switch","Movimiento anterior","切换前动作","전환 전 움직임"),Motions.Select(static Entry=>Entry.Label),_=>this.ShowBlend());
        this.ToBox=DccPaneParts.Choices(T("切り替えた後の動き","Motion after switch","Movimiento posterior","切换后动作","전환 후 움직임"),Motions.Select(static Entry=>Entry.Label),_=>this.ShowBlend());
        this.ShowValues(()=>this.ToBox.SelectedIndex=1);
        this.GroundBox=DccPaneParts.Choices(T("足音の地面材質","Footstep ground material","Material del suelo (pasos)","脚步声地面材质","발소리 지면 재질"),GroundLabels,Index=>this.ChangeMotion(()=>this.Graph.GroundMaterialTag=DccLocomotionGraph.GroundMaterials[Index]));
        this.GroundingBox=DccPaneParts.Check(T("足を地面に合わせる","Fit feet to ground","Pies al suelo","脚贴合地面","발을 지면에 맞춤"),true,On=>this.ChangeMotion(()=>this.Graph.FootGroundingEnabled=On));
        foreach(var Item in new UIElement[]{
            Ui.Line("run",T("動き","Motion","Movimiento","动作","움직임")),this.MotionBar,
            DccPaneParts.Note(T("動かすキャラクター","Character to animate","Personaje","要驱动的角色","움직일 캐릭터")),this.MotionModelBox,
            MotionButtons(Kind=>{
                this.Trial=null;
                this.Session.RequestState(Kind);
                this.SummaryText.Text=T($"{LabelOf(Kind)}を試しています。",$"Testing {LabelOf(Kind)}.",$"Probando {LabelOf(Kind)}.",$"正在试用“{LabelOf(Kind)}”。",$"{LabelOf(Kind)}을(를) 시험 중입니다.");
            }),
            this.GroundingBox,
            Ui.Line("motion",T("切り替えの時間","Transition time","Tiempo de transición","切换时间","전환 시간")),
            Pair(this.FromBox,this.ToBox),
            DccPaneParts.Slider(T("切り替えにかける時間（秒）","Transition duration (s)","Duración de transición (s)","切换用时（秒）","전환에 걸리는 시간(초)"),0.02,1,0.16,Value=>this.ChangeMotion(()=>{
                var (From,To)=this.ChosenPair();
                if(From!=To){this.Graph.SetBlendDuration(From,To,(float)Value);}
            }),out this.BlendSlider),
            Ui.Button("run",T("この切り替えを見る","View this transition","Ver transición","查看此切换","이 전환 보기"),()=>{
                var (From,To)=this.ChosenPair();
                if(From==To){
                    this.Report(T("前と後に、違う動きを選んでください。","Choose different motions before and after.","Elige movimientos distintos antes y después.","前后请选择不同的动作。","전과 후에 다른 움직임을 선택하세요."));
                    return;
                }
                this.Session.RequestState(From);
                // 攻撃は 1 回で終わるので、振っている間に切り替える。
                this.Trial=(To,DateTime.UtcNow.AddSeconds(From==DccMotionStateKind.Attack?0.35:1.1));
                this.SummaryText.Text=T($"{LabelOf(From)} → {LabelOf(To)}：{this.Graph.GetBlendDuration(From,To):0.00} 秒で切り替えます。",$"{LabelOf(From)} → {LabelOf(To)}: switching over {this.Graph.GetBlendDuration(From,To):0.00} s.",$"{LabelOf(From)} → {LabelOf(To)}: transición en {this.Graph.GetBlendDuration(From,To):0.00} s.",$"{LabelOf(From)} → {LabelOf(To)}：用 {this.Graph.GetBlendDuration(From,To):0.00} 秒切换。",$"{LabelOf(From)} → {LabelOf(To)}: {this.Graph.GetBlendDuration(From,To):0.00}초에 전환합니다.");
            }),
            Ui.Line("sound",T("足音","Footsteps","Pasos","脚步声","발소리")),this.GroundBox,
            DccPaneParts.Slider(T("足音の大きさ","Footstep volume","Volumen de pasos","脚步声音量","발소리 크기"),0,1,this.Graph.FootstepVolume,Value=>this.ChangeMotion(()=>this.Graph.FootstepVolume=(float)Value),out this.StepVolume),
            Ui.Button("sound",T("足音を聞く","Play footstep","Oír pasos","试听脚步声","발소리 듣기"),()=>DccRecipeBar.Attempt(this.Report,this.HearStep))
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
            this.Report(T("このモデルの骨には、動きを付けられません。「自動リグ」で骨を付けたモデルを選んでください。","This model's bones cannot be animated. Choose a model rigged with auto rig.","No se puede animar el esqueleto de este modelo. Elige uno con huesos de «rig automático».","此模型的骨骼无法添加动作。请选择用“自动绑定”添加了骨骼的模型。","이 모델의 뼈에는 움직임을 줄 수 없습니다. \"자동 리그\"로 뼈를 붙인 모델을 선택하세요."));
            return;
        }
        this.SummaryText.Text=T("動きのボタンを押すと、切り替わります。","Press a motion button to switch.","Pulsa un botón de movimiento para cambiar.","点击动作按钮即可切换。","움직임 버튼을 누르면 바뀝니다.");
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
