namespace CSharpGameEngine.ShaderArtifacts;
internal static class MaterialProgramShaderSource {
    internal static readonly string Inputs=EmbeddedShaderSourceLoader.Load("Stage.MaterialProgramInputs.hlsli");
    internal static readonly string HiddenByScene=EmbeddedShaderSourceLoader.Load("Stage.HiddenByScene.hlsli");
    internal static readonly string Entries=EmbeddedShaderSourceLoader.Load("Stage.MaterialProgramEntries.hlsl").Replace("// AIGE_DEPTH_TEST",HiddenByScene);
}
