using Microsoft.CodeAnalysis.CSharp.Syntax;
namespace Dev.Tool.CodeStyle;
internal static class 試験メソッド{
    public static bool 試験メソッドか(MethodDeclarationSyntax メソッド){
        foreach(var リスト in メソッド.AttributeLists){
            foreach(var 属性 in リスト.Attributes){
                var 名前=試験メソッド.属性名(属性);
                if(名前=="Fact"||名前=="Theory"){
                    return true;
                }
            }
        }
        return false;
    }
    /// <summary>名前空間と Attribute 接尾語を外した属性名。</summary>
    public static string 属性名(AttributeSyntax 属性){
        var 部分=属性.Name.ToString().Split('.');
        var 名前=部分[部分.Length-1];
        if(名前.EndsWith("Attribute")){
            名前=名前.Substring(0,名前.Length-"Attribute".Length);
        }
        return 名前;
    }
}
