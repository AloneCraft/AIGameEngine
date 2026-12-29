using System.Buffers.Binary;

namespace 統計庫;

public class 世界の州の試験 {
    private static (double,double)[]四角(double 西,double 南,double 東,double 北)=>[(西,南),(西,北),(東,北),(東,南),(西,南)];

    [Fact,Trait("Category","Unit")]public void 探す(){
        // 1 つ目は穴のある四角と飛び地。2 つ目は、その穴の中の四角。
        境界 線引き=new([[四角(0,0,10,10),四角(4,4,6,6),四角(20,0,21,1)],[四角(4,4,6,6)]]);
        {
            //中に入っている点
            Assert.Equal(0,線引き.探す(1,1));
            Assert.Equal(0,線引き.探す(20.5,0.5));
        }
        {
            //穴の中は、別の州
            Assert.Equal(1,線引き.探す(5,5));
        }
        {
            //どこにも入っていない点
            Assert.Equal(-1,線引き.探す(15,5));
            Assert.Equal(-1,線引き.探す(-170,-80));
        }
    }

    [Fact,Trait("Category","Unit")]public void 近くも探す(){
        境界 線引き=new([[四角(0,0,10,10)]]);
        {
            //海岸から少し離れた点は、近い州に入れる
            Assert.Equal(0,線引き.近くも探す(10.1,5));
        }
        {
            //遠い海の点は、入れない
            Assert.Equal(-1,線引き.近くも探す(12,5));
        }
    }

    [Fact,Trait("Category","Unit")]public void 升(){
        var 頭=new byte[40];
        (頭[0],頭[1],頭[3])=((byte)'G',(byte)'P',3);
        double[]四隅=[15028131,15028133,4163881,4163883];
        for(var 番=0;番<4;番++){ BinaryPrimitives.WriteDoubleLittleEndian(頭.AsSpan(8+番*8),四隅[番]); }
        {
            //地図の平らな座標を、経度と緯度に直す
            var (東,北,人)=世界の州.升(頭,7);
            Assert.Equal(135.0,東,3);
            Assert.Equal(35.0,北,3);
            Assert.Equal(7,人);
        }
        {
            //知らない形は止める
            頭[0]=0;
            Assert.Throws<InvalidDataException>(()=>世界の州.升(頭,7));
        }
    }

    [Fact,Trait("Category","Unit")]public void 中国の表(){
        string[]見出し=["year","province","Province code","population "];
        {
            //合計の行と、値のない行は使わない。1 万人を 1 人に直す
            var 出=世界の州.中国の表([見出し,["","","","*1000"],["1920","Shanxi","2","1000.5"],["1921","Shanxi","2",""],["1920","China","25","9000"]]).ToArray();
            Assert.Equal([("Shanxi",1920,10005000.0)],出);
        }
        {
            //見出しが違えば止まる
            Assert.Throws<InvalidDataException>(()=>世界の州.中国の表([["年","省"]]).ToArray());
        }
    }
}
