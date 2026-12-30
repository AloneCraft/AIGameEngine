using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Target=AIGameEngine.Authoring.ComponentForms;

namespace AIGameEngine.Authoring.Tests;

/// <summary>Studio の写しが実行側の部品のソースと一致することを確かめる。部品を変えたら写しも直す。</summary>
public sealed class ComponentForms{
    [Fact,Trait("Category","Unit")]public void LocomotionSlots(){
        {
            //クリップ欄が実行側の Locomotion の文字列メンバーと同じ名前・順序である
            var Body=StructBody("src/Engine/Runtime.Core/Animation/AnimationComponents.cs","public struct Locomotion()");
            var Members=Regex.Matches(Body,@"public string (\w+)="""";").Select(Match=>Match.Groups[1].Value).ToArray();
            Assert.Equal(20,Members.Length);
            Assert.Equal(Members,Target.LocomotionSlots.Select(Slot=>Slot.Member));
        }
        {
            //方向のない欄だけを必須にする
            Assert.Equal(new[]{"Idle","Walk","Jog","Jump","Fall","Land"},Target.LocomotionSlots.Where(Slot=>Slot.Required).Select(Slot=>Slot.Member));
        }
    }

    [Fact,Trait("Category","Unit")]public void ParticleFields(){
        {
            //項目と既定値が実行側の ParticleBurst と一致する
            var Body=StructBody("src/Engine/Runtime.Core/Windows/ParticleBurst.cs","public struct ParticleBurst()");
            var Source=Regex.Matches(Body,@"public (\w+) (\w+)=([^;]+);").ToDictionary(Match=>Match.Groups[2].Value,Match=>DefaultText(Match.Groups[3].Value));
            Assert.Equal(Source.Keys.Order(),Target.ParticleFields.Select(Field=>Field.Member).Order());
            foreach(var Field in Target.ParticleFields){
                Assert.True(Source[Field.Member]==Field.Default,Field.Member+" の既定値が実行側と異なります。 "+Source[Field.Member]);
            }
        }
        {
            //個数の上限が実行側の上限と一致する
            Assert.Equal(AIGameEngine.Runtime.Windows.ParticleSimulation.MaxCount,Target.ParticleFields.Single(Field=>Field.Member=="Count").Maximum);
        }
    }

    [Fact,Trait("Category","Unit")]public void PrimitiveShapes(){
        {
            //形状の一覧が実行側の PrimitiveType と同じ名前・順序である
            var Body=StructBody("src/Engine/Runtime.Core/Windows/PrimitiveType.cs","public enum PrimitiveType");
            var Names=Regex.Matches(Body,@"^\s*(\w+),?\s*$",RegexOptions.Multiline).Select(Match=>Match.Groups[1].Value);
            Assert.Equal(Names,Target.PrimitiveShapes);
        }
    }

    private static string DefaultText(string Expression){
        Expression=Expression.Trim();
        if(Expression=="string.Empty"){return "";}
        if(Expression=="LogicalScalar.Zero"){return "0";}
        if(Expression=="LogicalScalar.One"){return "1";}
        var Single=Regex.Match(Expression,@"^LogicalScalar\.FromSingle\(([0-9.]+)f\)$");
        if(Single.Success){return Single.Groups[1].Value;}
        var Invariant=Regex.Match(Expression,@"^LogicalScalar\.ParseInvariant\(""([0-9.]+)""\)$");
        if(Invariant.Success){return Invariant.Groups[1].Value;}
        var Enum=Regex.Match(Expression,@"^PrimitiveType\.(\w+)$");
        if(Enum.Success){return Enum.Groups[1].Value;}
        var Number=Regex.Match(Expression,@"^(\d+)u?$");
        if(Number.Success){return Number.Groups[1].Value;}
        throw new InvalidDataException("既定値の式を読めません。試験を更新してください: "+Expression);
    }

    /// <summary>宣言の直後の波括弧から、対応する閉じ括弧までを返す。</summary>
    private static string StructBody(string Relative,string Declaration){
        var Text=File.ReadAllText(Path.Combine(RepositoryRoot(),Relative));
        var Start=Text.IndexOf(Declaration,StringComparison.Ordinal);
        Assert.True(Start>=0,Relative+" に "+Declaration+" がありません。");
        var Open=Text.IndexOf('{',Start);
        var Depth=0;
        for(var Index=Open;Index<Text.Length;Index++){
            if(Text[Index]=='{'){
                Depth++;
            }else if(Text[Index]=='}'){
                Depth--;
                if(Depth==0){return Text[(Open+1)..Index];}
            }
        }
        throw new InvalidDataException(Relative+" の波括弧が閉じていません。");
    }

    internal static string RepositoryRoot([CallerFilePath] string Here=""){
        var Directory=new DirectoryInfo(Path.GetDirectoryName(Here)!);
        while(Directory!=null&&!File.Exists(Path.Combine(Directory.FullName,"AIGameEngine.slnx"))){Directory=Directory.Parent;}
        return Directory?.FullName??throw new DirectoryNotFoundException("AIGameEngine.slnx が見つかりません。");
    }
}
