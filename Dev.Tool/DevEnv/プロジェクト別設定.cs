using System.Text.Json;
namespace Dev.Tool.DevEnv;
/// <summary>devenv.json の プロジェクト別 の値。既定の生成で表せないプロジェクトだけに書く。</summary>
public sealed class プロジェクト別設定{
    /// <summary>台帳でこのプロジェクトに付けるプラットフォーム（x64 だけでビルドするプロジェクトなど）。</summary>
    public string?台帳のプラットフォーム{get;init;}
    /// <summary>プロジェクトのフォルダーからの、起動する dll の相対パス。出力先が bin/Debug/対象フレームワーク/ でないときに書く。</summary>
    public string?起動ファイル{get;init;}
    /// <summary>launchSettings.json に、既定のプロファイルの後ろへそのまま足すプロファイル。</summary>
    public IReadOnlyDictionary<string,JsonElement>追加の起動プロファイル{get;init;}=new Dictionary<string,JsonElement>();
}
