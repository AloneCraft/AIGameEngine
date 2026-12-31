using AIGameEngine.Studio;

/// <summary>Studio のファイルの一覧を、行の部品の作りによらず、ファイルの相対パスで読み、選ぶ。</summary>
internal static class ProbeFiles{
    /// <summary>今見えているファイルの相対パス。フォルダーの行は含まない。</summary>
    internal static IEnumerable<string> Paths(ListView Files)=>Files.Items.OfType<ListViewItem>().Select(PathOf).OfType<string>();
    internal static string? Selected(ListView Files)=>PathOf(Files.SelectedItem as ListViewItem);
    /// <summary>一覧に無いファイルは、理由を付けて失敗にする。</summary>
    internal static void Select(ListView Files,string Name)=>Files.SelectedItem=Files.Items.OfType<ListViewItem>().FirstOrDefault(Item=>string.Equals(PathOf(Item),Name,StringComparison.OrdinalIgnoreCase))
        ??throw new InvalidDataException($"ファイルの一覧に {Name} がありません。見えているのは {string.Join("、",Paths(Files))} です。");
    private static string? PathOf(ListViewItem? Item)=>Item?.Tag is FileTreeRow{IsFile:true} Row?Row.Path:null;
}
