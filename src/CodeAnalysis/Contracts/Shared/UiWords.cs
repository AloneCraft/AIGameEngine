using System;
using System.Collections.Generic;
using System.Linq;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.Ui;
// ソース生成器（netstandard2.0）も同じファイルを使う。
/// <summary>書き間違いに近い言葉を探す。</summary>
internal static class UiWords{
    private const int MostShown=20;
    /// <summary>ほかの道具で使う言葉と、ここでの言葉。綴りが遠いので、表で持つ。</summary>
    private static readonly Dictionary<string,string>Synonyms=new(StringComparer.OrdinalIgnoreCase){
        ["button"]="item",["checkbox"]="toggle",["label"]="text",["bar"]="gauge",["img"]="image",["picture"]="image",["list"]="menu",["panel"]="group",
        ["background"]="fill",["background-color"]="fill",["backgroundColor"]="fill",["border"]="line",["stroke"]="outline",["fontSize"]="size",["font-size"]="size",
        ["line-height"]="lineHeight",["leading"]="lineHeight",["letterSpacing"]="spacing",["letter-spacing"]="spacing",["margin"]="gap",["rotation"]="tilt",["rotate"]="tilt",["angle"]="tilt",["direction"]="layout",
        ["position"]="place",["anchor"]="place",["offset"]="shift",["alpha"]="opacity",["visible"]="show",["horizontal"]="row",["vertical"]="column",
        ["title"]="text",["caption"]="text",["onClick"]="action",["click"]="action",["event"]="action",["hotkey"]="access",["shortcut"]="access",
        ["focus"]="selected",["focused"]="selected",["active"]="pressed",["checked"]="on",["duration"]="time",["easing"]="ease",["polygon"]="points",
    };
    /// <summary>直し方の文。近い言葉があればそれを、無ければ使える言葉を全部書く。</summary>
    internal static string Fix(string Word,IEnumerable<string>Known){
        var Words=Known.Distinct().ToArray();
        if(Near(Word,Words) is {}Found){return T($"\"{Found}\" と書く。",$"Write \"{Found}\".",$"Escriba \"{Found}\".",$"请写作 \"{Found}\"。",$"\"{Found}\"(이)라고 쓰세요.");}
        if(Words.Length==0){return T("使える名前は、まだ 1 つも無い。","There are no usable names yet.","Todavía no hay ningún nombre utilizable.","目前还没有任何可用的名称。","사용할 수 있는 이름이 아직 하나도 없습니다.");}
        // 名前の多い画面でも読める長さに切る。似ている順に出すので、狙いの名前は先に来る。
        var Shown=Words.AsEnumerable();
        var Rest="";
        if(Words.Length>MostShown){
            Shown=Words.OrderBy(Candidate=>Distance(Word,Candidate)).Take(MostShown);
            Rest=T($" など {Words.Length} 個",$" and others, {Words.Length} in total",$" y otros, {Words.Length} en total",$" 等共 {Words.Length} 个",$" 등 {Words.Length}개");
        }
        return T($"使えるのは {string.Join(T("、",", ",", ","、",", "),Shown.Select(static Item=>$"\"{Item}\""))}{Rest}。",$"Usable: {string.Join(T("、",", ",", ","、",", "),Shown.Select(static Item=>$"\"{Item}\""))}{Rest}.",$"Se puede usar: {string.Join(T("、",", ",", ","、",", "),Shown.Select(static Item=>$"\"{Item}\""))}{Rest}.",$"可以使用 {string.Join(T("、",", ",", ","、",", "),Shown.Select(static Item=>$"\"{Item}\""))}{Rest}。",$"사용할 수 있는 것은 {string.Join(T("、",", ",", ","、",", "),Shown.Select(static Item=>$"\"{Item}\""))}{Rest}입니다.");
    }
    internal static string?Near(string Word,IReadOnlyCollection<string>Known){
        if(Synonyms.TryGetValue(Word,out var Same)&&Known.Contains(Same)){return Same;}
        string?Best=null;
        var Least=int.MaxValue;
        foreach(var Candidate in Known){
            var Far=Distance(Word.ToLowerInvariant(),Candidate.ToLowerInvariant());
            // 3 字に 1 字までの違いを「近い」とする。2 字までの言葉は、1 字違うだけで別の言葉なので、近いとはしない。
            if(Far<=Math.Max(Word.Length,Candidate.Length)/3&&Math.Min(Word.Length,Candidate.Length)>2&&Far<Least){
                Least=Far;
                Best=Candidate;
            }
        }
        return Best;
    }
    /// <summary>1 字の追加、削除、置き換え、隣との入れ替えを 1 と数えた、2 つの言葉の遠さ。</summary>
    private static int Distance(string Left,string Right){
        var Table=new int[Left.Length+1,Right.Length+1];
        for(var Row=0;Row<=Left.Length;Row++){Table[Row,0]=Row;}
        for(var Column=0;Column<=Right.Length;Column++){Table[0,Column]=Column;}
        for(var Row=1;Row<=Left.Length;Row++){
            for(var Column=1;Column<=Right.Length;Column++){
                var Change=1;
                if(Left[Row-1]==Right[Column-1]){Change=0;}
                var Least=Math.Min(Math.Min(Table[Row-1,Column],Table[Row,Column-1])+1,Table[Row-1,Column-1]+Change);
                if(Row>1&&Column>1&&Left[Row-1]==Right[Column-2]&&Left[Row-2]==Right[Column-1]){Least=Math.Min(Least,Table[Row-2,Column-2]+1);}
                Table[Row,Column]=Least;
            }
        }
        return Table[Left.Length,Right.Length];
    }
}
