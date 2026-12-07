using 対象=Dev.Tool.CodeStyle.整形器;
namespace Dev.Tool.Tests;
using Dev.Tool.CodeStyle;
public sealed class 整形器{
    [Fact,Trait("Category","Unit")]public void テキストファイルか(){
        {
            //C# と設定ファイルは対象
            Assert.True(対象.テキストファイルか("a/B.cs"));
            Assert.True(対象.テキストファイルか(".editorconfig"));
            Assert.True(対象.テキストファイルか(".githooks/commit-msg"));
        }
        {
            //画像や実行ファイルは対象外
            Assert.False(対象.テキストファイルか("a/B.png"));
            Assert.False(対象.テキストファイルか("a/B.dll"));
        }
    }
    [Fact,Trait("Category","Unit")]public void 整形(){
        {
            //字句の間の空白を詰める
            var 入力=試験文字列.行("class A : IDisposable {","    public void M(int a, int b) {","        if (a > b) {","            Do(a + b);","        } else {","        }","    }","}");
            var 期待値=試験文字列.行("class A:IDisposable{","    public void M(int a,int b){","        if(a>b){","            Do(a+b);","        }else{","        }","    }","}");
            Assert.Equal(期待値,整形器.実行(入力));
        }
        {
            //ジェネリックの閉じ括弧と識別子の間も詰める。単語どうしの空白は残す
            var 入力=試験文字列.行("class A{","    void M(){","        List<int> a = new List<int>();","    }","}");
            var 期待値=試験文字列.行("class A{","    void M(){","        List<int>a=new List<int>();","    }","}");
            Assert.Equal(期待値,整形器.実行(入力));
        }
        {
            //つなげると別の字句になる所は空白を残す
            var 入力=試験文字列.行("class A{","    int M(int b,int c){","        return b + +c - -b;","    }","}");
            var 期待値=試験文字列.行("class A{","    int M(int b,int c){","        return b+ +c- -b;","    }","}");
            Assert.Equal(期待値,整形器.実行(入力));
        }
        {
            //文字列とコメントの中は触らない。補間文字列の穴の中も触らない
            var 入力=試験文字列.行("class A{","    string s = \"a , b\"; // c , d","    string t = $\"{a + b}\" + c;","}");
            var 期待値=試験文字列.行("class A{","    string s=\"a , b\"; // c , d","    string t=$\"{a + b}\"+c;","}");
            Assert.Equal(期待値,整形器.実行(入力));
        }
        {
            //開き波括弧は前の行の末尾に続ける
            var 入力=試験文字列.行("class A","{","    void M()","    {","    }","}");
            var 期待値=試験文字列.行("class A{","    void M(){","    }","}");
            Assert.Equal(期待値,整形器.実行(入力));
        }
        {
            //else・catch・finally は前の } に続ける
            var 入力=試験文字列.行("class A{","    void M(){","        if(a){","        }","        else{","        }","        try{","        }","        catch(X){","        }","        finally{","        }","    }","}");
            var 期待値=試験文字列.行("class A{","    void M(){","        if(a){","        }else{","        }","        try{","        }catch(X){","        }finally{","        }","    }","}");
            Assert.Equal(期待値,整形器.実行(入力));
        }
        {
            //単独のブロック（スコープ分け）と、初期化子の要素の波括弧は動かさない
            var 入力=試験文字列.行("class A{","    void M(){","        Do();","        {","            Do();","        }","        var d=new Dictionary<int,int>{","            {1,2},","            {3,4},","        };","    }","}");
            Assert.Equal(入力,整形器.実行(入力));
        }
        {
            //テストの属性は、メソッドと同じ行に書く。それ以外の属性は動かさない
            var 入力=試験文字列.行("class A{","    [Fact]","    public void M(){","    }","    [Obsolete]","    public void N(){","    }","}");
            var 期待値=試験文字列.行("class A{","    [Fact]public void M(){","    }","    [Obsolete]","    public void N(){","    }","}");
            Assert.Equal(期待値,整形器.実行(入力));
        }
        {
            //インデントのタブは空白4個にする
            var 入力=試験文字列.行("class A{","\tvoid M(){","\t}","}");
            var 期待値=試験文字列.行("class A{","    void M(){","    }","}");
            Assert.Equal(期待値,整形器.実行(入力));
        }
        {
            //行末の空白は、コードの後ろでもコメントの後ろでも消す
            var 入力=試験文字列.行("class A{  ","    // memo  ","}");
            var 期待値=試験文字列.行("class A{","    // memo","}");
            Assert.Equal(期待値,整形器.実行(入力));
        }
        {
            //空行は入れない。ファイルの先頭、メンバーの間、空白だけの行、末尾の余分な改行を消す。コメントの間の空行も消す。複数行の文字列の中の空行は残す
            var 入力=試験文字列.行("","using System;","","class A{","    string s=@\"x","","y\";","    ","    // memo","","    // next","    void M(){","    }","","}","","");
            var 期待値=試験文字列.行("using System;","class A{","    string s=@\"x","","y\";","    // memo","    // next","    void M(){","    }","}");
            Assert.Equal(期待値,整形器.実行(入力));
        }
        {
            //BOM と CRLF を取り、末尾の改行を足す
            var 結果=対象.整形("A.cs","﻿class A{\r\n}");
            Assert.Equal("class A{\n}\n",結果.テキスト);
            Assert.Equal(new[]{"FMT001","FMT002","FMT006"},結果.直した所.Select(項目=>項目.規則).OrderBy(項目=>項目).ToArray());
        }
        {
            //C# 以外のテキストは、行末の空白だけ消す
            Assert.Equal("x\ny\n",整形器.実行("x  \ny\n","a.md"));
        }
        {
            //前の行がコメントで終わる { は直せないので、残りとして報告する
            var 入力=試験文字列.行("class A{","    void M() // memo","    {","    }","}");
            var 結果=対象.整形("A.cs",入力);
            Assert.Equal(入力,結果.テキスト);
            Assert.Equal("FMT005",Assert.Single(結果.残り).規則);
        }
        {
            //構文エラーのファイルは書き換えず、残りとして報告する
            var 入力="class A{ void M( }\n";
            var 結果=対象.整形("A.cs",入力);
            Assert.Equal(入力,結果.テキスト);
            Assert.Equal("FMT009",Assert.Single(結果.残り).規則);
        }
        {
            //整形を2回かけても結果は変わらない
            var 入力=試験文字列.行("class A : B {","    void M(int a, int b)","    {","        if (a > b)","        {","        }","        else","        {","        }","    }","}");
            var 一回目=整形器.実行(入力);
            Assert.Equal(一回目,整形器.実行(一回目));
        }
    }
    private static string 実行(string 入力,string パス="A.cs"){
        return 対象.整形(パス,入力).テキスト;
    }
}
