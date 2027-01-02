using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices.WindowsRuntime;
using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using SkiaSharp;
using Windows.Foundation;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

public sealed partial class StudioPage{
    private (DccSavedAssetResult Saved,bool Placed,DccRigReport Report) SaveDccRig(DccRigRecipe Recipe,bool Place){
        var (Saved,Result)=DccAssetBridge.SaveRigAsset(this.CurrentGameDirectory(),Recipe);
        this.RefreshFilesIfOpen();
        var Model=Saved.SidecarRelativePaths[0];
        var Placed=Place&&this.PlaceInOpenScene(Recipe.Name,Model,Scene=>DccCharacterScene.PlaceModel(Scene,Model));
        this.RecordDccHistory("RigMotion",T($"自動リグ保存: {Recipe.Name}",$"Save auto rig: {Recipe.Name}",$"Guardar rig automático: {Recipe.Name}",$"保存自动绑定：{Recipe.Name}",$"자동 리그 저장: {Recipe.Name}"),"Author",new Dictionary<string,string>{["LastAsset"]=Saved.RelativePath});
        return (Saved,Placed,Result.Report);
    }

    private (DccSavedAssetResult Saved,bool Placed) SaveDccLocomotion(DccLocomotionGraph Graph,bool Place){
        var GameDirectory=this.CurrentGameDirectory();
        var Saved=DccAssetBridge.SaveLocomotionAsset(GameDirectory,Graph);
        this.RefreshFilesIfOpen();
        var Placed=Place&&this.PlaceInOpenScene(Graph.Name,Saved.SidecarRelativePaths[0],Scene=>DccAiCommandService.PlaceMotion(Scene,GameDirectory,Graph,Saved));
        this.RecordDccHistory("RigMotion",T($"モーション遷移保存: {Graph.Name} ({Graph.GroundMaterialTag})",$"Save motion transitions: {Graph.Name} ({Graph.GroundMaterialTag})",$"Guardar transiciones de animación: {Graph.Name} ({Graph.GroundMaterialTag})",$"保存动作过渡：{Graph.Name} ({Graph.GroundMaterialTag})",$"모션 전환 저장: {Graph.Name} ({Graph.GroundMaterialTag})"),"Author",new Dictionary<string,string>{
            ["LastAsset"]=Saved.RelativePath,
            ["GroundMaterial"]=Graph.GroundMaterialTag
        });
        return (Saved,Placed);
    }

    private (DccSavedAssetResult Saved,bool Placed) SaveDccCharacterLook(DccCharacterLookRecipe Recipe,bool Place){
        var GameDirectory=this.CurrentGameDirectory();
        var (Saved,Files)=DccAssetBridge.SaveCharacterLook(GameDirectory,Recipe);
        this.RefreshFilesIfOpen();
        var Placed=Place&&this.PlaceInOpenScene(Recipe.Name,Files.Model,Scene=>DccCharacterScene.PlaceLook(Scene,Recipe,DccAssetBridge.ReadCharacter(GameDirectory,Recipe.Model),Files));
        this.RecordDccHistory("RigMotion",T($"キャラ見た目保存: {Recipe.Name} ({Recipe.ActiveOutfit})",$"Save character look: {Recipe.Name} ({Recipe.ActiveOutfit})",$"Guardar aspecto del personaje: {Recipe.Name} ({Recipe.ActiveOutfit})",$"保存角色外观：{Recipe.Name} ({Recipe.ActiveOutfit})",$"캐릭터 외형 저장: {Recipe.Name} ({Recipe.ActiveOutfit})"),"Author",new Dictionary<string,string>{["LastAsset"]=Saved.RelativePath});
        return (Saved,Placed);
    }
}

/// <summary>骨を付ける、動きを試す、見た目を整える、の 3 つの画面。どれも、実際のモデルを動かして見せる。</summary>
internal sealed partial class DccRigPane:UserControl{
    private static string SampleName=>T("見本の体","Sample body","Cuerpo de ejemplo","示例身体","예시 몸");
    private readonly Func<string> GameDirectory;
    private readonly Action<string> Notify;
    private readonly Func<DccRigRecipe,bool,(DccSavedAssetResult Saved,bool Placed,DccRigReport Report)> SaveRig;
    private readonly Func<DccLocomotionGraph,bool,(DccSavedAssetResult Saved,bool Placed)> SaveMotion;
    private readonly Func<DccCharacterLookRecipe,bool,(DccSavedAssetResult Saved,bool Placed)> SaveLook;
    private readonly Func<string,string,Task<string?>> PickFile;

