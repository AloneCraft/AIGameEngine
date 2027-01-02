using System.Text;
using System.Text.Json.Nodes;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.UnrealImport.Particles;
/// <summary>粒子の素材の全部を、C# の計算に直して書く。</summary>
internal static class ParticleSystems{
    internal const string Folder="粒子",TableFile="粒の表.g.cs";
    /// <returns>描くのに使う材質と形の場所。</returns>
    internal static IReadOnlyCollection<string> Write(Source Source,IReadOnlyList<string> Packages){
        var Ready=Particles.Ready.Read(Path.Combine(Source.Game,"画面","UE"));
        var To=Path.Combine(Source.Game,"画面","変換",Folder);
        Directory.CreateDirectory(To);
        var Missing=new SortedDictionary<string,int>(StringComparer.Ordinal);
        var Looks=new Looks(Source);
        var Table=new StringBuilder("// tools/UnrealImport が作った。手で直さない。\nnamespace ").Append(Source.Root).Append(".変換;\nusing ").Append(Source.Root).Append(".UE;\ninternal static class 粒の表{\n    /// <summary>UE の場所から、計算する粒子へ。</summary>\n    internal static readonly Dictionary<string,Func<粒の組>> 全部=new(StringComparer.Ordinal){\n");
        var (Failed,Machines)=(0,0);
        long Letters=0;
        foreach(var Package in Packages){
            var File_=Source.File(Package,".niagara.json");
            var Name=Source.NameOf(Package);
            var Class="粒_"+Name[(Name.LastIndexOf('.')+1)..];
            try{
                var System_=new ParticleSystem(JsonNode.Parse(File.ReadAllText(File_))!,Class,Ready,Looks);
                var Text=System_.Write(Package,Source.Root+".変換.粒子");
                Letters+=Text.Length;
                var Path_=Path.Combine(To,Class+".g.cs");
                if(!File.Exists(Path_)||File.ReadAllText(Path_)!=Text){File.WriteAllText(Path_,Text);}
                Table.Append("        [\"").Append(Package).Append("\"]=static ()=>new 粒子.").Append(Class).Append("(),\n");
                foreach(var (Asset,Compute) in System_.Computes){UnrealImport.Source.Write(Source.AssetFile(Asset),Compute);}
                Machines+=System_.Computes.Count;
                foreach(var Item in System_.Missing){Missing[Item]=Missing.GetValueOrDefault(Item)+1;}
            }catch(Exception Error) when(Error is FormatException or InvalidOperationException or KeyNotFoundException){
                Failed++;
                Console.WriteLine($"{Package}：{Error.GetType().Name} {Error.Message} {Error.StackTrace?.Split('\n').FirstOrDefault(static Line=>Line.Contains("Particles",StringComparison.Ordinal))?.Trim()}");
            }
        }
        UnrealImport.Source.Write(Path.Combine(Source.Game,"画面","変換",TableFile),Table.Append("    };\n}\n").ToString());
        if(Machines>0){foreach(var Name in (string[])["粒子.hlsl","粒子の下ごしらえ.cgecompute"]){UnrealImport.Source.Write(Source.AssetFile("Assets/"+Name),GpuFile.Shared(Name));}}
        Console.WriteLine(T($"粒子 {Packages.Count} 個、失敗 {Failed} 個、{Letters/1024} KB、GPU で動かす放出元 {Machines} 個",$"Particle systems: {Packages.Count}, failed: {Failed}, {Letters/1024} KB, GPU emitters: {Machines}",$"Sistemas de partículas: {Packages.Count}, con error: {Failed}, {Letters/1024} KB, emisores en GPU: {Machines}",$"粒子 {Packages.Count} 个、失败 {Failed} 个、{Letters/1024} KB、GPU 发射器 {Machines} 个",$"파티클 {Packages.Count}개, 실패 {Failed}개, {Letters/1024} KB, GPU로 실행하는 이미터 {Machines}개"));
        foreach(var (Item,Count) in Missing.OrderByDescending(static Pair=>Pair.Value).Take(400)){Console.WriteLine($"  {Count,4} {Item}");}
        Console.WriteLine(T($"粒の計算が読む素材 {Looks.Supplies.Count} 個、書き出しが無い物：{string.Join(' ',Looks.Supplies.Lacking)}",$"Assets read by particle simulations: {Looks.Supplies.Count}, missing exports: {string.Join(' ',Looks.Supplies.Lacking)}",$"Recursos que leen las simulaciones de partículas: {Looks.Supplies.Count}, sin exportación: {string.Join(' ',Looks.Supplies.Lacking)}",$"粒子计算读取的资源 {Looks.Supplies.Count} 个，缺少导出的：{string.Join(' ',Looks.Supplies.Lacking)}",$"파티클 계산이 읽는 에셋 {Looks.Supplies.Count}개, 내보내기가 없는 것: {string.Join(' ',Looks.Supplies.Lacking)}"));
        return Looks.Used;
    }
}
