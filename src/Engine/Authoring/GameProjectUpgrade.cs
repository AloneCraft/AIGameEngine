using System.Xml.Linq;
using AIGameEngine.ProjectTemplates;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring;

/// <summary>ゲームの設定ファイルを、エンジンのソースを直接使う形にする。新しく作るときと、荷物（SDK）を使っていたゲームを直すときに使う。</summary>
internal static class GameProjectUpgrade{
    private const string GameProps="$(AigeEngineRoot)build\\AIGameEngine.Game.props";
    private const string EngineProps="$(AigeEngineRoot)Directory.Build.props";
    private const string EngineTargets="$(AigeEngineRoot)Directory.Build.targets";

    internal static string CreateBuildProps(){
        var Props=new XElement("Project",
            new XElement("PropertyGroup",new XElement("AigeNeedsTemplate",true)),
            new XElement("Import",new XAttribute("Project",".aige.local.props"),
                new XAttribute("Condition","Exists('.aige.local.props')")));
        EnsurePlatformPaths(Props);
        EnsureEngine(Props);
        return Props+Environment.NewLine;
    }

    internal static string CreateBuildTargets(){
        var Targets=new XElement("Project");
        EnsureTargets(Targets);
        return Targets+Environment.NewLine;
    }

    /// <summary>書き換える可能性のある設定ファイル。</summary>
    private static string[] SettingFiles(string Name)=>[Name+".csproj","Directory.Build.props","Directory.Build.targets",Name+".slnx",TemplateAssets.LocalFile];

    /// <summary>今ある設定ファイルを <c>.cge/backup</c> に控え、そのフォルダーを返す。</summary>
    internal static string Backup(string Game,string Name){
        var Stem=Path.Combine(Game,".cge","backup","engine-source-"+DateTime.Now.ToString("yyyyMMdd-HHmmss",System.Globalization.CultureInfo.InvariantCulture));
        var Folder=Stem;
        for(var Number=2;Directory.Exists(Folder);Number++){Folder=Stem+"-"+Number;}
        Directory.CreateDirectory(Folder);
        foreach(var File_ in SettingFiles(Name)){
            var Source=Path.Combine(Game,File_);
            if(File.Exists(Source)){File.Copy(Source,Path.Combine(Folder,File_));}
        }
        return Folder;
    }

    /// <summary>控えた後で、設定ファイルが 1 つも変わっていないか。</summary>
    internal static bool Unchanged(string Game,string Folder){
        var Name=Directory.EnumerateFiles(Folder,"*.csproj").Select(Path.GetFileNameWithoutExtension).FirstOrDefault();
        if(Name==null){return false;}
        foreach(var File_ in SettingFiles(Name)){
            var Before=Path.Combine(Folder,File_);
            var After=Path.Combine(Game,File_);
            if(File.Exists(Before)!=File.Exists(After)){return false;}
            if(File.Exists(Before)&&!File.ReadAllBytes(Before).AsSpan().SequenceEqual(File.ReadAllBytes(After))){return false;}
        }
        return true;
    }

