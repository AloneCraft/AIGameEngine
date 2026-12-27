namespace CSharpGameEngine.Rendering.Pipeline;
/// <summary>
/// ゲームを止める画面が開いている間の、3D の絵の扱い。開いた時の絵を 1 枚取っておいて敷き、3D を描き直さない。どの環境の描く側も、これで決める。
/// </summary>
public sealed class SceneHold {
    /// <summary>
    /// 絵を取っておく前に、同じ大きさで続けて描くフレームの数。間接光や明るさの調整は前のフレームの結果を重ねて決めるので、
    /// 起動した直後と大きさが変わった直後の絵を取ると、荒れた絵のまま止まってしまう。
    /// </summary>
    private const int FramesBefore=60;
    private int Frames;
    /// <summary>取っておいた絵が、今の画面に使えるか。</summary>
    private bool IsKept;
    /// <summary>これから描くフレームで、3D の絵をどう扱うか。</summary>
    public StageSceneHold Next(bool IsHeld){
        if(!IsHeld){ return StageSceneHold.None; }
        if(this.IsKept){ return StageSceneHold.Show; }
        if(this.Frames<FramesBefore){ return StageSceneHold.None; }
        return StageSceneHold.Keep;
    }
    /// <summary>描いたフレームの扱いを記録に合わせる。描いた後に呼ぶ。</summary>
    public void Settle(StageSceneHold Done){
        this.IsKept=Done!=StageSceneHold.None;
        if(Done!=StageSceneHold.Show){ this.Frames=Math.Min(this.Frames+1,FramesBefore); }
    }
    /// <summary>画面の大きさが変わったか、描く側を作り直した。次に描く絵から取り直す。</summary>
    public void Forget(){
        this.IsKept=false;
        this.Frames=0;
    }
}
