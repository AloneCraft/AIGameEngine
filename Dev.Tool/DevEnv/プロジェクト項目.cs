namespace Dev.Tool.DevEnv;
/// <summary>csproj または shproj。パスはルートからの相対（区切りは /）。</summary>
internal sealed record プロジェクト項目(string 名前,string 相対パス,string 相対フォルダー,string 役割,bool 共有か);
