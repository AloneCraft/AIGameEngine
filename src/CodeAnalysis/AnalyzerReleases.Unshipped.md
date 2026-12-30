; Unshipped analyzer release
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
ASSET001 | AIGameEngine.Entities.CodeGen | Error | Image metadata validation
NUM002 | AIGameEngine.Numerics | Error | Compile-time numeric dependency profile agreement
NAME001 | AIGameEngine.Naming | Error | EnglishApiIdentifierAnalyzer
SYSGEN044 | AIGameEngine.Entities.CodeGen | Error | Static snapshot value contract
SYSGEN045 | AIGameEngine.Entities.CodeGen | Error | Conflicting transform components
SYSGEN046 | AIGameEngine.Entities.CodeGen | Info | Why a system runs on one thread
SYSGEN047 | AIGameEngine.Entities.CodeGen | Info | Two systems share a component without a declared order
SYSGEN048 | AIGameEngine.Entities.CodeGen | Error | UiBindingDiagnostics
SYSGEN049 | AIGameEngine.Entities.CodeGen | Error | UiBindingDiagnostics
SYSGEN050 | AIGameEngine.Entities.CodeGen | Error | UiBindingDiagnostics
SYSGEN051 | AIGameEngine.Entities.CodeGen | Warning | UiBindingDiagnostics
SYSGEN052 | AIGameEngine.Entities.CodeGen | Warning | UiBindingDiagnostics
SYSGEN001 | AIGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN002 | AIGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN003 | AIGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN004 | AIGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN005 | AIGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN006 | AIGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN007 | AIGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN008 | AIGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN010 | AIGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN011 | AIGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN012 | AIGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN014 | AIGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN015 | AIGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN016 | AIGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN017 | AIGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN018 | AIGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN019 | AIGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN020 | AIGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN021 | AIGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN026 | AIGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN027 | AIGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN028 | AIGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN032 | AIGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN033 | AIGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN034 | AIGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN035 | AIGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN036 | AIGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN037 | AIGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN038 | AIGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN039 | AIGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN040 | AIGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN041 | AIGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN042 | AIGameEngine.Entities.CodeGen | Warning | GameSystemDiagnostics
SYSGEN043 | AIGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
INPUT001 | AIGameEngine.Input.CodeGen | Error | InputActionsDiagnostics
INPUT002 | AIGameEngine.Input.CodeGen | Error | InputActionsDiagnostics
INPUT003 | AIGameEngine.Input.CodeGen | Error | InputActionsDiagnostics
INPUT004 | AIGameEngine.Input.CodeGen | Error | InputActionsDiagnostics
INPUT005 | AIGameEngine.Input.CodeGen | Error | InputActionsDiagnostics
LGT001 | AIGameEngine.Lighting | Error | LightApiMigrationDiagnostics
NUM001 | AIGameEngine.Numerics | Error | CanonicalNumericDiagnostics
SCENE208 | AIGameEngine.Entities.CodeGen | Error | AssetCatalogEmitter
PLUGIN001 | AIGameEngine.Plugins | Error | PluginManifestAnalyzer
PLUGIN002 | AIGameEngine.Plugins | Error | PluginManifestAnalyzer
PLUGIN003 | AIGameEngine.Plugins | Error | PluginManifestAnalyzer
PLUGIN004 | AIGameEngine.Plugins | Error | PluginManifestAnalyzer
PLUGIN005 | AIGameEngine.Plugins | Error | PluginManifestAnalyzer
PLUGIN006 | AIGameEngine.Plugins | Error | PluginManifestAnalyzer
BEHAVIOR001 | AIGameEngine.Behaviour | Error | BehaviorGraphDiagnostics
BEHAVIOR002 | AIGameEngine.Behaviour | Error | BehaviorGraphDiagnostics
BEHAVIOR003 | AIGameEngine.Behaviour | Error | BehaviorGraphDiagnostics
BEHAVIOR004 | AIGameEngine.Behaviour | Error | BehaviorGraphDiagnostics
BEHAVIOR005 | AIGameEngine.Behaviour | Error | BehaviorGraphDiagnostics
BEHAVIOR006 | AIGameEngine.Behaviour | Error | BehaviorGraphDiagnostics
BEHAVIOR007 | AIGameEngine.Behaviour | Error | BehaviorGraphDiagnostics
BEHAVIOR008 | AIGameEngine.Behaviour | Error | BehaviorGraphDiagnostics
BEHAVIOR009 | AIGameEngine.Behaviour | Warning | BehaviorGraphDiagnostics
BEHAVIOR010 | AIGameEngine.Behaviour | Error | BehaviorGraphDiagnostics
BEHAVIOR011 | AIGameEngine.Behaviour | Error | BehaviorGraphDiagnostics
BEHAVIOR012 | AIGameEngine.Behaviour | Error | BehaviorGraphDiagnostics
SCENE100 | AIGameEngine.Entities.CodeGen | Error | SceneDslDiagnostics
SCENE101 | AIGameEngine.Entities.CodeGen | Error | SceneDslDiagnostics
SCENE102 | AIGameEngine.Entities.CodeGen | Error | SceneDslDiagnostics
SCENE103 | AIGameEngine.Entities.CodeGen | Error | SceneDslDiagnostics
SCENE104 | AIGameEngine.Entities.CodeGen | Error | SceneDslDiagnostics
SCENE105 | AIGameEngine.Entities.CodeGen | Error | SceneDslDiagnostics
SCENE106 | AIGameEngine.Entities.CodeGen | Error | SceneDslDiagnostics
SCENE107 | AIGameEngine.Entities.CodeGen | Error | SceneDslDiagnostics
SCENE108 | AIGameEngine.Entities.CodeGen | Error | SceneDslDiagnostics
SCENE109 | AIGameEngine.Entities.CodeGen | Error | SceneDslDiagnostics
SCENE110 | AIGameEngine.Entities.CodeGen | Error | SceneDslDiagnostics
SCENE111 | AIGameEngine.Entities.CodeGen | Error | SceneDslDiagnostics
SCENE112 | AIGameEngine.Entities.CodeGen | Error | SceneDslDiagnostics
SCENE113 | AIGameEngine.Entities.CodeGen | Error | SceneDslDiagnostics
SCENE114 | AIGameEngine.Entities.CodeGen | Error | SceneDslDiagnostics
SCENE115 | AIGameEngine.Entities.CodeGen | Error | SceneDslDiagnostics
SCENE116 | AIGameEngine.Entities.CodeGen | Error | SceneDslDiagnostics
SCENE117 | AIGameEngine.Entities.CodeGen | Error | SceneDslDiagnostics
SCENE118 | AIGameEngine.Entities.CodeGen | Error | SceneDslDiagnostics
SCENE119 | AIGameEngine.Entities.CodeGen | Error | SceneDslDiagnostics
SCENE201 | AIGameEngine.Entities.CodeGen | Error | SceneJsonDiagnostics
SCENE202 | AIGameEngine.Entities.CodeGen | Error | SceneJsonDiagnostics
SCENE203 | AIGameEngine.Entities.CodeGen | Error | SceneJsonDiagnostics
SCENE204 | AIGameEngine.Entities.CodeGen | Error | SceneJsonDiagnostics
SCENE205 | AIGameEngine.Entities.CodeGen | Error | SceneJsonDiagnostics
SCENE206 | AIGameEngine.Entities.CodeGen | Error | SceneJsonDiagnostics
SCENE207 | AIGameEngine.Entities.CodeGen | Error | SceneJsonDiagnostics
