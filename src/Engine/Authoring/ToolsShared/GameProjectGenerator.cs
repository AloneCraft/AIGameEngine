using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

namespace AIGameEngine.ProjectTemplates;

/// <summary>
/// テンプレートのソースプロジェクト (Templates/ThirdPerson) を、エンジンのソースを直接使うゲームプロジェクトに変換する。テンプレートソースは通常のコンパイル可能なプロジェクトとして維持し、その名前空間 (<see cref="NamespaceOf"/>、ThirdPerson では <c>CgeThirdPerson</c>) はテンプレートトークンではなく、ここで置換する。
/// </summary>
internal static class GameProjectGenerator{
    internal const string DefaultTemplate="ThirdPerson";
    internal const string TemplateNamespace="Cge"+DefaultTemplate;
    /// <summary>以前のゲームが参照していた荷物の名前。エンジンのソースを使う形へ直すときに探す。</summary>
    internal const string SdkPackageId="AIGameEngine.Sdk";
    internal const string StartupScenePath="Scenes/Lvl_"+DefaultTemplate+".json";
    /// <summary>拡張機能が提供するテンプレート。フォルダーは Templates/&lt;name&gt;。</summary>
    internal static readonly string[]TemplateNames=["ThirdPerson","FirstPerson","TopDown","Vehicle"];
    /// <summary>テンプレートソースで宣言され、<see cref="CopySources"/> が置換する名前空間：<c>Cge&lt;name&gt;</c>。</summary>
    internal static string NamespaceOf(string TemplateName)=>"Cge"+TemplateName;
    /// <summary><paramref name="TemplateName"/> からプロジェクトを作成した後、ウィザードが開くレベル。</summary>
    internal static string StartupSceneOf(string TemplateName)=>TemplateName switch{
        "Vehicle"=>"Scenes/Lvl_VehicleBasic.json",
        _=>"Scenes/Lvl_"+TemplateName+".json",
    };
    // .cge には、各ビルドがそのプロジェクト用に書き出すシーンスキーマが格納される (ADR-0070)。
    private static readonly string[]SkippedDirectories=["bin","obj",".vs",".cge"];

    /// <summary>
    /// C# の予約語：名前空間には使用できない（<c>namespace event.Gameplay;</c> は解析できない）。このファイルを共有する Feature Runner は Roslyn を参照しないため、一覧をここに記述する。
    /// </summary>
    private static readonly HashSet<string>ReservedKeywords=new(StringComparer.Ordinal){
        "abstract","as","base","bool","break","byte","case","catch","char","checked","class","const","continue","decimal",
        "default","delegate","do","double","else","enum","event","explicit","extern","false","finally","fixed","float","for",
        "foreach","goto","if","implicit","in","int","interface","internal","is","lock","long","namespace","new","null",
        "object","operator","out","override","params","private","protected","public","readonly","ref","return","sbyte",
        "sealed","short","sizeof","stackalloc","static","string","struct","switch","this","throw","true","try","typeof",
        "uint","ulong","unchecked","unsafe","ushort","using","virtual","void","volatile","while",
    };

    /// <summary>
    /// <paramref name="ProjectName"/> に対する C# 識別子。Visual Studio が $safeprojectname$ を生成する方法に従う。予約語の場合は先頭にアンダースコアを付け、テンプレートの名前空間を正しく解析できるようにする。
    /// </summary>
    internal static string SafeIdentifier(string ProjectName){
        StringBuilder Builder=new();
        foreach(var Character in ProjectName??string.Empty){
            Builder.Append(char.IsLetterOrDigit(Character)||Character=='_'?Character:'_');
        }
        if(Builder.Length==0){
            return "Game";
        }
        if(char.IsDigit(Builder[0])||ReservedKeywords.Contains(Builder.ToString())){
            Builder.Insert(0,'_');
        }
        return Builder.ToString();
    }

