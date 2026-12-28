using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using DuckDB.NET.Data;
using Microsoft.Data.Sqlite;

namespace 統計庫;

/// <summary>1 つの州か県。番号は境界の表の中の順。</summary>
internal sealed record 州(int 番号,string 記号,string 国,string 国の英語名,string 名,string 英語名,string 規格の記号,string 地方);

/// <summary>
/// 州と県の境界。輪は、経度と緯度の点の並び。輪の中か外かは、点から西へ引いた線が、輪の辺をまたぐ回数で決める。穴や飛び地があっても、同じ数え方でよい。
/// </summary>
internal sealed class 境界 {
    private const double 帯の幅=0.1;
    private const int 帯の数=1800;
    private const int 経度の数=360;
    private readonly record struct 辺(double 東,double 北,double 次の東,double 次の北);
    private readonly Dictionary<int,辺[]>[]帯;
    private readonly List<int>[]升=new List<int>[経度の数*180];

    internal 境界(IReadOnlyList<(double 東,double 北)[][]>形){
        var 集め=new Dictionary<int,List<辺>>[形.Count];
        for(var 番=0;番<形.Count;番++){
            集め[番]=[];
            HashSet<int>触れた升=[];
            foreach(var 輪 in 形[番]){
                for(var 点=0;点+1<輪.Length;点++){
                    var (甲,乙)=(輪[点],輪[点+1]);
                    for(var 段=段の番号(Math.Min(甲.北,乙.北));段<=段の番号(Math.Max(甲.北,乙.北));段++){
                        if(!集め[番].TryGetValue(段,out var 中)){ 集め[番][段]=中=[]; }
                        中.Add(new(甲.東,甲.北,乙.東,乙.北));
                    }
                }
                var (西,東端)=(輪.Min(static 点=>点.東),輪.Max(static 点=>点.東));
                var (南,北端)=(輪.Min(static 点=>点.北),輪.Max(static 点=>点.北));
                for(var 縦=升の縦(南);縦<=升の縦(北端);縦++){
                    for(var 横=升の横(西);横<=升の横(東端);横++){ 触れた升.Add(縦*経度の数+横); }
                }
            }
            foreach(var 一つ in 触れた升){ (this.升[一つ]??=[]).Add(番); }
        }
        this.帯=[..集め.Select(static 一つ=>一つ.ToDictionary(static 組=>組.Key,static 組=>組.Value.ToArray()))];
    }

    private static int 段の番号(double 北)=>Math.Clamp((int)Math.Floor((北+90)/帯の幅),0,帯の数-1);
    private static int 升の縦(double 北)=>Math.Clamp((int)Math.Floor(北+90),0,179);
    private static int 升の横(double 東)=>Math.Clamp((int)Math.Floor(東+180),0,経度の数-1);

    /// <summary>点の入っている所の番号。どこにも入っていなければ -1。</summary>
    internal int 探す(double 東,double 北){
        if(this.升[升の縦(北)*経度の数+升の横(東)] is not { } 候補){ return -1; }
        foreach(var 番 in 候補){
            if(!this.帯[番].TryGetValue(段の番号(北),out var 辺たち)){ continue; }
            var 中=false;
            foreach(var 一つ in 辺たち){
                if(一つ.北>北!=一つ.次の北>北&&東<(一つ.次の東-一つ.東)*(北-一つ.北)/(一つ.次の北-一つ.北)+一つ.東){ 中=!中; }
            }
            if(中){ return 番; }
        }
        return -1;
    }

    /// <summary>海岸の升は、中心が海に落ちることがある。近い所から順に、まわりの 8 つの向きを探す。</summary>
    internal int 近くも探す(double 東,double 北){
        var 番=this.探す(東,北);
        for(var 遠さ=0.02;番<0&&遠さ<=0.32;遠さ*=2){
            for(var 向き=0;番<0&&向き<8;向き++){
                var 角=向き*Math.PI/4;
                番=this.探す(東+遠さ*Math.Cos(角)/Math.Max(0.1,Math.Cos(北*Math.PI/180)),北+遠さ*Math.Sin(角));
            }
        }
        return 番;
    }
}

/// <summary>世界の州と県。境界の表と、人口の格子を重ねて、州ごとの人口を数える。</summary>
internal static class 世界の州 {
    internal const string 境界の表="自然地球_州と県の境界";
    internal const string 格子="コントゥール_人口の格子2023_3km";
    internal const string 公の人口="公開データ_州の人口2020";
    internal const string 公の名簿="公開データ_州の名簿2020";
    internal const string 中国="中国の省の人口1920から2009";
    internal const string アメリカ="アメリカの州の人口1900から2025";

    /// <summary>境界の表の国の記号は、国連の物と違うことがある。</summary>
    private static readonly Dictionary<string,string>国の読み替え=new(){ ["PSX"]="PSE",["SDS"]="SSD",["SAH"]="ESH",["KOS"]="XKX",["SOL"]="SOM",["CYN"]="CYP",["ALD"]="FIN",["KAB"]="KAZ" };

