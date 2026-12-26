using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace CSharpGameEngine.CodeAnalysis;

/// <summary>並列にしてよいメソッドを、構成 1 つに対して動かす処理。</summary>
internal readonly struct GameSystemStep(int System,GameSystemMethodModel Method,GameSystemArchetypeInfo Archetype) {
    internal readonly int System=System;
    internal readonly GameSystemMethodModel Method=Method;
    internal readonly GameSystemArchetypeInfo Archetype=Archetype;
}

/// <summary>順番に動かす区切り 1 つ。<see cref="Steps"/> があれば同時に動かしてよい組、空なら 1 本で動かすメソッド。</summary>
internal readonly struct GameSystemBlock(int System,GameSystemMethodModel Method,ImmutableArray<GameSystemStep>Steps) {
    internal readonly int System=System;
    internal readonly GameSystemMethodModel Method=Method;
    internal readonly ImmutableArray<GameSystemStep>Steps=Steps;
}

/// <summary>
/// 読み書きする部品から、どの処理が前の処理を待つかを求め、待たなくてよいものを同じ組にまとめる。
/// どちらが先かは <see cref="GameSystemExecutionOrder"/> の並びのまま変えない。変えるのは、待つ必要があるかどうかだけ。
/// 1 本で動かすメソッドは何に触れるか分からないので、組はそれをまたがない。
/// </summary>
internal static class GameSystemBatchPlanner {
    /// <param name="Systems">同じフェーズのシステム。実行する順に並べて渡す。</param>
    internal static List<GameSystemBlock>Plan(IReadOnlyList<GameSystemResult>Systems,GameSystemRegistry Registry){
        var Components=ComponentIndices(Registry);
        List<int>[]Dependents=GameSystemExecutionOrder.SamePhaseDependents(Systems);
        List<GameSystemBlock>Blocks=[];
        List<GameSystemStep>Segment=[];
        for(var Index=0;Index<Systems.Count;Index++){
            foreach(GameSystemMethodModel Method in Systems[Index].Methods){
                if(Method.Role!=GameSystemMethodRole.Dispatch){ continue; }
                if(Method.IsParallel){
                    Segment.AddRange(Matching(Method,Registry,Components).Select(Archetype=>new GameSystemStep(Index,Method,Archetype)));
                    continue;
                }
                // 当てはまる構成がなければ何も動かないので、組を分けない。
                if(Method.EventReads.Length==0&&Method.Components.Length>0&&!Matching(Method,Registry,Components).Any()){ continue; }
                AddWaves(Segment,Dependents,Blocks);
                Blocks.Add(new(Index,Method,[]));
            }
        }
        AddWaves(Segment,Dependents,Blocks);
        return Blocks;
    }

    /// <summary>
    /// 同じ部品を読み書きするのに、順番が指定されていないシステム。名前順で動くので、改名すると結果が変わりうる。
    /// 相手の多いシステムから 1 件ずつにまとめ、同じ組を 2 回は出さない。
    /// </summary>
    internal static IEnumerable<Diagnostic>UnorderedConflicts(GameSystemRegistry Registry){
        var Components=ComponentIndices(Registry);
        foreach(var Phase in Registry.ValidSystems.Where(static System=>System.StartupOrder is null).GroupBy(static System=>System.Phase)){
            GameSystemResult[]Systems=[.. Phase];
            List<int>[]Dependents=GameSystemExecutionOrder.SamePhaseDependents(Systems);
            GameSystemStep[][]Steps=[.. Systems.Select((System,Index)=>System.Methods
                .Where(static Method=>Method.Role==GameSystemMethodRole.Dispatch)
                .SelectMany(Method=>Matching(Method,Registry,Components).Select(Archetype=>new GameSystemStep(Index,Method,Archetype))).ToArray())];
            List<(int First,int Second,string Shared)>Pairs=[];
            for(var First=0;First<Systems.Length;First++){
                bool[]Ordered=Reachable(First,Dependents);
                for(var Second=First+1;Second<Systems.Length;Second++){
                    // 画面の値を集める System は、前後の順をたどる時にだけ使う。描く前に集める物だけは、同じ部品を書く System より後に動くべきなので残す。
                    if(Ordered[Second]||UiBindingEmitter.IsOrderFree(Systems[First])||UiBindingEmitter.IsOrderFree(Systems[Second])){ continue; }
                    // 同じ順に並んでいるので、後のものから前のものへの辺はない。
                    var Shared=Steps[First].SelectMany(Left=>Steps[Second].Select(Right=>SharedWrite(Left,Right))).FirstOrDefault(static Name=>Name is not null);
                    if(Shared is null){ continue; }
                    Pairs.Add((First,Second,Shared.Replace("global::",string.Empty)));
                }
            }
            while(Pairs.Count>0){
                var Subject=Enumerable.Range(0,Systems.Length)
                    .OrderBy(System=>UiBindingEmitter.IsMade(Systems[System])||!Pairs.Any(Pair=>Pair.First==System||Pair.Second==System))
                    .ThenByDescending(System=>Pairs.Count(Pair=>Pair.First==System||Pair.Second==System)).ThenByDescending(static System=>System).First();
                var Others=Pairs.Where(Pair=>Pair.First==Subject||Pair.Second==Subject).Select(Pair=>Pair.Second==Subject
                    ?$"after '{Systems[Pair.First].ClassFullyQualifiedName}' ('{Pair.Shared}'{Hint(Systems[Pair.First])})"
                    :$"before '{Systems[Pair.Second].ClassFullyQualifiedName}' ('{Pair.Shared}'{Hint(Systems[Pair.Second])})");
                yield return Diagnostic.Create(GameSystemDiagnostics.SystemOrderIsNotDeclared,Systems[Subject].DeclarationLocation,
                    Systems[Subject].ClassFullyQualifiedName,string.Join(", ",Others));
                Pairs.RemoveAll(Pair=>Pair.First==Subject||Pair.Second==Subject);
            }
        }
    }

