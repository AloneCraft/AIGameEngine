using AIGameEngine.Studio;

namespace AIGameEngine.Tests.Authoring;

public sealed class JsonTextTests{
    [Fact,Trait("Category","Unit")]public void Tokens(){
        {
            //名前、値、記号、注釈を区切る。閉じていない文字列は行の終わりまで
            var Text="{\"a\\\"\": -1.5, // x\n true \"b\n}";
            var Parts=JsonText.Tokens(Text).Select(Token=>Text[Token.Start..Token.End]).ToArray();
            Assert.Equal(["{","\"a\\\"\"",":","-1.5",",","// x","true","\"b","}"],Parts);
        }
    }

    [Fact,Trait("Category","Unit")]public void Check(){
        {
            //正しい JSON と注釈は、誤りなし
            Assert.Null(JsonText.Check("{\"あ\": [1, 2] /* x */}"));
        }
        {
            //日本語の行でも、行と文字の位置が合う
            var Problem=JsonText.Check("{\n\"題名\": 1,,\n}")!;
            Assert.Equal((2,9),(Problem.Line,Problem.Column));
            Assert.Equal(',',"{\n\"題名\": 1,,\n}"[Problem.Offset]);
        }
    }
}
