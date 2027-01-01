using AIGameEngine.Authoring.Dcc;

namespace AIGameEngine.Tests.Authoring;

public sealed class DccAssetDependencyAnalyzerTests:IDisposable{
    private readonly string Game=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"cge-deps-"+Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose()=>Directory.Delete(this.Game,recursive:true);

    private void Put(string Relative,string Text="中身"){
        var Full=Path.Combine(this.Game,Relative);
        Directory.CreateDirectory(Path.GetDirectoryName(Full)!);
        File.WriteAllText(Full,Text);
    }

    private DccAssetUse UseOf(string Relative)=>DccAssetDependencyAnalyzer.Scan(this.Game).Assets.Single(Item=>Item.RelativePath==Relative).Use;

    [Fact,Trait("Category","Unit")]
    public void Scan(){
        {
            //日本語の名前、空白、JSON の \u 表記、隣のファイルを指す書き方
            this.Put("Scenes/村.json","""{"a":"Assets/絵/村 の門.png","b":"Assets/\u7d75/\u6a39.png"}""");
            this.Put("Assets/絵/村 の門.png");
            this.Put("Assets/絵/樹.png");
            this.Put("Assets/形/家.gltf","""{"images":[{"uri":"%E5%A3%81.png"}]}""");
            this.Put("Assets/形/壁.png");
            this.Put("Assets/形/計算.cgesurface","#include \"共通.hlsl\"\n");
            this.Put("Assets/形/共通.hlsl");
            Assert.Equal(DccAssetUse.Used,this.UseOf("Assets/絵/村 の門.png"));
            Assert.Equal(DccAssetUse.Used,this.UseOf("Assets/絵/樹.png"));
            Assert.Equal(DccAssetUse.Used,this.UseOf("Assets/形/壁.png"));
            Assert.Equal(DccAssetUse.Used,this.UseOf("Assets/形/共通.hlsl"));
            Assert.Equal(DccAssetUse.Unused,this.UseOf("Assets/形/家.gltf"));
        }
        {
            //まだ保存していないシーンが指す素材も、使用中にする。書きかけの名前は、参照切れに数えない
            this.Put("Assets/絵/置いたばかり.png");
            Assert.Equal(DccAssetUse.Unused,this.UseOf("Assets/絵/置いたばかり.png"));
            var Found=DccAssetDependencyAnalyzer.Scan(this.Game,("Scenes/村.json","""{"a":"Assets/絵/置いたばかり.png","b":"Assets/絵/書きか.png"}"""));
            Assert.Equal(DccAssetUse.Used,Found.Assets.Single(static Item=>Item.RelativePath=="Assets/絵/置いたばかり.png").Use);
            Assert.DoesNotContain(Found.BrokenReferences,static Item=>Item.MissingRelativePath.Contains("書きか",StringComparison.Ordinal));
        }
        {
            //C# の書き方：そのままの場所、素材の一覧、つないだ場所、後ろに動きの名前
            this.Put("ルール/道具.cs","""
                class 道具{
                    const string 鐘="Assets/音/鐘.wav";
                    object 一覧=>Assets.絵2.旗;
                    string 地図=>System.IO.Path.Combine("Assets","地図","村.cgemap");
                    string 動き=>"Assets/人/主人公.glb:歩く";
                    string 顔(string 名)=>$"Assets/顔/{名}.png";
                    string 声(int 番)=>"Assets/声/"+番+".wav";
                }
                """);
            foreach(var Used in (string[])["Assets/音/鐘.wav","Assets/絵2/旗.png","Assets/地図/村.cgemap","Assets/人/主人公.glb"]){
                this.Put(Used);
                Assert.Equal(DccAssetUse.Used,this.UseOf(Used));
            }
            //組み立てる名前は、使っているか決められない
            foreach(var Unknown in (string[])["Assets/顔/笑う.png","Assets/声/12.wav"]){
                this.Put(Unknown);
                Assert.Equal(DccAssetUse.Unknown,this.UseOf(Unknown));
            }
        }
        {
            //C# の注釈や、C# の文字列にファイルの名前だけがあるときも、未使用とは言わない
            this.Put("ルール/注釈.cs","// 隠し絵.png は秋に使う\nclass 注釈{string 別=\"予備\";}");
            this.Put("Assets/絵/隠し絵.png");
            this.Put("Assets/絵/予備.png");
            Assert.Equal(DccAssetUse.Unknown,this.UseOf("Assets/絵/隠し絵.png"));
            Assert.Equal(DccAssetUse.Unknown,this.UseOf("Assets/絵/予備.png"));
        }
        {
            //編集用の元データは未使用にしない。元データが書き出した物は、それだけでは使用中にしない
            this.Put("Assets/Models/岩.shape.json","""{"name":"岩","written":{"Assets/Models/岩.glb":"00"}}""");
            this.Put("Assets/Models/岩.glb");
            this.Put("Assets/Models/知らない.json","""{"written":{"Assets/Models/何か.glb":"00"}}""");
            this.Put("Assets/Sequences/開幕.timeline.json","""{"sounds":[{"wavPath":"Assets/録音/台詞.wav"}]}""");
            this.Put("Assets/録音/台詞.wav");
            Assert.Equal(DccAssetUse.EditingSource,this.UseOf("Assets/Models/岩.shape.json"));
            Assert.Equal(DccAssetUse.EditingSource,this.UseOf("Assets/Models/知らない.json"));
            Assert.Equal(DccAssetUse.Unused,this.UseOf("Assets/Models/岩.glb"));
            Assert.Equal(DccAssetUse.Used,this.UseOf("Assets/録音/台詞.wav"));
        }
        {
            //知らない形式、使用中の素材の隣の同じ名前、付属のファイル
            this.Put("Assets/絵/覚え書き.xyz");
            this.Put("Assets/人/主人公.cgecloth");
            this.Put("Assets/絵/古い.png");
            this.Put("Assets/絵/古い.png.meta","{}");
            Assert.Equal(DccAssetUse.Unknown,this.UseOf("Assets/絵/覚え書き.xyz"));
            Assert.Equal(DccAssetUse.Unknown,this.UseOf("Assets/人/主人公.cgecloth"));
            Assert.Equal(DccAssetUse.Unused,this.UseOf("Assets/絵/古い.png"));
            Assert.Equal(DccAssetUse.Unused,this.UseOf("Assets/絵/古い.png.meta"));
        }
        {
            //素材のフォルダーの中身を並べる C# があれば、どれも未使用とは言わない
            this.Put("ルール/全部.cs","class 全部{object 読む()=>System.IO.Directory.EnumerateFiles(\"Assets\",\"*.png\");}");
            Assert.Empty(DccAssetDependencyAnalyzer.Scan(this.Game).UnusedAssets);
        }
    }

