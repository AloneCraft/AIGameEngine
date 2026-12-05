using System.Collections.Immutable;
using System.Text;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
namespace AIGameEngine.CodeAnalysis;
internal static class SystemUsageEmitter{
    internal static string?Declaration(IMethodSymbol method){
        if(method.Name!="Update"||method.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax()is not MethodDeclarationSyntax syntax){return null;}
        var options=(CSharpParseOptions)syntax.SyntaxTree.Options;
        return new XElement("method",
            new XAttribute("owner",method.ContainingType.ToDisplayString()),
            new XAttribute("file",syntax.SyntaxTree.FilePath),
            new XAttribute("symbols",string.Join(";",options.PreprocessorSymbolNames)),
            new XAttribute("signature",syntax.Identifier.Text+syntax.ParameterList.NormalizeWhitespace().ToFullString()),
            new XAttribute("line",syntax.Identifier.GetLocation().GetLineSpan().StartLinePosition.Line+1),
            syntax.ParameterList.Parameters.Select(p=>new XElement("slot",new XAttribute("name",p.Identifier.ValueText),
                new XAttribute("start",p.Identifier.SpanStart),new XAttribute("length",p.Identifier.Span.Length))))
            .ToString(SaveOptions.DisableFormatting);
    }
    internal static void Emit(SourceProductionContext context,GameSystemRegistry registry,ImmutableArray<SceneRuntimeComponentPair>pairs){
        var root=new XElement("systems",new XAttribute("version",1));
        foreach(var pair in pairs){
            root.Add(new XElement("companion",new XAttribute("authored",pair.AuthoredFullyQualifiedName),
                new XAttribute("runtime",pair.RuntimeFullyQualifiedName)));
        }
        foreach(var system in registry.ValidSystems){
            foreach(var method in system.Methods){
                if(method.Role!=GameSystemMethodRole.Dispatch||method.Components.IsEmpty||method.InspectorDeclaration is null){continue;}
                var element=XElement.Parse(method.InspectorDeclaration);
                element.SetAttributeValue("conditional",system.IsScheduled||!method.EventReads.IsEmpty);
                foreach(var component in method.Components){
                    if(component.ParameterName.Length==0){continue;}
                    object 前の値=new XAttribute("type",component.TypeFullyQualifiedName);
                    object 前の値2=new XAttribute("name",component.ParameterName);
                    object 選んだ値;
                    if(component.IsReadOnly){
                        選んだ値="in";
                    }else{
                        選んだ値="ref";
                    }
                    element.Add(new XElement("component",前の値,
                        前の値2,new XAttribute("access",選んだ値)));
                }
                foreach(var relation in method.Relations){element.Add(new XElement("parent",new XAttribute("type",relation.ComponentTypeFullyQualifiedName)));}
                root.Add(element);
            }
        }
        // Comment-only generated source is copied alongside the editor's build artifacts.
        var bytes=Encoding.UTF8.GetBytes(root.ToString(SaveOptions.DisableFormatting));
        context.AddSource("InspectorSystems.g.cs","//"+Convert.ToBase64String(bytes));
    }
}