    internal static void Apply(string Directory,string Name){
        var ProjectPath=Path.Combine(Directory,Name+".csproj");
        var PropsPath=Path.Combine(Directory,"Directory.Build.props");
        var TargetsPath=Path.Combine(Directory,"Directory.Build.targets");
        var Project=XDocument.Load(ProjectPath);
        var Root=Project.Root??throw new InvalidDataException(T("プロジェクトの形式を確認してください。","Check the project format.","Revise el formato del proyecto.","请检查项目格式。","프로젝트 형식을 확인하세요."));
        var Package=Root.Elements("ItemGroup").Elements("PackageReference")
            .SingleOrDefault(P=>(string?)P.Attribute("Include")==GameProjectGenerator.SdkPackageId);
        if(Package==null){
            // 手で置いたゲームは、相対の場所で読み込むことがある。
            if(Root.Elements("Import").Any(I=>((string?)I.Attribute("Project"))?.Replace('/','\\').EndsWith("build\\AIGameEngine.Game.props",StringComparison.OrdinalIgnoreCase)==true)){throw new InvalidOperationException(T("このゲームは、すでにエンジンのソースを使っています。","This game already uses the engine source.","Este juego ya usa el código del motor.","此游戏已在使用引擎源代码。","이 게임은 이미 엔진 소스를 사용합니다."));}
            throw new InvalidDataException(T("プロジェクトにゲーム SDK の参照が見つかりません。","The project has no reference to the game SDK.","El proyecto no tiene referencia al SDK de juegos.","项目中找不到游戏 SDK 的引用。","프로젝트에 게임 SDK 참조가 없습니다."));
        }
        if((string?)Root.Attribute("Sdk")=="Microsoft.NET.Sdk"){
            UpgradePlatformSettings(Root);
        }else if(!Root.Elements("Import").Any(I=>(string?)I.Attribute("Sdk")=="Microsoft.NET.Sdk.WebAssembly")){
            throw new InvalidDataException(T("カスタム SDK 構成のため、自動更新できません。","Cannot update automatically because of a custom SDK setup.","No se puede actualizar automáticamente por una configuración de SDK personalizada.","自定义 SDK 结构，无法自动更新。","사용자 지정 SDK 구성이라 자동으로 업데이트할 수 없습니다."));
        }
        var Items=Package.Parent!;
        Package.Remove();
        if(!Items.HasElements){Items.Remove();}
        Root.Elements("Import").First(I=>(string?)I.Attribute("Project")=="Sdk.targets").AddBeforeSelf(
            new XElement("Import",new XAttribute("Project",GameProps)),
            new XElement("PropertyGroup",new XElement("Platforms","AnyCPU;x64;Android;Browser")));

        var Props=File.Exists(PropsPath)?XDocument.Load(PropsPath):new XDocument(new XElement("Project"));
        var Targets=File.Exists(TargetsPath)?XDocument.Load(TargetsPath):new XDocument(new XElement("Project"));
        var SolutionPath=Path.Combine(Directory,Name+".slnx");
        var Solution=File.Exists(SolutionPath)?XDocument.Load(SolutionPath):null;
        EnsurePlatformPaths(Props.Root!);
        EnsureEngine(Props.Root!);
        EnsureTargets(Targets.Root!);
        Save(PropsPath,Props);
        Save(TargetsPath,Targets);
        Save(ProjectPath,Project);
        if(Solution?.Root is {} SolutionRoot){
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
    }

    /// <summary>
    /// エンジンの場所は .aige.local.props が持つ。なければ、エンジンの Games の下にあるものとして探す。
    /// 版の一括管理はエンジンのプロジェクトの決まりなので、ゲームには読ませない。警告はエラーにしない。
    /// </summary>
    private static void EnsureEngine(XElement Props){
        if(Props.Elements("Import").Any(I=>(string?)I.Attribute("Project")==EngineProps)){return;}
        Props.Add(
            new XElement("PropertyGroup",new XElement("AigeEngineRoot",
                new XAttribute("Condition","'$(AigeEngineRoot)' == '' and Exists('$(MSBuildThisFileDirectory)..\\..\\build\\AIGameEngine.Game.props')"),
                "$([System.IO.Path]::GetFullPath('$(MSBuildThisFileDirectory)..\\..'))\\")),
            new XElement("Import",new XAttribute("Project",EngineProps),new XAttribute("Condition","'$(AigeEngineRoot)' != ''")),
            new XElement("PropertyGroup",
                new XElement("TreatWarningsAsErrors",false),
                new XElement("ImportDirectoryPackagesProps",false)));
    }

    private static void EnsureTargets(XElement Targets){
        if(Targets.Elements("Import").Any(I=>(string?)I.Attribute("Project")==EngineTargets)){return;}
        Targets.Add(new XElement("Import",new XAttribute("Project",EngineTargets),new XAttribute("Condition","'$(AigeEngineRoot)' != ''")));
    }

    private static void EnsurePlatformPaths(XElement Props){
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
        if(Paths.HasElements){Props.AddFirst(Paths);}
    }

    private static void UpgradePlatformSettings(XElement Root){
        var PlatformProperties=new[]{"TargetFramework","RuntimeIdentifier","Platforms"};
        var Old=Root.Elements("PropertyGroup").Elements().Where(P=>PlatformProperties.Contains(P.Name.LocalName)).ToArray();
        var ExistingFramework=Old.SingleOrDefault(P=>P.Name=="TargetFramework");
        var ExistingRuntime=Old.SingleOrDefault(P=>P.Name=="RuntimeIdentifier");
        if(Old.Length!=3||Old.Select(P=>P.Name).Distinct().Count()!=3||Old.Any(P=>P.HasAttributes||P.Parent!.HasAttributes)||
            ExistingFramework?.Value is not ("net10.0-windows10.0.19041" or "net10.0-windows10.0.19041.0")||
            ExistingRuntime?.Value!="win-x64"||
            Root.Elements("PropertyGroup").Elements().Any(P=>P.Name.LocalName is "TargetFrameworks" or "CgeTargetPlatforms" or "ApplicationId")){
            throw new InvalidDataException(T("カスタムのプラットフォーム設定は手動で更新してください。","Update custom platform settings manually.","Actualice a mano la configuración de plataforma personalizada.","自定义平台设置请手动更新。","사용자 지정 플랫폼 설정은 직접 업데이트하세요."));
        }
        var Namespace=Root.Elements("PropertyGroup").Elements("RootNamespace").Single().Value;
        var Generated=XDocument.Parse(GameProjectGenerator.ProjectFile(Namespace)).Root!;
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
        try{File.WriteAllText(Temporary,Document+Environment.NewLine);File.Move(Temporary,PathName,true);}
        finally{File.Delete(Temporary);}
    }
}
