namespace Dev.Tool.DevEnv;
/// <summary>PackageReference の VersionOverride を、プロジェクトとパッケージを名指しして1件ずつ許す（DEV004 の例外）。理由は必ず書く。</summary>
public sealed class 版の上書きの例外{
    public string プロジェクト{get;init;}="";
    public string パッケージ{get;init;}="";
    public string 理由{get;init;}="";
}
