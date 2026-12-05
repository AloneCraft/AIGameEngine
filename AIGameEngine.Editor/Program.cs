using AIGameEngine.Editor;
using AIGameEngine.Authoring;
namespace AIGameEngine.Editor;
internal static class Program{
    [STAThread]
    private static void Main(string[]Args){
        ApplicationConfiguration.Initialize();
        var Index=Array.IndexOf(Args,"--game");
        var Scene=Array.IndexOf(Args,"--scene");
        WorkspaceOptions 前の値=WorkspaceOptions.Parse(Args);
        string?選んだ値;
        if(Index<0){
            選んだ値=null;
        }else{
            選んだ値=Args.ElementAtOrDefault(Index+1);
        }
        string?選んだ値2;
        if(Scene<0){
            選んだ値2=null;
        }else{
            選んだ値2=Args.ElementAtOrDefault(Scene+1);
        }
        Application.Run(new Studio(前の値,選んだ値,
            選んだ値2));
    }
}
