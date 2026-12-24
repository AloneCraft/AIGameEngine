using Microsoft.CodeAnalysis;

namespace CSharpGameEngine.CodeAnalysis;

/// <summary>
/// GameSystemGeneratorが発行する診断の定義。診断IDは<c>SYSGEN###</c>(3桁ゼロ埋め)、カテゴリは
/// <c>CSharpGameEngine.Entities.CodeGen</c>。ルートのTreatWarningsAsErrors=trueによりSeverityに
/// 関わらずビルドは失敗するため、意図を明確にする目的ですべてErrorとして宣言する(既存規約)。
/// ADR-0033の全面移行に伴い、属性ベースだった旧SYSGEN001〜020は破棄し、構造的推論ベースの
/// 新しい規則へ全面的に振り直した。
/// </summary>
internal static class GameSystemDiagnostics {
    private const string Category="CSharpGameEngine.Entities.CodeGen";

    internal static readonly DiagnosticDescriptor SystemMustBeStruct=new(
        id:"SYSGEN001",
        title:"ISystem implementor must be a struct",
        messageFormat:"'{0}' implements ISystem but is not declared 'struct'",
        category:Category,
        defaultSeverity:DiagnosticSeverity.Error,
        isEnabledByDefault:true);

    internal static readonly DiagnosticDescriptor SystemMustNotBeGeneric=new(
        id:"SYSGEN002",
        title:"ISystem struct must not be generic",
        messageFormat:"'{0}' implements ISystem but declares type parameters, which is not supported",
        category:Category,
        defaultSeverity:DiagnosticSeverity.Error,
        isEnabledByDefault:true);

    internal static readonly DiagnosticDescriptor SystemMustNotBeNested=new(
        id:"SYSGEN003",
        title:"ISystem struct must not be nested",
        messageFormat:"'{0}' implements ISystem but is nested inside another type, which is not supported",
        category:Category,
        defaultSeverity:DiagnosticSeverity.Error,
        isEnabledByDefault:true);

    internal static readonly DiagnosticDescriptor MethodMustBeInstance=new(
        id:"SYSGEN004",
        title:"Update/Spawn method must be an instance method",
        messageFormat:"Method '{0}' is declared 'static'; Update/Spawn methods must be instance methods",
        category:Category,
        defaultSeverity:DiagnosticSeverity.Error,
        isEnabledByDefault:true);

    internal static readonly DiagnosticDescriptor MethodMustNotBePrivate=new(
        id:"SYSGEN005",
        title:"Update/Spawn method must not be private",
        messageFormat:"Method '{0}' is 'private', so the generated game loop cannot call it",
        category:Category,
        defaultSeverity:DiagnosticSeverity.Error,
        isEnabledByDefault:true);

    internal static readonly DiagnosticDescriptor UpdateMethodMustReturnBool=new(
        id:"SYSGEN006",
        title:"Update method must return void or bool",
        messageFormat:"Method '{0}' returns '{1}'; an Update returns void (ADR-0072), or bool where false ends a world system's frame",
        category:Category,
        defaultSeverity:DiagnosticSeverity.Error,
        isEnabledByDefault:true);

    internal static readonly DiagnosticDescriptor MethodMustNotBeGeneric=new(
        id:"SYSGEN007",
        title:"Update/Spawn method must not be generic",
        messageFormat:"Method '{0}' declares type parameters, which is not supported",
        category:Category,
        defaultSeverity:DiagnosticSeverity.Error,
        isEnabledByDefault:true);

    internal static readonly DiagnosticDescriptor MethodMustHaveAtLeastOneComponentParameter=new(
        id:"SYSGEN008",
        title:"Update/Spawn method must have at least one component parameter",
        messageFormat:"Method '{0}' does not declare any 'ref' component parameter, so no Archetype can be inferred",
        category:Category,
        defaultSeverity:DiagnosticSeverity.Error,
        isEnabledByDefault:true);

    // SYSGEN009("Componentパラメータはrefでなければならない")は実装時に到達不能と判明したため欠番。
    // 構造的推論(ADR-0033決定事項3)では「refならComponent、ref以外ならContext」と定義したので、
    // refでないパラメータは壊れたComponentではなく正当なContextになる。渡し方自体が不正な場合
    // (`out`など)はSYSGEN018が捕捉する。ADR-0015でも到達不能と分かった診断を同様に削除している。

    internal static readonly DiagnosticDescriptor ComponentTypeMustBeNonNullableStruct=new(
        id:"SYSGEN010",
        title:"Component type must be a non-nullable struct",
        messageFormat:"Parameter '{0}' of method '{1}' has type '{2}', which is not a non-nullable struct type",
        category:Category,
        defaultSeverity:DiagnosticSeverity.Error,
        isEnabledByDefault:true);

