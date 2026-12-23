namespace CSharpGameEngine.Execution;

/// <summary>
/// 行ごとの処理を回すループ 1 つ。生成器が、並列にしてよいと確かめたシステムと構成の組ごとに 1 つ作る。
/// 1 本で動かすときも同じ <see cref="Execute"/> を使うので、1 スレッド専用のループはない。
/// </summary>
public abstract class RowLoop {
    /// <summary>仕事を分ける最小の行数。区切りは必ずこの倍数なので、隣の仕事と同じキャッシュ行をほとんど書かない。</summary>
    public const int UnitRows=64;
    /// <summary>1 つの仕事の最大の行数。</summary>
    public const int MaximumJobRows=512;

    internal LoopTiming Timing;

    /// <summary>記録（<see cref="FrameRecorder"/>）に出す名前。</summary>
    public virtual string Name=>this.GetType().Name;

    /// <summary>仕事を分ける最小の行数。書き先が隣の行と同じ配列に並ばない、1 行の長い処理だけが小さくしてよい。</summary>
    public virtual int Unit=>UnitRows;

    /// <summary><paramref name="End"/> の 1 つ前から <paramref name="Start"/> まで、番号の大きい行から順に処理する。</summary>
    /// <param name="Worker">動かしているスレッドの番号。ゲームのスレッドは 0。同じ番号が同時に使われることはない。</param>
    /// <param name="Job">仕事の番号。0 が最も番号の大きい行を持つ。</param>
    public abstract void Execute(int Worker,int Job,int Start,int End);

    /// <summary>分けて動かす前に、ゲームのスレッドで呼ぶ。1 本で動かすときは呼ばない。</summary>
    public virtual void Prepare(int Workers,int Jobs){}

    /// <summary>分けた仕事が終わった後に、ゲームのスレッドで呼ぶ。1 本で動かすときは呼ばない。</summary>
    /// <param name="Jobs">結果をまとめる仕事の数。失敗したときは 0 で、途中の結果を捨てる。</param>
    public virtual void Complete(int Jobs){}
}
