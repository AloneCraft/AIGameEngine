namespace Tests.Kit;
/// <summary>試験が作るフォルダーの置き場。環境変数 AIGAMEENGINE_TEST_DATA_ROOT（絶対パス）で場所を変えられる。
/// 未指定のときは実行ファイルのフォルダーの下に作る。</summary>
public static class 試験パス{
    public const string ルート環境変数="AIGAMEENGINE_TEST_DATA_ROOT";
    public static string ルート{
        get{
            var 指定値=Environment.GetEnvironmentVariable(ルート環境変数);
            if(string.IsNullOrWhiteSpace(指定値)){
                return Path.Combine(AppContext.BaseDirectory,"TestData");
            }
            if(!Path.IsPathFullyQualified(指定値)){
                throw new InvalidOperationException(ルート環境変数+" は絶対パスで指定してください。");
            }
            return Path.GetFullPath(指定値);
        }
    }
    /// <summary>クラス名/メソッド名/ケース名の順にたどる。</summary>
    public static string 空のフォルダーを作る(string クラス名,string メソッド名,string ケース名=""){
        var パス=Path.Combine(試験パス.ルート,クラス名,メソッド名,ケース名);
        if(System.IO.Directory.Exists(パス)){
            //git が作る読み取り専用のファイル（.git/objects）があっても消せるように、属性を外してから消す
            foreach(var ファイル in System.IO.Directory.EnumerateFiles(パス,"*",SearchOption.AllDirectories)){
                File.SetAttributes(ファイル,FileAttributes.Normal);
            }
            System.IO.Directory.Delete(パス,true);
        }
        System.IO.Directory.CreateDirectory(パス);
        return パス;
    }
    /// <summary>目印は AIGameEngine.slnx。</summary>
    public static string リポジトリのルート(){
        var フォルダー=new DirectoryInfo(AppContext.BaseDirectory);
        while(フォルダー is not null){
            if(File.Exists(Path.Combine(フォルダー.FullName,"AIGameEngine.slnx"))){
                return フォルダー.FullName;
            }
            フォルダー=フォルダー.Parent;
        }
        throw new InvalidOperationException("リポジトリのルートが見つかりません。");
    }
    /// <summary>途中のフォルダーも作る。BOM 無しの UTF-8 で書く。</summary>
    public static string 書き込む(string フォルダー,string 相対パス,string 内容){
        var パス=Path.Combine(フォルダー,相対パス);
        System.IO.Directory.CreateDirectory(Path.GetDirectoryName(パス)!);
        File.WriteAllText(パス,内容,new System.Text.UTF8Encoding(false));
        return パス;
    }
}
