using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
namespace AIGameEngine.CodeAnalysis;
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class CanonicalNumericAnalyzer:DiagnosticAnalyzer{
    private const string AdapterAttribute="AIGameEngine.Contracts.ExternalNumericAdapterAttribute";
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics=>CanonicalNumericDiagnostics.All;
    public override void Initialize(AnalysisContext Context){
        Context.EnableConcurrentExecution();
        Context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        Context.RegisterCompilationStartAction(static StartContext=>{
            var Options=StartContext.Options.AnalyzerConfigOptionsProvider.GlobalOptions;
            var Configured=Options.TryGetValue("build_property.CgeNumericMode",out var Mode)&&!string.IsNullOrEmpty(Mode);
            if(!Configured&&!IsProductCompilation(Options,StartContext.Compilation.AssemblyName)){return;}
            StartContext.RegisterSyntaxNodeAction(AnalyzePredefinedType,SyntaxKind.PredefinedType);
            StartContext.RegisterSyntaxNodeAction(AnalyzeIdentifierName,SyntaxKind.IdentifierName);
            StartContext.RegisterSyntaxNodeAction(AnalyzeNumericLiteral,SyntaxKind.NumericLiteralExpression);
            StartContext.RegisterSyntaxNodeAction(AnalyzeInferredExpression,SyntaxKind.SimpleMemberAccessExpression,SyntaxKind.InvocationExpression,SyntaxKind.ElementAccessExpression);
        });
    }
    /// <summary>
    /// エンジン本体のコンパイルか。アセンブリ名ではなく、MSBuild がフォルダの場所から決めた <c>CgeEngineAssembly</c> で判定する
    /// （プロジェクト名や DLL 名を変えても、黙って検査から外れないようにするため。ADR-0099）。
    /// </summary>
    private static bool IsProductCompilation(AnalyzerConfigOptions Options,string? AssemblyName)=>AssemblyName=="UserEcsProject"
        ||Options.TryGetValue("build_property.CgeEngineAssembly",out var Engine)&&string.Equals(Engine,"true",StringComparison.OrdinalIgnoreCase);
    private static void AnalyzePredefinedType(SyntaxNodeAnalysisContext Context){
        var Syntax=(PredefinedTypeSyntax)Context.Node;
        if(IsAdapter(Context,Syntax)){return;}
        var Type=Context.SemanticModel.GetTypeInfo(Syntax,Context.CancellationToken).Type;
        if(!ContainsForbiddenType(Type,Context,out var Forbidden)){return;}
        Context.ReportDiagnostic(Diagnostic.Create(CanonicalNumericDiagnostics.ForbiddenNumericType,Syntax.GetLocation(),Forbidden));
    }
    private static void AnalyzeIdentifierName(SyntaxNodeAnalysisContext Context){
        var Syntax=(IdentifierNameSyntax)Context.Node;
        if(Syntax.Identifier.ValueText=="var"||IsAdapter(Context,Syntax)){return;}
        var Symbol=Context.SemanticModel.GetSymbolInfo(Syntax,Context.CancellationToken).Symbol;
        var Type=Symbol switch{
            IAliasSymbol Alias=>Alias.Target as ITypeSymbol,
            ITypeSymbol TypeSymbol=>TypeSymbol,
            _=>null,
        };
        if(!ContainsForbiddenType(Type,Context,out var Forbidden)){return;}
        Context.ReportDiagnostic(Diagnostic.Create(CanonicalNumericDiagnostics.ForbiddenNumericType,Syntax.GetLocation(),Forbidden));
    }
    private static void AnalyzeInferredExpression(SyntaxNodeAnalysisContext Context){
        var Syntax=(ExpressionSyntax)Context.Node;
        if(IsAdapter(Context,Syntax)||IsProjectedExternalMember(Context,Syntax)||HasExplicitForbiddenSource(Context,Syntax)){return;}
        var Type=Context.SemanticModel.GetTypeInfo(Syntax,Context.CancellationToken).Type;
        if(!ContainsForbiddenType(Type,Context,out var Forbidden)){return;}
        Context.ReportDiagnostic(Diagnostic.Create(CanonicalNumericDiagnostics.ForbiddenNumericType,Syntax.GetLocation(),Forbidden));
    }
    private static bool IsProjectedExternalMember(SyntaxNodeAnalysisContext Context,ExpressionSyntax Expression){
        var Symbol=Context.SemanticModel.GetSymbolInfo(Expression,Context.CancellationToken).Symbol;
        if(Symbol?.ContainingType is null||!IsExternalAdapterType(Symbol.ContainingType)){return false;}
        if(Expression.Parent is AssignmentExpressionSyntax Assignment&&Assignment.Left==Expression){return true;}
        if(Expression.Parent is ArgumentSyntax Argument&&Argument.Parent?.Parent is InvocationExpressionSyntax Invocation){
            var Target=Context.SemanticModel.GetSymbolInfo(Invocation,Context.CancellationToken).Symbol;
            if(Target?.GetAttributes().Any(static Attribute=>Attribute.AttributeClass?.ToDisplayString()==AdapterAttribute)==true){return true;}
        }
        if(Expression.Parent is not CastExpressionSyntax Cast||Cast.Expression!=Expression){return false;}
        var ProjectedType=Context.SemanticModel.GetTypeInfo(Cast.Type,Context.CancellationToken).Type;
        return ProjectedType?.SpecialType==SpecialType.System_Single;
    }
    private static bool HasExplicitForbiddenSource(SyntaxNodeAnalysisContext Context,ExpressionSyntax Expression){
        foreach(var Syntax in Expression.DescendantNodesAndSelf()){
            ITypeSymbol? Type=null;
            if(Syntax is PredefinedTypeSyntax Predefined){Type=Context.SemanticModel.GetTypeInfo(Predefined,Context.CancellationToken).Type;}
            else if(Syntax is IdentifierNameSyntax Identifier){
                var Symbol=Context.SemanticModel.GetSymbolInfo(Identifier,Context.CancellationToken).Symbol;
                Type=Symbol switch{
                    IAliasSymbol Alias=>Alias.Target as ITypeSymbol,
                    ITypeSymbol TypeSymbol=>TypeSymbol,
                    _=>null,
                };
            }
            else if(Syntax is LiteralExpressionSyntax Literal){Type=Context.SemanticModel.GetTypeInfo(Literal,Context.CancellationToken).Type;}
            if(ContainsForbiddenType(Type,Context,out _)){return true;}
        }
        return false;
    }
    private static void AnalyzeNumericLiteral(SyntaxNodeAnalysisContext Context){
        var Syntax=(LiteralExpressionSyntax)Context.Node;
        if(IsAdapter(Context,Syntax)){return;}
        var Type=Context.SemanticModel.GetTypeInfo(Syntax,Context.CancellationToken).Type;
        if(!ContainsForbiddenType(Type,Context,out var Forbidden)){return;}
        Context.ReportDiagnostic(Diagnostic.Create(CanonicalNumericDiagnostics.ForbiddenNumericType,Syntax.GetLocation(),Forbidden));
    }
    private static bool IsAdapter(ISymbol? Symbol){
        for(var Current=Symbol;Current is not null;Current=Current.ContainingSymbol){
            if((Current is IMethodSymbol||Current is IPropertySymbol)&&Current.GetAttributes().Any(static Attribute=>Attribute.AttributeClass?.ToDisplayString()==AdapterAttribute)){return true;}
            if(Current is IMethodSymbol Method&&(Method.ExplicitInterfaceImplementations.Any(static Implementation=>IsExternalAdapterType(Implementation.ContainingType))||Method.OverriddenMethod is not null&&IsExternalAdapterType(Method.OverriddenMethod.ContainingType)||Method.Parameters.Any(static Parameter=>IsExternalAdapterType(Parameter.Type))||ImplementsExternalInterfaceMethod(Method))){return true;}
        }
        return false;
    }
    private static bool IsAdapter(SyntaxNodeAnalysisContext Context,SyntaxNode Syntax){
        var FilePath=Syntax.SyntaxTree.FilePath.Replace('\\','/');
        if(FilePath.Contains("/src/Engine/Authoring/",StringComparison.OrdinalIgnoreCase)
            ||FilePath.Contains("/src/Engine/Import/",StringComparison.OrdinalIgnoreCase)
            ||FilePath.Contains("/src/Engine/Tools/",StringComparison.OrdinalIgnoreCase)
            ||FilePath.Contains(".Cook/",StringComparison.OrdinalIgnoreCase)
            ||(FilePath.Contains("/src/Engine/Windows/",StringComparison.OrdinalIgnoreCase)&&!FilePath.Contains("/src/Engine/Windows/Runtime/",StringComparison.OrdinalIgnoreCase))){
            return true;
        }
        if(IsAdapter(Context.ContainingSymbol)){return true;}
        foreach(var Declaration in Syntax.AncestorsAndSelf().OfType<MemberDeclarationSyntax>()){
            var Symbol=Context.SemanticModel.GetDeclaredSymbol(Declaration,Context.CancellationToken);
            if(IsAdapter(Symbol)){return true;}
        }
        return false;
    }
    private static bool ImplementsExternalInterfaceMethod(IMethodSymbol Method){
        foreach(var Interface in Method.ContainingType.AllInterfaces){
            if(!IsExternalAdapterType(Interface)){continue;}
            foreach(var Member in Interface.GetMembers(Method.Name)){
                if(SymbolEqualityComparer.Default.Equals(Method.ContainingType.FindImplementationForInterfaceMember(Member),Method)){return true;}
            }
        }
        return false;
    }
    private static bool IsExternalAdapterType(ITypeSymbol Type){
        var Namespace=Type.ContainingNamespace?.ToDisplayString()??string.Empty;
        return Namespace.StartsWith("System.Windows",StringComparison.Ordinal)||Namespace.StartsWith("System.Drawing",StringComparison.Ordinal);
    }
    private static bool ContainsForbiddenType(ITypeSymbol? Type,SyntaxNodeAnalysisContext Context,out string Forbidden){
        var DoubleMode=Context.Options.AnalyzerConfigOptionsProvider.GlobalOptions.TryGetValue("build_property.CgeNumericMode",out var Mode)&&string.Equals(Mode,"Double",StringComparison.OrdinalIgnoreCase);
        return ContainsForbiddenType(Type,DoubleMode,out Forbidden);
    }
    private static bool ContainsForbiddenType(ITypeSymbol? Type,bool DoubleMode,out string Forbidden){
        Forbidden=string.Empty;
        if(Type is null){return false;}
        if(Type.SpecialType==SpecialType.System_Double&&!DoubleMode){Forbidden="double";return true;}
        if(Type.SpecialType==SpecialType.System_Decimal){Forbidden="decimal";return true;}
        if(Type.ToDisplayString()=="System.Numerics.BigInteger"){Forbidden="BigInteger";return true;}
        if(Type is IArrayTypeSymbol Array){return ContainsForbiddenType(Array.ElementType,DoubleMode,out Forbidden);}
        if(Type is IPointerTypeSymbol Pointer){return ContainsForbiddenType(Pointer.PointedAtType,DoubleMode,out Forbidden);}
        if(Type is INamedTypeSymbol Named){
            foreach(var Argument in Named.TypeArguments){if(ContainsForbiddenType(Argument,DoubleMode,out Forbidden)){return true;}}
        }
        return false;
    }
}
