using 対象=Dev.Tool.CodeStyle.構文規則;
namespace Dev.Tool.Tests;
using Dev.Tool.CodeStyle;
public sealed class 構文規則{
    [Fact,Trait("Category","Integration")]public void 検査(){
        var 仮環境=構文規則.準備("excluded","AIGameEngine.Core","AIGameEngine.Core.Tests","Common.Shared");
        {
            //規則どおりのテストクラスは違反なし
            var テキスト=試験文字列.行("using Target=AIGameEngine.Core.Calculator;","","namespace AIGameEngine.Core.Tests;","","public sealed class Calculator{","    [Fact,Trait(\"Category\",\"Unit\")]public void Add(){","    }","","    [Fact,Trait(\"Category\",\"Integration\")]public void Divide(){","    }","}");
            Assert.Empty(仮環境.規則ID一覧("AIGameEngine.Core.Tests/Calculator.cs",テキスト));
        }
        {
            //Trait が無い、または分類が決められた値でないテストは違反
            var テキスト=試験文字列.行("namespace AIGameEngine.Core.Tests;","","public sealed class Calculator{","    [Fact]public void Add(){","    }","","    [Fact,Trait(\"Category\",\"Slow\")]public void Divide(){","    }","}");
            Assert.Equal(new[]{"TST001","TST001"},仮環境.規則ID一覧("AIGameEngine.Core.Tests/Calculator.cs",テキスト));
        }
        {
            //対象のクラスが無いテストクラスは違反
            var テキスト=試験文字列.行("namespace AIGameEngine.Core.Tests;","","public sealed class Missing{","    [Fact,Trait(\"Category\",\"Unit\")]public void Add(){","    }","}");
            Assert.Equal(new[]{"TST003"},仮環境.規則ID一覧("AIGameEngine.Core.Tests/Missing.cs",テキスト));
        }
        {
            //テストメソッドの順序が対象の public メンバーの順序と違えば違反
            var テキスト=試験文字列.行("namespace AIGameEngine.Core.Tests;","","public sealed class Calculator{","    [Fact,Trait(\"Category\",\"Unit\")]public void Divide(){","    }","","    [Fact,Trait(\"Category\",\"Unit\")]public void Add(){","    }","}");
            Assert.Equal(new[]{"TST004"},仮環境.規則ID一覧("AIGameEngine.Core.Tests/Calculator.cs",テキスト));
        }
        {
            //三項演算子は違反
            var テキスト=試験文字列.行("namespace AIGameEngine.Core;","","public class Ternary{","    public int M(bool a){","        return a?1:2;","    }","}");
            Assert.Equal(new[]{"SYN001"},仮環境.規則ID一覧("AIGameEngine.Core/Ternary.cs",テキスト));
        }
        {
            //else の無い単独の if は、本体が jump の1文のときだけ {} を省ける
            var 許可=試験文字列.行("namespace AIGameEngine.Core;","","public class Jump{","    public void M(bool a){","        if(a)","            return;","    }","}");
            Assert.Empty(仮環境.規則ID一覧("AIGameEngine.Core/Jump.cs",許可));
            var 拒否例=試験文字列.行("namespace AIGameEngine.Core;","","public class Body{","    public void M(bool a){","        if(a)","            M(false);","        if(a){","        }else","            M(true);","        for(var i=0;i<1;i++)","            M(true);","    }","}");
            Assert.Equal(new[]{"SYN002","SYN002","SYN002"},仮環境.規則ID一覧("AIGameEngine.Core/Body.cs",拒否例));
        }
        {
            //if-else の連なりは、片方が空でも {} を付ける
            var 拒否例=試験文字列.行("namespace AIGameEngine.Core;","","public class Chain{","    public void M(bool a){","        if(a){","        }else if(!a)","            return;","    }","}");
            Assert.Equal(new[]{"SYN002"},仮環境.規則ID一覧("AIGameEngine.Core/Chain.cs",拒否例));
        }
        {
            //名前空間はプロジェクト名。フォルダーを名前空間に反映してもよい（共有プロジェクトも同じ）
            Assert.Empty(仮環境.規則ID一覧("AIGameEngine.Core/Sub/Inner.cs",試験文字列.行("namespace AIGameEngine.Core.Sub;","","public class Inner{","}")));
            Assert.Empty(仮環境.規則ID一覧("AIGameEngine.Core/Sub/Other.cs",試験文字列.行("namespace AIGameEngine.Core;","","public class Other{","}")));
            Assert.Empty(仮環境.規則ID一覧("Common.Shared/Guard.cs",試験文字列.行("namespace Common.Shared;","","internal static class Guard{","}")));
            Assert.Equal(new[]{"SYN010"},仮環境.規則ID一覧("AIGameEngine.Core/Wrong.cs",試験文字列.行("namespace AIGameEngine;","","public class Wrong{","}")));
            Assert.Equal(new[]{"SYN010"},仮環境.規則ID一覧("Common.Shared/Guard.cs",試験文字列.行("namespace Shared.Common;","","internal static class Guard{","}")));
        }
        {
            //名指しの例外に挙げた名前空間は、そのプロジェクトでだけ許す
            var 例外の例=試験文字列.行("namespace Precision64;","","public readonly struct Vector3{","}");
            Assert.Empty(仮環境.規則ID一覧("AIGameEngine.Core/Vector3.cs",例外の例));
            Assert.Equal(new[]{"SYN010"},仮環境.規則ID一覧("AIGameEngine.App/位置.cs",試験文字列.行("namespace Precision64;","","public readonly struct 位置{","}")));
        }
        {
            //ファイルスコープでない名前空間、名前空間の無い型は違反
            Assert.Equal(new[]{"SYN011"},仮環境.規則ID一覧("AIGameEngine.Core/Block.cs",試験文字列.行("namespace AIGameEngine.Core{","    public class Block{","    }","}")));
            Assert.Equal(new[]{"SYN012"},仮環境.規則ID一覧("AIGameEngine.Core/Global.cs",試験文字列.行("public class Global{","}")));
        }
        {
            //ファイル名は型名と同じ。型が2つ以上のファイルはグループ名でよい。partial は Type.Aspect.cs
            Assert.Equal(new[]{"SYN020"},仮環境.規則ID一覧("AIGameEngine.Core/Mismatch.cs",試験文字列.行("namespace AIGameEngine.Core;","","public class Other{","}")));
            Assert.Empty(仮環境.規則ID一覧("AIGameEngine.Core/Types.cs",試験文字列.行("namespace AIGameEngine.Core;","","public class First{","}","","public class Second{","}")));
            Assert.Empty(仮環境.規則ID一覧("AIGameEngine.Core/Part.Aspect.cs",試験文字列.行("namespace AIGameEngine.Core;","","public partial class Part{","}")));
        }
        {
            //名前は日本語。型・メソッド・引数・ローカル変数まで。bool は「～か」。ファイル名も型名（日本語）と同じ
            var 適合例=試験文字列.行("namespace AIGameEngine.App;","","public static class 画面{","    public static void 表示(bool 完了か){","        var 件数=1;","    }","}");
            Assert.Empty(仮環境.規則ID一覧("AIGameEngine.App/画面.cs",適合例));
            var 英語名=試験文字列.行("namespace AIGameEngine.App;","","public static class Screen{","    public static void Show(int count){","    }","}");
            Assert.Equal(new[]{"NAM001","NAM001","NAM001"},仮環境.規則ID一覧("AIGameEngine.App/Screen.cs",英語名));
            var 疑問形でない例=試験文字列.行("namespace AIGameEngine.App;","","public static class 画面{","    public static void 表示(bool 完了){","    }","}");
            Assert.Equal(new[]{"NAM002"},仮環境.規則ID一覧("AIGameEngine.App/画面.cs",疑問形でない例));
            Assert.Equal(new[]{"SYN020"},仮環境.規則ID一覧("AIGameEngine.App/Screen.cs",適合例));
        }
        {
            //対象外に挙げたプロジェクトは日本語命名の検査をしない。挙げていなければ、どのプロジェクトも検査する
            var 素の例=試験文字列.行("namespace AIGameEngine.Core;","","public class Plain{","}");
            Assert.Empty(仮環境.規則ID一覧("AIGameEngine.Core/Plain.cs",素の例));
            var 厳格=構文規則.準備("strict");
            Assert.Equal(new[]{"NAM001"},厳格.規則ID一覧("AIGameEngine.Core/Plain.cs",素の例));
        }
        {
            //除外フォルダーにあるプロジェクトも、試験の対象に加えれば対象の型を探せる。そのプロジェクト自身は書式の検査をしない
            var 適合例=試験文字列.行("namespace Game.Tests;","","public sealed class Course{","    [Fact,Trait(\"Category\",\"Unit\")]public void Pass(){","    }","}");
            Assert.Empty(仮環境.規則ID一覧("Game.Tests/Course.cs",適合例));
            var 対象が無い例=試験文字列.行("namespace Game.Tests;","","public sealed class Missing{","    [Fact,Trait(\"Category\",\"Unit\")]public void Pass(){","    }","}");
            Assert.Equal(new[]{"TST003"},仮環境.規則ID一覧("Game.Tests/Missing.cs",対象が無い例));
        }
        {
            //試験プロジェクトが参照しているプロジェクトからも対象の型を探す（名前が対象のプロジェクトと対応しない、まとめた試験プロジェクト）
            var 適合例=試験文字列.行("namespace Bundle.Tests;","","public sealed class Calculator{","    [Fact,Trait(\"Category\",\"Unit\")]public void Add(){","    }","}");
            Assert.Empty(仮環境.規則ID一覧("Bundle.Tests/Calculator.cs",適合例));
            var 対象が無い例=試験文字列.行("namespace Bundle.Tests;","","public sealed class Missing{","    [Fact,Trait(\"Category\",\"Unit\")]public void Pass(){","    }","}");
            Assert.Equal(new[]{"TST003"},仮環境.規則ID一覧("Bundle.Tests/Missing.cs",対象が無い例));
        }
        {
            //構文エラーは検査できない
            Assert.Equal(new[]{"SYN000"},仮環境.規則ID一覧("AIGameEngine.Core/Broken.cs","public class Broken{ void M( }\n"));
        }
    }
    private static 仮リポジトリ 準備(string ケース名,params string[]除外){
        var ルート=試験パス.空のフォルダーを作る(nameof(構文規則),nameof(検査),ケース名);
        試験パス.書き込む(ルート,"AIGameEngine.slnx","<Solution />\n");
        試験パス.書き込む(ルート,"AIGameEngine.Core/AIGameEngine.Core.csproj","<Project />\n");
        試験パス.書き込む(ルート,"AIGameEngine.App/AIGameEngine.App.csproj","<Project />\n");
        試験パス.書き込む(ルート,"AIGameEngine.Core.Tests/AIGameEngine.Core.Tests.csproj","<Project />\n");
        試験パス.書き込む(ルート,"Common.Shared/Common.Shared.shproj","<Project />\n");
        試験パス.書き込む(ルート,"AIGameEngine.Core/Calculator.cs",試験文字列.行("namespace AIGameEngine.Core;","","public class Calculator{","    public int Add(int a,int b){","        return a+b;","    }","","    public int Divide(int a,int b){","        return a/b;","    }","}"));
        試験パス.書き込む(ルート,"Templates/Game/Game.csproj","<Project />\n");
        試験パス.書き込む(ルート,"Templates/Game/Course.cs",試験文字列.行("namespace Game;","","public struct Course{","}"));
        試験パス.書き込む(ルート,"Game.Tests/Game.Tests.csproj","<Project />\n");
        試験パス.書き込む(ルート,"Bundle.Tests/Bundle.Tests.csproj","<Project><ItemGroup><ProjectReference Include=\"../AIGameEngine.Core/AIGameEngine.Core.csproj\" /></ItemGroup></Project>\n");
        var 設定値=new 設定{日本語命名の対象外プロジェクト=除外.Append("Game.Tests").Append("Bundle.Tests").ToArray(),日本語命名の許可名=new[]{"Program","Main","args"},除外フォルダー=new[]{"bin","obj","Templates"},試験の対象に加えるプロジェクト=new[]{"Templates/Game/Game.csproj"},名前空間の例外=new[]{new 名前空間の例外{プロジェクト="AIGameEngine.Core",名前空間=new[]{"Precision64"},理由="試験"}}};
        return new 仮リポジトリ(ルート,プロジェクト目録.読み込む(ルート,設定値),設定値);
    }
    /// <summary>検査結果は、規則の ID だけを返す。</summary>
    private sealed class 仮リポジトリ(string ルート,プロジェクト目録 目録,設定 設定値){
        public IReadOnlyList<string>規則ID一覧(string 相対パス,string テキスト){
            var フルパス=Path.Combine(ルート,相対パス);
            return 対象.検査(フルパス,テキスト,目録,設定値).Select(項目=>項目.規則).ToList();
        }
    }
}