    private readonly ToggleButton RigTab,MotionTab,LookTab;
    private readonly Image Preview=new(){Stretch=Stretch.Fill};
    private readonly Border PreviewHost;
    private readonly TextBlock SummaryText=new(){Foreground=Ui.Brush("UiSub"),TextWrapping=TextWrapping.Wrap};
    private readonly StackPanel RigPanel=new(){Spacing=UiScale.Gap},MotionPanel=new(){Spacing=UiScale.Gap},LookPanel=new(){Spacing=UiScale.Gap};
    private int Tab;
    private bool Showing;

    private DccCharacterFigure? Figure;
    private DccPreviewCanvas? Canvas;
    private WriteableBitmap? Picture;
    private (double Width,double Height,double Seen,double Raster) Measured;
    private DccLocomotionPreviewSession Session=new(DccLocomotionGraph.CreateDefault());
    private float StrideScale=1f;
    private double PendingSeconds;
    private bool Dirty=true;
    private float Turn=25f,Tilt=8f,Zoom=1f;
    private Point? DragFrom;
    private DispatcherQueueTimer? Clock;
    private long LastTime;
    private int HiddenTicks;

    internal DccRigPane(
        Func<string> GameDirectory,
        Action<string> Notify,
        Func<DccRigRecipe,bool,(DccSavedAssetResult Saved,bool Placed,DccRigReport Report)> SaveRig,
        Func<DccLocomotionGraph,bool,(DccSavedAssetResult Saved,bool Placed)> SaveMotion,
        Func<DccCharacterLookRecipe,bool,(DccSavedAssetResult Saved,bool Placed)> SaveLook,
        Func<string,string,Task<string?>> PickFile){
        this.GameDirectory=GameDirectory;
        this.Notify=Notify;
        this.SaveRig=SaveRig;
        this.SaveMotion=SaveMotion;
        this.SaveLook=SaveLook;
        this.PickFile=PickFile;
        this.RigTab=DccPaneParts.Toggle("rig",T("自動リグ","Auto rig","Rig automático","自动绑定","자동 리그"),()=>this.SetTabIndex(0));
        this.MotionTab=DccPaneParts.Toggle("run",T("モーション遷移・試遊","Motion blend / playtest","Transiciones / prueba","动作过渡・试玩","모션 전환·시험"),()=>this.SetTabIndex(1));
        this.LookTab=DccPaneParts.Toggle("palette",T("表情・着せ替え・揺れ物","Face, outfits, jiggle","Cara, ropa, balanceo","表情・换装・摇摆物","표정·옷 갈아입기·흔들림"),()=>this.SetTabIndex(2));
        var TopBar=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        foreach(var Item in new FrameworkElement[]{
            this.RigTab,this.MotionTab,this.LookTab,
            Ui.Button("save",T("保存","Save","Guardar","保存","저장"),()=>this.Save(Place:false)),
            Ui.PrimaryButton("save",T("保存＋シーンに置く","Save + place in scene","Guardar + colocar","保存并放入场景","저장+씬에 놓기"),()=>this.Save(Place:true))
        }){TopBar.Children.Add(Item);}

        this.PreviewHost=new Border{Background=Ui.Brush("UiVoid"),BorderBrush=Ui.Brush("UiHover"),BorderThickness=new Thickness(1),Child=this.Preview};
        AutomationProperties.SetName(this.PreviewHost,T("キャラクターの絵","Character view","Vista del personaje","角色画面","캐릭터 화면"));
        this.PreviewHost.PointerPressed+=(_,Args)=>{
            this.DragFrom=Args.GetCurrentPoint(this.PreviewHost).Position;
            this.PreviewHost.CapturePointer(Args.Pointer);
        };
        this.PreviewHost.PointerMoved+=this.OnDragged;
        this.PreviewHost.PointerReleased+=(_,_)=>this.DragFrom=null;
        this.PreviewHost.PointerCaptureLost+=(_,_)=>this.DragFrom=null;
        OwnWheel.Mark(this.PreviewHost);
        this.PreviewHost.PointerWheelChanged+=(_,Args)=>{
            this.Zoom=Math.Clamp(this.Zoom*(Args.GetCurrentPoint(this.PreviewHost).Properties.MouseWheelDelta>0?0.88f:1.14f),0.2f,2.5f);
            this.Dirty=true;
            Args.Handled=true;
        };

        this.BuildRigPanel();
        this.BuildMotionPanel();
        this.BuildLookPanel();
        var Options=new StackPanel();
        Options.Children.Add(this.RigPanel);
        Options.Children.Add(this.MotionPanel);
        Options.Children.Add(this.LookPanel);
        this.Content=DccPaneParts.Arrange(TopBar,this.PreviewHost,Options,this.SummaryText);
        this.Loaded+=(_,_)=>this.StartClock();
    }

