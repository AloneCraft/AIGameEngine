using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;
using Xunit;

namespace AIGameEngine.Tests.Authoring;

public sealed class DccAiRequestTests{
    [Theory,Trait("Category","Unit")]
    [InlineData("ジャンプ処理をやり直して")]
    [InlineData("敵の位置を元に戻して")]
    [InlineData("さっきの移動速度を元に戻してください")]
    [InlineData("ステージ2の敵を追加して")]
    [InlineData("ステージを追加して")]
    [InlineData("create a search box")]
    [InlineData("create an architecture document")]
    [InlineData("create a monarch enemy")]
    [InlineData("敵が倒れたら爆発エフェクトを追加して")]
    [InlineData("BGM を作って、敵が倒れたら止めて")]
    [InlineData("作ってあるBGMを止めて")]
    [InlineData("BGMを流して")]
    [InlineData("BGMを直して")]
    [InlineData("ヒットストップを調整して")]
    [InlineData("材質を変える処理を作って")]
    [InlineData("インベントリを作って")]
    [InlineData("クエストを追加して")]
    [InlineData("魔法を作って")]
    [InlineData("ボスを作って")]
    [InlineData("橋の3Dモデルを作って")]
    [InlineData("海賊船のドット絵を作って")]
    [InlineData("エフェクトを作って")]
    [InlineData("静かな戦闘の曲を作って")]
    [InlineData("青い石柱を作って")]
    [InlineData("材質をシーンに置いて")]
    [InlineData("「a」の石柱と「b」のアーチを作って")]
    [InlineData("ダンジョンの入口に扉を付けて")]
    [InlineData("柱を壊せるようにして")]
    [InlineData("音楽の音量を下げて")]
    [InlineData("タイトル画面を作って。敵も増やして。")]
    [InlineData("BGMを作って\n敵も増やして")]
    [InlineData("タイムラインを作って")]
    [InlineData("アーチャーを作って")]
    [InlineData("プレイヤーのジャンプ力を 2 倍にして")]
    [InlineData("Player.cs の移動速度を上げて")]
    [InlineData("難易度カーブを使うシステムを作って")]
    [InlineData("体力の生成処理を追加して")]
    [InlineData("")]
    public void TryParseNaturalCommands_LeavesOrdinaryRequestsToAi(string Request)=>Assert.Empty(DccAiCommandService.TryParseNaturalCommands(Request));

