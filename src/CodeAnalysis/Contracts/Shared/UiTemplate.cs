using System;
using System.Collections.Generic;
using System.Linq;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.Ui;
// ソース生成器（netstandard2.0）も同じファイルを使う。record と範囲の書き方は使わない。
/// <summary>字の一切れ。<see cref="Type"/> が空なら、書いてあるとおりの <see cref="Literal"/>。そうでなければ ECS の値 <c>{Type.Member}</c>。</summary>
public readonly struct UiTemplatePart(string Literal,string Type,string Member){
    /// <summary>繰り返しの行を表す言葉。</summary>
    public const string Row="行";
    public string Literal{get;}=Literal;
    public string Type{get;}=Type;
    public string Member{get;}=Member;
    public bool IsBinding=>this.Type.Length>0;
}
/// <summary><c>{勇者.体力}/{勇者.最大体力}</c> のような、字と ECS の値のつなぎ。</summary>
public static class UiTemplate{
    private static readonly char[]Braces=['{','}'];
    /// <summary>読めなければ <see langword="null"/> と、その理由。</summary>
    public static IReadOnlyList<UiTemplatePart>?Parse(string Text,out string Reason){
        var Parts=new List<UiTemplatePart>();
        var Offset=0;
        while(Offset<Text.Length){
            var Open=Text.IndexOfAny(Braces,Offset);
            if(Open<0){
                Parts.Add(new(Text.Substring(Offset),"",""));
                break;
            }
            if(Text[Open]=='}'){
                Reason=T("対になる { が無い。","There is no matching { for this }.","Falta la { correspondiente a esta }.","缺少与之配对的 {。","짝이 되는 {가 없습니다.");
                return null;
            }
            if(Open>Offset){Parts.Add(new(Text.Substring(Offset,Open-Offset),"",""));}
            var Close=Text.IndexOfAny(Braces,Open+1);
            if(Close<0||Text[Close]=='{'){
                Reason=T("{ が閉じていない。","A { is not closed.","Hay una { sin cerrar.","{ 未闭合。","{가 닫히지 않았습니다.");
                return null;
            }
            var Inside=Text.Substring(Open+1,Close-Open-1);
            var Path=Inside.Split('.');
            if(Path.Length>2||!Path.All(IsIdentifier)||(Path.Length==1&&Path[0]!=UiTemplatePart.Row)){
                Reason=T($"{{{Inside}}} は値の書き方に合わない。",$"{{{Inside}}} is not a valid way to write a value.",$"{{{Inside}}} no es una forma válida de escribir un valor.",$"{{{Inside}}} 不符合值的写法。",$"{{{Inside}}}은(는) 값의 작성 방식에 맞지 않습니다.");
                return null;
            }
            var Member="";
            if(Path.Length==2){Member=Path[1];}
            Parts.Add(new("",Path[0],Member));
            Offset=Close+1;
        }
        Reason="";
        return Parts;
    }
    /// <summary>C# の型と項目の名前に使えるか。</summary>
    internal static bool IsIdentifier(string Name)=>Name.Length>0&&(char.IsLetter(Name[0])||Name[0]=='_')&&Name.All(static Letter=>char.IsLetterOrDigit(Letter)||Letter=='_');
}
