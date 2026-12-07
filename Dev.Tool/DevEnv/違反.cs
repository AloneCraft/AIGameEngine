namespace Dev.Tool.DevEnv;
/// <summary>パスはリポジトリのルートからの相対パス（区切りは /）。</summary>
public sealed record 違反(string パス,string 規則,string 説明){
    public override string ToString(){
        return$"{this.パス}: {this.規則} {this.説明}";
    }
}
