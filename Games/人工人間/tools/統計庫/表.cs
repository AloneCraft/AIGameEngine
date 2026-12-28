using System.Text;

namespace 統計庫;

/// <summary>帳簿に使う、見出しつきの小さな CSV。</summary>
internal sealed class 表 {
    private readonly Dictionary<string,int>列=[];
    internal readonly string[]見出し;
    internal readonly List<string[]>行=[];

    internal 表(string 所){
        using var 読=new StreamReader(所);
        this.見出し=分ける(読)??throw new InvalidDataException($"{所}: 空のファイル");
        for(var 番=0;番<this.見出し.Length;番++){ this.列.Add(this.見出し[番],番); }
        while(分ける(読) is { } 値){
            if(値.Length!=this.見出し.Length){ throw new InvalidDataException($"{所}: {this.行.Count+2} 行目の列の数が {値.Length} で、見出しの {this.見出し.Length} と違う"); }
            this.行.Add(値);
        }
    }

    internal 表(string[]見出し,IEnumerable<string[]>行){
        this.見出し=見出し;
        for(var 番=0;番<見出し.Length;番++){ this.列.Add(見出し[番],番); }
        this.行.AddRange(行);
    }

    internal string 値(string[]行,string 名)=>行[this.列[名]];

    /// <summary>引用符の中の区切りと改行を読む。終わりなら null。</summary>
    internal static string[]?分ける(TextReader 読){
        if(読.Peek()<0){ return null; }
        List<string>値=[];
        StringBuilder 今=new();
        var 中=false;
        while(true){
            var 字=読.Read();
            if(字<0){ break; }
            if(中){
                if(字!='"'){
                    今.Append((char)字);
                }else if(読.Peek()=='"'){
                    読.Read();
                    今.Append('"');
                }else{
                    中=false;
                }
            }else if(字=='"'){
                中=true;
            }else if(字==','){
                値.Add(今.ToString());
                今.Clear();
            }else if(字=='\n'){
                break;
            }else if(字!='\r'){
                今.Append((char)字);
            }
        }
        値.Add(今.ToString());
        return [..値];
    }

    internal static string 囲む(string 値){
        if(値.AsSpan().IndexOfAny(",\"\n")<0){ return 値; }
        return $"\"{値.Replace("\"","\"\"")}\"";
    }

    internal static void 書く(string 所,string[]見出し,IEnumerable<string[]>行){
        StringBuilder 文=new();
        foreach(var 一行 in 行.Prepend(見出し)){ 文.AppendJoin(',',一行.Select(囲む)).Append('\n'); }
        File.WriteAllText(所,文.ToString());
    }
}
