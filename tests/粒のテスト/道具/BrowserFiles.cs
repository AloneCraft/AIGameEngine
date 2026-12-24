namespace CSharpGameEngine.Effects.Tests;

/// <summary>この機材のブラウザー。Windows では Edge か Chrome、ほかでは環境変数か、入れてある Chromium。</summary>
internal static class BrowserFiles {
    /// <summary>ブラウザーの場所を書く環境変数。</summary>
    internal const string Variable="AIGE_BROWSER";
    internal static string Program { get; }=Find();
    private static string Find(){
        if(Environment.GetEnvironmentVariable(Variable) is { Length:>0 } Given){ return Given; }
        var Places=new[]{ Environment.SpecialFolder.ProgramFilesX86,Environment.SpecialFolder.ProgramFiles,Environment.SpecialFolder.LocalApplicationData }.Select(Environment.GetFolderPath)
            .SelectMany(static Root=>new[]{ Path.Combine(Root,"Microsoft","Edge","Application","msedge.exe"),Path.Combine(Root,"Google","Chrome","Application","chrome.exe") })
            .Concat((Environment.GetEnvironmentVariable("PATH")??"").Split(Path.PathSeparator).SelectMany(static Folder=>new[]{ "chromium","google-chrome","microsoft-edge" }.Select(Name=>Path.Combine(Folder,Name))));
        return Places.FirstOrDefault(File.Exists)??throw new FileNotFoundException($"Edge、Chrome、Chromium のどれかが必要です。環境変数 {Variable} に場所を書けます。");
    }
}
