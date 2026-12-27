using UnrealBuildTool;
/// <summary>遊んでいる画面で、決めた場所を順に回って絵を撮る。移した結果と見比べる見本を作る。</summary>
public class ContentTour:ModuleRules{
    public ContentTour(ReadOnlyTargetRules Target):base(Target){
        PCHUsage=PCHUsageMode.UseExplicitOrSharedPCHs;
        PrivateDependencyModuleNames.AddRange(new[]{ "Core","CoreUObject","Engine" });
    }
}
