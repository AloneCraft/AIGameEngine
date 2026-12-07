namespace Dev.Tool.CodeStyle;
/// <summary>パスはリポジトリのルートからの相対パス（区切りは /）。</summary>
public sealed record 違反(string パス,int 行番号,int 列,string 規則,string 説明){
    public override string ToString(){
        return$"{this.パス}({this.行番号},{this.列}): {this.規則} {this.説明}";
    }
}
