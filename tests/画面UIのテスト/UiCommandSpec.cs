using System.Text.Json;
using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Ui.Cli;
namespace CSharpGameEngine.Tests;
/// <summary><c>Cge ui check</c>。見本のファイルを、利用者と同じ入口から調べる。</summary>
public partial class UiCommandSpec{
    private sealed record Found(string File,int Line,string Kind,string Severity,string Message,string Fix);
    private static (int Exit,JsonNode Json,Found[]Problems)Check(params string[]Arguments){
        var Output=new StringWriter();
        var Exit=UiCommand.Run(["check",.. Arguments],Output,TextWriter.Null);
        var Json=JsonNode.Parse(Output.ToString())!;
        return (Exit,Json,[.. Json["problems"]!.AsArray().Select(Item=>new Found(Path.GetFileName((string)Item!["file"]!),(int)Item["line"]!,(string)Item["kind"]!,(string)Item["severity"]!,(string)Item["message"]!,(string)Item["fix"]!))]);
    }

    [Theory,Trait("Category","Unit")]
    [InlineData("標準.cgeuitheme")]
    [InlineData("切り抜き.cgeuitheme")]
    public void 設計書の見本は通る(string Look){
        var(Exit,Json,Problems)=Check(Samples.PathOf("メニュー.cgeui"),Samples.PathOf(Look));
        Assert.Empty(Problems);
        Assert.Equal((0,true,1),(Exit,(bool)Json["ok"]!,(int)Json["pairs"]!));
        //調べていない物を、通ったことにしない
        Assert.NotEmpty(Json["notChecked"]!.AsArray());
    }

    [GeneratedRegex("```json\n(.*?)```",RegexOptions.Singleline)]
    private static partial Regex JsonBlock();

    [Fact,Trait("Category","Unit")]
    public void 設計書のJSONは見本と同じで全部通る(){
        var Documents=Path.Combine(Samples.Repository,"Document","ゲーム画面のUI");
        var Blocks=Directory.GetFiles(Documents,"*.md",SearchOption.AllDirectories).SelectMany(File=>JsonBlock().Matches(System.IO.File.ReadAllText(File).ReplaceLineEndings("\n")).Select(Match=>Match.Groups[1].Value)).ToArray();
        foreach(var Name in (string[])["メニュー.cgeui","戦いの表示.cgeui","会話画面.cgeui","標準.cgeuitheme","切り抜き.cgeuitheme"]){
            Assert.Contains(Samples.Text(Name).ReplaceLineEndings("\n"),Blocks);
        }
        var Folder=Directory.CreateTempSubdirectory("cge-ui-");
        try{
            Assert.True(Blocks.Length>=9);
            foreach(var(Block,Index)in Blocks.Select((Block,Index)=>(Block,Index))){
                var Extension=".cgeuitheme";
                if(Block.Contains("\"cge-ui/1\"")){ Extension=".cgeui"; }
                var File=Path.Combine(Folder.FullName,Index+Extension);
                System.IO.File.WriteAllText(File,Block);
                Assert.Empty(Check(File).Problems);
            }
        }finally{
            Folder.Delete(true);
        }
    }

    public static TheoryData<string>Mistakes(){
        var Result=new TheoryData<string>();
        foreach(var Case in Answers()){ Result.Add((string)Case!["files"]![0]!); }
        return Result;
    }
    private static JsonArray Answers()=>JsonNode.Parse(Samples.Text(Path.Combine("間違い","答え.json")))!.AsArray();

    /// <summary>見つけた数、ファイル、行、種類が、答えとちょうど同じで、直し方に答えの言葉が入っている。</summary>
    [Theory,Trait("Category","Unit")]
    [MemberData(nameof(Mistakes))]
    public void 間違いの見本は全部正しい行で見つかる(string First){
        var Case=Answers().Single(Item=>First==(string)Item!["files"]![0]!)!;
        var(Exit,_,Problems)=Check([.. Case["files"]!.AsArray().Select(File=>Samples.PathOf(Path.Combine("間違い",(string)File!)))]);
        var Expected=Case["problems"]!.AsArray().Select(Item=>(File:(string)Item!["file"]!,Line:(int)Item["line"]!,Kind:(string)Item["kind"]!,Fix:(string)Item["fix"]!)).ToArray();
        Assert.Equal(
            Expected.Select(Item=>$"{Item.File}:{Item.Line} {Item.Kind}").Order(StringComparer.Ordinal),
            Problems.Select(Item=>$"{Item.File}:{Item.Line} {Item.Kind}").Order(StringComparer.Ordinal));
        foreach(var Item in Expected){
            Assert.Contains(Problems,Problem=>(Problem.File,Problem.Line,Problem.Kind)==(Item.File,Item.Line,Item.Kind)&&(Problem.Fix.Contains(Item.Fix)||Problem.Message.Contains(Item.Fix)));
        }
        Assert.All(Problems,Problem=>Assert.NotEqual("",Problem.Fix));
        var ExpectedExit=0;
        if(Problems.Any(Problem=>Problem.Severity=="Error")){ ExpectedExit=1; }
        Assert.Equal(ExpectedExit,Exit);
    }

