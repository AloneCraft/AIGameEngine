using System.Text.Json;
using System.Text.Json.Nodes;

namespace AIGameEngine.EngineHarness.Tests;

/// <summary>
/// 試験ごとに作る小さなリポジトリ。src/value.json を「実装」とみなし、検査はそれを測定結果として写す。
/// エンジンをビルドせずに、進行役の判断だけを確かめられる。
/// </summary>
internal sealed class SmallRepository:IDisposable{
    internal const string Name="sample.feature";
    internal string Root{get;}=Path.Combine(AppContext.BaseDirectory,"work",Guid.NewGuid().ToString("N"));
    internal Repository Paths{get;}

    internal SmallRepository(){
        Directory.CreateDirectory(this.Root);
        this.Write("AIGameEngine.slnx","<Solution />");
        this.Write(".gitignore",".artifacts/\n");
        this.Write("src/value.json","{\"measures\":{\"height\":1,\"speed\":5}}");
        this.Write("tests/spec.txt","高さは 3 以上");
        using var Git=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("git",["init","-q"]){WorkingDirectory=this.Root})!;
        Git.WaitForExit();
        Assert.Equal(0,Git.ExitCode);
        this.Paths=new(this.Root);
        this.Save(this.Ticket());
        this.Save([Lower()]);
    }

    internal static string[] CopyTo(string File,string Token){
        if(OperatingSystem.IsWindows()){return ["cmd","/c","copy","/y",File.Replace('/','\\'),Token];}
        return ["cp",File,Token];
    }

    internal static string[] PrintAndFail(string File){
        if(OperatingSystem.IsWindows()){return ["cmd","/c","type "+File.Replace('/','\\')+" & exit 1"];}
        return ["sh","-c","cat "+File+"; exit 1"];
    }

    internal static string[] Wait(){
        if(OperatingSystem.IsWindows()){return ["ping","-n","30","127.0.0.1"];}
        return ["sleep","30"];
    }

    internal static FeatureCheck Build()=>new("build",1,"準備",["git","--version"],30);
    internal static FeatureCheck Height()=>new("height",2,"高さ",CopyTo("src/value.json","{measure}"),30,
        Expect:[new("height",JsonElement.Parse("3"),"ge")],StartsFailing:true);
    internal static FeatureMutant Lower()=>new("lower","高さが足りない","src/value.json","\"height\":3","\"height\":2",["height"]);

    internal FeatureTicket Ticket(params FeatureCheck[] Checks){
        if(Checks.Length==0){Checks=[Build(),Height()];}
        return new(Name,"高さを変えられる",[],["壊さない性質"],["手で計算した高さ"],[],[],["src"],["tests"],Checks);
    }

    internal void Implement()=>this.Write("src/value.json","{\"measures\":{\"height\":3,\"speed\":5}}");
    internal void Save(FeatureTicket Ticket)=>FeatureFiles.Write(this.Paths.TicketPath(Name),Ticket);
    internal void Save(FeatureMutant[] Mutants)=>FeatureFiles.Write(this.Paths.MutantsPath(Name),Mutants);
    internal string Read(string Relative)=>File.ReadAllText(Path.Combine(this.Root,Relative));
    internal void Write(string Relative,string Text){
        var Full=Path.Combine(this.Root,Relative);
        Directory.CreateDirectory(Path.GetDirectoryName(Full)!);
        File.WriteAllText(Full,Text);
    }

    internal async Task<(int Code,JsonObject Json)> Run(params string[] Args){
        using var Output=new StringWriter();
        var Code=await Program.Run([..Args,"--engine",this.Root],Output,CancellationToken.None);
        return (Code,JsonNode.Parse(Output.ToString())!.AsObject());
    }

    public void Dispose(){
        foreach(var Item in Directory.EnumerateFiles(this.Root,"*",SearchOption.AllDirectories)){File.SetAttributes(Item,FileAttributes.Normal);}
        Directory.Delete(this.Root,true);
    }
}
