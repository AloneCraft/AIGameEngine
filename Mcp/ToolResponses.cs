using System.Text.Json.Nodes;
using AIGameEngine.Authoring;

namespace AIGameEngine.Mcp;

internal sealed record LintToolResponse(LintResult Result,LintPlan?Plan=null);

internal sealed record SceneOutlineResponse(string Revision,IReadOnlyList<SceneEntry> Nodes);

internal sealed record InspectNodeResponse(string Revision,string Id,string? Name,JsonNode? Components);

internal sealed record AddFloorResponse(string Revision,string Id);