    [Fact,Trait("Category","Unit")]
    public void 間違いの見本は全部の種類を持つ(){
        var Covered=Answers().SelectMany(Case=>Case!["problems"]!.AsArray()).Select(Item=>(string)Item!["kind"]!).ToHashSet();
        Assert.Empty(Enum.GetNames<CSharpGameEngine.Ui.UiProblemKind>().Except(Covered));
        var Listed=Answers().SelectMany(Case=>Case!["files"]!.AsArray()).Select(File=>(string)File!).ToHashSet();
        Assert.Empty(Directory.GetFiles(Samples.PathOf("間違い"),"*.cgeui*").Select(File=>Path.GetFileName(File)!).Except(Listed));
    }

    [Fact,Trait("Category","Unit")]
    public void どれかの画面にある名前は誤りにしない(){
        var Folder=Directory.CreateTempSubdirectory("cge-ui-");
        try{
            var Look=Path.Combine(Folder.FullName,"見た目.cgeuitheme");
            File.WriteAllText(Look,"""{"schema":"cge-ui-theme/2","rules":{"item":{"font":"Assets/a.cgefont"},"menu":{},"group":{},"value":{"font":"Assets/a.cgefont"},"text":{"font":"Assets/a.cgefont"},"image":{},"gauge":{},"text#会話":{"size":20},"gauge#体力":{"low":0.2}},"units":{"money":"{0}"}}""");
            Assert.Empty(Check(Look,Samples.PathOf("メニュー.cgeui"),Samples.PathOf("会話画面.cgeui"),Samples.PathOf("戦いの表示.cgeui")).Problems);
            Assert.Equal("UnknownName",Assert.Single(Check(Look,Samples.PathOf("メニュー.cgeui"),Samples.PathOf("会話画面.cgeui")).Problems).Kind);
        }finally{
            Folder.Delete(true);
        }
    }

    [Fact,Trait("Category","Unit")]
    public void 前の形式は画面と組にしてもしなくても止まる(){
        var Old=Samples.PathOf(Path.Combine("間違い","古い形式.cgeuitheme"));
        foreach(var Files in (string[][])[[Old],[Old,Samples.PathOf("会話画面.cgeui")]]){
            var(Exit,_,Problems)=Check(Files);
            Assert.Equal((1,"WrongSchema",2),(Exit,Assert.Single(Problems).Kind,Problems[0].Line));
            Assert.Contains("前の部品から移す",Problems[0].Fix);
        }
    }

    [Fact,Trait("Category","Unit")]
    public void 値の出どころはファイルと行と勝ち負けを返す(){
        var Folder=Directory.CreateTempSubdirectory().FullName;
        try{
            File.WriteAllText(Path.Combine(Folder,"画面.cgeui"),"""{"schema":"cge-ui/1","kind":"screen","name":"画面","children":[{"kind":"menu","name":"一覧","children":[{"kind":"item","name":"項目","text":"あ","action":"決める"}]}]}""");
            File.WriteAllText(Path.Combine(Folder,"見た目.cgeuitheme"),"{\"schema\":\"cge-ui-theme/2\",\"rules\":{\"item\":{\"size\":10},\n\"item:selected\":{\"size\":12}}}");
            var Output=new StringWriter();
            Assert.Equal(0,UiCommand.Run(["explain",Path.Combine(Folder,"画面.cgeui"),Path.Combine(Folder,"見た目.cgeuitheme"),"項目","size","--state","selected"],Output,TextWriter.Null));
            var Values=JsonDocument.Parse(Output.ToString()).RootElement.GetProperty("values").EnumerateArray().Select(static Item=>(Item.GetProperty("value").GetString(),Item.GetProperty("line").GetInt32(),Item.GetProperty("wins").GetBoolean())).ToArray();
            Assert.Equal([("10",1,false),("12",2,true)],Values);
            Assert.Equal(2,UiCommand.Run(["explain",Path.Combine(Folder,"画面.cgeui"),Path.Combine(Folder,"見た目.cgeuitheme"),"無い部品","size"],new StringWriter(),TextWriter.Null));
        }finally{
            Directory.Delete(Folder,true);
        }
    }

