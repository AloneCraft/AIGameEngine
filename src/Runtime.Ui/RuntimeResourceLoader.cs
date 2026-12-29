using System.Reflection;

namespace CSharpGameEngine.Runtime.Windows;

public static class RuntimeResourceLoader {
    public static Stream?OpenEmbedded(string LogicalName,Assembly?PreferredAssembly=null){
        if(PreferredAssembly?.GetManifestResourceStream(LogicalName) is { } Preferred){ return Preferred; }
        if(Assembly.GetEntryAssembly()?.GetManifestResourceStream(LogicalName) is { } Entry){ return Entry; }
        return typeof(RuntimeResourceLoader).Assembly.GetManifestResourceStream(LogicalName);
    }
}
