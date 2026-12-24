namespace CSharpGameEngine.Kernels;

/// <summary>変数か引数。</summary>
internal sealed class KernelVariable(string Name,KernelType Type) {
    internal string Name { get; }=Name;
    internal KernelType Type { get; }=Type;
    /// <summary><c>ref</c> か <c>out</c> の引数。呼んだ側の値を書き換える。</summary>
    internal bool IsReference { get; set; }
    /// <summary><c>in</c> も含めて、場所で受ける引数。</summary>
    internal bool IsByPlace { get; set; }
    /// <summary>作った後は書き換えない、途中の値。</summary>
    internal bool IsSettled { get; set; }
    /// <summary>作った後に書き換えることがある。</summary>
    internal bool IsAssigned { get; set; }
}

/// <summary>メソッド、演算子、コンストラクター、値を返すプロパティのどれか 1 つ。</summary>
internal sealed class KernelFunction(string Name,KernelType Type) {
    internal string Name { get; }=Name;
    /// <summary>返す値の型。</summary>
    internal KernelType Type { get; }=Type;
    /// <summary>引数。格子は全体で 1 つなので、ここには入らない。</summary>
    internal List<KernelVariable>Parameters { get; }=[];
    internal List<KernelStatement>Body { get; }=[];
    /// <summary>直接呼ぶ関数。先に使う物から並ぶ。</summary>
    internal List<KernelFunction>Calls { get; }=[];
    internal HashSet<KernelGrid>ReadGrids { get; }=[];
    internal HashSet<KernelGrid>AddedGrids { get; }=[];
    /// <summary>直接触る、語の置き場の名前。</summary>
    internal HashSet<string>Buffers { get; }=[];
    internal bool WritesWords { get; set; }
    /// <summary>立体の格子に足す。</summary>
    internal bool AddsVolume { get; set; }
    /// <summary>翻訳できなかった。理由は報告済み。</summary>
    internal bool IsBroken { get; set; }
    /// <summary>呼ぶと、引数か格子を書き換える。</summary>
    internal bool HasEffects=>this.Parameters.Any(static Parameter=>Parameter.IsReference)||this.ChangesBuffers;
    private bool ChangesBuffers=>this.WritesWords||this.AddsVolume||this.AddedGrids.Count>0||this.Calls.Any(static Called=>Called.ChangesBuffers);
    /// <summary>呼ぶ先も含めて触る、語の置き場の名前。</summary>
    internal IEnumerable<string>AllBuffers=>this.Buffers.Concat(this.Calls.SelectMany(static Called=>Called.AllBuffers));
}
