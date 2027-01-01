using System.Net;
using System.Text;
using System.Text.Json;
using AIGameEngine.Authoring.Dcc;
using Xunit;

namespace AIGameEngine.AuthoringTests;

/// <summary>外のサービスを手元の偽の応答に置き換え、受け取った素材がゲームに残ることを確かめる。</summary>
public sealed class DccExternalGenerationTests:IDisposable{
    private readonly string Game=Path.Combine(Path.GetTempPath(),"aige_dcc_external_"+Guid.NewGuid().ToString("N"));
    public DccExternalGenerationTests()=>Directory.CreateDirectory(this.Game);
    public void Dispose()=>Directory.Delete(this.Game,recursive:true);
    private const string Key="test-key-not-real";
    private static readonly byte[] Png=[0x89,0x50,0x4E,0x47,0x0D,0x0A,0x1A,0x0A,1,2,3,4,5,6,7,8];
    private static readonly DccExternalGenerationRequest Request=new("偽のサービス","model-x","城門","CC0",0.04m,AuthorApproved:true);

    private sealed class FakeService(Func<HttpRequestMessage,CancellationToken,Task<byte[]>> Respond):HttpMessageHandler{
        internal readonly List<(string Url,bool HasKey,string Body)> Seen=[];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage Message,CancellationToken Token){
            var Body="";
            if(Message.Content!=null){Body=await Message.Content.ReadAsStringAsync(Token);}
            this.Seen.Add((Message.RequestUri!.ToString(),Message.Headers.Authorization!=null,Body));
            return new(HttpStatusCode.OK){Content=new ByteArrayContent(await Respond(Message,Token))};
        }
    }
    private static async Task<DccExternalGenerationResult> Run(FakeService Service,CancellationToken Token=default){
        using var Client=new HttpClient(Service);
        var Generator=new DccHttpExternalGenerator(new("偽のサービス","https://example.invalid/v1/images","model-x","FAKE"),Client,static _=>Key);
        return await DccExternalGeneratorGateway.RunAsync(Generator,Request,DateTimeOffset.UnixEpoch,Token);
    }
    private DccGenerationEntry Save(DccExternalGenerationResult Result)=>DccAssetBridge.SaveGeneratedMedia(this.Game,"城門",Request,Result,IsPreview:false);

    [Fact,Trait("Category","Unit")]
    public async Task ImagesInTheAnswerAreSavedAndRecordedPerGame(){
        var Service=new FakeService(static (_,_)=>Task.FromResult(Encoding.UTF8.GetBytes($$"""{"data":[{"b64_json":"{{Convert.ToBase64String(Png)}}"},{"b64_json":"{{Convert.ToBase64String(Png)}}"}]}""")));
        var Entry=this.Save(await Run(Service));
        Assert.Equal(["Assets/ExternalAi/城門.png","Assets/ExternalAi/城門2.png"],Entry.Files);
        Assert.Equal(Png,File.ReadAllBytes(Path.Combine(this.Game,Entry.Files[0])));

        //相手の知らない項目は送らない。
        using(var Body=JsonDocument.Parse(Service.Seen[0].Body)){Assert.Equal(["model","prompt"],Body.RootElement.EnumerateObject().Select(static Item=>Item.Name));}

        //2 回目も、前の素材と記録を残す。
        this.Save(await Run(Service));
        var Log=DccAssetBridge.ReadGenerationLog(this.Game);
        Assert.Equal(2,Log.Count);
        Assert.Equal("Assets/ExternalAi/城門3.png",Log[0].Files[0]);
        Assert.Equal(0.04m,Log[1].EstimatedCostUsd);
        Assert.All(Directory.EnumerateFiles(this.Game,"*",SearchOption.AllDirectories),static Full=>Assert.DoesNotContain(Key,File.ReadAllText(Full)));
        Assert.Empty(DccAssetBridge.ReadGenerationLog(Path.Combine(this.Game,"別のゲーム")));
    }

    [Fact,Trait("Category","Unit")]
    public async Task LinkIsFollowedWithoutTheKey(){
        var Service=new FakeService(static (Message,_)=>{
            if(Message.Method==HttpMethod.Get){return Task.FromResult(Png);}
            return Task.FromResult(Encoding.UTF8.GetBytes("""{"data":[{"url":"https://files.invalid/out.png"}]}"""));
        });
        Assert.Equal(["Assets/ExternalAi/城門.png"],this.Save(await Run(Service)).Files);
        Assert.True(Service.Seen[0].HasKey);
        Assert.Equal(("https://files.invalid/out.png",false),(Service.Seen[1].Url,Service.Seen[1].HasKey));
    }

    [Fact,Trait("Category","Unit")]
    public async Task AnswerWithoutMediaIsNotReportedAsDone(){
        var Result=await Run(new FakeService(static (_,_)=>Task.FromResult("""{"message":"queued"}"""u8.ToArray())));
        Assert.Throws<InvalidDataException>(()=>this.Save(Result));
        Assert.Empty(DccAssetBridge.ReadGenerationLog(this.Game));
    }

    [Fact,Trait("Category","Unit")]
    public async Task WaitingCanBeCancelled(){
        using var Stop=new CancellationTokenSource();
        var Waiting=Run(new FakeService(static async (_,Token)=>{
            await Task.Delay(Timeout.Infinite,Token);
            return [];
        }),Stop.Token);
        Assert.False(Waiting.IsCompleted);
        Stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>Waiting);
    }

    [Fact,Trait("Category","Unit")]
    public void PreviewSavesNoMaterial(){
        var Preview=Request with{ProviderName="LocalPreviewAI"};
        var Result=DccExternalGeneratorGateway.Run(new DccLocalPreviewGenerator(),Preview,DateTimeOffset.UnixEpoch);
        var Entry=DccAssetBridge.SaveGeneratedMedia(this.Game,"城門",Preview,Result,IsPreview:true);
        Assert.Empty(Entry.Files);
        Assert.True(Assert.Single(DccAssetBridge.ReadGenerationLog(this.Game)).IsPreview);
        Assert.False(Directory.Exists(Path.Combine(this.Game,"Assets")));
    }

    [Fact,Trait("Category","Unit")]
    public void KeyIsNotSentOverPlainHttp()=>Assert.Throws<ArgumentException>(static ()=>new DccHttpExternalGenerator(new("外","http://example.invalid/v1","m")));
}
