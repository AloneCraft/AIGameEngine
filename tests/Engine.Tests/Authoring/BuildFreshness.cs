using Target=AIGameEngine.Authoring.BuildFreshness;

namespace AIGameEngine.Authoring.Tests;

public sealed class BuildFreshness{
    private const string Game="Sample";

    [Fact,Trait("Category","Unit")]public void Check(){
        var Root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"aige-fresh-"+Guid.NewGuid().ToString("N"))).FullName;
        try{
            string Put(string Name,string Text){
                var PathName=Path.Combine(Root,Name);
                Directory.CreateDirectory(Path.GetDirectoryName(PathName)!);
                File.WriteAllText(PathName,Text);
                return PathName;
            }
            Put("AIGameEngine.slnx","");
            Put("src/Engine/Runtime.Core/World.cs","class World{}");
            Put("src/Engine/Engine.cs","class Engine{}");
            Put("Games/Sample/game.json","""{"template":"Own"}""");
            Put("Games/Sample/Sample.csproj","""<Project><Import Project="..\..\build\AIGameEngine.Game.props" /></Project>""");
            var Code=Put("Games/Sample/遊び/操作.cs","class A{}");
            var Scene=Put("Games/Sample/Scenes/Main.json","{}");
            var Dll=Path.Combine(Root,"Games","Sample","bin","Sample.dll");
            var Workspace=new global::AIGameEngine.Authoring.GameWorkspace(Root,Path.Combine(Root,"Games"),null);
            BuildNeed Now()=>new Target(Workspace,Game).Check(Dll);
            {
                //まだビルドしていない
                Assert.Equal(BuildNeed.Full,Now());
                Assert.Equal(BuildNeed.Full,new Target(Workspace,Game).Check(null));
            }
            Put("Games/Sample/bin/Sample.dll","built");
            {
                //ほかの道具で作ったビルドは、消したファイルや古い時刻のファイルに気づけないので、一度は普通のビルドをする
                Assert.Equal(BuildNeed.Full,Now());
                new Target(Workspace,Game).Finish(new Target(Workspace,Game).Begin(Dll),Dll);
                Assert.Equal(BuildNeed.None,Now());
                Assert.Equal(BuildNeed.None,Now());
            }
            {
                //時刻だけが変わっても、中身が同じなら作り直さない
                File.SetLastWriteTimeUtc(Code,DateTime.UtcNow.AddMinutes(1));
                Assert.Equal(BuildNeed.None,Now());
            }
            {
                //中身の変化を、することの多い方で答える
                File.WriteAllText(Scene,"[]");
                File.SetLastWriteTimeUtc(Scene,DateTime.UtcNow.AddMinutes(1));
                Assert.Equal(BuildNeed.Scene,Now());
                File.WriteAllText(Code,"class B{}");
                File.SetLastWriteTimeUtc(Code,DateTime.UtcNow.AddMinutes(2));
                Assert.Equal(BuildNeed.Code,Now());
                File.WriteAllText(Code,"class A{}");
                Assert.Equal(BuildNeed.Scene,Now());
                File.WriteAllText(Scene,"{}");
                Assert.Equal(BuildNeed.None,Now());
            }
            {
                //増減したファイルも数え、ゲームに入らないファイルは数えない
                foreach(var (Name,Need) in new[]{("Games/Sample/New.cs",BuildNeed.Code),("Games/Sample/Assets/絵.png",BuildNeed.Full),("Games/Sample/画面/1.png",BuildNeed.None),("Games/Sample/.cge/x.cs",BuildNeed.None),
                    ("Games/Sample/obj/x.cs",BuildNeed.None),("src/Engine/Runtime.Core/New.cs",BuildNeed.Full),("tools/SdkTool/New.cs",BuildNeed.Full),("src/Engine/New.cs",BuildNeed.Full),("src/Engine/obj/x.cs",BuildNeed.None),("src/Engine/Runtime.Core/Portable/x.json",BuildNeed.Full)}){
                    var Added=Put(Name,"x");
                    Assert.Equal((Name,Need),(Name,Now()));
                    File.Delete(Added);
                }
                Assert.Equal(BuildNeed.None,Now());
                File.Delete(Scene);
                Assert.Equal(BuildNeed.Scene,Now());
                Put("Games/Sample/Scenes/Main.json","{}");
            }
            {
                //ビルドの途中に変わったファイルを、見落とさない
                var Before=new Target(Workspace,Game).Begin(Dll);
                File.WriteAllText(Code,"class Late{}");
                Put("Games/Sample/bin/Sample.dll","built again");
                new Target(Workspace,Game).Finish(Before,Dll);
                Assert.Equal(BuildNeed.Code,Now());
            }
            {
                //ビルドの途中に変えて元に戻したファイルは、どちらが入ったか分からないので作り直す
                File.WriteAllText(Code,"class A{}");
                var Before=new Target(Workspace,Game).Begin(Dll);
                File.WriteAllText(Code,"class Other{}");
                File.WriteAllText(Code,"class A{}");
                File.SetLastWriteTimeUtc(Code,DateTime.UtcNow.AddMinutes(4));
                new Target(Workspace,Game).Finish(Before,Dll);
                Assert.Equal(BuildNeed.Code,Now());
            }
            {
                //途中で止まったか失敗したビルドは、dll が新しくても使わない。成功したら使う
                var Before=new Target(Workspace,Game).Begin(Dll);
                Put("Games/Sample/bin/Sample.dll","half built");
                File.SetLastWriteTimeUtc(Dll,DateTime.UtcNow.AddMinutes(9));
                Assert.Equal(BuildNeed.Full,Now());
                Assert.Equal(BuildNeed.Full,Now());
                Before=new Target(Workspace,Game).Begin(Dll);
                new Target(Workspace,Game).Finish(Before,Dll);
                Assert.Equal(BuildNeed.None,Now());
            }
            {
                //シーンから作るデータがあるゲームは、動かすときに、そのデータを作り直す
                Put("Games/Sample/Scenes/別.json","{}");
                Assert.Equal((BuildNeed.Scene,0),(Now(),new Target(Workspace,Game).CheckBakes().Bakes.Length));
                Put("Games/Sample/Scenes/Main.json","""{"type":"AIGameEngine.Navigation.NavMeshBounds"}""");
                Assert.Equal(BuildNeed.Scene,Now());
                var (Bakes,Scenes)=new Target(Workspace,Game).CheckBakes();
                Assert.Equal([0],Bakes);
                //作り直した後は、もう一度シーンを変えるまで要らない。元に戻したときは、また作り直す
                new Target(Workspace,Game).SaveBaked(Scenes);
                Assert.Empty(new Target(Workspace,Game).CheckBakes().Bakes);
                Assert.Equal(BuildNeed.Scene,Now());
                Put("Games/Sample/Scenes/別.json","[1]");
                Assert.Equal([0],new Target(Workspace,Game).CheckBakes().Bakes);
                new Target(Workspace,Game).Finish(new Target(Workspace,Game).Begin(Dll),Dll);
                Assert.Empty(new Target(Workspace,Game).CheckBakes().Bakes);
                //C# の変更では要らない
                File.WriteAllText(Code,"class C{}");
                Assert.Equal((BuildNeed.Code,0),(Now(),new Target(Workspace,Game).CheckBakes().Bakes.Length));
                //字下げを変えただけなら、同じシーンとして扱う
                new Target(Workspace,Game).Finish(new Target(Workspace,Game).Begin(Dll),Dll);
                Put("Games/Sample/Scenes/別.json","[\n    1\n]\n");
                Assert.Equal((BuildNeed.None,0),(Now(),new Target(Workspace,Game).CheckBakes().Bakes.Length));
            }
            {
                //部品の名前がプラグインの場面にだけあるときも、それを置く場面を変えたら作り直す
                Put("Games/Sample/Scenes/Main.json","""{"scene":"門"}""");
                Put("Games/Sample/Plugins/町/Scenes/門.json","""{"type":"AIGameEngine.Destruction.Destructible"}""");
                Assert.Equal(BuildNeed.Full,Now());
                new Target(Workspace,Game).Finish(new Target(Workspace,Game).Begin(Dll),Dll);
                Assert.Empty(new Target(Workspace,Game).CheckBakes().Bakes);
                Put("Games/Sample/Scenes/Main.json","""{"scene":"門","x":1}""");
                Assert.Equal(BuildNeed.Scene,Now());
                Assert.Equal([1],new Target(Workspace,Game).CheckBakes().Bakes);
                Directory.Delete(Path.Combine(Root,"Games","Sample","Plugins"),true);
                new Target(Workspace,Game).Finish(new Target(Workspace,Game).Begin(Dll),Dll);
            }
            {
                //割れた形を作る道具の元になる、エンジンの物理が変わったら作り直す
                Put("Games/Sample/Scenes/Main.json","""{"type":"AIGameEngine.Destruction.Destructible"}""");
                Put("src/Engine/Physics/形.cs","class Hull{}");
                new Target(Workspace,Game).Finish(new Target(Workspace,Game).Begin(Dll),Dll);
                Assert.Empty(new Target(Workspace,Game).CheckBakes().Bakes);
                Put("src/Engine/Physics/形.cs","class Hull2{}");
                Assert.Equal((BuildNeed.Full,1),(Now(),Assert.Single(new Target(Workspace,Game).CheckBakes().Bakes)));
                //道具から作り直すのは、そのときだけ。シーンの変更では、今ある道具を使う
                Assert.False(new Target(Workspace,Game).HasBakeTools(new Target(Workspace,Game).CheckBakes().Scenes));
                new Target(Workspace,Game).SaveBaked(new Target(Workspace,Game).CheckBakes().Scenes);
                Put("Games/Sample/Scenes/Main.json","""{"type":"AIGameEngine.Destruction.Destructible","x":2}""");
                Assert.True(new Target(Workspace,Game).HasBakeTools(new Target(Workspace,Game).CheckBakes().Scenes));
                new Target(Workspace,Game).Finish(new Target(Workspace,Game).Begin(Dll),Dll);
            }
            {
                //ゲームの外にある、テンプレートの素材の変更に気づく
                Put("素材/Assets/木.glb","1");
                Put("Games/Sample/.aige.local.props",$"<Project><PropertyGroup><AigeTemplateDirectory>{Path.Combine(Root,"素材")}</AigeTemplateDirectory></PropertyGroup></Project>");
                new Target(Workspace,Game).Finish(new Target(Workspace,Game).Begin(Dll),Dll);
                Assert.Equal(BuildNeed.None,Now());
                Put("素材/Assets/木.glb","22");
                Assert.Equal(BuildNeed.Full,Now());
                Put("素材/Assets/木.glb","1");
                Put("素材/Assets/石.glb","1");
                Assert.Equal(BuildNeed.Full,Now());
                File.Delete(Path.Combine(Root,"素材","Assets","石.glb"));
                Assert.Equal(BuildNeed.None,Now());
            }
            {
                //記録が壊れていたら、普通のビルドをする
                var Record=Path.Combine(Root,"Games","Sample",".cge","build-state.json");
                var Good=File.ReadAllText(Record);
                File.WriteAllText(Record,"{");
                Assert.Equal(BuildNeed.Full,Now());
                File.WriteAllText(Record,Good);
                Assert.Equal(BuildNeed.None,Now());
                //ほかの道具が一瞬だけ開いていても、待って読む。放す側は専用のスレッドにする。
                //スレッドプールに任せると、ほかの試験で埋まっているときに、読む側があきらめるまで放せないことがある
                var Held=new FileStream(Record,FileMode.Open,FileAccess.Read,FileShare.None);
                var Releasing=new Thread(()=>{
                    Thread.Sleep(100);
                    Held.Dispose();
                });
                Releasing.Start();
                Assert.Equal(BuildNeed.None,Now());
                Releasing.Join();
            }
            {
                //自動で読み込まれる、上のフォルダーの設定と、エンジンの版を決める設定に気づく
                foreach(var Name in new[]{"Directory.Build.props","global.json","Games/Directory.Build.targets","Games/Sample/nuget.config","Games/Sample/遊び/文.resx"}){
                    var Added=Put(Name,"x");
                    Assert.Equal((Name,BuildNeed.Full),(Name,Now()));
                    File.Delete(Added);
                }
                Assert.Equal(BuildNeed.None,Now());
            }
            {
                //設定が外から取り込むファイルの変更と増減に気づく
                var Shared=Put("共有/表/値.csv","1");
                Put("共有/部品.cs","class P{}");
                Target.Source Source(string Folder,bool Deep,string Extension)=>new(Path.Combine(Root,Folder),Deep,Extension);
                Target.Source[] Found=[Source("共有",true,".csv"),Source("共有",false,".cs")];
                new Target(Workspace,Game).Finish(new Target(Workspace,Game).Begin(Dll),Dll,Found);
                Assert.Equal(BuildNeed.None,Now());
                Put("共有/表/値.csv","22");
                Assert.Equal(BuildNeed.Full,Now());
                Put("共有/表/値.csv","1");
                var More=Put("共有/表/深い/別.csv","1");
                Assert.Equal(BuildNeed.Full,Now());
                File.Delete(More);
                Put("共有/見るだけ.txt","1");
                Assert.Equal(BuildNeed.None,Now());
                File.Delete(Shared);
                Assert.Equal(BuildNeed.Full,Now());
            }
            {
                //前のビルドより古い時刻の、違う中身に替わったファイルは、時刻を今にして MSBuild に気づかせる
                void Built()=>new Target(Workspace,Game).Finish(new Target(Workspace,Game).Begin(Dll),Dll);
                void PutOld(string Name,string Text,DateTime Time)=>File.SetLastWriteTimeUtc(Put(Name,Text),Time);
                var Long=new DateTime(2020,1,1,0,0,0,DateTimeKind.Utc);
                Built();
                var Quiet=new Target(Workspace,Game).Begin(Dll);
                Assert.Equal((false,0),(Quiet.Recook,Quiet.Touched.Length));
                new Target(Workspace,Game).Finish(Quiet,Dll);
                PutOld("Games/Sample/Scenes/別.json","[9]",Long);
                var Start=DateTime.UtcNow;
                var Before=new Target(Workspace,Game).Begin(Dll);
                Assert.True(Before.Recook);
                Assert.Equal(["Scenes/別.json"],Before.Touched);
                Assert.True(File.GetLastWriteTimeUtc(Path.Combine(Root,"Games","Sample","Scenes","別.json"))>=Start.AddMilliseconds(-1));
                new Target(Workspace,Game).Finish(Before,Dll);
                Assert.Equal(BuildNeed.None,Now());
                //前のファイルより新しくても、前のビルドより古ければ気づかない
                PutOld("Games/Sample/Scenes/別.json","[10]",Long);
                Built();
                PutOld("Games/Sample/Scenes/別.json","[11]",DateTime.UtcNow.AddMinutes(-1));
                Assert.Equal(["Scenes/別.json"],new Target(Workspace,Game).Begin(Dll).Touched);
                Built();
                //足したファイルと、読み取り専用のファイル
                PutOld("Games/Sample/Assets/古い絵.png","1",Long);
                var Locked=new FileInfo(Path.Combine(Root,"Games","Sample","Assets","古い絵.png")){IsReadOnly=true};
                Assert.Equal(["Assets/古い絵.png"],new Target(Workspace,Game).Begin(Dll).Touched);
                Assert.True(Locked.IsReadOnly);
                Built();
                //消したことは、設定の時刻で気づかせる
                Locked.IsReadOnly=false;
                Locked.Delete();
                Assert.Equal(["Sample.csproj"],new Target(Workspace,Game).Begin(Dll).Touched);
                Built();
                //止まったビルドの間に変えて戻したファイル
                new Target(Workspace,Game).Begin(Dll);
                PutOld("Games/Sample/Scenes/別.json","[11]",Long);
                Assert.Equal(["Scenes/別.json"],new Target(Workspace,Game).Begin(Dll).Touched);
                Built();
                //ほかの道具が dll を作ったか、dll がなければ、出力を消して作る
                Assert.False(new Target(Workspace,Game).Begin(Dll).Unknown);
                Built();
                Assert.True(new Target(Workspace,Game).Begin(null).Unknown);
                Built();
                File.SetLastWriteTimeUtc(Dll,DateTime.UtcNow.AddMinutes(1));
                Assert.Equal((true,true),(new Target(Workspace,Game).Begin(Dll) is var Foreign&&Foreign.Unknown,Foreign.Recook));
                Built();
                //ゲームの外のファイルは、時刻を変えずに、出力を消して作る
                PutOld("共有/表/値.csv","1",Long);
                new Target(Workspace,Game).Finish(new Target(Workspace,Game).Begin(Dll),Dll,[new(Path.Combine(Root,"共有"),true,".csv")]);
                PutOld("共有/表/値.csv","22",Long);
                var Outside=new Target(Workspace,Game).Begin(Dll);
                Assert.Equal((true,0),(Outside.Unknown,Outside.Touched.Length));
                Assert.Equal(Long,File.GetLastWriteTimeUtc(Path.Combine(Root,"共有","表","値.csv")));
                Built();
                Assert.Equal(BuildNeed.None,Now());
            }
        }finally{Directory.Delete(Root,true);}
    }
}
