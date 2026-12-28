using System.Text.Json;
using System.Text.Json.Serialization;

namespace AIGameEngine.Studio;

/// <summary>C# 言語サーバー（LSP JSON-RPC 2.0）との通信に用いる型付きペイロード定義。</summary>
internal sealed record LspRequestMessage(
    [property: JsonPropertyName("jsonrpc")] string JsonRpc,
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("method")] string Method,
    [property: JsonPropertyName("params")] object Params);

internal sealed record LspNotificationMessage(
    [property: JsonPropertyName("jsonrpc")] string JsonRpc,
    [property: JsonPropertyName("method")] string Method,
    [property: JsonPropertyName("params")] object Params);

internal sealed record LspResponseMessage(
    [property: JsonPropertyName("jsonrpc")] string JsonRpc,
    [property: JsonPropertyName("id")] JsonElement Id,
    [property: JsonPropertyName("result")] object? Result);

internal sealed record LspEmptyParams;

internal sealed record LspCancelParams(
    [property: JsonPropertyName("id")] int Id);

internal sealed record LspWorkspaceFolder(
    [property: JsonPropertyName("uri")] string Uri,
    [property: JsonPropertyName("name")] string Name);

internal sealed record LspPosition(
    [property: JsonPropertyName("line")] int Line,
    [property: JsonPropertyName("character")] int Character);

internal sealed record LspTextDocumentIdentifier(
    [property: JsonPropertyName("uri")] string? Uri);

internal sealed record LspDocumentSymbolParams(
    [property: JsonPropertyName("textDocument")] LspTextDocumentIdentifier TextDocument);

internal sealed record LspCSharpConfiguration(
    [property: JsonPropertyName("analyzersEnabled")] bool AnalyzersEnabled);

internal sealed record LspInitializationOptions(
    [property: JsonPropertyName("csharp")] LspCSharpConfiguration CSharp);

internal sealed record LspInitializeParams(
    [property: JsonPropertyName("processId")] int ProcessId,
    [property: JsonPropertyName("rootUri")] string RootUri,
    [property: JsonPropertyName("workspaceFolders")] LspWorkspaceFolder[] WorkspaceFolders,
    [property: JsonPropertyName("capabilities")] LspClientCapabilities Capabilities,
    [property: JsonPropertyName("initializationOptions")] LspInitializationOptions InitializationOptions);

internal sealed record LspClientCapabilities(
    [property: JsonPropertyName("window")] LspWindowCapabilities Window,
    [property: JsonPropertyName("general")] LspGeneralCapabilities General,
    [property: JsonPropertyName("workspace")] LspWorkspaceCapabilities Workspace,
    [property: JsonPropertyName("textDocument")] LspTextDocumentCapabilities TextDocument);

internal sealed record LspWindowCapabilities(
    [property: JsonPropertyName("workDoneProgress")] bool WorkDoneProgress);

internal sealed record LspGeneralCapabilities(
    [property: JsonPropertyName("positionEncodings")] string[] PositionEncodings);

internal sealed record LspWorkspaceEditCapabilities(
    [property: JsonPropertyName("documentChanges")] bool DocumentChanges);

internal sealed record LspWorkspaceCapabilities(
    [property: JsonPropertyName("configuration")] bool Configuration,
    [property: JsonPropertyName("workspaceFolders")] bool WorkspaceFolders,
    [property: JsonPropertyName("workspaceEdit")] LspWorkspaceEditCapabilities WorkspaceEdit);

internal sealed record LspSemanticTokensRequests(
    [property: JsonPropertyName("full")] bool Full);

internal sealed record LspSemanticTokensCapabilities(
    [property: JsonPropertyName("requests")] LspSemanticTokensRequests Requests,
    [property: JsonPropertyName("formats")] string[] Formats,
    [property: JsonPropertyName("tokenModifiers")] string[] TokenModifiers,
    [property: JsonPropertyName("tokenTypes")] string[] TokenTypes);

internal sealed record LspHoverCapabilities(
    [property: JsonPropertyName("contentFormat")] string[] ContentFormat);

internal sealed record LspResolveSupport(
    [property: JsonPropertyName("properties")] string[] Properties);

internal sealed record LspCompletionItemCapabilities(
    [property: JsonPropertyName("snippetSupport")] bool SnippetSupport,
    [property: JsonPropertyName("resolveSupport")] LspResolveSupport ResolveSupport);

internal sealed record LspCompletionCapabilities(
    [property: JsonPropertyName("completionItem")] LspCompletionItemCapabilities CompletionItem);

internal sealed record LspCodeActionKindSupport(
    [property: JsonPropertyName("valueSet")] string[] ValueSet);

internal sealed record LspCodeActionLiteralSupport(
    [property: JsonPropertyName("codeActionKind")] LspCodeActionKindSupport CodeActionKind);

internal sealed record LspCodeActionCapabilities(
    [property: JsonPropertyName("codeActionLiteralSupport")] LspCodeActionLiteralSupport CodeActionLiteralSupport,
    [property: JsonPropertyName("resolveSupport")] LspResolveSupport ResolveSupport);

internal sealed record LspDiagnosticCapabilities(
    [property: JsonPropertyName("dynamicRegistration")] bool DynamicRegistration);

internal sealed record LspPublishDiagnosticsCapabilities(
    [property: JsonPropertyName("relatedInformation")] bool RelatedInformation);

internal sealed record LspTextDocumentCapabilities(
    [property: JsonPropertyName("semanticTokens")] LspSemanticTokensCapabilities SemanticTokens,
    [property: JsonPropertyName("hover")] LspHoverCapabilities Hover,
    [property: JsonPropertyName("completion")] LspCompletionCapabilities Completion,
    [property: JsonPropertyName("codeAction")] LspCodeActionCapabilities CodeAction,
    [property: JsonPropertyName("diagnostic")] LspDiagnosticCapabilities Diagnostic,
    [property: JsonPropertyName("publishDiagnostics")] LspPublishDiagnosticsCapabilities PublishDiagnostics);
