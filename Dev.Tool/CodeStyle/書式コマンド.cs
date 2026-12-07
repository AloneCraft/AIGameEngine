namespace Dev.Tool.CodeStyle;
/// <summary><c>Dev.Tool style check|fix</c>: 書式の検査と整形。</summary>
public static class 書式コマンド{
    public static int 実行(string[]args){
        if(args.Length==0||(args[0]!="check"&&args[0]!="fix")){
            Console.Error.WriteLine("使い方: Dev.Tool style check|fix [--root <フォルダー>]");
            return 2;
        }
        string?起点=null;
        for(var 番号=1;番号<args.Length;番号++){
            if(args[番号]=="--root"&&番号+1<args.Length){
                起点=args[番号+1];
                番号++;
            }
        }
        var ルート=実行器.ルートを探す(起点);
        if(ルート is null){
            Console.Error.WriteLine("リポジトリのルート（"+実行器.ルート目印+" があるフォルダー）が見つかりません。");
            return 2;
        }
        return 実行器.実行(ルート,args[0]=="fix",Console.Out);
    }
}
