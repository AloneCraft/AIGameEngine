namespace 統計庫;

public class 封印の試験 {
    private static readonly 帳簿 帳=new(作り物.帳簿の所);
    private static readonly 資料 普通=帳.資料[作り物.配偶];

    [Fact]public void 調べる(){
        {
            //2025年の国勢調査の、市区町村と町の表は取らない
            Assert.Equal(扱い.取らない,帳.封印.調べる(普通 with{ 終わり=new(2025,10,1) }));
            Assert.Equal(扱い.取らない,帳.封印.調べる(普通 with{ 終わり=new(2025,10,1),細かさ="町丁・字" }));
        }
        {
            //2025年でも、全国の表と、ほかの調査は取れる
            Assert.Equal(扱い.ふつう,帳.封印.調べる(普通 with{ 終わり=new(2025,10,1),細かさ="全国" }));
            Assert.Equal(扱い.ふつう,帳.封印.調べる(普通 with{ 終わり=new(2025,10,1),調査="人口動態統計" }));
        }
        {
            //2025年の国勢調査の値が入る「すがた」の2026年の版から後は、開かない
            var 版=帳.資料["統計でみる市区町村のすがた2025_経済基盤"];
            Assert.Equal(扱い.ふつう,帳.封印.調べる(版));
            Assert.Equal(扱い.取らない,帳.封印.調べる(版 with{ 終わり=new(2024,12,31) }));
        }
        {
            //取っておく表は、保管場所だけに置く
            Assert.Equal(7,帳.資料.Values.Count(一つ=>帳.封印.調べる(一つ)==扱い.保管場所だけ));
        }
        {
            Assert.Equal(扱い.ふつう,帳.封印.調べる(普通));
        }
    }

    [Fact]public void 地域の名たち(){
        // 窓口が「封印している」と答えるための、番号と名前だけ。
        Assert.Equal(["23206","春日井","春日井市"],new 帳簿(作り物.帳簿の所).封印.地域の名たち.Order(StringComparer.Ordinal));
    }

    [Fact]public void 封印した地域か(){
        Assert.True(帳.封印.封印した地域か(["a","23206_春日井市"]));
        Assert.True(帳.封印.封印した地域か(["23206"]));
        Assert.True(帳.封印.封印した地域か(["愛知県春日井保健所"]));
        //2005年の表は、コードの後に印が付き、名前の字の間に空白がある
        Assert.True(帳.封印.封印した地域か(["00511","23206**     "]));
        Assert.True(帳.封印.封印した地域か(["206 春　　日　　井　　市　Kasugai shi"]));
        Assert.False(帳.封印.封印した地域か(["23203_一宮市","愛知県"]));
    }
}

public class 保管場所の試験 {
    [Fact]public void 作る(){
        using 仮の所 所=new();
        {
            Assert.Throws<InvalidOperationException>(static ()=>new 保管場所(null));
        }
        {
            //Git のリポジトリの中と、そこへつながるリンクは断る
            var 中=Directory.CreateDirectory(Path.Combine(所.根,"リポジトリ","深い所")).FullName;
            Directory.CreateDirectory(Path.Combine(所.根,"リポジトリ",".git"));
            Assert.Throws<InvalidOperationException>(()=>new 保管場所(中));
            var リンク=Path.Combine(所.根,"リンク");
            try {
                Directory.CreateSymbolicLink(リンク,中);
            }catch(IOException 例外)when(OperatingSystem.IsWindows()&&例外.HResult==unchecked((int)0x80070522)){
                // シンボリックリンク作成権限のない Windows でも、同じリンク先の検査を通す。
                var 設定=new System.Diagnostics.ProcessStartInfo("powershell.exe"){
                    UseShellExecute=false,CreateNoWindow=true,
                    ArgumentList={ "-NoProfile","-NonInteractive","-Command","New-Item -ItemType Junction -Path $env:TEST_LINK -Target $env:TEST_TARGET -ErrorAction Stop | Out-Null" }
                };
                設定.Environment["TEST_LINK"]=リンク;
                設定.Environment["TEST_TARGET"]=中;
                using var 作成=System.Diagnostics.Process.Start(設定)!;
                作成.WaitForExit();
                Assert.Equal(0,作成.ExitCode);
            }
            try {
                Assert.Equal(中,new DirectoryInfo(リンク).ResolveLinkTarget(true)!.FullName);
                Assert.Throws<InvalidOperationException>(()=>new 保管場所(リンク));
            }finally{
                Directory.Delete(リンク,false);
            }
        }
        {
            Assert.Equal(所.根,new 保管場所(所.根).根);
        }
        {
            //まだないフォルダーは作る。リポジトリの中なら、作らずに断る
            var 新しい=Path.Combine(所.根,"新しい","保管");
            Assert.Equal(新しい,new 保管場所(新しい).根);
            Assert.True(Directory.Exists(新しい));
            var 中の新しい=Path.Combine(所.根,"リポジトリ","まだない");
            Assert.Throws<InvalidOperationException>(()=>new 保管場所(中の新しい));
            Assert.False(Directory.Exists(中の新しい));
        }
    }
}
