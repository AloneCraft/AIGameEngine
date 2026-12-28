#if CGE_PLATFORM_ANDROID
using Android.App;
using Android.Content;
using Android.Opengl;
using Android.OS;
using Android.Runtime;
using Android.Views;
namespace UiPortableProbe;
/// <summary>前に出ている画面を覚える。</summary>
[Application]
public sealed class ProbeApplication(IntPtr Handle,JniHandleOwnership Owner):Application(Handle,Owner),Application.IActivityLifecycleCallbacks {
    internal static Activity?Front { get;private set; }
    public override void OnCreate(){
        base.OnCreate();
        this.RegisterActivityLifecycleCallbacks(this);
    }
    public void OnActivityResumed(Activity Now)=>Front=Now;
    public void OnActivityPaused(Activity Now)=>Front=null;
    public void OnActivityCreated(Activity Now,Bundle?State){ }
    public void OnActivityStarted(Activity Now){ }
    public void OnActivityStopped(Activity Now){ }
    public void OnActivitySaveInstanceState(Activity Now,Bundle State){ }
    public void OnActivityDestroyed(Activity Now){ }
}
/// <summary>
/// 検査役の合図で、ゲームを動かしたまま、描く側の置き場（GL の絵、頂点、プログラム）を全部失わせる。端末の都合でも起きるが、外からは起こせない。
/// </summary>
[BroadcastReceiver(Name="uiportableprobe.LoseSurface",Exported=true)]
public sealed class LoseSurface:BroadcastReceiver {
    private static int Count;
    public override void OnReceive(Context?Context,Intent?Intent){
        if(Find(ProbeApplication.Front?.Window?.DecorView) is not { }Surface){ return; }
        // 止めると GL の置き場が捨てられ、続けると作り直される。
        Surface.OnPause();
        Surface.OnResume();
        ProbeReport.Write($"lost {++Count}");
    }
    private static GLSurfaceView?Find(View?At){
        if(At is GLSurfaceView Found){ return Found; }
        if(At is ViewGroup Group){
            for(var Index=0;Index<Group.ChildCount;Index++){
                if(Find(Group.GetChildAt(Index)) is { }Inside){ return Inside; }
            }
        }
        return null;
    }
}
#endif