    /// <param name="Index">0 は自動リグ、1 は動き、2 は見た目。</param>
    internal void SetTabIndex(int Index){
        this.Tab=Index;
        this.RigTab.IsChecked=Index==0;
        this.MotionTab.IsChecked=Index==1;
        this.LookTab.IsChecked=Index==2;
        this.RigPanel.Visibility=Index==0?Visibility.Visible:Visibility.Collapsed;
        this.MotionPanel.Visibility=Index==1?Visibility.Visible:Visibility.Collapsed;
        this.LookPanel.Visibility=Index==2?Visibility.Visible:Visibility.Collapsed;
        this.ShowTab();
        this.StartClock();
    }

    private void ShowTab()=>DccRecipeBar.Attempt(this.Report,()=>{
        this.Figure=null;
        this.Dirty=true;
        if(this.Tab==0){this.ShowRig();}
        else if(this.Tab==1){this.ShowMotion();}
        else{this.ShowLook();}
    });

    private void Save(bool Place){
        if(this.Tab==0){this.SaveRigNow(Place);}
        else if(this.Tab==1){this.SaveMotionNow(Place);}
        else{this.SaveLookNow(Place);}
    }

    private void Report(string Text){
        this.SummaryText.Text=Text;
        this.Notify(Text);
    }

    // ---- 絵 ----

    private void UseModel(DccCharacterModel Model){
        this.Figure=new(Model,DecodeImage);
        this.StrideScale=1f;
        if(this.Figure.CanMove){this.StrideScale=new DccCharacterPoser(Model.Skeleton!).StrideScale;}
        this.Dirty=true;
    }

    /// <summary>モデルに入っている色の絵を読む。頂点の色に使うだけなので、大きな絵は縮める。</summary>
    private static DccDecodedImage? DecodeImage(byte[] Bytes){
        using var Source=SKBitmap.Decode(Bytes);
        if(Source==null){return null;}
        var Share=Math.Min(1f,1024f/Math.Max(Source.Width,Source.Height));
        using var Small=Source.Resize(new SKImageInfo(Math.Max(1,(int)(Source.Width*Share)),Math.Max(1,(int)(Source.Height*Share)),SKColorType.Bgra8888,SKAlphaType.Unpremul),new SKSamplingOptions(SKFilterMode.Linear,SKMipmapMode.Linear));
        if(Small==null){return null;}
        return new(Small.Width,Small.Height,Small.GetPixelSpan().ToArray());
    }

    private void StartClock(){
        if(this.Clock==null){
            this.Clock=this.DispatcherQueue.CreateTimer();
            this.Clock.Interval=TimeSpan.FromMilliseconds(33);
            this.Clock.Tick+=(_,_)=>this.OnClock();
        }
        this.HiddenTicks=0;
        this.LastTime=Stopwatch.GetTimestamp();
        this.Clock.Start();
    }

    private void OnClock(){
        // 画面を閉じたら止める。開いた直後は、まだ出ていないことがあるので少し待つ。
        if(!DccPaneParts.IsShown(this)){
            if(++this.HiddenTicks>30){this.Clock!.Stop();}
            return;
        }
        this.HiddenTicks=0;
        var Now=Stopwatch.GetTimestamp();
        var Seconds=Math.Min(0.2,Stopwatch.GetElapsedTime(this.LastTime,Now).TotalSeconds);
        this.LastTime=Now;
        if(this.Tab==0){this.ContinueRig();}
        else if(this.Tab==1){this.ContinueTrial();}
        else{this.ContinueLook();}
        if(this.Figure is {CanMove:true}&&(this.Tab!=0||this.Walking)){
            this.Move(Seconds);
            this.Dirty=true;
        }
        this.Measure();
        if(this.Dirty&&this.Canvas!=null){this.Redraw();}
        // 描くのに時間がかかる大きさのときは、間を空けて操作を待たせない。
        this.Clock!.Interval=TimeSpan.FromMilliseconds(Math.Clamp(Stopwatch.GetElapsedTime(Now).TotalMilliseconds*2,33,200));
    }

