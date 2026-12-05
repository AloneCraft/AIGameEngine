using Android.App;
using Android.Content.PM;
using Android.Opengl;
using Android.OS;
using Android.Views;
using AIGameEngine.Runtime.Portable;
using AIGameEngine.Runtime.Windows;
namespace AIGameEngine.Runtime.Android;
[Activity(MainLauncher=true,Exported=true,Theme="@android:style/Theme.DeviceDefault.NoActionBar",
    ConfigurationChanges=ConfigChanges.Orientation|ConfigChanges.ScreenSize|ConfigChanges.KeyboardHidden)]
public sealed class GameActivity:Activity{
    private GLSurfaceView?Surface;
    private View?InputSurface;
    private ScreenTextView?ScreenText;
    private global::Android.Widget.Button?InteractionButton;
    private SurfaceView?VulkanProbeView;
    private AndroidVulkanSurfaceProbe?VulkanProbe;
    private float TouchX,TouchY;
    private bool Moving;
    private bool Pressed;
    protected override void OnCreate(Bundle?State){
        base.OnCreate(State);
        AndroidGameAudio.ReportLocalPlayback=this.Intent?.GetBooleanExtra("aige-audio-report",false)==true;
        AndroidGameHost.ReportCharacterPosition=this.Intent?.GetBooleanExtra("aige-ecs-position",false)==true;
        bool VulkanProbeOnly=this.Intent?.GetBooleanExtra("aige-vulkan-probe",false)==true;
        bool VulkanSingleFrame=this.Intent?.GetBooleanExtra("aige-vulkan-scene",false)==true;
#if CGE_ANDROID_VULKAN_DEFAULT
        bool VulkanLiveByDefault=!VulkanProbeOnly&&!VulkanSingleFrame;
#else
        const bool VulkanLiveByDefault=false;
#endif
        bool VulkanLive=this.Intent?.GetBooleanExtra("aige-vulkan-live",VulkanLiveByDefault)??VulkanLiveByDefault;
        bool VulkanScene=VulkanLive||VulkanSingleFrame;
        if(VulkanScene||VulkanProbeOnly){
#if !CGE_ANDROID_VULKAN_SHADERS
            if(VulkanScene){
                global::Android.Util.Log.Error("AigeVulkanProbe","api=vulkan stage=failed The build does not include Vulkan scene shaders.");
                this.Finish();
                return;
            }
#endif
            this.Window?.AddFlags(WindowManagerFlags.KeepScreenOn);
            this.VulkanProbeView=new SurfaceView(this);
            if(VulkanScene){PortableScene.OpenContent(Path.Combine(this.CacheDir!.AbsolutePath,"game"));}
            SurfaceView?場面の表示=null;
            if(VulkanScene){
                場面の表示=this.VulkanProbeView;
            }
            this.VulkanProbe=new AndroidVulkanSurfaceProbe{
                SceneView=場面の表示,Continuous=VulkanLive,
                RenderScale=this.Intent?.GetIntExtra("aige-vulkan-scale",0)??0,
                DirectionalShadows=this.Intent?.GetBooleanExtra("aige-vulkan-shadows",true)??true,
                VirtualShadows=this.Intent?.GetBooleanExtra("aige-vulkan-virtual-shadows",true)??true,
                LocalShadows=this.Intent?.GetBooleanExtra("aige-vulkan-local-shadows",true)??true,
                LocalOcclusion=this.Intent?.GetIntExtra("aige-vulkan-local-occlusion",3)??3,
                ReuseHdr=this.Intent?.GetBooleanExtra("aige-vulkan-reuse-hdr",true)??true,
                MeasureGpu=this.Intent?.GetBooleanExtra("aige-gpu-timing",false)==true
            };
            this.VulkanProbeView.Holder!.AddCallback(this.VulkanProbe);
            if(VulkanLive){this.ConnectInput(this.VulkanProbeView);}
            if(VulkanLive){this.SetGameContent(this.VulkanProbeView);}else{this.SetContentView(this.VulkanProbeView);}
            return;
        }
        AndroidFrameReport.PhysicsSystemTimingEnabled=this.Intent?.GetBooleanExtra("aige-system-profile",false)==true;
        AndroidFrameReport.PhaseTimingEnabled=AndroidFrameReport.PhysicsSystemTimingEnabled||this.Intent?.GetBooleanExtra("aige-phase-profile",false)==true;
        AndroidFrameReport.RenderTimingEnabled=this.Intent?.GetBooleanExtra("aige-render-profile",false)==true;
        AndroidFrameReport.Enabled=AndroidFrameReport.PhaseTimingEnabled||AndroidFrameReport.RenderTimingEnabled||this.Intent?.GetBooleanExtra("aige-frame-report",false)==true;
        AndroidFrameReport.GpuTimingEnabled=this.Intent?.GetBooleanExtra("aige-gpu-timing",false)==true;
        AndroidFrameReport.GpuSynchronizationEnabled=this.Intent?.GetBooleanExtra("aige-gpu-sync-timing",false)==true;
        if(AndroidFrameReport.Enabled||AndroidFrameReport.GpuTimingEnabled||AndroidFrameReport.GpuSynchronizationEnabled){
            this.Window?.AddFlags(WindowManagerFlags.KeepScreenOn);
        }
        PortableScene.OpenContent(Path.Combine(this.CacheDir!.AbsolutePath,"game"));
        this.Surface=new GLSurfaceView(this);
        this.Surface.SetEGLContextClientVersion(3);
        bool?可視性の指定=null;
        if(AndroidFrameReport.Enabled&&this.Intent?.HasExtra("aige-visibility-probe")==true){
            可視性の指定=this.Intent.GetBooleanExtra("aige-visibility-probe",false);
        }
        this.Surface.SetRenderer(new GameSurface{
            VisibilityOverride=可視性の指定,
            CompareVisibility=AndroidFrameReport.Enabled&&this.Intent?.GetBooleanExtra("aige-visibility-compare",false)==true,
        });
        this.ConnectInput(this.Surface);
        this.SetGameContent(this.Surface);
    }
    private void SetGameContent(View Scene){
        var Root=new global::Android.Widget.FrameLayout(this);
        Root.AddView(Scene,new global::Android.Widget.FrameLayout.LayoutParams(-1,-1));
        this.ScreenText=new ScreenTextView(this);
        Root.AddView(this.ScreenText,new global::Android.Widget.FrameLayout.LayoutParams(-1,-1));
        var Action=new global::Android.Widget.Button(this){Text="Interact",Visibility=ViewStates.Gone};
        Action.Click+=(_,_)=>{
            if(!AndroidGameHost.InteractionAvailable){return;}
            const int InteractKey=(int)AIGameEngine.Engine.Core.Key.E;
            AndroidGameHost.Input.Key(InteractKey,true);
            AndroidGameHost.Input.Key(InteractKey,false);
        };
        var Margin=(int)(16*(this.Resources?.DisplayMetrics?.Density??1));
        var Placement=new global::Android.Widget.FrameLayout.LayoutParams(-2,-2,GravityFlags.Bottom|GravityFlags.End){
            BottomMargin=Margin,RightMargin=Margin
        };
        Root.AddView(Action,Placement);
        this.InteractionButton=Action;
        AndroidGameHost.InteractionChanged+=this.RefreshInteraction;
        this.RefreshInteraction();
        AndroidGameHost.ScreenTextChanged+=this.RefreshScreenText;
        this.SetContentView(Root);
    }
    private void RefreshScreenText()=>this.ScreenText?.PostInvalidate();
    private void RefreshInteraction(){
        if(this.InteractionButton is{}Action){
            Action.Post(()=>{
                if(AndroidGameHost.InteractionAvailable){
                    Action.Visibility=ViewStates.Visible;
                }else{
                    Action.Visibility=ViewStates.Gone;
                }
            });
        }
    }
    private void ConnectInput(View View){
        this.InputSurface=View;
        View.Touch+=(_,Args)=>{
            var E=Args.Event!;
            var X=E.GetX();var Y=E.GetY();
            if(E.ActionMasked==MotionEventActions.Down){
                this.TouchX=X;this.TouchY=Y;this.Moving=X<View.Width/2;
                this.Pressed=true;
                this.Point(X,Y,true);
            }
            if(E.ActionMasked==MotionEventActions.Move&&this.Pressed){
                this.Point(X,Y);
                if(this.Moving){float Radius=Math.Max(1,View.Height*.12f);AndroidGameHost.Input.Move(Math.Clamp((X-this.TouchX)/Radius,-1,1),Math.Clamp((this.TouchY-Y)/Radius,-1,1));}else{AndroidGameHost.Input.Look(X-this.TouchX,Y-this.TouchY);this.TouchX=X;this.TouchY=Y;}
            }
            if(this.Pressed&&(E.ActionMasked is MotionEventActions.Cancel or MotionEventActions.Up||
                E.ActionMasked==MotionEventActions.PointerUp&&E.ActionIndex==0)){
                this.Release(X,Y,E.ActionMasked!=MotionEventActions.Cancel);
            }
            Args.Handled=true;
        };
    }
    private void Point(float X,float Y,bool?Down=null,bool Inside=true){
        var Width=this.InputSurface!.Width;var Height=this.InputSurface.Height;
        AndroidGameHost.Input.Point(X/Math.Max(1,Width),Y/Math.Max(1,Height),Inside&&X>=0&&Y>=0&&X<Width&&Y<Height,Down);
    }
    private void Release(float X,float Y,bool Inside){
        this.Pressed=false;
        this.Point(X,Y,false,Inside);
        AndroidGameHost.Input.Move(0,0);
    }
    protected override void OnResume(){
        base.OnResume();
        if(this.VulkanProbe!=null){
            if(this.VulkanProbe.SceneView!=null){AndroidGameHost.Start();}
            this.VulkanProbe.Resume();
            return;
        }
        if(this.Surface==null){return;}
        this.Surface.OnResume();AndroidGameHost.Start();
    }
    protected override void OnPause(){
        if(this.Pressed){this.Release(0,0,false);}
        if(this.VulkanProbe?.SceneView!=null){AndroidGameHost.Pause();}
        this.VulkanProbe?.Pause();
        if(this.Surface!=null){AndroidGameHost.RequestClose();this.Surface.OnPause();}
        base.OnPause();
    }
    protected override void OnDestroy(){
        AndroidGameHost.ScreenTextChanged-=this.RefreshScreenText;
        AndroidGameHost.InteractionChanged-=this.RefreshInteraction;
        if(this.VulkanProbe!=null){
            if(this.VulkanProbe.SceneView!=null){AndroidGameHost.RequestClose();}
            this.VulkanProbeView?.Holder?.RemoveCallback(this.VulkanProbe);
            this.VulkanProbe.Close();
            this.VulkanProbe.Dispose();
        }
        base.OnDestroy();
    }
}
