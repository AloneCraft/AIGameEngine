using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>
/// 外部生成 HTTP API の接続設定。API キー本体は保持せず、環境変数名だけを参照する。
/// </summary>
public sealed record DccHttpGeneratorConfig(
    string ProviderName,
    string EndpointUrl,
    string ModelName,
    string ApiKeyEnvVar="AIGE_EXTERNAL_AI_KEY");

/// <summary>
/// <see cref="DccExternalGeneratorGateway"/> の承認ゲート越しに呼び出す実 HTTP API プロバイダー。
/// OpenAI 互換（JSON POST）または任意の REST 生成エンドポイントへ接続し、認証キーはメモリ上のみで使用する。
/// </summary>
public sealed class DccHttpExternalGenerator:IExternalGenerator {
    private readonly DccHttpGeneratorConfig Config;
    private readonly HttpClient Client;
    private readonly Func<string,string?> ReadEnv;

    public string ProviderName=>this.Config.ProviderName;

    public DccHttpExternalGenerator(DccHttpGeneratorConfig Config,HttpClient? Client=null,Func<string,string?>? ReadEnv=null){
        ArgumentNullException.ThrowIfNull(Config);
        if(string.IsNullOrWhiteSpace(Config.ProviderName)){
            throw new ArgumentException("ProviderName is required.",nameof(Config));
        }
        if(!Uri.TryCreate(Config.EndpointUrl,UriKind.Absolute,out var Parsed)||Parsed.Scheme is not ("http" or "https")){
            throw new ArgumentException("EndpointUrl must be an absolute http/https URL.",nameof(Config));
        }
        this.Config=Config;
        this.Client=Client??new HttpClient{Timeout=TimeSpan.FromSeconds(30)};
        this.ReadEnv=ReadEnv??Environment.GetEnvironmentVariable;
    }

    public byte[] Generate(DccExternalGenerationRequest Request){
        ArgumentNullException.ThrowIfNull(Request);
        if(!Request.AuthorApproved){
            throw new UnauthorizedAccessException("Author approval is required before calling an external HTTP generator.");
        }
        var ApiKey=string.IsNullOrWhiteSpace(this.Config.ApiKeyEnvVar)?null:this.ReadEnv(this.Config.ApiKeyEnvVar);
        if(string.IsNullOrWhiteSpace(ApiKey)){
            throw new InvalidOperationException($"環境変数 '{this.Config.ApiKeyEnvVar}' に API キーが設定されていません。");
        }

        var BodyJson=JsonSerializer.Serialize(new{
            model=string.IsNullOrWhiteSpace(Request.ModelName)?this.Config.ModelName:Request.ModelName,
            prompt=Request.Prompt,
            license=Request.LicenseTerms,
            estimatedCostUsd=Request.EstimatedCostUsd
        });

        using var HttpReq=new HttpRequestMessage(HttpMethod.Post,this.Config.EndpointUrl){
            Content=new StringContent(BodyJson,Encoding.UTF8,"application/json")
        };
        HttpReq.Headers.Authorization=new AuthenticationHeaderValue("Bearer",ApiKey);

        using var Response=this.Client.SendAsync(HttpReq).GetAwaiter().GetResult();
        var Bytes=Response.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
        if(!Response.IsSuccessStatusCode){
            // レスポンス本文に秘密情報が含まれる可能性があるため、ステータスコードのみ返す。
            throw new HttpRequestException($"外部生成 API がエラーを返しました: HTTP {(int)Response.StatusCode} ({Response.ReasonPhrase})");
        }
        return Bytes;
    }
}
