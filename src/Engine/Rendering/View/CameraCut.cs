namespace AIGameEngine.Rendering.View;
/// <summary>
/// カメラが、続けて動いたのではなく、離れた場所へ飛んだか。飛んだコマでは、前のコマの絵を重ねない。
/// 向きが同じまま飛ぶと、空のように遠い所は画面の上で動かないので、画素の動きだけでは前の場所の絵を見分けられない。
/// </summary>
internal static class CameraCut{
    /// <summary>止まっていたカメラが 1 コマで動いても、飛んだとみなさない距離（m）。</summary>
    private const float Allowance=1f;
    /// <summary>直前の 1 コマの動きの何倍までを、続いた動きとみなすか。描く速さが揺れて 1 コマが長くなる分を含む。</summary>
    private const float Growth=8f;
    /// <summary>距離は 1 コマの分（m）。<paramref name="Earlier"/> が分からない（有限でない）ときは、止まっていたとみなす。</summary>
    internal static bool Happened(float Moved,float Earlier){
        if(!float.IsFinite(Earlier)){Earlier=0f;}
        return Moved>Allowance+Growth*Earlier;
    }
}
