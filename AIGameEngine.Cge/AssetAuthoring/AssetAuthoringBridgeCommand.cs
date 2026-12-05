using AIGameEngine.Bridge.Hosting;
namespace AIGameEngine.Cge.AssetAuthoring;
/// <summary>`Cge` の下位コマンドの入口。引数は下位コマンドの名前を除いた残り。</summary>
internal static class AssetAuthoringBridgeCommand{
    internal static async Task<int>RunAsync(string[]Arguments){
        if(ImageModelCommands.Run(Arguments)is{}AuthoringExit){return AuthoringExit;}
        if(BridgeServeCommand.TryParse(Arguments,out var PipeName,out var OwnerProcessId)){
            await BridgeServerHost.RunArgumentsAsync(
                PipeName,(Arguments,Cancellation)=>{(int ExitCode,string Output)選んだ値;
                if(Arguments.Length==2){
                    選んだ値=AssetAuthoringBridgeWorker.Run(Arguments[0],Arguments[1],Cancellation);
                }else{
                    選んだ値=(2,"Two request paths are required.");
                }
                return 選んだ値;},TimeSpan.FromMinutes(15),OwnerProcessId:OwnerProcessId);
            return 0;
        }
        if(Arguments.Length!=2){
            Console.Error.WriteLine(
                "Usage: Cge asset-authoring <request.json> <result.json>");
            Console.Error.WriteLine(
                "       Cge asset-authoring --serve <pipeName>");
            return 2;
        }
        (var ExitCode,var Output)=AssetAuthoringBridgeWorker.Run(Arguments[0],Arguments[1]);
        if(Output.Length>0){
            if(ExitCode==0){Console.WriteLine(Output);}else{Console.Error.WriteLine(Output);}
        }
        return ExitCode;
    }
}
