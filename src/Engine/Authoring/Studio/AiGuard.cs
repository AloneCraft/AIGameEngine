using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.Editor;

/// <summary>AI が画面を操作するときに、先に作者へ尋ねる操作を決める。</summary>
internal static class AiGuard{
    private static readonly string[] Icons=["trash","bin","mic"];
    private static readonly string[] Words=["削除","消す","消去","破棄","捨て","上書き","置き換え","外す","終了","リセット","初めの形","形にする","再取り込み","保存せず","すべて戻す","録音","録画","撮影","カメラとマイク","アプリで開く",
        "delete","remove","erase","discard","overwrite","replace","quit","exit","reset","reimport","re-import","without saving","revert all","record","screenshot","camera and mic","cameras and mic","open in app",
        "borrar","eliminar","quitar","descartar","sobrescribir","reemplazar","sustituir","salir","restablecer","reimportar","sin guardar","revertir todo","grabar","captura","cámaras y micr","abrir en la app",
        "删除","移除","删掉","清除","擦除","丢弃","放弃","覆盖","替换","退出","重置","重新导入","不保存","全部还原","录音","录制","录像","拍摄","摄像头和麦克风","在应用中打开",
        "삭제","제거","지우","버리","빼기","덮어쓰","교체","종료","초기화","리셋","다시 가져오기","저장하지 않","모두 되돌","녹음","녹화","촬영","카메라와 마이크","앱에서 열"];

    /// <summary>消す、上書きするなど、元に戻せないことがある操作か、録音や外のプログラムの起動なら真。迷う物は真にする。</summary>
    internal static bool NeedsAuthor(string? Icon,string Label){
        // 英語の「preset」は「reset」を含むので、除いてから比べる。
        var Plain=Label.Replace("preset","",StringComparison.OrdinalIgnoreCase);
        return Icons.Contains(Icon,StringComparer.Ordinal)||Plain=="바꾸기"||Words.Any(Word=>Plain.Contains(Word,StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>案内の 1 手。</summary>
/// <param name="Action">押す物や入れる欄の名前。画面のどこかを押すのでなければ空。</param>
/// <param name="Say">作者に見せる説明。</param>
internal sealed record AiGuideStep(string Action,string Say){
    /// <summary>受け口の引数（題、操作、説明、操作、説明…）を、題と手順に直す。</summary>
    internal static (string Title,AiGuideStep[] Steps) Parse(IReadOnlyList<string> Args){
        if(Args.Count<3||Args.Count%2==0){throw new ArgumentException(T("手順が 1 つもありません。","There are no steps.","No hay ningún paso.","没有任何步骤。","절차가 하나도 없습니다."));}
        var Steps=new AiGuideStep[(Args.Count-1)/2];
        for(var Index=0;Index<Steps.Length;Index++){
            Steps[Index]=new(Args[1+Index*2].Trim(),Args[2+Index*2].Trim());
            if(Steps[Index].Say.Length==0){throw new ArgumentException(T($"手順 {Index+1} の説明がありません。",$"Step {Index+1} has no description.",$"El paso {Index+1} no tiene descripción.",$"步骤 {Index+1} 没有说明。",$"절차 {Index+1}의 설명이 없습니다."));}
        }
        return (Args[0].Trim(),Steps);
    }
}
