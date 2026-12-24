using CSharpGameEngine.Entities;
using CSharpGameEngine.Recipes;
using CSharpGameEngine.Runtime.Windows;
namespace EffectRecipeProbe;
/// <summary>焼いた素材を使う物。名前で、出す物を選ぶ。</summary>
public struct ProbePart() {
    public string Name="";
}
public struct ProbeRuntime:IRuntimeComponent<ProbePart> {
    public bool Done;
}
/// <summary>
/// 環境変数 <c>EFFECT_RECIPE</c> の語を、すべて行う。<c>rock</c>、<c>flag</c>、<c>smoke</c> は、その物を出す。
/// <c>@1.5</c> は、旗を 1.5 秒の形で止める。<c>#5</c> は、煙の 5 番のコマを見せる。書かなかったときは、全部を出す。
/// </summary>
internal static class ProbeMode {
    private static readonly string[]Words=(Environment.GetEnvironmentVariable("EFFECT_RECIPE")??"rock flag smoke @1.5 #5").Split(' ');
    internal static bool Has(string Word)=>Words.Contains(Word);
    internal static float Number(char Mark)=>Words.Where(Word=>Word.StartsWith(Mark)).Select(static Word=>float.Parse(Word.AsSpan(1),System.Globalization.CultureInfo.InvariantCulture)).FirstOrDefault();
}
internal struct ProbeChoice:ISystem {
    public void Update(Entity Entity,in ProbePart Part,ref ProbeRuntime Runtime,ref State State){
        if(Runtime.Done){ return; }
        Runtime.Done=true;
        if(!ProbeMode.Has(Part.Name)){ State.World.DestroyDeferred(Entity,ref State); }
    }
}
internal struct ProbeFlag:ISystem {
    public void Update(ref ShapeMotion Motion,in ProbePart Part)=>Motion.Start=ProbeMode.Number('@');
}
internal struct ProbeSmoke:ISystem {
    public void Update(ref Sprite Sprite,in ProbePart Part)=>Sprite.First=(int)ProbeMode.Number('#');
}
