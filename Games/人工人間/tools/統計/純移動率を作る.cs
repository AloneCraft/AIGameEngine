// 2015 年から 2020 年の、一宮市の 5 年の純移動率を作り、統計/一宮市/純移動率.csv に書き出す。
//
// 使い方: dotnet run --file tools/統計/純移動率を作る.cs
//
// 5 歳ごとの組で「2020 年の人口 ÷（2015 年の 5 歳若い組の人口 × 5 年の生存率）− 1」とする。
// どちらの年も、国が同じ方法で不詳を補った表を使う。2020 年の 0〜14 歳は、補った合計から 15 歳以上を引き、元の表の年齢の割合で分ける。
// 生存率は、2015 年の一宮市の生命表から求める。0〜4 歳は、25〜29 歳と 30〜34 歳の平均とする（使う時は届け出の値に替わる）。

using System.Globalization;
using System.Runtime.CompilerServices;

var 所=Path.Combine(Path.GetDirectoryName(この場所())!,"..","..","統計","一宮市");
string[][]読む(string 名)=>[..File.ReadLines(Path.Combine(所,名)).Skip(1).Select(static 行=>行.Split(','))];
static double 数(string 字){
    if(字=="-"){ return 0; }
    return double.Parse(字,CultureInfo.InvariantCulture);
}
// 0〜4 歳から 85〜89 歳までと、90 歳以上。
double[]五歳(string[]行)=>[..Enumerable.Range(0,18).Select(組=>行[(2+組*5)..(7+組*5)].Sum(数)),行[92..103].Sum(数)];

List<string>出=["性,年齢の下限,五年の純移動率"];
foreach(var 性 in (string[])["男","女"]){
    var 元の今=読む("人口_年齢各歳.csv").Single(行=>行[0].EndsWith(性,StringComparison.Ordinal));
    var 前=五歳(読む("人口_年齢各歳_2015.csv").Single(行=>行[0].EndsWith(性,StringComparison.Ordinal)));
    var 補った=読む("年齢と配偶関係.csv").Single(行=>行[0].EndsWith(性,StringComparison.Ordinal)&&行[1]=="0_総数")[3..21].Select(数).ToArray();
    var 子=五歳(元の今)[..3];
    var 子の合計=数(元の今[1])-補った.Sum();
    double[]今=[..子.Select(値=>値*子の合計/子.Sum()),..補った[..15],補った[15..].Sum()];

    var 表=読む("死亡率_2015.csv").Where(行=>行[0]==性).ToArray();
    // 生まれた 1 人が、0、1、5、10、… 歳まで生きる割合。
    List<double>生存=[1];
    foreach(var 行 in 表){ 生存.Add(生存[^1]*(1-数(行[2]))); }
    double[]延べ=[生存[1]+(生存[1]+生存[2])*2,..Enumerable.Range(1,17).Select(組=>(生存[組+1]+生存[組+2])*2.5)];
    // 85 歳と 90 歳から先に生きる延べの年数。
    double 先(int 番)=>生存[番]*数(表[番][3]);
    double[]率=[0,..Enumerable.Range(1,18).Select(組=>{
        if(組==18){ return 今[18]/((前[17]+前[18])*先(19)/先(18))-1; }
        return 今[組]/(前[組-1]*延べ[組]/延べ[組-1])-1;
    })];
    率[0]=(率[5]+率[6])/2;
    for(var 組=0;組<率.Length;組++){ 出.Add(string.Create(CultureInfo.InvariantCulture,$"{性},{組*5},{率[組]:0.######}")); }
}
File.WriteAllText(Path.Combine(所,"純移動率.csv"),string.Join('\n',出)+'\n');
Console.WriteLine(string.Join('\n',出));

static string この場所([CallerFilePath]string 所="")=>所;
