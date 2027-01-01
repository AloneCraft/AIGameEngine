using AIGameEngine.Authoring.Dcc;
using Xunit;

namespace AIGameEngine.AuthoringTests;

/// <summary>アクセシビリティの道具が、見本ではなくゲームのファイルを調べ、ゲームのファイルを直すことを確かめる。</summary>
public sealed class DccAccessibilityTests:IDisposable{
    private readonly string Game=Path.Combine(Path.GetTempPath(),"aige_dcc_a11y_"+Guid.NewGuid().ToString("N"));
    public DccAccessibilityTests()=>Directory.CreateDirectory(this.Game);
    public void Dispose()=>Directory.Delete(this.Game,recursive:true);
    private void Write(string Relative,string Text){
        var Full=Path.Combine(this.Game,Relative);
        Directory.CreateDirectory(Path.GetDirectoryName(Full)!);
        File.WriteAllText(Full,Text);
    }
    private DccAccessibilityReport Audit()=>DccAccessibilityAuditor.Audit(this.Game,DccUiHudTests.Engine);
    private static string[] Failed(DccAccessibilityReport Report,string Check)=>[..Report.Findings.Where(Finding=>Finding.Check==Check&&Finding.State==DccAccessibilityState.Failed).Select(static Finding=>Finding.Part)];

    private const string Screen="""{"schema":"cge-ui/1","kind":"screen","name":"Menu","children":[{"kind":"item","name":"Play","text":"PLAY","action":"Play"},{"kind":"item","name":"Quit","text":"QUIT","action":"Quit"}]}""";
    private static string Look(string Extra)=>"""{"schema":"cge-ui-theme/2","rules":{"item":{"font":"Fonts/Roboto-Regular.cgefont","fill":"#202020","color":"#FFFFFF","size":30,"padding":20,"width":400}"""+Extra+"}}";

    [Fact,Trait("Category","Unit")]
    public void EmptyGameIsNotReportedAsPassing(){
        var Report=this.Audit();
        Assert.Equal(0,Report.Count(DccAccessibilityState.Passed));
        Assert.Null(Report.LowestContrast);
        Assert.Contains(Report.Findings,static Finding=>Finding.Check=="画面"&&Finding.State==DccAccessibilityState.Unmeasured);
        Assert.Contains(Report.Findings,static Finding=>Finding.Check=="操作"&&Finding.State==DccAccessibilityState.Unmeasured);
    }

    [Fact,Trait("Category","Unit")]
    public void HandWrittenLookIsMeasuredAndFixedInPlace(){
        this.Write("Assets/UI/Menu.cgeui",Screen);
        this.Write("Assets/UI/Menu.cgeuitheme",Look(",\n  \"item#Quit\":{\"color\":\"#303030\",\"size\":10}"));
        var Before=this.Audit();
        Assert.Equal(["Quit"],Failed(Before,"字の読みやすさ"));
        Assert.Equal(["Quit"],Failed(Before,"字の大きさ"));
        Assert.InRange(Before.LowestContrast!.Value,1f,1.5f);

        var Original=File.ReadAllText(Path.Combine(this.Game,"Assets/UI/Menu.cgeuitheme"));
        var Fixes=DccAccessibilityAuditor.PlanFixes(this.Game,DccUiHudTests.Engine);
        //案を作っただけでは、ゲームのファイルは変わらない。
        Assert.Equal(Original,File.ReadAllText(Path.Combine(this.Game,"Assets/UI/Menu.cgeuitheme")));
        Assert.Equal(2,Fixes.Changes.Count);
        Assert.Equal(["Assets/UI/Menu.cgeuitheme"],Fixes.Files);
        Fixes.Apply();
        var After=this.Audit();
        Assert.Empty(Failed(After,"字の読みやすさ"));
        Assert.Empty(Failed(After,"字の大きさ"));
        Assert.True(After.LowestContrast>=4.5f);
        //関係ない所は、そのまま残る。
        Assert.StartsWith(Look("")[..^2],File.ReadAllText(Path.Combine(this.Game,"Assets/UI/Menu.cgeuitheme")),StringComparison.Ordinal);
    }

    [Fact,Trait("Category","Unit")]
    public void TextOverTheGamePictureIsUnmeasured(){
        this.Write("Assets/UI/Menu.cgeui",Screen);
        this.Write("Assets/UI/Menu.cgeuitheme",Look("").Replace("\"fill\":\"#202020\",","",StringComparison.Ordinal));
        var Report=this.Audit();
        Assert.Empty(Failed(Report,"字の読みやすさ"));
        Assert.Equal(2,Report.Findings.Count(static Finding=>Finding.Check=="字の読みやすさ"&&Finding.State==DccAccessibilityState.Unmeasured));
    }