    internal static List<州>名簿(byte[]表,IReadOnlySet<string>国連の国){
        var 数=(int)BinaryPrimitives.ReadUInt32LittleEndian(表.AsSpan(4));
        int 頭=BinaryPrimitives.ReadUInt16LittleEndian(表.AsSpan(8)),幅=BinaryPrimitives.ReadUInt16LittleEndian(表.AsSpan(10));
        Dictionary<string,(int 所,int 幅)>列=[];
        var 次=1;
        for(var 所=32;表[所]!=13;所+=32){
            var 名=Encoding.ASCII.GetString(表,所,11);
            列[名[..名.IndexOf('\0')]]=(次,表[所+16]);
            次+=表[所+16];
        }
        List<州>出=[];
        for(var 番=0;番<数;番++){
            string 値(string 名)=>Encoding.UTF8.GetString(表,頭+番*幅+列[名].所,列[名].幅).Trim('\0',' ');
            var 国="";
            foreach(var 候補 in new[]{ 値("gu_a3"),値("adm0_a3"),国の読み替え.GetValueOrDefault(値("adm0_a3"),"") }){
                if(国.Length==0&&国連の国.Contains(候補)){ 国=候補; }
            }
            var 英語名=値("name_en");
            if(英語名.Length==0){ 英語名=値("name"); }
            var 名前=値("name_ja");
            if(名前.Length==0){ 名前=英語名; }
            出.Add(new(番,値("adm1_code"),国,値("admin"),名前,英語名,値("iso_3166_2"),値("region")));
        }
        return 出;
    }

    internal static List<(double 東,double 北)[][]>輪たち(byte[]形){
        List<(double,double)[][]>出=[];
        for(var 所=100;所<形.Length;){
            var 長さ=BinaryPrimitives.ReadInt32BigEndian(形.AsSpan(所+4))*2;
            var 中=形.AsSpan(所+8,長さ);
            所+=8+長さ;
            if(BinaryPrimitives.ReadInt32LittleEndian(中)!=5){ throw new InvalidDataException("境界の表に、面でない形がある"); }
            int 輪の数=BinaryPrimitives.ReadInt32LittleEndian(中[36..]),点の数=BinaryPrimitives.ReadInt32LittleEndian(中[40..]);
            var 輪=new (double,double)[輪の数][];
            for(var 番=0;番<輪の数;番++){
                var 始め=BinaryPrimitives.ReadInt32LittleEndian(中[(44+番*4)..]);
                var 終わり=点の数;
                if(番+1<輪の数){ 終わり=BinaryPrimitives.ReadInt32LittleEndian(中[(48+番*4)..]); }
                輪[番]=new (double,double)[終わり-始め];
                for(var 点=始め;点<終わり;点++){
                    var 位置=中[(44+輪の数*4+点*16)..];
                    輪[番][点-始め]=(BinaryPrimitives.ReadDoubleLittleEndian(位置),BinaryPrimitives.ReadDoubleLittleEndian(位置[8..]));
                }
            }
            出.Add(輪);
        }
        return 出;
    }

    /// <summary>六角形の升の中心と人口。中心は、升を囲む四角の真ん中とする。</summary>
    private static IEnumerable<(double 東,double 北,double 人)>升たち(string 圧縮した所,string 途中){
        try{
            using(var 元=new GZipStream(File.OpenRead(圧縮した所),CompressionMode.Decompress))using(var 先=File.Create(途中)){ 元.CopyTo(先); }
            using var 線=new SqliteConnection($"Data Source={途中};Mode=ReadOnly;Pooling=False");
            線.Open();
            using var 命令=線.CreateCommand();
            命令.CommandText="select substr(geom,1,40),population from population";
            using var 読=命令.ExecuteReader();
            while(読.Read()){ yield return 升(読.GetFieldValue<byte[]>(0),読.GetDouble(1)); }
        }finally{
            File.Delete(途中);
        }
    }

    internal static (double 東,double 北,double 人)升(byte[]頭,double 人){
        // 先頭は「GP」、版、旗、座標の決まりの番号。その後に、囲む四角の西、東、南、北が続く。
        if(頭[0]!='G'||頭[1]!='P'||(頭[3]&0x0F)!=3){ throw new InvalidDataException("人口の格子の形が、覚えた物と違う"); }
        double 数(int 番)=>BinaryPrimitives.ReadDoubleLittleEndian(頭.AsSpan(8+番*8));
        const double 半径=6378137;
        return ((数(0)+数(1))/2/半径*180/Math.PI,(2*Math.Atan(Math.Exp((数(2)+数(3))/2/半径))-Math.PI/2)*180/Math.PI,人);
    }

