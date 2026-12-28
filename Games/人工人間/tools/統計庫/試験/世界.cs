namespace 統計庫;

public class 世界の試験 {
    private static readonly string[]指標の見出し=["LocTypeName","ISO3_code","Location","Variant","Time","TPopulation1July","TPopulationMale1July","TPopulationFemale1July","Births","Deaths","NetMigrations","TFR","LEx","LExMale","LExFemale","IMR"];

    private static string[]指標の行(string 種類,string 記号,string 見通し="Medium")=>[種類,記号,"名",見通し,"1950","10","4","6","1","1","0","2.5","60","58","62",""];

    [Fact]public void 指標(){
        {
            //国と世界全体だけを読む。空の欄は飛ばす
            var 値=世界.指標([指標の見出し,指標の行("Country/Area","JPN"),指標の行("World",""),指標の行("Region","")]).ToArray();
            Assert.Equal(["JPN","WLD"],値.Select(static 一つ=>一つ.国).Distinct());
            Assert.Equal(20,値.Length);
            Assert.Contains(new 国の値("JPN","名",1950,"7月1日","人口","男",null,null,"4",1000),値);
            Assert.Contains(new 国の値("JPN","名",1950,"1年間","合計特殊出生率","総数",null,null,"2.5",1),値);
        }
        {
            //知らない見通しと、記号のない国では止まる
            Assert.Throws<InvalidDataException>(()=>世界.指標([指標の見出し,指標の行("Country/Area","JPN","High")]).ToArray());
            Assert.Throws<InvalidDataException>(()=>世界.指標([指標の見出し,指標の行("Country/Area","")]).ToArray());
        }
    }

    [Fact]public void 年齢(){
        string[]見出し=["LocTypeName","ISO3_code","Location","Variant","Time","AgeGrp","AgeGrpStart","AgeGrpSpan","PopMale","PopFemale","PopTotal"];
        var 値=世界.年齢([見出し,["Country/Area","JPN","Japan","Medium","1950","0-4","0","5","1","2","3"],["Country/Area","JPN","Japan","Medium","1950","100+","100","-1","4","5","9"]]).ToArray();
        Assert.Equal((0,5),(値[0].下限,値[0].上限));
        Assert.Equal((100,(int?)null),(値[5].下限,値[5].上限));
        Assert.Equal(("総数","9"),(値[5].性,値[5].文字));
    }

    [Fact]public void 生命表(){
        string[]見出し=["LocTypeName","ISO3_code","Location","Variant","Time","Sex","AgeGrp","AgeGrpStart","AgeGrpSpan","lx","Lx"];
        var 値=世界.生命表([見出し,["Country/Area","JPN","Japan","Medium","1950","Male","0","0","1","9","8"],["Country/Area","JPN","Japan","Medium","1950","Total","0","0","1","7","6"],["Country/Area","JPN","Japan","Medium","1950","Total","100+","100","-1","5","4"]]).ToArray();
        //男だけの行は使わない。生き残る人（lx）ではなく、生きる年数（Lx）を読む
        Assert.Equal([new 国の値("JPN","Japan",1950,"1年間","生存延べ年数","総数",0,1,"6",1),new 国の値("JPN","Japan",1950,"1年間","生存延べ年数","総数",100,null,"4",1)],値);
    }

    [Fact]public void マディソンの表(){
        string[]見出し=["countrycode","country","region","year","gdppc","pop"];
        {
            var 値=世界.マディソンの表([見出し,["JPN","Japan","","1","","3000"]],[["","World Population"],["1820","1042017"]]).ToArray();
            Assert.Equal([("JPN",1,"3000"),("WLD",1820,"1042017")],値.Select(static 一つ=>(一つ.国,一つ.年,一つ.文字)));
        }
        {
            Assert.Throws<InvalidDataException>(()=>世界.マディソンの表([["国"]],[]).ToArray());
            Assert.Throws<InvalidDataException>(()=>世界.マディソンの表([見出し],[["年"]]).ToArray());
        }
    }

    [Fact]public void クリオの表(){
        string[]見出し=["","","ccode","","","","1500","1600"];
        Assert.Equal([("008",1600,"200")],世界.クリオの表([["Total Population"],見出し,["","","8","Albania","","","","200"]]).Select(static 一つ=>(一つ.国,一つ.年,一つ.文字)));
        Assert.Throws<InvalidDataException>(()=>世界.クリオの表([["","","番号"]]).ToArray());
    }

    [Fact]public void 年鑑の表(){
        var 値=世界.年鑑の表([["","","Total","Male","Female"],["","1872","34806","17666","17140","","","569","405"],["注"]]).ToArray();
        Assert.Equal(["34806","17666","17140","569","405"],値.Select(static 一つ=>一つ.文字));
        Assert.All(値,static 一つ=>Assert.Equal(("JPN",1872,1000),(一つ.国,一つ.年,一つ.倍)));
    }
}