    [Fact,Trait("Category","Unit")]
    public void 引数の誤りは2を返す(){
        foreach(var Arguments in (string[][])[[],["check"],["shot"],["check","--project"],["check","a.txt"],["check",Samples.PathOf("メニュー.cgeui"),"--what"]]){
            var Error=new StringWriter();
            Assert.Equal(2,UiCommand.Run(Arguments,TextWriter.Null,Error));
            Assert.Contains("ui check",Error.ToString());
        }
        //無いファイルは、ほかのファイルの結果と一緒に JSON で返す
        var(Exit,_,Problems)=Check(Samples.PathOf("メニュー.cgeui"),Samples.PathOf("無い.cgeuitheme"));
        Assert.Equal((1,"MissingFile"),(Exit,Assert.Single(Problems).Kind));
    }

    [Fact,Trait("Category","Unit")]
    public void 素材を指定すると絵と字体の中身も調べる(){
        var Folder=Directory.CreateTempSubdirectory("cge-ui-");
        try{
            Directory.CreateDirectory(Path.Combine(Folder.FullName,"Assets"));
            string At(string Name)=>Path.Combine(Folder.FullName,"Assets",Name);
            //「保」だけを持ち、輪郭の外側に字の大きさの 25 % まで持つ字体
            File.WriteAllBytes(At("字.cgefont"),new FontAtlas(1,1,1f,0f,0f,0.25f,[new('保',1f,0f,0f,1f,1f,0f,0f,1f,1f)],[128]).ToBytes());
            File.WriteAllBytes(At("ある.png"),[1]);
            File.WriteAllText(At("画面.cgeui"),"""{"schema":"cge-ui/1","kind":"screen","name":"画面","children":[{"kind":"text","name":"文","text":"保存"}]}""");
            File.WriteAllText(At("見た目.cgeuitheme"),"""
                {"schema":"cge-ui-theme/2","rules":{"text":{
                "font":"Assets/字.cgefont","size":20,"outline":{"width":5},
                "face":{"source":"Assets/ある.png"},
                "decor":{"板":{
                "source":"Assets/無い.png"}}}}}
                """);
            Assert.Equal(["ThickOutline"],Check(At("画面.cgeui"),At("見た目.cgeuitheme")).Problems.Select(Item=>Item.Kind));
            var(_,_,Problems)=Check(At("画面.cgeui"),At("見た目.cgeuitheme"),"--project",Folder.FullName);
            Assert.Equal([(2,"MissingGlyph"),(5,"MissingFile")],Problems.Select(Item=>(Item.Line,Item.Kind)));
            Assert.Contains("存",Problems[0].Message);
            Assert.DoesNotContain("保",Problems[0].Message);
            //手で決めた字があれば、画面に出るその字を調べる。元の字は出ないので調べない
            string Words(string For,string Shown)=>$$$$"""{"schema":"cge-ui-theme/2","rules":{"text":{"font":"Assets/字.cgefont"}},"words":{"文":{"for":"{{{{For}}}}","text":"{{{{Shown}}}}"}}}""";
            File.WriteAllText(At("見た目.cgeuitheme"),Words("保存","保"));
            Assert.Empty(Check(At("画面.cgeui"),At("見た目.cgeuitheme"),"--project",Folder.FullName).Problems);
            File.WriteAllText(At("見た目.cgeuitheme"),Words("保存","保管"));
            var Replaced=Assert.Single(Check(At("画面.cgeui"),At("見た目.cgeuitheme"),"--project",Folder.FullName).Problems);
            Assert.Equal((true,false),(Replaced.Message.Contains('管'),Replaced.Message.Contains('存')));
        }finally{
            Folder.Delete(true);
        }
    }

    [Fact,Trait("Category","Integration")]
    public void 出来上がったコマンドから同じ結果が返る(){
        var Start=new ProcessStartInfo("dotnet",[Path.Combine(AppContext.BaseDirectory,"Cge.dll"),"ui","check",Samples.PathOf(Path.Combine("間違い","形式の名前.cgeui"))]){RedirectStandardOutput=true,StandardOutputEncoding=Encoding.UTF8};
        using var Command=Process.Start(Start)!;
        var Output=Command.StandardOutput.ReadToEnd();
        Assert.True(Command.WaitForExit(60_000));
        Assert.Equal(1,Command.ExitCode);
        Assert.Equal("形式の名前.cgeui",Path.GetFileName((string)JsonNode.Parse(Output)!["problems"]![0]!["file"]!));
    }
}
