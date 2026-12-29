using System.Globalization;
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
        // 「書く名前=元の見出し」と書いた時は、書く名前を使う。
        var 名=欄[0];
        if(一つ.Length==2){ 名=一つ[0]; }
        return 名+","+数にする(欄[1]);
    });

    private static void 本文(DuckDBConnection 線,string 資料,string[]左,string[][]絞り,string 列の軸,string[][]選び,List<string>見出し,StringBuilder 文){
        var 名=庫.文字(資料);
        var 上=上の見出し(線,資料,列の軸);
        if(選び.Length>0){
            上=[..選び.Select(一つ=>(上.First(欄=>表の形.整える(欄.文字)==一つ[1]).列,一つ[0]))];
        }
        if(見出し.Count==0){
            見出し.AddRange(上.Select(static 欄=>欄.文字));
        }else if(!見出し.SequenceEqual(上.Select(static 欄=>欄.文字))){
            throw new InvalidDataException($"{資料}: 前の資料と、書き出す列が違う");
        }
        var 値=庫.行(線,$"select 行,列,文字 from 元.値 where 資料={名}").ToDictionary(static 値=>(int.Parse(値[0]),値[1]),static 値=>値[2]);
        foreach(var (行,軸) in 左の見出し(線,資料).OrderBy(static 組=>組.Key)){
            if(絞り.Any(一つ=>軸[一つ[0].TrimEnd('!')]==一つ[1]==一つ[0].EndsWith('!'))){ continue; }
            文.AppendJoin(',',左.Select(指定=>左の値(資料,指定,軸)));
            foreach(var (列,_) in 上){ 文.Append(',').Append(数にする(値[(行,列)])); }
            文.Append('\n');
        }
    }

    /// <summary>帳簿の「使う版」で決めた版で、写し直した CSV を作る。ゲームが読む CSV は、これと同じでなければならない。</summary>
    internal static IEnumerable<(string 名,string 文,string 印)>使う物(DuckDBConnection 線,表 形,表 使う版){
        foreach(var 行 in 使う版.行){
            foreach(var 一つ in 写し直す(線,形,int.Parse(使う版.値(行,"版"),CultureInfo.InvariantCulture))){
                if(一つ.名.StartsWith(使う版.値(行,"CSV"),StringComparison.Ordinal)){ yield return 一つ; }
            }
        }
    }

    /// <param name="版">帳簿の「写し方」の版。1 は手で写した前の CSV と同じ物、2 は直した方法。</param>
    /// <summary>2010 年の値を、2020 年の表の見出しと並び順で書く。欄ごとに、値と、どこから来たかの印を返す。</summary>
    internal static IEnumerable<(string 名,string 文,string 印)>写し直す(DuckDBConnection 線,表 形,int 版){
        foreach(var 名 in 庫.文の列(線,"select CSV from 帳簿.昔の形 order by rowid")){
            var 見本=形.行.Single(行=>形.値(行,"CSV")==名["2010年/".Length..]);
            var 資料=形.値(見本,"資料");
            var 左=形.値(見本,"左の列").Split(';');
            var 元の資料=庫.文の列(線,$"select 元の資料 from 帳簿.昔の形 where CSV={庫.文字(名)}").Single();
            var 上=上の見出し(線,資料,形.値(見本,"列の見出し"));
            var 札=左の見出し(線,資料);
            var 元の札=左の見出し(線,元の資料);
            StringBuilder 文=new(string.Join(',',左.Concat(上.Select(static 欄=>欄.文字)))+"\n");
            StringBuilder 印=new(文.ToString());
            foreach(var 行 in 庫.行(線,$"select 町行,行,列,値,印 from 写し.欄 where 版={版} and CSV={庫.文字(名)} order by 行,町行").GroupBy(static 欄=>(町:欄[0],行:欄[1]))){
                var 軸=new Dictionary<string,string>(札[int.Parse(行.Key.行)]);
                // 町の番号と名前は、その年の物を使う。段が 1 の行は市の全体で、番号がない。
                if(行.Key.町.Length>0&&元の札[int.Parse(行.Key.町)] is { } 町&&町["地域識別番号"]!="1"){
                    foreach(var (鍵,値) in 町){ 軸[鍵]=値; }
                    軸["地域階層レベル"]=軸["地域識別番号"];
                }
                var 値の表=行.ToDictionary(static 欄=>欄[2]);
                var 頭=string.Join(',',左.Select(指定=>左の値(資料,指定,軸)));
                文.Append(頭);
                印.Append(頭);
                foreach(var (列,_) in 上){
                    var 欄=値の表[列];
                    var 数=欄[3];
                    // 今の読み手は、数でない欄があると止まる。分からない欄は、印の側に「不明」と残して 0 と書く。
                    if(数.Length==0){ 数="0"; }
                    文.Append(',').Append(数);
                    印.Append(',').Append(欄[4]);
                }
                文.Append('\n');
                印.Append('\n');
            }
            yield return (名,文.ToString(),印.ToString());
        }
        foreach(var (名,資料) in new[]{ ("2010年/一宮市/純移動率.csv","国勢調査2010_人口_年齢各歳") }){
            var 行=庫.行(線,$"select 性,年齢の下限,値 from 埋め.値 f join 帳簿.写し方 w on w.資料=f.資料 and w.方法=f.方法 and cast(w.方法の版 as integer)=f.版 where f.資料={庫.文字(資料)} and 数えた物='五年の純移動率' and w.版='{版}' order by 性='女',年齢の下限");
            const string 頭="性,年齢の下限,五年の純移動率\n";
            yield return (名,頭+string.Concat(行.Select(static 欄=>string.Join(',',欄)+"\n")),頭+string.Concat(行.Select(static 欄=>$"{欄[0]},{欄[1]},埋めた値\n")));
        }
    }

    /// <summary>学校にいる人と、そのうちの大学院生の数。国勢調査は学校の種類を分けないので、県の調査から借りる。値のない欄は 0 と書く。</summary>
    internal static IEnumerable<(string 名,string 文)>在学者の学校(DuckDBConnection 線){
        foreach(var (名,資料) in new[]{ ("2010年/愛知県/在学者の学校_2007.csv","就業構造基本調査2007_年齢と教育_愛知県"),("愛知県/在学者の学校_2017.csv","就業構造基本調査2017_年齢と教育_愛知県") }){
            yield return (名,在学者の学校(線,資料));
        }
    }

    internal static string 在学者の学校(DuckDBConnection 線,string 資料){
        var 行=庫.行(線,$"select 性,年齢の下限,coalesce(max(値) filter(cardinality(そのほかの鍵)=0),0),coalesce(max(値) filter(そのほかの鍵=map{{'内訳':'大学院'}}),0) from そろえ.値 where 資料={庫.文字(資料)} and 学歴='在学者' and 性<>'総数' and 年齢の種類='区間' group by 性,年齢の下限 order by 性='女',年齢の下限");
        return "性,年齢の下限,在学者,大学院\n"+string.Concat(行.Select(static 欄=>string.Join(',',欄)+"\n"));
    }

    /// <summary>
    /// 2015 年から 2020 年の、5 年の純移動率を作る。5 歳ごとの組で「2020 年の人口 ÷（2015 年の 5 歳若い組の人口 × 5 年の生存率）− 1」とする。
    /// どちらの年も、国が同じ方法で不詳を補った表を使う。2020 年の 0〜14 歳は、補った合計から 15 歳以上を引き、元の表の年齢の割合で分ける。
    /// 0〜4 歳は、25〜29 歳と 30〜34 歳の平均とする（届け出の表があれば、使う時にそちらの値に替わる）。前の人がいない組は、0 とする。
    /// </summary>
    /// <param name="表">この 4 つの CSV の中身を、名前で返す。人口_年齢各歳、人口_年齢各歳_2015、年齢と配偶関係、死亡率_2015。</param>
    internal static string 純移動率(Func<string,string>表){
        string[][]読む(string 名)=>[..表(名).Split('\n',StringSplitOptions.RemoveEmptyEntries).Skip(1).Select(static 行=>行.Split(','))];
        static double 数(string 字){
            if(字=="-"){ return 0; }
            return double.Parse(字,CultureInfo.InvariantCulture);
        }
        static double 割る(double 上,double 下){
            if(下<=0){ return 0; }
            return 上/下;
        }
        // 0〜4 歳から 85〜89 歳までと、90 歳以上。
        static double[]五歳(string[]行)=>[..Enumerable.Range(0,18).Select(組=>行[(2+組*5)..(7+組*5)].Sum(数)),行[92..103].Sum(数)];
        StringBuilder 文=new("性,年齢の下限,五年の純移動率\n");
        foreach(var 性 in (string[])["男","女"]){
            var 元の今=読む("人口_年齢各歳").Single(行=>行[0].EndsWith(性,StringComparison.Ordinal));
            var 前=五歳(読む("人口_年齢各歳_2015").Single(行=>行[0].EndsWith(性,StringComparison.Ordinal)));
            var 補った=読む("年齢と配偶関係").Single(行=>行[0].EndsWith(性,StringComparison.Ordinal)&&行[1]=="0_総数")[3..21].Select(数).ToArray();
            var 子=五歳(元の今)[..3];
            var 子の合計=数(元の今[1])-補った.Sum();
            double[]今=[..子.Select(値=>割る(値*子の合計,子.Sum())),..補った[..15],補った[15..].Sum()];
            var 生命表=読む("死亡率_2015").Where(行=>行[0]==性).ToArray();
            // 生まれた 1 人が、0、1、5、10、… 歳まで生きる割合。
            List<double>生存=[1];
            foreach(var 行 in 生命表){ 生存.Add(生存[^1]*(1-数(行[2]))); }
            double[]延べ=[生存[1]+(生存[1]+生存[2])*2,..Enumerable.Range(1,17).Select(組=>(生存[組+1]+生存[組+2])*2.5)];
            // 85 歳と 90 歳から先に生きる延べの年数。
            double 先(int 番)=>生存[番]*数(生命表[番][3]);
            double 率を求める(double 見込み,double 今の人){
                if(見込み<=0){ return 0; }
                return 今の人/見込み-1;
            }
            double[]率=[0,..Enumerable.Range(1,18).Select(組=>{
                if(組==18){ return 率を求める((前[17]+前[18])*先(19)/先(18),今[18]); }
                return 率を求める(前[組-1]*延べ[組]/延べ[組-1],今[組]);
            })];
            率[0]=(率[5]+率[6])/2;
            for(var 組=0;組<率.Length;組++){ 文.Append(CultureInfo.InvariantCulture,$"{性},{組*5},{率[組]:0.######}\n"); }
        }
        return 文.ToString();
    }

    /// <summary>原本の文字を並べ替えた物と、そこから計算した物の全部。</summary>
    internal static IEnumerable<(string 名,string 文)>作って計算する(DuckDBConnection 線,表 形){
        Dictionary<string,string>作った=[];
        foreach(var (名,文) in 作る(線,形)){
            作った[名]=文;
            yield return (名,文);
        }
        yield return ("一宮市/純移動率.csv",純移動率(名=>作った["一宮市/"+名+".csv"]));
        foreach(var 一つ in 在学者の学校(線).Concat(未婚の変化(線))){ yield return 一つ; }
    }

    /// <summary>5 年前の国勢調査で同じ年齢だった人たちの、未婚の数と、配偶関係の分かる人の数。未婚の人が 5 年でどれだけ結婚したかを計算するのに使う。</summary>
    internal static IEnumerable<(string 名,string 文)>未婚の変化(DuckDBConnection 線){
        foreach(var (先,前の年,後の年) in ((string,int,int)[])[("2010年/一宮市",2005,2010),("一宮市",2015,2020)]){
            var (前,後)=(庫.文字($"国勢調査{前の年}_年齢と配偶関係"),庫.文字($"国勢調査{後の年}_年齢と配偶関係"));
            var 行=庫.行(線,$"with 組 as(select 資料,性,年齢の下限,sum(値) filter(配偶関係='未婚') 未婚,sum(値) filter(配偶関係 in('未婚','有配偶','死別','離別')) 分かる人 from そろえ.値 where 資料 in({前},{後}) and 性<>'総数' and 年齢の種類='区間' and 年齢の上限-年齢の下限=5 and coalesce(国籍,'国籍総数')='国籍総数' and 数えた物='人' group by all) select 性,今.年齢の下限,前.未婚,前.分かる人,今.未婚,今.分かる人 from 組 前 join 組 今 using(性) where 前.資料={前} and 今.資料={後} and 今.年齢の下限=前.年齢の下限+5 and 今.年齢の下限<60 order by 性='女',今.年齢の下限");
            if(行.Count==0){ continue; }
            yield return ($"{先}/未婚の変化_{前の年}-{後の年}.csv","性,後の年齢の下限,前の未婚,前の分かる人,後の未婚,後の分かる人\n"+string.Concat(行.Select(static 欄=>string.Join(',',欄)+"\n")));
        }
    }

    /// <summary>数でない所が全部同じ時に、数の最も大きい外れ（大きさとの割合）を返す。形が違えば無限大。</summary>
    internal static (double 外れ,string 例)外れ(string 今,string 新しい){
        var 前=今.Split('\n');
        var 後=新しい.Split('\n');
        if(前.Length!=後.Length){ return (double.PositiveInfinity,$"行の数が {前.Length} と {後.Length}"); }
        var 出=(外れ:0.0,例:"");
        for(var 行=0;行<前.Length;行++){
            var 一=前[行].Split(',');
            var 二=後[行].Split(',');
            if(一.Length!=二.Length){ return (double.PositiveInfinity,$"{行+1} 行目の欄の数が違う"); }
            for(var 列=0;列<一.Length;列++){
                if(一[列]==二[列]){ continue; }
                var 外れ=double.PositiveInfinity;
                if(double.TryParse(一[列],NumberStyles.Float,CultureInfo.InvariantCulture,out var 甲)&&double.TryParse(二[列],NumberStyles.Float,CultureInfo.InvariantCulture,out var 乙)){ 外れ=Math.Abs(甲-乙)/Math.Max(1,Math.Abs(甲)); }
                if(外れ>出.外れ){ 出=(外れ,$"{行+1} 行目の {列+1} 番目が {一[列]} と {二[列]}"); }
            }
        }
        return 出;
    }

    // 右の端にある、見出しのない列（平均年齢など）は、今の CSV に入れていない。
    private static List<(string 列,string 文字)>上の見出し(DuckDBConnection 線,string 資料,string 軸){
        var 上=庫.行(線,$"select 列,文字 from 元.見出し where 資料={庫.文字(資料)} and 向き='上' and 軸={庫.文字(軸)} order by 列").Select(static 値=>(列:値[0],文字:値[1])).ToList();
        return 上[..(上.FindLastIndex(static 欄=>!string.IsNullOrWhiteSpace(欄.文字))+1)];
    }

    private static Dictionary<int,Dictionary<string,string>>左の見出し(DuckDBConnection 線,string 資料)=>庫.行(線,$"select 行,軸,文字 from 元.見出し where 資料={庫.文字(資料)} and 向き='左'").GroupBy(static 値=>int.Parse(値[0])).ToDictionary(static 組=>組.Key,static 組=>組.ToDictionary(static 値=>値[1],static 値=>値[2]));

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
