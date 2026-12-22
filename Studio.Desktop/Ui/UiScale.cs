namespace AIGameEngine.Studio;

/// <summary>
/// 文字の大きさの設定。文字、アイコン、行の高さ、パネルの幅を同じ比率で変える。
/// 項目の間隔（2px）と、枠と中身のすき間（1px）はどの大きさでも変えない。
/// </summary>
internal static class UiScale {
    internal static readonly int[] Steps=[80,90,100,110,125,150,175,200];
    internal const double Gap=2;
    internal static int Percent{get;private set;}=100;
    internal static double Factor=>Percent/100d;
    internal static double Text=>12*Factor;
    internal static double Small=>11*Factor;
    internal static double Code=>13*Factor;
    internal static double Title=>15*Factor;
    internal static double Icon=>Math.Round(14*Factor);
    /// <summary>文字が実際に描かれる高さ。フォントが持つ標準の行の高さは余白を含むため使わない。</summary>
    internal static double Line=>Math.Round(14*Factor);
    /// <summary>文字の上下に 1px ずつ足した行の高さ。並べた行の文字の間が 2px になる。</summary>
    internal static double Row=>Line+2;
    internal static event Action? Changed;

    internal static double Size(double At100)=>Math.Round(At100*Factor);

    internal static bool Set(int Next){
        if(Next==Percent||!Steps.Contains(Next)){return false;}
        Percent=Next;
        Changed?.Invoke();
        return true;
    }

    /// <summary>一覧の中で、今の大きさから指定した段だけ動かす。</summary>
    internal static bool Move(int Direction)=>
        Set(Steps[Math.Clamp(Array.IndexOf(Steps,Percent)+Direction,0,Steps.Length-1)]);
}
