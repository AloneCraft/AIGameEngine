using AIGameEngine.Editor;
using Microsoft.UI.Xaml.Controls.Primitives;
using Windows.Foundation;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>
/// やり方の案内。次に使う部品を枠で示し、作者が自分で操作したら次の手順へ進む。
/// AI は操作の名前と説明だけを渡す。場所は画面の側で探すので、窓の並びを変えていても合う。
/// </summary>
public sealed partial class StudioPage{
    private const int GuideMs=250;
    private (string Title,AiGuideStep[] Steps)? NextGuide,Guide;
    private int GuideAt;
    private DispatcherTimer? GuideTimer;
    /// <summary>今の手順で使う部品と、見つけたときの値。</summary>
    private FrameworkElement? GuideItem;
    private string GuideValue="";
    /// <summary>AI が番号で指した部品。名前が同じ物が複数あっても、取り違えない。</summary>
    private readonly Dictionary<AiGuideStep,FrameworkElement> GuideNumbered=new(ReferenceEqualityComparer.Instance);
    private bool GuideScrolled;

    private bool Teaching=>this.AiTeachButton.IsChecked==true;
    private void ChangeTeaching(object Sender,RoutedEventArgs Args)=>Ui.SetLabel(this.AiTeachButton,this.Teaching?T("教える","Teach","Enseñar","教学","안내"):T("直接","Direct","Directo","直接","직접"));

    /// <summary>AI の作業が終わってから始める。作業中は、作者が画面を使えないため。</summary>
    private string TakeGuide(string[] Args){
        var Made=AiGuideStep.Parse(Args);
        this.GuideNumbered.Clear();
        for(var Index=0;Index<Made.Steps.Length;Index++){
            if(!Made.Steps[Index].Action.StartsWith('#')){continue;}
            var (Element,Name)=this.WithHands(()=>this.AiControl(Made.Steps[Index].Action,static _=>true));
            Made.Steps[Index]=Made.Steps[Index] with{Action=Name};
            this.GuideNumbered[Made.Steps[Index]]=Element;
        }
        this.NextGuide=Made;
        var Known=this.WithHands(()=>this.Actions().Select(static Entry=>Entry.Label).Concat(this.ControlItems(false).Select(static Item=>Item.Name)).ToHashSet(StringComparer.Ordinal));
        var Doubts=Made.Steps.Where(Step=>Step.Action.Length>0&&!Known.Contains(Step.Action)).Select(static Step=>$"「{Step.Action}」").ToArray();
        return "あなたの返事が終わると、作者の画面で案内が始まります。"+(Doubts.Length==0?"":
            $"今の画面にない名前: {string.Join("、",Doubts)}。前の手順で開く窓の中の物なら、このままでかまいません。そうでなければ、studio_list_actions で名前を確かめて、渡し直してください。");
    }
    internal void StartNextGuide(){
        if(this.NextGuide is not {} Next){return;}
        this.NextGuide=null;
        this.Guide=Next;
        this.GuideLayer.Visibility=Visibility.Visible;
        if(this.GuideTimer==null){
            this.GuideTimer=new(){Interval=TimeSpan.FromMilliseconds(GuideMs)};
            this.GuideTimer.Tick+=(_,_)=>this.FollowGuide();
        }
        this.GuideTimer.Start();
        this.ShowGuideStep(0);
    }
    private void StopGuide(){
        this.NextGuide=this.Guide=null;
        this.GuideTimer?.Stop();
        this.HoldGuideItem(null);
        this.GuideLayer.Visibility=Visibility.Collapsed;
    }
    private void ShowGuideStep(int At){
        if(this.Guide is not {} Shown){return;}
        if(At>=Shown.Steps.Length){
            this.StopGuide();
            this.Status.Text=T($"案内「{Shown.Title}」が終わりました",$"Guide \"{Shown.Title}\" finished",$"Guía \"{Shown.Title}\" terminada",$"引导“{Shown.Title}”已结束",$"안내 \"{Shown.Title}\"이(가) 끝났습니다");
            this.Feedback("saved",this.StatusPanel);
            return;
        }
        this.GuideAt=Math.Max(0,At);
        this.GuideScrolled=false;
        this.HoldGuideItem(null);
        this.GuideTitle.Text=$"{Shown.Title}　{this.GuideAt+1} / {Shown.Steps.Length}";
        this.GuideBack.IsEnabled=this.GuideAt>0;
        this.FollowGuide();
    }

