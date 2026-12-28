namespace AIGameEngine.Studio;

/// <summary>
/// 文字の大きさの設定。文字、アイコン、行の高さ、パネルの幅を同じ比率で変える。
/// 項目の間隔（2px）と、枠と中身のすき間（1px）はどの大きさでも変えない。
/// </summary>
internal static class UiScale {
    internal static readonly int[] Steps=[80,90,100,110,125,150,175,200];
    internal const double Gap=2;
    /// <summary>ボタンや行の中で、アイコンと文字の間に置くすき間。</summary>
    internal const double InlineGap=6;
    internal static int Percent{get;private set;}=100;
    internal static double Factor=>Percent/100d;
    internal static double Text=>14*Factor;
    internal static double Small=>12.5*Factor;
    internal static double Code=>14*Factor;
    internal static double Title=>18*Factor;
    internal static double Icon=>Math.Round(18*Factor);
    /// <summary>文字が実際に描かれる高さ。フォントが持つ標準の行の高さは余白を含むため使わない。</summary>
    internal static double Line=>Math.Round(20*Factor);
    /// <summary>一覧の 1 行の高さ。押しやすさと一覧性を両立する。</summary>
    internal static double ListRow=>Math.Round(28*Factor);
    /// <summary>ボタン・タブ・入力欄の標準の高さ。</summary>
    internal static double Row=>Math.Round(30*Factor);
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
