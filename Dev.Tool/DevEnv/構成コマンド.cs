namespace Dev.Tool.DevEnv;
/// <summary><c>Dev.Tool env check|sync|install-hooks</c>: 開発環境の構成の検査と生成。</summary>
public static class 構成コマンド{
    public const string ルート目印="AIGameEngine.slnx";
    public static int 実行(string[]args){
        if(args.Length==0||(args[0]!="check"&&args[0]!="sync"&&args[0]!="install-hooks")){
            Console.Error.WriteLine("使い方: Dev.Tool env check|sync|install-hooks [--root <フォルダー>]");
            return 2;
        }
        string?起点=null;
        for(var 番号=1;番号<args.Length;番号++){
            if(args[番号]=="--root"&&番号+1<args.Length){
                起点=args[番号+1];
                番号++;
            }
        }
        var ルート=構成コマンド.ルートを探す(起点);
        if(ルート is null){
            Console.Error.WriteLine("リポジトリのルート（"+ルート目印+" があるフォルダー）が見つかりません。");
            return 2;
        }
        if(args[0]=="install-hooks"){
            return 開発環境.フックを有効にする(ルート,Console.Out);
        }
        if(args[0]=="sync"){
            var 変更=開発環境.同期(ルート);
            foreach(var パス in 変更){
                Console.WriteLine("更新しました: "+パス);
            }
            Console.WriteLine("更新したファイル: "+変更.Count+" 件");
            return 0;
        }
        var 違反一覧=開発環境.検査(ルート);
        foreach(var 違反 in 違反一覧){
            Console.WriteLine(違反);
        }
        Console.WriteLine("違反: "+違反一覧.Count+" 件");
        if(違反一覧.Count==0){
            return 0;
        }
        return 1;
    }
    /// <summary>開始位置から上へたどって、目印のファイルがあるフォルダーを返す。</summary>
    public static string?ルートを探す(string?起点){
        var フォルダー=new DirectoryInfo(起点??Directory.GetCurrentDirectory());
        while(フォルダー is not null){
            if(File.Exists(Path.Combine(フォルダー.FullName,ルート目印))){
                return フォルダー.FullName;
            }
            フォルダー=フォルダー.Parent;
        }
        return null;
    }
}