    /// <summary>今の手順の部品を探し、枠と説明を置く。値が変わったら、次の手順へ進む。</summary>
    private void FollowGuide(){
        if(this.Guide is not {} Shown||this.Locks>0){return;}
        var Step=Shown.Steps[this.GuideAt];
        if(this.GuideItem is {} Held&&this.GuideItemUsed(Held)){
            this.ShowGuideStep(this.GuideAt+1);
            return;
        }
        var (Item,Final,Hint)=Step.Action.Length==0?(null,true,""):this.GuideNumbered.TryGetValue(Step,out var Named)&&this.Place(Named)!=null?(Named,true,""):this.FindGuideItem(Step.Action);
        this.HoldGuideItem(Final?Item:null);
        this.GuideText.Text=Hint.Length==0?Step.Say:Step.Say+"\n"+Hint;
        var At=this.Place(Item);
        if(At==null&&Item!=null&&!this.GuideScrolled){
            // 一覧の下に隠れているときは、見える所まで送る。
            this.GuideScrolled=true;
            Item.StartBringIntoView();
        }
        this.PlaceGuide(At,Aside:Item!=null&&Contains(this.MenuLayer,Item));
    }

    /// <returns>示す部品、それがこの手順の部品か（途中で開くメニューなら偽）、足す説明。</returns>
    private (FrameworkElement? Item,bool Final,string Hint) FindGuideItem(string Action){
        var Shown=this.ControlItems(false).Where(Item=>Item.Name==Action&&!Contains(this.GuideLayer,Item.Element)).Select(static Item=>Item.Element).ToArray();
        if((Shown.FirstOrDefault(Item=>this.Place(Item)!=null)??Shown.FirstOrDefault()) is {} Direct){return (Direct,true,"");}
        if(this.Actions().FirstOrDefault(Item=>Item.Label==Action) is not {} Entry){return (null,true,T("今の画面に見つかりません。自分で開いたら「次へ」を押してください。","Not found on this screen. Open it yourself, then press \"Next\".","No está en la pantalla actual. Ábrelo y pulsa \"Siguiente\".","当前画面上找不到。请自行打开后按“下一步”。","지금 화면에 없습니다. 직접 연 뒤 \"다음\"을 누르세요."));}
        if(Entry.Target is {} Target){
            if(this.Place(Target)!=null){return (Target,true,"");}
            foreach(var (Opener,Menu) in this.BarMenus.Concat(this.ButtonMenus)){
                if(!Contains(Menu,Target)){continue;}
                if(Menu.Visibility==Visibility.Visible){
                    if(this.ToolGroupButtons.FirstOrDefault(Group=>this.ToolPage(Group).Children.Contains(Target)) is {} Group){return (Group,false,T($"まず「{Ui.GetLabel(Group)}」を選びます。",$"First choose \"{Ui.GetLabel(Group)}\".",$"Primero elige \"{Ui.GetLabel(Group)}\".",$"先选择“{Ui.GetLabel(Group)}”。",$"먼저 \"{Ui.GetLabel(Group)}\"을(를) 선택합니다."));}
                    return (Target,true,"");
                }
                if(this.Place(Opener)!=null){return (Opener,false,T($"まず「{NameOfOpener(Opener)}」を開きます。",$"First open \"{NameOfOpener(Opener)}\".",$"Primero abre \"{NameOfOpener(Opener)}\".",$"先打开“{NameOfOpener(Opener)}”。",$"먼저 \"{NameOfOpener(Opener)}\"을(를) 엽니다."));}
            }
        }
        // 画面に出ていない操作は、どれも「探す」から使える。
        if(this.FindSheet.Visibility==Visibility.Visible){return (this.FindBox,false,T($"「{Action}」と入れて、Enter を押します。",$"Type \"{Action}\" and press Enter.",$"Escribe \"{Action}\" y pulsa Enter.",$"输入“{Action}”，按 Enter。",$"\"{Action}\"을(를) 입력하고 Enter를 누릅니다."));}
        return (this.FindButton,false,T($"まず「探す」を開きます（F1）。「{Action}」と入れて、Enter を押します。",$"First open \"Find\" (F1). Type \"{Action}\" and press Enter.",$"Primero abre \"Buscar\" (F1). Escribe \"{Action}\" y pulsa Enter.",$"先打开“查找”（F1）。输入“{Action}”，按 Enter。",$"먼저 \"찾기\"를 엽니다(F1). \"{Action}\"을(를) 입력하고 Enter를 누릅니다."));
        static string NameOfOpener(Button Opener)=>Ui.GetLabel(Opener)??Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(Opener);
    }

