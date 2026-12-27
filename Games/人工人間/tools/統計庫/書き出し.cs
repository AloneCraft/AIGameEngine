using System.Text;
using DuckDB.NET.Data;

namespace 統計庫;

/// <summary>ゲームが読む、今と同じ形の CSV を作る。元の層の文字を、桁を変えずに使う。</summary>
internal static class 書き出し {
    /// <summary>「CSV の形」の全部を作る。</summary>
    internal static IEnumerable<(string 名,string 文)>作る(DuckDBConnection 線,表 形){
        foreach(var 行 in 形.行){
            var 名=形.値(行,"CSV");
            var 資料=形.値(行,"資料").Split(';');
            var 左=形.値(行,"左の列").Split(';');
            var 絞り=形.値(行,"絞り").Split(';',StringSplitOptions.RemoveEmptyEntries).Select(static 文=>文.Split('='));
            var 列の軸=形.値(行,"列の見出し");
            var 選び=形.値(行,"選ぶ列").Split(';',StringSplitOptions.RemoveEmptyEntries).Select(static 文=>文.Split('=')).ToArray();
            StringBuilder 文=new();
            if(形.値(行,"向き")=="縦"){
                foreach(var 値 in 縦(線,資料.Single(),列の軸,選び)){ 文.Append(値).Append('\n'); }
                yield return (名,形.値(行,"左の列")+"\n"+文);
                continue;
            }
            List<string>見出し=[];
            foreach(var 一つ in 資料){ 本文(線,一つ,左,[..絞り],列の軸,選び,見出し,文); }
            yield return (名,string.Join(',',左.Select(static 軸=>軸.Split('=')[0]).Concat(見出し))+"\n"+文);
        }
    }

    /// <summary>1 行だけの市の値を、見出しごとの行に並べ替える。</summary>
    private static IEnumerable<string>縦(DuckDBConnection 線,string 資料,string 列の軸,string[][]選び)=>選び.Select(一つ=>{
        var 欄=庫.行(線,$"select h.文字,v.文字 from 元.見出し h join 元.値 v using(資料,列) where 資料={庫.文字(資料)} and 向き='上' and 軸={庫.文字(列の軸)} order by 列").First(値=>表の形.整える(値[0])==一つ[^1]);
        return 欄[0]+","+数にする(欄[1]);
    });

    private static void 本文(DuckDBConnection 線,string 資料,string[]左,string[][]絞り,string 列の軸,string[][]選び,List<string>見出し,StringBuilder 文){
        var 名=庫.文字(資料);
        var 上=庫.行(線,$"select 列,文字 from 元.見出し where 資料={名} and 向き='上' and 軸={庫.文字(列の軸)} order by 列").Select(static 値=>(列:値[0],文字:値[1])).ToList();
        if(選び.Length>0){
            上=[..選び.Select(一つ=>(上.First(欄=>表の形.整える(欄.文字)==一つ[1]).列,一つ[0]))];
        }else{
            // 右の端にある、見出しのない列（平均年齢など）は、今の CSV に入れていない。
            上=上[..(上.FindLastIndex(static 欄=>!string.IsNullOrWhiteSpace(欄.文字))+1)];
        }
        if(見出し.Count==0){
            見出し.AddRange(上.Select(static 欄=>欄.文字));
        }else if(!見出し.SequenceEqual(上.Select(static 欄=>欄.文字))){
            throw new InvalidDataException($"{資料}: 前の資料と、書き出す列が違う");
        }
        var 札=庫.行(線,$"select 行,軸,文字 from 元.見出し where 資料={名} and 向き='左'").GroupBy(static 値=>int.Parse(値[0])).OrderBy(static 組=>組.Key).Select(static 組=>(行:組.Key,軸:組.ToDictionary(static 値=>値[1],static 値=>値[2])));
        var 値=庫.行(線,$"select 行,列,文字 from 元.値 where 資料={名}").ToDictionary(static 値=>(int.Parse(値[0]),値[1]),static 値=>値[2]);
        foreach(var (行,軸) in 札){
            if(絞り.Any(一つ=>軸[一つ[0].TrimEnd('!')]==一つ[1]==一つ[0].EndsWith('!'))){ continue; }
            文.AppendJoin(',',左.Select(指定=>左の値(資料,指定,軸)));
            foreach(var (列,_) in 上){ 文.Append(',').Append(数にする(値[(行,列)])); }
            文.Append('\n');
        }
    }

    /// <summary>「名前=軸」と書くと別の名前にし、「名前=年」と書くと資料の対象の年を入れる。</summary>
    private static string 左の値(string 資料,string 指定,Dictionary<string,string>軸){
        var 組=指定.Split('=');
        if(組[^1]=="対象の年"){ return new([..資料.Where(char.IsAsciiDigit).Take(4)]); }
        if(組.Length==1){ return 軸[組[0]]; }
        // 生命表の年齢は、桁をそろえる空白を外す。
        return string.Concat(軸[組[1]].Where(static 字=>!char.IsWhiteSpace(字)));
    }

    /// <summary>今の CSV に合わせ、「-」を 0 と書く。0 人とは限らない資料があることは、そろえる層の状態に残る。</summary>
    private static string 数にする(string 値){
        if(値=="-"){ return "0"; }
        return 値.Replace(",","");
    }
}
