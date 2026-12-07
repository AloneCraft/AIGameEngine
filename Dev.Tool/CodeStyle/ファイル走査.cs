namespace Dev.Tool.CodeStyle;
internal static class ファイル走査{
    /// <summary>除外フォルダー（bin、obj など）を飛ばして、すべてのファイルを並べる。順序は決まった順。</summary>
    public static List<string>ファイル一覧(string ルート,IReadOnlyCollection<string>除外){
        var 結果=new List<string>();
        var 保留=new Stack<string>();
        保留.Push(ルート);
        while(保留.Count>0){
            var フォルダー=保留.Pop();
            結果.AddRange(Directory.EnumerateFiles(フォルダー));
            foreach(var 子 in Directory.EnumerateDirectories(フォルダー)){
                if(!除外.Contains(Path.GetFileName(子))){
                    保留.Push(子);
                }
            }
        }
        結果.Sort(StringComparer.Ordinal);
        return 結果;
    }
}