    [Theory,Trait("Category","Unit")]
    [InlineData("石柱を作って",DccAiCommandKind.Geometry,"pillar")]
    [InlineData("金属の材質を作ってください",DccAiCommandKind.Material,"Metal")]
    [InlineData("溶岩のシェーダーノードを作って",DccAiCommandKind.ShaderGraph,"lava")]
    [InlineData("サイバーなポストプロセスを作って",DccAiCommandKind.PostProcess,"cyber")]
    [InlineData("剣のドット絵を作って",DccAiCommandKind.Sprite,"sword")]
    [InlineData("木目のテクスチャを作って",DccAiCommandKind.SeamlessTexture,"wood")]
    [InlineData("地形を作って",DccAiCommandKind.WorldTerrain,"valley")]
    [InlineData("神殿のダンジョンを作って",DccAiCommandKind.DungeonLayout,"temple")]
    [InlineData("骨を付けて",DccAiCommandKind.CharacterRig,"")]
    [InlineData("草のロコモーションを作って",DccAiCommandKind.LocomotionGraph,"Grass")]
    [InlineData("レンジャーの着せ替えを作って",DccAiCommandKind.CharacterLook,"Ranger")]
    [InlineData("静かな曲を作って",DccAiCommandKind.Music,"calm")]
    [InlineData("探索の動的BGMを作って",DccAiCommandKind.AdaptiveAudio,"explore")]
    [InlineData("「opening」の演出を書き出して",DccAiCommandKind.TimelineExport,"")]
    [InlineData("魔王と勇者の会話シーンを作って",DccAiCommandKind.DialogueCutscene,"boss_confront")]
    [InlineData("肩越しのカメラワークを作って",DccAiCommandKind.CinematicCamera,"dialogue")]
    [InlineData("連撃のヒットストップを作って",DccAiCommandKind.GameFeel,"light_combo")]
    [InlineData("斬撃エフェクトを作って",DccAiCommandKind.Vfx,"slash")]
    [InlineData("夜の天候を作って",DccAiCommandKind.LookdevPreset,"rainy")]
    [InlineData("石の材質を作って",DccAiCommandKind.Material,"Stone")]
    [InlineData("朝の天候を作って",DccAiCommandKind.LookdevPreset,"morning")]
    [InlineData("タイトル画面を作って",DccAiCommandKind.UiHud,"title")]
    [InlineData("多言語の言葉の表を作って",DccAiCommandKind.Localization,"")]
    [InlineData("アクセシビリティを検査して",DccAiCommandKind.AccessibilityAudit,"")]
    [InlineData("アクセシビリティを検査して直して",DccAiCommandKind.AccessibilityAudit,"autofix")]
    [InlineData("参照切れを検査して",DccAiCommandKind.AssetDependencies,"")]
    [InlineData("参照切れを直して",DccAiCommandKind.AssetDependencies,"repair")]
    [InlineData("世界観チェック",DccAiCommandKind.StyleAudit,"")]
    [InlineData("最適化レポート",DccAiCommandKind.OptimizeReport,"")]
    [InlineData("ゲームバランスを計算して",DccAiCommandKind.GameBalance,"standard")]
    [InlineData("推理のクエスト分岐を作って",DccAiCommandKind.QuestGraph,"branch_mystery")]
    [InlineData("弾幕のボスの行動を作って",DccAiCommandKind.BossPattern,"bullet_witch")]
    [InlineData("動線を調べて",DccAiCommandKind.LevelFlow,"")]
    [InlineData("松の木を作って",DccAiCommandKind.FoliageStudio,"pine")]
    [InlineData("公開前の検査をして",DccAiCommandKind.ReleasePackage,"")]
    [InlineData("コンセプト画像から世界観を取り出して",DccAiCommandKind.InspirationStyle,"FantasyForest")]
    [InlineData("create a stone pillar",DccAiCommandKind.Geometry,"pillar")]
    public void TryParseNaturalCommands_ReachesEveryFeature(string Request,DccAiCommandKind Kind,string Variant){
        var Only=Assert.Single(DccAiCommandService.TryParseNaturalCommands(Request));
        Assert.Equal((Kind,Variant,""),(Only.Kind,Only.Variant,Only.Problem));
    }

    [Fact,Trait("Category","Unit")]
    public void TryParseNaturalCommands(){
        {
            // 名前は日本語でもよい。
            var Only=Assert.Single(DccAiCommandService.TryParseNaturalCommands("「夜の曲」という名前で、90 BPM、30秒の静かな曲を作って"));
            Assert.Equal(("夜の曲","calm","90","30"),(Only.AssetName,Only.Variant,Only.Options!["bpm"],Only.Options["seconds"]));
            Assert.False(Only.PlaceInScene);
        }
        {
            // 「と」でつないだ種類は、その数だけ作る。
            var Both=DccAiCommandService.TryParseNaturalCommands("剣と盾のドット絵を作って");
            Assert.Equal(["sword","shield"],Both.Select(static Entry=>Entry.Variant));
            Assert.Equal(2,Both.Select(static Entry=>Entry.AssetName).Distinct().Count());
        }
        {
            // 大きさ、部屋の数、場所、色を捨てない。
            Assert.Equal("32",Assert.Single(DccAiCommandService.TryParseNaturalCommands("32×32 の剣のドット絵を作って")).Options!["size"]);
            Assert.Equal("6",Assert.Single(DccAiCommandService.TryParseNaturalCommands("6部屋の城のダンジョンを作って")).Options!["rooms"]);
            Assert.Equal("2",Assert.Single(DccAiCommandService.TryParseNaturalCommands("2倍の石柱を作って")).Options!["scale"]);
            Assert.Equal("cathedral",Assert.Single(DccAiCommandService.TryParseNaturalCommands("大聖堂のリバーブの動的BGMを作って")).Options!["reverb"]);
            Assert.Equal("#3399FF",Assert.Single(DccAiCommandService.TryParseNaturalCommands("#3399FF の金属の材質を作って")).ColorHex);
            Assert.Equal("#D9483B",Assert.Single(DccAiCommandService.TryParseNaturalCommands("赤い材質を作って")).ColorHex);
        }
        {
            // 置くか置かないかを、文のとおりにする。
            Assert.False(Assert.Single(DccAiCommandService.TryParseNaturalCommands("石柱を作って、シーンには置かないで")).PlaceInScene);
            Assert.True(Assert.Single(DccAiCommandService.TryParseNaturalCommands("戦闘のBGMを作ってシーンで流して")).PlaceInScene);
        }
        {
            // モデルの場所と、写す相手。
            Assert.Equal("Assets/Models/勇者.glb",Assert.Single(DccAiCommandService.TryParseNaturalCommands("「Assets/Models/勇者.glb」に骨を付けて")).Options!["model"]);
            Assert.Equal("Assets/Models/Hero.glb",Assert.Single(DccAiCommandService.TryParseNaturalCommands("Assets/Models/Hero.glb に骨を付けて")).Options!["model"]);
            Assert.Equal("勇者",Assert.Single(DccAiCommandService.TryParseNaturalCommands("「勇者」を写すカメラワークを作って")).Options!["subject"]);
        }
        {
            // 2 行目からの台本を、会話に使う。
            var Talk=Assert.Single(DccAiCommandService.TryParseNaturalCommands("会話カットシーンを作って\n村人: ようこそ\n旅人: ありがとう"));
            Assert.Equal("村人: ようこそ\n旅人: ありがとう",Talk.Options!["lines"]);
        }
    }

