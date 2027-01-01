using System.Globalization;
using CSharpGameEngine.Entities;
using DuckDB.NET.Data;

namespace 人工人間.社会;

/// <summary>人が現れた時の姿。始めの日の住民と、後で生まれた人、入ってきた人。</summary>
internal readonly record struct 人の姿(int 番号,byte 性,int 生まれた月,int 父,int 母,int 現れた月,int 世帯,short 町,bool 施設,役 役,配偶 配偶,int 相手,学歴 学歴,仕事の状態 仕事,byte 産業,int 月の収入,int 月の年金);

/// <summary>1 人に起きた 1 つのこと。前、後、相手は、ない時は null と -1。</summary>
internal readonly record struct 出来事(int 月,int 番号,string 種類,string? 前,string? 後,int 相手);

/// <summary>
/// 毎月の前と後の全員を比べて、起きたことを書き出す。社会の中の処理は変えないので、記録しても結果は同じになる。
/// 同じ月の中で起きて元に戻ったことは残らない。収入の額は、現れた時の値だけを持つ。
/// </summary>
internal sealed class 変化を追う {
    private readonly 世界 世界;
    /// <summary>家の番号は、後からできた家では -1 なので、実体ごとにここで番号を付ける。</summary>
    private readonly Dictionary<Entity,int>世帯の番号=[];
    private Dictionary<int,人の姿>前;
    private int 前の故人の数;
    private int 前の犯罪の数;

    internal 変化を追う(世界 世界,Action<人の姿>現れた){
        this.世界=世界;
        this.前=this.数える();
        foreach(var 一人 in this.前.Values.OrderBy(static 一人=>一人.番号)){ 現れた(一人); }
    }

    internal static string 産業の名(byte 産業){
        if(産業>=決まり.統計.産業の名.Length){ return "なし"; }
        return 決まり.統計.産業の名[産業];
    }

    /// <summary>世界を 1 か月進めて、その月のことを書き出す。</summary>
    internal void 進める(Action<人の姿>現れた,Action<出来事>起きた){
        var 月=this.世界.月;
        this.世界.進める();
        var 今=this.数える();
        // 故人は新しい順に並ぶので、前に数えた分より前が、この月の分である。
        var 故人=this.世界.故人たち();
        var 去った=故人.Take(故人.Count-this.前の故人の数).ToDictionary(static 一人=>一人.身元.番号);
        this.前の故人の数=故人.Count;
        foreach(var 一人 in 今.Values.OrderBy(static 一人=>一人.番号)){
            if(!this.前.TryGetValue(一人.番号,out var 元)){
                現れた(一人);
                var 種類="転入";
                if(一人.母>=0&&一人.生まれた月==月){ 種類="出生"; }
                起きた(new(月,一人.番号,種類,null,null,-1));
                continue;
            }
            this.比べる(月,元,一人,起きた);
        }
        foreach(var 元 in this.前.Values.Where(元=>!今.ContainsKey(元.番号)).OrderBy(static 一人=>一人.番号)){
            if(!去った.Remove(元.番号,out var 記録)){ throw new InvalidOperationException($"{元.番号} 番が、記録なしにいなくなった"); }
            起きた(new(月,元.番号,去り方(記録),null,null,-1));
        }
        // 残りは、この月に現れて、この月のうちにいなくなった人。姿は分からないので、素性だけを残す。
        foreach(var 記録 in 去った.Values.OrderBy(static 一人=>一人.身元.番号)){
            var 身元=記録.身元;
            現れた(new(身元.番号,身元.性,身元.生まれた月,身元.父,身元.母,月+1,-1,-1,false,役.子,配偶.未婚,-1,学歴.なし,仕事の状態.子ども,産業なし,0,0));
            var 種類="転入";
            if(身元.母>=0&&身元.生まれた月==月){ 種類="出生"; }
            起きた(new(月,身元.番号,種類,null,null,-1));
            起きた(new(月,身元.番号,去り方(記録),null,null,-1));
        }
        this.前=今;
        var 犯罪=this.世界.犯罪たち();
        foreach(var 一つ in 犯罪.Take(犯罪.Count-this.前の犯罪の数).OrderBy(static 一つ=>一つ.番号)){
            起きた(new(月,一つ.番号,"犯罪",null,null,-1));
            if(一つ.検挙){ 起きた(new(月,一つ.番号,"検挙",null,null,-1)); }
            if(一つ.起訴){ 起きた(new(月,一つ.番号,"起訴",null,null,-1)); }
            if(一つ.解雇){ 起きた(new(月,一つ.番号,"解雇",null,null,-1)); }
        }
        this.前の犯罪の数=犯罪.Count;
        static string 去り方(故人 記録){
            if(記録.転出){ return "転出"; }
            return "死亡";
        }
    }

