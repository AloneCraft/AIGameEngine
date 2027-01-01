using System.Text;
using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;
using AIGameEngine.Ui;
using AIGameEngine.Ui.Cli;
using Xunit;

namespace AIGameEngine.AuthoringTests;

/// <summary>画面の道具が書き出した物を、ゲームのビルドと同じ検査と、ゲームと同じ並べ方で確かめる。</summary>
public sealed class DccUiHudTests:IDisposable{
    private const string SceneText="""{"schemaVersion":3,"namespace":"Trial.Scenes","className":"Lvl_Trial","root":{"id":"11111111-1111-1111-1111-111111111111","name":"Level","components":[],"children":[]}}""";
    private readonly string Game=Path.Combine(Path.GetTempPath(),"aige_dcc_hud_"+Guid.NewGuid().ToString("N"));
    internal static readonly string Engine=FindEngine();
    public DccUiHudTests()=>Directory.CreateDirectory(this.Game);
    public void Dispose()=>Directory.Delete(this.Game,recursive:true);
    private static string FindEngine(){
        var Found=new DirectoryInfo(AppContext.BaseDirectory);
        while(Found!=null&&!File.Exists(Path.Combine(Found.FullName,"AIGameEngine.slnx"))){Found=Found.Parent;}
        return Found!.FullName;
    }

    private DccSavedAssetResult Save(DccUiHudRecipe Recipe)=>DccAssetBridge.SaveUiHudAsset(this.Game,Recipe,DccUiHudEngine.SynthesizeUiSounds(Recipe),Engine);
    /// <summary>ゲームのビルドの途中で流れる検査。誤りと警告の行を返す。</summary>
    private string BuildCheck(){
        var Lines=Directory.EnumerateFiles(this.Game,"*",SearchOption.AllDirectories).Select(Full=>Path.GetRelativePath(this.Game,Full).Replace('\\','/')+"|"+Full);
        var List=Path.Combine(this.Game,"list.txt");
        File.WriteAllLines(List,[..Lines]);
        using var Output=new StringWriter();
        UiBuildCheck.Run(List,Path.Combine(this.Game,"stamp.txt"),Output);
        return Output.ToString();
    }
    private UiScreenDocument ReadScreen(string Relative){
        var Problems=new UiProblems();
        var Read=UiScreenDocument.Read(File.ReadAllBytes(Path.Combine(this.Game,Relative)),Relative,Problems);
        Assert.Empty(Problems.Items);
        return Read!;
    }

    [Theory,Trait("Category","Unit")]
    [InlineData(DccUiPreset.TitleScreen)]
    [InlineData(DccUiPreset.ActionHud)]
    [InlineData(DccUiPreset.DialogueWindow)]
    [InlineData(DccUiPreset.InventoryMenu)]
    public void PresetPassesTheGameBuildCheckOnceItIsPlaced(DccUiPreset Preset){
        var Recipe=DccUiHudRecipe.CreatePreset(Preset);
        var Saved=this.Save(Recipe);
        var (Scene,_)=DccUiHudScene.Place(new Document("Scenes/Lvl_Trial.json",SceneText,"1"),this.Game,Recipe,Saved.RelativePath);
        Directory.CreateDirectory(Path.Combine(this.Game,"Scenes"));
        File.WriteAllText(Path.Combine(this.Game,"Scenes","Lvl_Trial.json"),Scene);
        Assert.Equal("",this.BuildCheck());
        Assert.DoesNotContain(DccAccessibilityAuditor.Audit(this.Game,Engine).Findings,static Finding=>Finding.State==DccAccessibilityState.Failed);
        foreach(var IsPortrait in new[]{false,true}){
            var View=DccUiHudEngine.View(Recipe,new(this.Game,Engine),IsPortrait);
            Assert.Empty(View.Issues);
            Assert.Equal(Recipe.Elements.Count,View.Boxes.Count);
        }
    }

