using 対象=AIGameEngine.Authoring.旧名の書き換え;
namespace AIGameEngine.Authoring.Tests;
public sealed class 旧名の書き換え{
    [Fact,Trait("Category","Integration")]public void ゲームを書き換える(){
        var ゲーム=試験パス.空のフォルダーを作る(nameof(旧名の書き換え),nameof(ゲームを書き換える));
        試験パス.書き込む(ゲーム,"Scenes/Level.json","{\"components\":[{\"type\":\"CSharpGameEngine.Runtime.Windows.StaticMesh\"}]}\n");
        試験パス.書き込む(ゲーム,"Gameplay/Player.cs","using CSharpGameEngine.Entities;\nnamespace Game;\ninternal struct Player:ISystem{}\n");
        試験パス.書き込む(ゲーム,"obj/Generated.cs","using CSharpGameEngine.Entities;\n");
        試験パス.書き込む(ゲーム,"Notes/readme.json","{\"type\":\"CSharpGameEngine.Runtime.Windows.StaticMesh\"}\n");
        {
            //シーンと C# だけを書き換え、bin・obj やシーン以外の JSON には触らない
            Assert.Equal(new[]{"Gameplay/Player.cs","Scenes/Level.json"},対象.ゲームを書き換える(ゲーム));
            Assert.Contains("AIGameEngine.Runtime.Windows.StaticMesh",File.ReadAllText(Path.Combine(ゲーム,"Scenes","Level.json")));
            Assert.StartsWith("using AIGameEngine.Entities;",File.ReadAllText(Path.Combine(ゲーム,"Gameplay","Player.cs")));
            Assert.Contains("CSharpGameEngine",File.ReadAllText(Path.Combine(ゲーム,"obj","Generated.cs")));
            Assert.Contains("CSharpGameEngine",File.ReadAllText(Path.Combine(ゲーム,"Notes","readme.json")));
        }
        {
            //書き換え済みのゲームをもう一度書き換えても、何も変えない
            Assert.Empty(対象.ゲームを書き換える(ゲーム));
        }
    }
    [Fact,Trait("Category","Unit")]public void 文章を書き換える(){
        {
            //シーンの型名は、型ごとの新しい完全名にする
            Assert.Equal("{\"type\":\"AIGameEngine.Runtime.Components.Gameplay.SlidingDoor\"}",対象.文章を書き換える("{\"type\":\"CSharpGameEngine.Components.Gameplay.SlidingDoor\"}",false));
        }
        {
            //行き先が分かれた名前空間の using は、本文で使っている型の行き先だけにする
            var 結果=対象.文章を書き換える(試験文字列.行("using CSharpGameEngine.Core;","namespace Game;","internal sealed class A{","    StableId Id;","    InputActionId Action;","}"),true);
            Assert.Contains("using AIGameEngine.Contracts;\nusing AIGameEngine.Engine.Core;\n",結果);
            Assert.DoesNotContain("CSharpGameEngine",結果);
        }
        {
            //Android とブラウザーだけで使う名前空間の using は、その条件で囲む
            var 結果=対象.文章を書き換える(試験文字列.行("using CSharpGameEngine.Runtime.Windows;","namespace Game;","internal sealed class A{","    PortableScene Scene;","    EngineHost Host;","}"),true);
            Assert.Contains("#if CGE_PLATFORM_ANDROID || CGE_PLATFORM_BROWSER\nusing AIGameEngine.Runtime.Portable;\n#endif\n",結果);
            Assert.Contains("using AIGameEngine.Runtime.Windows;\n",結果);
        }
        {
            //名前空間の名前に型名と同じ語があっても、使っているとは数えない（Numerics の Rendering<T>）
            var 結果=対象.文章を書き換える(試験文字列.行("using CSharpGameEngine.Rendering;","namespace Game;","internal sealed class A{","    DirectionalShadowSettings Shadow;","}"),true);
            Assert.DoesNotContain("AIGameEngine.Numerics",結果);
        }
        {
            //表に無い旧名は、書き換えずに残す（ビルドのエラーで知らせる）
            Assert.Equal("CSharpGameEngine.Unknown.Thing",対象.文章を書き換える("CSharpGameEngine.Unknown.Thing",false));
        }
    }
}
