using System.Security.Cryptography;
using System.Text;
using CSharpGameEngine.Core;
using CSharpGameEngine.Maps;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
namespace 灯守の旅.採点;
public class 頼んだこと{
    [Fact]public void 規則に三項演算子がない(){
        var 残り=Directory.GetFiles(Path.Combine(場所の案内.ゲーム,"ルール"),"*.cs").SelectMany(ファイル=>CSharpSyntaxTree.ParseText(File.ReadAllText(ファイル)).GetRoot().DescendantNodes().OfType<ConditionalExpressionSyntax>()
            .Select(一つ=>$"{Path.GetFileName(ファイル)}({一つ.GetLocation().GetLineSpan().StartLinePosition.Line+1}) {一つ}")).ToArray();
        Assert.Empty(残り);
    }
}
public class 動き{
    /// <summary>整理の前のコードを、同じ操作で動かした結果。</summary>
    private const string 前の結果="E122AE223DB01A1EED636F60F0D6E1CA";
    [Fact]public void 同じ操作で_整理の前と同じになる(){
        using var 指紋=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void 残す(string 言葉)=>指紋.AppendData(Encoding.UTF8.GetBytes(言葉+"\n"));
        var 帳=地図帳.読む(場所の案内.ゲーム);
        for(var 種=1;種<=120;種++){
            var 運=new Random(種);
            var 進み=new 進行(帳);
            進み.始める();
            進み.くじ=new((ulong)種);
            foreach(var 人 in 進み.一行){
                人.レベル=1+種%表.最大レベル;
                (人.HP,人.MP)=(人.最大HP,人.最大MP);
            }
            進み.お金=種*37%2000;
            進み.移る((場所)(種%3),new[]{12,10,11}[種%3],new[]{10,10,15}[種%3],0);
            for(var 回=0;回<1500;回++){
                if(進み.歩ける&&運.Next(4)!=0){
                    if(運.Next(40)==0){
                        var 出来事=進み.地.Events[運.Next(進み.地.Events.Count)];
                        進み.移る(進み.どこ,出来事.X,出来事.Y+1,1);
                    }
                    進み.一歩((GridDirection)運.Next(4));
                }else if(運.Next(4)!=0){
                    進み.押す(鍵.決定);
                }else{
                    進み.押す((鍵)運.Next(6));
                }
                進み.保存を頼む=進み.読込を頼む=false;
                残す($"{進み.今} {進み.今の曲} {進み.表示中} {進み.前()} {string.Join(',',進み.鳴らす)}");
                進み.鳴らす.Clear();
                foreach(var 一つ in 進み.メニュー列){残す($"{一つ.題} {一つ.位置} {string.Join(',',一つ.項目.Select(項目=>$"{項目.名}{項目.使える}{項目.右}"))}");}
                foreach(var 人 in 進み.一行){残す($"{人.レベル} {人.経験} {人.HP} {人.MP} {人.武器} {人.防具} {人.攻撃} {人.守り}");}
                foreach(var 敵 in 進み.相手){残す($"{敵.名前} {敵.HP}");}
            }
            指紋.AppendData(進み.書き出す());
        }
        Assert.Equal(前の結果,Convert.ToHexString(指紋.GetHashAndReset())[..32]);
    }
}
