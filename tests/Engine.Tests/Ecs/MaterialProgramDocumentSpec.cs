using AIGameEngine.ShaderArtifacts;
using Xunit;
namespace ECSのテスト;
/// <summary>材質の計算の設定（//@ の行）の読み取り。</summary>
public sealed class MaterialProgramDocumentSpec{
    private const string Hidden="> sceneDistance)";
    private static int Count(string Text)=>Text.Split(Hidden).Length-1;
    private static string Compose(string Text)=>MaterialProgramDocument.Parse(Text).Compose("",Text);
    [Fact,Trait("Category","Unit")]
    public void IgnoresDepth(){
        {
            //書かなければ、手前の物に隠れる。
            Assert.False(MaterialProgramDocument.Parse("//@blend Additive\n").IgnoresDepth);
        }
        {
            //書くと、手前の物で隠す文だけが抜ける。
            Assert.True(MaterialProgramDocument.Parse("//@blend Additive\n//@nodepth\n").IgnoresDepth);
            Assert.Equal(Count(Compose("//@blend Additive\n"))-1,Count(Compose("//@blend Additive\n//@nodepth\n")));
        }
        {
            //奥行きを書く材質と、貼る絵と、体積では使えない。
            foreach(var Blend in (string[])["Opaque","Masked","Decal","Volume"]){
                Assert.Throws<InvalidDataException>(()=>MaterialProgramDocument.Parse($"//@blend {Blend}\n//@nodepth\n"));
            }
        }
    }
    [Fact,Trait("Category","Unit")]
    public void ScreenPlace(){
        {
            //書かなければ、焦点のぼけの後。前の絵は、書かなくても読める。
            var Document=MaterialProgramDocument.Parse("//@blend Screen\n");
            Assert.Equal((MaterialProgramScreenPlace.AfterFocus,true),(Document.ScreenPlace,Document.ReadsScene));
        }
        {
            //前にも掛けられる。
            Assert.Equal(MaterialProgramScreenPlace.BeforeFocus,MaterialProgramDocument.Parse("//@blend Screen\n//@screen BeforeFocus\n").ScreenPlace);
        }
        {
            //ほかの重ね方では、掛ける時を選べない。画面には頂点も面も無いので、動かす計算と面の向きは断る。
            foreach(var Text in (string[])["//@blend Additive\n//@screen BeforeFocus\n","//@blend Screen\n//@offset\n","//@blend Screen\n//@normal\n","//@blend Screen\n//@nodepth\n","//@blend Screen\n//@screen Later\n"]){
                Assert.Throws<InvalidDataException>(()=>MaterialProgramDocument.Parse(Text));
            }
        }
        {
            //描く計算は、画面を覆う頂点と、置き換える画素の 2 つだけ。影は落とさない。
            var Document=MaterialProgramDocument.Parse("//@blend Screen\n");
            Assert.Equal(["ProgramVSMain","ProgramBlendPSMain"],Document.Entries().Select(static Entry=>Entry.LogicalName));
            Assert.False(Document.HasOwnShadow);
        }
    }
    [Fact,Trait("Category","Unit")]
    public void Parse(){
        {
            //数の範囲を外れた設定と、知らない設定は断る。
            Assert.Throws<InvalidDataException>(()=>MaterialProgramDocument.Parse("//@pieces 5\n"));
            Assert.Throws<InvalidDataException>(()=>MaterialProgramDocument.Parse("//@interpolate 0\n"));
            Assert.Throws<InvalidDataException>(()=>MaterialProgramDocument.Parse("//@unknown\n"));
        }
        {
            //1 個ごとの値と、なめらかにつなぐ値の数を読む。体積の重ね方も読める。
            var Document=MaterialProgramDocument.Parse("//@blend Volume\n//@pieces 4\n//@interpolate 2\n");
            Assert.Equal((MaterialProgramBlend.Volume,4,2),(Document.Blend,Document.PieceValues,Document.Interpolants));
        }
    }
    /// <summary>動きの量を描く入口は、不透明か抜く材質が頂点を動かすときだけ要る。</summary>
    [Fact,Trait("Category","Unit")]
    public void Entries(){
        foreach(var (Text,Wanted) in ((string,int)[])[("",0),("//@offset\n",2),("//@blend Masked\n//@offset\n",2),("//@blend Translucent\n//@offset\n",0)]){
            Assert.Equal(Wanted,MaterialProgramDocument.Parse(Text).Entries().Count(static Entry=>Entry.LogicalName.StartsWith("ProgramMotion",StringComparison.Ordinal)));
        }
    }
}
