using System.Text;
using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;
using AIGameEngine.Ui;
using Xunit;

namespace AIGameEngine.AuthoringTests;

/// <summary>多言語の道具が、ゲームの読む表を作り、人の書いた文を失わないことを確かめる。</summary>
public sealed class DccLocalizationTests:IDisposable{
    private readonly string Game=Path.Combine(Path.GetTempPath(),"aige_dcc_locale_"+Guid.NewGuid().ToString("N"));
    public DccLocalizationTests()=>Directory.CreateDirectory(this.Game);
    public void Dispose()=>Directory.Delete(this.Game,recursive:true);
    private TextTable ReadTable(string Relative)=>TextTable.Parse(File.ReadAllBytes(Path.Combine(this.Game,Relative)));

    [Fact,Trait("Category","Unit")]
    public void EditedTextsReachTheGameTable(){
        var Recipe=DccLocalizationRecipe.CreateDefault("言葉");
        DccLocalizationEngine.Add(Recipe,"menu.help").Translations["ja"]="手伝い";
        DccLocalizationEngine.Rename(Recipe,Recipe.Entries[0].Key,"menu.start");
        Recipe.Entries[0].Translations["en"]="Play, \"now\"";
        DccLocalizationEngine.Remove(Recipe,Recipe.Entries[1].Key);
        DccLocalizationEngine.AddLocale(Recipe,"fr");
        DccLocalizationEngine.RemoveLocale(Recipe,"ko");
        var Saved=DccAssetBridge.SaveLocalizationAsset(this.Game,Recipe);

        {
            //ゲームの読み手で、足した言葉、変えた名前、直した文が読める。
            var Table=this.ReadTable(Saved.RelativePath);
            Assert.Equal(["ja","en","zh","fr"],Table.Languages);
            Assert.Equal("Play, \"now\"",Table.Get("en","menu.start"));
            Assert.Equal("手伝い",Table.Get("ja","menu.help"));
            //文の無い言語では、基準の言語の文が出る。
            Assert.Equal("手伝い",Table.Get("fr","menu.help"));
        }
        {
            //編集データを開き直すと、同じ物に戻る。
            var File_=Assert.Single(DccRecipeFiles.List(this.Game,DccLocalizationRecipe.Folder,DccLocalizationRecipe.Suffix));
            Assert.Equal(Recipe.ToJson(),DccLocalizationRecipe.ReadJson(File.ReadAllText(File_.FullPath)).ToJson());
        }
        {
            //同じ名前、空の名前、基準の言語の削除は断る。
            Assert.Throws<InvalidOperationException>(()=>DccLocalizationEngine.Add(Recipe,"menu.start"));
            Assert.Throws<InvalidOperationException>(()=>DccLocalizationEngine.Add(Recipe," "));
            Assert.Throws<InvalidOperationException>(()=>DccLocalizationEngine.AddLocale(Recipe,"JA"));
            Assert.Throws<InvalidOperationException>(()=>DccLocalizationEngine.RemoveLocale(Recipe,"ja"));
        }
    }

    [Fact,Trait("Category","Unit")]
    public void ShorteningKeepsTheOriginalText(){
        var Recipe=DccLocalizationRecipe.CreateDefault("Strings");
        var Entry=Recipe.Entries[0];
        Entry.MaxWidthPxDesktop=Entry.MaxWidthPxMobile=150;
        var Long=Entry.Translations["en"]="Start a brand new adventure";
        var Before=Recipe.ToJson();
        var Issue=DccLocalizationEngine.Audit(Recipe).OverflowIssues.First(Issue=>Issue.Key==Entry.Key&&Issue.Locale=="en");
        //調べるだけでは、文は変わらない。
        Assert.Equal(Before,Recipe.ToJson());
        Assert.True(DccLocalizationEngine.EstimateTextWidthPx(Issue.SuggestedShortText,Recipe.FontSizePx)<=150);

        DccLocalizationEngine.Shorten(Recipe,Entry.Key,"en",Issue.SuggestedShortText);
        DccLocalizationEngine.Shorten(Recipe,Entry.Key,"en","Go");
        var Reopened=DccLocalizationRecipe.ReadJson(Recipe.ToJson());
        Assert.Equal("Go",Reopened.Entries[0].Translations["en"]);
        Assert.True(DccLocalizationEngine.Restore(Reopened,Entry.Key,"en"));
        Assert.Equal(Long,Reopened.Entries[0].Translations["en"]);
        Assert.False(DccLocalizationEngine.Restore(Reopened,Entry.Key,"en"));
    }

    [Fact,Trait("Category","Unit")]
    public void TableWrittenByHandIsAdoptedNotOverwritten(){
        var Table=Path.Combine(this.Game,"Assets","Text","Game.json");
        Directory.CreateDirectory(Path.GetDirectoryName(Table)!);
        File.WriteAllText(Table,"""{"ja":{"hi":"やあ"},"en":{"hi":"Hi"}}""");
        var Recipe=DccLocalizationRecipe.CreateDefault("Game");
        Assert.Throws<InvalidOperationException>(()=>DccAssetBridge.SaveLocalizationAsset(this.Game,Recipe));
        Assert.Contains("やあ",File.ReadAllText(Table));

        var Adopted=DccAssetBridge.AdoptTextTable(this.Game,"Game");
        Adopted.Entries[0].Translations["en"]="Hello";
        DccAssetBridge.SaveLocalizationAsset(this.Game,Adopted);
        Assert.Equal("Hello",this.ReadTable("Assets/Text/Game.json").Get("en","hi"));
        Assert.Equal("やあ",this.ReadTable("Assets/Text/Game.json").Get("ja","hi"));
        Assert.Equal(["Assets/Text/Game.json"],DccAssetBridge.TextTablesIn(this.Game));
    }

    [Fact,Trait("Category","Unit")]
    public void ScreenReadsItsTextFromTheTable(){
        DccAssetBridge.SaveLocalizationAsset(this.Game,DccLocalizationEngine.FromTable("Game","""{"ja":{"start":"始める"},"en":{"start":"Start"}}"""));
        var Recipe=DccUiHudRecipe.CreatePreset(DccUiPreset.TitleScreen);
        Recipe.TextTable="Assets/Text/Game.json";
        Recipe.Elements[1].TextKey="start";
        var Files=new DccUiHudFiles(this.Game,DccUiHudTests.Engine);
        Assert.Contains(DccUiHudEngine.View(Recipe,Files,IsPortrait:false,"en").Draws,static Draw=>Draw.Text=="Start");
        Assert.Contains(DccUiHudEngine.View(Recipe,Files,IsPortrait:false,"ja").Draws,static Draw=>Draw.Text=="始める");
        Recipe.TextTable="";
        Assert.NotEmpty(DccUiHudEngine.View(Recipe,Files,IsPortrait:false).Issues);
    }

    [Fact,Trait("Category","Unit")]
    public void LanguageIsPlacedOnlyOnce(){
        var Scene=new Document("Scenes/Lvl_Trial.json","""{"schemaVersion":3,"root":{"id":"11111111-1111-1111-1111-111111111111","name":"Level","components":[],"children":[]}}""","1");
        var First=DccLocalizationEngine.PlaceLanguage(Scene,"ja");
        Assert.Contains("TextLanguage",First.Text);
        Assert.Equal(First.Text,DccLocalizationEngine.PlaceLanguage(Scene with{Text=First.Text},"en").Text);
    }
}