    [Fact,Trait("Category","Unit")]
    public void EventsThatDifferOnlyInCaseAreRefused(){
        var Recipe=DccUiHudRecipe.CreatePreset(DccUiPreset.InventoryMenu,"inventory");
        Recipe.CancelCloses=true;
        DccAssetBridge.SaveUiHudAsset(this.Game,Recipe,DccUiHudEngine.SynthesizeUiSounds(Recipe),Engine);
        foreach(var Event in DccUiHudSource.Events(Recipe)){
            Assert.Contains("struct "+Event,File.ReadAllText(Path.Combine(this.Game,DccUiHudSource.EventPath(Event))),StringComparison.Ordinal);
        }
        var Other=DccUiHudRecipe.CreatePreset(DccUiPreset.TitleScreen,"Other");
        Other.Elements.First(static Element=>Element.Kind==DccUiElementDef.Item).ActionEvent=DccUiHudSource.Events(Recipe)[0].ToUpperInvariant();
        Assert.Throws<InvalidOperationException>(()=>DccAssetBridge.SaveUiHudAsset(this.Game,Other,DccUiHudEngine.SynthesizeUiSounds(Other),Engine));
        Assert.False(File.Exists(Path.Combine(this.Game,"Assets/Ui/Other.cgeui")));
    }

    [Fact,Trait("Category","Unit")]
    public void EditedPartsReachTheGameFilesAndReopenTheSame(){
        var Recipe=DccUiHudRecipe.CreatePreset(DccUiPreset.InventoryMenu,"もちもの画面");
        Recipe.Elements.RemoveAt(1);
        Recipe.Elements.Insert(0,new(){Name="地図",Text="地図を見る",Place="top-right",X=-90,Y=100,Width=300,Height=90,FillHex="#123456",ActionEvent="地図を開く"});
        Recipe.Elements[1].Text="かばん";
        var Saved=this.Save(Recipe);

        {
            //部品の並び、文字、合図が、ゲームの画面ファイルに入る。
            var Screen=this.ReadScreen(Saved.RelativePath);
            Assert.Equal(["地図","ItemSword","CloseMenu"],Screen.Parts.Where(static Part=>Part.Kind==UiKind.Item).Select(static Part=>Part.Name));
            Assert.Equal("かばん",Screen.Find("Header")!.Values["text"].Text);
            Assert.Equal("地図を開く",Screen.Find("地図")!.Values["action"].Text);
        }
        {
            //場所、大きさ、色が、ゲームと同じ並べ方の結果に出る。
            var View=DccUiHudEngine.View(Recipe,new(this.Game,Engine),IsPortrait:false);
            var (Place,Size)=View.Boxes["地図"];
            Assert.Equal(new(1920f-90f-300f,100f),Place);
            Assert.Equal(new(300f,90f),Size);
            Assert.Contains(View.Draws,Draw=>Draw.Kind==UiDrawKind.Fill&&Draw.Place==Place&&MathF.Abs(Draw.Color.X-0x12/255f)<0.01f);
        }
        {
            //編集データを開き直すと、同じ物に戻る。
            var File_=Assert.Single(DccRecipeFiles.List(this.Game,DccUiHudRecipe.Folder,DccUiHudRecipe.Suffix));
            Assert.Equal("もちもの画面",File_.Name);
            Assert.Equal(Recipe.ToJson(),DccUiHudRecipe.ReadJson(File.ReadAllText(File_.FullPath)).ToJson());
        }
    }

    [Fact,Trait("Category","Unit")]
    public void CenteredTextStaysInTheMiddleForAnyLength(){
        foreach(var Text in new[]{"い","はじめから遊ぶ"}){
            var Recipe=DccUiHudRecipe.CreatePreset(DccUiPreset.TitleScreen);
            Recipe.Elements[1].Text=Recipe.Elements[0].Text=Text;
            var View=DccUiHudEngine.View(Recipe,new(this.Game,Engine),IsPortrait:false);
            Assert.Empty(View.Issues);
            var Words=View.Draws.Where(Draw=>Draw.Kind==UiDrawKind.Text&&Draw.Text==Text).ToArray();
            Assert.Equal(2,Words.Length);
            Assert.All(Words,static Draw=>Assert.InRange(Draw.Place.X+Draw.Size.X/2f,958f,962f));
        }
    }

    [Fact,Trait("Category","Unit")]
    public void BrokenScreenIsRefusedWithoutWritingAnything(){
        var Recipe=DccUiHudRecipe.CreatePreset(DccUiPreset.TitleScreen);
        Recipe.Elements[1].ActionEvent="";
        Recipe.Elements[2].Name=Recipe.Elements[3].Name;
        var Error=Assert.Throws<InvalidOperationException>(()=>this.Save(Recipe));
        Assert.Contains("StartGame",Error.Message);
        Assert.Contains("Settings",Error.Message);
        Assert.Empty(Directory.EnumerateFileSystemEntries(this.Game));
    }