    [Fact,Trait("Category","Unit")]
    public void TryParseNaturalCommand(){
        {
            // /dcc は、名前、種類、指定を全部読む。
            var Made=DccAiCommandService.TryParseNaturalCommand("/dcc music 「夜の 曲」 calm bpm=90 seconds=30 place=yes")!;
            Assert.Equal((DccAiCommandKind.Music,"夜の 曲","calm",true,"90"),(Made.Kind,Made.AssetName,Made.Variant,Made.PlaceInScene,Made.Options!["bpm"]));
        }
        {
            // 分からない所は、黙って既定にせず、理由を返す。
            Assert.Contains("すごい",DccAiCommandService.TryParseNaturalCommand("/dcc music a すごい")!.Problem,StringComparison.Ordinal);
            Assert.Contains("speed",DccAiCommandService.TryParseNaturalCommand("/dcc music a calm speed=3")!.Problem,StringComparison.Ordinal);
            Assert.Contains("nothing",DccAiCommandService.TryParseNaturalCommand("/dcc nothing a")!.Problem,StringComparison.Ordinal);
            Assert.Contains("place",DccAiCommandService.TryParseNaturalCommand("/dcc model a pillar place=maybe")!.Problem,StringComparison.Ordinal);
        }
        {
            // 一覧には、すべての機能が出る。
            Assert.Equal(DccAiCommandKind.Help,DccAiCommandService.TryParseNaturalCommand("/dcc")!.Kind);
            var Help=DccAiCommandService.DescribeCommands();
            Assert.All(DccAiFeature.All,Feature=>Assert.Contains("/dcc "+Feature.Slash[0],Help,StringComparison.Ordinal));
            Assert.All(Enum.GetValues<DccAiCommandKind>().Where(static Kind=>Kind is not(DccAiCommandKind.Undo or DccAiCommandKind.Redo or DccAiCommandKind.UndoAi or DccAiCommandKind.Help)),
                static Kind=>Assert.Single(DccAiFeature.All,Feature=>Feature.Kind==Kind));
            Assert.Equal(DccAiFeature.All.Sum(static Feature=>Feature.Slash.Length),DccAiFeature.All.SelectMany(static Feature=>Feature.Slash).Distinct().Count());
        }
    }

