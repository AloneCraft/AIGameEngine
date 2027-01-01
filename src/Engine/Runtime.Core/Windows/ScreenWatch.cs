namespace AIGameEngine.Runtime.Windows;
/// <summary>
/// 画面が一度も出ないまま動き続けるゲームを、理由を付けて止める。画面が出ないと、ウィンドウを閉じることも、表示したフレーム数で自動実行を終えることもできない。
/// 生成されたゲームループだけが使う。画面なしで計算を進める入口（<c>RunBakeTick</c> など）は対象にしない。
/// </summary>
internal struct ScreenWatch{
    /// <summary>後から <see cref="AppHost"/> や <see cref="Level"/> を作るゲームを待つ時間（秒）。</summary>
    internal const float PatienceSeconds=5f;
    /// <summary>1 フレームで数える時間の上限（秒）。読み込みで 1 フレームだけ長くかかっても、待ち時間を使い切らない。</summary>
    internal const float LongestFrameSeconds=0.1f;
    private float Waited;
    internal void Advance(float FrameSeconds,bool HasWindow,bool HasRenderer){
        if(HasRenderer){
            this.Waited=0f;
            return;
        }
        this.Waited+=Math.Clamp(FrameSeconds,0f,LongestFrameSeconds);
        if(this.Waited<PatienceSeconds){return;}
        if(!HasWindow){throw new InvalidOperationException("The game has no window to show: no entity has an AppHost. Put AppHost and Level on one entity of a startup scene.");}
        throw new InvalidOperationException("The game draws nothing: the entity with the AppHost has no Level. Put AppHost and Level on one entity of a startup scene.");
    }
}
