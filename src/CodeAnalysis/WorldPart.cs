namespace CSharpGameEngine.CodeAnalysis;

/// <summary>
/// 構成の数だけ増えるメソッドを、<c>World</c> の入れ子の型に分けて置く。
/// コンパイラーは型ごとに並べて処理し、1 つの型の中は順番に処理する。全部を <c>World</c> に置くと、書き出しの時間のほとんどが、この型の順番待ちになる。
/// 置くメソッドは静的で、<c>World</c> を <c>ref</c> の引数で受け取る。インスタンスのメソッドと呼び出しの重さは変わらない。
/// </summary>
internal static class WorldPart {
    /// <summary>1 つの型に入れる構成の数。</summary>
    private const int ArchetypesPerPart=16;
    /// <param name="Name">型の名前の、番号より前。</param>
    /// <param name="Index"><see cref="GameSystemRegistry.Archetypes"/> の番号。</param>
    internal static string Of(string Name,int Index)=>Name+Index/ArchetypesPerPart;
    internal static List<string>Build(string Name,GameSystemRegistry Registry,Func<GameSystemArchetypeInfo,IEnumerable<string>>Methods){
        List<string>Lines=[];
        for(var Start=0;Start<Registry.Archetypes.Length;Start+=ArchetypesPerPart){
            Lines.Add($"    private static class {Of(Name,Start)} {{");
            foreach(var Archetype in Registry.Archetypes.Skip(Start).Take(ArchetypesPerPart)){ Lines.AddRange(Methods(Archetype)); }
            Lines.Add("    }");
        }
        return Lines;
    }
}
