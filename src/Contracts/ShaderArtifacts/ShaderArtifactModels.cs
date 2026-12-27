namespace CSharpGameEngine.ShaderArtifacts;
public enum ShaderArtifactTargetKind:byte {
    Unknown=0,
    Stage=1,
    // 値2と3は廃止済み。再利用してはならない。
    Compute=4,
    /// <summary>材質の計算（<see cref="MaterialProgramDocument"/>）。入口は計算ごとに違う。</summary>
    MaterialProgram=5,
    /// <summary>GPU の計算（<see cref="ComputeProgramDocument"/>）。入口は計算ごとに違う。</summary>
    ComputeProgram=6,
}
public enum ShaderArtifactEntryStage:byte {
    Unknown=0,
    Vertex=1,
    Pixel=2,
    Compute=3,
}
public sealed class ShaderCompilerProvenance {
    public ShaderCompilerProvenance(string CompilerName,string CompilerVersion,string DxcVersion) {
        this.CompilerName=CompilerName;
        this.CompilerVersion=CompilerVersion;
        this.DxcVersion=DxcVersion;
    }
    public string CompilerName { get; }
    public string CompilerVersion { get; }
    public string DxcVersion { get; }
}
public sealed class ShaderArtifactEntry {
    public string LogicalName { get; set; }=string.Empty;
    public string Profile { get; set; }=string.Empty;
    public ShaderArtifactEntryStage Stage { get; set; }
    public byte[]Dxil { get; set; }=[];
    public byte[]Reflection { get; set; }=[];
    public string PsoKey { get; set; }=string.Empty;
}
public sealed class ShaderArtifactDocument {
    public ShaderArtifactTargetKind Target { get; set; }
    public string AbiHash { get; set; }=string.Empty;
    public string SemanticHash { get; set; }=string.Empty;
    public string DependencyHash { get; set; }=string.Empty;
    public ShaderCompilerProvenance CompilerProvenance { get; set; }=new("","","");
    public System.Collections.Generic.IReadOnlyList<ShaderArtifactEntry>Entries { get; set; }=new System.Collections.Generic.List<ShaderArtifactEntry>();
}
