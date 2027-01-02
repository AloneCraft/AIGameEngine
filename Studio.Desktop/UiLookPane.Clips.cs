using System.Globalization;
using AIGameEngine.Ui;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>
/// 時間割（<c>clips</c>）の鍵を直す。このファイルに書いた時間割だけを出し、土台（<c>base</c>）の時間割は出さない。
/// 鍵は [時刻, 値] の組。
/// </summary>
internal sealed partial class UiLookPane{
    private static string ClipPrefix=>T("時間割 ","Timeline clip ","Clip temporal ","时间轨 ","시간표 ");
    private static string? ClipOf(string Target){
        if(!Target.StartsWith(ClipPrefix,StringComparison.Ordinal)){return null;}
        return Target[ClipPrefix.Length..];
    }
    private void ShowClip(string Target,string Clip){
        if(this.Editing?.Document.Find("clips",Clip) is not {} Node){return;}
        foreach(var Member in Node.Members){
            if(Member.Name!="tracks"){this.AddRow(Target,Member.Name,["clips",Clip,Member.Name],Member.Value,this.Rows);}
        }
        if(Node.Find("tracks") is not {} Tracks){return;}
        for(var Index=0;Index<Tracks.Items.Count;Index++){
            var Track=Tracks.Items[Index];
            var Title=Track.Find("target")?.Text+T(" の "," · "," · "," 的 ","의 ")+Track.Find("property")?.Text;
            this.Rows.Children.Add(new TextBlock{Text=Title,Margin=new Thickness(0,6,0,0),TextWrapping=TextWrapping.Wrap});
            if(Track.Find("keys") is not {} Keys){continue;}
            for(var Key=0;Key<Keys.Items.Count;Key++){
                if(Keys.Items[Key].Items.Count!=2){continue;}
                this.Rows.Children.Add(this.KeyRow(Target,Clip,Index,Key,Keys.Items[Key]));
            }
        }
    }
    private Grid KeyRow(string Target,string Clip,int Track,int Key,UiJsonNode Node){
        var Name=T($"{Target} の {Track} 番の鍵 {Key}",$"{Target} track {Track} key {Key}",$"{Target} pista {Track} clave {Key}",$"{Target} 的第 {Track} 轨关键帧 {Key}",$"{Target}의 {Track}번 키 {Key}");
        object[] Path=["clips",Clip,"tracks",Track,"keys",Key];
        var Row=new Grid{ColumnSpacing=UiScale.Gap};
        foreach(var Width in new[]{new GridLength(UiScale.Size(64)),new GridLength(1,GridUnitType.Star),GridLength.Auto,GridLength.Auto}){Row.ColumnDefinitions.Add(new(){Width=Width});}
        Put(this.ValueBox(Target,Name+T(" の時刻"," time"," tiempo"," 的时刻","의 시각"),[..Path,0],this.TextOf(Node.Items[0])),0);
        Put(this.ValueBox(Target,Name+T(" の値"," value"," valor"," 的值","의 값"),[..Path,1],this.TextOf(Node.Items[1])),1);
        Put(Ui.IconButton("plus",T("この後に鍵を足す","Add key after this","Añadir clave después","在此后添加关键帧","이 뒤에 키 추가"),()=>this.AddKey(Target,Clip,Track,Key)),2);
        Put(Ui.IconButton("close",T("この鍵を消す","Delete this key","Borrar esta clave","删除此关键帧","이 키 삭제"),()=>this.RemoveKey(Target,Clip,Track,Key)),3);
        return Row;
        void Put(FrameworkElement Item,int Column){
            Grid.SetColumn(Item,Column);
            Row.Children.Add(Item);
        }
    }
    /// <summary>番号 <paramref name="Key"/> の鍵の後に、次の鍵との中ほどの時刻で、同じ値の鍵を足す。最後の鍵の後は、長さまでの中ほど。</summary>
    internal bool AddKey(string Target,string Clip,int Track,int Key){
        if(this.Editing is not {} Editing||Editing.Document.Find("clips",Clip,"tracks",Track,"keys") is not {} Keys||Key<0||Key>=Keys.Items.Count){return false;}
        var Before=Keys.Items[Key].Items[0].Number;
        float After;
        if(Key+1<Keys.Items.Count){
            After=Keys.Items[Key+1].Items[0].Number;
        }else{
            After=Editing.Document.Find("clips",Clip,"length")?.Number??Before+0.1f;
        }
        var Time=Math.Round((Before+After)/2f,3);
        var Json="["+Time.ToString("0.###",CultureInfo.InvariantCulture)+", "+this.Raw(Keys.Items[Key].Items[1])+"]";
        return this.Apply(Target,Editing.TryInsert(Json,"clips",Clip,"tracks",Track,"keys",Key+1));
    }
    internal bool RemoveKey(string Target,string Clip,int Track,int Key){
        if(this.Editing is not {} Editing){return false;}
        return this.Apply(Target,Editing.TryRemove("clips",Clip,"tracks",Track,"keys",Key));
    }
    private string Raw(UiJsonNode Value)=>System.Text.Encoding.UTF8.GetString(this.Editing!.Document.Current,Value.Start,Value.End-Value.Start);
}