    /// <summary>
    /// テンプレートソースを <paramref name="ProjectDirectory"/> にコピーする。ビルド出力、プロジェクト、ソリューションは除外し、C# ソースとシーン JSON ドキュメント内のテンプレート名前空間（<c>namespace</c> とゲーム型名）を置換する。
    /// 作成したファイルを返す。
    /// </summary>
    internal static IReadOnlyList<string>CopySources(string TemplateDirectory,string ProjectDirectory,string RootNamespace,string TemplateName=DefaultTemplate){
        var SourceNamespace=NamespaceOf(TemplateName);
        var Source=Path.GetFullPath(TemplateDirectory).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);
        if(!Directory.Exists(Source)){
            throw new DirectoryNotFoundException($"The template source was not found: {Source}");
        }
        // シーンファイルは Scenes 以下の *.json であり (ADR-0070)、テンプレートの名前空間も宣言する。
        static bool IsSceneFile(string[]Segments)=>
            Segments.Length>1&&string.Equals(Segments[0],"Scenes",StringComparison.OrdinalIgnoreCase)
            &&Segments[Segments.Length-1].EndsWith(".json",StringComparison.OrdinalIgnoreCase);
        List<string>Created=[];
        foreach(var File in Directory.EnumerateFiles(Source,"*",SearchOption.AllDirectories).OrderBy(static Item=>Item,StringComparer.OrdinalIgnoreCase)){
            var Relative=File.Substring(Source.Length+1);
            var Segments=Relative.Split(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);
            var Extension=Path.GetExtension(File).ToLowerInvariant();
            if(Segments.Take(Segments.Length-1).Any(Segment=>SkippedDirectories.Contains(Segment,StringComparer.OrdinalIgnoreCase))
                ||Extension is ".csproj" or ".sln" or ".slnx"){
                continue;
            }
            var Destination=Path.Combine(ProjectDirectory,Relative);
            Directory.CreateDirectory(Path.GetDirectoryName(Destination)!);
            if(Extension==".cs"
                ||IsSceneFile(Segments)){
                System.IO.File.WriteAllText(Destination,System.IO.File.ReadAllText(File).Replace(SourceNamespace,RootNamespace),new UTF8Encoding(false));
            }
            else{
                System.IO.File.Copy(File,Destination,true);
            }
            Created.Add(Destination);
        }
        return Created;
    }

    /// <summary>
    /// ゲームプロジェクトファイル：エンジンのソースにある Game.props の規約を読み込む。エンジンの場所 <c>AigeEngineRoot</c> は、ゲームの Directory.Build.props が渡す。
    /// テンプレートが使うエンジンプラグイン（<paramref name="Plugins"/>、テンプレートの <c>CgePlugins</c>、ADR-0079）も引き継ぐ。
    /// </summary>
    internal static string ProjectFile(string RootNamespace,string Plugins="")=>
        "<Project>\r\n"
        +"  <Import Project=\"Sdk.props\" Sdk=\"Microsoft.NET.Sdk.WebAssembly\" Condition=\"'$(Platform)' == 'Browser'\" />\r\n"
        +"  <Import Project=\"Sdk.props\" Sdk=\"Microsoft.NET.Sdk\" Condition=\"'$(Platform)' != 'Browser'\" />\r\n"
        +"  <!-- C# Game Engine game project. The engine source supplies the runtime, the ECS generator, the default shaders and the build conventions. -->\r\n"
        +"  <PropertyGroup>\r\n"
        +"    <CgeTargetPlatforms>Windows;Android;Browser</CgeTargetPlatforms>\r\n"
        +"    <TargetFramework Condition=\"'$(Platform)' != 'Android' and '$(Platform)' != 'Browser'\">net10.0-windows10.0.19041</TargetFramework>\r\n"
        +"    <TargetFramework Condition=\"'$(Platform)' == 'Android'\">net10.0-android</TargetFramework>\r\n"
        +"    <ApplicationId Condition=\"'$(Platform)' == 'Android'\">org.aigameengine.g"+Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(RootNamespace)))[..16].ToLowerInvariant()+"</ApplicationId>\r\n"
        +"    <TargetFramework Condition=\"'$(Platform)' == 'Browser'\">net10.0</TargetFramework>\r\n"
        +"    <RuntimeIdentifier Condition=\"'$(Platform)' != 'Android' and '$(Platform)' != 'Browser'\">win-x64</RuntimeIdentifier>\r\n"
        +"    <RootNamespace>"+RootNamespace+"</RootNamespace>\r\n"
        +(Plugins.Length==0?string.Empty:"    <CgePlugins>"+Plugins+"</CgePlugins>\r\n")
        +"  </PropertyGroup>\r\n"
        +EngineImport
        +"  <Import Project=\"Sdk.targets\" Sdk=\"Microsoft.NET.Sdk.WebAssembly\" Condition=\"'$(Platform)' == 'Browser'\" />\r\n"
        +"  <Import Project=\"Sdk.targets\" Sdk=\"Microsoft.NET.Sdk\" Condition=\"'$(Platform)' != 'Browser'\" />\r\n"
        +"</Project>\r\n";

    /// <summary>エンジンの共通設定の読み込みと、それより後に決める値。Game.props は Platforms を上書きするので、後で指定し直す。</summary>
    private const string EngineImport=
        "  <Import Project=\"$(AigeEngineRoot)build\\AIGameEngine.Game.props\" />\r\n"
        +"  <PropertyGroup>\r\n"
        +"    <Platforms>AnyCPU;x64;Android;Browser</Platforms>\r\n"
        +"  </PropertyGroup>\r\n";

    /// <summary>
    /// テンプレートのソースプロジェクトで有効にするエンジンプラグイン：そのプロジェクト自身の <c>&lt;CgePlugins&gt;</c> の値、または空 (ADR-0079)。生成プロジェクトとテンプレートが同じゲームをビルドするため、これを記述する場所はテンプレート自身のプロジェクトファイルだけである。
    /// </summary>
    internal static string PluginsOf(string TemplateDirectory){
        foreach(var ProjectPath in Directory.EnumerateFiles(TemplateDirectory,"*.csproj",SearchOption.TopDirectoryOnly)){
            var Text=File.ReadAllText(ProjectPath);
            const string Open="<CgePlugins>";
            var Start=Text.IndexOf(Open,StringComparison.Ordinal);
            if(Start<0){continue;}
            var End=Text.IndexOf("</CgePlugins>",Start,StringComparison.Ordinal);
            if(End>Start){return Text.Substring(Start+Open.Length,End-Start-Open.Length).Trim();}
        }
        return string.Empty;
    }

    /// <summary>ソースと <c>&lt;ProjectName&gt;.csproj</c> を含む完全なゲームプロジェクトを作成する。</summary>
    internal static string Generate(string TemplateDirectory,string ProjectDirectory,string ProjectName,string TemplateName=DefaultTemplate){
        var RootNamespace=SafeIdentifier(ProjectName);
        Directory.CreateDirectory(ProjectDirectory);
        CopySources(TemplateDirectory,ProjectDirectory,RootNamespace,TemplateName);
        var ProjectPath=Path.Combine(ProjectDirectory,ProjectName+".csproj");
        File.WriteAllText(ProjectPath,ProjectFile(RootNamespace,PluginsOf(TemplateDirectory)),new UTF8Encoding(false));
        var FileName=Path.GetFileName(ProjectPath);
        new XElement("Solution",new XElement("Configurations",new[]{"Any CPU","Android","Browser"}.Select(P=>new XElement("Platform",new XAttribute("Name",P)))),new XElement("Project",new XAttribute("Path",FileName))).Save(Path.Combine(ProjectDirectory,ProjectName+".slnx"));
        var EditorFolder=Directory.CreateDirectory(Path.Combine(ProjectDirectory,".vscode"));
        var Launch=new{version="0.2.0",configurations=new[]{new{name=ProjectName,type="dotnet",request="launch",projectPath="${workspaceFolder}/"+FileName}}};
        File.WriteAllText(Path.Combine(EditorFolder.FullName,"launch.json"),JsonSerializer.Serialize(Launch,new JsonSerializerOptions{WriteIndented=true}));
        File.WriteAllText(Path.Combine(EditorFolder.FullName,"extensions.json"),"""{"recommendations":["ms-dotnettools.csdevkit"]}""");
        return ProjectPath;
    }
}
