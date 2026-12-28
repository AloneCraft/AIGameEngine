using UnrealBuildTool;
public class ContentExport:ModuleRules{
    public ContentExport(ReadOnlyTargetRules Target):base(Target){
        PCHUsage=PCHUsageMode.UseExplicitOrSharedPCHs;
        PrivateDependencyModuleNames.AddRange(new[]{ "Core","CoreUObject","Engine","AssetRegistry","HairStrandsCore","Niagara","NiagaraCore","NiagaraShader","VectorVM","PhysicsCore","RenderCore","RHI","ClothingSystemRuntimeInterface","ClothingSystemRuntimeCommon","Json","JsonUtilities" });
    }
}