    [Fact,Trait("Category","Unit")]
    public void ScanReportsBrokenReferences(){
        this.Put("Scenes/Main.json","""{"a":"Assets/前/門.glb","b":"Assets/無い.png","c":"Assets/前/石.png"}""");
        this.Put("Assets/後/門.glb");
        this.Put("Assets/一/石.png");
        this.Put("Assets/二/石.png");
        this.Put("道具.cs","class 道具{string A=\"Assets/前/門.glb\";}");
        var Report=DccAssetDependencyAnalyzer.Scan(this.Game);
        DccBrokenReference Find(string Source,string Missing)=>Report.BrokenReferences.Single(Item=>Item.SourceRelativePath==Source&&Item.MissingRelativePath==Missing);
        Assert.Equal(4,Report.BrokenReferences.Count);
        Assert.Equal("Assets/後/門.glb",Find("Scenes/Main.json","Assets/前/門.glb").SuggestedRepairPath);
        Assert.True(Find("Scenes/Main.json","Assets/前/門.glb").CanRepair);
        //候補がない、候補が 2 つ、C# は、自動で直さない
        Assert.False(Find("Scenes/Main.json","Assets/無い.png").CanRepair);
        Assert.False(Find("Scenes/Main.json","Assets/前/石.png").CanRepair);
        Assert.False(Find("道具.cs","Assets/前/門.glb").CanRepair);
    }

    /// <summary>リポジトリにある本物のゲームで、使っている素材を未使用と言わない。</summary>
    [Fact,Trait("Category","Unit")]
    public void ScanRealGame(){
        var Root=AppContext.BaseDirectory;
        while(!File.Exists(Path.Combine(Root,"AIGameEngine.slnx"))){Root=Path.GetDirectoryName(Root)!;}
        var Report=DccAssetDependencyAnalyzer.Scan(Path.Combine(Root,"Games","灯守の旅"));
        Assert.Empty(Report.UnreadFiles);
        Assert.Contains(Report.Assets,static Item=>Item.Use==DccAssetUse.Used&&Item.RelativePath.EndsWith(".cgetileset",StringComparison.Ordinal));
        Assert.DoesNotContain(Report.UnusedAssets,static Item=>Item.EndsWith(".cgemap",StringComparison.Ordinal)||Item.EndsWith(".cgeui",StringComparison.Ordinal));
    }
}
