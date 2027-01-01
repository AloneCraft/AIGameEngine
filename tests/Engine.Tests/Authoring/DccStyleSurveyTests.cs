using AIGameEngine.Authoring.Dcc;
using AIGameEngine.Runtime.Windows;

namespace AIGameEngine.Tests.Authoring;

public sealed class DccStyleSurveyTests:IDisposable{
    private readonly string Game=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"cge-style-"+Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose()=>Directory.Delete(this.Game,recursive:true);

    private string Full(string Relative)=>Path.Combine(this.Game,Relative);

    /// <summary>上から順に、色の帯が並ぶ絵。</summary>
    private static DccPicture Bands(params (DccRgba8 Color,int Rows)[] Bands){
        const int Width=32;
        byte[] Pixels=[..Bands.SelectMany(static Band=>Enumerable.Repeat(Band.Color,Band.Rows*Width)).SelectMany(static Color=>new[]{Color.R,Color.G,Color.B,Color.A})];
        return new(Pixels,Width,Pixels.Length/4/Width);
    }

    private void PutPicture(string Relative,DccPicture Picture)=>DccVideoFileWriter.WritePngRgba8(this.Full(Relative),Picture.Width,Picture.Height,Picture.Rgba8);

    private static float[] Tone(float Height,float Seconds=1f)=>[..Enumerable.Range(0,(int)(48000*Seconds)).Select(Index=>Height*MathF.Sin(2f*MathF.PI*1000f*Index/48000f))];

    [Fact,Trait("Category","Unit")]
    public void Extract(){
        {
            //割合の多い順に並び、ほとんど同じ色は 1 つにまとまる。見えない所は数えない
            var Style=DccInspirationExtractor.Extract("森","森.png",Bands((new(200,40,40,255),10),(new(206,46,44,255),2),(new(40,60,200,255),6),(new(0,255,0,0),20)));
            Assert.Equal(2,Style.Palette.Count);
            Assert.Equal(0.667,Style.Palette[0].Ratio,3);
            Assert.Equal("#283CC8",Style.Palette[1].Hex);
            Assert.InRange(Style.AverageSaturation,Style.Guide.MinSaturation,Style.Guide.MaxSaturation);
        }
        {
            //全部が透明なら、作り物の色を返さない
            Assert.Throws<InvalidOperationException>(()=>DccInspirationExtractor.Extract("空","空.png",Bands((new(1,2,3,0),4))));
        }
    }

    [Fact,Trait("Category","Unit")]
    public void SaveStyle(){
        var Style=DccInspirationExtractor.Extract("森","森.png",Bands((new(200,40,40,255),10),(new(40,60,200,255),6),(new(240,230,60,255),3)));
        var Saved=DccAssetBridge.SaveStyle(this.Game,Style);
        Assert.Equal(Style.ToJson(),DccStyleRecipe.ReadJson(File.ReadAllText(Saved.FullPath)).ToJson());
        //ゲームの読み手で読め、いちばん多い色が材質の色になる
        var Look=MeshMaterials.Read(File.ReadAllBytes(this.Full(Saved.SidecarRelativePaths[0])));
        Assert.Equal("#C82828",DccColor.ToHex(DccColor.FromLinear(new(Look.ColorR,Look.ColorG,Look.ColorB))));
        Assert.True(File.Exists(this.Full(Look.Program!)));
    }

    [Fact,Trait("Category","Unit")]
    public void Scan(){
        this.PutPicture("Assets/派手.png",Bands((new(255,0,0,255),4)));
        this.PutPicture("Assets/普通.png",Bands((new(150,110,90,255),4)));
        this.PutPicture("Assets/むき.png",Bands((new(128,128,255,255),4)));
        Directory.CreateDirectory(this.Full("Assets"));
        File.WriteAllText(this.Full("Assets/石.material.json"),"""{"ColorR":0.3,"ColorG":0.2,"ColorB":0.1,"NormalMap":"Assets/むき.png","OutlineWidth":0.02}""");
        File.WriteAllText(this.Full("Assets/曲.ogg"),"音");
        DccVideoFileWriter.WriteWavMono16(this.Full("Assets/大きい.wav"),Tone(0.9f),48000);
        var Report=DccStyleSurvey.Scan(this.Game,DccStyleGuide.Common);
        DccStyleState State(string Name)=>Report.Items.Single(Item=>Item.RelativePath.EndsWith(Name,StringComparison.Ordinal)).State;
        Assert.Equal(DccStyleState.OutOfRange,State("派手.png"));
        Assert.Equal(DccStyleState.InRange,State("普通.png"));
        Assert.Equal(DccStyleState.OutOfRange,State("石.material.json"));
        Assert.Equal(DccStyleState.NotMeasured,State("曲.ogg"));
        Assert.Equal(DccStyleState.OutOfRange,State("大きい.wav"));
        //向きを色で書いた絵は、見える色として数えない
        Assert.DoesNotContain(Report.Items,static Item=>Item.RelativePath.EndsWith("むき.png",StringComparison.Ordinal));
    }

    [Fact,Trait("Category","Unit")]
    public void SaveHarmonizedCopy(){
        {
            //写しが範囲に入り、元の絵は変わらない
            this.PutPicture("Assets/派手.png",Bands((new(255,40,20,255),4),(new(90,20,200,255),4)));
            var Before=File.ReadAllBytes(this.Full("Assets/派手.png"));
            var Copy=DccAssetBridge.SaveHarmonizedCopy(this.Game,"Assets/派手.png",DccStyleGuide.Common);
            Assert.True(Copy.InRange);
            Assert.Equal(Before,File.ReadAllBytes(this.Full("Assets/派手.png")));
            Assert.InRange(DccPicture.Load(this.Full(Copy.RelativePath)).Tone()!.Value.Saturation,0.15,0.78);
            Assert.NotEqual(Copy.RelativePath,DccAssetBridge.SaveHarmonizedCopy(this.Game,"Assets/派手.png",DccStyleGuide.Common).RelativePath);
        }
        {
            DccVideoFileWriter.WriteWavMono16(this.Full("Assets/小さい.wav"),Tone(0.01f),48000);
            var Copy=DccAssetBridge.SaveHarmonizedCopy(this.Game,"Assets/小さい.wav",DccStyleGuide.Common);
            Assert.True(Copy.InRange);
            Assert.InRange(Copy.After.LoudnessLufs!.Value,-24.0,-12.0);
        }
    }

    [Fact,Trait("Category","Unit")]
    public void Measure(){
        //測り方の決まりにある確かめ方: 片側だけの 1 kHz、上限いっぱいの音は -3.01 LUFS
        Assert.Equal(-3.01,DccLoudness.Measure([Tone(1f,2f)],48000).Lufs!.Value,1);
        Assert.Equal(-23.01,DccLoudness.Measure([Tone(0.1f,2f)],48000).Lufs!.Value,1);
        Assert.Null(DccLoudness.Measure([new float[4800]],48000).Lufs);
        //0.4 秒より短い効果音も測れる
        Assert.Equal(-3.0,DccLoudness.Measure([Tone(1f,0.1f)],48000).Lufs!.Value,0);
    }
}
