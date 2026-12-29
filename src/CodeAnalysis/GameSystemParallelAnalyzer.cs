using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace AIGameEngine.CodeAnalysis;

/// <summary>1 本のスレッドで動かす理由と、並列にするための直し方。</summary>
internal readonly struct SerialReason(string Reason,string Fix) {
    internal readonly string Reason=Reason;
    internal readonly string Fix=Fix;
}

/// <summary>
/// <c>Update</c> を行ごとに並列で呼んでよいかを判定する。
/// 自分の行のコンポーネントとローカル変数だけに書き、中身を確かめられる処理だけを呼ぶときに、並列にしてよいとする。
/// <b>許す書き方だけを並べ、並べていないものはすべて直列にする。</b>見落としがあっても、結果が変わらずに遅いだけで済む。
/// 呼び出し先のソースもたどる。
/// </summary>
internal static partial class GameSystemParallelAnalyzer {
    private const string RowLoopMetadataName="AIGameEngine.Execution.RowLoop";
    private const string EntitiesNamespace="AIGameEngine.Entities";
    private const string NumericsAssembly="Numerics";
    private const string EngineAssembly="Engine";
    private const string WriteFix="Write only to the 'ref' components and local variables, or send an event with EventWriter<T>";
    private const string WorldFix="Read other entities with State.World.TryGetComponent or IsAlive, and change the World in a separate system";
    private const string CallFix="Move that work to a separate system, or write the calculation in C# source of this project";

    /// <summary>World 全体へ触れられる型。ほかの行を読めば、分け方で結果が変わる。</summary>
    private static readonly HashSet<string>WorldTypes=new(StringComparer.Ordinal){
        "World","State","EntityCommandBuffer","ChunkList","ChunkBuffer","ChangeVersionColumn","IArchetype",
    };

    /// <summary>値だけを計算する標準の型。文字列との変換は、スレッドごとの言語設定で結果が変わるので除く。</summary>
    private static readonly HashSet<string>PureTypes=new(StringComparer.Ordinal){
        "System.Math","System.MathF","System.BitConverter","System.Int128","System.UInt128","System.Half","System.TimeSpan","System.Guid",
        "System.Index","System.Range","System.Nullable","System.Numerics.BitOperations","System.Numerics.Vector2","System.Numerics.Vector3",
        "System.Numerics.Vector4","System.Numerics.Quaternion","System.Numerics.Plane","System.Numerics.Matrix3x2","System.Numerics.Matrix4x4",
        "System.Numerics.BigInteger","System.Numerics.Complex",
    };

    private static readonly HashSet<string>TextMembers=new(StringComparer.Ordinal){ "ToString","Parse","TryParse","TryFormat","TryReadBigEndian","TryWriteBytes" };

    private static readonly HashSet<string>SafeMembers=new(StringComparer.Ordinal){
        "System.String.get_Length","System.String.get_Chars","System.String.op_Equality","System.String.op_Inequality","System.String.IsNullOrEmpty","System.String.IsNullOrWhiteSpace",
        "System.Span.get_Item","System.Span.get_Length","System.Span.get_IsEmpty","System.Span.Slice","System.Span.op_Implicit",
        "System.ReadOnlySpan.get_Item","System.ReadOnlySpan.get_Length","System.ReadOnlySpan.get_IsEmpty","System.ReadOnlySpan.Slice","System.ReadOnlySpan.op_Implicit",
        "System.MemoryExtensions.AsSpan","System.Array.get_Length","System.Enum.HasFlag","System.Diagnostics.Debug.Assert",
        "System.Collections.Generic.List.get_Item","System.Collections.Generic.List.get_Count",
    };

    private static readonly SymbolDisplayFormat QualifiedName=new(typeQualificationStyle:SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces);

    private static readonly ConditionalWeakTable<Compilation,Facts>FactsByCompilation=new();

