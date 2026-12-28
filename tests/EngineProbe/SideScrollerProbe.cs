using System.Text.Json.Nodes;

namespace AIGameEngine.EngineProbe;

/// <summary>横スクロール見本の Web 版を 1920×1080 で撮り、6 倍の四角になっているかと、色の数を測る。左上の手紙の数だけは、画面の細かさで出る。</summary>
internal static class SideScrollerProbe{
    /// <summary>手紙の数の字が入る四角。場面に書いた、左から 32、上から 24 の場所と、大きさ 40 の字 6 つ分から決めた。</summary>
    private static bool IsLetter(int X,int Y)=>X is >=30 and <282&&Y is >=24 and <84;
    internal static JsonObject Web(){
        var Root=new DirectoryInfo(AppContext.BaseDirectory);
        while(!File.Exists(Path.Combine(Root.FullName,"AIGameEngine.slnx"))){ Root=Root.Parent??throw new DirectoryNotFoundException("AIGameEngine.slnx が見つかりません。"); }
        var Image=BrowserCapture.Take(Path.Combine(Root.FullName,"Games","横スクロール見本","bin","web","wwwroot"),1920,1080);
        var Colors=new HashSet<(int,int,int)>();
        var (Uneven,Letters)=(0,0);
        for(var Y=0;Y+6<=Image.Height;Y+=6){
            for(var X=0;X+6<=Image.Width;X+=6){
                var First=Image.At(X,Y);
                Colors.Add(First);
                if(Enumerable.Range(0,36).All(Index=>Image.At(X+Index%6,Y+Index/6)==First)){ continue; }
                if(IsLetter(X,Y)){ Letters++; }else{ Uneven++; }
            }
        }
        return new(){ ["unevenBlocks"]=Uneven,["letterBlocks"]=Letters,["distinctColors"]=Colors.Count };
    }
}
