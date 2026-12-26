using Microsoft.CodeAnalysis;

namespace CSharpGameEngine.CodeAnalysis;

/// <summary>Behavior Graph の書き方が決まりから外れた時の知らせ。</summary>
internal static class BehaviorGraphDiagnostics {
    private const string Category="CSharpGameEngine.Behaviour";

    internal static readonly DiagnosticDescriptor Shape=new("BEHAVIOR001","A behavior graph must be a plain partial struct",
        "'{0}' cannot be a behavior graph: {1}. Declare it as 'public partial struct {0}:IBehaviorGraph' directly in a namespace.",Category,DiagnosticSeverity.Error,isEnabledByDefault:true);
    internal static readonly DiagnosticDescriptor Declaration=new("BEHAVIOR002","A behavior node is not written the way a graph can read",
        "Behavior node '{0}': {1}",Category,DiagnosticSeverity.Error,isEnabledByDefault:true);
    internal static readonly DiagnosticDescriptor Link=new("BEHAVIOR003","A behavior node is connected more than once",
        "{0}",Category,DiagnosticSeverity.Error,isEnabledByDefault:true);
    internal static readonly DiagnosticDescriptor Expression=new("BEHAVIOR004","An expression in a behavior graph reads or does something it cannot",
        "'{0}' cannot be used in a behavior graph: {1}. Use fields of the components from Read and Write, constants, comparisons, arithmetic, and Exists.",Category,DiagnosticSeverity.Error,isEnabledByDefault:true);
    internal static readonly DiagnosticDescriptor Argument=new("BEHAVIOR005","A setting of a behavior node has no meaning",
        "Behavior node '{0}': {1}",Category,DiagnosticSeverity.Error,isEnabledByDefault:true);
    internal static readonly DiagnosticDescriptor SameAction=new("BEHAVIOR006","A Parallel node does the same action twice at once",
        "Behavior node '{0}' would do the action '{1}' in two children at once, but an entity has only one '{1}'. Use another action in one of them.",Category,DiagnosticSeverity.Error,isEnabledByDefault:true);
    internal static readonly DiagnosticDescriptor Recursion=new("BEHAVIOR007","A behavior graph calls itself",
        "The behavior graph '{0}' calls itself through 'Graph<{1}>()', so it would never end. Use Repeat to do something again.",Category,DiagnosticSeverity.Error,isEnabledByDefault:true);
    internal static readonly DiagnosticDescriptor Phase=new("BEHAVIOR008","A behavior graph runs in a phase without a fixed time step",
        "The behavior graph '{0}' counts time in ticks, so it cannot run in {1}. Use FixedSimulation, PhysicsSimulation, or PostPhysics.",Category,DiagnosticSeverity.Error,isEnabledByDefault:true);
    internal static readonly DiagnosticDescriptor Unconnected=new("BEHAVIOR009","A behavior node is not connected",
        "Behavior node '{0}' is not connected to 'Root', so it never runs",Category,DiagnosticSeverity.Warning,isEnabledByDefault:true);
    internal static readonly DiagnosticDescriptor MissingComponents=new("BEHAVIOR010","An entity with a behavior graph lacks components the graph uses",
        "A scene or a Spawn method makes an entity with the behavior graph '{0}' but without {1}, so the graph would never run. Add the components to the entity.",Category,DiagnosticSeverity.Error,isEnabledByDefault:true);
    internal static readonly DiagnosticDescriptor SharedAction=new("BEHAVIOR011","Two behavior graphs on one entity use the same action",
        "A scene or a Spawn method makes an entity with the behavior graphs '{0}' and '{1}', and both use the action '{2}'. Use the action in only one of them.",Category,DiagnosticSeverity.Error,isEnabledByDefault:true);
    internal static readonly DiagnosticDescriptor FormerName=new("BEHAVIOR012","A former name does not lead to one behavior node",
        "The former name on '{0}' cannot be used: {1}. A saved name must lead to exactly one node.",Category,DiagnosticSeverity.Error,isEnabledByDefault:true);
}