    private static byte[]中身(ZipArchive 箱,string 終わり){
        using var 流=箱.Entries.Single(口=>口.FullName.EndsWith(終わり,StringComparison.Ordinal)).Open();
        using var 先=new MemoryStream();
        流.CopyTo(先);
        return 先.ToArray();
    }

    /// <summary>中国の表の「China」は全部の合計なので外す。人口は 1 万人が 1。</summary>
    internal static IEnumerable<(string 名,int 年,double 値)>中国の表(IEnumerable<string[]>行){
        var 中=false;
        foreach(var 一行 in 行){
            if(!中){
                if(一行.Length>3&&一行[0]=="year"&&一行[1]=="province"){ 中=true; }
                continue;
            }
            if(一行.Length>3&&一行[1]!="China"&&int.TryParse(一行[0],CultureInfo.InvariantCulture,out var 年)&&一行[3].Length>0){ yield return (一行[1],年,double.Parse(一行[3],CultureInfo.InvariantCulture)*10000); }
        }
        if(!中){ throw new InvalidDataException("中国の表の見出しが違う"); }
    }

    private static IEnumerable<string[]>文字の行(string 所){
        using var 読=new StreamReader(所,new UTF8Encoding(false,true));
        while(表.分ける(読) is { } 値){ yield return 値; }
    }

    internal static (int 州の数,double 数えた人,double 落ちた人)入れる(string ふつうの根,string 途中,Func<string,string>原本の所,IReadOnlySet<string>国連の国){
        List<州>州たち;
        境界 線引き;
        using(var 箱=ZipFile.OpenRead(原本の所(境界の表))){
            州たち=名簿(中身(箱,".dbf"),国連の国);
            var 形=輪たち(中身(箱,".shp"));
            if(形.Count!=州たち.Count){ throw new InvalidDataException("境界の数と、名前の数が違う"); }
            線引き=new(形);
        }
        var 人=new double[州たち.Count];
        var 落ちた=0.0;
        foreach(var (東,北,数) in 升たち(原本の所(格子),途中)){
            var 番=線引き.近くも探す(東,北);
            if(番<0){ 落ちた+=数; }else{ 人[番]+=数; }
        }
        var 所=Directory.CreateDirectory(Path.Combine(ふつうの根,"元_州")).FullName;
        using var 線=new DuckDBConnection("Data Source=:memory:");
        線.Open();
        庫.実行(線,"create table 州(記号 varchar,国 varchar,名 varchar,英語名 varchar,規格の記号 varchar,地方 varchar,格子の人口 double);create table 昔(資料 varchar,名 varchar,年 integer,値 double);create table 公(規格の記号 varchar,国 varchar,値 double)");
        using(var 足す=線.CreateAppender("州")){
            // 国連の国に入らない無人の島や基地は、使わない。
            foreach(var 一つ in 州たち.Where(static 一つ=>一つ.国.Length>0)){ 足す.CreateRow().AppendValue(一つ.記号).AppendValue(一つ.国).AppendValue(一つ.名).AppendValue(一つ.英語名).AppendValue(一つ.規格の記号).AppendValue(一つ.地方).AppendValue(人[一つ.番号]).EndRow(); }
        }
        using(var 足す=線.CreateAppender("昔")){
            foreach(var (名,年,値) in 中国の表(原本.行(原本の所(中国)))){ 足す.CreateRow().AppendValue("中国").AppendValue(名).AppendValue(年).AppendValue(値).EndRow(); }
            foreach(var 行 in 文字の行(原本の所(アメリカ))){ 足す.CreateRow().AppendValue("アメリカ").AppendValue(行[0]).AppendValue(int.Parse(行[1],CultureInfo.InvariantCulture)).AppendValue(double.Parse(行[2],CultureInfo.InvariantCulture)).EndRow(); }
        }
        var 人口=文字の行(原本の所(公の人口)).Skip(1).Where(static 行=>行[1].Length>0).ToDictionary(static 行=>行[0],static 行=>行[1]);
        var 名簿の行=文字の行(原本の所(公の名簿)).ToArray();
        int 列(string 名)=>Array.IndexOf(名簿の行[0],名);
        using(var 足す=線.CreateAppender("公")){
            foreach(var 行 in 名簿の行.Skip(1).Where(行=>行[列("aggregation_level")]=="1"&&人口.ContainsKey(行[0]))){ 足す.CreateRow().AppendValue(行[0].Replace('_','-')).AppendValue(行[列("iso_3166_1_alpha_3")]).AppendValue(double.Parse(人口[行[0]],CultureInfo.InvariantCulture)).EndRow(); }
        }
        foreach(var 名 in new[]{ "州","昔","公" }){ 全国の庫.書く(線,名,Path.Combine(所,名+".parquet"),"all"); }
        return (州たち.Count(static 一つ=>一つ.国.Length>0),人.Sum(),落ちた);
    }
}
