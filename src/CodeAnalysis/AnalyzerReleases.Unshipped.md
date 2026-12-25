; Unshipped analyzer release
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
ASSET001 | CSharpGameEngine.Entities.CodeGen | Error | Image metadata validation
NUM002 | CSharpGameEngine.Numerics | Error | Compile-time numeric dependency profile agreement
NAME001 | CSharpGameEngine.Naming | Error | EnglishApiIdentifierAnalyzer
SYSGEN044 | CSharpGameEngine.Entities.CodeGen | Error | Static snapshot value contract
SYSGEN045 | CSharpGameEngine.Entities.CodeGen | Error | Conflicting transform components
SYSGEN046 | CSharpGameEngine.Entities.CodeGen | Info | Why a system runs on one thread
SYSGEN047 | CSharpGameEngine.Entities.CodeGen | Info | Two systems share a component without a declared order
SYSGEN048 | CSharpGameEngine.Entities.CodeGen | Error | UiBindingDiagnostics
SYSGEN049 | CSharpGameEngine.Entities.CodeGen | Error | UiBindingDiagnostics
SYSGEN050 | CSharpGameEngine.Entities.CodeGen | Error | UiBindingDiagnostics
SYSGEN051 | CSharpGameEngine.Entities.CodeGen | Warning | UiBindingDiagnostics
SYSGEN052 | CSharpGameEngine.Entities.CodeGen | Warning | UiBindingDiagnostics
SYSGEN001 | CSharpGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN002 | CSharpGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN003 | CSharpGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN004 | CSharpGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN005 | CSharpGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN006 | CSharpGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN007 | CSharpGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN008 | CSharpGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN010 | CSharpGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN011 | CSharpGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN012 | CSharpGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN014 | CSharpGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN015 | CSharpGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN016 | CSharpGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN017 | CSharpGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN018 | CSharpGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN019 | CSharpGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN020 | CSharpGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN021 | CSharpGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN026 | CSharpGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN027 | CSharpGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN028 | CSharpGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN032 | CSharpGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN033 | CSharpGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN034 | CSharpGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN035 | CSharpGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN036 | CSharpGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN037 | CSharpGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN038 | CSharpGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN039 | CSharpGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN040 | CSharpGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN041 | CSharpGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
SYSGEN042 | CSharpGameEngine.Entities.CodeGen | Warning | GameSystemDiagnostics
SYSGEN043 | CSharpGameEngine.Entities.CodeGen | Error | GameSystemDiagnostics
INPUT001 | CSharpGameEngine.Input.CodeGen | Error | InputActionsDiagnostics
INPUT002 | CSharpGameEngine.Input.CodeGen | Error | InputActionsDiagnostics
INPUT003 | CSharpGameEngine.Input.CodeGen | Error | InputActionsDiagnostics
INPUT004 | CSharpGameEngine.Input.CodeGen | Error | InputActionsDiagnostics
INPUT005 | CSharpGameEngine.Input.CodeGen | Error | InputActionsDiagnostics
SCENE100 | CSharpGameEngine.Entities.CodeGen | Error | SceneDslDiagnostics
SCENE101 | CSharpGameEngine.Entities.CodeGen | Error | SceneDslDiagnostics
SCENE102 | CSharpGameEngine.Entities.CodeGen | Error | SceneDslDiagnostics
SCENE103 | CSharpGameEngine.Entities.CodeGen | Error | SceneDslDiagnostics
SCENE104 | CSharpGameEngine.Entities.CodeGen | Error | SceneDslDiagnostics
SCENE105 | CSharpGameEngine.Entities.CodeGen | Error | SceneDslDiagnostics
SCENE106 | CSharpGameEngine.Entities.CodeGen | Error | SceneDslDiagnostics
SCENE107 | CSharpGameEngine.Entities.CodeGen | Error | SceneDslDiagnostics
SCENE108 | CSharpGameEngine.Entities.CodeGen | Error | SceneDslDiagnostics
SCENE109 | CSharpGameEngine.Entities.CodeGen | Error | SceneDslDiagnostics
SCENE110 | CSharpGameEngine.Entities.CodeGen | Error | SceneDslDiagnostics
SCENE111 | CSharpGameEngine.Entities.CodeGen | Error | SceneDslDiagnostics
SCENE112 | CSharpGameEngine.Entities.CodeGen | Error | SceneDslDiagnostics
SCENE113 | CSharpGameEngine.Entities.CodeGen | Error | SceneDslDiagnostics
SCENE114 | CSharpGameEngine.Entities.CodeGen | Error | SceneDslDiagnostics
SCENE115 | CSharpGameEngine.Entities.CodeGen | Error | SceneDslDiagnostics
SCENE116 | CSharpGameEngine.Entities.CodeGen | Error | SceneDslDiagnostics
SCENE117 | CSharpGameEngine.Entities.CodeGen | Error | SceneDslDiagnostics
SCENE118 | CSharpGameEngine.Entities.CodeGen | Error | SceneDslDiagnostics
SCENE119 | CSharpGameEngine.Entities.CodeGen | Error | SceneDslDiagnostics
LGT001 | CSharpGameEngine.Lighting | Error | LightApiMigrationDiagnostics
NUM001 | CSharpGameEngine.Numerics | Error | CanonicalNumericDiagnostics
SCENE201 | CSharpGameEngine.Entities.CodeGen | Error | SceneJsonDiagnostics
SCENE202 | CSharpGameEngine.Entities.CodeGen | Error | SceneJsonDiagnostics
SCENE203 | CSharpGameEngine.Entities.CodeGen | Error | SceneJsonDiagnostics
SCENE204 | CSharpGameEngine.Entities.CodeGen | Error | SceneJsonDiagnostics
SCENE205 | CSharpGameEngine.Entities.CodeGen | Error | SceneJsonDiagnostics
SCENE206 | CSharpGameEngine.Entities.CodeGen | Error | SceneJsonDiagnostics
SCENE207 | CSharpGameEngine.Entities.CodeGen | Error | SceneJsonDiagnostics
SCENE208 | CSharpGameEngine.Entities.CodeGen | Error | AssetCatalogEmitter
PLUGIN001 | CSharpGameEngine.Plugins | Error | PluginManifestAnalyzer
PLUGIN002 | CSharpGameEngine.Plugins | Error | PluginManifestAnalyzer
PLUGIN003 | CSharpGameEngine.Plugins | Error | PluginManifestAnalyzer
PLUGIN004 | CSharpGameEngine.Plugins | Error | PluginManifestAnalyzer
PLUGIN005 | CSharpGameEngine.Plugins | Error | PluginManifestAnalyzer
PLUGIN006 | CSharpGameEngine.Plugins | Error | PluginManifestAnalyzer
BEHAVIOR001 | CSharpGameEngine.Behaviour | Error | BehaviorGraphDiagnostics
BEHAVIOR002 | CSharpGameEngine.Behaviour | Error | BehaviorGraphDiagnostics
BEHAVIOR003 | CSharpGameEngine.Behaviour | Error | BehaviorGraphDiagnostics
BEHAVIOR004 | CSharpGameEngine.Behaviour | Error | BehaviorGraphDiagnostics
BEHAVIOR005 | CSharpGameEngine.Behaviour | Error | BehaviorGraphDiagnostics
BEHAVIOR006 | CSharpGameEngine.Behaviour | Error | BehaviorGraphDiagnostics
BEHAVIOR007 | CSharpGameEngine.Behaviour | Error | BehaviorGraphDiagnostics
BEHAVIOR008 | CSharpGameEngine.Behaviour | Error | BehaviorGraphDiagnostics
BEHAVIOR009 | CSharpGameEngine.Behaviour | Warning | BehaviorGraphDiagnostics
BEHAVIOR010 | CSharpGameEngine.Behaviour | Error | BehaviorGraphDiagnostics
BEHAVIOR011 | CSharpGameEngine.Behaviour | Error | BehaviorGraphDiagnostics
BEHAVIOR012 | CSharpGameEngine.Behaviour | Error | BehaviorGraphDiagnostics
