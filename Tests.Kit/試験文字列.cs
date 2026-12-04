namespace Tests.Kit;
public static class 試験文字列{
    /// <summary>行を LF でつなぎ、最後に改行を付ける。試験の入力と期待値を行ごとに書くための補助。</summary>
    public static string 行(params string[]行一覧){
        return string.Join("\n",行一覧)+"\n";
    }
}