    [Fact,Trait("Category","Unit")]
    public void HandEditedActionsAreKept(){
        var Recipe=DccUiHudRecipe.CreatePreset(DccUiPreset.TitleScreen);
        this.Save(Recipe);
        var Actions=Path.Combine(this.Game,"Source","Dcc","TitleScreenUiActions.cs");
        File.AppendAllText(Actions,"// 人が書いた処理\n");
        Recipe.Elements[1].Text="始める";
        this.Save(Recipe);
        Assert.EndsWith("// 人が書いた処理\n",File.ReadAllText(Actions),StringComparison.Ordinal);
        Assert.Contains("始める",File.ReadAllText(Path.Combine(this.Game,"Assets","Ui","TitleScreen.cgeui")));
    }

    [Fact,Trait("Category","Unit")]
    public void LookEditedOutsideIsNotOverwrittenSilently(){
        var Recipe=DccUiHudRecipe.CreatePreset(DccUiPreset.TitleScreen);
        this.Save(Recipe);
        var Look=Path.Combine(this.Game,"Assets","Ui","TitleScreen.cgeuitheme");
        var Edited=File.ReadAllText(Look).Replace("#F5F4FC","#FF0000",StringComparison.Ordinal);
        File.WriteAllText(Look,Edited);
        Assert.Throws<DccOutsideEditException>(()=>this.Save(Recipe));
        Assert.Equal(Edited,File.ReadAllText(Look));
        DccAssetBridge.SaveUiHudAsset(this.Game,Recipe,DccUiHudEngine.SynthesizeUiSounds(Recipe),Engine,DiscardOutsideEdits:true);
        Assert.DoesNotContain("#FF0000",File.ReadAllText(Look));
        //改行の形が変わっただけなら、直したとはみなさない。
        File.WriteAllText(Look,File.ReadAllText(Look).ReplaceLineEndings("\r\n"));
        this.Save(Recipe);
    }

    [Fact,Trait("Category","Unit")]
    public void PlacingTwiceUpdatesTheSameNode(){
        var Recipe=DccUiHudRecipe.CreatePreset(DccUiPreset.ActionHud);
        var First=DccUiHudScene.Place(new Document("Scenes/Lvl_Trial.json",SceneText,"1"),this.Game,Recipe,"Assets/Ui/ActionHud.cgeui");
        Recipe.Layer=7;
        var Second=DccUiHudScene.Place(new Document("Scenes/Lvl_Trial.json",First.Text,"2"),this.Game,Recipe,"Assets/Ui/ActionHud.cgeui");
        Assert.Equal(First.Id,Second.Id);
        Assert.Equal(2,SceneEditing.Outline(new Document("Scenes/Lvl_Trial.json",Second.Text,"3")).Count());
        Assert.Contains("\"Layer\": 7",Second.Text);
        Assert.Contains(DccUiHudSource.InputType,Second.Text);

        //ゲームが自分で入力を渡していれば、二重に書かない。
        File.WriteAllText(Path.Combine(this.Game,"Own.cs"),"struct Own{void Update(ref UiInput Input){}}");
        Assert.DoesNotContain(DccUiHudSource.InputType,DccUiHudScene.Place(new Document("Scenes/Lvl_Trial.json",SceneText,"1"),this.Game,Recipe,"Assets/Ui/ActionHud.cgeui").Text);
        this.Save(Recipe);
        Assert.False(File.Exists(Path.Combine(this.Game,"Source","Dcc","UiScreenInput.cs")));
    }

    [Fact,Trait("Category","Unit")]
    public void ViewReportsPartsThatDoNotFit(){
        var Recipe=DccUiHudRecipe.CreatePreset(DccUiPreset.TitleScreen);
        Recipe.Elements[1].X=900;
        Recipe.Elements[2].Height=20;
        Recipe.Elements[3].Text="とても長くて枠に入りきらない押す部品の文字です";
        var Issues=string.Join("\n",DccUiHudEngine.View(Recipe,new(this.Game,Engine),IsPortrait:false).Issues);
        Assert.Contains("「StartGame」が画面の端",Issues);
        Assert.Contains("「ContinueGame」は小さくて",Issues);
        Assert.Contains("「Settings」の字が枠から",Issues);
    }

    [Fact,Trait("Category","Unit")]
    public void UnknownPresetNameIsRefused(){
        Assert.Equal(DccUiPreset.ActionHud,DccUiHudRecipe.ParsePreset("hud"));
        Assert.Throws<InvalidOperationException>(()=>DccUiHudRecipe.ParsePreset("menu9"));
    }
}