    /// <summary>作った System の名前は、ゲームの属性に書いても、生成器が読む時にはまだ無い。代わりに書ける名前を案内する。</summary>
    private static string Hint(GameSystemResult Other){
        if(!UiBindingEmitter.IsMade(Other)){ return string.Empty; }
        return "; generated, so declare RunsBefore(typeof(CSharpGameEngine.Runtime.Windows.UiScreenGather)) instead";
    }

    /// <summary>それぞれの処理を、待つ相手の次の組へ入れる。相手がなければ最初の組へ入れる。</summary>
    private static void AddWaves(List<GameSystemStep>Segment,List<int>[]Dependents,List<GameSystemBlock>Blocks){
        if(Segment.Count==0){ return; }
        Dictionary<int,bool[]>ReachableBySystem=[];
        foreach(var System in Segment.Select(static Step=>Step.System).Distinct()){ ReachableBySystem[System]=Reachable(System,Dependents); }
        List<List<GameSystemStep>>Waves=[];
        int[]WaveOf=new int[Segment.Count];
        for(var Index=0;Index<Segment.Count;Index++){
            GameSystemStep Step=Segment[Index];
            for(var Before=0;Before<Index;Before++){
                GameSystemStep Earlier=Segment[Before];
                if(Earlier.System!=Step.System&&ReachableBySystem[Earlier.System][Step.System]||SharedWrite(Earlier,Step) is not null){
                    WaveOf[Index]=Math.Max(WaveOf[Index],WaveOf[Before]+1);
                }else if(SendsSameEvent(Earlier,Step)){
                    // 同じ組の中では、並んでいる順にイベントをつなぐ。前の組へ追い越すことだけを防ぐ。
                    WaveOf[Index]=Math.Max(WaveOf[Index],WaveOf[Before]);
                }
            }
            while(Waves.Count<=WaveOf[Index]){ Waves.Add([]); }
            Waves[WaveOf[Index]].Add(Step);
        }
        foreach(List<GameSystemStep>Wave in Waves){ Blocks.Add(new(Wave[0].System,Wave[0].Method,[.. Wave])); }
        Segment.Clear();
    }

    /// <summary>両方が触れ、少なくとも片方が書く部品。ほかの Entity から読む部品は、どの構成にあるか分からないので、構成によらず比べる。</summary>
    private static string?SharedWrite(GameSystemStep Left,GameSystemStep Right){
        if(Left.Archetype.Name==Right.Archetype.Name){
            foreach(GameSystemComponentParameterModel First in Left.Method.Components){
                foreach(GameSystemComponentParameterModel Second in Right.Method.Components){
                    if(First.TypeFullyQualifiedName==Second.TypeFullyQualifiedName&&!(First.IsReadOnly&&Second.IsReadOnly)){ return First.TypeFullyQualifiedName; }
                    // 行動の有効と無効は、1 つの物につき同じ場所に書く。別の行動でも、2 つのグラフが同時に書くと片方が消える。
                    if(First.IsAction&&Second.IsAction){ return Second.TypeFullyQualifiedName; }
                }
            }
        }
        return WrittenElsewhere(Left.Method,Right.Method)??WrittenElsewhere(Right.Method,Left.Method);
    }

    private static string?WrittenElsewhere(GameSystemMethodModel Reader,GameSystemMethodModel Writer){
        if(Reader.Relations.Length==0&&Reader.Lookups.Length==0){ return null; }
        return Writer.Components.Where(static Component=>!Component.IsReadOnly).Select(static Component=>Component.TypeFullyQualifiedName)
            .FirstOrDefault(Name=>Reader.Lookups.Contains(Name)||Reader.Relations.Length>0&&Name==GameSystemAnalyzer.ParentComponentFullyQualifiedName
                ||Reader.Relations.Any(Relation=>Relation.ComponentTypeFullyQualifiedName==Name));
    }

    private static bool SendsSameEvent(GameSystemStep Left,GameSystemStep Right)=>
        Left.Method.EventWrites.Any(First=>Right.Method.EventWrites.Any(Second=>First.EventTypeFullyQualifiedName==Second.EventTypeFullyQualifiedName));

    private static bool[]Reachable(int Start,List<int>[]Dependents){
        bool[]Found=new bool[Dependents.Length];
        Stack<int>Pending=new(Dependents[Start]);
        while(Pending.Count>0){
            var Current=Pending.Pop();
            if(Found[Current]){ continue; }
            Found[Current]=true;
            foreach(var Next in Dependents[Current]){ Pending.Push(Next); }
        }
        return Found;
    }

    private static Dictionary<string,int>ComponentIndices(GameSystemRegistry Registry)=>
        Registry.ComponentsByIndex.ToDictionary(static Component=>Component.TypeFullyQualifiedName,static Component=>Component.Index,StringComparer.Ordinal);

    private static IEnumerable<GameSystemArchetypeInfo>Matching(GameSystemMethodModel Method,GameSystemRegistry Registry,Dictionary<string,int>Components){
        // 部品を受け取らないメソッドは、1 回だけ、またはイベントごとに呼ぶ。
        if(Method.Components.Length==0){ return []; }
        var Mask=ComponentMask.Build(Method.Components.Select(Component=>Components[Component.TypeFullyQualifiedName]),Registry.MaskWordCount);
        return Registry.Archetypes.Where(Archetype=>ComponentMask.Contains(Archetype.Mask,Mask));
    }
}