    internal static readonly DiagnosticDescriptor DuplicateComponentParameter=new(
        id:"SYSGEN011",
        title:"The same component type must not appear twice in one method",
        messageFormat:"Method '{0}' declares component type '{1}' more than once",
        category:Category,
        defaultSeverity:DiagnosticSeverity.Error,
        isEnabledByDefault:true);

    internal static readonly DiagnosticDescriptor LeadingEntityParameterMustBeByValueFirst=new(
        id:"SYSGEN012",
        title:"A leading Entity parameter must be by-value and the first parameter",
        messageFormat:"Method '{0}': the 'Entity' parameter must be passed by value and be the first parameter",
        category:Category,
        defaultSeverity:DiagnosticSeverity.Error,
        isEnabledByDefault:true);

    internal static readonly DiagnosticDescriptor EntityOrStateMustNotBeUsedAsComponent=new(
        id:"SYSGEN014",
        title:"Entity/State must not be used as a component parameter",
        messageFormat:"Parameter '{0}' of method '{1}' uses '{2}', which is reserved and cannot be a component",
        category:Category,
        defaultSeverity:DiagnosticSeverity.Error,
        isEnabledByDefault:true);

    internal static readonly DiagnosticDescriptor SystemHasNoRecognizedMethod=new(
        id:"SYSGEN015",
        title:"ISystem struct declares no recognized lifecycle method",
        messageFormat:"'{0}' implements ISystem but declares no method named 'Update', 'Spawn', or 'Shutdown', so it will never run",
        category:Category,
        defaultSeverity:DiagnosticSeverity.Error,
        isEnabledByDefault:true);


    internal static readonly DiagnosticDescriptor ShutdownMethodMustReturnVoid=new(
        id:"SYSGEN028",
        title:"Shutdown method must return void",
        messageFormat:"Method '{0}' is named 'Shutdown' but returns '{1}'; Shutdown must return void",
        category:Category,
        defaultSeverity:DiagnosticSeverity.Error,
        isEnabledByDefault:true);

    internal static readonly DiagnosticDescriptor SpawnMethodMustReturnVoid=new(
        id:"SYSGEN016",
        title:"Spawn method must return void",
        messageFormat:"Method '{0}' is named 'Spawn' but returns '{1}'; Spawn only declares an Archetype shape and must return void",
        category:Category,
        defaultSeverity:DiagnosticSeverity.Error,
        isEnabledByDefault:true);

    internal static readonly DiagnosticDescriptor SpawnMethodMustNotDeclareEntityOrState=new(
        id:"SYSGEN017",
        title:"Spawn method must not declare an Entity or State parameter",
        messageFormat:"Method '{0}' is named 'Spawn' but declares an 'Entity'/'State' parameter; Spawn is never dispatched and only takes component parameters",
        category:Category,
        defaultSeverity:DiagnosticSeverity.Error,
        isEnabledByDefault:true);

    internal static readonly DiagnosticDescriptor ContextParameterMustBeInOrByValue=new(
        id:"SYSGEN018",
        title:"Context parameter must be 'in' (struct) or by value (reference type)",
        messageFormat:"Parameter '{0}' of method '{1}' is passed by '{2}'; a Context parameter must be 'in' for a struct type or plain by-value for a reference type",
        category:Category,
        defaultSeverity:DiagnosticSeverity.Error,
        isEnabledByDefault:true);

    internal static readonly DiagnosticDescriptor DuplicateContextParameter=new(
        id:"SYSGEN019",
        title:"The same Context type must not appear twice in one method",
        messageFormat:"Method '{0}' declares Context type '{1}' more than once",
        category:Category,
        defaultSeverity:DiagnosticSeverity.Error,
        isEnabledByDefault:true);

    internal static readonly DiagnosticDescriptor ComponentSimpleNameCollision=new(
        id:"SYSGEN020",
        title:"Two component types must not share a generated name",
        messageFormat:"Component types '{0}' and '{1}' would both be named '{2}' in the generated World; rename one of them",
        category:Category,
        defaultSeverity:DiagnosticSeverity.Error,
        isEnabledByDefault:true);

    /// <summary>
    /// エントリポイントを生成すべき状況(Exe・ユーザーのMain無し・System有り)なのにContext引数が
    /// あるため生成できないケース。何もしないとCS5001「エントリポイントが見つかりません」だけが出て
    /// 原因が分からないため、理由を名指しする。
    /// </summary>
    internal static readonly DiagnosticDescriptor EntryPointCannotSupplyContext=new(
        id:"SYSGEN021",
        title:"Cannot generate an entry point while a Context parameter is declared",
        messageFormat:"'{0}' declares the Context parameter '{1}', which the generated entry point cannot construct; hold it in a component and create it from a System, or write Program.cs by hand",
        category:Category,
        defaultSeverity:DiagnosticSeverity.Error,
        isEnabledByDefault:true);

