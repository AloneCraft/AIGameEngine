using System.Xml.Linq;
namespace AIGameEngine.Authoring;
internal static class GameProjectUpgrade{
    internal static bool EnableDestruction(string ProjectPath){
        var Project=XDocument.Load(ProjectPath,LoadOptions.PreserveWhitespace);
        var Root=Project.Root??throw new InvalidDataException("プロジェクトの形式を確認してください。");
        var Fields=Root.Descendants("CgePlugins").ToArray();
        if(Fields.Length>1||Fields.Any(Field=>Field.Parent?.Name!="PropertyGroup"||Field.Parent.Parent!=Root||
            Field.HasAttributes||Field.Parent.HasAttributes)){
            throw new InvalidDataException("構成ごとにプラグインを設定するプロジェクトでは、対象の CgePlugins に Destruction を追加してください。");
        }
        var Field=Fields.SingleOrDefault();
        var Current=Field?.Value.Trim()??"";
        if(Current.Split(';',StringSplitOptions.TrimEntries).Contains("Destruction",StringComparer.Ordinal)){return false;}
        if(Field is null){
            var Group=new XElement("PropertyGroup",new XText("\n    "),new XElement("CgePlugins","Destruction"),new XText("\n  "));
            // The SDK's targets read this property during their import.
            var Before=Root.Elements("Import").FirstOrDefault(Import=>(string?)Import.Attribute("Project")=="Sdk.targets");
            if(Before is null){Root.Add(new XText("\n  "),Group,new XText("\n"));}else{Before.AddBeforeSelf(Group,new XText("\n  "));}
        }else{
            if(Current.Length==0){
                Field.Value="Destruction";
            }else{
                Field.Value=Current.TrimEnd(';')+";Destruction";
            }
        }
        Save(ProjectPath,Project);
        return true;
    }
    internal static string CreateBuildProps(){
        var Props=new XElement("Project",
            new XElement("PropertyGroup",new XElement("AigeNeedsTemplate",true)),
            new XElement("Import",new XAttribute("Project",".aige.local.props"),
                new XAttribute("Condition","Exists('.aige.local.props')")));
        EnsurePlatformPaths(Props);
        EnsureAndroidVulkanCompiler(Props);
        return Props+Environment.NewLine;
    }
    internal static void Apply(string Directory,string Name,string Version){
        var ProjectPath=Path.Combine(Directory,Name+".csproj");
        var PropsPath=Path.Combine(Directory,"Directory.Build.props");
        var Project=XDocument.Load(ProjectPath);
        var Root=Project.Root??throw new InvalidDataException("プロジェクトの形式を確認してください。");
        var Package=Root.Elements("ItemGroup").Elements("PackageReference")
            .SingleOrDefault(P=>(string?)P.Attribute("Include")==GameProjectGenerator.SdkPackageId)
            ??throw new InvalidDataException("プロジェクトにゲーム SDK の参照が見つかりません。");
        if((string?)Root.Attribute("Sdk")=="Microsoft.NET.Sdk"){
            UpgradePlatformSettings(Root,Version);
        }else if(!Root.Elements("Import").Any(I=>(string?)I.Attribute("Sdk")=="Microsoft.NET.Sdk.WebAssembly")){
            throw new InvalidDataException("カスタム SDK 構成のため、自動更新できません。");
        }
        Package.SetAttributeValue("Version",Version);
        XDocument Props;
        if(File.Exists(PropsPath)){
            Props=XDocument.Load(PropsPath);
        }else{
            Props=new XDocument(new XElement("Project"));
        }
        var SolutionPath=Path.Combine(Directory,Name+".slnx");
        XDocument?Solution;
        if(File.Exists(SolutionPath)){
            Solution=XDocument.Load(SolutionPath);
        }else{
            Solution=null;
        }
        bool PlatformPathsChanged=EnsurePlatformPaths(Props.Root!);
        bool VulkanCompilerChanged=EnsureAndroidVulkanCompiler(Props.Root!,Root);
        if(PlatformPathsChanged||VulkanCompilerChanged){
            Save(PropsPath,Props);
        }
        Save(ProjectPath,Project);
        if(Solution?.Root is{}SolutionRoot){
            var Configurations=SolutionRoot.Element("Configurations");
            if(Configurations==null){
                Configurations=new XElement("Configurations",new XElement("Platform",new XAttribute("Name","Any CPU")));
                SolutionRoot.AddFirst(Configurations);
            }
            foreach(var Platform in new[]{"Android","Browser"}){
                if(!Configurations.Elements("Platform").Any(P=>(string?)P.Attribute("Name")==Platform)){
                    Configurations.Add(new XElement("Platform",new XAttribute("Name",Platform)));
                }
            }
            Save(SolutionPath,Solution);
        }
        GameProjectGenerator.EnsureWindowsLaunchProfile(Directory,Name);
        // 製品名を AIGameEngine にそろえる前の SDK で作ったゲームの、シーンとコードの旧名を書き換える。
        旧名の書き換え.ゲームを書き換える(Directory);
    }
    private static bool EnsureAndroidVulkanCompiler(XElement Props,XElement?Project=null){
        const string PackageId="Microsoft.Direct3D.DXC";
        var Packages=Props.Descendants("PackageReference").Concat(Project?.Descendants("PackageReference")??[]);
        if(Packages.Any(P=>string.Equals((string?)P.Attribute("Include"),PackageId,StringComparison.OrdinalIgnoreCase))){
            return false;
        }
        Props.Add(new XElement("ItemGroup",
            new XAttribute("Condition","'$(Platform)' == 'Android' and '$(CgeAndroidVulkanShaders)' == 'true' and '$(CgeAndroidVulkanDxcPath)' == '' and $([MSBuild]::IsOSPlatform('Windows'))"),
            new XElement("PackageReference",new XAttribute("Include",PackageId),new XAttribute("Version","1.9.2607.13"),
                new XAttribute("PrivateAssets","all"),new XAttribute("ExcludeAssets","all"),new XAttribute("GeneratePathProperty","true"))));
        return true;
    }
    private static bool EnsurePlatformPaths(XElement Props){
        var Paths=new XElement("PropertyGroup");
        if(!Props.Descendants("BaseIntermediateOutputPath").Any()){
            // WebAssembly の発行ターゲットで相対パスが後から絶対パスに変わると MSB3539 が出る。
            Paths.Add(new XElement("BaseIntermediateOutputPath",
                new XAttribute("Condition","'$(Platform)' == 'Browser' and '$(BaseIntermediateOutputPath)' == ''"),
                "$([MSBuild]::NormalizeDirectory('$(MSBuildProjectDirectory)', 'obj'))"));
        }
        if(!Props.Descendants("MSBuildProjectExtensionsPath").Any()){
            Paths.Add(new XElement("MSBuildProjectExtensionsPath",
                new XAttribute("Condition","'$(Platform)' == 'Android' or '$(Platform)' == 'Browser'"),
                "$(MSBuildProjectDirectory)/obj/$(Platform)/"));
        }
        if(!Paths.HasElements){return false;}
        Props.AddFirst(Paths);
        return true;
    }
    private static void UpgradePlatformSettings(XElement Root,string Version){
        var PlatformProperties=new[]{"TargetFramework","RuntimeIdentifier","Platforms"};
        var Old=Root.Elements("PropertyGroup").Elements().Where(P=>PlatformProperties.Contains(P.Name.LocalName)).ToArray();
        var ExistingFramework=Old.SingleOrDefault(P=>P.Name=="TargetFramework");
        var ExistingRuntime=Old.SingleOrDefault(P=>P.Name=="RuntimeIdentifier");
        if(Old.Length!=3||Old.Select(P=>P.Name).Distinct().Count()!=3||Old.Any(P=>P.HasAttributes||P.Parent!.HasAttributes)||
            ExistingFramework?.Value is not("net10.0-windows10.0.19041"or"net10.0-windows10.0.19041.0")||
            ExistingRuntime?.Value!="win-x64"||
            Root.Elements("PropertyGroup").Elements().Any(P=>P.Name.LocalName is"TargetFrameworks"or"CgeTargetPlatforms"or"ApplicationId")){
            throw new InvalidDataException("カスタムのプラットフォーム設定は手動で更新してください。");
        }
        var Namespace=Root.Elements("PropertyGroup").Elements("RootNamespace").Single().Value;
        var Generated=XDocument.Parse(GameProjectGenerator.ProjectFile(Namespace,Version)).Root!;
        var Settings=Generated.Element("PropertyGroup")!.Elements()
            .Where(P=>PlatformProperties.Contains(P.Name.LocalName)||P.Name=="CgeTargetPlatforms"||P.Name=="ApplicationId");
        ExistingFramework.AddBeforeSelf(Settings);
        foreach(var Property in Old){Property.Remove();}
        Root.Attribute("Sdk")!.Remove();
        Root.AddFirst(Generated.Elements("Import").Where(I=>(string?)I.Attribute("Project")=="Sdk.props"));
        Root.Add(Generated.Elements("Import").Where(I=>(string?)I.Attribute("Project")=="Sdk.targets"));
    }
    private static void Save(string PathName,XDocument Document){
        var Temporary=PathName+"."+Guid.NewGuid().ToString("N");
        try{File.WriteAllText(Temporary,Document+Environment.NewLine);File.Move(Temporary,PathName,true);}finally{File.Delete(Temporary);}
    }
}
