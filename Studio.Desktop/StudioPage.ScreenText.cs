namespace AIGameEngine.Studio;

//名前が StudioPage で始まるファイルは、ブラウザー版に入らない。
internal sealed partial class ScreenText{
    partial void CollectWindowTitle(DependencyObject Target)=>
        this.Keep(()=>DockHost.GetTitle(Target),Text=>DockHost.SetTitle(Target,Text));
}