    /// <summary>
    /// Archetypeの一致判定はSource Generator内の<c>ulong</c>の語の並びで行う(<see cref="ComponentMask"/>)。
    /// 1–64型は1語、65–128型は2語で、64型ごとに1語を足す。上限(<see cref="GameSystemIndexAssigner.MaxComponentTypes"/>)を超えたら明示的に拒否する。
    /// </summary>
    internal static readonly DiagnosticDescriptor TooManyComponentTypes=new(
        id:"SYSGEN026",
        title:"A compilation must not declare more distinct component types than the archetype mask holds",
        messageFormat:"This compilation declares {0} distinct component types, but at most {1} are supported",
        category:Category,
        defaultSeverity:DiagnosticSeverity.Error,
        isEnabledByDefault:true);

    /// <summary>
    /// <c>IRuntimeComponent&lt;TAuthored&gt;</c>は1つの作者Component型につき1つでなければならない。
    /// 2つ以上が同じ<c>TAuthored</c>を主張すると、Scene DSLがどちらを随伴付与するかが非決定になり、
    /// Archetypeの構成がビルドごとに変わりうる。曖昧なまま片方を選ぶより明示的に止める。
    /// </summary>
    internal static readonly DiagnosticDescriptor DuplicateRuntimeComponent=new(
        id:"SYSGEN027",
        title:"An authored component must have at most one runtime companion component",
        messageFormat:"'{0}' is claimed by more than one IRuntimeComponent<T> implementation ('{1}' and '{2}'); keep exactly one",
        category:Category,
        defaultSeverity:DiagnosticSeverity.Error,
        isEnabledByDefault:true);



    internal static readonly DiagnosticDescriptor AmbiguousScheduledAccessConflict=new(
        id:"SYSGEN032",
        title:"Conflicting scheduled component access must be explicitly ordered",
        messageFormat:"Scheduled systems '{0}' and '{1}' have an unordered write conflict on '{2}'; add RunsAfter or RunsBefore to establish one order",
        category:Category,
        defaultSeverity:DiagnosticSeverity.Error,
        isEnabledByDefault:true);

    /// <summary>ADR-0073: <c>[RunsAfter]</c>/<c>[RunsBefore]</c>の対象は、このコンパイルのSystemでなければならない。</summary>
    internal static readonly DiagnosticDescriptor SystemOrderTargetMustBeSystem=new(
        id:"SYSGEN033",
        title:"A RunsAfter or RunsBefore target must be a system in this compilation",
        messageFormat:"'{0}' declares [{1}] on '{2}', which is not a system in this compilation",
        category:Category,
        defaultSeverity:DiagnosticSeverity.Error,
        isEnabledByDefault:true);

    /// <summary>ADR-0073: 同じPhaseの中の<c>[RunsAfter]</c>/<c>[RunsBefore]</c>は循環してはならない。</summary>
    internal static readonly DiagnosticDescriptor SystemOrderCycle=new(
        id:"SYSGEN034",
        title:"System order declarations must not form a cycle",
        messageFormat:"System order cycle: {0}",
        category:Category,
        defaultSeverity:DiagnosticSeverity.Error,
        isEnabledByDefault:true);

    /// <summary>
    /// ADR-0073: Phaseの順は固定なので、後のPhaseのSystemの後・前のPhaseのSystemの前には置けない
    /// (逆向きの宣言は常に満たされるので何もしない)。
    /// </summary>
    internal static readonly DiagnosticDescriptor SystemOrderAgainstPhaseOrder=new(
        id:"SYSGEN035",
        title:"A system cannot be ordered against the phase order",
        messageFormat:"'{0}' declares [{1}] on '{2}', but '{0}' runs in the {3} phase and '{2}' in the {4} phase, so the phase order already decides the opposite",
        category:Category,
        defaultSeverity:DiagnosticSeverity.Error,
        isEnabledByDefault:true);

    internal static readonly DiagnosticDescriptor ParentRelationParameterInvalid=new(
        id:"SYSGEN036",
        title:"A Parent<T> parameter must be an 'in' parameter of an Update or Shutdown method, with T a non-nullable struct",
        messageFormat:"Parameter '{0}' of method '{1}' is a Parent<T> relation that is not an 'in' parameter, or T is not a non-nullable struct, or the method is a Spawn",
        category:Category,
        defaultSeverity:DiagnosticSeverity.Error,
        isEnabledByDefault:true);

    internal static readonly DiagnosticDescriptor ParentRelationConflictsWithComponent=new(
        id:"SYSGEN037",
        title:"A method cannot read a component from the parent and also take or repeat it",
        messageFormat:"Method '{0}' takes '{1}' as a Parent<T> and also as a component or a second Parent<T>; the entity and its parent are different entities, so split the method",
        category:Category,
        defaultSeverity:DiagnosticSeverity.Error,
        isEnabledByDefault:true);