    /// <summary>並列にしてよければ null。行を回さない（1 回だけ、またはイベントごとに呼ぶ）メソッドに使ってはならない。</summary>
    /// <param name="Lookups">並列にしてよいとき、ほかの Entity から読む部品。</param>
    internal static SerialReason?FindSerialReason(IMethodSymbol Method,GameSystemMethodModel Model,Compilation Compilation,out ImmutableArray<string>Lookups,CancellationToken Cancellation){
        Lookups=[];
        if(Compilation.GetTypeByMetadataName(RowLoopMetadataName) is null){ return new("the project does not reference the engine's Execution library","Add a reference to it"); }
        if(Model.CallOrder.Any(static Slot=>Slot.Role==GameSystemParameterRole.State&&Slot.Index!=GameSystemParameterSlot.ReadOnlyState)){
            return new("it takes 'ref State', which can change the whole World","Take 'in State' if it only reads the time or other entities, or leave State out");
        }
        if(Model.Services.Length>0){ return SharedObject(Model.Services[0].TypeFullyQualifiedName); }
        foreach(var Context in Model.Contexts){
            if(Context.IsReferenceType){ return SharedObject(Context.TypeFullyQualifiedName); }
        }
        foreach(var Parameter in Method.Parameters){
            if(Parameter.Type.GetAttributes().Any(static Attribute=>Attribute.AttributeClass?.ToDisplayString()==InputActionsEmitter.AttributeMetadataName)&&!Parameter.Type.IsUnmanagedType){
                return SharedObject(Parameter.Type.ToDisplayString());
            }
        }

        var Known=FactsByCompilation.GetValue(Compilation,static Key=>new Facts(Key));
        HashSet<Visit>Seen=[];
        Queue<Visit>Pending=new();
        SortedSet<string>Found=new(StringComparer.Ordinal);
        Pending.Enqueue(new(Method.OriginalDefinition,OwnsThis:false));
        while(Pending.Count>0){
            Cancellation.ThrowIfCancellationRequested();
            var Next=Pending.Dequeue();
            if(!Seen.Add(Next)){ continue; }
            var Result=Known.Get(Next,Cancellation);
            if(Result.Reason is { }Reason){
                return SymbolEqualityComparer.Default.Equals(Next.Method,Method.OriginalDefinition)
                    ?Reason
                    :new(Reason.Reason+" (in '"+Next.Method.ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat)+"')",Reason.Fix);
            }
            foreach(var Call in Result.Calls){ Pending.Enqueue(Call); }
            Found.UnionWith(Result.Lookups);
        }
        // ほかの行から読む部品を自分も書くと、分け方で読む値が変わる。
        foreach(var Component in Model.Components){
            if(!Component.IsReadOnly&&Found.Contains(Component.TypeFullyQualifiedName)){
                return new($"it writes '{Component.TypeFullyQualifiedName.Replace("global::",string.Empty)}' and also reads it from other entities","Copy the value to another component first, or write the result in a separate system");
            }
        }
        Lookups=[.. Found];
        return null;
    }

    private static SerialReason SharedObject(string Type)=>
        new($"it takes '{Type.Replace("global::",string.Empty)}', which all rows share","Send an event with EventWriter<T> and use the object in the system that receives it");

    /// <summary>調べるメソッドと、<c>this</c> に書いてよいか（自分の行かローカル変数の値か）。</summary>
    private readonly struct Visit(IMethodSymbol Method,bool OwnsThis):IEquatable<Visit> {
        internal readonly IMethodSymbol Method=Method;
        internal readonly bool OwnsThis=OwnsThis;
        public bool Equals(Visit Other)=>this.OwnsThis==Other.OwnsThis&&SymbolEqualityComparer.Default.Equals(this.Method,Other.Method);
        public override bool Equals(object?Other)=>Other is Visit Value&&this.Equals(Value);
        public override int GetHashCode()=>SymbolEqualityComparer.Default.GetHashCode(this.Method)*2+(this.OwnsThis?1:0);
    }

    private sealed class Result(SerialReason?Reason,ImmutableArray<Visit>Calls,ImmutableArray<string>Lookups) {
        internal readonly SerialReason?Reason=Reason;
        internal readonly ImmutableArray<Visit>Calls=Calls;
        internal readonly ImmutableArray<string>Lookups=Lookups;
    }

    /// <summary>メソッド 1 つずつの結果。多くのシステムが同じ補助の処理を呼ぶので、コンパイルごとに使い回す。</summary>
    private sealed class Facts(Compilation Compilation) {
        private readonly ConcurrentDictionary<Visit,Result>Results=new();
        private readonly ConcurrentDictionary<SyntaxTree,SemanticModel>Models=new();

        internal SemanticModel Model(SyntaxTree Tree)=>this.Models.GetOrAdd(Tree,Key=>Compilation.GetSemanticModel(Key));

        internal Result Get(Visit Visit,CancellationToken Cancellation)=>
            this.Results.TryGetValue(Visit,out var Known)?Known:this.Results.GetOrAdd(Visit,new Walker(this,Visit,Cancellation).Run());
    }

    private static bool IsSource(IMethodSymbol Method)=>
        Method.DeclaringSyntaxReferences.Length>0||Method.ContainingType.DeclaringSyntaxReferences.Length>0&&(Method.IsImplicitlyDeclared||Method.AssociatedSymbol?.DeclaringSyntaxReferences.Length>0);

    private static bool IsEventWriter(ITypeSymbol?Type)=>
        Type is INamedTypeSymbol { IsGenericType:true }Named&&Named.ConstructedFrom.ToDisplayString()==GameSystemAnalyzer.EventWriterMetadataName;

    private static bool IsEntitiesType(ITypeSymbol?Type,string Name)=>
        Type is INamedTypeSymbol&&Type.Name==Name&&Type.ContainingNamespace?.ToDisplayString()==EntitiesNamespace;

    private static bool ReachesWorld(ITypeSymbol?Type){
        if(Type is IArrayTypeSymbol Array){ return ReachesWorld(Array.ElementType); }
        if(Type is not INamedTypeSymbol Named){ return false; }
        if(Named.ContainingNamespace?.ToDisplayString()==EntitiesNamespace&&WorldTypes.Contains(Named.Name)){ return true; }
        return Named.AllInterfaces.Any(static Interface=>Interface.Name=="IArchetype"&&Interface.ContainingNamespace?.ToDisplayString()==EntitiesNamespace);
    }

    private static bool IsExceptionHelper(IMethodSymbol Method){
        if(!Method.IsStatic||!Method.Name.StartsWith("ThrowIf",StringComparison.Ordinal)){ return false; }
        for(INamedTypeSymbol?Type=Method.ContainingType;Type is not null;Type=Type.BaseType){
            if(Type.ToDisplayString()=="System.Exception"){ return true; }
        }
        return false;
    }

    private static bool IsPure(IMethodSymbol Method){
        if(TextMembers.Contains(Method.Name)){ return false; }
        var Type=Method.ContainingType.OriginalDefinition;
        var Name=Type.ToDisplayString(QualifiedName);
        if(SafeMembers.Contains(Name+"."+Method.Name)){ return true; }
        // 配列や Span を受け取るメソッドは、その中へ書くことがある（Vector3.CopyTo など）。
        if(Method.Parameters.Any(static Parameter=>Parameter.Type is IArrayTypeSymbol||Parameter.Type.OriginalDefinition.ToDisplayString(QualifiedName) is "System.Span" or "System.Memory")){ return false; }
        if(IsPrimitive(Type.SpecialType)){ return true; }
        if(Method.MethodKind==MethodKind.Constructor&&IsEngineRandom(Type)){ return true; }
        if(Type.DeclaringSyntaxReferences.Length>0){ return false; }
        // 数値の DLL は値の型と計算だけを持ち、変わる静的な変数を持たない。
        if(Type.ContainingAssembly?.Name==NumericsAssembly&&(Type.IsValueType||Type.IsStatic)
            &&(Type.ContainingNamespace.ToDisplayString()=="AIGameEngine.Numerics"||Type.ContainingNamespace.ToDisplayString().StartsWith("Logical",StringComparison.Ordinal))){ return true; }
        return PureTypes.Contains(Name);
    }

    /// <summary>Engine の DLL にある乱数。ソースは見えないが、書き換えるのは自分の <c>State</c> だけである。</summary>
    private static bool IsEngineRandom(INamedTypeSymbol Type)=>
        Type.Name=="DeterministicRandom"&&Type.ContainingAssembly?.Name==EngineAssembly&&Type.ContainingNamespace.ToDisplayString()=="AIGameEngine.Core";

    private static bool IsPrimitive(SpecialType Type)=>Type is SpecialType.System_Boolean or SpecialType.System_Char or SpecialType.System_SByte or SpecialType.System_Byte or SpecialType.System_Int16
        or SpecialType.System_UInt16 or SpecialType.System_Int32 or SpecialType.System_UInt32 or SpecialType.System_Int64 or SpecialType.System_UInt64 or SpecialType.System_Single
        or SpecialType.System_Double or SpecialType.System_Decimal or SpecialType.System_IntPtr or SpecialType.System_UIntPtr;

    /// <summary>生成された等価の比較が、利用者のコードを呼ばない型か。</summary>
    private static bool IsPlainValue(ITypeSymbol?Type){
        if(Type is null){ return false; }
        if(IsPrimitive(Type.SpecialType)||Type.SpecialType==SpecialType.System_String||Type.TypeKind==TypeKind.Enum){ return true; }
        if(Type is not INamedTypeSymbol { IsValueType:true }Named){ return false; }
        if(Named.IsTupleType){ return Named.TupleElements.All(static Element=>IsPlainValue(Element.Type)); }
        if(Named.ContainingAssembly?.Name==NumericsAssembly||PureTypes.Contains(Named.OriginalDefinition.ToDisplayString(QualifiedName))&&Named.TypeArguments.All(IsPlainValue)){ return true; }
        if(!Named.IsRecord||Named.DeclaringSyntaxReferences.Length==0){ return false; }
        foreach(var Member in Named.GetMembers()){
            if(Member is IMethodSymbol { Name:"Equals" or "GetHashCode",IsImplicitlyDeclared:false }){ return false; }
            if(Member is IFieldSymbol { IsStatic:false }Field&&!IsPlainValue(Field.Type)){ return false; }
        }
        return true;
    }

    private static bool IsPlainCollection(ITypeSymbol?Type)=>Type switch{
        IArrayTypeSymbol=>true,
        { SpecialType:SpecialType.System_String }=>true,
        INamedTypeSymbol Named=>Named.OriginalDefinition.ToDisplayString(QualifiedName) is "System.Span" or "System.ReadOnlySpan" or "System.Collections.Generic.List",
        _=>false,
    };
}