    private const byte 産業なし=255;

    private void 比べる(int 月,in 人の姿 元,in 人の姿 今,Action<出来事>起きた){
        if(元.配偶!=今.配偶){
            var (種類,相手)=今.配偶 switch{
                配偶.有配偶=>("結婚",今.相手),
                配偶.離別=>("離婚",元.相手),
                配偶.死別=>("死別",元.相手),
                _=>("配偶関係の変化",-1)
            };
            起きた(new(月,今.番号,種類,元.配偶.ToString(),今.配偶.ToString(),相手));
        }
        if(元.世帯!=今.世帯){ 起きた(new(月,今.番号,"世帯を移る",元.世帯.ToString(CultureInfo.InvariantCulture),今.世帯.ToString(CultureInfo.InvariantCulture),-1)); }
        if(元.施設!=今.施設&&今.施設){ 起きた(new(月,今.番号,"施設に入る",null,null,-1)); }
        if(元.学歴!=今.学歴){ 起きた(new(月,今.番号,"学歴の変化",元.学歴.ToString(),今.学歴.ToString(),-1)); }
        if(元.仕事!=今.仕事){ 起きた(new(月,今.番号,"仕事の状態の変化",元.仕事.ToString(),今.仕事.ToString(),-1)); }
        if(元.産業!=今.産業){ 起きた(new(月,今.番号,"産業の変化",産業の名(元.産業),産業の名(今.産業),-1)); }
    }

    private Dictionary<int,人の姿>数える(){
        Dictionary<int,人の姿>結果=new(this.前?.Count??0);
        Dictionary<Entity,int>番号=new(this.前?.Count??0);
        List<(int 番号,Entity 相手)>組=[];
        var 月=this.世界.月;
        foreach(var (家,人たち) in this.世界.家族()){
            var 家の印=人たち[0].暮らし.家;
            if(!this.世帯の番号.TryGetValue(家の印,out var 世帯)){
                世帯=this.世帯の番号.Count;
                this.世帯の番号.Add(家の印,世帯);
            }
            foreach(var (印,身元,暮らし,_) in 人たち){
                var 仕事=this.世界.仕事(印);
                番号.Add(印,身元.番号);
                if(暮らし.相手!=default){ 組.Add((身元.番号,暮らし.相手)); }
                結果.Add(身元.番号,new(身元.番号,身元.性,身元.生まれた月,身元.父,身元.母,月,世帯,家.町,家.施設,(役)暮らし.役,(配偶)暮らし.配偶,-1,(学歴)this.世界.学び(印).学歴,(仕事の状態)仕事.状態,仕事.産業,仕事.月の収入,仕事.月の年金));
            }
        }
        foreach(var (人,相手) in 組){
            if(番号.TryGetValue(相手,out var 番)){ 結果[人]=結果[人] with{ 相手=番 }; }
        }
        return 結果;
    }
}

/// <summary>住民と出来事を、DuckDB の 1 つのファイルに書く。公式の統計のデータベースとは、別のファイルにする。</summary>
internal static class 人の記録 {
    internal static int 書く(string 所,int 月数,ulong くじ){
        if(File.Exists(所)){
            Console.Error.WriteLine($"{所} はもうある。上書きしないので、別の名前にする");
            return 1;
        }
        var (住民,率)=振り返り.始めの住民(2020);
        using 世界 世界=new(住民,くじ,2020,率,true,new(効き:アプリの効き.合わせた値,感染症:広まり.感染症));
        var (人数,件数)=書く(所,世界,2020,月数,くじ);
        Console.WriteLine($"{所}: 人 {人数:N0}、出来事 {件数:N0}");
        return 0;
    }