    internal static readonly DiagnosticDescriptor InputActionsMustBePassedByIn=new(
        id:"SYSGEN038",
        title:"An [InputActions] struct must be an 'in' parameter of an Update or Shutdown method",
        messageFormat:"Parameter '{0}' of method '{1}' is an [InputActions] struct that is not an 'in' parameter, or the method is a Spawn",
        category:Category,
        defaultSeverity:DiagnosticSeverity.Error,
        isEnabledByDefault:true);

    internal static readonly DiagnosticDescriptor EventParameterInvalid=new(
        id:"SYSGEN039",
        title:"An event parameter must be 'in TEvent' or 'in EventWriter<TEvent>' of an Update method, with TEvent a struct implementing IEvent",
        messageFormat:"Parameter '{0}' of method '{1}' is an event parameter that is not an 'in' parameter, whose type is not a struct implementing IEvent, that belongs to a Spawn or Shutdown, or is a second event of the method",
        category:Category,
        defaultSeverity:DiagnosticSeverity.Error,
        isEnabledByDefault:true);

    internal static readonly DiagnosticDescriptor EventConsumerCannotTakeEntities=new(
        id:"SYSGEN040",
        title:"A method that receives an event cannot also take components, an Entity or a Parent<T>",
        messageFormat:"Method '{0}' receives an event and also iterates entities; the event has no entity of its own, so split the method (carry the entity in the event)",
        category:Category,
        defaultSeverity:DiagnosticSeverity.Error,
        isEnabledByDefault:true);

    internal static readonly DiagnosticDescriptor EventReceivedBeforeItIsSent=new(
        id:"SYSGEN041",
        title:"An event is received in an earlier phase than the one that sends it",
        messageFormat:"'{0}' receives {1} in the {2} phase, but '{3}' sends it in the later {4} phase, so the event would be dropped at the next frame",
        category:Category,
        defaultSeverity:DiagnosticSeverity.Error,
        isEnabledByDefault:true);

    internal static readonly DiagnosticDescriptor EventNeverSent=new(
        id:"SYSGEN042",
        title:"An event is received but no system sends it",
        messageFormat:"'{0}' receives {1}, but no system takes an EventWriter<{1}>, so it never runs",
        category:Category,
        defaultSeverity:DiagnosticSeverity.Warning,
        isEnabledByDefault:true);

    internal static readonly DiagnosticDescriptor EngineServiceCannotBeMade=new(
        id:"SYSGEN043",
        title:"An [EngineService] class needs a constructor the generated loop can call",
        messageFormat:"'{0}' is an [EngineService], but it is abstract or generic, or has no public constructor that takes nothing or one EngineHost",
        category:Category,
        defaultSeverity:DiagnosticSeverity.Error,
        isEnabledByDefault:true);

    internal static readonly DiagnosticDescriptor SnapshotMustBeStatic=new(
        id:"SYSGEN044",
        title:"Snapshot state must have a static value codec",
        messageFormat:"'{0}' cannot be saved statically because {1}. Use supported value fields, or mark derived runtime state with [EcsSnapshotTransient].",
        category:Category,
        defaultSeverity:DiagnosticSeverity.Error,
        isEnabledByDefault:true);
    internal static readonly DiagnosticDescriptor ConflictingTransformComponents=new(
        id:"SYSGEN045",
        title:"An entity has two sources for the same transform field",
        messageFormat:"'{0}' and '{1}' cannot be stored on the same archetype. Store the complete transform or its individual components.",
        category:Category,
        defaultSeverity:DiagnosticSeverity.Error,
        isEnabledByDefault:true);

    internal static readonly DiagnosticDescriptor SystemRunsOnOneThread=new(
        id:"SYSGEN046",
        title:"The system runs on one thread",
        messageFormat:"'{0}' runs on one thread because {1}. {2}.",
        category:Category,
        defaultSeverity:DiagnosticSeverity.Info,
        isEnabledByDefault:true);

    internal static readonly DiagnosticDescriptor SystemOrderIsNotDeclared=new(
        id:"SYSGEN047",
        title:"A system shares components with others but declares no order",
        messageFormat:"'{0}' shares components with systems it declares no order for. Only the names decide that it runs {1}. Add RunsAfter or RunsBefore where the order matters.",
        category:Category,
        defaultSeverity:DiagnosticSeverity.Info,
        isEnabledByDefault:true);

    internal static void ReportAll(SourceProductionContext Context,GameSystemResult Result){
        foreach(var Diagnostic in Result.Diagnostics){
            Context.ReportDiagnostic(Diagnostic);
        }
        foreach(var Method in Result.Methods){
            if(Method.SerialNotice is { }Notice){ Context.ReportDiagnostic(Notice); }
        }
    }
}
