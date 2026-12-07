namespace Dev.Tool.DevEnv;
/// <summary>探索の対象外のフォルダーにあり、台帳にだけ載せるプロジェクト（ゲームのひな形など）。パスはルートからの相対（区切りは /）。</summary>
public sealed class 台帳の追加項目{
    public string パス{get;init;}="";
    public bool ビルドするか{get;init;}=true;
}