    /// <summary>ゲームと同じ 1/60 秒ずつ進める。</summary>
    private void Move(double Seconds){
        const double Step=1.0/DccLocomotionPreviewSession.TickRate;
        this.PendingSeconds+=Seconds;
        while(this.PendingSeconds>=Step){
            this.PendingSeconds-=Step;
            var Now=this.Session.StepTick(SynthesizeAudio:false);
            var Speed=SpeedOf(Now.CurrentState);
            if(Now.BlendingFromState is {} From){Speed=float.Lerp(SpeedOf(From),Speed,Now.BlendAlpha);}
            this.Figure!.Advance(Now.Pose,(float)Step,Speed*this.StrideScale);
        }

        static float SpeedOf(DccMotionStateKind Kind)=>Kind is DccMotionStateKind.Walk or DccMotionStateKind.Run?DccLocomotionPreviewSession.NaturalSpeed(Kind):0f;
    }

    /// <summary>画面の大きさや拡大率が変わったら、絵を画面の画素数に合わせ直す。</summary>
    private void Measure(){
        var Now=(Width:this.PreviewHost.ActualWidth-2,Height:this.PreviewHost.ActualHeight-2,Seen:this.Preview.ActualWidth,Raster:this.XamlRoot?.RasterizationScale??1);
        if(Now==this.Measured||Now.Width<20||Now.Height<20){return;}
        this.Measured=Now;
        using var Sized=DccPreview.Bitmap(this.Preview,(int)Math.Round(Now.Width),(int)Math.Round(Now.Height));
        if(this.Canvas!=null&&this.Canvas.Width==Sized.Width&&this.Canvas.Height==Sized.Height){return;}
        this.Canvas=new(Sized.Width,Sized.Height);
        this.Picture=new(Sized.Width,Sized.Height);
        this.Preview.Source=this.Picture;
        this.Dirty=true;
    }

    private void Redraw(){
        this.Dirty=false;
        this.Canvas!.Clear();
        if(this.Figure is {} Shown){
            var Tall=Math.Max(0.01f,Shown.Shape.Height);
            // 近づくほど、顔を真ん中にする。
            var Middle=float.Lerp(0.92f,0.52f,Math.Clamp((this.Zoom-0.25f)/0.75f,0f,1f))*Tall;
            this.Canvas.Look(new(0f,Middle,0f),this.Turn,this.Tilt,Tall*1.18f*this.Zoom);
            this.Canvas.Floor(Shown.Travelled);
            Shown.Draw(this.Canvas,ShowBones:this.Tab==0);
        }
        using(var Stream=this.Picture!.PixelBuffer.AsStream()){Stream.Write(this.Canvas.Pixels);}
        this.Picture.Invalidate();
    }

    private void OnDragged(object Sender,PointerRoutedEventArgs Args){
        if(this.DragFrom is not {} From){return;}
        var Now=Args.GetCurrentPoint(this.PreviewHost).Position;
        this.Turn=(this.Turn+(float)(Now.X-From.X)*0.5f)%360f;
        this.Tilt=Math.Clamp(this.Tilt+(float)(Now.Y-From.Y)*0.3f,-30f,80f);
        this.DragFrom=Now;
        this.Dirty=true;
    }

    // ---- モデルを選ぶ ----

    /// <summary>一覧を作り直す。今の物が一覧に無くても、選んだままにする。</summary>
    private string[] FillModels(ComboBox Box,string Chosen,bool WithBones){
        string[] Models=["",..DccCharacterFiles.List(this.GameDirectory(),WithBones).Where(static Name=>Name!=DccAssetBridge.SampleBodyPath)];
        if(!Models.Contains(Chosen)){Models=[..Models,Chosen];}
        this.Fill(Box,Models.Select(static Name=>Name.Length==0?SampleName:Name["Assets/".Length..]),Array.IndexOf(Models,Chosen));
        return Models;
    }

    private void Fill(ComboBox Box,IEnumerable<string> Items,int Selected)=>this.ShowValues(()=>{
        Box.Items.Clear();
        foreach(var Item in Items){Box.Items.Add(Item);}
        Box.SelectedIndex=Selected;
    });

    /// <summary>値を画面に映す間だけ、編集したことにしない。</summary>
    private void ShowValues(Action Work){
        var Before=this.Showing;
        this.Showing=true;
        try{Work();}finally{this.Showing=Before;}
    }

    private async void PickModel(Action<string> Use){
        try{
            if(await this.PickFile(T("モデル（GLB）","Model (GLB)","Modelo (GLB)","模型（GLB）","모델(GLB)"),"*.glb") is {} Path){Use(DccCharacterFiles.Bring(this.GameDirectory(),Path));}
        }catch(Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            this.Report(Error.Message);
        }
    }
}
