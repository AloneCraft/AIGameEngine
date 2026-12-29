using System.Text;
using CSharpGameEngine.Ui;
namespace CSharpGameEngine.Tests;
/// <summary>値の出どころ。勝つ値は、重ねた結果と同じになる。</summary>
public class UiLookExplainSpec{
    private const UiStates Every=(UiStates)255;
    private static UiLookTarget Item(string Name)=>UiLookTarget.Of(Samples.Screen(Samples.Text("メニュー.cgeui")).Find(Name)!);
    private static UiLook Read(string Own,string Base=""){
        var Problems=new UiProblems();
        var Look=UiLook.Read(Encoding.UTF8.GetBytes(Own),"自分.cgeuitheme",_=>Encoding.UTF8.GetBytes(Base),Problems);
        Assert.False(Problems.HasErrors,string.Join("\n",Problems.Items));
        return Look!;
    }

    [Fact,Trait("Category","Unit")]
    public void 重ねる順の表のとおりに弱い順で全部並び勝つ値が同じになる(){
        var Target=Item("上書き保存");
        for(var Count=1;Count<=UiLookSpec.WeakToStrong.Length;Count++){
            var Look=UiLookSpec.Ranked(Count,new(Count));
            var Listed=Look.Explain(Target,Every,"size");
            Assert.Equal(Enumerable.Range(1,Count).Select(static Rank=>Rank.ToString()),Listed.Select(static Item=>Item.Value));
            Assert.Equal(Look.Resolve(Target,Every)["size"]!.Json.ToJson(),Listed.Single(static Item=>Item.Wins).Value);
        }
    }

    [Fact,Trait("Category","Unit")]
    public void Explain(){
        {
            //土台の値は、上書きされても負けた値として残り、ファイルと行が分かる
            var Look=Read("{\"schema\":\"cge-ui-theme/2\",\"base\":\"Assets/土台.cgeuitheme\",\"rules\":{\"item\":{\"size\":20}}}","{\"schema\":\"cge-ui-theme/2\",\"rules\":{\n\"item\":{\n\"size\":10}}}");
            var Listed=Look.Explain(Item("設定"),UiStates.None,"size");
            Assert.Equal([("10","Assets/土台.cgeuitheme",3,false),("20","自分.cgeuitheme",1,true)],Listed.Select(static Item=>(Item.Value,Item.Location.FilePath!,Item.Location.Line,Item.Wins)));
        }
        {
            //部品に書いた字の値は中の部品の出どころにも出て、直接書いた値が勝つ
            var Look=Read("""{"schema":"cge-ui-theme/2","rules":{"item":{"size":10,"label":{"size":20}}}}""");
            var Listed=Look.Explain(Item("設定"),UiStates.None,"label.size");
            Assert.Equal([("10",false),("20",true)],Listed.Select(static Item=>(Item.Value,Item.Wins)));
        }
        {
            //状態の差は、ふだんの値の後に並ぶ
            var Look=Read("""{"schema":"cge-ui-theme/2","rules":{"item":{"size":10},"item:selected":{"size":12}}}""");
            Assert.Equal([UiExplained.Usual,UiExplained.State],Look.Explain(Item("設定"),UiStates.Selected,"size").Select(static Item=>Item.Step));
        }
        {
            //時間割は、状態の差の後に重なる物として並ぶ
            var Look=Read("""{"schema":"cge-ui-theme/2","rules":{"item":{"color":"#FFFFFF"}},"clips":{"赤":{"on":"item:selected","length":0.1,"tracks":[{"property":"color","keys":[[0,"#FF0000"],[0.1,null]]}]}}}""");
            var Listed=Look.Explain(Item("設定"),UiStates.None,"color");
            Assert.Equal([(UiExplained.Usual,true),(UiExplained.Clip,false)],Listed.Select(static Item=>(Item.Step,Item.Wins)));
        }
    }

    [Fact,Trait("Category","Unit")]
    public void ExplainScene(){
        //開いたメニューの views の差は、scene の値の後に並んで勝つ
        var Look=Read("""{"schema":"cge-ui-theme/2","rules":{},"scene":{"帯":{"fill":"#000000","points":[[0,0],[10,0],[0,10]]}},"views":{"設定":{"帯":{"fill":"#FF0000"}}}}""");
        Assert.Equal([(UiExplained.Usual,"\"#000000\"",false),(UiExplained.View,"\"#FF0000\"",true)],Look.ExplainScene("設定","帯","fill").Select(static Item=>(Item.Step,Item.Value,Item.Wins)));
        Assert.Equal([(UiExplained.Usual,true)],Look.ExplainScene("別","帯","fill").Select(static Item=>(Item.Step,Item.Wins)));
    }
}
