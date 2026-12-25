using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace CSharpGameEngine.CodeAnalysis;

/// <summary>グラフの System と、ほかの System、シーン、構成とのつながりを決める。</summary>
internal static class BehaviorGraphWiring {
    /// <summary>
    /// 行動の部品を受け取る System を、同じフェーズのグラフの後に並べる。始めた行動が、同じティックに動くようにするため。
    /// グラフの前に動くと書いてある System は、そのままにする。
    /// </summary>
    internal static ImmutableArray<GameSystemResult>OrderActions(ImmutableArray<GameSystemResult>Systems){
        var Result=Systems.ToArray();
        foreach(var Graph in Systems.Where(static System=>GraphOf(System) is not null).OrderBy(static System=>System.ClassFullyQualifiedName,StringComparer.Ordinal)){
            HashSet<string>Actions=[.. GraphOf(Graph)!.Value.Components.Where(static Component=>Component.IsAction).Select(static Component=>Component.TypeFullyQualifiedName)];
            foreach(var Index in Enumerable.Range(0,Result.Length).OrderBy(Index=>Result[Index].ClassFullyQualifiedName,StringComparer.Ordinal)){
                var System=Result[Index];
                if(System.Phase!=Graph.Phase||System.Diagnostics.Length>0||GraphOf(System) is not null
                    ||!System.Methods.Any(Method=>Method.Role==GameSystemMethodRole.Dispatch&&Method.Components.Any(Component=>Actions.Contains(Component.TypeFullyQualifiedName)))
                    ||RunsBefore(Result,System.GlobalQualifiedName,Graph.GlobalQualifiedName)){ continue; }
                Result[Index]=System.With(System.Phase,System.RunsAfterSystemFullyQualifiedNames.Add(Graph.GlobalQualifiedName));
            }
        }
        return [.. Result];
    }

    /// <summary>シーンと <c>Spawn</c> で作る物に、グラフが使う部品がそろっているか。<c>Update</c> の引数は、作る物を決めないので見ない。</summary>
    internal static IEnumerable<Diagnostic>Check(ImmutableArray<GameSystemResult>Systems,IReadOnlyList<IReadOnlyList<string>>SceneShapes){
        var Graphs=Systems.Where(static System=>GraphOf(System) is not null).OrderBy(static System=>System.ClassFullyQualifiedName,StringComparer.Ordinal).ToArray();
        if(Graphs.Length==0){ yield break; }
        HashSet<string>[]Shapes=[
            .. Systems.Where(static System=>System.Diagnostics.Length==0).SelectMany(static System=>System.Methods).Where(static Method=>Method.Role==GameSystemMethodRole.SpawnOnly)
                .Select(static Method=>new HashSet<string>(Method.Components.Select(static Component=>Component.TypeFullyQualifiedName),StringComparer.Ordinal)),
            .. SceneShapes.Select(static Shape=>new HashSet<string>(Shape,StringComparer.Ordinal)),
        ];
        HashSet<string>Reported=new(StringComparer.Ordinal);
        foreach(var Shape in Shapes){
            GameSystemResult[]Mine=[.. Graphs.Where(Graph=>Shape.Contains(Graph.GlobalQualifiedName))];
            for(var Index=0;Index<Mine.Length;Index++){
                var Components=GraphOf(Mine[Index])!.Value.Components;
                var Missing=string.Join(", ",Components.Select(static Component=>Component.TypeFullyQualifiedName).Where(Name=>!Shape.Contains(Name)).Select(static Name=>"'"+Name.Replace("global::",string.Empty)+"'"));
                if(Missing.Length>0&&Reported.Add(Mine[Index].GlobalQualifiedName+Missing)){
                    yield return Diagnostic.Create(BehaviorGraphDiagnostics.MissingComponents,Mine[Index].DeclarationLocation,Mine[Index].ClassFullyQualifiedName,Missing);
                }
                foreach(var Other in Mine.Skip(Index+1)){
                    var Shared=Components.FirstOrDefault(Component=>Component.IsAction&&GraphOf(Other)!.Value.Components.Any(Second=>Second.IsAction&&Second.TypeFullyQualifiedName==Component.TypeFullyQualifiedName)).TypeFullyQualifiedName;
                    if(Shared is not null&&Reported.Add(Mine[Index].GlobalQualifiedName+Other.GlobalQualifiedName)){
                        yield return Diagnostic.Create(BehaviorGraphDiagnostics.SharedAction,Mine[Index].DeclarationLocation,Mine[Index].ClassFullyQualifiedName,Other.ClassFullyQualifiedName,Shared.Replace("global::",string.Empty));
                    }
                }
            }
        }
    }

    /// <summary>この構成の物を作った時に、無効から始める行動の部品。グラフが使わない行動も、だれも始めないので無効にする。グラフが無い構成では空。</summary>
    internal static ImmutableArray<int>StartsDisabled(GameSystemRegistry Registry,GameSystemArchetypeInfo Archetype){
        if(Registry.BehaviorActions.Count==0){ return []; }
        HashSet<string>Mine=new(Archetype.ComponentIndices.Select(Index=>Registry.ComponentsByIndex[Index].TypeFullyQualifiedName),StringComparer.Ordinal);
        return Registry.ValidSystems.Any(System=>GraphOf(System) is { }Method&&Method.Components.All(Component=>Mine.Contains(Component.TypeFullyQualifiedName)))
            ?[.. Archetype.ComponentIndices.Where(Index=>Registry.BehaviorActions.Contains(Registry.ComponentsByIndex[Index].TypeFullyQualifiedName)).OrderBy(static Index=>Index)]
            :[];
    }

    /// <summary>この構成にある行動のうち、どのグラフも使わないもの。</summary>
    internal static IEnumerable<int>Orphans(GameSystemRegistry Registry,GameSystemArchetypeInfo Archetype){
        HashSet<string>Used=new(Registry.ValidSystems.Select(GraphOf).Where(static Method=>Method is not null).Select(static Method=>Method!.Value.Components)
            .Where(Components=>Components.All(Component=>Archetype.ComponentIndices.Any(Index=>Registry.ComponentsByIndex[Index].TypeFullyQualifiedName==Component.TypeFullyQualifiedName)))
            .SelectMany(static Components=>Components.Where(static Component=>Component.IsAction).Select(static Component=>Component.TypeFullyQualifiedName)),StringComparer.Ordinal);
        return StartsDisabled(Registry,Archetype).Where(Index=>!Used.Contains(Registry.ComponentsByIndex[Index].TypeFullyQualifiedName));
    }

    /// <summary>グラフから作った System なら、そのメソッド。</summary>
    internal static GameSystemMethodModel?GraphOf(GameSystemResult System)=>
        System.Diagnostics.Length==0&&System.Methods.Length==1&&System.Methods[0].IsBehaviorGraph?System.Methods[0]:null;

    private static bool RunsBefore(GameSystemResult[]Systems,string First,string Last){
        List<int>[]Next=GameSystemExecutionOrder.SamePhaseDependents(Systems);
        Stack<int>Pending=[];
        HashSet<int>Seen=[];
        Pending.Push(Array.FindIndex(Systems,System=>System.GlobalQualifiedName==First));
        while(Pending.Count>0){
            var Current=Pending.Pop();
            if(Systems[Current].GlobalQualifiedName==Last){ return true; }
            if(!Seen.Add(Current)){ continue; }
            foreach(var Index in Next[Current]){ Pending.Push(Index); }
        }
        return false;
    }
}
