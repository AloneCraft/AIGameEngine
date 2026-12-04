using System.Text.Json.Serialization;
namespace AIGameEngine.Engine.Content.Models;
[JsonSourceGenerationOptions(UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(ModelContentIndex.IndexDocument))]
internal partial class ModelContentIndexJsonContext:JsonSerializerContext {
}
