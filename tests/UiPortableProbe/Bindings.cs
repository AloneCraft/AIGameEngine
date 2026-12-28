using CSharpGameEngine.Entities;
namespace UiPortableProbe;
// 画面ファイル「Menu.cgeui」が使う型と知らせ。
public struct 文書 {
    public bool 窓を増やせる;
}
public struct 道具() {
    public string 名前="";
    public int 個数,並び;
}
public struct 財布 {
    public int お金;
}
internal readonly record struct メニューを閉じる:IEvent;
internal readonly record struct 新しく作る:IEvent;
internal readonly record struct 別の窓で開く:IEvent;
internal readonly record struct 上書き保存する:IEvent;
internal readonly record struct 文字コードで開き直す(int 番号):IEvent;
internal readonly record struct 道具を使う(Entity 道具):IEvent;
internal readonly record struct 設定を開く:IEvent;
/// <summary>届いた知らせの名前を書き出す。</summary>
internal struct ProbeEvents:ISystem {
    public void Update(in メニューを閉じる Event)=>ProbeReport.Write("event close");
    public void Update(in 新しく作る Event)=>ProbeReport.Write("event new");
    public void Update(in 別の窓で開く Event)=>ProbeReport.Write("event window");
    public void Update(in 上書き保存する Event)=>ProbeReport.Write("event save");
    public void Update(in 文字コードで開き直す Event)=>ProbeReport.Write("event encoding "+Event.番号);
    public void Update(in 設定を開く Event)=>ProbeReport.Write("event setting");
    public void Update(in 道具を使う Event)=>ProbeReport.Write("event use");
}
