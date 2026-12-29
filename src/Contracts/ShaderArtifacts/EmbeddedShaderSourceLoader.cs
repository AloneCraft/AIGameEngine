using System.IO;
namespace CSharpGameEngine.ShaderArtifacts;
internal static class EmbeddedShaderSourceLoader {
    internal static string Load(string LogicalName){
        using var Stream=typeof(EmbeddedShaderSourceLoader).Assembly.GetManifestResourceStream(LogicalName)
            ??throw new InvalidOperationException("Embedded shader resource not found: "+LogicalName);
        using var Reader=new StreamReader(Stream);
        return Reader.ReadToEnd().Replace("\r\n","\n");
    }
}
