using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Xml;

namespace 統計庫;

/// <summary>公式のファイルを取り、書かれたままの文字を 1 行ずつ返す。</summary>
internal static class 原本 {
    private const long 大きさの上限=200_000_000;

    /// <summary>新しい空のフォルダーへ取る。名乗りは道具の名前だけにする。</summary>
    internal static async Task<控え>取る(HttpClient 網,資料 表,保管場所 保管,控え?前){
        var 所=保管.原本(表);
        if(!File.Exists(所)){
            var 箱=保管.原本の所(表);
            if(Directory.Exists(箱)&&Directory.EnumerateFileSystemEntries(箱).Any()){ throw new IOException($"{表.名}: 取る先のフォルダーが空でない"); }
            Directory.CreateDirectory(箱);
            var 途中=Path.Combine(箱,"途中");
            for(var 回=1;;回++){
                try{
                    using var 答え=await 網.GetAsync(表.場所,HttpCompletionOption.ResponseHeadersRead);
                    答え.EnsureSuccessStatusCode();
                    await using var 元=await 答え.Content.ReadAsStreamAsync();
                    await using var 先=File.Create(途中);
                    await 元.CopyToAsync(先);
                    if(先.Length is 0 or >大きさの上限){ throw new InvalidDataException($"{表.名}: 大きさが {先.Length} で、おかしい"); }
                    break;
                }catch(Exception 失敗)when(回<3&&失敗 is HttpRequestException or IOException){
                    await Task.Delay(TimeSpan.FromSeconds(3*回));
                }
            }
            if(new Uri(表.場所).AbsolutePath.StartsWith("/api/access/datafiles/",StringComparison.Ordinal)){ 中身だけにする(途中); }
            File.Move(途中,所);
        }
        await using var 流=File.OpenRead(所);
        var 指紋=Convert.ToHexStringLower(await SHA256.HashDataAsync(流));
        if(前 is not null&&前.指紋!=指紋){ throw new InvalidDataException($"{表.名}: 指紋が帳簿と違う。直された表なら、新しい版の資料として帳簿に足す"); }
        return 前??new(表.名,流.Length,指紋,DateTime.UtcNow.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture));
    }

    /// <summary>研究データの置き場は、取るたびに時刻を書いた箱に詰め直す。同じ物は同じ指紋になるように、中の 1 つのファイルだけを残す。</summary>
    internal static void 中身だけにする(string 所){
        var 出した物=所+".中身";
        using(var 箱=ZipFile.OpenRead(所)){
            var 中=箱.Entries.Where(static 口=>口.FullName!="MANIFEST.TXT").ToArray();
            if(中.Length!=1){ throw new InvalidDataException($"箱の中のファイルが {中.Length} 個ある"); }
            中[0].ExtractToFile(出した物);
        }
        File.Move(出した物,所,true);
    }

    /// <summary>新しい形式の表計算の、シートの数。</summary>
    internal static int 枚数(string 所){
        using var 箱=ZipFile.OpenRead(所);
        return 箱.Entries.Count(static 口=>口.FullName.StartsWith("xl/worksheets/sheet",StringComparison.Ordinal));
    }

    /// <summary>先頭の 2 文字で、表計算のファイル（新しい形式と古い形式）か、文字のファイルかを見分ける。</summary>
    internal static IEnumerable<string[]>行(string 所,int 何枚目=0){
        using(var 流=File.OpenRead(所)){
            var 頭=(流.ReadByte(),流.ReadByte());
            if(頭==('P','K')){ return 表計算の行(所,何枚目); }
            if(頭==(0xD0,0xCF)){ return 古い表計算の行(所,何枚目); }
        }
        return 文字の行(所);
    }

    private static IEnumerable<string[]>文字の行(string 所){
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        // 読めない文字があれば、置き換えずに止まる。
        using var 読=new StreamReader(所,Encoding.GetEncoding(932,EncoderFallback.ExceptionFallback,DecoderFallback.ExceptionFallback));
        while(表.分ける(読) is { } 値){ yield return 値; }
    }

    private static IEnumerable<string[]>古い表計算の行(string 所,int 何枚目){
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        using var 読=ExcelDataReader.ExcelReaderFactory.CreateBinaryReader(File.OpenRead(所));
        for(var 番=0;番<何枚目;番++){
            if(!読.NextResult()){ throw new ArgumentOutOfRangeException(nameof(何枚目),$"シートが {番+1} 枚しかない"); }
        }
        while(読.Read()){
            // 古い形式は、数を文字ではなく数のまま持つ。元に戻せる、最も短い文字にする。
            yield return [..Enumerable.Range(0,読.FieldCount).Select(列=>読.GetValue(列) switch{
                null=>"",
                double 数=>数.ToString("R",CultureInfo.InvariantCulture),
                IFormattable 数=>数.ToString(null,CultureInfo.InvariantCulture),
                var 値=>値.ToString()??"",
            })];
        }
    }

    private static IEnumerable<string[]>表計算の行(string 所,int 何枚目){
        using var 箱=ZipFile.OpenRead(所);
        List<string>共有=[];
        if(箱.GetEntry("xl/sharedStrings.xml") is { } 共有の口){
            using var 読=XmlReader.Create(共有の口.Open());
            StringBuilder 今=new();
            while(読.Read()){
                // 読みがな（rPh）は、値に含めない。
                while(読.NodeType==XmlNodeType.Element&&読.LocalName=="rPh"){ 読.Skip(); }
                if(読.NodeType==XmlNodeType.Element&&読.LocalName=="si"){
                    今.Clear();
                }else if(読.NodeType is XmlNodeType.Text or XmlNodeType.SignificantWhitespace){
                    今.Append(読.Value);
                }else if(読.NodeType==XmlNodeType.EndElement&&読.LocalName=="si"){
                    共有.Add(今.ToString());
                }
            }
        }
        var 紙=箱.Entries.Where(static 口=>口.FullName.StartsWith("xl/worksheets/sheet",StringComparison.Ordinal)).OrderBy(static 口=>口.FullName,StringComparer.Ordinal).ElementAt(何枚目);
        using var 本=XmlReader.Create(紙.Open());
        List<string>行=[];
        var 位=0;
        var 種="";
        var 値の中=false;
        while(本.Read()){
            if(本.NodeType==XmlNodeType.Element){
                if(本.LocalName=="row"){
                    行.Clear();
                }else if(本.LocalName=="c"){
                    位=列の位置(本.GetAttribute("r")!);
                    種=本.GetAttribute("t")??"";
                }else if(本.LocalName is "v" or "t"){
                    値の中=!本.IsEmptyElement;
                }
            }else if(値の中&&本.NodeType is XmlNodeType.Text or XmlNodeType.SignificantWhitespace){
                while(行.Count<=位){ 行.Add(""); }
                if(種=="s"){
                    行[位]=共有[int.Parse(本.Value,CultureInfo.InvariantCulture)];
                }else{
                    行[位]=本.Value;
                }
            }else if(本.NodeType==XmlNodeType.EndElement){
                if(本.LocalName is "v" or "t"){
                    値の中=false;
                }else if(本.LocalName=="row"){
                    yield return [..行];
                }
            }
        }
    }

    private static int 列の位置(string 番地){
        var 位=0;
        foreach(var 字 in 番地){
            if(!char.IsAsciiLetterUpper(字)){ break; }
            位=位*26+字-'A'+1;
        }
        return 位-1;
    }
}
