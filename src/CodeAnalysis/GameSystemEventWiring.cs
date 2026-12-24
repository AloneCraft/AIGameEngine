using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace CSharpGameEngine.CodeAnalysis;

/// <summary>
/// ADR-0077 stage 6：コンパイル全体にわたってイベント送信側と受信側を接続する。<c>[SystemPhase]</c>を
/// 記述していない受信側は、最後に送信したシステムのフェーズで実行される。同じフェーズでは各受信側を送信側の後に配置するため、
/// ゲーム側でどちらも指定する必要はない。受信側が送信側より前のフェーズにあるとイベントを取り逃す（イベントは1フレームのみ有効）ため、
/// エラーとなる（SYSGEN041）。送信側がない受信側は実行されず、警告となる（SYSGEN042）。
/// </summary>
internal static class GameSystemEventWiring {
    private static readonly string[]PhaseNames=["FrameInput","FixedSimulation","PhysicsSimulation","PostPhysics","Presentation"];

    internal static ImmutableArray<GameSystemResult>Apply(ImmutableArray<GameSystemResult>Systems,List<Diagnostic>Diagnostics){
        Dictionary<string,List<GameSystemResult>>Senders=new(StringComparer.Ordinal);
        foreach(var System in Systems){
            if(System.Diagnostics.Length>0){ continue; }
            foreach(var Method in System.Methods){
                foreach(var Written in Method.EventWrites){
                    if(!Senders.TryGetValue(Written.EventTypeFullyQualifiedName,out var List)){
                        List=[];
                        Senders.Add(Written.EventTypeFullyQualifiedName,List);
                    }

                    if(!List.Any(Existing=>Existing.GlobalQualifiedName==System.GlobalQualifiedName)){ List.Add(System); }
                }
            }
        }

        var BrokenGraph=Systems.Any(static System=>System.IsBrokenGraph);
        var Result=ImmutableArray.CreateBuilder<GameSystemResult>(Systems.Length);
        foreach(var System in Systems){
            var Received=System.Diagnostics.Length>0
                ?[]
                :System.Methods.SelectMany(static Method=>Method.EventReads).Select(static Read=>Read.EventTypeFullyQualifiedName).Distinct(StringComparer.Ordinal).ToList();
            if(Received.Count==0){
                Result.Add(System);
                continue;
            }

            var Phase=System.Phase;
            var After=System.RunsAfterSystemFullyQualifiedNames.ToBuilder();
            List<Diagnostic>Mine=[];
            foreach(var Event in Received){
                var Name=ExtractSimpleTypeName(Event);
                // グラフに間違いがあると送り手が消える。直す所はグラフなので、受け手には言わない。
                if(!Senders.ContainsKey(Event)&&Event.StartsWith(BehaviorGraphSymbols.StoppedPrefix,StringComparison.Ordinal)&&BrokenGraph){ continue; }
                if(!Senders.TryGetValue(Event,out var SenderList)||SenderList.All(Sender=>Sender.GlobalQualifiedName==System.GlobalQualifiedName)){
                    Diagnostics.Add(Diagnostic.Create(GameSystemDiagnostics.EventNeverSent,System.DeclarationLocation,System.ClassName,Name));
                    continue;
                }

                foreach(var Sender in SenderList){
                    if(Sender.GlobalQualifiedName==System.GlobalQualifiedName){ continue; }
                    if(!System.PhaseIsExplicit&&Sender.Phase>Phase){ Phase=Sender.Phase; }
                }
            }

            foreach(var Event in Received){
                if(!Senders.TryGetValue(Event,out var SenderList)){ continue; }
                foreach(var Sender in SenderList){
                    if(Sender.GlobalQualifiedName==System.GlobalQualifiedName){ continue; }
                    if(Sender.Phase>Phase){
                        Mine.Add(Diagnostic.Create(GameSystemDiagnostics.EventReceivedBeforeItIsSent,System.DeclarationLocation,
                            System.ClassName,ExtractSimpleTypeName(Event),PhaseName(Phase),Sender.ClassName,PhaseName(Sender.Phase)));
                    } else if(Sender.Phase==Phase&&!After.Contains(Sender.GlobalQualifiedName)){
                        After.Add(Sender.GlobalQualifiedName);
                    }
                }
            }

            Diagnostics.AddRange(Mine);
            Result.Add(Mine.Count>0?System.WithDiagnostics([.. Mine]):System.With(Phase,After.ToImmutable()));
        }

        return Result.ToImmutable();
    }

    private static string PhaseName(int Phase)=>Phase>=0&&Phase<PhaseNames.Length?PhaseNames[Phase]:Phase.ToString();

    /// <summary>名前空間を外した名前。<c>global::A.Stopped&lt;global::B.Run></c> は <c>Stopped&lt;Run></c> になる。</summary>
    private static string ExtractSimpleTypeName(string Fqn)=>
        System.Text.RegularExpressions.Regex.Replace(Fqn,@"(global::)?([\w@]+\.)*(?=[\w@])",string.Empty);
}
