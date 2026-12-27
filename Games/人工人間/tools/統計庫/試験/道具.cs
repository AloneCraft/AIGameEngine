namespace 統計庫;

/// <summary>試験のたびに消える、リポジトリの外のフォルダー。</summary>
internal sealed class 仮の所:IDisposable {
    internal readonly string 根=Directory.CreateTempSubdirectory("統計庫").FullName;

    public void Dispose()=>Directory.Delete(this.根,true);
}

internal static class 作り物 {
    internal const string 配偶="国勢調査2020_年齢と配偶関係";
    internal const string 昔の配偶="国勢調査2010_年齢と配偶関係";
    internal const string 五年前の配偶="国勢調査2005_年齢と配偶関係";
    internal const string 昔の学歴="国勢調査2010_年齢と学歴";
    internal const string 県の教育="就業構造基本調査2007_年齢と教育_愛知県";
    internal static readonly string 帳簿の所=Path.Combine(AppContext.BaseDirectory,"帳簿");

    internal static IEnumerable<string[]>読む(string 所){
        using var 読=new StreamReader(所);
        while(表.分ける(読) is { } 行){ yield return 行; }
    }

    internal static string 見本(string 名)=>Path.Combine(AppContext.BaseDirectory,"見本",名+".1.csv");

    /// <summary>2010 年の配偶関係の表。男女のどの年齢も、未婚 3 人、有配偶 1 人、不詳 1 人。</summary>
    internal static List<string[]>昔の配偶の表(){
        List<string[]>行=[..読む(見本(昔の配偶)).TakeWhile(static 行=>行[2]!="23203")];
        var 年齢=Enumerable.Range(0,17).Select(static 番=>$"　{15+番*5}～{19+番*5}歳").Append("　100歳以上").ToArray();
        void 足す(string 名,int 数){
            int[]一組=[5,3,1,0,0,1];
            行.Add(["","01","23203","2","","",名,..new[]{ 2,1,1 }.SelectMany(人=>一組.Select(一つ=>$"{一つ*人*数}"))]);
        }
        足す("総数（15歳以上年齢）",年齢.Length);
        foreach(var 名 in 年齢){ 足す(名,1); }
        return 行;
    }

    /// <summary>2005 年の配偶関係の表。男は 15〜19 歳が未婚 9 人と有配偶 1 人、20〜24 歳が未婚 6 人と有配偶 4 人。女はどちらも未婚 5 人と有配偶 5 人。どの組にも、不詳が 1 人いる。人口集中地区の行は、違う数にする。</summary>
    internal static List<string[]>五年前の配偶の表(){
        List<string[]>行=[..読む(見本(五年前の配偶)).TakeWhile(static 行=>!行[1].StartsWith("23203",StringComparison.Ordinal))];
        void 足す(string 番号,string 齢,int 男の未婚,int 男の有配偶,int 女の未婚,int 女の有配偶,int 不詳){
            string[]値=[..Enumerable.Repeat("",22)];
            (値[1],値[7])=(番号,齢);
            int[]数=[男の未婚+男の有配偶+女の未婚+女の有配偶+2*不詳,男の未婚+男の有配偶+不詳,男の未婚,男の有配偶,0,0,女の未婚+女の有配偶+不詳,女の未婚,女の有配偶,0,0];
            for(var 番=0;番<数.Length;番++){ 値[11+番]=$"{数[番]}"; }
            行.Add(値);
        }
        foreach(var (番号,倍) in new[]{ ("23203**     ",1),("2320300     ",7) }){
            足す(番号,"総数",15*倍,5*倍,10*倍,10*倍,2*倍);
            足す(番号,"15～19",9*倍,倍,5*倍,5*倍,倍);
            足す(番号,"20～24",6*倍,4*倍,5*倍,5*倍,倍);
        }
        return 行;
    }

    /// <summary>2010 年の学歴の表。男女のどちらも、20〜24 歳の 100 人と 25〜29 歳の 200 人の全員が「大学・大学院」を出ている。</summary>
    internal static List<string[]>昔の学歴の表(){
        List<string[]>行=[..読む(見本(昔の学歴)).TakeWhile(static 行=>行[2]!="23203")];
        foreach(var (性,人) in new[]{ ("0",2),("1",1),("2",1) }){
            foreach(var (名,数) in new[]{ ("総数（男女別）",300),("　　15～19歳",0),("　　20～24歳",100),("　　25～29歳",200) }){
                var 値=$"{数*人}";
                行.Add(["","","23203","2","danjo.000"+性,"","","",名,値,値,"0","0","0",値,"0","0","0"]);
            }
        }
        return 行;
    }

    /// <summary>2007 年の県の表。大学と大学院は、男の 20〜24 歳が 90 人と 10 人、25〜29 歳が 80 人と 20 人。女は 100 人と「-」、90 人と 10 人。学校にいる人は、男の 20〜24 歳の 50 人だけで、そのうち 5 人が大学院。後に続く有業者と市部は、違う数にする。</summary>
    internal static List<string[]>県の教育の表(){
        List<string[]>行=[..読む(見本(県の教育)).TakeWhile(static 行=>!行[1].StartsWith("23000",StringComparison.Ordinal))];
        void 足す(string 番号,string 名,params string[]数){
            string[]値=[..Enumerable.Repeat("-",56)];
            (値[1],値[7],値[30],値[31],値[45],値[46])=(番号,名,数[0],数[1],数[2],数[3]);
            行.Add(値);
        }
        foreach(var 番号 in new[]{ "23000       ","23001       " }){
            foreach(var 状態 in new[]{ "総数","　有業者" }){
                足す(番号,状態,"170","30","190","10");
                if(番号[4]=='0'&&状態=="総数"){
                    足す(番号,"　　　20 ～ 24　歳","90","10","100","-");
                    (行[^1][32],行[^1][38])=("50","5");
                    足す(番号,"　　　25 ～ 29","80","20","90","10");
                }else{
                    足す(番号,"　　　20 ～ 24　歳","1","99","1","99");
                    足す(番号,"　　　25 ～ 29","1","99","1","99");
                }
            }
        }
        return 行;
    }

    /// <summary>配偶関係の表。どの内訳も同じ数なので、総数との和が必ず合う。</summary>
    internal static List<string[]>配偶の表(int 数,string 市="23203_一宮市"){
        List<string[]>行=[..読む(見本(配偶)).TakeWhile(static 行=>行.All(static 値=>!値.EndsWith("一宮市",StringComparison.Ordinal)))];
        var 名=行[^3];
        foreach(var (性,人) in new[]{ ("0_総数",2),("1_男",1),("2_女",1) }){
            foreach(var (配,種) in new[]{ ("0_総数",4),("1_未婚",1),("2_有配偶",1),("3_死別",1),("4_離別",1) }){
                var 値=名.Skip(6).Select(一つ=>{
                    if(一つ.StartsWith("00_",StringComparison.Ordinal)){ return $"{18*人*種*数}"; }
                    return $"{人*種*数}";
                });
                行.Add(["b","23_愛知県",市,"0_国籍総数",性,配,..値]);
            }
        }
        return 行;
    }
}
