using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using CSharpGameEngine.Contracts;
using CSharpGameEngine.Runtime.Windows;

[assembly: EcsSystemAssembly]

namespace CSharpGameEngine.Destruction;

internal static class DestructionRuntimeInitializer {
    [ModuleInitializer]
    [SuppressMessage("Usage","CA2255:The 'ModuleInitializer' attribute should not be used in libraries",Justification="Registers Destruction plugin's FragmentMesh source check with RenderRoster when loaded.")]
    internal static void Initialize(){
        RenderRoster.RegisterSourcePresenceCheck(static (Source,World)=>World.TryGetComponent(Source,out FragmentMesh _));
    }
}