    /// <summary>今の世界を始めの日として、月数だけ進めながら書く。</summary>
    internal static (int 人数,int 件数)書く(string 所,世界 世界,int 始めの年,int 月数,ulong くじ){
        using DuckDBConnection 線=new($"Data Source={所}");
        線.Open();
        実行する("""
            CREATE TABLE 実行(始めの年 INTEGER,月数 INTEGER,くじ UBIGINT);
            CREATE TABLE 町(町 SMALLINT PRIMARY KEY,名 VARCHAR);
            CREATE TABLE 人(番号 INTEGER,性 VARCHAR,生まれた年月 VARCHAR,父 INTEGER,母 INTEGER,現れた月 INTEGER,世帯 INTEGER,町 SMALLINT,施設 BOOLEAN,役 VARCHAR,配偶 VARCHAR,相手 INTEGER,学歴 VARCHAR,仕事 VARCHAR,産業 VARCHAR,月の収入 INTEGER,月の年金 INTEGER);
            CREATE TABLE 出来事(月 INTEGER,年月 VARCHAR,番号 INTEGER,種類 VARCHAR,前 VARCHAR,後 VARCHAR,相手 INTEGER);
            """);
        // 途中で止まった時に、半分だけのデータが残らないように、まとめて確定する。
        実行する("BEGIN TRANSACTION");
        実行する($"INSERT INTO 実行 VALUES({始めの年},{月数},{くじ})");
        using(var 足す=線.CreateAppender("町")){
            for(var 番=0;番<決まり.統計.町の名.Length;番++){ 足す.CreateRow().AppendValue((short)番).AppendValue(決まり.統計.町の名[番]).EndRow(); }
        }
        var (人数,件数)=(0,0);
        using(var 人=線.CreateAppender("人"))
        using(var 事=線.CreateAppender("出来事")){
            void 現れた(人の姿 一人){
                var 行=人.CreateRow().AppendValue(一人.番号).AppendValue(性の名(一人.性)).AppendValue(年月(一人.生まれた月));
                番号を足す(行,一人.父);
                番号を足す(行,一人.母);
                行.AppendValue(一人.現れた月);
                番号を足す(行,一人.世帯);
                if(一人.町<0){ 行.AppendNullValue(); }else{ 行.AppendValue(一人.町); }
                行.AppendValue(一人.施設).AppendValue(一人.役.ToString()).AppendValue(一人.配偶.ToString());
                番号を足す(行,一人.相手);
                行.AppendValue(一人.学歴.ToString()).AppendValue(一人.仕事.ToString()).AppendValue(変化を追う.産業の名(一人.産業)).AppendValue(一人.月の収入).AppendValue(一人.月の年金).EndRow();
                人数++;
            }
            void 起きた(出来事 一つ){
                var 行=事.CreateRow().AppendValue(一つ.月).AppendValue(年月(一つ.月)).AppendValue(一つ.番号).AppendValue(一つ.種類);
                文字を足す(行,一つ.前);
                文字を足す(行,一つ.後);
                番号を足す(行,一つ.相手);
                行.EndRow();
                件数++;
            }
            変化を追う 追う=new(世界,現れた);
            for(var 月=0;月<月数;月++){ 追う.進める(現れた,起きた); }
        }
        実行する("COMMIT");
        return (人数,件数);

        void 実行する(string 文){
            using var 命令=線.CreateCommand();
            命令.CommandText=文;
            命令.ExecuteNonQuery();
        }
        string 年月(int 月){
            // 0 の月が、始めの年の 10 月。
            var 通し=始めの年*12+9+月;
            return string.Create(CultureInfo.InvariantCulture,$"{通し/12:0000}-{通し%12+1:00}");
        }
        static string 性の名(byte 性){
            if(性==0){ return "男"; }
            return "女";
        }
        static void 番号を足す(IDuckDBAppenderRow 行,int 値){
            if(値<0){
                行.AppendNullValue();
            }else{
                行.AppendValue(値);
            }
        }
        static void 文字を足す(IDuckDBAppenderRow 行,string? 値){
            if(値 is null){
                行.AppendNullValue();
            }else{
                行.AppendValue(値);
            }
        }
    }
}