    private void HoldGuideItem(FrameworkElement? Item){
        if(Item==this.GuideItem){return;}
        if(this.GuideItem is ButtonBase Before){Before.Click-=this.GuideItemClicked;}
        this.GuideItem=Item;
        if(Item==null){return;}
        this.GuideValue=ValueOf(Item);
        if(Item is ButtonBase Button){Button.Click+=this.GuideItemClicked;}
    }
    private void GuideItemClicked(object Sender,RoutedEventArgs Args)=>this.PassGuideStep();
    /// <summary>「探す」から実行したときも、その手順は済んだことにする。</summary>
    private void GuideActionRun(string Label){
        if(this.Guide is {} Shown&&Shown.Steps[this.GuideAt].Action==Label){this.PassGuideStep();}
    }
    // 押した処理が済んで、窓の並びが決まってから次を探す。
    private void PassGuideStep(){
        var (Shown,At)=(this.Guide?.Steps,this.GuideAt);
        this.HoldGuideItem(null);
        this.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,()=>{
            if(Shown!=null&&this.Guide?.Steps==Shown&&this.GuideAt==At){this.ShowGuideStep(At+1);}
        });
    }
    /// <summary>入力欄は、値を変えて、ほかへ移ったら済み。一覧の行は、選んだら済み。</summary>
    private bool GuideItemUsed(FrameworkElement Item)=>Item is not ButtonBase&&ValueOf(Item)!=this.GuideValue
        &&(Item is ListViewItem or ComboBox||Item is Control{FocusState:FocusState.Unfocused});
    private static string ValueOf(FrameworkElement Item)=>Item switch{
        TextBox One=>One.Text,
        NumberBox One=>One.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),
        ComboBox One=>One.SelectedIndex.ToString(System.Globalization.CultureInfo.InvariantCulture),
        ListViewItem One=>One.IsSelected.ToString(),
        _=>"",
    };

    /// <summary>枠を部品に重ね、説明を部品の下か上に置く。部品が見えないときは、画面の下の中央に置く。</summary>
    private void PlaceGuide(Rect? Target,bool Aside){
        this.GuideRing.Visibility=Target==null?Visibility.Collapsed:Visibility.Visible;
        this.GuideCard.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
        var (Size,Width,Height)=(this.GuideCard.DesiredSize,this.Root.ActualWidth,this.Root.ActualHeight);
        var (Left,Top)=((Width-Size.Width)/2,Height-Size.Height-UiScale.Size(40));
        if(Target is {} At){
            const double Out=UiScale.Gap*2;
            Put(this.GuideRing,new Rect(At.X-Out,At.Y-Out,At.Width+Out*2,At.Height+Out*2));
            Left=At.X;
            Top=At.Bottom+Out*2;
            if(Top+Size.Height>Height){Top=At.Y-Size.Height-Out*2;}
            // 上にも下にも入らない大きな部品では、右下の内側に置く。
            // メニューの中では、ほかの項目を隠さないように横へ置く。
            if(Aside){(Left,Top)=(At.Right+Out*2+UiScale.Size(8),At.Y);}
            if(Top<0){(Left,Top)=(At.Right-Size.Width-Out*2,At.Bottom-Size.Height-Out*2);}
        }
        Canvas.SetLeft(this.GuideCard,Math.Clamp(Left,0,Math.Max(0,Width-Size.Width)));
        Canvas.SetTop(this.GuideCard,Math.Clamp(Top,0,Math.Max(0,Height-Size.Height)));
    }

    private void GuideBackPressed(object Sender,RoutedEventArgs Args)=>this.ShowGuideStep(this.GuideAt-1);
    private void GuideNextPressed(object Sender,RoutedEventArgs Args)=>this.ShowGuideStep(this.GuideAt+1);
    private void GuideStopPressed(object Sender,RoutedEventArgs Args){
        this.StopGuide();
        this.Status.Text=T("案内をやめました","Guide stopped","Guía detenida","已停止引导","안내를 중단했습니다");
    }
    /// <summary>残りの手順を、AI が直接行う。</summary>
    private async void GuideTakeOver(object Sender,RoutedEventArgs Args){
        if(this.Guide is not {} Shown||this.Reviewing||this.AiRunning){return;}
        var Rest=Shown.Steps.Skip(this.GuideAt).Select(static(Step,Index)=>$"{Index+1}. {Step.Say}{(Step.Action.Length==0?"":$"（{Step.Action}）")}");
        this.StopGuide();
        this.ShowPane(ChatPane);
        await this.Run(Sender,Name=>this.AskAi(Name,T($"「{Shown.Title}」の残りの手順を、代わりにやって。\n",$"Do the remaining steps of \"{Shown.Title}\" for me.\n",$"Haga por mí los pasos restantes de «{Shown.Title}».\n",$"请替我完成“{Shown.Title}”的剩余步骤。\n",$"\"{Shown.Title}\"의 남은 순서를 대신 해 주세요.\n")+string.Join('\n',Rest),Teach:false));
        this.StartNextGuide();
    }
}
