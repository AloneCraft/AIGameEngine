using Android.App;
using Android.Content.PM;
using Android.Opengl;
using Android.OS;
using Android.Views;
using AIGameEngine.Runtime.Windows;
namespace AIGameEngine.Runtime.Android;

[Activity(MainLauncher=true,Exported=true,Theme="@android:style/Theme.DeviceDefault.NoActionBar",
    ConfigurationChanges=ConfigChanges.Orientation|ConfigChanges.ScreenSize|ConfigChanges.KeyboardHidden)]
public sealed class GameActivity:Activity{
    private GLSurfaceView? Surface;
    private float TouchX,TouchY;
    private bool Moving;
    private bool Pressed;
    protected override void OnCreate(Bundle? State){
        base.OnCreate(State);
        AndroidFrameReport.PhysicsSystemTimingEnabled=this.Intent?.GetBooleanExtra("aige-system-profile",false)==true;
        AndroidFrameReport.PhaseTimingEnabled=AndroidFrameReport.PhysicsSystemTimingEnabled||this.Intent?.GetBooleanExtra("aige-phase-profile",false)==true;
        AndroidFrameReport.Enabled=AndroidFrameReport.PhaseTimingEnabled||this.Intent?.GetBooleanExtra("aige-frame-report",false)==true;
        AndroidFrameReport.GpuTimingEnabled=this.Intent?.GetBooleanExtra("aige-gpu-timing",false)==true;
        AndroidFrameReport.GpuSynchronizationEnabled=this.Intent?.GetBooleanExtra("aige-gpu-sync-timing",false)==true;
        AndroidGameHost.WakeGame();
        PortableScene.OpenContent(Path.Combine(this.CacheDir!.AbsolutePath,"game"));
        this.Surface=new GLSurfaceView(this);
        this.Surface.SetEGLContextClientVersion(3);
        this.Surface.SetRenderer(new GameSurface(this.Resources!.DisplayMetrics!.Density));
        this.Surface.Touch+=(_,Args)=>{
            var E=Args.Event!;
            var X=E.GetX();var Y=E.GetY();
            if(E.ActionMasked==MotionEventActions.Down){
                this.TouchX=X;this.TouchY=Y;this.Moving=X<this.Surface.Width/2;
                this.Pressed=true;
                this.Point(X,Y,true);
            }
            if(E.ActionMasked==MotionEventActions.Move&&this.Pressed){
                this.Point(X,Y);
                if(this.Moving){float Radius=Math.Max(1,this.Surface.Height*.12f);AndroidGameHost.Input.Move(Math.Clamp((X-this.TouchX)/Radius,-1,1),Math.Clamp((this.TouchY-Y)/Radius,-1,1));}
                else{AndroidGameHost.Input.Look(X-this.TouchX,Y-this.TouchY);this.TouchX=X;this.TouchY=Y;}
            }
            if(this.Pressed&&(E.ActionMasked is MotionEventActions.Cancel or MotionEventActions.Up||
                E.ActionMasked==MotionEventActions.PointerUp&&E.ActionIndex==0)){
                this.Release(X,Y,E.ActionMasked!=MotionEventActions.Cancel);
            }
            Args.Handled=true;
        };
        this.SetContentView(this.Surface);
        this.CoverScreen();
    }
    /// <summary>ほかの窓から戻った時に、棒を隠し直す。</summary>
    public override void OnWindowFocusChanged(bool HasFocus){
        base.OnWindowFocusChanged(HasFocus);
        if(HasFocus){this.CoverScreen();}
    }
    /// <summary>ゲームの画面を、時計や電池の棒の下まで広げる。棒は、端からなぞると少しの間だけ出る。</summary>
    private void CoverScreen(){
        if(this.Window is not {}Window){return;}
        if(OperatingSystem.IsAndroidVersionAtLeast(30)){
            // 35 からは、初めから画面いっぱいに出る。
            if(!OperatingSystem.IsAndroidVersionAtLeast(35)){Window.SetDecorFitsSystemWindows(false);}
            if(Window.InsetsController is {}Bars){
                Bars.SystemBarsBehavior=(int)WindowInsetsControllerBehavior.ShowTransientBarsBySwipe;
                Bars.Hide(WindowInsets.Type.SystemBars());
            }
        }else{
            Window.DecorView.SystemUiFlags=SystemUiFlags.Fullscreen|SystemUiFlags.HideNavigation|SystemUiFlags.ImmersiveSticky|SystemUiFlags.LayoutStable|SystemUiFlags.LayoutFullscreen|SystemUiFlags.LayoutHideNavigation;
        }
    }
    private void Point(float X,float Y,bool? Down=null,bool Inside=true){
        var Width=this.Surface!.Width;var Height=this.Surface.Height;
        AndroidGameHost.Input.Point(X/Math.Max(1,Width),Y/Math.Max(1,Height),Inside&&X>=0&&Y>=0&&X<Width&&Y<Height,Down,true);
    }
    private void Release(float X,float Y,bool Inside){
        this.Pressed=false;
        this.Point(X,Y,false,Inside);
        AndroidGameHost.Input.Move(0,0);
    }
    protected override void OnResume(){base.OnResume();this.Surface?.OnResume();AndroidGameHost.Start();}
    protected override void OnPause(){
        if(this.Pressed){this.Release(0,0,false);}
        AndroidGameHost.RequestClose();this.Surface?.OnPause();base.OnPause();
    }
}
