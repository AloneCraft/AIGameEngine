using 人工人間;

namespace 試験;

public class 決め方 {
    [Fact]public void 選ぶ(){
        {
            // 同じくじなら、同じ候補を選ぶ
            for(var 番=0;番<100;番++){
                乱数 甲=new(1,99,(ulong)番);
                乱数 乙=new(1,99,(ulong)番);
                int[]見込み=[0,300,-200];
                bool[]できる=[true,true,true];
                Assert.Equal(人工人間.決め方.選ぶ(見込み,できる,ref 甲,out _),人工人間.決め方.選ぶ(見込み,できる,ref 乙,out _));
            }
        }
        {
            // 選ばれる割合は、最高との差が「倍になる差」増えるごとに半分になる
            var 数=new int[2];
            const int 回数=200_000;
            for(var 番=0;番<回数;番++){
                乱数 くじ=new(2,99,(ulong)番);
                int[]見込み=[人工人間.決め方.倍になる差,0];
                bool[]できる=[true,true];
                数[人工人間.決め方.選ぶ(見込み,できる,ref くじ,out _)]++;
            }
            Assert.InRange(数[0]/(double)回数,2/3.0-0.005,2/3.0+0.005);
        }
        {
            // できない候補は選ばない。どれもできなければ -1
            for(var 番=0;番<1000;番++){
                乱数 くじ=new(3,99,(ulong)番);
                int[]見込み=[5000,0,0];
                bool[]できる=[false,true,true];
                Assert.NotEqual(0,人工人間.決め方.選ぶ(見込み,できる,ref くじ,out _));
            }
            乱数 最後=new(3,99,0);
            int[]何も=[1,2];
            bool[]できない=[false,false];
            Assert.Equal(-1,人工人間.決め方.選ぶ(何も,できない,ref 最後,out _));
        }
        {
            // 理由には、選んだ候補と、その見込みと最高が残る
            乱数 くじ=new(4,99,0);
            int[]見込み=[100,-100000];
            bool[]できる=[true,true];
            var 選んだ=人工人間.決め方.選ぶ(見込み,できる,ref くじ,out var 理由);
            Assert.Equal(0,選んだ);
            Assert.Equal(0,理由.選んだ);
            Assert.Equal(100,理由.見込み);
            Assert.Equal(100,理由.最高);
        }
    }

    [Fact]public void 選ぶ割合(){
        {
            // 倍になる差だけ見込みが低い候補は、半分の重さ。2 つなら 3 分の 1 と 3 分の 2
            ReadOnlySpan<int>見込み=[0,人工人間.決め方.倍になる差];
            ReadOnlySpan<bool>できる=[true,true];
            Assert.InRange(人工人間.決め方.選ぶ割合(見込み,できる,0),1/3.0-1e-6,1/3.0+1e-6);
            Assert.InRange(人工人間.決め方.選ぶ割合(見込み,できる,1),2/3.0-1e-6,2/3.0+1e-6);
        }
        {
            // できない候補は 0。残りの候補は 1
            ReadOnlySpan<int>見込み=[0,100];
            ReadOnlySpan<bool>できる=[true,false];
            Assert.Equal(0,人工人間.決め方.選ぶ割合(見込み,できる,1));
            Assert.Equal(1,人工人間.決め方.選ぶ割合(見込み,できる,0));
        }
        {
            // くじで選んだ割合と合う
            ReadOnlySpan<int>見込み=[0,300,-200];
            ReadOnlySpan<bool>できる=[true,true,true];
            var 当たり=0;
            for(var 番=0;番<20000;番++){
                乱数 くじ=new(9,1,(ulong)番);
                if(人工人間.決め方.選ぶ(見込み,できる,ref くじ,out _)==1){ 当たり++; }
            }
            Assert.InRange(当たり/20000.0,人工人間.決め方.選ぶ割合(見込み,できる,1)-0.02,人工人間.決め方.選ぶ割合(見込み,できる,1)+0.02);
        }
    }

    [Fact]public void 重さ(){
        {
            // 差が 0 なら最も重く、倍になる差で半分
            Assert.InRange(人工人間.決め方.重さ(人工人間.決め方.倍になる差),人工人間.決め方.重さ(0)/2-1,人工人間.決め方.重さ(0)/2+1);
        }
        {
            // 差が大きいほど軽く、0 にはならない
            Assert.True(人工人間.決め方.重さ(100)<人工人間.決め方.重さ(0));
            Assert.True(人工人間.決め方.重さ(1_000_000)>=1);
        }
    }
}