    [Fact,Trait("Category","Unit")]
    public void RunCreate(){
        var Root=Path.Combine(Path.GetTempPath(),"DccAiRun-"+Guid.NewGuid().ToString("N"));
        var Games=Path.Combine(Root,"Games");
        var GameDir=Path.Combine(Games,"Play");
        Directory.CreateDirectory(Path.Combine(GameDir,"Scenes"));
        try{
            File.WriteAllText(Path.Combine(GameDir,"game.json"),"{\"template\":\"Own\"}");
            const string Empty="{\"root\":{\"id\":\"root\",\"name\":\"Root\",\"components\":[],\"children\":[]}}";
            File.WriteAllText(Path.Combine(GameDir,"Scenes","Main.json"),Empty);
            var Workspace=new GameWorkspace(AIGameEngine.Authoring.Tests.ComponentForms.RepositoryRoot(),Games,null);
            DccAiRunResult Run(string Request,DccOpenScenePlacer? OpenScene=null){
                var Found=DccAiCommandService.TryParseNaturalCommands(Request);
                Assert.True(Found.Count==1,$"「{Request}」から {Found.Count} 個の指示を読み取りました。");
                return DccAiCommandService.RunCreate(Workspace,"Play",Found[0],OpenScene)!;
            }
            {
                // 全部の作成が、文の指示のとおりに動く。モデルを渡す骨付けは、別に確かめる。
                foreach(var Request in new[]{
                    "石柱を作って","金属の材質を作って","溶岩のシェーダーノードを作って","ポストプロセスを作って","32×32 の剣のドット絵を作って","木目のテクスチャを作って","地形を作って","5部屋の神殿のダンジョンを作って",
                    "草のロコモーションを作って","レンジャーの着せ替えを作って","4秒の静かな曲を作って","森のリバーブの探索の動的BGMを作って","肩越しのカメラワークを作って","連撃のヒットストップを作って","斬撃エフェクトを作って",
                    "朝の天候を作って","タイトル画面を作って","言葉の表を作って","会話カットシーンを作って\n村人: ようこそ"
                }){
                    var Made=Run(Request);
                    Assert.True(File.Exists(Path.Combine(GameDir,Made.AssetPath)),Request+" → "+Made.AssetPath);
                }
                Assert.Contains("32×32",Run("32×32 の剣のドット絵を作って").Summary,StringComparison.Ordinal);
                Assert.Contains("5 部屋",Run("5部屋の神殿のダンジョンを作って").Summary,StringComparison.Ordinal);
            }
            {
                // 同じ指示を繰り返しても、前に作った物を上書きしない。
                var First=Run("「守りの石」という名前の石の材質を作って").AssetPath;
                File.WriteAllText(Path.Combine(GameDir,First),"手で直した");
                Assert.NotEqual(First,Run("「守りの石」という名前の石の材質を作って").AssetPath);
                Assert.Equal("手で直した",File.ReadAllText(Path.Combine(GameDir,First)));
            }
            {
                // 石の材質は、色を言わなくても紫にならない。
                var Color=System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(GameDir,Run("石の材質を作って").AssetPath)))!;
                var (Red,Green,Blue)=((double)Color["ColorR"]!,(double)Color["ColorG"]!,(double)Color["ColorB"]!);
                Assert.InRange(Math.Max(Red,Math.Max(Green,Blue))-Math.Min(Red,Math.Min(Green,Blue)),0,0.06);
            }
            {
                // 画面で開いているシーンに置くときは、シーンのファイルに書かない。
                const string Before=Empty;
                File.WriteAllText(Path.Combine(GameDir,"Scenes","Main.json"),Before);
                foreach(var Request in new[]{"戦闘のBGMを作ってシーンに置いて","斬撃エフェクトを作って","朝の天候を作って","タイトル画面を作って","会話カットシーンを作って","カメラワークを作って","言葉の表を作って","騎士の着せ替えを作って置いて","金属のロコモーションを作って置いて","探索の動的BGMを作って置いて"}){
                    var Shown=Before;
                    var Made=Run(Request,Place=>{
                        Shown=Place(new("Scenes/Main.json",Shown,"")).Text;
                        return "Scenes/Main.json";
                    });
                    Assert.True(Before!=Shown,Request+" → "+Made.Summary);
                    Assert.Equal(Before,File.ReadAllText(Path.Combine(GameDir,"Scenes","Main.json")));
                }
            }
            {
                // 範囲の外の数は、丸めずに断る。
                Assert.Contains("rooms",Assert.Throws<InvalidOperationException>(()=>Run("20部屋のダンジョンを作って")).Message,StringComparison.Ordinal);
                Assert.Contains("bpm",Assert.Throws<InvalidOperationException>(()=>Run("999 BPM の曲を作って")).Message,StringComparison.Ordinal);
                Assert.Throws<InvalidOperationException>(()=>DccAiCommandService.RunCreate(Workspace,"Play",DccAiCommandService.TryParseNaturalCommand("/dcc music a すごい")!));
            }
            // 調べるだけの機能は、ここでは扱わない。
            Assert.Null(DccAiCommandService.RunCreate(Workspace,"Play",DccAiCommandService.TryParseNaturalCommand("参照切れを検査して")!));
        }finally{Directory.Delete(Root,true);}
    }
}
