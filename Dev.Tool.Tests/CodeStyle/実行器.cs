using 対象=Dev.Tool.CodeStyle.実行器;
namespace Dev.Tool.Tests;
using Dev.Tool.CodeStyle;
public sealed class 実行器{
    [Fact,Trait("Category","Integration")]public void ルートを探す(){
        var ルート=試験パス.空のフォルダーを作る(nameof(実行器),nameof(ルートを探す));
        試験パス.書き込む(ルート,"AIGameEngine.slnx","<Solution />\n");
        var 入れ子=Path.Combine(ルート,"a","b");
        Directory.CreateDirectory(入れ子);
        {
            //目印のファイルがある階層まで上へたどる
            Assert.Equal(ルート,対象.ルートを探す(入れ子));
        }
        {
            //その階層自身から始めても同じ
            Assert.Equal(ルート,対象.ルートを探す(ルート));
        }
    }
    [Fact,Trait("Category","Integration")]public void 実行(){
        var ルート=試験パス.空のフォルダーを作る(nameof(実行器),nameof(実行));
        試験パス.書き込む(ルート,"AIGameEngine.slnx","<Solution />\n");
        試験パス.書き込む(ルート,"AIGameEngine.Core/AIGameEngine.Core.csproj","<Project />\n");
        var ソース=試験パス.書き込む(ルート,"AIGameEngine.Core/見本.cs",試験文字列.行("namespace AIGameEngine.Core;","","public class 見本{","    public int 加算(int 左, int 右)","    {","        return 左 + 右;","    }","}"));
        {
            //検査だけでは書き換えず、違反を報告して 1 を返す
            var 出力=new StringWriter();
            Assert.Equal(1,対象.実行(ルート,false,出力));
            Assert.Contains("FMT003",出力.ToString());
            Assert.Contains("FMT004",出力.ToString());
            Assert.Contains("int 左, int 右",File.ReadAllText(ソース));
        }
        {
            //整形すると書き換えて、違反が残らず 0 を返す
            var 出力=new StringWriter();
            Assert.Equal(0,対象.実行(ルート,true,出力));
            Assert.Contains("整形しました: AIGameEngine.Core/見本.cs",出力.ToString());
            Assert.Equal(試験文字列.行("namespace AIGameEngine.Core;","public class 見本{","    public int 加算(int 左,int 右){","        return 左+右;","    }","}"),File.ReadAllText(ソース));
        }
        {
            //整形したあとの検査は違反なし
            var 出力=new StringWriter();
            Assert.Equal(0,対象.実行(ルート,false,出力));
            Assert.Contains("残っている違反: 0 件",出力.ToString());
        }
    }
}
