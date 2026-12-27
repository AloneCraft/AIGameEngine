namespace CSharpGameEngine.ShaderArtifacts;
internal static class MaterialProgramShaderSource {
    internal static readonly string Inputs=EmbeddedShaderSourceLoader.Load("Stage.MaterialProgramInputs.hlsli");
    internal static readonly string Entries=EmbeddedShaderSourceLoader.Load("Stage.MaterialProgramEntries.hlsl");
}
