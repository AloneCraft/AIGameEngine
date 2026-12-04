using AIGameEngine.Authoring;
using AIGameEngine.Editor;
internal static class Program {
    [STAThread]
    private static void Main(string[] Args){
        ApplicationConfiguration.Initialize();
        var Index=Array.IndexOf(Args,"--game");
        var Scene=Array.IndexOf(Args,"--scene");
        Application.Run(new Studio(WorkspaceOptions.Parse(Args),Index<0?null:Args.ElementAtOrDefault(Index+1),
            Scene<0?null:Args.ElementAtOrDefault(Scene+1)));
    }
}
