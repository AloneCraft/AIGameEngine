using System.Globalization;

namespace CSharpGameEngine.Ui;

/// <summary>字幕を出す区間の並び。<c>開始秒-終了秒=文の名前;...</c> と書く。例 <c>0-2.5=hello;3-5=goodbye</c>。</summary>
public sealed class SubtitleCues{
    private readonly (float Start,float End,string Key)[]Items;
    private SubtitleCues((float,float,string)[]Items)=>this.Items=Items;
    public int Count=>this.Items.Length;
    /// <summary>読めない区間（数でない、終わりが始まり以前、名前が無い）は捨てる。</summary>
    public static SubtitleCues Parse(string?Text){
        var Items=new List<(float Start,float End,string Key)>();
        foreach(var Part in (Text??"").Split(';',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries)){
            var Equal=Part.IndexOf('=');
            if(Equal<0){continue;}
            var Range=Part.AsSpan(0,Equal);
            var Dash=Range.IndexOf('-');
            var Key=Part[(Equal+1)..].Trim();
            if(Dash<0||Key.Length==0
                ||!float.TryParse(Range[..Dash],NumberStyles.Float,CultureInfo.InvariantCulture,out var Start)
                ||!float.TryParse(Range[(Dash+1)..],NumberStyles.Float,CultureInfo.InvariantCulture,out var End)
                ||!(End>Start)){continue;}
            Items.Add((Start,End,Key));
        }
        return new([..Items.OrderBy(static Item=>Item.Start)]);
    }
    /// <summary><paramref name="Seconds"/> の時に出す文の名前。無ければ null。重なる所は、後から始まる区間を使う。</summary>
    public string?At(float Seconds){
        for(var Index=this.Items.Length-1;Index>=0;Index--){
            if(Seconds>=this.Items[Index].Start&&Seconds<this.Items[Index].End){return this.Items[Index].Key;}
        }
        return null;
    }
}
