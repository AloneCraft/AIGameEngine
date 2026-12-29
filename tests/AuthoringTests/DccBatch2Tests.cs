using System.Buffers.Binary;
using System.Net;
using System.Numerics;
using System.Text;
using System.Text.Json;
using AIGameEngine.Authoring.Dcc;

namespace AIGameEngine.AuthoringTests;

public sealed class DccBatch2Tests {
    [Fact]
    public void AssetBridgeWritesValidGlbAndSidecars(){
        var Dir=Path.Combine(Path.GetTempPath(),"aige-dcc-bridge-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Dir);
        try{
            var Mesh=DccSdfMesher.ToMesh(DccSdfNode.Sphere(Vector3.Zero,0.5f),new(-1,-1,-1),new(1,1,1),Resolution:8);
            var Glb=DccAssetBridge.SaveGeometryAsGlb(Dir,"Hero Ball",Mesh);
            Assert.Equal("Assets/Models/Hero_Ball.glb",Glb.RelativePath);
            var Bytes=File.ReadAllBytes(Glb.FullPath);
            Assert.Equal(0x46546C67u,BinaryPrimitives.ReadUInt32LittleEndian(Bytes.AsSpan(0,4))); // glTF
            Assert.Equal(2u,BinaryPrimitives.ReadUInt32LittleEndian(Bytes.AsSpan(4,4)));
            Assert.Equal((uint)Bytes.Length,BinaryPrimitives.ReadUInt32LittleEndian(Bytes.AsSpan(8,4)));

            var JsonLen=BinaryPrimitives.ReadUInt32LittleEndian(Bytes.AsSpan(12,4));
            var JsonText=Encoding.UTF8.GetString(Bytes,20,(int)JsonLen).TrimEnd();
            using var Parsed=JsonDocument.Parse(JsonText);
            Assert.Equal("2.0",Parsed.RootElement.GetProperty("asset").GetProperty("version").GetString());

            var Mat=DccAssetBridge.SaveMaterialRecipe(Dir,new DccMaterialRecipe{
                Name="MossyRock",
                ToonSteps=3,
                Layers=[new("Base",new Vector3(0.4f,0.4f,0.4f),0.7f,0.0f,Vector3.Zero,DccMaskSource.Uniform,1f)]
            });
            Assert.True(File.Exists(Mat.FullPath));
            Assert.Equal(3,Mat.SidecarRelativePaths.Count);

            var Seq=DccAssetBridge.SaveSequenceAsset(Dir,new DccSequenceAsset{SequenceId="intro-cut",LengthTicks=120},[new DccCameraCut(0,120,"Main",50f)]);
            Assert.True(File.Exists(Seq.FullPath));

            var Canvas=new DccPixelCanvas{Width=4,Height=4,Layers=[new DccPixelLayer{Name="L0",Width=4,Height=4,Indices=new byte[16]}]};
            Canvas.Palette.Colors.Add(new DccRgba8(255,0,128,255));
            Canvas.Layers[0].SetPixel(1,1,1);
            var Sprite=DccAssetBridge.SaveSpriteAsPng(Dir,"HeroIcon",Canvas);
            Assert.True(File.Exists(Sprite.FullPath));

            var Music=DccAssetBridge.SaveMusicAsset(Dir,new DccMusicMap{Title="FieldTheme",Bpm=120},new float[480],48000);
            Assert.True(File.Exists(Music.FullPath));
            Assert.Single(Music.SidecarRelativePaths);
        }finally{
            if(Directory.Exists(Dir)){Directory.Delete(Dir,recursive:true);}
        }
    }

    private sealed class StubHandler(Func<HttpRequestMessage,HttpResponseMessage> Respond):HttpMessageHandler {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage Request,CancellationToken CancellationToken)=>
            Task.FromResult(Respond(Request));
    }

    [Fact]
    public void HttpExternalGeneratorEnforcesApprovalAndHidesSecret(){
        string? SeenAuth=null;
        using var Client=new HttpClient(new StubHandler(Req=>{
            SeenAuth=Req.Headers.Authorization?.ToString();
            return new HttpResponseMessage(HttpStatusCode.OK){
                Content=new ByteArrayContent(Encoding.UTF8.GetBytes("""{"data":[{"url":"https://example.invalid/out.png"}]}"""))
            };
        }));
        var Config=new DccHttpGeneratorConfig("HttpExternalAI","https://example.invalid/v1/generate","demo-model","MY_KEY");
        var Gen=new DccHttpExternalGenerator(Config,Client,Key=>Key=="MY_KEY"?"sk-secret-123":null);

        var Unapproved=new DccExternalGenerationRequest("HttpExternalAI","demo-model","城門","CC0",0.04m,AuthorApproved:false);
        Assert.Throws<UnauthorizedAccessException>(()=>DccExternalGeneratorGateway.Run(Gen,Unapproved,DateTimeOffset.UtcNow));
        Assert.Null(SeenAuth);

        var Approved=Unapproved with{AuthorApproved=true};
        var Result=DccExternalGeneratorGateway.Run(Gen,Approved,DateTimeOffset.UtcNow);
        Assert.Equal("Bearer sk-secret-123",SeenAuth);
        Assert.NotEmpty(Result.Payload);
        Assert.DoesNotContain("sk-secret-123",Result.Provenance.ToString(),StringComparison.Ordinal);
    }

    [Fact]
    public void HttpExternalGeneratorRejectsMissingKeyAndBadStatus(){
        using var Client=new HttpClient(new StubHandler(_=>new HttpResponseMessage(HttpStatusCode.TooManyRequests)));
        var Config=new DccHttpGeneratorConfig("HttpExternalAI","https://example.invalid/v1/generate","demo-model","MISSING");
        var MissingGen=new DccHttpExternalGenerator(Config,Client,_=>null);
        var Req=new DccExternalGenerationRequest("HttpExternalAI","demo-model","城門","CC0",0.04m,AuthorApproved:true);
        Assert.Throws<InvalidOperationException>(()=>DccExternalGeneratorGateway.Run(MissingGen,Req,DateTimeOffset.UtcNow));

        var ErrGen=new DccHttpExternalGenerator(Config,Client,_=>"present-key");
        var Ex=Assert.Throws<HttpRequestException>(()=>DccExternalGeneratorGateway.Run(ErrGen,Req,DateTimeOffset.UtcNow));
        Assert.Contains("429",Ex.Message,StringComparison.Ordinal);
        Assert.DoesNotContain("present-key",Ex.Message,StringComparison.Ordinal);
    }
}
