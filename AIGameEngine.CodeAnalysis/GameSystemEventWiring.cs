using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
namespace AIGameEngine.CodeAnalysis;
/// <summary>
/// ADR-0077 stage 6：コンパイル全体にわたってイベント送信側と受信側を接続する。<c>[SystemPhase]</c>を
/// 記述していない受信側は、最後に送信したシステムのフェーズで実行される。同じフェーズでは各受信側を送信側の後に配置するため、
/// ゲーム側でどちらも指定する必要はない。受信側が送信側より前のフェーズにあるとイベントを取り逃す（イベントは1フレームのみ有効）ため、
/// エラーとなる（SYSGEN041）。送信側がない受信側は実行されず、警告となる（SYSGEN042）。
/// </summary>
internal static class GameSystemEventWiring{
    private static readonly string[]PhaseNames=["FrameInput","FixedSimulation","PhysicsSimulation","PostPhysics","Presentation"];
    internal static ImmutableArray<GameSystemResult>Apply(ImmutableArray<GameSystemResult>Systems,List<Diagnostic>Diagnostics){
        Dictionary<string,List<GameSystemResult>>Senders=new(StringComparer.Ordinal);
        foreach(var System in Systems){
            if(System.Diagnostics.Length>0){continue;}
            foreach(var Method in System.Methods){
                foreach(var Written in Method.EventWrites){
                    if(!Senders.TryGetValue(Written.EventTypeFullyQualifiedName,out var List)){
                        List=[];
                        Senders.Add(Written.EventTypeFullyQualifiedName,List);
                    }
                    if(!List.Any(Existing=>Existing.GlobalQualifiedName==System.GlobalQualifiedName)){List.Add(System);}
                }
            }
        }
        var Result=ImmutableArray.CreateBuilder<GameSystemResult>(Systems.Length);
        foreach(var System in Systems){
            List<string>Received;
            if(System.Diagnostics.Length>0){
                Received=[];
            }else{
                Received=System.Methods.SelectMany(static Method=>Method.EventReads).Select(static Read=>Read.EventTypeFullyQualifiedName).Distinct(StringComparer.Ordinal).ToList();
            }
            if(Received.Count==0){
                Result.Add(System);
                continue;
            }
            var Phase=System.Phase;
            var After=System.RunsAfterSystemFullyQualifiedNames.ToBuilder();
            List<Diagnostic>Mine=[];
            foreach(var Event in Received){
                var Name=ExtractSimpleTypeName(Event);
                if(!Senders.TryGetValue(Event,out var SenderList)||SenderList.All(Sender=>Sender.GlobalQualifiedName==System.GlobalQualifiedName)){
                    Diagnostics.Add(Diagnostic.Create(GameSystemDiagnostics.EventNeverSent,System.DeclarationLocation,System.ClassName,Name));
                    continue;
                }
                foreach(var Sender in SenderList){
                    if(Sender.GlobalQualifiedName==System.GlobalQualifiedName){continue;}
                    if(!System.PhaseIsExplicit&&Sender.Phase>Phase){Phase=Sender.Phase;}
                }
            }
            foreach(var Event in Received){
                if(!Senders.TryGetValue(Event,out var SenderList)){continue;}
                foreach(var Sender in SenderList){
                    if(Sender.GlobalQualifiedName==System.GlobalQualifiedName){continue;}
                    if(Sender.Phase>Phase){
                        Mine.Add(Diagnostic.Create(GameSystemDiagnostics.EventReceivedBeforeItIsSent,System.DeclarationLocation,
                            System.ClassName,ExtractSimpleTypeName(Event),PhaseName(Phase),Sender.ClassName,PhaseName(Sender.Phase)));
                    }else if(Sender.Phase==Phase&&!After.Contains(Sender.GlobalQualifiedName)){
                        After.Add(Sender.GlobalQualifiedName);
                    }
                }
            }
            Diagnostics.AddRange(Mine);
            GameSystemResult 選んだ値;
            if(Mine.Count>0){
                選んだ値=System.WithDiagnostics([.. Mine]);
            }else{
                選んだ値=System.With(Phase,After.ToImmutable());
            }
            Result.Add(選んだ値);
        }
        return Result.ToImmutable();
    }
    private static string PhaseName(int Phase){
        if(Phase>=0&&Phase<PhaseNames.Length){
            return PhaseNames[Phase];
        }else{
            return Phase.ToString();
        }
    }
    private static string ExtractSimpleTypeName(string Fqn){
        var Dot=Fqn.LastIndexOf('.');
        if(Dot<0){
            return Fqn;
        }else{
            return Fqn.Substring(Dot+1);
        }
    }
}
