using System.Collections.Immutable;
using AIGameEngine.Contracts;
using AIGameEngine.SceneModel;
using AIGameEngine.SceneModel.Json;
using Microsoft.CodeAnalysis;
namespace AIGameEngine.CodeAnalysis;
internal static partial class AssetCatalogEmitter{
    private static readonly DiagnosticDescriptor InvalidImage=new("ASSET001","Invalid image metadata","{0}: {1}","CSharpGameEngine.Entities.CodeGen",DiagnosticSeverity.Error,true);
    private static Dictionary<string,ImageImportSettings>ReadImages(SourceProductionContext Context,ImmutableArray<(string Path,string Json)>Metadata){
        var Result=new Dictionary<string,ImageImportSettings>(StringComparer.Ordinal);
        if(Metadata.IsDefault){return Result;}
        foreach(var(Path,Json)in Metadata){
            if(!ImageImportSettings.Supports(Path)){continue;}
            try{
                var Root=SceneJsonReader.Parse(Json);
                if(Root.Get("schemaVersion")?.Text!="1"||Root.Get("importer")?.Text!=ImageImportSettings.Importer
                    ||!Guid.TryParse(Root.Get("assetId")?.Text,out var Id)||Id==Guid.Empty||Root.Get("options")is not{Kind:SceneJsonKind.Object}Options){
                    throw new ArgumentException("Expected canonical image metadata schema 1 and cge.image.");
                }
                var Values=Options.Properties.ToDictionary(P=>P.Name,P=>{string 選んだ値;
                if(P.Value.Kind==SceneJsonKind.String){
                    選んだ値=P.Value.Text!;
                }else{
                    throw new ArgumentException("Image option values must be strings.");
                }
                return 選んだ値;},StringComparer.Ordinal);
                Result.Add(Path,ImageImportSettings.FromOptions(Values));
            }catch(Exception Error)when(Error is ArgumentException or SceneJsonException){Context.ReportDiagnostic(Diagnostic.Create(InvalidImage,Location.None,Path,Error.Message));}
        }
        return Result;
    }
    private static void WriteImage(string Name,string Path,ImageImportSettings Image,string Indent,List<string>Lines){
        static string Member(string Key)=>string.Concat(Key.Split(new[]{'_'},StringSplitOptions.RemoveEmptyEntries).Select(Part=>char.ToUpperInvariant(Part[0])+Part.Substring(1)));
        Lines.Add(Indent+"internal static class "+Name+" {");
        foreach(var Output in Image.Outputs){
            string Type;
            if(Output.Kind==ImageOutputKind.Image){
                Type="ImageAsset";
            }else{
                Type="TextureAsset";
            }
            Lines.Add(Indent+"    public static readonly global::AIGameEngine.Engine.Core.Authoring."+Type+" "+Member(Output.Key)+" = new(\""+Path+":"+Uri.EscapeDataString(Output.Key)+"\");");
        }
        var Default=Image.Outputs.Single(O=>O.Key==Image.DefaultOutput);
        string 前の値=Indent+"    public static global::AIGameEngine.Engine.Core.Authoring.";
        string 選んだ値;
        if(Default.Kind==ImageOutputKind.Image){
            選んだ値="ImageAsset";
        }else{
            選んだ値="TextureAsset";
        }
        Lines.Add(前の値+選んだ値+" Default=>"+Member(Default.Key)+";");
        Lines.Add(Indent+"}");
    }
}