    [Fact,Trait("Category","Unit")]
    public void ScreenMadeByTheToolStaysEditableAfterFixing(){
        var Recipe=DccUiHudRecipe.CreatePreset(DccUiPreset.TitleScreen);
        Recipe.Elements[2].TextHex=Recipe.AccentHex;
        DccAssetBridge.SaveUiHudAsset(this.Game,Recipe,DccUiHudEngine.SynthesizeUiSounds(Recipe),DccUiHudTests.Engine);
        Assert.Contains("ContinueGame",Failed(this.Audit(),"字の読みやすさ"));
        DccAccessibilityAuditor.PlanFixes(this.Game,DccUiHudTests.Engine).Apply();
        Assert.Empty(Failed(this.Audit(),"字の読みやすさ"));
        //編集データも直っていて、そのまま保存し直せる。
        var Reopened=DccUiHudRecipe.ReadJson(File.ReadAllText(Path.Combine(this.Game,"Assets/Ui/TitleScreen.ui.json")));
        Assert.NotEqual(Recipe.AccentHex,Reopened.Elements[2].TextHex);
        DccAssetBridge.SaveUiHudAsset(this.Game,Reopened,DccUiHudEngine.SynthesizeUiSounds(Reopened),DccUiHudTests.Engine);
        Assert.Empty(Failed(this.Audit(),"字の読みやすさ"));
    }

    [Fact,Trait("Category","Unit")]
    public void ControlsAreReadFromTheGameCode(){
        this.Write("Source/Keys.cs","""
            using AIGameEngine.Input;
            [InputActions]public partial struct Play{
                [Keys(Key.W,Key.S,Key.A,Key.D)][Gamepad(Pad.LeftStick)]public Stick Move;
                [Keys(Key.Space)][Gamepad(Pad.South)]public Button Jump;
                [Mouse(MouseAxis.Delta)][Gamepad(Pad.RightStick)]public Look View;
            }
            """);
        var Found=this.Audit().Findings.Where(static Finding=>Finding.Check=="操作").ToArray();
        Assert.Equal([DccAccessibilityState.Failed,DccAccessibilityState.Passed,DccAccessibilityState.Failed],Found.Select(static Finding=>Finding.State));
        Assert.Contains("Play.View",Found[0].Message);
        Assert.DoesNotContain("Play.Jump",Found[0].Message);
        Assert.Contains("左手",Found[2].Message);

        //画面の道具が書き出す操作は、片手でも遊べる。
        this.Write("Source/Keys.cs",DccUiHudSource.InputCode);
        Assert.All(this.Audit().Findings.Where(static Finding=>Finding.Check=="操作"),static Finding=>Assert.Equal(DccAccessibilityState.Passed,Finding.State));
    }

    [Fact,Trait("Category","Unit")]
    public void PixelScreenIsMeasuredAsItAppears(){
        //縦 240 点の画面では、11 点の字は、縦 1080 の画面で約 50 の大きさに出る。
        this.Write("Assets/UI/Menu.cgeui",Screen);
        this.Write("Assets/UI/Menu.cgeuitheme",Look("").Replace("\"size\":30,\"padding\":20,\"width\":400","\"size\":11,\"padding\":1,\"width\":80",StringComparison.Ordinal));
        Assert.NotEmpty(Failed(this.Audit(),"字の大きさ"));
        this.Write("Scenes/Lvl.json","""{"root":{"components":[{"type":"AIGameEngine.Runtime.Windows.PixelScreen","members":{"Height":240,"Width":256}}]}}""");
        Assert.Empty(Failed(this.Audit(),"字の大きさ"));
        Assert.Empty(Failed(this.Audit(),"押す場所の大きさ"));
        foreach(var Preset in Enum.GetValues<DccUiPreset>()){
            var Files=new DccUiHudFiles(this.Game,DccUiHudTests.Engine);
            Assert.Empty(DccUiHudEngine.View(DccUiHudRecipe.CreatePreset(Preset).FitTo(Files.Canvas),Files,IsPortrait:false).Issues);
        }
    }

    [Fact,Trait("Category","Unit")]
    public void FlashesAreCountedPerSecond(){
        static float[] Blink(int Times)=>[..Enumerable.Range(0,120).Select(Frame=>(Frame*Times*2/60)%2==0?1f:0f)];
        Assert.Equal(0,DccAccessibilityAuditor.FlashesPerSecond([..Enumerable.Repeat(1f,120)],60));
        Assert.InRange(DccAccessibilityAuditor.FlashesPerSecond(Blink(2),60),2,3);
        Assert.InRange(DccAccessibilityAuditor.FlashesPerSecond(Blink(6),60),5,7);
    }
}
