using System.Text.Json;
using Target=AIGameEngine.Authoring.GameDevelopment;

namespace AIGameEngine.Authoring.Tests;

public sealed class GameDevelopment{
    private const string Game="灯台";
    private const string Plan="企画/物語/長老.md";

    private static void WithGame(Action<Authoring.GameWorkspace,string> Test){
        var Games=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"aige-planning-"+Guid.NewGuid().ToString("N"))).FullName;
        try{
            var Root=Directory.CreateDirectory(Path.Combine(Games,Game)).FullName;
            Put(Root,"game.json","""{"template":"Own"}""");
            Put(Root,"Logic.cs","// 規則");
            Test(new(ComponentForms.RepositoryRoot(),Games,null),Root);
        }finally{Directory.Delete(Games,true);}
    }
    private static void Put(string Root,string Relative,string Text){
        var PathName=Path.Combine(Root,Relative);
        Directory.CreateDirectory(Path.GetDirectoryName(PathName)!);
        File.WriteAllText(PathName,Text);
    }
    private static string[] Files(Authoring.GameWorkspace Workspace)=>
        [..JsonSerializer.SerializeToElement(Target.Inspect(Workspace,Game)).GetProperty("Files").EnumerateArray().Select(File=>File.GetProperty("Path").GetString()!)];
    private static JsonElement Change(Authoring.GameWorkspace Workspace,bool Apply,params object[] Changes)=>
        JsonSerializer.SerializeToElement(Target.Edit(Workspace,Game,JsonSerializer.SerializeToElement(new{game=Game,changes=Changes}),Apply));

    [Fact,Trait("Category","Unit")]public void Inspect(){
        WithGame((Workspace,Root)=>{
            {
                //企画フォルダーがないゲームは、今までどおり
                Assert.Equal(["Logic.cs"],Files(Workspace));
            }
            Put(Root,"企画/概要.md","# 概要");
            Put(Root,Plan,"# 長老");
            Put(Root,"README.md","# 遊び方");
            Put(Root,"企画.md","# 外");
            Put(Root,"遊び/企画/メモ.md","# 外");
            Put(Root,"企画/絵.png","");
            Put(Root,"企画/表.json","{}");
            Put(Root,"企画/.下書き/案.md","# 隠し");
            {
                //企画の下の Markdown だけを、下の階層まで出す
                Assert.Equal(new[]{"Logic.cs","企画/概要.md",Plan}.Order(),Files(Workspace).Order());
            }
            {
                //版は読み取りの版と同じで、シーンとしては扱わない
                var Entry=JsonSerializer.SerializeToElement(Target.Inspect(Workspace,Game)).GetProperty("Files").EnumerateArray().Single(File=>File.GetProperty("Path").GetString()==Plan);
                Assert.Equal(Workspace.Read(Game,Plan).Revision,Entry.GetProperty("Revision").GetString());
                Assert.Equal(JsonValueKind.Null,Entry.GetProperty("Entities").ValueKind);
            }
        });
    }

    [Fact,Trait("Category","Unit")]public void Edit(){
        WithGame((Workspace,Root)=>{
            var PathName=Path.Combine(Root,Plan);
            const string First="# 長老\n\n仕事を辞めたい。\n";
            {
                //確認だけでは作らず、反映で企画フォルダーごと作る
                var Proposal=new{path=Plan,revision="new",text=First};
                var Review=Change(Workspace,false,Proposal);
                Assert.False(Review.GetProperty("Applied").GetBoolean());
                Assert.Contains("+ 仕事を辞めたい。",Review.GetProperty("Changes")[0].GetProperty("Diff").GetString());
                Assert.False(Directory.Exists(Path.Combine(Root,"企画")));
                Assert.True(Change(Workspace,true,Proposal).GetProperty("Applied").GetBoolean());
                Assert.Equal(First,File.ReadAllText(PathName));
            }
            var Old=Workspace.Read(Game,Plan).Revision;
            {
                //作者が先に直していたら、一緒に出した C# も含めて何も変えない
                File.WriteAllText(PathName,First+"作者の追記\n");
                Assert.Throws<IOException>(()=>Change(Workspace,true,new{path="Logic.cs",revision=Workspace.Read(Game,"Logic.cs").Revision,text="// AI"},new{path=Plan,revision=Old,text="# AI"}));
                Assert.Throws<IOException>(()=>Workspace.Save(Game,Plan,"# AI",Old));
                Assert.Equal(First+"作者の追記\n",File.ReadAllText(PathName));
                Assert.Equal("// 規則",File.ReadAllText(Path.Combine(Root,"Logic.cs")));
            }
            {
                //今の版なら、C# と一緒に変えられる
                Change(Workspace,true,new{path="Logic.cs",revision=Workspace.Read(Game,"Logic.cs").Revision,text="// AI"},new{path=Plan,revision=Workspace.Read(Game,Plan).Revision,text="# 直した"});
                Assert.Equal("# 直した",File.ReadAllText(PathName));
                Assert.Equal("// AI",File.ReadAllText(Path.Combine(Root,"Logic.cs")));
            }
            {
                //企画の外の Markdown と、企画の中の Markdown 以外は書かない
                foreach(var Outside in new[]{"README.md","AGENTS.md","企画.md","遊び/企画/メモ.md","企画/../README.md","../企画/外.md","企画/.下書き.md","企画/表.json","企画/絵.png"}){
                    Assert.Throws<ArgumentException>(()=>Change(Workspace,true,new{path=Outside,revision="new",text="{}"}));
                    Assert.Throws<ArgumentException>(()=>Workspace.Save(Game,Outside,"{}","new"));
                }
                Assert.False(File.Exists(Path.Combine(Root,"README.md")));
            }
        });
    }

    [Fact,Trait("Category","Unit")]public void Play(){
        WithGame((Workspace,Root)=>{
            Put(Root,Plan,"# 長老");
            var Before=試遊.版一覧(Workspace,Game);
            {
                //試遊の間に企画書を直しても、ゲームは変わっていない
                Put(Root,Plan,"# 直した");
                Put(Root,"企画/追加.md","# 追加");
                Assert.Equal(Before,試遊.版一覧(Workspace,Game));
            }
            {
                //C# の変更は、企画フォルダーの中でもゲームの変更として見つける
                Put(Root,"企画/計算.cs","// ゲームに入る");
                Assert.NotEqual(Before,試遊.版一覧(Workspace,Game));
            }
        });
    }
}
