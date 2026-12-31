namespace AIGameEngine.Tests;

/// <summary>試験が別のプロセスとして起動する道具と、機能票の検査役の入口。試験そのものは dotnet test が動かす。</summary>
internal static class Program{
    private static async Task<int> Main(string[] Args){
        //検査役は、自分の写しをほかの道具に見せかけて起動する。渡される引数は決まっていない
        if(Environment.GetEnvironmentVariable(AIGameEngine.EngineProbe.StudioBusyProbe.PretendVariable) is {Length:>0}){return AIGameEngine.EngineProbe.Program.RunMain(Args);}
        switch(Args){
            //LiveCompiler は、Studio.Desktop でない道具を引数なしで起動する
            case []:return await AIGameEngine.Compiler.GameCompilerEntry.RunMain([]);
            case ["--game-compiler",..var Rest]:return await AIGameEngine.Compiler.GameCompilerEntry.RunMain(Rest);
            case ["--cge",..var Rest]:return await AIGameEngine.Cge.Program.RunMain(Rest);
            case ["--engine-probe",..var Rest]:return AIGameEngine.EngineProbe.Program.RunMain(Rest);
            case ["--ecs-measurement",..var Rest]:return AIGameEngine.EcsMeasurement.EcsMeasurementRunner.RunMain(Rest);
            case ["--gi-reference",..var Rest]:return AIGameEngine.GiReference.Program.RunMain(Rest);
            case ["--play-latency",..var Rest]:return await PlayLatencyRunner.RunMain(Rest);
            default:
                Console.Error.WriteLine("使い方: Engine.Tests --game-compiler | --cge | --engine-probe | --ecs-measurement | --gi-reference | --play-latency 引数...");
                return 2;
        }
    }
}
